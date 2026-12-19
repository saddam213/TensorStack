namespace TensorStack.FastFlowLM.Common
{
    public sealed record LoraOptions
    {
        public string Path { get; set; }
        public float Strength { get; set; } = 1f;
    }
}
