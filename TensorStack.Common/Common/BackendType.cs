using System.ComponentModel.DataAnnotations;

namespace TensorStack.Common
{
    public enum BackendType
    {
        [Display(Name = "OnnxRuntime", ShortName = "Onnx", Description = "OnnxRuntime .NET model inference using TensorStack")]
        OnnxRuntime = 0,

        [Display(Name = "StableDiffusionCpp", ShortName = "StableDiffusion.cpp", Description = "GGML model inference using StableDiffusionCpp")]
        StableDiffusionCpp = 20,

        [Display(Name = "AudioCpp", ShortName = "Audio.cpp", Description = "GGML audio model inference using audio.cpp")]
        AudioCpp = 30,

        [Display(Name = "LlamaCpp", ShortName = "Llama.cpp", Description = "GGUF language model inference using llama.cpp")]
        LlamaCpp = 40,

        [Display(Name = "VisionCpp", ShortName = "Vision.cpp", Description = "Vision model inference using vision.cpp and ncnn")]
        VisionCpp = 50,

        [Display(Name = "FastFlowLM", ShortName = "FastFlowLM", Description = "NPU language model inference using FastFlowLM")]
        FastFlowLM = 60,

        // Deprecated
        HuggingFace = 10,
        PyTorch = 1000
    }
}
