// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Pipeline;
using TensorStack.Common.Tensor;
using TensorStack.OnnxRuntime;
using TensorStack.OnnxRuntime.LLM.Cache;
using TensorStack.OnnxRuntime.LLM.Common;
using TensorStack.OnnxRuntime.LLM.Processing;
using TensorStack.OnnxRuntime.LLM.Tokenizers;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Phi
{
    public class Phi3Pipeline : DecoderPipeline<GenerateOptions>,
        IPipeline<GenerateResult, GenerateOptions, GenerateProgress>,
        IPipeline<GenerateResult[], SearchOptions, GenerateProgress>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="Phi3Pipeline"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public Phi3Pipeline(Phi3Config configuration)
            : base(configuration.Tokenizer, configuration.DecoderConfig)
        {
            Configuration = configuration;
        }

        public Phi3Config Configuration { get; }


        /// <summary>
        /// Runs the GreedySearch inference
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public virtual async Task<GenerateResult> RunAsync(GenerateOptions options, IProgress<GenerateProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            await TokenizePromptAsync(options);
            using (var sequence = await GreedySearchAsync(options, progressCallback, cancellationToken))
            {
                return new GenerateResult
                {
                    Score = sequence.Score,
                    Result = Tokenizer.Decode(GetOutputTokens(sequence))
                };
            }
        }


        /// <summary>
        /// Runs the BeamSearch inference
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        public async Task<GenerateResult[]> RunAsync(SearchOptions options, IProgress<GenerateProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            await TokenizePromptAsync(options);

            var sequences = await BeamSearchAsync(options, progressCallback, cancellationToken);
            try
            {
                var results = new GenerateResult[sequences.Length];
                for (int beam = 0; beam < sequences.Length; beam++)
                {
                    results[beam] = new GenerateResult
                    {
                        Beam = beam,
                        Score = sequences[beam].Score,
                        PenaltyScore = sequences[beam].PenaltyScore,
                        Result = Tokenizer.Decode(GetOutputTokens(sequences[beam]))
                    };
                }
                return results;
            }
            finally
            {
                sequences.Dispose();
            }
        }


        /// <summary>
        /// Tokenize the prompt, BOS is added at the start.
        /// </summary>
        /// <param name="options">The options.</param>
        protected override async Task TokenizePromptAsync(GenerateOptions options)
        {
            var tokenizerResult = await Tokenizer.EncodeAsync(options.Prompt);
            var promptIds = tokenizerResult.InputIds.Memory.ToArray();
            long[] inputIds = promptIds.Length > 0 && promptIds[0] == Tokenizer.BOS
                ? promptIds
                : [Tokenizer.BOS, .. promptIds];
            TokenizerOutput = new TokenizerResult(inputIds, Enumerable.Repeat(1L, inputIds.Length).ToArray());
        }


        /// <summary>
        /// Gets the token processors, the lengths count generated tokens.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>ITokenProcessor[].</returns>
        protected override ITokenProcessor[] GetTokenProcessors(GenerateOptions options)
        {
            return
            [
                new EOSTokenProcessor
                (
                    options.MinLength + 1, // + the seed token
                    Tokenizer.EOS,
                    32000, // <|endoftext|>
                    32001, // <|assistant|>
                    32007  // <|end|>
                ),
                new MaxLengthTokenProcessor(options.MaxLength + 1)
            ];
        }


        /// <summary>
        /// Gets the generated tokens, the first sequence token is the last prompt token.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        protected override IEnumerable<long> GetOutputTokens(Sequence sequence)
        {
            return sequence.Tokens.Skip(1);
        }


        /// <summary>
        /// Initialize the Decoder cache, pre-fills every prompt token except the last, which seeds the sequence.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>A Task&lt;Sequence&gt; representing the asynchronous operation.</returns>
        protected override async Task<Sequence> InitializeAsync(GenerateOptions options)
        {
            var modelMetadata = await Decoder.LoadAsync();
            var (numLayers, numKVHeads, headDimension) = GetCacheDimensions(modelMetadata);
            var kvCache = new KVCacheDecoder(modelMetadata, numLayers, numKVHeads, headDimension);
            var promptIds = TokenizerOutput.InputIds.Memory.ToArray();
            var sequence = new Sequence(kvCache, promptIds[^1]);
            sequence.Initialize(0);

            // Pre-fill
            var prefillLength = promptIds.Length - 1;
            if (prefillLength > 0)
            {
                var inputIds = new Tensor<long>(promptIds[..prefillLength], [1, prefillLength]);
                var positionIds = GetPositionIds(modelMetadata, 0, prefillLength);
                var attentionMask = new Tensor<long>([1, prefillLength], 1);
                RunDecoderInternal(modelMetadata, sequence, inputIds, positionIds, attentionMask, false);
            }
            return sequence;
        }


        /// <summary>
        /// Run decoder model
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        /// <returns>A Task&lt;Tensor`1&gt; representing the asynchronous operation.</returns>
        protected override async Task<Tensor<float>> RunDecoderAsync(Sequence sequence)
        {
            // The newest token's index in the full prompt + generated stream
            var modelMetadata = await Decoder.LoadAsync();
            var position = TokenizerOutput.Length - 1 + sequence.Tokens.Count - 1;
            var inputIds = new Tensor<long>([1, 1], sequence.Tokens[^1]);
            var positionIds = GetPositionIds(modelMetadata, position);
            var attentionMask = new Tensor<long>([1, position + 1], 1);
            return RunDecoderInternal(modelMetadata, sequence, inputIds, positionIds, attentionMask, true);
        }


        /// <summary>
        /// Runs the decoder
        /// </summary>
        /// <param name="modelMetadata">The model metadata.</param>
        /// <param name="sequence">The sequence.</param>
        /// <param name="inputIds">The input ids.</param>
        /// <param name="positionIds">The position ids, null when the model has none.</param>
        /// <param name="attentionMask">The attention mask.</param>
        /// <param name="returnLogits">if set to <c>true</c> return the logits of the last position, otherwise null.</param>
        private Tensor<float> RunDecoderInternal(ModelMetadata modelMetadata, Sequence sequence, Tensor<long> inputIds, Tensor<long> positionIds, Tensor<long> attentionMask, bool returnLogits)
        {
            using (var parameters = new ModelParameters(modelMetadata))
            {
                // Inputs, bound by name in model order
                AddDecoderInputs(parameters, modelMetadata, sequence, inputIds, attentionMask, positionIds);

                // Outputs
                foreach (var output in modelMetadata.Outputs)
                    parameters.AddOutput();

                // Result
                var modelResult = Decoder.RunInference(parameters);
                using (var logitsResult = modelResult[0])
                {
                    var cacheLength = sequence.Cache.Length;
                    var presentKeyValues = modelResult.Skip(1).Take(cacheLength).ToArray();
                    foreach (var unusedOutput in modelResult.Skip(1 + cacheLength))
                        unusedOutput.Dispose();

                    sequence.UpdateCache(presentKeyValues, true);
                    if (!returnLogits)
                        return default;

                    var dimension = logitsResult.GetDimensions();
                    return logitsResult.ToTensor(dimension[1..]);
                }
            }
        }


        /// <summary>
        /// Creates the tokenizer, from the tokenizer.json when the model has one, otherwise the SentencePiece model file.
        /// </summary>
        /// <param name="modelPath">The model path.</param>
        /// <param name="tokenizerModel">The SentencePiece model file name.</param>
        private static ITokenizer CreateTokenizer(string modelPath, string tokenizerModel)
        {
            if (File.Exists(TokenizerJson.GetPath(modelPath)))
                return new SentencePieceBPETokenizer(new TokenizerConfig { BOS = 1, EOS = 2, Path = modelPath });

            return new T5Tokenizer(new TokenizerConfig { BOS = 1, EOS = 2, Path = Path.Combine(modelPath, tokenizerModel) });
        }


        /// <summary>
        /// Creates the Phi3Pipeline
        /// </summary>
        /// <param name="provider">The provider.</param>
        /// <param name="modelPath">The model path.</param>
        /// <param name="modelType">The model type, the cache dimensions are read from the model and this is the fallback.</param>
        /// <param name="tokenizerModel">The tokenizer model.</param>
        /// <param name="decoderModel">The decoder model.</param>
        /// <returns>Phi3Pipeline.</returns>
        public static Phi3Pipeline Create(ExecutionProvider provider, string modelPath, PhiType modelType, string tokenizerModel = "tokenizer.model", string decoderModel = "model.onnx")
        {
            var vocabSize = 32064;
            var (numHeads, numLayers, hiddenSize, numKVHeads) = modelType switch
            {
                PhiType.Base or PhiType.Mini => (32, 32, 3072, 32),
                PhiType.Medium => (40, 40, 5120, 10),
                PhiType.Small => throw new NotSupportedException("Phi-3-small uses a tiktoken tokenizer, which is not supported"),
                _ => throw new ArgumentOutOfRangeException(nameof(modelType), modelType, "Unsupported Phi model type")
            };

            var config = new Phi3Config
            {
                Tokenizer = CreateTokenizer(modelPath, tokenizerModel),
                DecoderConfig = new DecoderConfig
                {
                    Path = Path.Combine(modelPath, decoderModel),
                    VocabSize = vocabSize,
                    NumHeads = numHeads,
                    NumLayers = numLayers,
                    HiddenSize = hiddenSize,
                    NumKVHeads = numKVHeads
                }
            };

            config.DecoderConfig.SetProvider(provider);
            return new Phi3Pipeline(config);
        }

    }
}
