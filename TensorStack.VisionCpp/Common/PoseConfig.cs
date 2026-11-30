using System.Collections.Generic;
using TensorStack.Common.Tensor;
using TensorStack.Common.Video;

namespace TensorStack.VisionCpp.Common
{
    /// <summary>
    /// Configuration for the whole body pose pipeline.
    /// </summary>
    public record PoseConfig : VisionModelConfig
    {
        public string DetectorPath { get; init; }
        public int DetectorSize { get; init; } = 640;
        public int PoseWidth { get; init; } = 288;
        public int PoseHeight { get; init; } = 384;
    }


    /// <summary>
    /// Video PoseOptions.
    /// </summary>
    public record PoseVideoOptions : PoseOptions
    {
        public VideoSequence Video { get; init; }
    }


    /// <summary>
    /// Stream PoseOptions.
    /// </summary>
    public record PoseStreamOptions : PoseOptions
    {
        public IAsyncEnumerable<VideoFrame> Stream { get; init; }
    }
}
