// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;

namespace TensorStack.Media.Audio
{
    /// <summary>
    /// A clip of audio: a section of it, at a sample rate and a number of channels.
    /// </summary>
    public sealed record AudioClip
    {
        /// <summary>
        /// Gets the time in the audio the clip starts at.
        /// </summary>
        public TimeSpan Start { get; init; }

        /// <summary>
        /// Gets the exact length of the clip, zero for the audio from the start time to its end.
        /// A clip that runs past the end of the audio is filled with silence.
        /// </summary>
        public TimeSpan Duration { get; init; }

        /// <summary>
        /// Gets the sample rate of the clip, zero for the sample rate of the audio.
        /// </summary>
        public int SampleRate { get; init; }

        /// <summary>
        /// Gets the channels of the clip, zero for the channels of the audio.
        /// </summary>
        public int Channels { get; init; }


        /// <summary>
        /// Gets the sample rate of the clip of some audio.
        /// </summary>
        /// <param name="sourceSampleRate">The sample rate of the audio.</param>
        public int GetSampleRate(int sourceSampleRate)
        {
            return SampleRate > 0 ? SampleRate : sourceSampleRate;
        }


        /// <summary>
        /// Gets the channels of the clip of some audio.
        /// </summary>
        /// <param name="sourceChannels">The channels of the audio.</param>
        public int GetChannels(int sourceChannels)
        {
            return Channels > 0 ? Channels : sourceChannels;
        }


        /// <summary>
        /// Gets the length of the clip of some audio.
        /// </summary>
        /// <param name="sourceDuration">The length of the audio.</param>
        public TimeSpan GetDuration(TimeSpan sourceDuration)
        {
            if (Duration > TimeSpan.Zero)
                return Duration;

            // The audio from the start time to its end
            var start = Start > TimeSpan.Zero ? Start : TimeSpan.Zero;
            return sourceDuration > start ? sourceDuration - start : TimeSpan.Zero;
        }


        /// <summary>
        /// Gets the samples of each channel of the clip of some audio.
        /// </summary>
        /// <param name="sourceSampleRate">The sample rate of the audio.</param>
        /// <param name="sourceDuration">The length of the audio.</param>
        public long GetSampleCount(int sourceSampleRate, TimeSpan sourceDuration)
        {
            return (long)Math.Round(GetDuration(sourceDuration).TotalSeconds * GetSampleRate(sourceSampleRate), MidpointRounding.AwayFromZero);
        }
    }
}
