using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using TensorStack.Common.Tensor;

namespace TensorStack.VisionCpp.Native
{
    /// <summary>
    /// A loaded ncnn network.
    /// </summary>
    internal sealed unsafe class NcnnNet : IDisposable
    {
        private const int MatAlignment = 64;
        private readonly Lock _syncLock = new Lock();
        private nint _option;
        private nint _net;

        /// <summary>
        /// Initializes a new instance of the <see cref="NcnnNet"/> class.
        /// </summary>
        /// <param name="paramPath">The .param file path.</param>
        /// <param name="deviceIndex">Index of the Vulkan device, -1 for CPU.</param>
        /// <param name="useFp16">if set to <c>true</c> use half precision on the GPU.</param>
        public NcnnNet(string paramPath, int deviceIndex, bool useFp16)
        {
            NativeLibraries.ThrowIfNotLoaded();
            var modelPath = Path.ChangeExtension(paramPath, ".bin");
            if (!File.Exists(paramPath))
                throw new FileNotFoundException("ncnn param file not found", paramPath);
            if (!File.Exists(modelPath))
                throw new FileNotFoundException("ncnn model file not found", modelPath);

            _option = NcnnApi.ncnn_option_create();
            NcnnApi.ncnn_option_set_use_vulkan_compute(_option, deviceIndex >= 0 ? 1 : 0);
            if (!useFp16)
            {
                NcnnApi.ncnn_option_set_use_fp16_packed(_option, 0);
                NcnnApi.ncnn_option_set_use_fp16_storage(_option, 0);
                NcnnApi.ncnn_option_set_use_fp16_arithmetic(_option, 0);
            }

            _net = NcnnApi.ncnn_net_create();
            NcnnApi.ncnn_net_set_option(_net, _option);
            if (deviceIndex >= 0)
                NcnnApi.ncnn_net_set_vulkan_device(_net, deviceIndex);

            if (NcnnApi.ncnn_net_load_param_w(_net, paramPath) != 0 || NcnnApi.ncnn_net_load_model_w(_net, modelPath) != 0)
            {
                Dispose();
                throw new InvalidOperationException($"Failed to load ncnn model '{paramPath}'");
            }
        }


        /// <summary>
        /// Runs the network.
        /// </summary>
        /// <param name="inputs">The inputs.</param>
        /// <param name="outputNames">The output blob names.</param>
        /// <returns>The output tensors, [1, C, H, W] for image blobs, [H, W] or [W] otherwise.</returns>
        public Tensor<float>[] Run(NcnnInput[] inputs, params string[] outputNames)
        {
            lock (_syncLock)
            {
                ObjectDisposedException.ThrowIf(_net == nint.Zero, this);
                var extractor = NcnnApi.ncnn_extractor_create(_net);
                var inputMats = new nint[inputs.Length];
                var inputBuffers = new nint[inputs.Length];
                try
                {
                    for (int i = 0; i < inputs.Length; i++)
                    {
                        inputMats[i] = CreateMat(inputs[i].Tensor, out inputBuffers[i]);
                        if (NcnnApi.ncnn_extractor_input(extractor, inputs[i].Name, inputMats[i]) != 0)
                            throw new InvalidOperationException($"Failed to set ncnn input '{inputs[i].Name}'");
                    }

                    var results = new Tensor<float>[outputNames.Length];
                    for (int i = 0; i < outputNames.Length; i++)
                    {
                        if (NcnnApi.ncnn_extractor_extract(extractor, outputNames[i], out nint outputMat) != 0)
                            throw new InvalidOperationException($"Failed to extract ncnn output '{outputNames[i]}'");

                        try
                        {
                            results[i] = ReadMat(outputMat);
                        }
                        finally
                        {
                            NcnnApi.ncnn_mat_destroy(outputMat);
                        }
                    }
                    return results;
                }
                finally
                {
                    NcnnApi.ncnn_extractor_destroy(extractor);
                    for (int i = 0; i < inputs.Length; i++)
                    {
                        if (inputMats[i] != nint.Zero)
                            NcnnApi.ncnn_mat_destroy(inputMats[i]);
                        if (inputBuffers[i] != nint.Zero)
                            NativeMemory.AlignedFree((void*)inputBuffers[i]);
                    }
                }
            }
        }


        /// <summary>
        /// Releases the native network.
        /// </summary>
        public void Dispose()
        {
            lock (_syncLock)
            {
                if (_net != nint.Zero)
                {
                    NcnnApi.ncnn_net_destroy(_net);
                    _net = nint.Zero;
                }
                if (_option != nint.Zero)
                {
                    NcnnApi.ncnn_option_destroy(_option);
                    _option = nint.Zero;
                }
            }
        }


        /// <summary>
        /// Creates a ncnn mat over a native copy of the tensor, channels are padded to the ncnn channel step.
        /// </summary>
        /// <param name="tensor">The tensor, [1, C, H, W], [C, H, W] or [N].</param>
        /// <param name="buffer">The native buffer backing the mat.</param>
        /// <returns>The native mat handle.</returns>
        private static nint CreateMat(Tensor<float> tensor, out nint buffer)
        {
            var source = tensor.Span;
            if (tensor.Rank == 1)
            {
                var length = tensor.Dimensions[0];
                buffer = (nint)NativeMemory.AlignedAlloc((nuint)(length * sizeof(float)), MatAlignment);
                source.CopyTo(new Span<float>((void*)buffer, length));
                return NcnnApi.ncnn_mat_create_external_1d(length, (void*)buffer, nint.Zero);
            }

            var channels = tensor.Dimensions[^3];
            var height = tensor.Dimensions[^2];
            var width = tensor.Dimensions[^1];
            var channelSize = height * width;
            var channelStep = GetChannelStep(channelSize);
            buffer = (nint)NativeMemory.AlignedAlloc((nuint)((long)channelStep * channels * sizeof(float)), MatAlignment);
            var destination = new Span<float>((void*)buffer, channelStep * channels);
            for (int c = 0; c < channels; c++)
            {
                source.Slice(c * channelSize, channelSize).CopyTo(destination.Slice(c * channelStep, channelSize));
            }
            return NcnnApi.ncnn_mat_create_external_3d(width, height, channels, (void*)buffer, nint.Zero);
        }


        /// <summary>
        /// Copies a ncnn mat into a managed tensor.
        /// </summary>
        /// <param name="mat">The mat.</param>
        /// <returns>Tensor&lt;System.Single&gt;.</returns>
        private static Tensor<float> ReadMat(nint mat)
        {
            var dims = NcnnApi.ncnn_mat_get_dims(mat);
            var width = NcnnApi.ncnn_mat_get_w(mat);
            var height = NcnnApi.ncnn_mat_get_h(mat);
            var channels = NcnnApi.ncnn_mat_get_c(mat);
            var data = NcnnApi.ncnn_mat_get_data(mat);
            if (dims == 1)
            {
                var vector = new Tensor<float>([width]);
                new ReadOnlySpan<float>(data, width).CopyTo(vector.Memory.Span);
                return vector;
            }

            if (dims == 2)
            {
                var matrix = new Tensor<float>([height, width]);
                new ReadOnlySpan<float>(data, height * width).CopyTo(matrix.Memory.Span);
                return matrix;
            }

            var channelSize = height * width;
            var channelStep = (int)NcnnApi.ncnn_mat_get_cstep(mat);
            var result = new Tensor<float>([1, channels, height, width]);
            var source = new ReadOnlySpan<float>(data, channelStep * (channels - 1) + channelSize);
            var destination = result.Memory.Span;
            for (int c = 0; c < channels; c++)
            {
                source.Slice(c * channelStep, channelSize).CopyTo(destination.Slice(c * channelSize, channelSize));
            }
            return result;
        }


        /// <summary>
        /// Gets the ncnn channel step for a channel of the given size.
        /// </summary>
        /// <param name="channelSize">Size of the channel.</param>
        /// <returns>System.Int32.</returns>
        private static int GetChannelStep(int channelSize)
        {
            return (channelSize + 3) / 4 * 4;
        }
    }


    /// <summary>
    /// A named ncnn network input.
    /// </summary>
    /// <param name="Name">The blob name.</param>
    /// <param name="Tensor">The tensor.</param>
    internal sealed record NcnnInput(string Name, Tensor<float> Tensor);
}
