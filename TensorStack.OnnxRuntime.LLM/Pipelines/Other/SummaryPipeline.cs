// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Pipeline;
using TensorStack.OnnxRuntime.LLM.Common;
using TensorStack.OnnxRuntime.LLM.Processing;
using TensorStack.OnnxRuntime.LLM.Tokenizers;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Other
{
    public class SummaryPipeline : EncoderDecoderPipeline<GenerateOptions>,
        IPipeline<GenerateResult, GenerateOptions, GenerateProgress>,
        IPipeline<GenerateResult[], SearchOptions, GenerateProgress>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="SummaryPipeline"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public SummaryPipeline(SummaryConfig configuration)
            : base(configuration) { }


        /// <summary>
        /// Runs the GreedySearch inference
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>A Task&lt;GenerateResult&gt; representing the asynchronous operation.</returns>
        public async Task<GenerateResult> RunAsync(GenerateOptions options, IProgress<GenerateProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            try
            {
                await TokenizePromptAsync(options);
                using (var sequence = await GreedySearchAsync(options, progressCallback, cancellationToken))
                {
                    return new GenerateResult
                    {
                        Score = sequence.Score,
                        Result = Tokenizer.Decode(GetOutputTokens(sequence)).Trim()
                    };
                }
            }
            finally
            {
                ResetState();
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
            try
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
                            Result = Tokenizer.Decode(GetOutputTokens(sequences[beam])).Trim()
                        };
                    }
                    return results;
                }
                finally
                {
                    sequences.Dispose();
                }
            }
            finally
            {
                ResetState();
            }
        }


        /// <summary>
        /// Tokenize the prompt and run the encoder, T5 inputs end with EOS (&lt;/s&gt;) and have no BOS.
        /// </summary>
        /// <param name="options">The options.</param>
        protected override async Task TokenizePromptAsync(GenerateOptions options)
        {
            var tokenizerResult = await Tokenizer.EncodeAsync(options.Prompt);
            var promptIds = tokenizerResult.InputIds.Memory.ToArray();
            long[] inputIds = promptIds.Length > 0 && promptIds[^1] == Tokenizer.EOS
                ? promptIds
                : [.. promptIds, Tokenizer.EOS];
            TokenizerOutput = new TokenizerResult(inputIds, Enumerable.Repeat(1L, inputIds.Length).ToArray());
            EncoderOutput = await RunEncoderAsync();
        }


        /// <summary>
        /// Gets the token processors, the lengths count generated tokens.
        /// </summary>
        /// <param name="options">The options.</param>
        protected override ITokenProcessor[] GetTokenProcessors(GenerateOptions options)
        {
            return
            [
                new EOSTokenProcessor(options.MinLength + 1, Tokenizer.EOS), // + the decoder start token
                new MaxLengthTokenProcessor(options.MaxLength + 1)
            ];
        }


        /// <summary>
        /// Gets the generated tokens, without the decoder start token (&lt;pad&gt;).
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        protected override IEnumerable<long> GetOutputTokens(Sequence sequence)
        {
            return sequence.Tokens.Skip(1);
        }


        /// <summary>
        /// Creates the Summary Pipeline
        /// </summary>
        /// <param name="provider">The provider.</param>
        /// <param name="modelPath">The model path.</param>
        /// <param name="tokenizerModel">The tokenizer model.</param>
        /// <param name="decoderModel">The decoder model.</param>
        /// <param name="encoderModel">The encoder model.</param>
        /// <returns>SummaryPipeline.</returns>
        public static SummaryPipeline Create(ExecutionProvider provider, string modelPath, string tokenizerModel = "spiece.model", string decoderModel = "decoder_model_merged.onnx", string encoderModel = "encoder_model.onnx")
        {
            return Create(provider, provider, modelPath, tokenizerModel, decoderModel, encoderModel);
        }


        /// <summary>
        /// Creates the Summary Pipeline
        /// </summary>
        /// <param name="encoderProvider">The encoder provider.</param>
        /// <param name="decoderProvider">The decoder provider.</param>
        /// <param name="modelPath">The model path.</param>
        /// <param name="tokenizerModel">The tokenizer model.</param>
        /// <param name="decoderModel">The decoder model.</param>
        /// <param name="encoderModel">The encoder model.</param>
        /// <returns>SummaryPipeline.</returns>
        public static SummaryPipeline Create(ExecutionProvider encoderProvider, ExecutionProvider decoderProvider, string modelPath, string tokenizerModel = "spiece.model", string decoderModel = "decoder_model_merged.onnx", string encoderModel = "encoder_model.onnx")
        {
            // t5-small, the cache and hidden sizes are read from the models and these are the fallback
            var config = new SummaryConfig
            {
                Tokenizer = new T5Tokenizer(new TokenizerConfig
                {
                    BOS = 0,
                    EOS = 1,
                    Path = Path.Combine(modelPath, tokenizerModel)
                }),
                EncoderConfig = new EncoderConfig
                {
                    Path = Path.Combine(modelPath, encoderModel),
                    VocabSize = 32128,
                    NumHeads = 8,
                    NumLayers = 6,
                    HiddenSize = 512,
                },
                DecoderConfig = new DecoderConfig
                {
                    Path = Path.Combine(modelPath, decoderModel),
                    VocabSize = 32128,
                    NumHeads = 8,
                    NumLayers = 6,
                    HiddenSize = 512,
                }
            };

            config.EncoderConfig.SetProvider(encoderProvider);
            config.DecoderConfig.SetProvider(decoderProvider);
            return new SummaryPipeline(config);
        }
    }
}