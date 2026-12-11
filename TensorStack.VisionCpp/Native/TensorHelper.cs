using System;
using System.Threading.Tasks;
using TensorStack.Common.Tensor;
using TensorPrimitives = System.Numerics.Tensors.TensorPrimitives;

namespace TensorStack.VisionCpp.Native
{
    /// <summary>
    /// Conversions between ImageTensor (RGBA, -1 to 1) and model tensors.
    /// </summary>
    internal static class TensorHelper
    {
        private static readonly float[] _unitBytes = CreateUnitBytes();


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
            TensorPrimitives.Clamp(map, 0f, 1f, map);
            TensorPrimitives.Multiply(map, 2f, map);
            if (isInverted)
                TensorPrimitives.Subtract(1f, map, map);
            else
                TensorPrimitives.Subtract(map, 1f, map);
        }


        /// <summary>
        /// Reads an 8 bit single channel map into a [1, 1, H, W] tensor in the range 0 to 1.
        /// </summary>
        /// <param name="data">The first row.</param>
        /// <param name="stride">The bytes between rows.</param>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        public static unsafe Tensor<float> ReadMap(nint data, long stride, int width, int height)
        {
            var result = new Tensor<float>(GC.AllocateUninitializedArray<float>(width * height), [1, 1, height, width]);
            var destination = result.Memory;
            Parallel.For(0, height, y =>
            {
                var row = new ReadOnlySpan<byte>((byte*)data + y * stride, width);
                var output = destination.Span.Slice(y * width, width);
                for (int x = 0; x < width; x++)
                {
                    output[x] = _unitBytes[row[x]];
                }
            });
            return result;
        }


        /// <summary>
        /// Creates the 0 to 1 float value of every byte.
        /// </summary>
        /// <returns>System.Single[].</returns>
        private static float[] CreateUnitBytes()
        {
            var values = new float[256];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = i / 255f;
            }
            return values;
        }
    }
}
