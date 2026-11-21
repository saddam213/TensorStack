// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using TensorStack.Common.Audio;
using TensorStack.Common.Tensor;

namespace TensorStack.Common.Video
{
    public record VideoInfo
    {
        public string FileName { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public float FrameRate { get; init; }
        public int FrameCount { get; init; }
        public string VideoCodec { get; init; }
        public ImageTensor Thumbnail { get; init; }

        /// <summary>
        /// Gets the audio track information, null when the video has no audio.
        /// </summary>
        public AudioInfo Audio { get; init; }
        public bool HasAudio => Audio != null;
        public TimeSpan Duration => TimeSpan.FromSeconds(FrameCount / FrameRate);
    }
}
