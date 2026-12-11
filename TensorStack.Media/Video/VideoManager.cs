// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;
using TensorStack.Media.Audio;

namespace TensorStack.Media.Video
{
    public static class VideoManager
    {
        private const int MaxSkipFrames = 250;

        /// <summary>
        /// Load the video information.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="thumbSize">Size of the thumb (largest side).</param>
        /// <param name="thumbPos">The seek position % to capture the thumbnail.</param>
        /// <returns>VideoInfo.</returns>
        /// <exception cref="System.Exception">Failed to open video file.</exception>
        /// <exception cref="System.Exception">Failed to read video frame.</exception>
        public static VideoInfo LoadVideoInfo(string filename, int thumbSize = 100, float thumbPos = 0.10f)
        {
            using (var videoStream = File.OpenRead(filename))
            using (var videoReader = OpenVideo(videoStream))
            {
                if (!videoReader.IsOpened())
                    throw new Exception("Failed to open video file.");

                // Seek to n% for thumbnail
                var totalFrames = GetFrameCount(videoReader, filename);
                var targetFrame = (int)Math.Clamp(totalFrames * thumbPos, 0, totalFrames - 1);
                videoReader.Set(VideoCaptureProperties.PosFrames, targetFrame);

                using (var thumbFrame = new Mat())
                {
                    if (!videoReader.Read(thumbFrame) || thumbFrame.Empty())
                        throw new Exception("Failed to read video frame.");

                    Cv2.Resize(thumbFrame, thumbFrame, GetNewVideoSize(thumbSize, default, thumbFrame.Size(), ResizeMode.Crop));
                    return new VideoInfo
                    {
                        FileName = filename,
                        Width = videoReader.FrameWidth,
                        Height = videoReader.FrameHeight,
                        FrameRate = (float)videoReader.Fps,
                        FrameCount = totalFrames,
                        Thumbnail = thumbFrame.ToTensor(),
                        VideoCodec = videoReader.FourCC,
                        Audio = AudioManager.LoadInfo(filename)
                    };
                }
            }
        }


        /// <summary>
        /// Load the video information.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="thumbSize">Size of the thumb (largest side).</param>
        /// <param name="thumbPos">The seek position % to capture the thumbnail.</param>
        /// <returns>VideoInfo.</returns>
        /// <exception cref="System.Exception">Failed to open video file.</exception>
        /// <exception cref="System.Exception">Failed to read video frame.</exception>
        public static Task<VideoInfo> LoadVideoInfoAsync(string filename, int thumbSize = 100, float thumbPos = 0.10f)
        {
            return Task.Run(() => LoadVideoInfo(filename, thumbSize, thumbPos));
        }


        /// <summary>
        /// Loads a VideoSequence from file.
        /// </summary>
        /// <param name="videoFile">The video file.</param>
        /// <param name="widthOverride">The width.</param>
        /// <param name="heightOverride">The height.</param>
        ///  <param name="frameRateOverride">The frame rate.</param>
        /// <returns>VideoSequence.</returns>
        public static VideoSequence LoadVideoSequence(string videoFile, int? widthOverride = default, int? heightOverride = default, float? frameRateOverride = default, ResizeMode resizeMode = ResizeMode.Crop)
        {
            var audioTensor = default(AudioTensor);
            var audioInfo = AudioManager.LoadInfo(videoFile);
            if (audioInfo != null)
            {
                audioTensor = AudioManager.LoadTensor(videoFile, sampleRate: audioInfo.SampleRate, channels: audioInfo.Channels);
            }
            return ReadVideoSequence(videoFile, audioTensor, widthOverride, heightOverride, frameRateOverride, resizeMode);
        }


        /// <summary>
        /// Loads the VideoSequence from file asynchronous.
        /// </summary>
        /// <param name="videoFile">The video file.</param>
        /// <param name="frameRate">The frame rate.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>Task&lt;VideoSequence&gt;.</returns>
        public static async Task<VideoSequence> LoadVideoSequenceAsync(string videoFile, int? widthOverride = default, int? heightOverride = default, float? frameRateOverride = default, ResizeMode resizeMode = ResizeMode.Crop, CancellationToken cancellationToken = default)
        {
            var audioTensor = default(AudioTensor);
            var audioInfo = await AudioManager.LoadInfoAsync(videoFile, cancellationToken);
            if (audioInfo != null)
            {
                audioTensor = await AudioManager.LoadTensorAsync(videoFile, sampleRate: audioInfo.SampleRate, channels: audioInfo.Channels, cancellationToken: cancellationToken);
            }
            return await Task.Run(() => ReadVideoSequence(videoFile, audioTensor, widthOverride, heightOverride, frameRateOverride, resizeMode, cancellationToken));
        }


        /// <summary>
        /// Writes the video stream to file, H.264 with the first encoder that works (hardware first), the audio track is added in the same pass.
        /// </summary>
        /// <param name="videoFile">The video file.</param>
        /// <param name="videoFrames">The video frames, every frame must be the same size.</param>
        /// <param name="widthOverride">The output width, the frames are scaled.</param>
        /// <param name="heightOverride">The output height, the frames are scaled.</param>
        /// <param name="frameRateOverride">The frame rate, null for the frame rate of the first frame.</param>
        /// <param name="audioSourceFile">The audio or video file to take the audio track from, fitted to the video length, null for no audio.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static async Task WriteVideoStreamAsync(string videoFile, IAsyncEnumerable<VideoFrame> videoFrames, int? widthOverride = null, int? heightOverride = null, float? frameRateOverride = null, string audioSourceFile = null, CancellationToken cancellationToken = default)
        {
            await VideoFileWriter.WriteAsync(videoFile, videoFrames, widthOverride, heightOverride, frameRateOverride, audioSourceFile, cancellationToken);
        }


        /// <summary>
        /// Processes the video stream to file with buffered read, process and write, the audio track is added in the same pass.
        /// </summary>
        /// <param name="videoFile">The video file.</param>
        /// <param name="videoFrames">The video frames.</param>
        /// <param name="frameProcessor">The frame processor.</param>
        /// <param name="readBuffer">The read buffer frame count.</param>
        /// <param name="writeBuffer">The write buffer frame count.</param>
        /// <param name="widthOverride">The output width, the frames are scaled.</param>
        /// <param name="heightOverride">The output height, the frames are scaled.</param>
        /// <param name="frameRateOverride">The frame rate, null for the frame rate of the first frame.</param>
        /// <param name="audioSourceFile">The audio or video file to take the audio track from, fitted to the video length, null for no audio.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static async Task WriteVideoStreamAsync(string videoFile, IAsyncEnumerable<VideoFrame> videoFrames, Func<VideoFrame, Task<VideoFrame>> frameProcessor, int readBuffer = 16, int writeBuffer = 16, int? widthOverride = null, int? heightOverride = null, float? frameRateOverride = null, string audioSourceFile = null, CancellationToken cancellationToken = default)
        {
            await WriteVideoFramesAsync(videoFile, videoFrames, frameProcessor, readBuffer, writeBuffer, widthOverride, heightOverride, frameRateOverride, audioSourceFile, cancellationToken);
        }


        /// <summary>
        /// Writes a clip of a video to a new video file, the audio of the same time is added in the same pass.
        /// The frames are read as pixels and piped to ffmpeg, none are converted to tensors.
        /// </summary>
        /// <param name="video">The video.</param>
        /// <param name="videoFile">The video file the clip is written to.</param>
        /// <param name="clip">The clip.</param>
        /// <param name="progress">Reports the number of frames written.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">Failed to read video frames.</exception>
        internal static async Task WriteClipAsync(VideoInputStream video, string videoFile, VideoClip clip, IProgress<int> progress = default, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(clip);
            var size = clip.GetSize(video.Width, video.Height);
            var frameRate = clip.GetFrameRate(video.FrameRate);

            // Audio, read from the video at the time of the first frame
            var audioSourceFile = clip.IsAudioEnabled && video.HasAudio ? video.SourceFile : null;
            var audioStart = TimeSpan.FromSeconds(Math.Max(0, clip.StartFrame) / (double)video.FrameRate);

            // Frames
            await VideoFileWriter.WriteAsync(videoFile, "bgr24", size.Width, size.Height, frameRate, inputStream => WriteClipFramesAsync(inputStream, video, clip, progress, cancellationToken), audioSourceFile: audioSourceFile, audioStart: audioStart, cancellationToken: cancellationToken);
        }


        /// <summary>
        /// Creates a clip of a VideoSequence (in-memory), the audio is cut to the time of the clip.
        /// </summary>
        /// <param name="video">The video.</param>
        /// <param name="clip">The clip.</param>
        /// <param name="progress">Reports the number of frames created.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">Failed to read video frames.</exception>
        internal static VideoSequence ReadClip(VideoSequence video, VideoClip clip, IProgress<int> progress = default, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(video);
            ArgumentNullException.ThrowIfNull(clip);
            var area = clip.GetCropArea(video.Width, video.Height);
            var size = clip.GetSize(video.Width, video.Height);
            var frameRate = clip.GetFrameRate(video.FrameRate);
            var frames = new ImageTensor[clip.GetFrameCount(video.FrameRate, video.FrameCount)];

            // Frames, each is its own tensor so a repeated frame can be changed without changing the others
            using (var frameReader = new VideoFrameReader(video))
            {
                for (int i = 0; i < frames.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var sourceFrame = clip.GetSourceFrame(i, video.FrameRate, video.FrameCount);
                    frames[i] = frameReader.ReadTensor(sourceFrame, area.X, area.Y, area.Width, area.Height, size.Width, size.Height)
                        ?? throw new Exception("Failed to read video frames.");
                    progress?.Report(i + 1);
                }
            }

            // Audio, none when the clip starts after the audio ends
            var audio = default(AudioTensor);
            var startSeconds = Math.Max(0, clip.StartFrame) / (double)video.FrameRate;
            if (clip.IsAudioEnabled && video.Audio != null && startSeconds < video.Audio.Duration.TotalSeconds)
                audio = video.Audio.GetSequence((float)startSeconds, frames.Length / frameRate);

            // Result
            return new VideoSequence(frames, frameRate, audio);
        }


        /// <summary>
        /// Writes the frames of a clip to the stream as BGR24.
        /// </summary>
        /// <param name="stream">The stream.</param>
        /// <param name="video">The video.</param>
        /// <param name="clip">The clip.</param>
        /// <param name="progress">Reports the number of frames written.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The number of frames written.</returns>
        /// <exception cref="System.Exception">Failed to read video frames.</exception>
        private static async Task<int> WriteClipFramesAsync(Stream stream, VideoInputStream video, VideoClip clip, IProgress<int> progress, CancellationToken cancellationToken)
        {
            // Decode on the thread pool
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

            var area = clip.GetCropArea(video.Width, video.Height);
            var size = clip.GetSize(video.Width, video.Height);
            var frameCount = clip.GetFrameCount(video.FrameRate, video.FrameCount);
            var buffer = new byte[checked(size.Width * size.Height * VideoFrameReader.BytesPerPixel)];
            using (var frameReader = new VideoFrameReader(video))
            {
                var frameIndex = -1;
                for (int i = 0; i < frameCount; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    // A frame is repeated when the clip has a higher frame rate than the video, runs past its end or the frame can't be read
                    var sourceFrame = clip.GetSourceFrame(i, video.FrameRate, video.FrameCount);
                    if (sourceFrame != frameIndex)
                    {
                        if (frameReader.ReadFrame(sourceFrame, area.X, area.Y, area.Width, area.Height, size.Width, size.Height, buffer))
                            frameIndex = sourceFrame;
                        else if (frameIndex < 0)
                            throw new Exception("Failed to read video frames.");
                    }

                    await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
                    progress?.Report(i + 1);
                }
            }
            return frameCount;
        }


        /// <summary>
        /// Get video stream as an asynchronous operation.
        /// </summary>
        /// <param name="videoFile">The video file.</param>
        /// <param name="frameRateOverride">The frame rate override.</param>
        /// <param name="widthOverride">The width override.</param>
        /// <param name="heightOverride">The height override.</param>
        /// <param name="resizeMode">The resize mode.</param>
        /// <param name="startFrameIndex">The first frame index.</param>
        /// <param name="endFrameIndex">The end frame index, exclusive, null to read to the end.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <exception cref="System.Exception">Failed to open video file.</exception>
        internal static async IAsyncEnumerable<VideoFrame> ReadStreamAsync(string videoFile, float? frameRateOverride = default, int? widthOverride = default, int? heightOverride = default, ResizeMode resizeMode = ResizeMode.Stretch, int startFrameIndex = 0, int? endFrameIndex = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            using (var videoStream = File.OpenRead(videoFile))
            using (var videoReader = OpenVideo(videoStream))
            {
                if (!videoReader.IsOpened())
                    throw new Exception("Failed to open video file.");

                var sourceFps = (float)videoReader.Fps;
                var targetFps = frameRateOverride ?? sourceFps;
                var step = sourceFps / targetFps;
                var videoSize = new Size(videoReader.FrameWidth, videoReader.FrameHeight);
                var videoNewSize = GetNewVideoSize(widthOverride, heightOverride, videoSize, resizeMode);
                var videoCropSize = GetCropVideoSize(widthOverride, heightOverride, videoNewSize, resizeMode);
                var currentOutputIndex = startFrameIndex;
                var lastReadRawFrame = -1;
                var isResized = videoSize != videoNewSize;
                using (var frame = new Mat())
                using (var resized = new Mat())
                {
                    while (true)
                    {
                        // Decode on the thread pool, each MoveNextAsync resumes on the caller's context
                        await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
                        cancellationToken.ThrowIfCancellationRequested();
                        if (endFrameIndex.HasValue && currentOutputIndex >= endFrameIndex.Value)
                            break;

                        var targetRawFrame = (int)Math.Round(currentOutputIndex * step);
                        if (targetRawFrame != lastReadRawFrame)
                        {
                            // Skip forward by decoding, seek only backward or for long jumps
                            var skipFrames = targetRawFrame - lastReadRawFrame - 1;
                            if (skipFrames < 0 || skipFrames > MaxSkipFrames)
                                videoReader.PosFrames = targetRawFrame;
                            else
                                for (int i = 0; i < skipFrames && videoReader.Grab(); i++) { }

                            videoReader.Read(frame);
                            lastReadRawFrame = targetRawFrame;
                            if (frame.Empty())
                                break;

                            if (isResized)
                                Cv2.Resize(frame, resized, videoNewSize);
                        }

                        if (frame.Empty())
                            break;

                        yield return new VideoFrame(currentOutputIndex, (isResized ? resized : frame).ToTensor(videoCropSize), targetFps);
                        currentOutputIndex++;
                    }
                }
            }
        }


        /// <summary>
        /// Creates a new VideoSequence (in-memory)
        /// </summary>
        /// <param name="videoFile">The video file.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="frameRate">The frame rate.</param>
        /// <param name="resizeMode">The resize mode.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>VideoSequence.</returns>
        /// <exception cref="System.Exception">Failed to open video file.</exception>
        internal static VideoSequence ReadVideoSequence(string videoFile, AudioTensor audio = null, int? widthOverride = default, int? heightOverride = default, float? frameRateOverride = default, ResizeMode resizeMode = ResizeMode.Stretch, CancellationToken cancellationToken = default)
        {
            using (var videoStream = File.OpenRead(videoFile))
            using (var videoReader = OpenVideo(videoStream))
            {
                if (!videoReader.IsOpened())
                    throw new Exception("Failed to open video file.");

                var frameCount = 0;
                var frames = new List<Mat>();
                var videoSize = new Size(videoReader.FrameWidth, videoReader.FrameHeight);
                var videoNewSize = GetNewVideoSize(widthOverride, heightOverride, videoSize, resizeMode);
                var videoCropSize = GetCropVideoSize(widthOverride, heightOverride, videoNewSize, resizeMode);
                var videoframeRate = GetVideoFrameRate(videoReader.Fps, frameRateOverride);

                // Source frames per output frame, a fractional step keeps the duration (30 to 24 fps keeps 4 frames in 5)
                var frameStep = videoReader.Fps / videoframeRate;
                var nextFrame = 0d;
                using (var frame = new Mat())
                {
                    while (true)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!videoReader.Read(frame) || frame.Empty())
                            break;

                        if (frameCount >= (int)Math.Round(nextFrame))
                        {
                            if (videoSize != videoNewSize)
                            {
                                var resized = new Mat();
                                Cv2.Resize(frame, resized, videoNewSize);
                                frames.Add(resized);
                            }
                            else
                            {
                                frames.Add(frame.Clone());
                            }
                            nextFrame += frameStep;
                        }
                        frameCount++;
                    }
                }

                var result = new ImageTensor[frames.Count];
                var workerCount = Math.Min(Environment.ProcessorCount, 8);
                Parallel.For(0, frames.Count, new ParallelOptions { MaxDegreeOfParallelism = workerCount, CancellationToken = cancellationToken }, i =>
                {
                    using (frames[i])
                    {
                        result[i] = frames[i].ToTensor(videoCropSize);
                    }
                });
                return new VideoSequence(result, videoframeRate, audio);
            }
        }


        /// <summary>
        /// Gets the video frame rate.
        /// </summary>
        /// <param name="framerate">The framerate.</param>
        /// <param name="newFramerate">The new framerate.</param>
        /// <returns>System.Single.</returns>
        private static float GetVideoFrameRate(double framerate, float? newFramerate)
        {
            return (float)(newFramerate.HasValue ? Math.Min(newFramerate.Value, framerate) : framerate);
        }


        /// <summary>
        /// Gets the video size scaled to the aspect and ResizeMode
        /// </summary>
        /// <param name="cropWidth">Width of the crop.</param>
        /// <param name="cropHeight">Height of the crop.</param>
        /// <param name="currentSize">Size of the current.</param>
        /// <param name="resizeMode">The resize mode.</param>
        /// <returns>Size.</returns>
        private static Size GetNewVideoSize(int? cropWidth, int? cropHeight, Size currentSize, ResizeMode resizeMode)
        {
            var width = cropWidth.NullIfZero();
            var height = cropHeight.NullIfZero();
            if (!width.HasValue && !height.HasValue)
                return currentSize;

            if (resizeMode == ResizeMode.Stretch)
            {
                if (width.HasValue && height.HasValue)
                    return new Size(width.Value, height.Value);
                if (width.HasValue)
                    return new Size(width.Value, currentSize.Height);
                if (height.HasValue)
                    return new Size(currentSize.Width, height.Value);
            }

            // Rounded and never below the target, a truncated size can be one pixel short of the crop
            if (width.HasValue && height.HasValue)
            {
                var scale = Math.Max((double)width.Value / currentSize.Width, (double)height.Value / currentSize.Height);
                return new Size(Math.Max(width.Value, (int)Math.Round(currentSize.Width * scale)), Math.Max(height.Value, (int)Math.Round(currentSize.Height * scale)));
            }
            else if (width.HasValue)
            {
                var scaleX = (double)width.Value / currentSize.Width;
                return new Size(width.Value, Math.Max(1, (int)Math.Round(currentSize.Height * scaleX)));
            }
            else if (height.HasValue)
            {
                var scaleY = (double)height.Value / currentSize.Height;
                return new Size(Math.Max(1, (int)Math.Round(currentSize.Width * scaleY)), height.Value);
            }
            return currentSize;
        }


        /// <summary>
        /// Gets the size of the crop video.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="currentSize">Size of the current.</param>
        /// <param name="resizeMode">The resize mode.</param>
        /// <returns>Size.</returns>
        private static Size GetCropVideoSize(int? cropWidth, int? cropHeight, Size currentSize, ResizeMode resizeMode)
        {
            var cropSize = default(Size);
            if (resizeMode == ResizeMode.Crop)
            {
                var width = cropWidth.NullIfZero();
                var height = cropHeight.NullIfZero();
                if (width.HasValue || height.HasValue)
                {
                    if (width.HasValue && height.HasValue)
                        cropSize = new Size(width.Value, height.Value);
                    else if (width.HasValue)
                        cropSize = new Size(width.Value, currentSize.Height);
                    else if (height.HasValue)
                        cropSize = new Size(currentSize.Width, height.Value);
                }
            }
            return cropSize;
        }


        /// <summary>
        /// Reads, processes and writes frames with buffering, a failure in any stage cancels the others.
        /// </summary>
        /// <param name="videoOutputFile">The output video file.</param>
        /// <param name="videoFrames">The video frames.</param>
        /// <param name="frameProcessor">The frame processor.</param>
        /// <param name="readBuffer">The read buffer.</param>
        /// <param name="writeBuffer">The write buffer.</param>
        /// <param name="widthOverride">The output width override.</param>
        /// <param name="heightOverride">The output height override.</param>
        /// <param name="frameRateOverride">The output frame rate override.</param>
        /// <param name="audioSourceFile">The audio source file, null for no audio.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static async Task WriteVideoFramesAsync(string videoOutputFile, IAsyncEnumerable<VideoFrame> videoFrames, Func<VideoFrame, Task<VideoFrame>> frameProcessor, int readBuffer, int writeBuffer, int? widthOverride, int? heightOverride, float? frameRateOverride, string audioSourceFile, CancellationToken cancellationToken)
        {
            using (var stageCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                var stageToken = stageCancellation.Token;
                var readChannel = Channel.CreateBounded<VideoFrame>(readBuffer);
                var writeChannel = Channel.CreateBounded<VideoFrame>(writeBuffer);

                // Runs a stage, a failure cancels the other stages so none is left waiting on a full channel
                async Task RunStageAsync(Func<Task> stage)
                {
                    try
                    {
                        await stage();
                    }
                    catch (Exception)
                    {
                        stageCancellation.Cancel();
                        throw;
                    }
                }

                // Read frames
                var readerTask = Task.Run(() => RunStageAsync(async () =>
                {
                    await foreach (var frame in videoFrames.WithCancellation(stageToken))
                    {
                        await readChannel.Writer.WriteAsync(frame, stageToken);
                    }
                    readChannel.Writer.Complete();
                }), stageToken);

                // Process frames
                var processTask = Task.Run(() => RunStageAsync(async () =>
                {
                    await foreach (var frame in readChannel.Reader.ReadAllAsync(stageToken))
                    {
                        var processedFrame = await frameProcessor(frame);
                        await writeChannel.Writer.WriteAsync(processedFrame, stageToken);
                    }
                    writeChannel.Writer.Complete();
                }), stageToken);

                // Write frames
                var writeFrames = writeChannel.Reader.ReadAllAsync(stageToken);
                var writerTask = RunStageAsync(() => VideoFileWriter.WriteAsync(videoOutputFile, writeFrames, widthOverride, heightOverride, frameRateOverride, audioSourceFile, stageToken));

                // Result, the stage that failed first is reported, not the stages it cancelled
                var stages = new[] { readerTask, processTask, writerTask };
                try
                {
                    await Task.WhenAll(stages);
                }
                catch (Exception)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var failure = stages
                        .Where(x => x.IsFaulted)
                        .Select(x => x.Exception.InnerException)
                        .FirstOrDefault(x => x is not OperationCanceledException);
                    if (failure != null)
                        ExceptionDispatchInfo.Capture(failure).Throw();

                    throw;
                }
            }
        }


        /// <summary>
        /// Converts Matrix to Tensor.
        /// </summary>
        /// <param name="matrix">The matrix.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        internal static unsafe ImageTensor ToTensor(this Mat matrix, Size cropSize = default)
        {
            int cropX = 0;
            int cropY = 0;
            int height = matrix.Rows;
            int width = matrix.Cols;
            if (cropSize != default)
            {
                // Center crop each axis, never larger than the matrix
                var cropWidth = Math.Min(cropSize.Width, width);
                var cropHeight = Math.Min(cropSize.Height, height);
                cropX = (width - cropWidth) / 2;
                cropY = (height - cropHeight) / 2;
                width = cropWidth;
                height = cropHeight;
            }

            var srcStride = matrix.Step();
            var source = (nint)matrix.DataPointer;
            var pixelCount = width * height;
            var imageTensor = new ImageTensor(height, width, uninitialized: true);
            var data = imageTensor.Memory;
            Parallel.For(0, height, y =>
            {
                var span = data.Span;
                var r = span.Slice(0, pixelCount);
                var g = span.Slice(pixelCount, pixelCount);
                var b = span.Slice(pixelCount * 2, pixelCount);
                var a = span.Slice(pixelCount * 3, pixelCount);
                var dst = y * width;
                var src = (byte*)source + ((y + cropY) * srcStride) + (cropX * 3);
                for (int x = 0; x < width; x++, dst++)
                {
                    b[dst] = src[0].NormalizeToFloat();
                    g[dst] = src[1].NormalizeToFloat();
                    r[dst] = src[2].NormalizeToFloat();
                    a[dst] = 1.0f;
                    src += 3;
                }
            });
            return imageTensor;
        }


        /// <summary>
        /// Opens the video from a stream, the string constructor passes the path as ANSI so non-ANSI paths fail.
        /// </summary>
        /// <param name="videoStream">The video file stream, kept open while the capture is used.</param>
        internal static VideoCapture OpenVideo(Stream videoStream)
        {
            MediaManager.ConfigureOpenCv();
            return new VideoCapture(videoStream, VideoCaptureAPIs.FFMPEG, Array.Empty<int>());
        }


        /// <summary>
        /// Gets the frame count, counted by decoding when the container has no duration (OpenCV reports zero or negative).
        /// </summary>
        /// <param name="videoReader">The video reader.</param>
        /// <param name="filename">The filename, opened again to count the frames.</param>
        private static int GetFrameCount(VideoCapture videoReader, string filename)
        {
            var frameCount = videoReader.Get(VideoCaptureProperties.FrameCount);
            if (frameCount > 0 && frameCount < int.MaxValue)
                return (int)frameCount;

            // Unknown, count the frames with a second reader so this one stays at the start
            var count = 0;
            using (var countStream = File.OpenRead(filename))
            using (var countReader = OpenVideo(countStream))
            {
                while (countReader.Grab())
                    count++;
            }
            return Math.Max(1, count);
        }


        /// <summary>
        /// Null if zero.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>System.Nullable&lt;System.Int32&gt;.</returns>
        internal static int? NullIfZero(this int? value)
        {
            if (value.HasValue && value.Value == 0)
                return null;

            return value;
        }
    }
}
