using System.Collections.Generic;
using TensorStack.Common.Tensor;

namespace TensorStack.FastFlowLM.Common
{
    public sealed record GenerateImageOptions
    {
        public int Seed { get; set; }
        public int Steps { get; set; }
        public string Prompt { get; set; }
        public string NegativePrompt { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public float GuidanceScale { get; set; }
        public float Strength { get; set; } = 1f;
        public SamplerType Sampler { get; set; }
        public SchedulerType Scheduler { get; set; }
        public IReadOnlyList<LoraOptions> Loras { get; set; }
        public ImageTensor MaskImage { get; set; }
        public ImageTensor StartImage { get; set; }
        public IReadOnlyList<ImageTensor> InputImages { get; set; }
    }
}
