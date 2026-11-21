// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;

namespace TensorStack.Common.Tensor
{
    /// <summary>
    /// Class to handle audio in Tensor format.
    /// The tensor shape is [Samples, Channels] and the data is interleaved PCM (frame by frame, one value per channel),
    /// the same layout as ffmpeg, WAV, stable-diffusion.cpp and audio.cpp, so the buffer can be passed to them as is.
    /// Implements the <see cref="Tensor{float}" />
    /// </summary>
    /// <seealso cref="Tensor{float}" />
    public class AudioTensor : Tensor<float>
    {
        protected int _sampleRate;

        /// <summary>
        /// Initializes a new instance of the <see cref="AudioTensor"/> class.
        /// </summary>
        /// <param name="tensor">The interleaved audio tensor, shape [Samples, Channels].</param>
        /// <param name="sampleRate">The source audio sample rate.</param>
        public AudioTensor(Tensor<float> tensor, int sampleRate = 16000)
            : base(tensor.Memory, tensor.Dimensions)
        {
            _sampleRate = sampleRate;
            ThrowIfInvalid();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="AudioTensor"/> class with silence.
        /// </summary>
        /// <param name="samples">The samples per channel.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="sampleRate">The sample rate.</param>
        public AudioTensor(int samples, int channels, int sampleRate)
            : base([samples, channels])
        {
            _sampleRate = sampleRate;
            ThrowIfInvalid();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="AudioTensor"/> class from an interleaved buffer.
        /// </summary>
        /// <param name="samples">The interleaved samples, the buffer is used, not copied.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="sampleRate">The sample rate.</param>
        public AudioTensor(Memory<float> samples, int channels, int sampleRate)
            : base(samples, [GetSampleCount(samples.Length, channels), channels])
        {
            _sampleRate = sampleRate;
            ThrowIfInvalid();
        }

        /// <summary>
        /// Gets the audio channel count (Mono, Stereo etc)
        /// </summary>
        public int Channels => Dimensions[1];

        /// <summary>
        /// Gets the sample count per channel (frames).
        /// </summary>
        public int Samples => Dimensions[0];

        /// <summary>
        /// Gets the sample rate.
        /// </summary>
        public int SampleRate => _sampleRate;

        /// <summary>
        /// Gets the duration.
        /// </summary>
        public TimeSpan Duration => TimeSpan.FromSeconds((double)Samples / SampleRate);


        /// <summary>
        /// Splits the Audio specified second chunks.
        /// </summary>
        /// <param name="seconds">The seconds.</param>
        public IEnumerable<AudioTensor> Chunk(float seconds)
        {
            var samplesPerChunk = (int)Math.Round(seconds * SampleRate);
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(samplesPerChunk, 0, nameof(seconds));
            for (int start = 0; start < Samples; start += samplesPerChunk)
            {
                yield return CreateSequence(start, Math.Min(samplesPerChunk, Samples - start));
            }
        }


        /// <summary>
        /// Gets a chunk of audio from the start.
        /// </summary>
        /// <param name="lengthSeconds">The length seconds.</param>
        /// <returns>AudioTensor.</returns>
        public AudioTensor GetSequence(float lengthSeconds)
        {
            return GetSequence(0, lengthSeconds);
        }


        /// <summary>
        /// Gets a chunk of audio, the chunk is clamped to the available samples.
        /// </summary>
        /// <param name="startSeconds">The start seconds.</param>
        /// <param name="lengthSeconds">The length seconds.</param>
        /// <returns>AudioTensor.</returns>
        public AudioTensor GetSequence(float startSeconds, float lengthSeconds)
        {
            var start = Math.Clamp((int)Math.Round(startSeconds * SampleRate), 0, Samples - 1);
            var count = Math.Clamp((int)Math.Round(lengthSeconds * SampleRate), 1, Samples - start);
            return CreateSequence(start, count);
        }


        /// <summary>
        /// Gets the samples of one channel.
        /// </summary>
        /// <param name="channel">The zero-based channel index.</param>
        public float[] GetChannel(int channel)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(channel);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(channel, Channels);

            var channels = Channels;
            var source = Span;
            var result = new float[Samples];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = source[i * channels + channel];
            }
            return result;
        }


        /// <summary>
        /// Mixes the audio channels down to mono.
        /// </summary>
        /// <returns>The mono audio, the same instance when the audio is already mono.</returns>
        public AudioTensor ToMono()
        {
            if (Channels == 1)
                return this;

            // Mix
            var channels = Channels;
            var source = Span;
            var result = new float[Samples];
            for (int i = 0; i < result.Length; i++)
            {
                var sum = 0f;
                var frame = source.Slice(i * channels, channels);
                for (int c = 0; c < channels; c++)
                {
                    sum += frame[c];
                }
                result[i] = sum / channels;
            }

            // Result
            return new AudioTensor(result, 1, SampleRate);
        }


        /// <summary>
        /// Copies the audio to a planar buffer (all of channel 0, then channel 1 etc), the [Channels, Samples] layout used by PyTorch and NumPy.
        /// </summary>
        public float[] ToPlanar()
        {
            var channels = Channels;
            var samples = Samples;
            var source = Span;
            var result = new float[source.Length];
            for (int c = 0; c < channels; c++)
            {
                var destination = result.AsSpan(c * samples, samples);
                for (int i = 0; i < samples; i++)
                {
                    destination[i] = source[i * channels + c];
                }
            }
            return result;
        }


        /// <summary>
        /// Creates an AudioTensor from a planar buffer (all of channel 0, then channel 1 etc), the [Channels, Samples] layout used by PyTorch and NumPy.
        /// </summary>
        /// <param name="samples">The planar samples.</param>
        /// <param name="channels">The channels.</param>
        /// <param name="sampleRate">The sample rate.</param>
        public static AudioTensor FromPlanar(ReadOnlySpan<float> samples, int channels, int sampleRate)
        {
            var sampleCount = GetSampleCount(samples.Length, channels);
            var result = new float[samples.Length];
            for (int c = 0; c < channels; c++)
            {
                var source = samples.Slice(c * sampleCount, sampleCount);
                for (int i = 0; i < sampleCount; i++)
                {
                    result[i * channels + c] = source[i];
                }
            }
            return new AudioTensor(result, channels, sampleRate);
        }


        /// <summary>
        /// Copies a range of samples to a new AudioTensor.
        /// </summary>
        /// <param name="start">The first sample.</param>
        /// <param name="count">The sample count.</param>
        private AudioTensor CreateSequence(int start, int count)
        {
            var samples = Span.Slice(start * Channels, count * Channels).ToArray();
            return new AudioTensor(samples, Channels, SampleRate);
        }


        /// <summary>
        /// Gets the samples per channel of an interleaved buffer.
        /// </summary>
        /// <param name="length">The buffer length.</param>
        /// <param name="channels">The channels.</param>
        private static int GetSampleCount(int length, int channels)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(channels, 0, nameof(channels));
            if (length % channels != 0)
                throw new ArgumentException("Audio buffer does not contain a whole number of frames.", nameof(length));

            return length / channels;
        }


        /// <summary>
        /// Throws if Dimensions are invalid.
        /// </summary>
        protected void ThrowIfInvalid()
        {
            if (Dimensions.Length != 2)
                throw new ArgumentException($"Audio tensor must have shape [Samples, Channels], got rank {Dimensions.Length}.");

            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(Samples, 0, nameof(Samples));
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(Channels, 0, nameof(Channels));
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(SampleRate, 0, nameof(SampleRate));
        }
    }
}
