using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;

namespace TensorStack.VisionCpp.Common
{
    /// <summary>
    /// Default PoseOptions.
    /// </summary>
    public record PoseOptions : IRunOptions
    {
        public int Detections { get; set; } = 0;
        public float BodyConfidence { get; init; } = 0.4f;
        public float JointConfidence { get; init; } = 0.3f;
        public float ColorAlpha { get; init; } = 0.8f;
        public float JointRadius { get; init; } = 7f;
        public float BoneRadius { get; init; } = 8f;
        public float BoneThickness { get; init; } = 1f;
        public bool IsHandEnabled { get; init; } = true;
        public bool IsFaceEnabled { get; init; } = true;
        public bool IsTransparent { get; set; }
    }


    /// <summary>
    /// Image PoseOptions.
    /// </summary>
    public record PoseImageOptions : PoseOptions
    {
        public ImageTensor Image { get; init; }
    }
}
