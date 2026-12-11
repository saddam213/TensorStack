// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using SkiaSharp;
using System;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Tensor;

namespace TensorStack.Media.Image
{
    public static class Extensions
    {
        /// <summary>
        /// Converts ImageTensor to SKBitmap.
        /// </summary>
        /// <param name="imageTensor">The image tensor.</param>
        /// <returns>SKBitmap.</returns>
        public static SKBitmap ToImage(this ImageTensor imageTensor)
        {
            return imageTensor.ToBitmap();
        }


        /// <summary>
        /// Converts ImageTensorBase to ImageTensor.
        /// </summary>
        /// <param name="imageTensor">The image tensor.</param>
        /// <returns>ImageTensor.</returns>
        public static ImageInput ToImageInput(this ImageTensor imageTensor)
        {
            return new ImageInput(imageTensor);
        }


        /// <summary>
        /// Saves the ImageTensor.
        /// </summary>
        /// <param name="imageTensor">The image tensor.</param>
        /// <param name="filename">The filename.</param>
        /// <returns>Task.</returns>
        public static Task SaveAsync(this ImageTensor imageTensor, string filename)
        {
            return Task.Run(() =>
            {
                using (var image = imageTensor.ToImageInput())
                {
                    image.Save(filename);
                }
            });
        }


        /// <summary>
        /// Saves the ImageInput.
        /// </summary>
        /// <param name="imageTensor">The image tensor.</param>
        /// <param name="filename">The filename.</param>
        /// <returns>Task.</returns>
        public static Task SaveAsync(this ImageInput imageTensor, string filename)
        {
            return Task.Run(() => imageTensor.Save(filename));
        }


        /// <summary>
        /// Converts SKBitmap to Tensor.
        /// </summary>
        /// <param name="bitmap">The SKBitmap.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        public static ImageTensor ToTensor(this SKBitmap bitmap)
        {
            ArgumentNullException.ThrowIfNull(bitmap);

            // Convert to straight BGRA, decoded bitmaps can be Gray8 (1 byte per pixel), Rgba8888 or premultiplied
            if (bitmap.ColorType != SKColorType.Bgra8888 || bitmap.AlphaType == SKAlphaType.Premul)
            {
                using (var converted = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul)))
                using (var pixmap = bitmap.PeekPixels())
                {
                    if (pixmap == null || !pixmap.ReadPixels(converted.Info, converted.GetPixels(), converted.RowBytes))
                        throw new Exception($"Unsupported image format {bitmap.ColorType}.");

                    return converted.ToTensor();
                }
            }

            int width = bitmap.Width;
            int height = bitmap.Height;
            int rowBytes = bitmap.RowBytes;
            int pixelCount = width * height;
            var tensor = new ImageTensor(height, width, uninitialized: true);
            var data = tensor.Memory;
            var pixels = bitmap.GetPixels();
            Parallel.For(0, height, y =>
            {
                var destination = data.Span;
                var red = destination.Slice(0, pixelCount);
                var green = destination.Slice(pixelCount, pixelCount);
                var blue = destination.Slice(pixelCount * 2, pixelCount);
                var alpha = destination.Slice(pixelCount * 3, pixelCount);
                unsafe
                {
                    byte* row = (byte*)pixels + (long)y * rowBytes;
                    int offset = y * width;

                    for (int x = 0; x < width; x++)
                    {
                        byte b = row[x * 4 + 0];
                        byte g = row[x * 4 + 1];
                        byte r = row[x * 4 + 2];
                        byte a = row[x * 4 + 3];

                        alpha[offset + x] = a.NormalizeToFloat();
                        red[offset + x] = r.NormalizeToFloat();
                        green[offset + x] = g.NormalizeToFloat();
                        blue[offset + x] = b.NormalizeToFloat();
                    }
                }
            });

            return tensor;
        }


        /// <summary>
        /// Converts Tensor to SKBitmap.
        /// </summary>
        /// <param name="tensor">The tensor.</param>
        /// <returns>SKBitmap.</returns>
        internal static SKBitmap ToBitmap(this ImageTensor tensor)
        {
            var height = tensor.Dimensions[2];
            var width = tensor.Dimensions[3];
            var pixelCount = width * height;
            var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            var rowBytes = bitmap.RowBytes;
            var data = tensor.Memory;
            var pixels = bitmap.GetPixels();
            Parallel.For(0, height, y =>
            {
                var source = data.Span;
                var red = source.Slice(0, pixelCount);
                var green = source.Slice(pixelCount, pixelCount);
                var blue = source.Slice(pixelCount * 2, pixelCount);
                var alpha = source.Slice(pixelCount * 3, pixelCount);
                unsafe
                {
                    byte* row = (byte*)pixels + (long)y * rowBytes;
                    int offset = y * width;
                    for (int x = 0; x < width; x++)
                    {
                        byte r = red[offset + x].DenormalizeToByte();
                        byte g = green[offset + x].DenormalizeToByte();
                        byte b = blue[offset + x].DenormalizeToByte();
                        byte a = alpha[offset + x].DenormalizeToByte();

                        row[x * 4 + 0] = r;
                        row[x * 4 + 1] = g;
                        row[x * 4 + 2] = b;
                        row[x * 4 + 3] = a;
                    }
                }
            });
            return bitmap;
        }

    }
}
