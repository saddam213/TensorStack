// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using TensorStack.Common.Tensor;

namespace TensorStack.Media.Audio
{
    /// <summary>
    /// Records captured audio chunks in memory, the audio can be read for a range of capture time so it lines up with video captured on the same clock.
    /// </summary>
    public sealed class AudioRecording
    {
        private readonly object _lock = new object();
        private readonly List<AudioCaptureChunk> _chunks = new List<AudioCaptureChunk>();
        private double _startTimestamp = double.MaxValue;
        private long _sampleCount;
        private int _sampleRate;
        private int _channels;

        /// <summary>
        /// Gets the sample count per channel.
        /// </summary>
        public long Samples
        {
            get { lock (_lock) { return _sampleCount; } }
        }

        /// <summary>
        /// Gets the duration of the recorded audio.
        /// </summary>
        public TimeSpan Duration
        {
            get { lock (_lock) { return _sampleRate == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((double)_sampleCount / _sampleRate); } }
        }


        /// <summary>
        /// Adds a chunk to the recording, chunks must be added in the order they were captured.
        /// </summary>
        /// <param name="chunk">The chunk.</param>
        /// <exception cref="System.ArgumentException">The chunk format does not match the recording</exception>
        public void Add(AudioCaptureChunk chunk)
        {
            lock (_lock)
            {
                if (_chunks.Count == 0)
                {
                    _sampleRate = chunk.SampleRate;
                    _channels = chunk.Channels;
                }
                else if (chunk.SampleRate != _sampleRate || chunk.Channels != _channels)
                {
                    throw new ArgumentException("The chunk format does not match the recording.", nameof(chunk));
                }

                _chunks.Add(chunk);
                _sampleCount += chunk.Samples;

                // The device clock is steady and chunks are only ever read late, so the earliest start any chunk implies is the closest to the true start
                var startTimestamp = chunk.Timestamp - (double)_sampleCount / _sampleRate * Stopwatch.Frequency;
                if (startTimestamp < _startTimestamp)
                    _startTimestamp = startTimestamp;
            }
        }


        /// <summary>
        /// Gets all the recorded audio, null if nothing was recorded.
        /// </summary>
        public AudioTensor ToTensor()
        {
            lock (_lock)
            {
                if (_sampleCount == 0)
                    return null;

                return CreateTensor(0, _sampleCount);
            }
        }


        /// <summary>
        /// Gets the audio for a range of capture time, any part of the range that was not recorded is silent.
        /// </summary>
        /// <param name="startTimestamp">The <see cref="Stopwatch"/> timestamp of the start of the range.</param>
        /// <param name="endTimestamp">The <see cref="Stopwatch"/> timestamp of the end of the range.</param>
        /// <returns>The audio, null if nothing was recorded or the range is empty.</returns>
        public AudioTensor GetAudio(long startTimestamp, long endTimestamp)
        {
            lock (_lock)
            {
                if (_sampleCount == 0 || endTimestamp <= startTimestamp)
                    return null;

                var start = (long)Math.Round((startTimestamp - _startTimestamp) / Stopwatch.Frequency * _sampleRate);
                var count = (long)Math.Round((double)(endTimestamp - startTimestamp) / Stopwatch.Frequency * _sampleRate);
                if (count <= 0)
                    return null;

                return CreateTensor(start, count);
            }
        }


        /// <summary>
        /// Copies a range of the recorded samples to a new tensor, samples outside the recording are silent.
        /// </summary>
        /// <param name="start">The first sample, may be before the recording.</param>
        /// <param name="count">The sample count.</param>
        private AudioTensor CreateTensor(long start, long count)
        {
            var result = new float[checked(count * _channels)];
            var position = 0L;
            foreach (var chunk in _chunks)
            {
                // The part of the chunk inside the range
                var copyStart = Math.Max(start, position);
                var copyEnd = Math.Min(start + count, position + chunk.Samples);
                if (copyEnd > copyStart)
                {
                    var source = chunk.Span.Slice((int)(copyStart - position) * _channels, (int)(copyEnd - copyStart) * _channels);
                    source.CopyTo(result.AsSpan((int)(copyStart - start) * _channels));
                }

                position += chunk.Samples;
                if (position >= start + count)
                    break;
            }
            return new AudioTensor(result, _channels, _sampleRate);
        }
    }
}
