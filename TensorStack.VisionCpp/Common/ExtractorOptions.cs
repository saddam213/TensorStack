using System.Collections.Generic;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;

namespace TensorStack.VisionCpp.Common
{
    /// <summary>
    /// Default ExtractorOptions.
    /// </summary>
    public record ExtractorOptions : IRunOptions
    {
        public bool MergeInput { get; init; }
        public bool IsTileEnabled { get; init; }
        public int MaxTileSize { get; init; }
        public int TileOverlap { get; init; }
        public bool IsInverted { get; init; }
    }


    /// <summary>
    /// Image ExtractorOptions.
    /// </summary>
    public record ExtractorImageOptions : ExtractorOptions
    {
        public ImageTensor Image { get; init; }
    }


    /// <summary>
    /// Video ExtractorOptions.
    /// </summary>
    public record ExtractorVideoOptions : ExtractorOptions
    {
        public VideoSequence Video { get; init; }
    }


    /// <summary>
    /// Stream ExtractorOptions.
    /// </summary>
    public record ExtractorStreamOptions : ExtractorOptions
    {
        public IAsyncEnumerable<VideoFrame> Stream { get; init; }
    }
}
