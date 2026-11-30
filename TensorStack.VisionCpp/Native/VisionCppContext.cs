using System;
using System.IO;
using System.Threading;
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
        /// <returns>A [1, 1, H, W] tensor in the range 0 to 1 at the input size.</returns>
        public Tensor<float> Run(ImageTensor image)
        {
            lock (_syncLock)
            {
                ObjectDisposedException.ThrowIf(_model == nint.Zero, this);
                var width = image.Width;
                var height = image.Height;
                var pixels = GetPixels(image);
                fixed (byte* pixelPtr = pixels)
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
                    if (VisionCppApi.visp_model_compute(_model, _family, &input, 1, null, 0, &output, out nint outputData) == 0)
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
            var pixelCount = image.Width * image.Height;
            var source = image.Span;
            var pixels = new byte[pixelCount * 3];
            for (int c = 0; c < 3; c++)
            {
                var channel = source.Slice(c * pixelCount, pixelCount);
                for (int i = 0; i < pixelCount; i++)
                {
                    pixels[i * 3 + c] = (byte)Math.Clamp((channel[i] + 1f) * 127.5f + 0.5f, 0f, 255f);
                }
            }
            return pixels;
        }


        /// <summary>
        /// Copies the 8 bit output map into a tensor.
        /// </summary>
        /// <param name="output">The output.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        private static Tensor<float> ReadOutput(VisionCppApi.visp_image_view output)
        {
            var result = new Tensor<float>([1, 1, output.height, output.width]);
            var destination = result.Memory.Span;
            for (int y = 0; y < output.height; y++)
            {
                var row = new ReadOnlySpan<byte>((byte*)output.data + (long)y * output.stride, output.width);
                var offset = y * output.width;
                for (int x = 0; x < output.width; x++)
                {
                    destination[offset + x] = row[x] / 255f;
                }
            }
            return result;
        }
    }
}
