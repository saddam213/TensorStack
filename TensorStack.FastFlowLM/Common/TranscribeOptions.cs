using TensorStack.Common.Tensor;

namespace TensorStack.FastFlowLM.Common
{
    public sealed record TranscribeOptions
    {
        public string Language { get; set; }
        public int ChunkDuration { get; set; }
        public AudioTensor InputAudio { get; set; }
    }
}