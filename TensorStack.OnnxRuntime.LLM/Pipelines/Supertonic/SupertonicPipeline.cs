// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Supertonic
{
    /// <summary>
    /// Supertonic TTS Pipeline.
    /// </summary>
    public class SupertonicPipeline : IPipeline<AudioTensor, SupertonicOptions, RunProgress>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SupertonicPipeline"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public SupertonicPipeline(SupertonicConfig configuration)
        {
            Configuration = configuration;
            Processor = new SupertonicProcessor(configuration.IndexerPath, configuration.VoiceStylePath);
            Prediction = new ModelSession(configuration.PredictorConfig);
            Encoder = new ModelSession(configuration.EncoderConfig);
            Estimator = new ModelSession(configuration.EstimatorConfig);
            Decoder = new ModelSession(configuration.DecoderConfig);
        }

        public SupertonicConfig Configuration { get; }
        public SupertonicProcessor Processor { get; }
        public ModelSession Prediction { get; }
        public ModelSession Encoder { get; }
        public ModelSession Estimator { get; }
        public ModelSession Decoder { get; }
        public IEnumerable<string> VoiceStyles => Processor.VoiceStyles;


        /// <summary>
        /// Loads the pipeline.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        public Task LoadAsync(CancellationToken cancellationToken = default)
        {
            // SupertonicPipeline pipelines are lazy loaded on first run
            return Task.CompletedTask;
        }


        /// <summary>
        /// Unloads the pipeline.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async Task UnloadAsync(CancellationToken cancellationToken = default)
        {
            await Task.WhenAll
            (
                Prediction.UnloadAsync(),
                Encoder.UnloadAsync(),
                Estimator.UnloadAsync(),
                Decoder.UnloadAsync()
            );
        }


        /// <summary>
        /// Run as an asynchronous operation.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async Task<AudioTensor> RunAsync(SupertonicOptions options, IProgress<RunProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(options.TextInput))
                throw new ArgumentException("No text to speak", nameof(options));
            if (options.Speed <= 0)
                throw new ArgumentOutOfRangeException(nameof(options), options.Speed, "Speed must be greater than 0");

            var audioBuffer = new List<float>();
            var voiceStyle = Processor.GetVoiceStyle(options.VoiceStyle);
            var silenceLength = (int)(Math.Max(0, options.SilenceDuration) * Configuration.SampleRate);
            var silenceBuffer = new float[silenceLength];

            // One random source per run, so each chunk gets its own noise
            var random = options.Seed > 0 ? new Random(options.Seed) : new Random();

            // Process text
            var textChunks = Processor.GetTextIds(options.TextInput, options.Language);
            var progress = 0;
            var progressTotal = options.Steps * textChunks.Count;
            var relayProgressCallback = new Action<long>((timestamp) =>
            {
                progress++;
                progressCallback?.Report(new RunProgress(progress, progressTotal, timestamp));
            });

            foreach (var textIds in textChunks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await RunInferenceAsync(textIds, voiceStyle, random, options.Steps, options.Speed, relayProgressCallback, cancellationToken);

                // The vocoder pads to whole latent chunks, keep only the predicted duration
                var audio = result.Audio.Memory.Span;
                var audioLength = Math.Clamp((int)(result.Duration * Configuration.SampleRate), 0, audio.Length);
                if (audioBuffer.Count > 0)
                    audioBuffer.AddRange(silenceBuffer);
                audioBuffer.AddRange(audio[..audioLength]);
            }

            return new AudioTensor(audioBuffer.ToArray(), 1, Configuration.SampleRate);
        }


        /// <summary>
        /// Run inference as an asynchronous operation.
        /// </summary>
        /// <param name="textIds">The text ids.</param>
        /// <param name="style">The style.</param>
        /// <param name="random">The random source for the initial noise.</param>
        /// <param name="totalStep">The total step.</param>
        /// <param name="speed">The speed.</param>
        /// <param name="progressCallback">The step progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private async Task<InferenceResult> RunInferenceAsync(Tensor<long> textIds, VoiceStyle style, Random random, int totalStep, float speed = 1.05f, Action<long> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var predictionResult = await PredictAsync(textIds, style.Dropout, cancellationToken);
            var duration = predictionResult.Memory.Span[0] / speed;
            var encoderResult = await EncodeAsync(textIds, style.Global, cancellationToken);
            var latents = PrepareLatents(random, duration);
            for (int step = 0; step < totalStep; step++)
            {
                var timestamp = Stopwatch.GetTimestamp();
                latents = await EstimateAsync(latents, encoderResult, style.Global, step, totalStep, cancellationToken);
                progressCallback?.Invoke(timestamp);
            }
            var decoderResult = await DecodeAsync(latents, cancellationToken);
            return new InferenceResult(decoderResult, duration);
        }


        /// <summary>
        /// Run duration prediction model
        /// </summary>
        /// <param name="textIds">The text ids.</param>
        /// <param name="styleDropout">The style dropout.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private async Task<Tensor<float>> PredictAsync(Tensor<long> textIds, Tensor<float> styleDropout, CancellationToken cancellationToken = default)
        {
            var metadata = await Prediction.LoadAsync();
            var textMask = new Tensor<float>([1, 1, textIds.Dimensions[1]], 1f);
            using (var parameters = new ModelParameters(metadata, cancellationToken))
            {
                parameters.AddInput(textIds);
                parameters.AddInput(styleDropout);
                parameters.AddInput(textMask);
                parameters.AddOutput([1]);
                using (var result = await Prediction.RunInferenceAsync(parameters))
                {
                    return result[0].ToTensor();
                }
            }
        }


        /// <summary>
        /// Run text encoder model
        /// </summary>
        /// <param name="textIds">The text ids.</param>
        /// <param name="styleGlobal">The style global.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private async Task<Tensor<float>> EncodeAsync(Tensor<long> textIds, Tensor<float> styleGlobal, CancellationToken cancellationToken = default)
        {
            var metadata = await Encoder.LoadAsync();
            var textMask = new Tensor<float>([1, 1, textIds.Dimensions[1]], 1f);
            using (var parameters = new ModelParameters(metadata, cancellationToken))
            {
                parameters.AddInput(textIds);
                parameters.AddInput(styleGlobal);
                parameters.AddInput(textMask);
                parameters.AddOutput([1, Configuration.TextEmbedSize, textIds.Dimensions[1]]);
                using (var result = await Encoder.RunInferenceAsync(parameters))
                {
                    return result[0].ToTensor();
                }
            }
        }


        /// <summary>
        /// Run vector estimate model
        /// </summary>
        /// <param name="latents">The latents.</param>
        /// <param name="textEmbeds">The text embeds.</param>
        /// <param name="styleGlobal">The style global.</param>
        /// <param name="step">The step.</param>
        /// <param name="steps">The steps.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private async Task<Tensor<float>> EstimateAsync(Tensor<float> latents, Tensor<float> textEmbeds, Tensor<float> styleGlobal, int step, int steps, CancellationToken cancellationToken = default)
        {
            var metadata = await Estimator.LoadAsync();
            var textMask = new Tensor<float>([1, 1, textEmbeds.Dimensions[2]], 1f);
            var latentMask = new Tensor<float>([1, 1, latents.Dimensions[2]], 1f);
            using (var parameters = new ModelParameters(metadata, cancellationToken))
            {
                parameters.AddInput(latents);
                parameters.AddInput(textEmbeds);
                parameters.AddInput(styleGlobal);
                parameters.AddInput(latentMask);
                parameters.AddInput(textMask);
                parameters.AddScalarInput(step);
                parameters.AddScalarInput(steps);
                parameters.AddOutput(latents.Dimensions);
                using (var vectorEstResult = await Estimator.RunInferenceAsync(parameters))
                {
                    return vectorEstResult[0].ToTensor();
                }
            }
        }


        /// <summary>
        /// Run decoder model
        /// </summary>
        /// <param name="latents">The latents.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private async Task<Tensor<float>> DecodeAsync(Tensor<float> latents, CancellationToken cancellationToken = default)
        {
            var metadata = await Decoder.LoadAsync();
            var bufferSize = Configuration.ScaleFactor * latents.Dimensions[2];
            using (var parameters = new ModelParameters(metadata, cancellationToken))
            {
                parameters.AddInput(latents);
                parameters.AddOutput([1, bufferSize]);
                using (var result = await Decoder.RunInferenceAsync(parameters))
                {
                    return result[0].ToTensor();
                }
            }
        }


        /// <summary>
        /// Prepares the latents.
        /// </summary>
        /// <param name="random">The random source.</param>
        /// <param name="duration">The duration.</param>
        private Tensor<float> PrepareLatents(Random random, float duration)
        {
            var audioLength = Math.Max(1, (int)(duration * Configuration.SampleRate));
            var chunkSize = Configuration.BaseChunkSize * Configuration.ChunkCompressFactor;
            var latentLen = (audioLength + chunkSize - 1) / chunkSize;
            var latentDim = Configuration.LatentDim * Configuration.ChunkCompressFactor;
            var latents = random.NextTensor([1, latentDim, latentLen]);
            return latents;
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            Prediction.Dispose();
            Encoder.Dispose();
            Estimator.Dispose();
            Decoder.Dispose();
        }


        /// <summary>
        /// Creates the SupertonicPipeline
        /// </summary>
        /// <param name="modelPath">The model path.</param>
        /// <param name="provider">The provider.</param>
        /// <returns>SupertonicPipeline.</returns>
        public static SupertonicPipeline Create(string modelPath, ExecutionProvider provider)
        {
            var config = new SupertonicConfig
            {
                LatentDim = 24,
                SampleRate = 44100,
                ScaleFactor = 3072,
                BaseChunkSize = 512,
                TextEmbedSize = 256,
                ChunkCompressFactor = 6,
                VoiceStylePath = Path.Combine(modelPath, "voice_styles"),
                IndexerPath = Path.Combine(modelPath, "unicode_indexer.json"),
                PredictorConfig = new ModelConfig
                {
                    ExecutionProvider = provider,
                    Path = Path.Combine(modelPath, "duration_predictor.onnx")
                },
                EncoderConfig = new ModelConfig
                {
                    ExecutionProvider = provider,
                    Path = Path.Combine(modelPath, "text_encoder.onnx")
                },
                EstimatorConfig = new ModelConfig
                {
                    ExecutionProvider = provider,
                    Path = Path.Combine(modelPath, "vector_estimator.onnx")
                },
                DecoderConfig = new ModelConfig
                {
                    ExecutionProvider = provider,
                    Path = Path.Combine(modelPath, "vocoder.onnx"),
                }
            };
            return new SupertonicPipeline(config);
        }


        private record InferenceResult(Tensor<float> Audio, float Duration);
    }
}
