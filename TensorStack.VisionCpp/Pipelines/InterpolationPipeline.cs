using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;
using TensorStack.VisionCpp.Common;
using TensorStack.VisionCpp.Native;

namespace TensorStack.VisionCpp.Pipelines
{
    /// <summary>
    /// Video frame interpolation pipeline (RIFE v4 on ncnn). This class cannot be inherited.
    /// </summary>
    public sealed class InterpolationPipeline :
          IPipeline<VideoSequence, InterpolationVideoOptions>,
          IPipelineStream<VideoFrame, InterpolationStreamOptions>
    {
        private readonly InterpolationConfig _config;
        private NcnnNet _model;
        private SampleGrid _sampleGrid;

        /// <summary>
        /// Initializes a new instance of the <see cref="InterpolationPipeline"/> class.
        /// </summary>
        /// <param name="config">The configuration.</param>
        public InterpolationPipeline(InterpolationConfig config)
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

            return Task.Run(() => _model = new NcnnNet(_config.Path, _config.DeviceIndex, _config.UseFp16), cancellationToken);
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
        /// Run Interpolation asynchronously.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async Task<VideoSequence> RunAsync(InterpolationVideoOptions options, IProgress<RunProgress> progressCallback = default, CancellationToken cancellationToken = default)
        {
            var frameIndex = 0;
            var totalFrames = options.Video.FrameCount * options.Multiplier;
            var newFrameRate = options.Video.FrameRate * options.Multiplier;

            var results = new ImageTensor[totalFrames];
            var previousFrame = default(ImageTensor);
            var extraFramePositions = GetFlowEstimationKeyFrames(options.Video.FrameCount, options.Multiplier);
            await LoadAsync(cancellationToken);
            for (int i = 0; i < options.Video.Frames.Length; i++)
            {
                var frame = options.Video.Frames[i];
                var currentFrame = frame.CloneAs();
                if (frameIndex >= totalFrames)
                    break;

                long timestamp;
                if (previousFrame != null)
                {
                    var timesteps = GetTimesteps(i, options.Multiplier, extraFramePositions);
                    foreach (var timestep in timesteps)
                    {
                        timestamp = Stopwatch.GetTimestamp();
                        var newFrame = await RunInterpolationAsync(currentFrame, previousFrame, timestep, cancellationToken);
                        results[frameIndex] = newFrame;
                        frameIndex++;

                        ReportProgress(progressCallback, frameIndex, totalFrames, timestamp);
                    }
                }

                timestamp = Stopwatch.GetTimestamp();
                previousFrame = currentFrame.CloneAs();
                results[frameIndex] = currentFrame;
                frameIndex++;

                ReportProgress(progressCallback, frameIndex, totalFrames, timestamp);
            }

            return new VideoSequence(results[..frameIndex], newFrameRate);
        }


        /// <summary>
        /// Run Interpolation asynchronously.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async IAsyncEnumerable<VideoFrame> RunAsync(InterpolationStreamOptions options, IProgress<RunProgress> progressCallback = default, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var frameIndex = 0;
            var sourceIndex = 0;
            var totalFrames = options.FrameCount * options.Multiplier;
            var newFrameRate = options.FrameRate * options.Multiplier;
            var previousFrame = default(ImageTensor);
            var extraFramePositions = GetFlowEstimationKeyFrames(options.FrameCount, options.Multiplier);
            await LoadAsync(cancellationToken);
            await foreach (var frame in options.Stream)
            {
                var currentFrame = frame.Frame.CloneAs();
                if (frameIndex >= totalFrames)
                    yield break;

                long timestamp;
                if (previousFrame != null)
                {
                    var timesteps = GetTimesteps(sourceIndex, options.Multiplier, extraFramePositions);
                    foreach (var timestep in timesteps)
                    {
                        timestamp = Stopwatch.GetTimestamp();
                        var newFrame = await RunInterpolationAsync(currentFrame, previousFrame, timestep, cancellationToken);
                        yield return new VideoFrame(frameIndex, newFrame, newFrameRate);
                        frameIndex++;

                        ReportProgress(progressCallback, frameIndex, totalFrames, timestamp);
                    }
                }

                timestamp = Stopwatch.GetTimestamp();
                previousFrame = currentFrame.CloneAs();
                yield return new VideoFrame(frameIndex, currentFrame, newFrameRate);
                frameIndex++;
                sourceIndex++;

                ReportProgress(progressCallback, frameIndex, totalFrames, timestamp);
            }
        }


        /// <summary>
        /// Disposes this pipeline.
        /// </summary>
        public void Dispose()
        {
            _model?.Dispose();
            _model = null;
            _sampleGrid = null;
        }


        /// <summary>
        /// Run interpolation.
        /// </summary>
        /// <param name="frameTensor">The frame tensor.</param>
        /// <param name="previousFrameTensor">The previous frame tensor.</param>
        /// <param name="timestep">The timestep.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private Task<ImageTensor> RunInterpolationAsync(ImageTensor frameTensor, ImageTensor previousFrameTensor, float timestep, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.Run(() => RunInterpolation(frameTensor, previousFrameTensor, timestep), cancellationToken);
        }


        /// <summary>
        /// Run interpolation.
        /// </summary>
        /// <param name="frameTensor">The frame tensor.</param>
        /// <param name="previousFrameTensor">The previous frame tensor.</param>
        /// <param name="timestep">The timestep.</param>
        /// <returns>ImageTensor.</returns>
        private ImageTensor RunInterpolation(ImageTensor frameTensor, ImageTensor previousFrameTensor, float timestep)
        {
            var width = frameTensor.Width;
            var height = frameTensor.Height;
            var multiple = Math.Max(1, _config.SizeMultiple);
            var paddedWidth = (width + multiple - 1) / multiple * multiple;
            var paddedHeight = (height + multiple - 1) / multiple * multiple;
            if (_sampleGrid == null || _sampleGrid.Width != paddedWidth || _sampleGrid.Height != paddedHeight)
                _sampleGrid = CreateSampleGrid(paddedWidth, paddedHeight);

            var timestepTensor = new Tensor<float>([1, 1, paddedHeight, paddedWidth], timestep);
            var results = _model.Run(
            [
                new NcnnInput("in0", CreatePaddedInput(previousFrameTensor, paddedWidth, paddedHeight)),
                new NcnnInput("in1", CreatePaddedInput(frameTensor, paddedWidth, paddedHeight)),
                new NcnnInput("in2", timestepTensor),
                new NcnnInput("in3", _sampleGrid.Base),
                new NcnnInput("in4", _sampleGrid.Scale)
            ], "out0");

            var output = results[0].Span;
            var paddedSize = paddedWidth * paddedHeight;
            var pixelCount = width * height;
            var resultTensor = new ImageTensor(height, width, 1f);
            var destination = resultTensor.Memory.Span;
            for (int c = 0; c < 3; c++)
            {
                for (int y = 0; y < height; y++)
                {
                    var sourceRow = output.Slice(c * paddedSize + y * paddedWidth, width);
                    var destinationRow = destination.Slice(c * pixelCount + y * width, width);
                    for (int x = 0; x < width; x++)
                    {
                        destinationRow[x] = Math.Clamp(sourceRow[x], 0f, 1f) * 2f - 1f;
                    }
                }
            }
            return resultTensor;
        }


        /// <summary>
        /// Creates a [1, 3, H, W] input in the range 0 to 1, edge padded to the padded size.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="paddedWidth">Width of the padded.</param>
        /// <param name="paddedHeight">Height of the padded.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        private static Tensor<float> CreatePaddedInput(ImageTensor image, int paddedWidth, int paddedHeight)
        {
            var width = image.Width;
            var height = image.Height;
            var pixelCount = width * height;
            var paddedSize = paddedWidth * paddedHeight;
            var source = image.Span;
            var result = new Tensor<float>([1, 3, paddedHeight, paddedWidth]);
            var destination = result.Memory.Span;
            for (int c = 0; c < 3; c++)
            {
                for (int y = 0; y < paddedHeight; y++)
                {
                    var sourceRow = source.Slice(c * pixelCount + Math.Min(y, height - 1) * width, width);
                    var destinationRow = destination.Slice(c * paddedSize + y * paddedWidth, paddedWidth);
                    for (int x = 0; x < paddedWidth; x++)
                    {
                        destinationRow[x] = (sourceRow[Math.Min(x, width - 1)] + 1f) * 0.5f;
                    }
                }
            }
            return result;
        }


        /// <summary>
        /// Creates the normalized sampling grid and flow scale the warp layers of the model take as inputs.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <returns>SampleGrid.</returns>
        private static SampleGrid CreateSampleGrid(int width, int height)
        {
            var size = width * height;
            var scaleX = 2f / (width - 1);
            var scaleY = 2f / (height - 1);
            var baseTensor = new Tensor<float>([1, 2, height, width]);
            var scaleTensor = new Tensor<float>([1, 2, height, width]);
            var baseSpan = baseTensor.Memory.Span;
            var scaleSpan = scaleTensor.Memory.Span;
            scaleSpan.Slice(0, size).Fill(scaleX);
            scaleSpan.Slice(size, size).Fill(scaleY);
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    baseSpan[y * width + x] = x * scaleX - 1f;
                    baseSpan[size + y * width + x] = y * scaleY - 1f;
                }
            }
            return new SampleGrid(width, height, baseTensor, scaleTensor);
        }


        /// <summary>
        /// Gets the interpolation timesteps.
        /// </summary>
        /// <param name="sourceIndex">Index of the current source frame, the interval is between it and the previous source frame.</param>
        /// <param name="multiplier">The multiplier.</param>
        /// <param name="extraFramePositions">The source frame positions that get an extra interpolated frame.</param>
        /// <returns>System.Single[].</returns>
        private static float[] GetTimesteps(int sourceIndex, int multiplier, int[] extraFramePositions)
        {
            return extraFramePositions.Contains(sourceIndex)
                ? GetFlowEstimationTimesteps(multiplier)
                : GetFlowEstimationTimesteps(multiplier - 1);
        }


        /// <summary>
        /// Gets the flow estimation timesteps.
        /// </summary>
        /// <param name="parts">The parts.</param>
        private static float[] GetFlowEstimationTimesteps(int parts)
        {
            float[] result = new float[parts];
            for (int i = 0; i < parts; i++)
            {
                result[i] = (i + 1) / (float)(parts + 1);
            }
            return result;
        }


        /// <summary>
        /// Gets the flow estimation key frames.
        /// </summary>
        /// <param name="frameCount">The frame count.</param>
        /// <param name="multiplier">The multiplier.</param>
        private static int[] GetFlowEstimationKeyFrames(int frameCount, int multiplier)
        {
            if (multiplier == 2)
                return [frameCount - 1];
            else if (multiplier == 3)
                return [0, frameCount / 2, frameCount - 1];
            return Enumerable.Range(0, multiplier)
                .Select(i => (int)Math.Round(i * (frameCount - 1) / (double)(multiplier - 1)))
                .Distinct()
                .ToArray();
        }


        /// <summary>
        /// Reports the progress.
        /// </summary>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="value">The value.</param>
        /// <param name="maximum">The maximum.</param>
        /// <param name="timestamp">The timestamp.</param>
        private static void ReportProgress(IProgress<RunProgress> progressCallback, int value, int maximum, long timestamp)
        {
            progressCallback?.Report(new RunProgress(value, maximum, timestamp));
        }


        /// <summary>
        /// Creates an InterpolationPipeline
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <returns>InterpolationPipeline.</returns>
        public static InterpolationPipeline Create(InterpolationConfig configuration)
        {
            return new InterpolationPipeline(configuration);
        }


        /// <summary>
        /// The warp sampling grid for a frame size.
        /// </summary>
        /// <param name="Width">The width.</param>
        /// <param name="Height">The height.</param>
        /// <param name="Base">The normalized base grid.</param>
        /// <param name="Scale">The pixel to normalized flow scale.</param>
        private sealed record SampleGrid(int Width, int Height, Tensor<float> Base, Tensor<float> Scale);
    }
}
