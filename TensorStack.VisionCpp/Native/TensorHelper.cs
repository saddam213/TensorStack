using System;
using TensorStack.Common.Tensor;

namespace TensorStack.VisionCpp.Native
{
    /// <summary>
    /// Conversions between ImageTensor (RGBA, -1 to 1) and model tensors.
    /// </summary>
    internal static class TensorHelper
    {
        /// <summary>
        /// Creates a [1, 3, H, W] model input from an image, value = (pixel in 0 to 1) * scale - mean.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="scale">The scale.</param>
        /// <param name="mean">The per channel mean, null for none.</param>
        /// <param name="isBgr">if set to <c>true</c> output the channels in BGR order.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        public static Tensor<float> CreateInput(ImageTensor image, float scale, float[] mean, bool isBgr)
        {
            var pixelCount = image.Width * image.Height;
            var source = image.Span;
            var result = new Tensor<float>([1, 3, image.Height, image.Width]);
            var destination = result.Memory.Span;
            for (int c = 0; c < 3; c++)
            {
                var sourceChannel = source.Slice((isBgr ? 2 - c : c) * pixelCount, pixelCount);
                var destinationChannel = destination.Slice(c * pixelCount, pixelCount);
                var channelScale = scale * 0.5f;
                var channelOffset = scale * 0.5f - (mean == null ? 0f : mean[c]);
                for (int i = 0; i < pixelCount; i++)
                {
                    destinationChannel[i] = sourceChannel[i] * channelScale + channelOffset;
                }
            }
            return result;
        }


        /// <summary>
        /// Converts a 0 to 1 map to the -1 to 1 image range in place, optionally inverting it.
        /// </summary>
        /// <param name="map">The map.</param>
        /// <param name="isInverted">if set to <c>true</c> invert the map.</param>
        public static void ToImageRange(Span<float> map, bool isInverted)
        {
            for (int i = 0; i < map.Length; i++)
            {
                var value = Math.Clamp(map[i], 0f, 1f);
                map[i] = isInverted ? 1f - value * 2f : value * 2f - 1f;
            }
        }
    }
}
