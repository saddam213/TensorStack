// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using OpenCvSharp;
using System;
using System.IO;
using System.Threading.Tasks;
using TensorStack.Common.Tensor;

namespace TensorStack.Media.Video
{
    /// <summary>
    /// Reads the frames of a video in any order as BGR24 pixels, from a video file or a VideoSequence (in-memory).
    /// Frames are read for previews and clips without being converted to tensors, an area of the frame can be cut out and scaled.
    /// A reader is used from one thread at a time.
    /// </summary>
    public sealed class VideoFrameReader : IDisposable
    {
        public const int BytesPerPixel = 3;
        private readonly FrameSource _source;
        private readonly Mat _scaled = new Mat();
        private bool _isDisposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="VideoFrameReader"/> class, the video file is opened.
        /// </summary>
        /// <param name="video">The video.</param>
        /// <exception cref="System.Exception">Failed to open video file.</exception>
        public VideoFrameReader(VideoInputStream video)
        {
            ArgumentNullException.ThrowIfNull(video);
            Width = video.Width;
            Height = video.Height;
            FrameRate = video.FrameRate;
            FrameCount = video.FrameCount;
            _source = new FileSource(video.SourceFile, video.FrameCount);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="VideoFrameReader"/> class.
        /// </summary>
        /// <param name="video">The video (in-memory).</param>
        public VideoFrameReader(VideoSequence video)
        {
            ArgumentNullException.ThrowIfNull(video);
            Width = video.Width;
            Height = video.Height;
            FrameRate = video.FrameRate;
            FrameCount = video.FrameCount;
            _source = new SequenceSource(video);
        }

        public int Width { get; }
        public int Height { get; }
        public float FrameRate { get; }
        public int FrameCount { get; }


        /// <summary>
        /// Reads a frame scaled to a size.
        /// </summary>
        /// <param name="frameIndex">The frame, a frame past the end of the video reads the last frame.</param>
        /// <param name="width">The width the frame is scaled to.</param>
        /// <param name="height">The height the frame is scaled to.</param>
        /// <param name="pixels">The buffer the BGR24 pixels are written to, from the top row down with no row padding.</param>
        /// <returns><c>true</c> if the frame was read, <c>false</c> if it can't be decoded, the frames after it may still be read.</returns>
        public bool ReadFrame(int frameIndex, int width, int height, Span<byte> pixels)
        {
            return ReadFrame(frameIndex, 0, 0, 0, 0, width, height, pixels);
        }


        /// <summary>
        /// Reads an area of a frame scaled to a size.
        /// </summary>
        /// <param name="frameIndex">The frame, a frame past the end of the video reads the last frame.</param>
        /// <param name="cropX">The left of the area.</param>
        /// <param name="cropY">The top of the area.</param>
        /// <param name="cropWidth">The width of the area, zero for the whole frame.</param>
        /// <param name="cropHeight">The height of the area, zero for the whole frame.</param>
        /// <param name="width">The width the area is scaled to.</param>
        /// <param name="height">The height the area is scaled to.</param>
        /// <param name="pixels">The buffer the BGR24 pixels are written to, from the top row down with no row padding.</param>
        /// <returns><c>true</c> if the frame was read, <c>false</c> if it can't be decoded, the frames after it may still be read.</returns>
        /// <exception cref="System.ArgumentException">The pixel buffer is smaller than the frame</exception>
        public unsafe bool ReadFrame(int frameIndex, int cropX, int cropY, int cropWidth, int cropHeight, int width, int height, Span<byte> pixels)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            var stride = width * BytesPerPixel;
            if (pixels.Length < checked(stride * height))
                throw new ArgumentException("The pixel buffer is smaller than the frame.", nameof(pixels));

            var frame = GetFrame(frameIndex);
            if (frame == null)
                return false;

            fixed (byte* destination = pixels)
            {
                // Scaled into the buffer, a matrix of the right size and type is written in place
                using (var area = new Mat(frame, GetArea(frame, cropX, cropY, cropWidth, cropHeight)))
                using (var result = Mat.FromPixelData(height, width, MatType.CV_8UC3, (nint)destination, stride))
                {
                    Scale(area, result, width, height);
                    if (result.Data != (nint)destination)
                        CopyPixels(result, destination, stride, height);
                }
            }
            return true;
        }


        /// <summary>
        /// Reads an area of a frame scaled to a size as an image tensor.
        /// </summary>
        /// <param name="frameIndex">The frame, a frame past the end of the video reads the last frame.</param>
        /// <param name="cropX">The left of the area.</param>
        /// <param name="cropY">The top of the area.</param>
        /// <param name="cropWidth">The width of the area, zero for the whole frame.</param>
        /// <param name="cropHeight">The height of the area, zero for the whole frame.</param>
        /// <param name="width">The width the area is scaled to.</param>
        /// <param name="height">The height the area is scaled to.</param>
        /// <returns>The image tensor, null if the frame can't be decoded, the frames after it may still be read.</returns>
        public ImageTensor ReadTensor(int frameIndex, int cropX, int cropY, int cropWidth, int cropHeight, int width, int height)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            var frame = GetFrame(frameIndex);
            if (frame == null)
                return null;

            using (var area = new Mat(frame, GetArea(frame, cropX, cropY, cropWidth, cropHeight)))
            {
                Scale(area, _scaled, width, height);
                return _scaled.ToTensor();
            }
        }


        /// <summary>
        /// Closes the video.
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed)
                return;

            _isDisposed = true;
            _source.Dispose();
            _scaled.Dispose();
        }


        /// <summary>
        /// Gets a frame of the video, valid until the next frame is read.
        /// </summary>
        /// <param name="frameIndex">The frame.</param>
        /// <returns>The BGR24 frame, null if the frame can't be decoded.</returns>
        private Mat GetFrame(int frameIndex)
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            if (FrameCount <= 0)
                return null;

            return _source.GetFrame(Math.Clamp(frameIndex, 0, FrameCount - 1));
        }


        /// <summary>
        /// Gets the area of a frame to read, kept inside the frame.
        /// </summary>
        /// <param name="frame">The frame.</param>
        /// <param name="cropX">The left of the area.</param>
        /// <param name="cropY">The top of the area.</param>
        /// <param name="cropWidth">The width of the area, zero for the whole frame.</param>
        /// <param name="cropHeight">The height of the area, zero for the whole frame.</param>
        private static Rect GetArea(Mat frame, int cropX, int cropY, int cropWidth, int cropHeight)
        {
            if (cropWidth <= 0 || cropHeight <= 0)
                return new Rect(0, 0, frame.Cols, frame.Rows);

            var x = Math.Clamp(cropX, 0, frame.Cols - 1);
            var y = Math.Clamp(cropY, 0, frame.Rows - 1);
            return new Rect(x, y, Math.Clamp(cropWidth, 1, frame.Cols - x), Math.Clamp(cropHeight, 1, frame.Rows - y));
        }


        /// <summary>
        /// Scales a frame to a size, area averaging keeps detail when a frame is made smaller.
        /// </summary>
        /// <param name="source">The frame.</param>
        /// <param name="result">The scaled frame.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        private static void Scale(Mat source, Mat result, int width, int height)
        {
            if (source.Cols == width && source.Rows == height)
            {
                source.CopyTo(result);
                return;
            }

            var scale = Math.Min((double)width / source.Cols, (double)height / source.Rows);
            Cv2.Resize(source, result, new Size(width, height), 0, 0, scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Cubic);
        }


        /// <summary>
        /// Copies the pixels of a BGR24 frame to a buffer with no row padding.
        /// </summary>
        /// <param name="frame">The frame.</param>
        /// <param name="destination">The buffer.</param>
        /// <param name="stride">The bytes of a row of the buffer.</param>
        /// <param name="height">The rows.</param>
        private static unsafe void CopyPixels(Mat frame, byte* destination, int stride, int height)
        {
            var sourceStride = frame.Step();
            var source = frame.DataPointer;
            for (int y = 0; y < height; y++)
            {
                Buffer.MemoryCopy(source + y * sourceStride, destination + (long)y * stride, stride, stride);
            }
        }


        /// <summary>
        /// The frames of a video.
        /// </summary>
        private abstract class FrameSource : IDisposable
        {
            /// <summary>
            /// Gets a frame as BGR24, valid until the next frame is read.
            /// </summary>
            /// <param name="frameIndex">The frame, inside the video.</param>
            /// <returns>The frame, null if the frame can't be decoded.</returns>
            public abstract Mat GetFrame(int frameIndex);


            /// <summary>
            /// Releases the frames.
            /// </summary>
            public abstract void Dispose();
        }


        /// <summary>
        /// The frames of a video file, the file is kept open and frames that follow the last one read are decoded without seeking.
        /// </summary>
        private sealed class FileSource : FrameSource
        {
            private const int MaxSkipFrames = 60;
            private const int MaxEndFrames = 8;
            private readonly FileStream _videoStream;
            private readonly VideoCapture _videoReader;
            private readonly int _endFrame;
            private Mat _frame = new Mat();
            private Mat _nextFrame = new Mat();
            private int _frameIndex = -1;
            private int _position = -1;
            private int _lastFrame;

            /// <summary>
            /// Initializes a new instance of the <see cref="FileSource"/> class.
            /// </summary>
            /// <param name="filename">The filename.</param>
            /// <param name="frameCount">The frame count of the video.</param>
            /// <exception cref="System.Exception">Failed to open video file.</exception>
            public FileSource(string filename, int frameCount)
            {
                // The last frame the video reports, and the first of the frames at its end that may be reported but missing
                _lastFrame = frameCount - 1;
                _endFrame = Math.Max(0, frameCount - MaxEndFrames);
                _videoStream = File.OpenRead(filename);
                try
                {
                    _videoReader = VideoManager.OpenVideo(_videoStream);
                    if (!_videoReader.IsOpened())
                        throw new Exception("Failed to open video file.");
                }
                catch (Exception)
                {
                    Dispose();
                    throw;
                }
            }


            /// <summary>
            /// Gets a frame as BGR24, valid until the next frame is read.
            /// </summary>
            /// <param name="frameIndex">The frame, inside the video.</param>
            /// <returns>The frame, null if the frame can't be decoded.</returns>
            public override Mat GetFrame(int frameIndex)
            {
                for (int i = 0; i <= MaxEndFrames; i++)
                {
                    var index = Math.Min(frameIndex, _lastFrame);
                    if (index < 0)
                        break;
                    if (index == _frameIndex || ReadFrame(index))
                        return _frame;

                    // A frame that can't be decoded before the end of the video is the only frame that is not read, the frames after it still are
                    if (index < _lastFrame && index < _endFrame)
                        break;

                    // A video can report more frames than can be decoded, the frame before the ones that are missing is read
                    _lastFrame = index - 1;
                }
                return null;
            }


            /// <summary>
            /// Closes the video file.
            /// </summary>
            public override void Dispose()
            {
                _videoReader?.Dispose();
                _videoStream.Dispose();
                _frame.Dispose();
                _nextFrame.Dispose();
            }


            /// <summary>
            /// Decodes a frame, the frame that was read last is kept if it fails.
            /// </summary>
            /// <param name="frameIndex">The frame.</param>
            private bool ReadFrame(int frameIndex)
            {
                // Skip forward by decoding, seek only backward or for long jumps
                var skipFrames = _position < 0 ? -1 : frameIndex - _position;
                if (skipFrames < 0 || skipFrames > MaxSkipFrames)
                    _videoReader.PosFrames = frameIndex;
                else
                    for (int i = 0; i < skipFrames && _videoReader.Grab(); i++) { }

                if (!_videoReader.Read(_nextFrame) || _nextFrame.Empty())
                {
                    _position = -1;
                    return false;
                }

                (_frame, _nextFrame) = (_nextFrame, _frame);
                _frameIndex = frameIndex;
                _position = frameIndex + 1;
                return true;
            }
        }


        /// <summary>
        /// The frames of a VideoSequence (in-memory).
        /// </summary>
        private sealed class SequenceSource : FrameSource
        {
            private readonly VideoSequence _video;
            private Mat _frame;
            private int _frameIndex = -1;

            /// <summary>
            /// Initializes a new instance of the <see cref="SequenceSource"/> class.
            /// </summary>
            /// <param name="video">The video.</param>
            public SequenceSource(VideoSequence video)
            {
                _video = video;
            }


            /// <summary>
            /// Gets a frame as BGR24, valid until the next frame is read.
            /// </summary>
            /// <param name="frameIndex">The frame, inside the video.</param>
            /// <returns>The frame, null if the frame can't be decoded.</returns>
            public override Mat GetFrame(int frameIndex)
            {
                if (frameIndex == _frameIndex)
                    return _frame;

                var imageTensor = _video.Frames[frameIndex];
                if (_frame == null || _frame.Cols != imageTensor.Width || _frame.Rows != imageTensor.Height)
                {
                    _frame?.Dispose();
                    _frame = new Mat(imageTensor.Height, imageTensor.Width, MatType.CV_8UC3);
                }

                CopyPixels(imageTensor, _frame);
                _frameIndex = frameIndex;
                return _frame;
            }


            /// <summary>
            /// Releases the frame.
            /// </summary>
            public override void Dispose()
            {
                _frame?.Dispose();
            }


            /// <summary>
            /// Copies the planar RGBA [-1, 1] image to a BGR24 frame, rows are converted in parallel.
            /// </summary>
            /// <param name="imageTensor">The image tensor.</param>
            /// <param name="frame">The frame, the size of the image.</param>
            private static unsafe void CopyPixels(ImageTensor imageTensor, Mat frame)
            {
                var width = imageTensor.Width;
                var pixels = checked(imageTensor.Width * imageTensor.Height);
                var source = imageTensor.Memory;
                var stride = frame.Step();
                var destination = (nint)frame.DataPointer;
                Parallel.For(0, imageTensor.Height, y =>
                {
                    var span = source.Span;
                    var row = (byte*)destination + y * stride;
                    var rowStart = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        var i = rowStart + x;
                        row[x * BytesPerPixel + 0] = ToByte(span[pixels * 2 + i]);
                        row[x * BytesPerPixel + 1] = ToByte(span[pixels + i]);
                        row[x * BytesPerPixel + 2] = ToByte(span[i]);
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
        }
    }
}
