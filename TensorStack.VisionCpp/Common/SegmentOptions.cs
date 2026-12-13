using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;

namespace TensorStack.VisionCpp.Common
{
    /// <summary>
    /// Image SegmentOptions, a point prompt or a box prompt when Width and Height are set.
    /// </summary>
    public record SegmentImageOptions : IRunOptions
    {
        public ImageTensor Image { get; init; }
        public int PosX { get; init; }
        public int PosY { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
    }
}
