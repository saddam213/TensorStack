using TensorStack.LLM;

namespace TensorStack.FastFlowLM.Common
{
    public sealed record FastFlowLMOptions
    {
        public string ModelPath { get; set; }
        public PromptTemplate Template { get; set; } = PromptTemplate.Qwen35;
        public int ContextSize { get; set; }
        public int InitialContextSize { get; set; } = 8192;
        public int ContextGrowthSize { get; set; } = 4096;
    }
}