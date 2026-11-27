// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using TensorStack.Common.Tensor;

namespace TensorStack.Media.Audio
{
    /// <summary>
    /// A chunk of audio captured from a recording device.
    /// </summary>
    public sealed class AudioCaptureChunk : AudioTensor
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="AudioCaptureChunk"/> class.
        /// </summary>
        /// <param name="samples">The interleaved samples, the buffer is used, not copied.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="timestamp">The <see cref="System.Diagnostics.Stopwatch"/> timestamp of the end of the chunk.</param>
        public AudioCaptureChunk(Memory<float> samples, int channels, int sampleRate, long timestamp)
            : base(samples, channels, sampleRate)
        {
            Timestamp = timestamp;
        }

        /// <summary>
        /// Gets the <see cref="System.Diagnostics.Stopwatch"/> timestamp taken when the chunk was read from the device, the end of the chunk.
        /// </summary>
        public long Timestamp { get; }


        /// <summary>
        /// Gets the peak level of the chunk, from 0 to 1.
        /// </summary>
        public float GetPeakLevel()
        {
            var peak = 0f;
            foreach (var sample in Span)
            {
                var level = Math.Abs(sample);
                if (level > peak)
                    peak = level;
            }
            return Math.Min(peak, 1f);
        }
    }
}
