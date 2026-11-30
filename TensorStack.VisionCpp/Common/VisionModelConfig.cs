namespace TensorStack.VisionCpp.Common
{
    /// <summary>
    /// Base configuration for a Vision.cpp model.
    /// </summary>
    public record VisionModelConfig
    {
        /// <summary>
        /// The model file, a ncnn .param file (the .bin is expected beside it) or a vision.cpp .gguf file.
        /// </summary>
        public string Path { get; init; }

        /// <summary>
        /// The Vulkan device index, -1 for CPU.
        /// </summary>
        public int DeviceIndex { get; init; } = -1;

        /// <summary>
        /// Use half precision on the GPU (ncnn only), some models need this disabled.
        /// </summary>
        public bool UseFp16 { get; init; } = true;
    }
}
