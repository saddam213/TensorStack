// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.OnnxRuntime.LLM.Common;
using TensorStack.OnnxRuntime.LLM.Processing;
using TensorStack.OnnxRuntime.LLM.Sampler;
using TensorStack.OnnxRuntime.LLM.Tokenizers;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Whisper
{
    public class WhisperPipeline : EncoderDecoderPipeline<WhisperOptions>,
        IPipeline<GenerateResult, WhisperOptions, GenerateProgress>,
        IPipeline<GenerateResult[], WhisperSearchOptions, GenerateProgress>
    {
        public const int MaxTargetPositions = 448;
        private PreProcessor _preProcessor;
        private WhisperModelInfo _modelInfo;
        private Tensor<float> _currentAudioSample;

        /// <summary>
        /// Initializes a new instance of the <see cref="WhisperPipeline"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public WhisperPipeline(WhisperConfig configuration)
            : base(configuration) { }

        protected WhisperTokenizer WhisperTokenizer => Tokenizer as WhisperTokenizer;


        /// <summary>
        /// Loads the models and reads the model dimensions.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        public override async Task LoadAsync(CancellationToken cancellationToken = default)
        {
            await base.LoadAsync(cancellationToken);
            await GetModelInfoAsync();
        }


        /// <summary>
        /// Runs the GreedySearch inference
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>A Task&lt;GenerateResult&gt; representing the asynchronous operation.</returns>
        public async Task<GenerateResult> RunAsync(WhisperOptions options, IProgress<GenerateProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            // Audio
            await GetModelInfoAsync();
            var audioSamples = _preProcessor.ProcessInput(options.AudioInput, options.ChunkSize);
            var progress = new ChunkedProgress(audioSamples.Count, GetMaxLength(options), progressCallback);

            // Transcribe
            var result = new GenerateResult { Result = string.Empty };
            try
            {
                foreach (var sample in audioSamples)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await RunEncoderAsync(sample);
                    using (var sequence = await GreedySearchAsync(options, progress, cancellationToken))
                    {
                        result.Score += sequence.Score.ZeroIfInfinity();
                        result.PenaltyScore += sequence.PenaltyScore.ZeroIfInfinity();
                        result.Result += Tokenizer.Decode(sequence.Tokens);
                    }
                    progress.ChunkComplete();
                }
            }
            finally
            {
                ResetState();
            }

            // Result
            result.Result = result.Result.Trim();
            return result;
        }


        /// <summary>
        /// Runs the BeamSearch inference
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        public async Task<GenerateResult[]> RunAsync(WhisperSearchOptions options, IProgress<GenerateProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            // Audio
            await GetModelInfoAsync();
            var audioSamples = _preProcessor.ProcessInput(options.AudioInput, options.ChunkSize);
            var progress = new ChunkedProgress(audioSamples.Count, GetMaxLength(options), progressCallback);

            // Transcribe
            var results = new List<GenerateResult>();
            try
            {
                foreach (var sample in audioSamples)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await RunEncoderAsync(sample);
                    var sequences = await BeamSearchAsync(options, progress, cancellationToken);
                    try
                    {
                        if (results.Count == 0)
                        {
                            for (int beam = 0; beam < sequences.Length; beam++)
                                results.Add(new GenerateResult { Beam = beam, Result = string.Empty });
                        }

                        foreach (var result in results)
                        {
                            if (sequences.Length == 0)
                                break;

                            var sequence = sequences[result.Beam < sequences.Length ? result.Beam : 0];
                            result.Score += sequence.Score.ZeroIfInfinity();
                            result.PenaltyScore += sequence.PenaltyScore.ZeroIfInfinity();
                            result.Result += Tokenizer.Decode(sequence.Tokens);
                        }
                    }
                    finally
                    {
                        sequences.Dispose();
                    }
                    progress.ChunkComplete();
                }
            }
            finally
            {
                ResetState();
            }

            // Result
            foreach (var result in results)
                result.Result = result.Result.Trim();
            return [.. results];
        }


        /// <summary>
        /// Gets the logits processors.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>ILogitsProcessor[].</returns>
        protected override ILogitsProcessor[] GetLogitsProcessor(WhisperOptions options)
        {
            return [.. base.GetLogitsProcessor(options), new WhisperLogitsProcessor(WhisperTokenizer, GetPrompt(options).Count)];
        }


        /// <summary>
        /// Gets the token processors, the max length is limited to the decoder positional embedding.
        /// </summary>
        /// <param name="options">The options.</param>
        protected override ITokenProcessor[] GetTokenProcessors(WhisperOptions options)
        {
            return
            [
                new EOSTokenProcessor(options.MinLength, Tokenizer.EOS),
                new MaxLengthTokenProcessor(GetMaxLength(options))
            ];
        }


        /// <summary>
        /// Gets the sampler, deterministic log probability scoring for both greedy and beam search.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="isBeamSearch">if set to <c>true</c> the sampler is for beam search.</param>
        protected override SamplerBase GetSampler(WhisperOptions options, bool isBeamSearch)
        {
            return new LogProbabilitySampler(options, isBeamSearch ? Math.Max(2, options.Beams * 2) : 1);
        }


        /// <summary>
        /// Initialize decoder cache, the sequence starts with the decoder prompt.
        /// </summary>
        /// <param name="options">The options.</param>
        protected override async Task<Sequence> InitializeAsync(WhisperOptions options)
        {
            return new Sequence(await CreateCacheAsync(), GetPrompt(options));
        }


        /// <summary>
        /// Gets the decoder prompt: &lt;|startoftranscript|&gt; &lt;|lang|&gt; &lt;|task|&gt; &lt;|notimestamps|&gt;
        /// </summary>
        /// <param name="options">The options.</param>
        private List<long> GetPrompt(WhisperOptions options)
        {
            return
            [
                WhisperTokenizer.StartOfTranscriptToken,
                WhisperTokenizer.GetLanguageToken(options.Language),
                WhisperTokenizer.GetTaskToken(options.Task),
                WhisperTokenizer.NoTimestampsToken
            ];
        }


        /// <summary>
        /// Gets the max sequence length, limited to the decoder positional embedding.
        /// </summary>
        /// <param name="options">The options.</param>
        private static int GetMaxLength(WhisperOptions options)
        {
            return Math.Clamp(options.MaxLength, 1, MaxTargetPositions);
        }


        /// <summary>
        /// Run encoder for the specified audio sample
        /// </summary>
        /// <param name="audioSample">The audio sample.</param>
        /// <returns>A Task representing the asynchronous operation.</returns>
        private async Task RunEncoderAsync(Tensor<float> audioSample)
        {
            _currentAudioSample = audioSample;
            EncoderOutput = await RunEncoderAsync();
            _currentAudioSample = null;
        }


        /// <summary>
        /// Run encoder model.
        /// </summary>
        /// <returns>A Task&lt;Tensor`1&gt; representing the asynchronous operation.</returns>
        protected override async Task<Tensor<float>> RunEncoderAsync()
        {
            var modelInfo = await GetModelInfoAsync();
            var modelMetadata = await Encoder.LoadAsync();
            using (var parameters = new ModelParameters(modelMetadata))
            {
                // RunInferenceAsync requires pre-allocated outputs
                parameters.AddInput(_currentAudioSample);
                parameters.AddOutput([1, modelInfo.EncoderFrames, modelInfo.EncoderHiddenSize]);
                using (var results = await Encoder.RunInferenceAsync(parameters))
                {
                    return results[0].ToTensor();
                }
            }
        }


        /// <summary>
        /// Run decoder model
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        /// <returns>A Task&lt;Tensor`1&gt; representing the asynchronous operation.</returns>
        protected override async Task<Tensor<float>> RunDecoderAsync(Sequence sequence)
        {
            var modelInfo = await GetModelInfoAsync();
            var metadata = await Decoder.LoadAsync();
            var useCacheBranch = sequence.Initialize(sequence.Length);
            var inputIds = useCacheBranch
                ? new Tensor<long>(new long[] { sequence.Tokens[^1] }, [1, 1])
                : new Tensor<long>(sequence.Tokens.ToArray(), [1, sequence.Length]);
            using (var parameters = new ModelParameters(metadata))
            {
                // Inputs
                parameters.AddInput(inputIds);
                parameters.AddInput(EncoderOutput);
                foreach (var pastKeyValue in sequence.Cache)
                    parameters.AddInput(pastKeyValue, false);
                parameters.AddScalarInput(useCacheBranch);

                // Outputs
                foreach (var output in metadata.Outputs)
                    parameters.AddOutput();

                // Result
                var modelResult = Decoder.RunInference(parameters);
                using (var logitsResult = modelResult[0])
                {
                    var dimension = logitsResult.GetDimensions();
                    var logits = logitsResult.ToTensor(dimension[1..]);
                    if (!useCacheBranch)
                        logits = logits.Split().LastOrDefault();

                    var cacheLength = modelInfo.NumLayers * 4;
                    var presentKeyValues = modelResult.Skip(1).Take(cacheLength).ToArray();
                    foreach (var unusedOutput in modelResult.Skip(1 + cacheLength))
                        unusedOutput.Dispose();

                    sequence.UpdateCache(presentKeyValues, useCacheBranch);
                    return logits;
                }
            }
        }


        /// <summary>
        /// Gets the model dimensions from the ONNX metadata, falling back to the configuration when they are dynamic.
        /// Creates the pre-processor with the mel bin count the encoder expects.
        /// </summary>
        private async Task<WhisperModelInfo> GetModelInfoAsync()
        {
            if (_modelInfo is not null)
                return _modelInfo;

            var encoderMetadata = await Encoder.LoadAsync();
            var decoderMetadata = await Decoder.LoadAsync();
            var numMels = GetDimension(encoderMetadata.Inputs[0], 1, ((WhisperConfig)Configuration).NumMels);
            var encoderFrames = GetDimension(encoderMetadata.Outputs[0], 1, 1500);
            var encoderHiddenSize = GetEncoderHiddenSize(encoderMetadata);
            var (numLayers, numHeads, headDimension) = GetEncoderDecoderCacheDimensions(decoderMetadata);

            _preProcessor = new PreProcessor(numMels);
            _modelInfo = new WhisperModelInfo(numMels, encoderFrames, encoderHiddenSize, numLayers, numHeads, headDimension);
            return _modelInfo;
        }


        /// <summary>
        /// Gets a fixed dimension from the metadata.
        /// </summary>
        /// <param name="metadata">The metadata.</param>
        /// <param name="index">The dimension index.</param>
        /// <param name="defaultValue">The value used when the dimension is dynamic or missing.</param>
        private static int GetDimension(NamedMetadata metadata, int index, int defaultValue)
        {
            var dimensions = metadata.Dimensions;
            return index < dimensions.Length && dimensions[index] > 0 ? dimensions[index] : defaultValue;
        }


        /// <summary>
        /// Creates the Whisper Pipeline
        /// </summary>
        /// <param name="provider">The provider.</param>
        /// <param name="modelPath">The model path.</param>
        /// <param name="modelType">The model type.</param>
        /// <param name="decoderModel">The decoder model.</param>
        /// <param name="encoderModel">The encoder model.</param>
        /// <returns>WhisperPipeline.</returns>
        public static WhisperPipeline Create(ExecutionProvider provider, string modelPath, WhisperType modelType, string decoderModel = "decoder_model_merged.onnx", string encoderModel = "encoder_model.onnx")
        {
            return Create(provider, provider, modelPath, modelType, decoderModel, encoderModel);
        }


        /// <summary>
        /// Gets the mel bin count (feature_size) from the Hugging Face preprocessor_config.json.
        /// </summary>
        /// <param name="modelPath">The model path.</param>
        /// <returns>The mel bin count, or null when the file is missing or has none.</returns>
        private static int? GetPreprocessorMelBins(string modelPath)
        {
            var preprocessorConfig = Path.Combine(modelPath, "preprocessor_config.json");
            if (!File.Exists(preprocessorConfig))
                return null;

            try
            {
                using (var document = JsonDocument.Parse(File.ReadAllBytes(preprocessorConfig)))
                {
                    return document.RootElement.TryGetProperty("feature_size", out var featureSize) && featureSize.TryGetInt32(out var numMels) && numMels > 0
                        ? numMels
                        : null;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }


        /// <summary>
        /// Creates the Whisper Pipeline.
        /// The model dimensions are read from the ONNX metadata on load, the model type is the fallback when they are dynamic.
        /// </summary>
        /// <param name="encoderProvider">The encoder provider.</param>
        /// <param name="decoderProvider">The decoder provider.</param>
        /// <param name="modelPath">The model path.</param>
        /// <param name="modelType">The model type.</param>
        /// <param name="decoderModel">The decoder model.</param>
        /// <param name="encoderModel">The encoder model.</param>
        /// <returns>WhisperPipeline.</returns>
        public static WhisperPipeline Create(ExecutionProvider encoderProvider, ExecutionProvider decoderProvider, string modelPath, WhisperType modelType, string decoderModel = "decoder_model_merged.onnx", string encoderModel = "encoder_model.onnx")
        {
            // Encoder layers, Decoder layers, Heads, Hidden
            var (encoderLayers, decoderLayers, numHeads, hiddenSize) = modelType switch
            {
                WhisperType.Tiny => (4, 4, 6, 384),
                WhisperType.Base => (6, 6, 8, 512),
                WhisperType.Small => (12, 12, 12, 768),
                WhisperType.Medium => (24, 24, 16, 1024),
                WhisperType.Large => (32, 32, 20, 1280),
                WhisperType.LargeV3 => (32, 32, 20, 1280),
                WhisperType.Turbo => (32, 4, 20, 1280),
                _ => throw new ArgumentOutOfRangeException(nameof(modelType), modelType, "Unsupported Whisper model type")
            };

            var isLargeV3 = modelType is WhisperType.LargeV3 or WhisperType.Turbo;
            var vocabSize = isLargeV3 ? 51866 : 51865;
            var config = new WhisperConfig
            {
                NumMels = GetPreprocessorMelBins(modelPath) ?? (isLargeV3 ? 128 : 80),
                Tokenizer = new WhisperTokenizer(new TokenizerConfig
                {
                    BOS = 50258,
                    EOS = 50257,
                    Path = modelPath
                }),
                EncoderConfig = new EncoderConfig
                {
                    Path = Path.Combine(modelPath, encoderModel),
                    VocabSize = vocabSize,
                    NumHeads = numHeads,
                    NumLayers = encoderLayers,
                    NumKVHeads = numHeads,
                    HiddenSize = hiddenSize,
                },
                DecoderConfig = new DecoderConfig
                {
                    Path = Path.Combine(modelPath, decoderModel),
                    VocabSize = vocabSize,
                    NumHeads = numHeads,
                    NumLayers = decoderLayers,
                    NumKVHeads = numHeads,
                    HiddenSize = hiddenSize,
                }
            };

            config.EncoderConfig.SetProvider(encoderProvider);
            config.DecoderConfig.SetProvider(decoderProvider);
            return new WhisperPipeline(config);
        }


        /// <summary>
        /// The model dimensions.
        /// </summary>
        private sealed record WhisperModelInfo(int NumMels, int EncoderFrames, int EncoderHiddenSize, int NumLayers, int NumHeads, int HeadDimension);
    }
}
