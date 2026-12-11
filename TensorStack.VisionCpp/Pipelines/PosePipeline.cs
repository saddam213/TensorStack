using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;
using TensorStack.VisionCpp.Common;
using TensorStack.VisionCpp.Native;

namespace TensorStack.VisionCpp.Pipelines
{
    /// <summary>
    /// Whole body pose pipeline (YOLOX person detector + DWPose, body, hands and face). This class cannot be inherited.
    /// </summary>
    public sealed class PosePipeline
        : IPipeline<ImageTensor, PoseImageOptions>,
          IPipeline<VideoSequence, PoseVideoOptions>,
          IPipelineStream<VideoFrame, PoseStreamOptions>
    {
        private const string DetectorFileName = "detector.ncnn.param";
        private const float DetectorPadValue = 114f;
        private const float DetectorOverlap = 0.45f;
        private const float BoxPadding = 1.25f;
        private const float SimccSplitRatio = 2f;
        private const int FaceStart = 23;
        private const int FaceCount = 68;
        private const int LeftHandStart = 91;
        private const int RightHandStart = 112;
        private const int HandCount = 21;
        private const float FullScalePersonSize = 0.5f;
        private const float MinPersonScale = 0.1f;
        private static readonly float[] PoseMean = [123.675f, 116.28f, 103.53f];
        private static readonly float[] PoseStd = [58.395f, 57.12f, 57.375f];
        private static readonly int[] DetectorStrides = [8, 16, 32];
        private readonly PoseConfig _config;
        private NcnnNet _detector;
        private NcnnNet _model;

        /// <summary>
        /// Initializes a new instance of the <see cref="PosePipeline"/> class.
        /// </summary>
        /// <param name="config">The configuration.</param>
        public PosePipeline(PoseConfig config)
        {
            _config = config;
        }


        /// <summary>
        /// Loads the pipeline.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        public Task LoadAsync(CancellationToken cancellationToken = default)
        {
            if (_model != null)
                return Task.CompletedTask;

            return Task.Run(() =>
            {
                var detector = new NcnnNet(GetDetectorPath(), _config.DeviceIndex, _config.UseFp16);
                try
                {
                    var model = new NcnnNet(_config.Path, _config.DeviceIndex, false);
                    _detector = detector;
                    _model = model;
                }
                catch (Exception)
                {
                    detector.Dispose();
                    throw;
                }
            }, cancellationToken);
        }


        /// <summary>
        /// Unloads the pipeline.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        public Task UnloadAsync(CancellationToken cancellationToken = default)
        {
            Dispose();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Run the pipeline on an image.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>A Task&lt;ImageTensor&gt; representing the asynchronous operation.</returns>
        public async Task<ImageTensor> RunAsync(PoseImageOptions options, IProgress<RunProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var timestamp = RunProgress.GetTimestamp();
            await LoadAsync(cancellationToken);
            var resultTensor = await ExtractPoseInternalAsync(options.Image, options, cancellationToken);
            progressCallback?.Report(new RunProgress(timestamp));
            return resultTensor;
        }


        /// <summary>
        /// Run the pipeline on a video.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>A Task&lt;VideoSequence&gt; representing the asynchronous operation.</returns>
        public async Task<VideoSequence> RunAsync(PoseVideoOptions options, IProgress<RunProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var timestamp = RunProgress.GetTimestamp();
            var videoLength = options.Video.FrameCount;
            var results = new ImageTensor[videoLength];
            await LoadAsync(cancellationToken);
            for (int i = 0; i < videoLength; i++)
            {
                var frameTime = Stopwatch.GetTimestamp();
                results[i] = await ExtractPoseInternalAsync(options.Video.Frames[i], options, cancellationToken);
                progressCallback?.Report(new RunProgress(i + 1, videoLength, frameTime));
            }

            var resultVideoSequence = new VideoSequence(results, options.Video.FrameRate);
            progressCallback?.Report(new RunProgress(timestamp));
            return resultVideoSequence;
        }


        /// <summary>
        /// Run the pipeline on a video stream.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>IAsyncEnumerable&lt;VideoFrame&gt;.</returns>
        public async IAsyncEnumerable<VideoFrame> RunAsync(PoseStreamOptions options, IProgress<RunProgress> progressCallback = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var frameCount = 0;
            var timestamp = RunProgress.GetTimestamp();
            await LoadAsync(cancellationToken);
            await foreach (var videoFrame in options.Stream)
            {
                var frameTime = Stopwatch.GetTimestamp();
                var resultTensor = await ExtractPoseInternalAsync(videoFrame.Frame, options, cancellationToken);
                progressCallback?.Report(new RunProgress(++frameCount, 0, frameTime));
                yield return new VideoFrame(videoFrame.Index, resultTensor, videoFrame.SourceFrameRate);
            }
            progressCallback?.Report(new RunProgress(timestamp));
        }


        /// <summary>
        /// Disposes this pipeline.
        /// </summary>
        public void Dispose()
        {
            _detector?.Dispose();
            _detector = null;
            _model?.Dispose();
            _model = null;
        }


        /// <summary>
        /// Gets the person detector file, the configured path or detector.ncnn.param in the folder of the pose model.
        /// </summary>
        private string GetDetectorPath()
        {
            if (!string.IsNullOrEmpty(_config.DetectorPath))
                return _config.DetectorPath;

            return Path.Combine(Path.GetDirectoryName(_config.Path) ?? string.Empty, DetectorFileName);
        }


        /// <summary>
        /// Run pose extraction on an image.
        /// </summary>
        /// <param name="imageInput">The image input.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private Task<ImageTensor> ExtractPoseInternalAsync(ImageTensor imageInput, PoseOptions options, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.Run(() =>
            {
                var people = DetectPeople(imageInput, options);
                var poses = new List<PersonPose>(people.Count);
                foreach (var person in people)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    poses.Add(new PersonPose(person, EstimatePose(imageInput, person)));
                }
                return BuildSkeleton(imageInput.Width, imageInput.Height, options, poses);
            }, cancellationToken);
        }


        /// <summary>
        /// Detects the people in the image.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="options">The options.</param>
        /// <returns>The person boxes in image coordinates, most confident first.</returns>
        private List<Person> DetectPeople(ImageTensor image, PoseOptions options)
        {
            var size = _config.DetectorSize;
            var ratio = Math.Min(size / (float)image.Width, size / (float)image.Height);
            var scaledWidth = Math.Max(1, (int)(image.Width * ratio));
            var scaledHeight = Math.Max(1, (int)(image.Height * ratio));
            var scaled = image.Width == scaledWidth && image.Height == scaledHeight
                ? image
                : image.ResizeImage(scaledWidth, scaledHeight, ResizeMode.Stretch);

            var half = size / 2;
            var halfSize = half * half;
            var scaledSize = scaledWidth * scaledHeight;
            var source = scaled.Span;
            var inputTensor = new Tensor<float>([1, 12, half, half], DetectorPadValue);
            var input = inputTensor.Memory.Span;
            for (int c = 0; c < 3; c++)
            {
                var sourceChannel = source.Slice((2 - c) * scaledSize, scaledSize);
                for (int y = 0; y < scaledHeight; y++)
                {
                    var patch = (y & 1) == 0 ? 0 : 1;
                    for (int x = 0; x < scaledWidth; x++)
                    {
                        var patchIndex = patch + ((x & 1) == 0 ? 0 : 2);
                        var value = (sourceChannel[y * scaledWidth + x] + 1f) * 127.5f;
                        input[(patchIndex * 3 + c) * halfSize + (y / 2) * half + (x / 2)] = value;
                    }
                }
            }

            var output = _detector.Run([new NcnnInput("in0", inputTensor)], "out0")[0];
            var rowLength = output.Dimensions[^1];
            var rows = output.Span;
            var candidates = new List<Person>();
            var rowIndex = 0;
            foreach (var stride in DetectorStrides)
            {
                var gridSize = size / stride;
                for (int gridY = 0; gridY < gridSize; gridY++)
                {
                    for (int gridX = 0; gridX < gridSize; gridX++)
                    {
                        var row = rows.Slice(rowIndex * rowLength, rowLength);
                        rowIndex++;

                        var confidence = row[4] * row[5];
                        if (confidence < options.BodyConfidence)
                            continue;

                        var centerX = (row[0] + gridX) * stride / ratio;
                        var centerY = (row[1] + gridY) * stride / ratio;
                        var width = MathF.Exp(row[2]) * stride / ratio;
                        var height = MathF.Exp(row[3]) * stride / ratio;
                        candidates.Add(new Person(centerX - width / 2f, centerY - height / 2f, centerX + width / 2f, centerY + height / 2f, confidence));
                    }
                }
            }

            var people = new List<Person>();
            foreach (var candidate in candidates.OrderByDescending(x => x.Confidence))
            {
                if (people.Any(x => GetOverlap(x, candidate) > DetectorOverlap))
                    continue;

                people.Add(candidate);
                if (options.Detections > 0 && people.Count >= options.Detections)
                    break;
            }
            return people;
        }


        /// <summary>
        /// Estimates the whole body keypoints of a person.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="person">The person.</param>
        /// <returns>The 133 keypoints in image coordinates.</returns>
        private Keypoint[] EstimatePose(ImageTensor image, Person person)
        {
            var poseWidth = _config.PoseWidth;
            var poseHeight = _config.PoseHeight;
            var centerX = (person.X1 + person.X2) / 2f;
            var centerY = (person.Y1 + person.Y2) / 2f;
            var boxWidth = (person.X2 - person.X1) * BoxPadding;
            var boxHeight = (person.Y2 - person.Y1) * BoxPadding;
            var aspect = poseWidth / (float)poseHeight;
            if (boxWidth / boxHeight > aspect)
                boxHeight = boxWidth / aspect;
            else
                boxWidth = boxHeight * aspect;

            var left = centerX - boxWidth / 2f;
            var top = centerY - boxHeight / 2f;
            var scale = boxWidth / poseWidth;
            var width = image.Width;
            var height = image.Height;
            var pixelCount = width * height;
            var poseSize = poseWidth * poseHeight;
            var source = image.Span;
            var inputTensor = new Tensor<float>([1, 3, poseHeight, poseWidth]);
            var input = inputTensor.Memory.Span;
            for (int y = 0; y < poseHeight; y++)
            {
                var sourceY = top + (y + 0.5f) * scale - 0.5f;
                var y0 = (int)MathF.Floor(sourceY);
                var weightY = sourceY - y0;
                for (int x = 0; x < poseWidth; x++)
                {
                    var sourceX = left + (x + 0.5f) * scale - 0.5f;
                    var x0 = (int)MathF.Floor(sourceX);
                    var weightX = sourceX - x0;
                    for (int c = 0; c < 3; c++)
                    {
                        var channel = source.Slice(c * pixelCount, pixelCount);
                        var top0 = GetPixel(channel, width, height, x0, y0);
                        var top1 = GetPixel(channel, width, height, x0 + 1, y0);
                        var bottom0 = GetPixel(channel, width, height, x0, y0 + 1);
                        var bottom1 = GetPixel(channel, width, height, x0 + 1, y0 + 1);
                        var value = (top0 + (top1 - top0) * weightX) * (1f - weightY) + (bottom0 + (bottom1 - bottom0) * weightX) * weightY;
                        input[c * poseSize + y * poseWidth + x] = (value - PoseMean[c]) / PoseStd[c];
                    }
                }
            }

            var outputs = _model.Run([new NcnnInput("in0", inputTensor)], "out0", "out1");
            var simccX = outputs[0];
            var simccY = outputs[1];
            var keypointCount = simccX.Dimensions[0];
            var binsX = simccX.Dimensions[1];
            var binsY = simccY.Dimensions[1];
            var keypoints = new Keypoint[keypointCount];
            for (int k = 0; k < keypointCount; k++)
            {
                var peakX = GetPeak(simccX.Span.Slice(k * binsX, binsX));
                var peakY = GetPeak(simccY.Span.Slice(k * binsY, binsY));
                keypoints[k] = new Keypoint(
                    left + peakX.Index / SimccSplitRatio * scale,
                    top + peakY.Index / SimccSplitRatio * scale,
                    MathF.Min(peakX.Value, peakY.Value));
            }
            return keypoints;
        }


        /// <summary>
        /// Draws the detected poses, the joint and bone sizes scale with the image and shrink for people smaller than half the image.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="options">The options.</param>
        /// <param name="poses">The poses.</param>
        /// <returns>ImageTensor.</returns>
        private ImageTensor BuildSkeleton(int width, int height, PoseOptions options, List<PersonPose> poses)
        {
            var imageSize = Math.Max(width, height);
            var imageScale = imageSize / (float)_config.DetectorSize;
            using (var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul))
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(options.IsTransparent
                    ? new SKColor(0, 0, 0, 0)
                    : new SKColor(0, 0, 0, 255));

                foreach (var personPose in poses)
                {
                    var pose = personPose.Keypoints;
                    var drawScale = imageScale * GetPersonScale(personPose.Person, imageSize);
                    DrawBody(canvas, options, pose, drawScale);
                    if (options.IsHandEnabled)
                    {
                        DrawHand(canvas, options, pose, LeftHandStart, drawScale);
                        DrawHand(canvas, options, pose, RightHandStart, drawScale);
                    }
                    if (options.IsFaceEnabled)
                        DrawFace(canvas, options, pose, drawScale);
                }
                canvas.Flush();
                return CreateTensor(bitmap);
            }
        }


        /// <summary>
        /// Gets the draw scale of a person relative to the image, 1 for a person at least half the image size, smaller people scale down with their size.
        /// </summary>
        /// <param name="person">The person box.</param>
        /// <param name="imageSize">The longest side of the image.</param>
        private static float GetPersonScale(Person person, int imageSize)
        {
            var personSize = Math.Max(person.X2 - person.X1, person.Y2 - person.Y1);
            return Math.Clamp(personSize / (imageSize * FullScalePersonSize), MinPersonScale, 1f);
        }


        /// <summary>
        /// Draws the 18 joint OpenPose body.
        /// </summary>
        /// <param name="canvas">The canvas.</param>
        /// <param name="options">The options.</param>
        /// <param name="pose">The pose.</param>
        /// <param name="drawScale">The draw scale.</param>
        private static void DrawBody(SKCanvas canvas, PoseOptions options, Keypoint[] pose, float drawScale)
        {
            var leftShoulder = pose[5];
            var rightShoulder = pose[6];
            var neck = new Keypoint((leftShoulder.X + rightShoulder.X) / 2f, (leftShoulder.Y + rightShoulder.Y) / 2f, MathF.Min(leftShoulder.Confidence, rightShoulder.Confidence));
            var body = new List<Keypoint>(pose.Take(17));
            body.Insert(1, neck);

            var boneAlpha = (byte)Math.Clamp(options.ColorAlpha * 255f, 0f, 255f);
            foreach (var bone in BoneMap)
            {
                var jointA = body[bone.JointA];
                var jointB = body[bone.JointB];
                if (jointA.Confidence < options.JointConfidence || jointB.Confidence < options.JointConfidence)
                    continue;

                DrawBone(canvas, jointA, jointB, bone.Color.WithAlpha(boneAlpha), options.BoneThickness * drawScale, options.BoneRadius);
            }

            foreach (var joint in JointMap)
            {
                var keypoint = body[joint.Id];
                if (keypoint.Confidence < options.JointConfidence)
                    continue;

                DrawJoint(canvas, keypoint, joint.Color, options.JointRadius * drawScale);
            }
        }


        /// <summary>
        /// Draws a 21 joint hand.
        /// </summary>
        /// <param name="canvas">The canvas.</param>
        /// <param name="options">The options.</param>
        /// <param name="pose">The pose.</param>
        /// <param name="start">The index of the first hand keypoint.</param>
        /// <param name="drawScale">The draw scale.</param>
        private static void DrawHand(SKCanvas canvas, PoseOptions options, Keypoint[] pose, int start, float drawScale)
        {
            if (pose.Length < start + HandCount)
                return;

            using (var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = MathF.Max(1f, 2f * drawScale), StrokeCap = SKStrokeCap.Round })
            {
                for (int i = 0; i < HandBones.Length; i++)
                {
                    var jointA = pose[start + HandBones[i].JointA];
                    var jointB = pose[start + HandBones[i].JointB];
                    if (jointA.Confidence < options.JointConfidence || jointB.Confidence < options.JointConfidence)
                        continue;

                    paint.Color = SKColor.FromHsv(i * 360f / HandBones.Length, 100f, 100f);
                    canvas.DrawLine(jointA.X, jointA.Y, jointB.X, jointB.Y, paint);
                }
            }

            for (int i = 0; i < HandCount; i++)
            {
                var keypoint = pose[start + i];
                if (keypoint.Confidence < options.JointConfidence)
                    continue;

                DrawJoint(canvas, keypoint, new SKColor(0, 0, 255), MathF.Max(1.5f, options.JointRadius * 0.5f * drawScale));
            }
        }


        /// <summary>
        /// Draws the 68 face landmarks.
        /// </summary>
        /// <param name="canvas">The canvas.</param>
        /// <param name="options">The options.</param>
        /// <param name="pose">The pose.</param>
        /// <param name="drawScale">The draw scale.</param>
        private static void DrawFace(SKCanvas canvas, PoseOptions options, Keypoint[] pose, float drawScale)
        {
            if (pose.Length < FaceStart + FaceCount)
                return;

            for (int i = 0; i < FaceCount; i++)
            {
                var keypoint = pose[FaceStart + i];
                if (keypoint.Confidence < options.JointConfidence)
                    continue;

                DrawJoint(canvas, keypoint, new SKColor(255, 255, 255), MathF.Max(1f, options.JointRadius * 0.35f * drawScale));
            }
        }


        /// <summary>
        /// Draws the joint.
        /// </summary>
        /// <param name="canvas">The canvas.</param>
        /// <param name="keypoint">The keypoint.</param>
        /// <param name="color">The color.</param>
        /// <param name="radius">The radius.</param>
        private static void DrawJoint(SKCanvas canvas, Keypoint keypoint, SKColor color, float radius)
        {
            using (var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill })
            {
                canvas.DrawCircle(keypoint.X, keypoint.Y, radius, paint);
            }
        }


        /// <summary>
        /// Draws the bone.
        /// </summary>
        /// <param name="canvas">The canvas.</param>
        /// <param name="jointA">The joint a.</param>
        /// <param name="jointB">The joint b.</param>
        /// <param name="color">The color.</param>
        /// <param name="thickness">The thickness.</param>
        /// <param name="curvature">The curvature.</param>
        private static void DrawBone(SKCanvas canvas, Keypoint jointA, Keypoint jointB, SKColor color, float thickness, float curvature)
        {
            var direction = new SKPoint(jointB.X - jointA.X, jointB.Y - jointA.Y);
            var length = MathF.Sqrt(direction.X * direction.X + direction.Y * direction.Y);
            if (length < 1f)
                return;

            var curveOffset = thickness * curvature;
            direction = new SKPoint(direction.X / length, direction.Y / length);
            var perp = new SKPoint(-direction.Y, direction.X);
            using (var paint = new SKPaint { Color = color, IsAntialias = true, Style = SKPaintStyle.Fill })
            using (var path = new SKPathBuilder())
            {
                var p0 = new SKPoint(jointA.X + perp.X * thickness, jointA.Y + perp.Y * thickness);
                var p1 = new SKPoint(jointA.X + perp.X * (thickness + curveOffset), jointA.Y + perp.Y * (thickness + curveOffset));
                var p2 = new SKPoint(jointB.X + perp.X * (thickness + curveOffset), jointB.Y + perp.Y * (thickness + curveOffset));
                var p3 = new SKPoint(jointB.X + perp.X * thickness, jointB.Y + perp.Y * thickness);
                var q1 = new SKPoint(jointB.X - perp.X * (thickness + curveOffset), jointB.Y - perp.Y * (thickness + curveOffset));
                var q2 = new SKPoint(jointA.X - perp.X * (thickness + curveOffset), jointA.Y - perp.Y * (thickness + curveOffset));
                var q3 = new SKPoint(jointA.X - perp.X * thickness, jointA.Y - perp.Y * thickness);
                path.MoveTo(p0);
                path.CubicTo(p1, p2, p3);
                path.CubicTo(q1, q2, q3);
                path.Close();
                canvas.DrawPath(path.Detach(), paint);
            }
        }


        /// <summary>
        /// Creates the tensor from the bitmap.
        /// </summary>
        /// <param name="bitmap">The bitmap.</param>
        /// <returns>ImageTensor.</returns>
        private static unsafe ImageTensor CreateTensor(SKBitmap bitmap)
        {
            var width = bitmap.Width;
            var height = bitmap.Height;
            var pixelCount = width * height;
            var rowBytes = bitmap.RowBytes;
            var pixels = bitmap.GetPixels();
            var tensor = new ImageTensor(height, width, uninitialized: true);
            var data = tensor.Memory;
            Parallel.For(0, height, y =>
            {
                var destination = data.Span;
                var row = new ReadOnlySpan<byte>((byte*)pixels + (long)y * rowBytes, width * 4);
                for (int x = 0; x < width; x++)
                {
                    var alpha = row[x * 4 + 3];
                    var index = y * width + x;
                    for (int c = 0; c < 3; c++)
                    {
                        var value = alpha == 0 || alpha == 255 ? row[x * 4 + c] : Math.Min(255, row[x * 4 + c] * 255 / alpha);
                        destination[c * pixelCount + index] = ((byte)value).NormalizeToFloat();
                    }
                    destination[3 * pixelCount + index] = alpha.NormalizeToFloat();
                }
            });
            return tensor;
        }


        /// <summary>
        /// Gets a pixel in the range 0 to 255, zero outside the image.
        /// </summary>
        /// <param name="channel">The channel.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="x">The x.</param>
        /// <param name="y">The y.</param>
        /// <returns>System.Single.</returns>
        private static float GetPixel(ReadOnlySpan<float> channel, int width, int height, int x, int y)
        {
            if (x < 0 || y < 0 || x >= width || y >= height)
                return 0f;

            return (channel[y * width + x] + 1f) * 127.5f;
        }


        /// <summary>
        /// Gets the peak of a SimCC distribution.
        /// </summary>
        /// <param name="values">The values.</param>
        /// <returns>Peak.</returns>
        private static Peak GetPeak(ReadOnlySpan<float> values)
        {
            var index = 0;
            var value = values[0];
            for (int i = 1; i < values.Length; i++)
            {
                if (values[i] > value)
                {
                    value = values[i];
                    index = i;
                }
            }
            return new Peak(index, value);
        }


        /// <summary>
        /// Gets the intersection over union of two boxes.
        /// </summary>
        /// <param name="a">The first box.</param>
        /// <param name="b">The second box.</param>
        /// <returns>System.Single.</returns>
        private static float GetOverlap(Person a, Person b)
        {
            var width = MathF.Max(0f, MathF.Min(a.X2, b.X2) - MathF.Max(a.X1, b.X1));
            var height = MathF.Max(0f, MathF.Min(a.Y2, b.Y2) - MathF.Max(a.Y1, b.Y1));
            var intersection = width * height;
            var union = (a.X2 - a.X1) * (a.Y2 - a.Y1) + (b.X2 - b.X1) * (b.Y2 - b.Y1) - intersection;
            return union <= 0f ? 0f : intersection / union;
        }


        /// <summary>
        /// Creates an PosePipeline
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <returns>PosePipeline.</returns>
        public static PosePipeline Create(PoseConfig configuration)
        {
            return new PosePipeline(configuration);
        }


        /// <summary>
        /// A bone between two joints.
        /// </summary>
        private sealed record Bone(int JointA, int JointB, SKColor Color);

        /// <summary>
        /// A coloured joint.
        /// </summary>
        private sealed record Joint(int Id, SKColor Color);

        /// <summary>
        /// A keypoint in image coordinates.
        /// </summary>
        private sealed record Keypoint(float X, float Y, float Confidence);

        /// <summary>
        /// A detected person box in image coordinates.
        /// </summary>
        private sealed record Person(float X1, float Y1, float X2, float Y2, float Confidence);

        /// <summary>
        /// A detected person and its keypoints.
        /// </summary>
        private sealed record PersonPose(Person Person, Keypoint[] Keypoints);

        /// <summary>
        /// The peak of a distribution.
        /// </summary>
        private sealed record Peak(int Index, float Value);

        private static readonly Bone[] BoneMap =
        [
            new Bone(0, 1, new SKColor(0, 0, 153)),
            new Bone(0, 2, new SKColor(153, 0, 153)),
            new Bone(2, 4, new SKColor(153, 0, 102)),
            new Bone(0, 3, new SKColor(51, 0, 153)),
            new Bone(3, 5, new SKColor(102, 0, 153)),
            new Bone(1, 6, new SKColor(153, 51, 0)),
            new Bone(1, 7, new SKColor(153, 0, 0)),
            new Bone(6, 8, new SKColor(102, 153, 0)),
            new Bone(7, 9, new SKColor(153, 102, 0)),
            new Bone(8, 10, new SKColor(51, 153, 0)),
            new Bone(9, 11, new SKColor(153, 153, 0)),
            new Bone(1, 12, new SKColor(0, 153, 153)),
            new Bone(1, 13, new SKColor(0, 153, 0)),
            new Bone(12, 14, new SKColor(0, 102, 153)),
            new Bone(13, 15, new SKColor(0, 153, 51)),
            new Bone(14, 16, new SKColor(0, 51, 153)),
            new Bone(15, 17, new SKColor(0, 153, 102)),
        ];

        private static readonly Joint[] JointMap =
        [
            new Joint(0, new SKColor(255, 0, 0)),
            new Joint(1, new SKColor(255, 85, 0)),
            new Joint(2, new SKColor(255, 0, 255)),
            new Joint(3, new SKColor(170, 0, 255)),
            new Joint(4, new SKColor(255, 0, 85)),
            new Joint(5, new SKColor(255, 0, 170)),
            new Joint(6, new SKColor(85, 255, 0)),
            new Joint(7, new SKColor(255, 170, 0)),
            new Joint(8, new SKColor(0, 255, 0)),
            new Joint(9, new SKColor(255, 255, 0)),
            new Joint(10, new SKColor(0, 255, 85)),
            new Joint(11, new SKColor(170, 255, 0)),
            new Joint(12, new SKColor(0, 85, 255)),
            new Joint(13, new SKColor(0, 255, 170)),
            new Joint(14, new SKColor(0, 0, 255)),
            new Joint(15, new SKColor(0, 255, 255)),
            new Joint(16, new SKColor(85, 0, 255)),
            new Joint(17, new SKColor(0, 170, 255))
        ];

        private static readonly Bone[] HandBones =
        [
            new Bone(0, 1, SKColors.White), new Bone(1, 2, SKColors.White), new Bone(2, 3, SKColors.White), new Bone(3, 4, SKColors.White),
            new Bone(0, 5, SKColors.White), new Bone(5, 6, SKColors.White), new Bone(6, 7, SKColors.White), new Bone(7, 8, SKColors.White),
            new Bone(0, 9, SKColors.White), new Bone(9, 10, SKColors.White), new Bone(10, 11, SKColors.White), new Bone(11, 12, SKColors.White),
            new Bone(0, 13, SKColors.White), new Bone(13, 14, SKColors.White), new Bone(14, 15, SKColors.White), new Bone(15, 16, SKColors.White),
            new Bone(0, 17, SKColors.White), new Bone(17, 18, SKColors.White), new Bone(18, 19, SKColors.White), new Bone(19, 20, SKColors.White),
        ];
    }
}
