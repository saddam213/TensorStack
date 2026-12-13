// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using TensorStack.Common.Tensor;

namespace TensorStack.Common.Audio
{
    /// <summary>
    /// The sample format of a WAV file.
    /// </summary>
    public enum WaveFormat
    {
        Pcm16 = 0,
        Float32 = 1
    }


    /// <summary>
    /// Writes audio as WAV, for backends that take audio as an encoded file or a file path.
    /// </summary>
    public static class WaveEncoder
    {
        private const int HeaderSize = 44;
        private const short FormatPcm = 1;
        private const short FormatFloat = 3;

        /// <summary>
        /// Encodes the audio as a WAV file.
        /// </summary>
        /// <param name="audio">The audio.</param>
        /// <param name="format">The sample format.</param>
        public static byte[] Encode(AudioTensor audio, WaveFormat format = WaveFormat.Pcm16)
        {
            return Encode(audio.Memory.Span[..(audio.Samples * audio.Channels)], audio.SampleRate, audio.Channels, format);
        }


        /// <summary>
        /// Encodes interleaved samples as a WAV file.
        /// </summary>
        /// <param name="samples">The interleaved samples in the range -1 to 1.</param>
        /// <param name="sampleRate">The sample rate.</param>
        /// <param name="channels">The number of channels.</param>
        /// <param name="format">The sample format.</param>
        public static byte[] Encode(ReadOnlySpan<float> samples, int sampleRate, int channels, WaveFormat format = WaveFormat.Pcm16)
        {
            var sampleSize = format == WaveFormat.Float32 ? 4 : 2;
            var blockAlign = channels * sampleSize;
            var dataSize = samples.Length * sampleSize;
            var wave = new byte[HeaderSize + dataSize];
            "RIFF"u8.CopyTo(wave);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(4), HeaderSize - 8 + dataSize);
            "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(16), 16);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(20), format == WaveFormat.Float32 ? FormatFloat : FormatPcm);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(22), (short)channels);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), sampleRate);
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), sampleRate * blockAlign);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(32), (short)blockAlign);
            BinaryPrimitives.WriteInt16LittleEndian(wave.AsSpan(34), (short)(sampleSize * 8));
            "data"u8.CopyTo(wave.AsSpan(36));
            BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(40), dataSize);

            var data = wave.AsSpan(HeaderSize);
            if (format == WaveFormat.Float32)
            {
                MemoryMarshal.AsBytes(samples).CopyTo(data);
                return wave;
            }

            for (int i = 0; i < samples.Length; i++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(data[(i * 2)..], (short)Math.Round(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue));
            }
            return wave;
        }


        /// <summary>
        /// Writes the audio to a WAV file.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="audio">The audio.</param>
        /// <param name="format">The sample format.</param>
        public static void Write(string fileName, AudioTensor audio, WaveFormat format = WaveFormat.Pcm16)
        {
            File.WriteAllBytes(fileName, Encode(audio, format));
        }
    }
}
