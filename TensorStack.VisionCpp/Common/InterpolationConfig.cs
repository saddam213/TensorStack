namespace TensorStack.VisionCpp.Common
{
    /// <summary>
    /// Configuration for the frame interpolation pipeline.
    /// </summary>
    public record InterpolationConfig : VisionModelConfig
    {
        public int SizeMultiple { get; init; } = 32;
    }
}
