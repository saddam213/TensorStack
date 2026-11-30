using System.Collections.Generic;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;

namespace TensorStack.VisionCpp.Common
{
    /// <summary>
    /// Default InterpolationOptions.
    /// </summary>
    public abstract record InterpolationOptions : IRunOptions
    {
        public int Multiplier { get; init; }
    }


    /// <summary>
    /// Video InterpolationOptions.
    /// </summary>
    public sealed record InterpolationVideoOptions : InterpolationOptions
    {
        public VideoSequence Video { get; init; }
    }


    /// <summary>
    /// Stream InterpolationOptions.
    /// </summary>
    public sealed record InterpolationStreamOptions : InterpolationOptions
    {
        public int FrameCount { get; init; }
        public float FrameRate { get; init; }
        public IAsyncEnumerable<VideoFrame> Stream { get; init; }
    }

}
