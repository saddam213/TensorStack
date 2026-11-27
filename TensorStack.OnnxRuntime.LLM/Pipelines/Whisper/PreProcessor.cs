// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using TensorStack.Common.Tensor;
using TensorPrimitives = System.Numerics.Tensors.TensorPrimitives;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Whisper
{
    /// <summary>
    /// Whisper audio pre-processing, splits audio into chunks of up to 30 seconds.
    /// </summary>
    public sealed class PreProcessor
    {
        public const int SampleRate = 16000;
        private const int FFTSize = 400;
        private const int HopLength = 160;
        private const int FrequencyBins = FFTSize / 2 + 1;
        private const int ChunkSamples = SampleRate * 30;
        private const int ChunkFrames = ChunkSamples / HopLength;
        private const int MinChunkSamples = SampleRate / 10;
        private const int SilenceWindowSamples = SampleRate / 50;
        private const int MaxSilenceSearchSamples = SampleRate * 2;
        private readonly int _numMels;
        private readonly float[] _melFilters;
        private readonly float[] _window;
        private readonly FourierTables _fourierTables;

        /// <summary>
        /// Initializes a new instance of the <see cref="PreProcessor"/> class.
        /// </summary>
        /// <param name="numMels">The number of mel bins, 80 or 128 (large-v3).</param>
        public PreProcessor(int numMels = 80)
        {
            _numMels = numMels;
            _window = HannWindow(FFTSize);
            _melFilters = CreateMelFilters(numMels);
            _fourierTables = CreateFourierTables();
        }

        /// <summary>
        /// Gets the number of mel bins.
        /// </summary>
        public int NumMels => _numMels;


        /// <summary>
        /// Splits the audio into chunks and computes the log-mel spectrogram of each.
        /// </summary>
        /// <param name="audioTensor">The input audio, 16 kHz.</param>
        /// <param name="chunkSeconds">The target chunk length in seconds, at most 30.</param>
        /// <returns>The log-mel spectrogram of each chunk, [1, numMels, 3000].</returns>
        public IReadOnlyList<Tensor<float>> ProcessInput(AudioTensor audioTensor, float chunkSeconds)
        {
            if (audioTensor.SampleRate != SampleRate)
                throw new ArgumentException($"Whisper requires {SampleRate} Hz audio, the input is {audioTensor.SampleRate} Hz.", nameof(audioTensor));

            var samples = GetMonoSamples(audioTensor); // Mono
            var chunkSamples = chunkSeconds <= 0
                ? ChunkSamples
                : Math.Clamp((int)Math.Round(chunkSeconds * SampleRate), SampleRate, ChunkSamples);

            var results = new List<Tensor<float>>();
            foreach (var (start, length) in GetChunks(samples, chunkSamples))
                results.Add(LogMelSpectrogram(samples.AsSpan(start, length)));

            return results.AsReadOnly();
        }


        /// <summary>
        /// Gets the chunk ranges, each chunk ends at the quietest point near its target length so words are not cut in half.
        /// </summary>
        /// <param name="samples">The samples.</param>
        /// <param name="chunkSamples">The target chunk length in samples.</param>
        private static IEnumerable<(int Start, int Length)> GetChunks(float[] samples, int chunkSamples)
        {
            var start = 0;
            var searchLength = Math.Min(MaxSilenceSearchSamples, chunkSamples / 4);
            while (start < samples.Length)
            {
                // Last chunk, a short overrun is kept in this chunk rather than becoming a tiny chunk of its own
                var remaining = samples.Length - start;
                if (remaining <= chunkSamples || (remaining <= chunkSamples + Math.Max(searchLength, MinChunkSamples) && remaining <= ChunkSamples))
                {
                    yield return (start, remaining);
                    yield break;
                }

                // Cut at the quietest window before the target end
                var targetEnd = start + chunkSamples;
                var end = FindQuietestPoint(samples, targetEnd - searchLength, targetEnd);
                yield return (start, end - start);
                start = end;
            }
        }


        /// <summary>
        /// Finds the centre of the lowest energy window within the range.
        /// </summary>
        /// <param name="samples">The samples.</param>
        /// <param name="rangeStart">The range start.</param>
        /// <param name="rangeEnd">The range end.</param>
        private static int FindQuietestPoint(float[] samples, int rangeStart, int rangeEnd)
        {
            var bestPoint = rangeEnd;
            var bestEnergy = double.MaxValue;
            for (int windowStart = rangeEnd - SilenceWindowSamples; windowStart >= rangeStart; windowStart -= SilenceWindowSamples / 2)
            {
                var energy = 0d;
                for (int i = windowStart; i < windowStart + SilenceWindowSamples; i++)
                    energy += samples[i] * samples[i];

                if (energy < bestEnergy)
                {
                    bestEnergy = energy;
                    bestPoint = windowStart + SilenceWindowSamples / 2;
                }
            }
            return bestPoint;
        }


        /// <summary>
        /// Computes the log-mel spectrogram, the samples are zero padded to 30 seconds first.
        /// </summary>
        /// <param name="samples">The samples, at most 30 seconds.</param>
        /// <returns>The spectrogram, [1, numMels, 3000].</returns>
        private Tensor<float> LogMelSpectrogram(ReadOnlySpan<float> samples)
        {
            // Pad
            var audio = new float[ChunkSamples];
            samples[..Math.Min(samples.Length, ChunkSamples)].CopyTo(audio);

            // STFT power, centred frames with reflect padding, the final (3001st) frame is dropped
            var melSpec = new float[ChunkFrames * _numMels]; // [frames, numMels]
            var frame = new float[FFTSize];
            var power = new float[FrequencyBins];
            for (int t = 0; t < ChunkFrames; t++)
            {
                var offset = t * HopLength - FFTSize / 2;
                for (int j = 0; j < FFTSize; j++)
                {
                    var index = offset + j;
                    if (index < 0)
                        index = -index;
                    else if (index >= audio.Length)
                        index = 2 * audio.Length - 2 - index;

                    frame[j] = audio[index] * _window[j];
                }

                for (int f = 0; f < FrequencyBins; f++)
                {
                    var real = TensorPrimitives.Dot(frame, _fourierTables.Cos.AsSpan(f * FFTSize, FFTSize));
                    var imaginary = TensorPrimitives.Dot(frame, _fourierTables.Sin.AsSpan(f * FFTSize, FFTSize));
                    power[f] = real * real + imaginary * imaginary;
                }

                for (int m = 0; m < _numMels; m++)
                    melSpec[t * _numMels + m] = TensorPrimitives.Dot(power, _melFilters.AsSpan(m * FrequencyBins, FrequencyBins));
            }

            // Mel, log10, clamp to 8 below the max and normalize
            var maxValue = float.NegativeInfinity;
            for (int i = 0; i < melSpec.Length; i++)
            {
                melSpec[i] = MathF.Log10(MathF.Max(melSpec[i], 1e-10f));
                maxValue = MathF.Max(maxValue, melSpec[i]);
            }
            var minValue = maxValue - 8.0f;

            // Result
            var result = new Tensor<float>([1, _numMels, ChunkFrames]);
            var resultSpan = result.Memory.Span;
            for (int m = 0; m < _numMels; m++)
            {
                for (int t = 0; t < ChunkFrames; t++)
                    resultSpan[m * ChunkFrames + t] = (MathF.Max(melSpec[t * _numMels + m], minValue) + 4.0f) / 4.0f;
            }
            return result;
        }


        /// <summary>
        /// Gets the samples as mono, channels are averaged.
        /// </summary>
        /// <param name="audioTensor">The audio tensor.</param>
        private static float[] GetMonoSamples(AudioTensor audioTensor)
        {
            return audioTensor.ToMono().Span.ToArray();
        }


        /// <summary>
        /// Computes the mel filters as librosa.filters.mel(sr=16000, n_fft=400, n_mels) does, which produced OpenAI's mel_filters.npz:
        /// Slaney mel scale from 0 to 8000 Hz, triangular filters with Slaney (area) normalization.
        /// </summary>
        /// <param name="numMels">The number of mel bins.</param>
        /// <returns>The filters, [numMels, 201].</returns>
        private static float[] CreateMelFilters(int numMels)
        {
            // Mel band edges, numMels + 2 points evenly spaced on the mel scale
            var minMel = HzToMel(0);
            var maxMel = HzToMel(SampleRate / 2.0);
            var melPoints = new double[numMels + 2];
            for (int i = 0; i < melPoints.Length; i++)
                melPoints[i] = MelToHz(minMel + (maxMel - minMel) * i / (numMels + 1));

            // Triangular filters over the FFT bin frequencies
            var filters = new float[numMels * FrequencyBins];
            for (int m = 0; m < numMels; m++)
            {
                var lower = melPoints[m];
                var center = melPoints[m + 1];
                var upper = melPoints[m + 2];
                var normalization = 2.0 / (upper - lower);
                for (int f = 0; f < FrequencyBins; f++)
                {
                    var frequency = (double)f * SampleRate / FFTSize;
                    var rising = (frequency - lower) / (center - lower);
                    var falling = (upper - frequency) / (upper - center);
                    filters[m * FrequencyBins + f] = (float)(Math.Max(0, Math.Min(rising, falling)) * normalization);
                }
            }
            return filters;
        }


        /// <summary>
        /// Creates the cosine and sine tables of the discrete Fourier transform for the first 201 bins of a 400 sample frame.
        /// A frame's real and imaginary parts at a bin are its dot products with that bin's cosine and sine rows.
        /// </summary>
        /// <returns>The cosine and sine tables, each [201, 400].</returns>
        private static FourierTables CreateFourierTables()
        {
            var cosTable = new float[FrequencyBins * FFTSize];
            var sinTable = new float[FrequencyBins * FFTSize];
            for (int f = 0; f < FrequencyBins; f++)
            {
                for (int j = 0; j < FFTSize; j++)
                {
                    var angle = 2 * Math.PI * (f * j % FFTSize) / FFTSize;
                    cosTable[f * FFTSize + j] = (float)Math.Cos(angle);
                    sinTable[f * FFTSize + j] = (float)Math.Sin(angle);
                }
            }
            return new FourierTables(cosTable, sinTable);
        }


        /// <summary>
        /// Converts hertz to the Slaney mel scale, linear below 1 kHz and logarithmic above.
        /// </summary>
        /// <param name="hz">The frequency in hertz.</param>
        private static double HzToMel(double hz)
        {
            const double linearStep = 200.0 / 3.0;
            const double logStart = 1000.0;
            var logStep = Math.Log(6.4) / 27.0;
            return hz < logStart
                ? hz / linearStep
                : logStart / linearStep + Math.Log(hz / logStart) / logStep;
        }


        /// <summary>
        /// Converts the Slaney mel scale to hertz.
        /// </summary>
        /// <param name="mel">The mel value.</param>
        private static double MelToHz(double mel)
        {
            const double linearStep = 200.0 / 3.0;
            const double logStart = 1000.0;
            var logStep = Math.Log(6.4) / 27.0;
            var logStartMel = logStart / linearStep;
            return mel < logStartMel
                ? mel * linearStep
                : logStart * Math.Exp(logStep * (mel - logStartMel));
        }


        /// <summary>
        /// Creates a periodic Hann window (torch.hann_window default).
        /// </summary>
        /// <param name="size">The size.</param>
        private static float[] HannWindow(int size)
        {
            var window = new float[size];
            for (int i = 0; i < size; i++)
                window[i] = 0.5f * (1 - MathF.Cos(2 * MathF.PI * i / size));
            return window;
        }


        /// <summary>
        /// The discrete Fourier transform cosine and sine tables.
        /// </summary>
        private sealed record FourierTables(float[] Cos, float[] Sin);
    }
}
