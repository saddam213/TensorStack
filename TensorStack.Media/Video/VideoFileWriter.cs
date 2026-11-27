// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Common;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;
using TensorStack.Media.Audio;
using static TensorStack.Media.MediaManager;

namespace TensorStack.Media.Video
{
    /// <summary>
    /// Writes video files with ffmpeg, frames are piped as raw RGBA and the audio track is added in the same pass.
    /// The encoder is the first that works at the output size: NVIDIA, AMD and Intel hardware H.264, then OpenH264 and MPEG-4 Part 2 (no size limit).
    /// </summary>
    internal static class VideoFileWriter
    {
        private static readonly VideoEncoder[] _encoders;
        private static readonly ConcurrentDictionary<(int Width, int Height), VideoEncoder> _encoderCache;
        private static readonly SemaphoreSlim _encoderLock;

        /// <summary>
        /// Initializes the <see cref="VideoFileWriter"/> class.
        /// </summary>
        static VideoFileWriter()
        {
            _encoderCache = new ConcurrentDictionary<(int, int), VideoEncoder>();
            _encoderLock = new SemaphoreSlim(1, 1);
            _encoders =
            [
                new VideoEncoder("h264_nvenc", (w, h) => "-preset p5 -rc vbr -cq 20 -b:v 0"),
                new VideoEncoder("h264_amf", (w, h) => "-quality quality -rc cqp -qp_i 20 -qp_p 22"),
                new VideoEncoder("h264_qsv", (w, h) => "-global_quality 22"),
                new VideoEncoder("libopenh264", (w, h) => $"-b:v {GetBitrate(w, h)}"),
                new VideoEncoder("mpeg4", (w, h) => "-q:v 3")
            ];
        }


        /// <summary>
        /// Writes the video frames to file.
        /// </summary>
        /// <param name="videoFile">The video file.</param>
        /// <param name="videoFrames">The video frames, every frame must be the same size.</param>
        /// <param name="widthOverride">The output width, the frames are scaled, null for the frame width.</param>
        /// <param name="heightOverride">The output height, the frames are scaled, null for the frame height.</param>
        /// <param name="frameRateOverride">The frame rate, null for the frame rate of the first frame.</param>
        /// <param name="audioSourceFile">The audio or video file to take the audio track from, fitted to the video length, null for no audio.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">No frames to write.</exception>
        /// <exception cref="System.Exception">Frame size changed</exception>
        public static async Task WriteAsync(string videoFile, IAsyncEnumerable<VideoFrame> videoFrames, int? widthOverride = default, int? heightOverride = default, float? frameRateOverride = default, string audioSourceFile = default, CancellationToken cancellationToken = default)
        {
            await using (var enumerator = videoFrames.GetAsyncEnumerator(cancellationToken))
            {
                if (!await enumerator.MoveNextAsync())
                    throw new Exception("No frames to write.");

                // Frames
                var firstFrame = enumerator.Current;
                var width = firstFrame.Width;
                var height = firstFrame.Height;
                var frameRate = frameRateOverride ?? firstFrame.SourceFrameRate;
                await WriteAsync(videoFile, "rgba", width, height, frameRate, async inputStream =>
                {
                    var frameCount = 0;
                    var buffer = new byte[checked(width * height * 4)];
                    await WriteFrameAsync(inputStream, firstFrame.Frame, buffer, cancellationToken);
                    frameCount++;
                    while (await enumerator.MoveNextAsync())
                    {
                        var frame = enumerator.Current.Frame;
                        if (frame.Width != width || frame.Height != height)
                            throw new Exception($"Frame size changed from {width}x{height} to {frame.Width}x{frame.Height}, every frame must be the same size.");

                        await WriteFrameAsync(inputStream, frame, buffer, cancellationToken);
                        frameCount++;
                    }
                    return frameCount;
                }, widthOverride, heightOverride, audioSourceFile, cancellationToken: cancellationToken);
            }
        }


        /// <summary>
        /// Writes raw video frames to file, for frames that are already in a pixel format ffmpeg reads.
        /// </summary>
        /// <param name="videoFile">The video file.</param>
        /// <param name="pixelFormat">The ffmpeg pixel format of the frames (rgba, bgr24 etc).</param>
        /// <param name="width">The frame width.</param>
        /// <param name="height">The frame height.</param>
        /// <param name="frameRate">The frame rate.</param>
        /// <param name="frameWriter">Writes every frame to the ffmpeg input stream and returns the number of frames written.</param>
        /// <param name="widthOverride">The output width, the frames are scaled, null for the frame width.</param>
        /// <param name="heightOverride">The output height, the frames are scaled, null for the frame height.</param>
        /// <param name="audioSourceFile">The audio or video file to take the audio track from, fitted to the video length, null for no audio.</param>
        /// <param name="audioStart">The time in the audio source the audio track starts at.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public static async Task WriteAsync(string videoFile, string pixelFormat, int width, int height, float frameRate, Func<Stream, Task<int>> frameWriter, int? widthOverride = default, int? heightOverride = default, string audioSourceFile = default, TimeSpan audioStart = default, CancellationToken cancellationToken = default)
        {
            // Size, yuv420p needs an even width and height
            var outputWidth = ToEven(widthOverride.NullIfZero() ?? width);
            var outputHeight = ToEven(heightOverride.NullIfZero() ?? height);

            // Encoder
            var encoder = await GetEncoderAsync(outputWidth, outputHeight, cancellationToken);
            var audio = await GetAudioArgumentsAsync(audioSourceFile, audioStart, cancellationToken);
            var scale = outputWidth != width || outputHeight != height ? $"-vf scale={outputWidth}:{outputHeight}" : string.Empty;
            var arguments = string.Create(CultureInfo.InvariantCulture, $"-hide_banner -loglevel error -f rawvideo -pix_fmt {pixelFormat} -video_size {width}x{height} -framerate {frameRate} -i pipe:0 {audio.Input} -map 0:v:0 {audio.Map} {scale} -c:v {encoder.Name} {encoder.GetArguments(outputWidth, outputHeight)} -pix_fmt yuv420p {audio.Codec} -movflags +faststart -y \"{videoFile}\"");

            // Frames, a failed or cancelled write removes the partial file
            try
            {
                var frameCount = 0;
                using (var process = CreateProcess(FFMpegPath, arguments))
                {
                    await RunAsync(process, async inputStream => frameCount = await frameWriter(inputStream), cancellationToken);
                }

                // Audio, -shortest overshoots piped frames so the file is trimmed to the frames written
                if (!string.IsNullOrEmpty(audio.Input))
                    await TrimAsync(videoFile, TimeSpan.FromSeconds(frameCount / frameRate), cancellationToken);
            }
            catch (Exception)
            {
                FileHelper.DeleteFile(videoFile);
                throw;
            }
        }


        /// <summary>
        /// Gets the first encoder that works at the size, the result is cached.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.Exception">No video encoder supports the size</exception>
        private static async Task<VideoEncoder> GetEncoderAsync(int width, int height, CancellationToken cancellationToken)
        {
            if (_encoderCache.TryGetValue((width, height), out var encoder))
                return encoder;

            await _encoderLock.WaitAsync(cancellationToken);
            try
            {
                if (_encoderCache.TryGetValue((width, height), out encoder))
                    return encoder;

                foreach (var candidate in _encoders)
                {
                    if (await IsEncoderSupportedAsync(candidate, width, height, cancellationToken))
                    {
                        _encoderCache[(width, height)] = candidate;
                        return candidate;
                    }
                }
                throw new Exception($"No video encoder supports {width}x{height}.");
            }
            finally
            {
                _encoderLock.Release();
            }
        }


        /// <summary>
        /// Determines whether the encoder works at the size, with the same arguments the video is written with.
        /// </summary>
        /// <param name="encoder">The encoder.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static async Task<bool> IsEncoderSupportedAsync(VideoEncoder encoder, int width, int height, CancellationToken cancellationToken)
        {
            try
            {
                await ExecuteFFMPEGAsync($"-f lavfi -i color=black:s={width}x{height}:r=25:d=0.2 -c:v {encoder.Name} {encoder.GetArguments(width, height)} -pix_fmt yuv420p -f null -", cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception)
            {
                return false;
            }
        }


        /// <summary>
        /// Gets the audio arguments, the audio is encoded as AAC and padded or trimmed to the video length.
        /// </summary>
        /// <param name="audioSourceFile">The audio source file, null for no audio.</param>
        /// <param name="audioStart">The time in the audio source the audio starts at.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <exception cref="System.IO.FileNotFoundException">Audio source not found</exception>
        private static async Task<(string Input, string Map, string Codec)> GetAudioArgumentsAsync(string audioSourceFile, TimeSpan audioStart, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(audioSourceFile))
                return (string.Empty, string.Empty, string.Empty);

            if (!File.Exists(audioSourceFile))
                throw new FileNotFoundException("Audio source not found", audioSourceFile);

            // No audio track, or none left after the start
            var audioInfo = await AudioManager.ReadInfoAsync(audioSourceFile, cancellationToken);
            if (audioInfo == null || (audioStart > TimeSpan.Zero && audioStart >= audioInfo.Duration))
                return (string.Empty, string.Empty, string.Empty);

            // Seek, an input seek is exact to the sample as the audio is decoded
            var seek = audioStart > TimeSpan.Zero ? string.Create(CultureInfo.InvariantCulture, $"-ss {audioStart.TotalSeconds:F6} ") : string.Empty;
            return ($"{seek}-i \"{audioSourceFile}\"", "-map 1:a:0", "-c:a aac -b:a 192k -af apad -shortest");
        }


        /// <summary>
        /// Writes the frame as RGBA bytes.
        /// </summary>
        /// <param name="inputStream">The ffmpeg input stream.</param>
        /// <param name="frame">The frame.</param>
        /// <param name="buffer">The buffer, width * height * 4 bytes.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static async Task WriteFrameAsync(Stream inputStream, ImageTensor frame, byte[] buffer, CancellationToken cancellationToken)
        {
            // Convert on the thread pool, Parallel.For blocks the calling thread (the UI thread for UI callers)
            await Task.Run(() => CopyPixels(frame, buffer), cancellationToken);
            await inputStream.WriteAsync(buffer, cancellationToken);
        }


        /// <summary>
        /// Trims the video file to the duration with a stream copy, nothing is encoded again.
        /// </summary>
        /// <param name="videoFile">The video file.</param>
        /// <param name="duration">The duration.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private static async Task TrimAsync(string videoFile, TimeSpan duration, CancellationToken cancellationToken)
        {
            var tempFile = GetTempFileName(videoFile);
            try
            {
                await ExecuteFFMPEGAsync(string.Create(CultureInfo.InvariantCulture, $"-i \"{videoFile}\" -map 0 -c copy -t {duration.TotalSeconds:F6} -movflags +faststart -y \"{tempFile}\""), cancellationToken);
                File.Move(tempFile, videoFile, true);
            }
            finally
            {
                FileHelper.QueueDeleteFile(tempFile);
            }
        }


        /// <summary>
        /// Copies the planar RGBA [-1, 1] frame to interleaved RGBA bytes, rows are converted in parallel.
        /// </summary>
        /// <param name="frame">The frame.</param>
        /// <param name="buffer">The buffer.</param>
        private static void CopyPixels(ImageTensor frame, byte[] buffer)
        {
            var width = frame.Width;
            var pixels = checked(frame.Width * frame.Height);
            var source = frame.Memory;
            Parallel.For(0, frame.Height, y =>
            {
                var span = source.Span;
                var rowStart = y * width;
                for (int i = rowStart; i < rowStart + width; i++)
                {
                    var offset = i * 4;
                    buffer[offset + 0] = ToByte(span[i]);
                    buffer[offset + 1] = ToByte(span[pixels + i]);
                    buffer[offset + 2] = ToByte(span[pixels * 2 + i]);
                    buffer[offset + 3] = ToByte(span[pixels * 3 + i]);
                }
            });
        }


        /// <summary>
        /// Converts a [-1, 1] value to a byte.
        /// </summary>
        /// <param name="value">The value.</param>
        private static byte ToByte(float value)
        {
            return (byte)MathF.Round((Math.Clamp(value, -1f, 1f) + 1f) * 127.5f);
        }


        /// <summary>
        /// Rounds the size down to an even number, the minimum is 2.
        /// </summary>
        /// <param name="value">The value.</param>
        private static int ToEven(int value)
        {
            return Math.Max(2, value & ~1);
        }


        /// <summary>
        /// Gets the OpenH264 bitrate for the size, 0.1 bits per pixel at 30 fps, from 2 to 80 Mbps.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        private static long GetBitrate(int width, int height)
        {
            return Math.Clamp((long)width * height * 3, 2_000_000, 80_000_000);
        }


        /// <summary>
        /// A video encoder and its quality arguments for a size.
        /// </summary>
        /// <param name="Name">The ffmpeg encoder name.</param>
        /// <param name="GetArguments">Gets the quality arguments for a width and height.</param>
        private sealed record VideoEncoder(string Name, Func<int, int, string> GetArguments);
    }
}
