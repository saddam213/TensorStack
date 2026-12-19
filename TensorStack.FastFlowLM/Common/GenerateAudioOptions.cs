using System.Collections.Generic;

namespace TensorStack.FastFlowLM.Common
{
    public sealed record GenerateAudioOptions
    {
        public int Seed { get; set; }
        public int Steps { get; set; }
        public string Prompt { get; set; }
        public string Lyrics { get; set; }
        public string NegativePrompt { get; set; }
        public float GuidanceScale { get; set; }
        public SamplerType Sampler { get; set; }
        public SchedulerType Scheduler { get; set; }
        public string Language { get; set; }
        public float Duration { get; set; }
        public int Bpm { get; set; }
        public string Keyscale { get; set; }
        public string TimeSignature { get; set; }
        public IReadOnlyList<LoraOptions> Loras { get; set; }
    }
}
