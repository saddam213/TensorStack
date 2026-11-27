// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TensorStack.Media.Audio
{
    /// <summary>
    /// Reads the levels of interleaved F32 PCM audio as it is decoded: the peak of each part of the audio, of every channel.
    /// Only the levels are kept, so the levels of long audio are read without the audio ever being all in memory.
    /// </summary>
    internal sealed class AudioLevelReader
    {
        private readonly List<float> _levels = new List<float>();
        private readonly byte[] _sampleBytes = new byte[sizeof(float)];
        private readonly int _samplesPerLevel;
        private int _sampleByteCount;
        private int _sampleCount;
        private float _peak;

        /// <summary>
        /// Initializes a new instance of the <see cref="AudioLevelReader"/> class.
        /// </summary>
        /// <param name="samplesPerLevel">The samples each level is the peak of, the samples of every channel.</param>
        public AudioLevelReader(int samplesPerLevel)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samplesPerLevel);
            _samplesPerLevel = samplesPerLevel;
        }


        /// <summary>
        /// Reads the next part of the audio, a sample that is split between two parts is kept until the rest of it is read.
        /// </summary>
        /// <param name="audioBytes">The F32 PCM audio bytes.</param>
        public void Read(ReadOnlyMemory<byte> audioBytes)
        {
            var source = audioBytes.Span;

            // The rest of the sample the last part ended in
            if (_sampleByteCount > 0)
            {
                var count = Math.Min(sizeof(float) - _sampleByteCount, source.Length);
                source.Slice(0, count).CopyTo(_sampleBytes.AsSpan(_sampleByteCount));
                source = source.Slice(count);
                _sampleByteCount += count;
                if (_sampleByteCount < sizeof(float))
                    return;

                _sampleByteCount = 0;
                AddSample(MemoryMarshal.Read<float>(_sampleBytes));
            }

            // Samples
            var remainder = source.Length % sizeof(float);
            foreach (var sample in MemoryMarshal.Cast<byte, float>(source.Slice(0, source.Length - remainder)))
            {
                AddSample(sample);
            }

            // The start of a sample the next part has the rest of
            if (remainder > 0)
            {
                source.Slice(source.Length - remainder).CopyTo(_sampleBytes);
                _sampleByteCount = remainder;
            }
        }


        /// <summary>
        /// Gets the levels that were read, each from 0 to 1, the last level is of the samples that were left.
        /// </summary>
        public float[] GetLevels()
        {
            var levels = new float[_levels.Count + (_sampleCount > 0 ? 1 : 0)];
            _levels.CopyTo(levels);
            if (_sampleCount > 0)
                levels[^1] = Math.Min(_peak, 1f);

            return levels;
        }


        /// <summary>
        /// Adds a sample to the level that is being read.
        /// </summary>
        /// <param name="sample">The sample.</param>
        private void AddSample(float sample)
        {
            var level = Math.Abs(sample);
            if (level > _peak)
                _peak = level;

            if (++_sampleCount < _samplesPerLevel)
                return;

            _levels.Add(Math.Min(_peak, 1f));
            _sampleCount = 0;
            _peak = 0f;
        }
    }
}
