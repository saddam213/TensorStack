using System.Collections.Generic;

namespace TensorStack.FastFlowLM.Common
{
    public sealed record GenerateVideoOptions
    {
        public int Seed { get; set; }
        public int Steps { get; set; }
        public string Prompt { get; set; }
        public string NegativePrompt { get; set; }
        public float GuidanceScale { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Frames { get; set; }
        public float FrameRate { get; set; }
        public SamplerType Sampler { get; set; }
        public SchedulerType Scheduler { get; set; }
        public IReadOnlyList<LoraOptions> Loras { get; set; }
    }
}
