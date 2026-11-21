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

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Llama
{
    public class LlamaPipeline : DecoderPipeline<GenerateOptions>,
        IPipeline<GenerateResult, GenerateOptions, GenerateProgress>,
        IPipeline<GenerateResult[], SearchOptions, GenerateProgress>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="LlamaPipeline"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public LlamaPipeline(LlamaConfig configuration)
            : base(configuration.Tokenizer, configuration.DecoderConfig)
        {
            Configuration = configuration;
        }

        public LlamaConfig Configuration { get; }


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
                var tokens = GetOutputTokens(sequence).ToList();
                return new GenerateResult
                {
                    Score = sequence.Score,
                    Result = Tokenizer.Decode(tokens),
                    Tokens = tokens,
                    LastHiddenState = sequence.LastHiddenState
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
                    var tokens = GetOutputTokens(sequences[beam]).ToList();
                    results[beam] = new GenerateResult
                    {
                        Beam = beam,
                        Score = sequences[beam].Score,
                        PenaltyScore = sequences[beam].PenaltyScore,
                        Result = Tokenizer.Decode(tokens),
                        Tokens = tokens,
                        LastHiddenState = sequences[beam].LastHiddenState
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
        /// Gets the last hidden state of the prompt, used as text-encoder output.
        /// The prompt is ended with EOS and padded with EOS to MinLength.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public async Task<Tensor<float>> GetLastHiddenStateAsync(GenerateOptions options, CancellationToken cancellationToken = default)
        {
            // Prompt
            var tokenizerResult = await Tokenizer.EncodeAsync(options.Prompt);
            long[] promptIds = [.. tokenizerResult.InputIds.Memory.ToArray(), Tokenizer.EOS];
            var inputIds = promptIds.Pad(Tokenizer.EOS, options.MinLength);

            // Decoder
            var modelMetadata = await Decoder.LoadAsync(cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var (numLayers, numKVHeads, headDimension) = GetCacheDimensions(modelMetadata);
            using (var sequence = new Sequence(new KVCacheDecoder(modelMetadata, numLayers, numKVHeads, headDimension), inputIds[^1]))
            {
                sequence.Initialize(0);
                var positionIds = GetPositionIds(modelMetadata, 0, inputIds.Length);
                var attentionMask = new Tensor<long>([1, inputIds.Length], 1);
                RunDecoderInternal(modelMetadata, sequence, new Tensor<long>(inputIds, [1, inputIds.Length]), positionIds, attentionMask, false, true);
                return sequence.LastHiddenState;
            }
        }


        /// <summary>
        /// Tokenize the prompt, the tokenizer adds BOS and no EOS.
        /// </summary>
        /// <param name="options">The options.</param>
        protected override async Task TokenizePromptAsync(GenerateOptions options)
        {
            TokenizerOutput = await Tokenizer.EncodeAsync(options.Prompt);
        }


        /// <summary>
        /// Gets the token processors, the lengths count generated tokens.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>ITokenProcessor[].</returns>
        protected override ITokenProcessor[] GetTokenProcessors(GenerateOptions options)
        {
            var tokenizer = Tokenizer as LlamaTokenizer;
            return
            [
                new EOSTokenProcessor
                (
                    options.MinLength + 1, // + the seed token
                    Tokenizer.EOS,                                                  // <|end_of_text|>
                    tokenizer?.GetSpecialToken("<|eot_id|>", 128009) ?? 128009,     // end of turn (instruct)
                    tokenizer?.GetSpecialToken("<|eom_id|>", 128008) ?? 128008      // end of message (tool calls)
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
                RunDecoderInternal(modelMetadata, sequence, inputIds, positionIds, attentionMask, false, false);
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
            return RunDecoderInternal(modelMetadata, sequence, inputIds, positionIds, attentionMask, true, Configuration.OutputLastHiddenStates);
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
        /// <param name="captureHiddenState">if set to <c>true</c> keep the last hidden state output on the sequence.</param>
        private Tensor<float> RunDecoderInternal(ModelMetadata modelMetadata, Sequence sequence, Tensor<long> inputIds, Tensor<long> positionIds, Tensor<long> attentionMask, bool returnLogits, bool captureHiddenState)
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
                    // Cache, any output after the present key/values is the last hidden state
                    var cacheLength = sequence.Cache.Length;
                    var presentKeyValues = modelResult.Skip(1).Take(cacheLength).ToArray();
                    var lastHiddenState = default(Tensor<float>);
                    foreach (var extraOutput in modelResult.Skip(1 + cacheLength))
                    {
                        using (extraOutput)
                        {
                            if (captureHiddenState)
                                lastHiddenState = extraOutput.ToTensor();
                        }
                    }

                    sequence.UpdateCache(presentKeyValues, true, lastHiddenState);
                    if (!returnLogits)
                        return default;

                    var dimension = logitsResult.GetDimensions();
                    return logitsResult.ToTensor(dimension[1..]);
                }
            }
        }


        /// <summary>
        /// Creates the LlamaPipeline
        /// </summary>
        /// <param name="provider">The provider.</param>
        /// <param name="modelPath">The model path.</param>
        /// <param name="model">The decoder model.</param>
        /// <returns>LlamaPipeline.</returns>
        public static LlamaPipeline Create(ExecutionProvider provider, string modelPath, string model = "model.onnx")
        {
            // Llama-3.2-1B, the cache dimensions are read from the model and these are the fallback
            var numHeads = 32;
            var numLayers = 16;
            var hiddenSize = 2048;
            var numKVHeads = 8;
            var vocabSize = 128256;
            var config = new LlamaConfig
            {
                OutputLastHiddenStates = true,
                Tokenizer = new LlamaTokenizer(new TokenizerConfig
                {
                    BOS = 128000,
                    EOS = 128001,
                    Path = modelPath
                }),
                DecoderConfig = new DecoderConfig
                {
                    Path = Path.Combine(modelPath, model),
                    VocabSize = vocabSize,
                    NumHeads = numHeads,
                    NumLayers = numLayers,
                    HiddenSize = hiddenSize,
                    NumKVHeads = numKVHeads
                }
            };

            config.DecoderConfig.SetProvider(provider);
            return new LlamaPipeline(config);
        }

    }
}
