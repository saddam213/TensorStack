// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics.Tensors;
using System.Threading.Tasks;
using TensorStack.Common.Tensor;

namespace TensorStack.Media.Image
{
    /// <summary>
    /// The image work of an inpaint and an outpaint: masks, the canvas an image is placed on and the blend of a generated image
    /// into the original. A mask is one value per pixel, row by row, 1 where the image is generated and 0 where it is kept.
    /// </summary>
    public static class ImageEditHelper
    {
        private const int ToneValueCount = 6;

        /// <summary>
        /// Places an image on a canvas, the canvas around it is filled with its mirrored edges.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="posX">The position of the image from the left of the canvas, can be negative.</param>
        /// <param name="posY">The position of the image from the top of the canvas, can be negative.</param>
        /// <param name="imageWidth">The width of the image on the canvas.</param>
        /// <param name="imageHeight">The height of the image on the canvas.</param>
        /// <param name="width">The canvas width.</param>
        /// <param name="height">The canvas height.</param>
        public static ImageTensor CreateCanvas(ImageTensor image, int posX, int posY, int imageWidth, int imageHeight, int width, int height)
        {
            var columns = GetPixelSamples(image.Width, posX, imageWidth, width);
            var rows = GetPixelSamples(image.Height, posY, imageHeight, height);
            var result = new ImageTensor(height, width, 1f);
            Parallel.For(1, 4, channel =>
            {
                var source = image.GetChannel(channel);
                var lines = new float[image.Height * width];
                for (int y = 0; y < image.Height; y++)
                {
                    var sourceLine = source.Slice(y * image.Width, image.Width);
                    for (int x = 0; x < width; x++)
                    {
                        var sum = 0f;
                        var samples = columns[x];
                        for (int i = 0; i < samples.Weights.Length; i++)
                        {
                            sum += sourceLine[samples.Indexes[i]] * samples.Weights[i];
                        }
                        lines[y * width + x] = sum;
                    }
                }

                var target = result.GetChannel(channel);
                target.Clear();
                for (int y = 0; y < height; y++)
                {
                    var samples = rows[y];
                    var targetLine = target.Slice(y * width, width);
                    for (int i = 0; i < samples.Weights.Length; i++)
                    {
                        TensorPrimitives.MultiplyAdd(lines.AsSpan(samples.Indexes[i] * width, width), samples.Weights[i], targetLine, targetLine);
                    }
                    TensorPrimitives.Min(targetLine, 1f, targetLine);
                    TensorPrimitives.Max(targetLine, -1f, targetLine);
                }
            });
            return result;
        }


        /// <summary>
        /// Creates the mask of the canvas around an image, it reaches a little into the image and leaves out gaps of a pixel.
        /// </summary>
        /// <param name="posX">The position of the image from the left of the canvas.</param>
        /// <param name="posY">The position of the image from the top of the canvas.</param>
        /// <param name="imageWidth">The width of the image on the canvas.</param>
        /// <param name="imageHeight">The height of the image on the canvas.</param>
        /// <param name="width">The canvas width.</param>
        /// <param name="height">The canvas height.</param>
        public static float[] CreateCanvasMask(int posX, int posY, int imageWidth, int imageHeight, int width, int height)
        {
            var overlap = Math.Max(8, Math.Min(width, height) / 64);
            var left = posX > 1 ? posX + overlap : 0;
            var top = posY > 1 ? posY + overlap : 0;
            var right = posX + imageWidth < width - 1 ? posX + imageWidth - overlap : width;
            var bottom = posY + imageHeight < height - 1 ? posY + imageHeight - overlap : height;
            var mask = new float[width * height];
            Array.Fill(mask, 1f);
            for (int y = top; y < bottom && right > left; y++)
            {
                mask.AsSpan(y * width + left, right - left).Clear();
            }
            return mask;
        }


        /// <summary>
        /// Makes an image smaller when it has more pixels than the limit.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="maxPixels">The most pixels the image can have.</param>
        public static ImageTensor LimitSize(ImageTensor image, int maxPixels)
        {
            var scale = Math.Sqrt(maxPixels / ((double)image.Width * image.Height));
            if (scale >= 1)
                return image;

            return Resize(image, (int)Math.Round(image.Width * scale), (int)Math.Round(image.Height * scale));
        }


        /// <summary>
        /// Resizes an image with a cubic filter, the image itself when it has the size already.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        public static ImageTensor Resize(ImageTensor image, int width, int height)
        {
            if (image.Width == width && image.Height == height)
                return image;

            return CreateCanvas(image, 0, 0, width, height, width, height);
        }


        /// <summary>
        /// Reads a mask image as values of 0 and 1, from its first channel.
        /// </summary>
        /// <param name="maskImage">The mask image.</param>
        public static float[] GetMask(ImageTensor maskImage)
        {
            var mask = maskImage.GetChannel(1).ToArray();
            for (int i = 0; i < mask.Length; i++)
            {
                mask[i] = mask[i] > 0f ? 1f : 0f;
            }
            return mask;
        }


        /// <summary>
        /// Creates a black and white image from a mask.
        /// </summary>
        /// <param name="mask">The mask.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        public static ImageTensor CreateMaskImage(float[] mask, int width, int height)
        {
            var maskImage = new ImageTensor(height, width, 1f);
            for (int channel = 1; channel <= 3; channel++)
            {
                var maskChannel = maskImage.GetChannel(channel);
                for (int i = 0; i < mask.Length; i++)
                {
                    maskChannel[i] = mask[i] * 2f - 1f;
                }
            }
            return maskImage;
        }


        /// <summary>
        /// Grows a mask by a number of pixels.
        /// </summary>
        /// <param name="mask">The mask.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="pixels">The number of pixels.</param>
        public static float[] GrowMask(float[] mask, int width, int height, int pixels)
        {
            var result = mask.ToArray();
            BoxAverage(result, width, height, Math.Max(0, pixels));
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = result[i] > 0.0001f ? 1f : 0f;
            }
            return result;
        }


        /// <summary>
        /// Shrinks a mask by a number of pixels, a grown mask gets its shape back without the holes it covered.
        /// </summary>
        /// <param name="mask">The mask.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="pixels">The number of pixels.</param>
        public static float[] ShrinkMask(float[] mask, int width, int height, int pixels)
        {
            var result = new float[mask.Length];
            TensorPrimitives.Subtract(1f, mask, result);
            result = GrowMask(result, width, height, pixels);
            TensorPrimitives.Subtract(1f, result, result);
            return result;
        }


        /// <summary>
        /// Fills the masked area of an image with the colours at its edge.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="mask">The mask.</param>
        public static ImageTensor FillMask(ImageTensor image, float[] mask)
        {
            const int edgeWidth = 12;
            var width = image.Width;
            var height = image.Height;
            var edge = GrowMask(mask, width, height, edgeWidth);
            TensorPrimitives.Subtract(edge, mask, edge);
            var edgePixels = Math.Max(1f, TensorPrimitives.Sum(edge));
            var result = image.CloneAs();
            Parallel.For(1, 4, channel =>
            {
                var resultChannel = result.GetChannel(channel);
                var average = TensorPrimitives.Dot(resultChannel, edge) / edgePixels;
                for (int i = 0; i < mask.Length; i++)
                {
                    if (mask[i] > 0f)
                        resultChannel[i] = average;
                }
            });

            for (int radius = Math.Max(width, height) / 2; radius > 1; radius /= 2)
            {
                var strength = Math.Max(2f, (2f * radius + 1f) / edgeWidth);
                var weights = edge.ToArray();
                BoxAverage(weights, width, height, radius);
                BoxAverage(weights, width, height, radius);
                Parallel.For(1, 4, channel =>
                {
                    var values = new float[weights.Length];
                    TensorPrimitives.Multiply(image.GetChannel(channel), edge, values);
                    BoxAverage(values, width, height, radius);
                    BoxAverage(values, width, height, radius);

                    var resultChannel = result.GetChannel(channel);
                    for (int i = 0; i < values.Length; i++)
                    {
                        if (mask[i] > 0f && weights[i] > 0.00001f)
                            resultChannel[i] = float.Lerp(resultChannel[i], values[i] / weights[i], Math.Min(1f, strength * weights[i]));
                    }
                });
            }
            return result;
        }


        /// <summary>
        /// Blends a generated image into the original, which is resized when the generated image was upscaled. The tone of the
        /// generated image is matched to the original around what is replaced, and its edge is feathered.
        /// </summary>
        /// <param name="original">The original image.</param>
        /// <param name="generated">The generated image.</param>
        /// <param name="mask">The mask of what was generated, at the size of the original.</param>
        /// <param name="maskGrow">The number of pixels the mask was grown by.</param>
        /// <param name="maskFeather">The feather width of the blend in pixels.</param>
        public static ImageTensor Blend(ImageTensor original, ImageTensor generated, float[] mask, int maskGrow, int maskFeather)
        {
            var width = generated.Width;
            var height = generated.Height;
            var scale = (double)width / original.Width;
            if (original.Width != width || original.Height != height)
            {
                mask = GetMask(Resize(CreateMaskImage(mask, original.Width, original.Height), width, height));
                original = Resize(original, width, height);
            }

            var margin = (int)Math.Round(16 * scale);
            var radius = (int)(Math.Max(0, maskFeather) * scale) / 3;
            var alpha = GrowMask(mask, width, height, margin + 3 * radius);
            for (int pass = 0; pass < 3; pass++)
            {
                BoxAverage(alpha, width, height, radius);
            }

            var replacedMask = ShrinkMask(mask, width, height, (int)Math.Round(maskGrow * scale));
            var matched = MatchTone(original, generated, mask, replacedMask, alpha);
            var result = new ImageTensor(height, width, 1f);
            for (int channel = 1; channel <= 3; channel++)
            {
                var originalChannel = original.GetChannel(channel);
                var matchedChannel = matched.GetChannel(channel);
                var resultChannel = result.GetChannel(channel);
                for (int i = 0; i < alpha.Length; i++)
                {
                    resultChannel[i] = originalChannel[i] + (matchedChannel[i] - originalChannel[i]) * alpha[i];
                }
            }
            return result;
        }


        /// <summary>
        /// Averages every value with its neighbours in a square window, a separable box filter with clamped edges.
        /// </summary>
        /// <param name="values">The values, row by row.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <param name="radius">The window radius.</param>
        public static void BoxAverage(float[] values, int width, int height, int radius)
        {
            if (radius == 0)
                return;

            var line = new float[width];
            var window = 2 * radius + 1;
            for (int y = 0; y < height; y++)
            {
                var offset = y * width;
                var sum = 0f;
                for (int x = -radius; x <= radius; x++)
                {
                    sum += values[offset + Math.Clamp(x, 0, width - 1)];
                }
                for (int x = 0; x < width; x++)
                {
                    line[x] = sum / window;
                    sum += values[offset + Math.Min(x + radius + 1, width - 1)] - values[offset + Math.Max(x - radius, 0)];
                }
                Array.Copy(line, 0, values, offset, width);
            }

            var source = values.ToArray();
            var sums = new float[width];
            for (int y = -radius; y <= radius; y++)
            {
                TensorPrimitives.Add(sums, source.AsSpan(Math.Clamp(y, 0, height - 1) * width, width), sums);
            }
            for (int y = 0; y < height; y++)
            {
                TensorPrimitives.Divide(sums, window, values.AsSpan(y * width, width));
                TensorPrimitives.Add(sums, source.AsSpan(Math.Min(y + radius + 1, height - 1) * width, width), sums);
                TensorPrimitives.Subtract(sums, source.AsSpan(Math.Max(y - radius, 0) * width, width), sums);
            }
        }


        /// <summary>
        /// Gets the source pixels that every canvas pixel along one side is made of, weighted by a cubic filter.
        /// </summary>
        /// <param name="sourceSize">The size of the image.</param>
        /// <param name="position">The position of the image on the canvas.</param>
        /// <param name="placedSize">The size of the image on the canvas.</param>
        /// <param name="size">The size of the canvas.</param>
        private static PixelSamples[] GetPixelSamples(int sourceSize, int position, int placedSize, int size)
        {
            var scale = (float)sourceSize / placedSize;
            var filterScale = Math.Max(1f, scale);
            var result = new PixelSamples[size];
            for (int pixel = 0; pixel < size; pixel++)
            {
                var center = (pixel - position + 0.5f) * scale - 0.5f;
                var first = (int)MathF.Ceiling(center - 2f * filterScale);
                var last = (int)MathF.Floor(center + 2f * filterScale);
                var indexes = new int[last - first + 1];
                var weights = new float[indexes.Length];
                for (int i = 0; i < indexes.Length; i++)
                {
                    indexes[i] = GetMirrorIndex(first + i, sourceSize);
                    weights[i] = GetCubicWeight((first + i - center) / filterScale);
                }
                TensorPrimitives.Divide(weights, TensorPrimitives.Sum(weights), weights);
                result[pixel] = new PixelSamples(indexes, weights);
            }
            return result;
        }


        /// <summary>
        /// Gets the source pixel of a position, outside the image a narrow strip of its edge is mirrored back and forth.
        /// </summary>
        /// <param name="index">The position.</param>
        /// <param name="size">The size of the image.</param>
        private static int GetMirrorIndex(int index, int size)
        {
            if (index >= 0 && index < size)
                return index;

            var strip = Math.Max(1, size / 5);
            var distance = (index < 0 ? -1 - index : index - size) % (2 * strip);
            var offset = distance < strip ? distance : 2 * strip - 1 - distance;
            return index < 0 ? offset : size - 1 - offset;
        }


        /// <summary>
        /// Gets the weight of a pixel in a cubic filter.
        /// </summary>
        /// <param name="distance">The distance to the centre of the filter.</param>
        private static float GetCubicWeight(float distance)
        {
            var value = Math.Abs(distance);
            if (value < 1f)
                return (1.5f * value - 2.5f) * value * value + 1f;
            if (value < 2f)
                return ((-0.5f * value + 2.5f) * value - 4f) * value + 2f;

            return 0f;
        }


        /// <summary>
        /// Matches the tone of the generated image to the original, measured around what is replaced.
        /// </summary>
        /// <param name="original">The original image.</param>
        /// <param name="generated">The generated image.</param>
        /// <param name="mask">The mask of what was generated.</param>
        /// <param name="replacedMask">The mask of what is replaced.</param>
        /// <param name="alpha">How much of the generated image is shown, 0 to 1.</param>
        private static ImageTensor MatchTone(ImageTensor original, ImageTensor generated, float[] mask, float[] replacedMask, float[] alpha)
        {
            const float similarity = 0.235f;
            var width = generated.Width;
            var height = generated.Height;
            var cellSize = Math.Max(8, Math.Min(width, height) / 96);
            var columns = (width + cellSize - 1) / cellSize;
            var rows = (height + cellSize - 1) / cellSize;
            var samples = GetToneSamples(original, generated, mask, replacedMask, alpha, cellSize, columns, rows);
            if (samples.Count == 0)
                return generated;

            var cells = SpreadToneSamples(samples, columns, rows);
            var result = new ImageTensor(height, width, 1f);
            Parallel.For(0, height, y =>
            {
                var cellY = Math.Clamp((y + 0.5f) / cellSize - 0.5f, 0f, rows - 1);
                var top = (int)cellY;
                var bottom = Math.Min(top + 1, rows - 1);
                Span<float> source = stackalloc float[3];
                Span<float> tone = stackalloc float[ToneValueCount];
                for (int x = 0; x < width; x++)
                {
                    var cellX = Math.Clamp((x + 0.5f) / cellSize - 0.5f, 0f, columns - 1);
                    var left = (int)cellX;
                    var right = Math.Min(left + 1, columns - 1);
                    for (int i = 0; i < tone.Length; i++)
                    {
                        var upper = float.Lerp(cells[top * columns + left][i], cells[top * columns + right][i], cellX - left);
                        var lower = float.Lerp(cells[bottom * columns + left][i], cells[bottom * columns + right][i], cellX - left);
                        tone[i] = float.Lerp(upper, lower, cellY - top);
                    }

                    var difference = 0f;
                    for (int channel = 0; channel < 3; channel++)
                    {
                        source[channel] = generated.GetChannel(channel + 1)[y * width + x];
                        difference = Math.Max(difference, Math.Abs(source[channel] - tone[channel + 3]) / similarity);
                    }

                    var weight = MathF.Exp(-0.5f * difference * difference);
                    for (int channel = 0; channel < 3; channel++)
                    {
                        result.GetChannel(channel + 1)[y * width + x] = Math.Clamp(source[channel] + tone[channel] * weight, -1f, 1f);
                    }
                }
            });
            return result;
        }


        /// <summary>
        /// Gets the tone of the cells around what is replaced, a cell that shows something else is left out.
        /// </summary>
        /// <param name="original">The original image.</param>
        /// <param name="generated">The generated image.</param>
        /// <param name="mask">The mask of what was generated.</param>
        /// <param name="replacedMask">The mask of what is replaced.</param>
        /// <param name="alpha">How much of the generated image is shown, 0 to 1.</param>
        /// <param name="cellSize">The size of a cell in pixels.</param>
        /// <param name="columns">The number of cells across.</param>
        /// <param name="rows">The number of cells down.</param>
        private static List<ToneSample> GetToneSamples(ImageTensor original, ImageTensor generated, float[] mask, float[] replacedMask, float[] alpha, int cellSize, int columns, int rows)
        {
            const float tolerance = 0.11f;
            const float minAgreement = 0.1f;
            const float generatedWeight = 5f;
            var width = generated.Width;
            var weights = new float[rows * columns];
            var cells = new float[rows * columns][];
            for (int channel = 0; channel < 3; channel++)
            {
                var originalChannel = original.GetChannel(channel + 1);
                var generatedChannel = generated.GetChannel(channel + 1);
                for (int i = 0; i < alpha.Length; i++)
                {
                    if (replacedMask[i] > 0f || alpha[i] < 0.001f)
                        continue;

                    var cell = i / width / cellSize * columns + i % width / cellSize;
                    var weight = mask[i] > 0f ? generatedWeight : 1f;
                    cells[cell] ??= new float[ToneValueCount];
                    cells[cell][channel] += (originalChannel[i] - generatedChannel[i]) * weight;
                    cells[cell][channel + 3] += generatedChannel[i] * weight;
                    if (channel == 0)
                        weights[cell] += weight;
                }
            }

            var samples = new List<ToneSample>();
            for (int cell = 0; cell < cells.Length; cell++)
            {
                var values = cells[cell];
                if (values is null)
                    continue;

                TensorPrimitives.Divide(values, weights[cell], values);
                var difference = Math.Max(Math.Abs(values[0]), Math.Max(Math.Abs(values[1]), Math.Abs(values[2]))) / tolerance;
                var agreement = MathF.Exp(-0.5f * difference * difference);
                if (agreement > minAgreement)
                    samples.Add(new ToneSample(cell % columns, cell / columns, values, weights[cell] * agreement));
            }
            return samples;
        }


        /// <summary>
        /// Spreads the tone samples over every cell of the image, the nearest count the most.
        /// </summary>
        /// <param name="samples">The tone samples.</param>
        /// <param name="columns">The number of cells across.</param>
        /// <param name="rows">The number of cells down.</param>
        private static float[][] SpreadToneSamples(List<ToneSample> samples, int columns, int rows)
        {
            const float smoothing = 4f;
            var cells = new float[rows * columns][];
            Parallel.For(0, cells.Length, cell =>
            {
                var x = cell % columns;
                var y = cell / columns;
                var totalWeight = 0f;
                var values = new float[ToneValueCount];
                foreach (var sample in samples)
                {
                    var distance = (sample.X - x) * (sample.X - x) + (sample.Y - y) * (sample.Y - y) + smoothing;
                    var weight = sample.Weight / (distance * distance);
                    totalWeight += weight;
                    for (int i = 0; i < values.Length; i++)
                    {
                        values[i] += sample.Values[i] * weight;
                    }
                }
                TensorPrimitives.Divide(values, totalWeight, values);
                cells[cell] = values;
            });
            return cells;
        }


        /// <summary>
        /// The source pixels a canvas pixel is made of.
        /// </summary>
        /// <param name="Indexes">The positions of the source pixels.</param>
        /// <param name="Weights">How much each source pixel counts.</param>
        private sealed record PixelSamples(int[] Indexes, float[] Weights);


        /// <summary>
        /// The tone of a cell of the image.
        /// </summary>
        /// <param name="X">The column of the cell.</param>
        /// <param name="Y">The row of the cell.</param>
        /// <param name="Values">The difference to the original and the generated colour, three channels each.</param>
        /// <param name="Weight">How much the cell counts.</param>
        private sealed record ToneSample(int X, int Y, float[] Values, float Weight);
    }
}
