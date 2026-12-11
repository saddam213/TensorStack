// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using OpenCvSharp;
using System;
using System.Buffers;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Tensor;

namespace TensorStack.Media.Video
{
    /// <summary>
    /// A frame captured from a camera, the pixels are BGR24 from the top row down with no row padding.
    /// The pixel buffer is pooled, dispose the frame when it is no longer needed to return it.
    /// </summary>
    public sealed class CameraFrame : IDisposable
    {
        public const int BytesPerPixel = 3;
        private byte[] _buffer;

        /// <summary>
        /// Initializes a new instance of the <see cref="CameraFrame"/> class.
        /// </summary>
        /// <param name="pixels">The BGR24 pixels from the top row down with no row padding, the pixels are copied.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="timestamp">The <see cref="System.Diagnostics.Stopwatch"/> timestamp the frame was captured.</param>
        /// <exception cref="System.ArgumentException">The pixel buffer is smaller than the frame</exception>
        public CameraFrame(ReadOnlySpan<byte> pixels, int width, int height, long timestamp)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
            var length = checked(width * height * BytesPerPixel);
            if (pixels.Length < length)
                throw new ArgumentException("The pixel buffer is smaller than the frame.", nameof(pixels));

            Width = width;
            Height = height;
            Timestamp = timestamp;
            _buffer = ArrayPool<byte>.Shared.Rent(length);
            pixels.Slice(0, length).CopyTo(_buffer);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="CameraFrame"/> class.
        /// </summary>
        /// <param name="frame">The BGR24 frame, the pixels are copied.</param>
        /// <param name="timestamp">The <see cref="System.Diagnostics.Stopwatch"/> timestamp the frame was captured.</param>
        internal unsafe CameraFrame(Mat frame, long timestamp)
        {
            Width = frame.Cols;
            Height = frame.Rows;
            Timestamp = timestamp;

            var stride = Width * BytesPerPixel;
            var sourceStride = frame.Step();
            var source = frame.DataPointer;
            _buffer = ArrayPool<byte>.Shared.Rent(checked(stride * Height));
            fixed (byte* destination = _buffer)
            {
                for (int y = 0; y < Height; y++)
                {
                    Buffer.MemoryCopy(source + y * sourceStride, destination + (long)y * stride, stride, stride);
                }
            }
        }

        public int Width { get; }
        public int Height { get; }
        public int Stride => Width * BytesPerPixel;

        /// <summary>
        /// Gets the <see cref="System.Diagnostics.Stopwatch"/> timestamp the frame was captured.
        /// </summary>
        public long Timestamp { get; }

        /// <summary>
        /// Gets the BGR24 pixels from the top row down with no row padding.
        /// </summary>
        /// <exception cref="System.ObjectDisposedException">The frame is disposed</exception>
        public ReadOnlySpan<byte> Pixels
        {
            get
            {
                ObjectDisposedException.ThrowIf(_buffer == null, this);
                return _buffer.AsSpan(0, Stride * Height);
            }
        }


        /// <summary>
        /// Creates a frame of the size from this frame, the timestamp is kept.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="resizeMode">The resize mode, the frame is cropped from its center or letterboxed with black.</param>
        public unsafe CameraFrame Resize(int width, int height, ResizeMode resizeMode = ResizeMode.Crop)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

            fixed (byte* pixels = Pixels)
            {
                using (var source = Mat.FromPixelData(Height, Width, MatType.CV_8UC3, (nint)pixels, Stride))
                using (var result = new Mat())
                {
                    if (resizeMode == ResizeMode.Crop)
                    {
                        // The largest area of the frame that has the shape of the size
                        var scale = Math.Max((double)width / Width, (double)height / Height);
                        var cropWidth = Math.Clamp((int)Math.Round(width / scale), 1, Width);
                        var cropHeight = Math.Clamp((int)Math.Round(height / scale), 1, Height);
                        using (var cropped = new Mat(source, new Rect((Width - cropWidth) / 2, (Height - cropHeight) / 2, cropWidth, cropHeight)))
                        {
                            Cv2.Resize(cropped, result, new Size(width, height), 0, 0, GetInterpolation(scale));
                        }
                    }
                    else if (resizeMode == ResizeMode.LetterBox)
                    {
                        // The whole frame, with black above and below or left and right
                        var scale = Math.Min((double)width / Width, (double)height / Height);
                        var scaledWidth = Math.Clamp((int)Math.Round(Width * scale), 1, width);
                        var scaledHeight = Math.Clamp((int)Math.Round(Height * scale), 1, height);
                        var left = (width - scaledWidth) / 2;
                        var top = (height - scaledHeight) / 2;
                        using (var scaled = new Mat())
                        {
                            Cv2.Resize(source, scaled, new Size(scaledWidth, scaledHeight), 0, 0, GetInterpolation(scale));
                            Cv2.CopyMakeBorder(scaled, result, top, height - scaledHeight - top, left, width - scaledWidth - left, BorderTypes.Constant, Scalar.Black);
                        }
                    }
                    else
                    {
                        var scale = Math.Min((double)width / Width, (double)height / Height);
                        Cv2.Resize(source, result, new Size(width, height), 0, 0, GetInterpolation(scale));
                    }
                    return new CameraFrame(result, Timestamp);
                }
            }
        }


        /// <summary>
        /// Gets the interpolation for a scale, area averaging keeps detail when a frame is made smaller.
        /// </summary>
        /// <param name="scale">The scale.</param>
        private static InterpolationFlags GetInterpolation(double scale)
        {
            return scale < 1 ? InterpolationFlags.Area : InterpolationFlags.Linear;
        }


        /// <summary>
        /// Converts the frame to an image tensor.
        /// </summary>
        /// <param name="isMirrored">if set to <c>true</c> the image is flipped left to right.</param>
        public ImageTensor ToTensor(bool isMirrored = false)
        {
            var width = Width;
            var height = Height;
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
                var row = Pixels.Slice(y * width * BytesPerPixel, width * BytesPerPixel);
                var destination = y * width;
                for (int x = 0; x < width; x++, destination++)
                {
                    var pixel = (isMirrored ? width - 1 - x : x) * BytesPerPixel;
                    b[destination] = row[pixel].NormalizeToFloat();
                    g[destination] = row[pixel + 1].NormalizeToFloat();
                    r[destination] = row[pixel + 2].NormalizeToFloat();
                    a[destination] = 1.0f;
                }
            });
            return imageTensor;
        }


        /// <summary>
        /// Returns the pixel buffer to the pool.
        /// </summary>
        public void Dispose()
        {
            // Only ever returned once, a buffer returned twice would be handed to two frames
            var buffer = Interlocked.Exchange(ref _buffer, null);
            if (buffer != null)
                ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
