using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Threading;
using TensorStack.Common.Tensor;
using TensorStack.FastFlowLM.Common;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// An audio model loaded through the StrixFlow library (ACE-Step): the caption and lyrics are read on the CPU, the denoising steps run on
    /// the NPU and the latents are decoded to samples on the CPU.
    /// </summary>
    internal sealed unsafe class FastFlowLMAudioContext : FastFlowLMDiffusionContext
    {
        private const float DefaultSeconds = 60;

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMAudioContext"/> class.
        /// </summary>
        /// <param name="modelDirectory">The model folder.</param>
        /// <param name="kernelsDirectory">The folder of the kernel set of the model, null for the set built into StrixFlow.dll (open_kernels in the model folder first when STRIXFLOW_LOCAL_KERNELS is set).</param>
        /// <param name="componentPaths">The folders a weight file or tokenizer the model folder does not hold is looked for in, in order; null for none.</param>
        /// <param name="isLowMemory">Load each part of the model when a run needs it and unload it after, instead of keeping everything loaded.</param>
        /// <param name="logger">The logger.</param>
        public FastFlowLMAudioContext(string modelDirectory, string kernelsDirectory = null, IReadOnlyList<string> componentPaths = null, bool isLowMemory = false, ILogger logger = null)
            : base(modelDirectory, kernelsDirectory, componentPaths, "audio", isLowMemory, logger) { }

        public int SampleRate { get; private set; }
        public int Channels { get; private set; }
        public float MaxSeconds { get; private set; }


        /// <summary>
        /// Gets the length of a song.
        /// </summary>
        /// <param name="duration">The length asked for in seconds, 0 for a minute, or the longest song if shorter.</param>
        public float GetDuration(float duration)
        {
            return duration > 0 ? duration : MathF.Min(DefaultSeconds, MaxSeconds);
        }


        /// <summary>
        /// Generates a song.
        /// </summary>
        /// <param name="options">The options, the duration in seconds up to <see cref="MaxSeconds"/>.</param>
        /// <param name="stageCallback">The callback that receives each stage as it starts: text, step or decode, the step and the step count.</param>
        /// <param name="cancellationToken">The cancellation token, a song stops between its stages.</param>
        public AudioTensor Generate(GenerateAudioOptions options, Action<string, int, int> stageCallback, CancellationToken cancellationToken)
        {
            // Validate
            var duration = GetDuration(options.Duration);
            if (duration > MaxSeconds)
                throw new ArgumentException($"The model makes songs of up to {MaxSeconds:F0} seconds, {options.Duration} is not supported.", nameof(options));
            ThrowIfStepsNotSupported(options.Steps, nameof(options));
            ThrowIfSamplingNotSupported(options.GuidanceScale, options.Sampler, options.Scheduler, nameof(options));

            // LoRA
            SetLoras(options.Loras, nameof(options));

            // Generate
            fixed (byte* captionPointer = Utf8(options.Prompt ?? string.Empty))
            fixed (byte* negativePointer = GetNegativePrompt(options.NegativePrompt, options.GuidanceScale))
            fixed (byte* lyricsPointer = Utf8(options.Lyrics))
            fixed (byte* languagePointer = Utf8(options.Language))
            fixed (byte* keyscalePointer = Utf8(options.Keyscale))
            fixed (byte* timeSignaturePointer = Utf8(options.TimeSignature))
            {
                var request = new NativeApi.AudioRequest
                {
                    Caption = captionPointer,
                    Lyrics = lyricsPointer,
                    Language = languagePointer,
                    Seconds = duration,
                    Bpm = options.Bpm,
                    Keyscale = keyscalePointer,
                    TimeSignature = timeSignaturePointer,
                    Steps = options.Steps,
                    Seed = (ulong)Math.Max(0, options.Seed),
                    Sampling = CreateSampling(negativePointer, options.GuidanceScale, options.Sampler, options.Scheduler)
                };
                var samples = Generate<float>(static (model, data, onProgress, user, buffer, ref size) => NativeApi.sf_audio_generate(model, (NativeApi.AudioRequest*)data, onProgress, user, (float*)buffer, ref size), &request, "generate the song", stageCallback, cancellationToken, out _);

                // Result
                return new AudioTensor(samples, Channels, SampleRate);
            }
        }


        /// <summary>
        /// Reads the audio format of the model.
        /// </summary>
        protected override void ReadInfo()
        {
            NativeApi.ThrowOnError(NativeApi.sf_audio_info(Handle, out var sampleRate, out var channels, out var maxSeconds), "read the audio format");
            SampleRate = sampleRate;
            Channels = channels;
            MaxSeconds = maxSeconds;
        }
    }
}
