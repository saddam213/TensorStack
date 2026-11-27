// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using OpenCvSharp;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Common;
using TensorStack.Common.Tensor;
using TensorStack.Media.Audio;

namespace TensorStack.Media.Video
{
    /// <summary>
    /// Records camera frames in memory as JPEG, the frames are read back at a constant frame rate.
    /// Cameras send frames at an uneven rate that drops in low light, so each output frame is the recorded frame closest to its time.
    /// </summary>
    public sealed class CameraRecording
    {
        public const int DefaultQuality = 90;
        private const float DefaultFrameRate = 30f;
        private const float MinFrameRate = 1f;
        private const float MaxFrameRate = 60f;
        private const float FrameRateTolerance = 0.06f;
        private static readonly float[] StandardFrameRates = [5, 10, 12, 15, 20, 24, 25, 30, 50, 60];
        private readonly object _lock = new object();
        private readonly List<RecordedFrame> _frames = new List<RecordedFrame>();
        private readonly ImageEncodingParam[] _encodingOptions;
        private readonly bool _isMirrored;
        private int _width;
        private int _height;

        /// <summary>
        /// Initializes a new instance of the <see cref="CameraRecording"/> class.
        /// </summary>
        /// <param name="isMirrored">if set to <c>true</c> the frames are flipped left to right.</param>
        /// <param name="quality">The JPEG quality the frames are kept at, from 1 to 100.</param>
        public CameraRecording(bool isMirrored = false, int quality = DefaultQuality)
        {
            _isMirrored = isMirrored;
            _encodingOptions = [new ImageEncodingParam(ImwriteFlags.JpegQuality, Math.Clamp(quality, 1, 100))];
        }

        public int Width
        {
            get { lock (_lock) { return _width; } }
        }

        public int Height
        {
            get { lock (_lock) { return _height; } }
        }

        public int FrameCount
        {
            get { lock (_lock) { return _frames.Count; } }
        }

        /// <summary>
        /// Gets the duration, from the first frame to the end of the last frame.
        /// </summary>
        public TimeSpan Duration
        {
            get { lock (_lock) { return GetDuration(); } }
        }

        /// <summary>
        /// Gets the average frame rate the camera sent frames at, zero until two frames are recorded.
        /// </summary>
        public float FrameRate
        {
            get { lock (_lock) { return GetFrameRate(); } }
        }

        /// <summary>
        /// Gets the frame rate the recording is read back at when none is given, the standard frame rate closest to the rate the camera sent frames at.
        /// </summary>
        public float OutputFrameRate
        {
            get { lock (_lock) { return GetOutputFrameRate(); } }
        }


        /// <summary>
        /// Adds a frame to the recording, frames must be added in the order they were captured.
        /// </summary>
        /// <param name="frame">The frame, it is copied so can be disposed.</param>
        /// <exception cref="System.Exception">Failed to encode camera frame.</exception>
        public unsafe void Add(CameraFrame frame)
        {
            // Encode outside the lock
            byte[] data;
            fixed (byte* pixels = frame.Pixels)
            {
                using (var image = Mat.FromPixelData(frame.Height, frame.Width, MatType.CV_8UC3, (nint)pixels, frame.Stride))
                using (var mirrored = new Mat())
                {
                    if (_isMirrored)
                        Cv2.Flip(image, mirrored, FlipMode.Y);

                    if (!Cv2.ImEncode(".jpg", _isMirrored ? mirrored : image, out data, _encodingOptions))
                        throw new Exception("Failed to encode camera frame.");
                }
            }

            lock (_lock)
            {
                if (_frames.Count == 0)
                {
                    _width = frame.Width;
                    _height = frame.Height;
                }

                // Every frame of a video must be the same size
                if (frame.Width == _width && frame.Height == _height)
                    _frames.Add(new RecordedFrame(data, frame.Timestamp));
            }
        }


        /// <summary>
        /// Creates a VideoSequence (in-memory) from the recording, with the audio recorded over the same time.
        /// </summary>
        /// <param name="frameRate">The frame rate, zero for the frame rate of the camera.</param>
        /// <param name="frameCount">The exact number of frames, the last frame is repeated if the recording is shorter, zero for the length of the recording.</param>
        /// <param name="audio">The audio recorded with the frames, null for no audio.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">No frames were recorded.</exception>
        public VideoSequence ToSequence(float frameRate = 0, int frameCount = 0, AudioRecording audio = default, CancellationToken cancellationToken = default)
        {
            var recording = GetRecording(frameRate, frameCount);

            // Frames
            var result = new ImageTensor[recording.Indexes.Length];
            var workerCount = Math.Min(Environment.ProcessorCount, 8);
            Parallel.For(0, result.Length, new ParallelOptions { MaxDegreeOfParallelism = workerCount, CancellationToken = cancellationToken }, i =>
            {
                using (var image = Decode(recording.Frames[recording.Indexes[i]]))
                {
                    result[i] = image.ToTensor();
                }
            });

            // Result
            return new VideoSequence(result, recording.FrameRate, GetAudio(recording, audio));
        }


        /// <summary>
        /// Creates a VideoSequence (in-memory) from the recording asynchronously, with the audio recorded over the same time.
        /// </summary>
        /// <param name="frameRate">The frame rate, zero for the frame rate of the camera.</param>
        /// <param name="frameCount">The exact number of frames, the last frame is repeated if the recording is shorter, zero for the length of the recording.</param>
        /// <param name="audio">The audio recorded with the frames, null for no audio.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">No frames were recorded.</exception>
        public Task<VideoSequence> ToSequenceAsync(float frameRate = 0, int frameCount = 0, AudioRecording audio = default, CancellationToken cancellationToken = default)
        {
            return Task.Run(() => ToSequence(frameRate, frameCount, audio, cancellationToken), cancellationToken);
        }


        /// <summary>
        /// Saves the recording to a video file, with the audio recorded over the same time.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <param name="frameRate">The frame rate, zero for the frame rate of the camera.</param>
        /// <param name="frameCount">The exact number of frames, the last frame is repeated if the recording is shorter, zero for the length of the recording.</param>
        /// <param name="audio">The audio recorded with the frames, null for no audio.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">No frames were recorded.</exception>
        public async Task SaveAsync(string filename, float frameRate = 0, int frameCount = 0, AudioRecording audio = default, CancellationToken cancellationToken = default)
        {
            var audioFile = default(string);
            try
            {
                // Audio, ffmpeg reads the frames from its input so the audio goes in a temporary file
                var recording = GetRecording(frameRate, frameCount);
                var audioTensor = GetAudio(recording, audio);
                if (audioTensor != null)
                {
                    audioFile = MediaManager.GetTempFileName("wav");
                    await AudioManager.WriteAudioAsync(audioFile, audioTensor, cancellationToken);
                }

                // Frames, piped to ffmpeg as they are decoded so no pixels are converted here
                await VideoFileWriter.WriteAsync(filename, "bgr24", recording.Width, recording.Height, recording.FrameRate, inputStream => WriteFramesAsync(inputStream, recording, cancellationToken), audioSourceFile: audioFile, cancellationToken: cancellationToken);
            }
            finally
            {
                FileHelper.QueueDeleteFile(audioFile);
            }
        }


        /// <summary>
        /// Writes the output frames to the stream as BGR24.
        /// </summary>
        /// <param name="stream">The stream.</param>
        /// <param name="recording">The recording.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The number of frames written.</returns>
        private static async Task<int> WriteFramesAsync(Stream stream, Recording recording, CancellationToken cancellationToken)
        {
            // Decode on the thread pool
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);

            var frameIndex = -1;
            var buffer = new byte[checked(recording.Width * recording.Height * CameraFrame.BytesPerPixel)];
            foreach (var index in recording.Indexes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // A frame is repeated when the camera was slower than the frame rate
                if (index != frameIndex)
                {
                    frameIndex = index;
                    using (var image = Decode(recording.Frames[index]))
                    {
                        CopyPixels(image, buffer, recording.Width, recording.Height);
                    }
                }

                await stream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            }
            return recording.Indexes.Length;
        }


        /// <summary>
        /// Copies the pixels of a BGR24 image to a buffer with no row padding.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="buffer">The buffer.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <exception cref="System.Exception">The recorded frame is not the size of the recording.</exception>
        private static unsafe void CopyPixels(Mat image, byte[] buffer, int width, int height)
        {
            if (image.Cols != width || image.Rows != height || image.Channels() != CameraFrame.BytesPerPixel)
                throw new Exception("The recorded frame is not the size of the recording.");

            var stride = width * CameraFrame.BytesPerPixel;
            var sourceStride = image.Step();
            var source = image.DataPointer;
            fixed (byte* destination = buffer)
            {
                for (int y = 0; y < height; y++)
                {
                    Buffer.MemoryCopy(source + y * sourceStride, destination + (long)y * stride, stride, stride);
                }
            }
        }


        /// <summary>
        /// Gets the recorded frames and the frame each output frame is taken from at the frame rate.
        /// </summary>
        /// <param name="frameRate">The frame rate, zero for the frame rate of the camera.</param>
        /// <param name="frameCount">The exact number of frames, zero for the length of the recording.</param>
        /// <exception cref="System.Exception">No frames were recorded.</exception>
        private Recording GetRecording(float frameRate, int frameCount)
        {
            lock (_lock)
            {
                if (_frames.Count == 0)
                    throw new Exception("No frames were recorded.");

                var frames = _frames.ToArray();
                var outputRate = frameRate > 0 ? frameRate : GetOutputFrameRate();
                var outputCount = frameCount > 0 ? frameCount : Math.Max(1, (int)Math.Round(GetDuration().TotalSeconds * outputRate));
                var indexes = new int[outputCount];
                var startTimestamp = frames[0].Timestamp;
                var frameIndex = 0;
                for (int i = 0; i < indexes.Length; i++)
                {
                    // The recorded frame closest to the time of the output frame
                    var timestamp = startTimestamp + i / (double)outputRate * Stopwatch.Frequency;
                    while (frameIndex + 1 < frames.Length && Math.Abs(frames[frameIndex + 1].Timestamp - timestamp) <= Math.Abs(frames[frameIndex].Timestamp - timestamp))
                    {
                        frameIndex++;
                    }
                    indexes[i] = frameIndex;
                }
                return new Recording(frames, indexes, outputRate, _width, _height);
            }
        }


        /// <summary>
        /// Gets the audio for the time of the output frames, null if there is none.
        /// </summary>
        /// <param name="recording">The recording.</param>
        /// <param name="audio">The audio recorded with the frames, null for no audio.</param>
        private static AudioTensor GetAudio(Recording recording, AudioRecording audio)
        {
            if (audio == null)
                return null;

            var startTimestamp = recording.Frames[0].Timestamp;
            var endTimestamp = startTimestamp + (long)Math.Round(recording.Indexes.Length / (double)recording.FrameRate * Stopwatch.Frequency);
            return audio.GetAudio(startTimestamp, endTimestamp);
        }


        /// <summary>
        /// Gets the frame rate the recording is read back at when none is given, the standard frame rate closest to the rate the camera sent frames at.
        /// </summary>
        private float GetOutputFrameRate()
        {
            var frameRate = GetFrameRate();
            if (frameRate <= 0)
                return DefaultFrameRate;

            // Cameras send frames at a standard rate, the measured rate is a little off it
            var standardRate = StandardFrameRates.MinBy(x => Math.Abs(x - frameRate));
            if (Math.Abs(standardRate - frameRate) <= standardRate * FrameRateTolerance)
                return standardRate;

            return Math.Clamp(MathF.Round(frameRate), MinFrameRate, MaxFrameRate);
        }


        /// <summary>
        /// Gets the average frame rate the camera sent frames at, zero until two frames are recorded.
        /// </summary>
        private float GetFrameRate()
        {
            if (_frames.Count < 2)
                return 0;

            var elapsed = Stopwatch.GetElapsedTime(_frames[0].Timestamp, _frames[^1].Timestamp);
            return elapsed > TimeSpan.Zero ? (float)((_frames.Count - 1) / elapsed.TotalSeconds) : 0;
        }


        /// <summary>
        /// Gets the duration, from the first frame to the end of the last frame.
        /// </summary>
        private TimeSpan GetDuration()
        {
            if (_frames.Count == 0)
                return TimeSpan.Zero;

            var frameRate = GetFrameRate();
            if (frameRate <= 0)
                return TimeSpan.FromSeconds(1 / DefaultFrameRate);

            return TimeSpan.FromSeconds(_frames.Count / frameRate);
        }


        /// <summary>
        /// Decodes a recorded frame.
        /// </summary>
        /// <param name="frame">The frame.</param>
        /// <exception cref="System.Exception">Failed to decode camera frame.</exception>
        private static Mat Decode(RecordedFrame frame)
        {
            var image = Cv2.ImDecode(frame.Data, ImreadModes.Color);
            if (image.Empty())
            {
                image.Dispose();
                throw new Exception("Failed to decode camera frame.");
            }
            return image;
        }


        /// <summary>
        /// A frame of the recording.
        /// </summary>
        /// <param name="Data">The JPEG data.</param>
        /// <param name="Timestamp">The <see cref="Stopwatch"/> timestamp the frame was captured.</param>
        private readonly record struct RecordedFrame(byte[] Data, long Timestamp);

        /// <summary>
        /// The recorded frames and the frame each output frame is taken from.
        /// </summary>
        /// <param name="Frames">The recorded frames.</param>
        /// <param name="Indexes">The index of the recorded frame of each output frame.</param>
        /// <param name="FrameRate">The output frame rate.</param>
        /// <param name="Width">The frame width.</param>
        /// <param name="Height">The frame height.</param>
        private sealed record Recording(RecordedFrame[] Frames, int[] Indexes, float FrameRate, int Width, int Height);
    }
}
