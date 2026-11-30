using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;

namespace TensorStack.VisionCpp.Common
{
    /// <summary>
    /// Default BackgroundOptions.
    /// </summary>
    public record BackgroundOptions : IRunOptions
    {
        public BackgroundMode Mode { get; init; }
        public bool IsTransparentSupported { get; init; } = true;
        public float MaskFill { get; set; } = 1;
    }


    /// <summary>
    /// Image BackgroundOptions.
    /// </summary>
    public record BackgroundImageOptions : BackgroundOptions
    {
        public ImageTensor Image { get; init; }
    }

}
