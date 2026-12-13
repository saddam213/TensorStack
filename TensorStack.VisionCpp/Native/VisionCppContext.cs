using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Tensor;

namespace TensorStack.VisionCpp.Native
{
    /// <summary>
    /// A loaded vision.cpp model producing a single channel map from an image.
    /// </summary>
    internal sealed unsafe class VisionCppContext : IDisposable
    {
        private readonly Lock _syncLock = new Lock();
        private readonly int _family;
        private nint _model;

        /// <summary>
        /// Initializes a new instance of the <see cref="VisionCppContext"/> class.
        /// </summary>
        /// <param name="modelPath">The GGUF model path.</param>
        /// <param name="family">The model family.</param>
        /// <param name="deviceIndex">Index of the Vulkan device, -1 for CPU.</param>
        public VisionCppContext(string modelPath, VisionCppModelFamily family, int deviceIndex)
        {
            if (!File.Exists(modelPath))
                throw new FileNotFoundException("vision.cpp model file not found", modelPath);

            _family = (int)family;
            var device = NativeLibraries.GetVisionCppDevice(deviceIndex);
            if (VisionCppApi.visp_model_load(modelPath, device, _family, out _model) == 0)
                throw new InvalidOperationException($"Failed to load vision.cpp model '{modelPath}': {NativeLibraries.GetVisionCppError()}");
        }


        /// <summary>
        /// Runs the model on an image.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="args">The model arguments, a point (x, y) or box (x1, y1, x2, y2) for Segment Anything.</param>
        /// <returns>A [1, 1, H, W] tensor in the range 0 to 1 at the input size.</returns>
        public Tensor<float> Run(ImageTensor image, int[] args = null)
        {
            lock (_syncLock)
            {
                ObjectDisposedException.ThrowIf(_model == nint.Zero, this);
                var width = image.Width;
                var height = image.Height;
                var pixels = GetPixels(image);
                var argCount = args?.Length ?? 0;
                fixed (byte* pixelPtr = pixels)
                fixed (int* argsPtr = args)
                {
                    var input = new VisionCppApi.visp_image_view
                    {
                        width = width,
                        height = height,
                        stride = width * 3,
                        format = VisionCppApi.ImageFormatRgb,
                        data = pixelPtr
                    };
                    var output = default(VisionCppApi.visp_image_view);
                    if (VisionCppApi.visp_model_compute(_model, _family, &input, 1, argsPtr, argCount, &output, out nint outputData) == 0)
                        throw new InvalidOperationException($"vision.cpp inference failed: {NativeLibraries.GetVisionCppError()}");

                    try
                    {
                        if (output.format != VisionCppApi.ImageFormatAlpha)
                            throw new InvalidOperationException($"Unexpected vision.cpp output format {output.format}");

                        return ReadOutput(output);
                    }
                    finally
                    {
                        VisionCppApi.visp_image_destroy(outputData);
                    }
                }
            }
        }


        /// <summary>
        /// Releases the native model.
        /// </summary>
        public void Dispose()
        {
            lock (_syncLock)
            {
                if (_model != nint.Zero)
                {
                    VisionCppApi.visp_model_destroy(_model, _family);
                    _model = nint.Zero;
                }
            }
        }


        /// <summary>
        /// Converts the image to interleaved 8 bit RGB.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <returns>System.Byte[].</returns>
        private static byte[] GetPixels(ImageTensor image)
        {
            var width = image.Width;
            var height = image.Height;
            var pixelCount = width * height;
            var data = image.Memory;
            var pixels = new byte[pixelCount * 3];
            Parallel.For(0, height, y =>
            {
                var source = data.Span;
                for (int i = y * width; i < (y + 1) * width; i++)
                {
                    pixels[i * 3 + 0] = source[i].DenormalizeToByte();
                    pixels[i * 3 + 1] = source[pixelCount + i].DenormalizeToByte();
                    pixels[i * 3 + 2] = source[pixelCount * 2 + i].DenormalizeToByte();
                }
            });
            return pixels;
        }


        /// <summary>
        /// Copies the 8 bit output map into a tensor.
        /// </summary>
        /// <param name="output">The output.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        private static Tensor<float> ReadOutput(VisionCppApi.visp_image_view output)
        {
            return TensorHelper.ReadMap((nint)output.data, output.stride, output.width, output.height);
        }
    }
}
