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
using TensorStack.OnnxRuntime.LLM.Common;
using TensorStack.OnnxRuntime.LLM.Processing;
using TensorStack.OnnxRuntime.LLM.Tokenizers;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Florence
{
    public class FlorencePipeline : EncoderDecoderPipeline<FlorenceOptions>,
         IPipeline<GenerateResult, FlorenceOptions, GenerateProgress>,
         IPipeline<GenerateResult[], FlorenceSearchOptions, GenerateProgress>
    {
        private const int StartLength = 2;
        private const int MaxTargetPositions = 1024;
        private readonly FlorenceConfig _configuration;
        private readonly PreProcessor _preProcessor;
        private readonly PostProcessor _postProcessor;
        private readonly ModelSession _modelEmbeds;
        private readonly ModelSession _modelVision;
        private VisionResult _visionOutput;

        /// <summary>
        /// Initializes a new instance of the <see cref="FlorencePipeline"/> class.
        /// </summary>
        /// <param name="configuration">The configuration with the tokenizer, embeds, vision, encoder and decoder models.</param>
        public FlorencePipeline(FlorenceConfig configuration)
            : base(configuration)
        {
            _configuration = configuration;
            _modelEmbeds = new ModelSession(configuration.EmbedsConfig);
            _modelVision = new ModelSession(configuration.VisionConfig);
            _preProcessor = new PreProcessor(_configuration);
            _postProcessor = new PostProcessor(_configuration, configuration.Tokenizer as FlorenceTokenizer);
        }


        /// <summary>
        /// Loads the models.
        /// </summary>
        public override async Task LoadAsync(CancellationToken cancellationToken = default)
        {
            await base.LoadAsync(cancellationToken);
            await Task.WhenAll
            (
                _modelEmbeds.LoadAsync(cancellationToken: cancellationToken),
                _modelVision.LoadAsync(cancellationToken: cancellationToken)
            );
        }


        /// <summary>
        /// Unloads the models.
        /// </summary>
        public override async Task UnloadAsync(CancellationToken cancellationToken = default)
        {
            await base.UnloadAsync(cancellationToken);
            await Task.WhenAll
            (
                _modelEmbeds.UnloadAsync(),
                _modelVision.UnloadAsync()
            );
        }


        /// <summary>
        /// Run Florence pipeline
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>A Task&lt;GenerateResult&gt; representing the asynchronous operation.</returns>
        public virtual async Task<GenerateResult> RunAsync(FlorenceOptions options, IProgress<GenerateProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            try
            {
                await EncodeInputsAsync(options);
                using (var sequence = await GreedySearchAsync(options, progressCallback, cancellationToken))
                {
                    var processedOutput = _postProcessor.Process(options, GetOutputTokens(sequence).ToArray());
                    return new GenerateResult
                    {
                        Score = sequence.Score,
                        Result = processedOutput.Result,
                        CoordinateResults = processedOutput.CoordinateResults
                    };
                }
            }
            finally
            {
                ResetState();
            }
        }


        /// <summary>
        /// Run Florence pipeline with beam search
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>The results, best first.</returns>
        public virtual async Task<GenerateResult[]> RunAsync(FlorenceSearchOptions options, IProgress<GenerateProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            try
            {
                await EncodeInputsAsync(options);
                var sequences = await BeamSearchAsync(options, progressCallback, cancellationToken);
                try
                {
                    var results = new GenerateResult[sequences.Length];
                    for (int beam = 0; beam < sequences.Length; beam++)
                    {
                        var processedOutput = _postProcessor.Process(options, GetOutputTokens(sequences[beam]).ToArray());
                        results[beam] = new GenerateResult
                        {
                            Beam = beam,
                            Score = sequences[beam].Score,
                            PenaltyScore = sequences[beam].PenaltyScore,
                            Result = processedOutput.Result,
                            CoordinateResults = processedOutput.CoordinateResults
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
        /// Tokenizes the task prompt and runs the text embed, vision encoder and encoder models.
        /// </summary>
        /// <param name="options">The options.</param>
        private async Task EncodeInputsAsync(FlorenceOptions options)
        {
            // Prompt
            var textPrompt = _preProcessor.ProcessPrompt(options);
            var imagePrompt = _preProcessor.ProcessImage(options);
            TokenizerOutput = await Tokenizer.EncodeAsync(textPrompt);

            // Vision + text embeds
            var embedsOutput = await RunTextEmbedAsync(TokenizerOutput.InputIds);
            _visionOutput = await RunVisionEncoderAsync(embedsOutput, imagePrompt);

            // Encoder
            EncoderOutput = await RunEncoderAsync();
        }


        /// <summary>
        /// Releases the per-run tokenizer, vision and encoder outputs.
        /// </summary>
        protected override void ResetState()
        {
            base.ResetState();
            _visionOutput = null;
        }


        /// <summary>
        /// Initialize the decoder, the sequence starts with the decoder start token (&lt;/s&gt;) and the forced BOS (&lt;s&gt;) as Florence-2 is BART based.
        /// </summary>
        /// <param name="options">The options.</param>
        protected override async Task<Sequence> InitializeAsync(FlorenceOptions options)
        {
            return new Sequence(await CreateCacheAsync(), Tokenizer.EOS, Tokenizer.BOS);
        }


        /// <summary>
        /// Gets the token processors, the lengths count generated tokens and are limited to the decoder positional embedding.
        /// </summary>
        /// <param name="options">The options.</param>
        protected override ITokenProcessor[] GetTokenProcessors(FlorenceOptions options)
        {
            return
            [
                new EOSTokenProcessor(options.MinLength + StartLength, Tokenizer.EOS),
                new MaxLengthTokenProcessor(Math.Clamp(options.MaxLength + StartLength, StartLength + 1, MaxTargetPositions))
            ];
        }


        /// <summary>
        /// Gets the generated tokens, without the decoder start and BOS tokens.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        protected override IEnumerable<long> GetOutputTokens(Sequence sequence)
        {
            return sequence.Tokens.Skip(StartLength);
        }


        /// <summary>
        /// Run encoder model.
        /// </summary>
        /// <returns>A Task&lt;Tensor`1&gt; representing the asynchronous operation.</returns>
        protected override async Task<Tensor<float>> RunEncoderAsync()
        {
            var sessionEncoderMetadata = await Encoder.LoadAsync();
            using (var sessionEncoderParams = new ModelParameters(sessionEncoderMetadata))
            {
                sessionEncoderParams.AddInput(_visionOutput.Mask.AsTensorSpan());
                sessionEncoderParams.AddInput(_visionOutput.Embeds.AsTensorSpan());
                sessionEncoderParams.AddOutput(_visionOutput.Embeds.Dimensions);
                using (var results = await Encoder.RunInferenceAsync(sessionEncoderParams))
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
            // The first run takes every start token, later runs only the newest token
            var modelMetadata = await Decoder.LoadAsync();
            var useCacheBranch = sequence.Initialize(sequence.Length);
            var inputIds = useCacheBranch
                ? new Tensor<long>(new long[] { sequence.Tokens[^1] }, [1, 1])
                : new Tensor<long>(sequence.Tokens.ToArray(), [1, sequence.Length]);
            var inputEmbeds = await RunTextEmbedAsync(inputIds);
            using (var parameters = new ModelParameters(modelMetadata))
            {
                // Inputs
                parameters.AddInput(_visionOutput.Mask);
                parameters.AddInput(EncoderOutput);
                parameters.AddInput(inputEmbeds);
                foreach (var pastKeyValue in sequence.Cache)
                    parameters.AddInput(pastKeyValue, false);
                parameters.AddScalarInput(useCacheBranch);

                // Outputs
                foreach (var output in modelMetadata.Outputs)
                    parameters.AddOutput();

                // Result
                var modelResult = Decoder.RunInference(parameters);
                using (var logitsResult = modelResult[0])
                {
                    // Logits for the last position only
                    var dimension = logitsResult.GetDimensions();
                    var logits = logitsResult.ToTensor(dimension[1..]);
                    if (!useCacheBranch)
                        logits = logits.Split().LastOrDefault();

                    // Cache, the cache takes ownership of the present values
                    var presentKeyValues = modelResult.Skip(1).ToArray();
                    sequence.UpdateCache(presentKeyValues, useCacheBranch);
                    return logits;
                }
            }
        }


        /// <summary>
        /// Run text embed model
        /// </summary>
        /// <param name="inputIds">The input ids.</param>
        /// <returns>A Task&lt;Tensor`1&gt; representing the asynchronous operation.</returns>
        private async Task<Tensor<float>> RunTextEmbedAsync(Tensor<long> inputIds)
        {
            var sessionEmbedMetadata = await _modelEmbeds.LoadAsync();
            using (var sessionEmbedParams = new ModelParameters(sessionEmbedMetadata))
            {
                sessionEmbedParams.AddInput(inputIds.AsTensorSpan());
                sessionEmbedParams.AddOutput([inputIds.Dimensions[0], inputIds.Dimensions[1], _configuration.DecoderConfig.HiddenSize]);
                using (var results = await _modelEmbeds.RunInferenceAsync(sessionEmbedParams))
                {
                    return results[0].ToTensor();
                }
            }
        }


        /// <summary>
        /// Run vision encoder model
        /// </summary>
        /// <param name="inputEmbeds">The input embeds.</param>
        /// <param name="pixelValues">The pixel values.</param>
        /// <returns>A Task&lt;VisionResult&gt; representing the asynchronous operation.</returns>
        private async Task<VisionResult> RunVisionEncoderAsync(Tensor<float> inputEmbeds, ImageTensor pixelValues)
        {
            var sessionVisionMetadata = await _modelVision.LoadAsync();
            using (var sessionVisionParams = new ModelParameters(sessionVisionMetadata))
            {
                sessionVisionParams.AddInput(pixelValues.GetChannels(3));
                sessionVisionParams.AddOutput([inputEmbeds.Dimensions[0], _configuration.ImageSeqLength, inputEmbeds.Dimensions[2]]);
                using (var results = await _modelVision.RunInferenceAsync(sessionVisionParams))
                {
                    var imageFeatures = results[0].ToTensor();
                    var ones = new Tensor<long>(imageFeatures.Dimensions[..2], 1);
                    return new VisionResult
                    (
                        imageFeatures.Concatenate(inputEmbeds, axis: 1),
                        ones.Concatenate(TokenizerOutput.Mask, axis: 1)
                    );
                }
            }
        }


        /// <summary>
        /// Releases the embeds and vision models with the base models.
        /// </summary>
        /// <param name="disposing"><c>true</c> when called from Dispose.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _modelEmbeds.Dispose();
                _modelVision.Dispose();
            }
            base.Dispose(disposing);
        }


        /// <summary>
        /// Creates a FlorencePipeline with the specified configuration.
        /// </summary>
        /// <param name="provider">The provider.</param>
        /// <param name="modelPath">The model path.</param>
        /// <param name="modelType">Type of the model.</param>
        /// <param name="encoderModel">The encoder model.</param>
        /// <param name="decoderModel">The decoder model.</param>
        /// <param name="embedModel">The embed model.</param>
        /// <param name="visionModel">The vision model.</param>
        /// <returns>FlorencePipeline.</returns>
        public static FlorencePipeline Create(ExecutionProvider provider, string modelPath, FlorenceType modelType, string encoderModel = "encoder_model.onnx", string decoderModel = "decoder_model_merged.onnx", string embedModel = "embed_tokens.onnx", string visionModel = "vision_encoder.onnx")
        {
            return Create(provider, provider, provider, provider, modelPath, modelType, encoderModel, decoderModel, embedModel, visionModel);
        }


        /// <summary>
        /// Creates a FlorencePipeline with the specified configuration.
        /// </summary>
        /// <param name="encoderProvider">The encoder provider.</param>
        /// <param name="decoderProvider">The decoder provider.</param>
        /// <param name="embedsProvider">The embeds provider.</param>
        /// <param name="visionProvider">The vision provider.</param>
        /// <param name="modelPath">The model path.</param>
        /// <param name="modelType">Type of the model.</param>
        /// <param name="encoderModel">The encoder model.</param>
        /// <param name="decoderModel">The decoder model.</param>
        /// <param name="embedModel">The embed model.</param>
        /// <param name="visionModel">The vision model.</param>
        /// <returns>FlorencePipeline.</returns>
        public static FlorencePipeline Create(ExecutionProvider encoderProvider, ExecutionProvider decoderProvider, ExecutionProvider embedsProvider, ExecutionProvider visionProvider, string modelPath, FlorenceType modelType, string encoderModel = "encoder_model.onnx", string decoderModel = "decoder_model_merged.onnx", string embedModel = "embed_tokens.onnx", string visionModel = "vision_encoder.onnx")
        {
            var numLayers = 6;
            var numHeads = 12;
            var numKVHeads = 12;
            var hiddenSize = 768;
            var vocabSize = 51289;
            if (modelType == FlorenceType.Large)
            {
                numLayers = 12;
                numHeads = 16;
                numKVHeads = 16;
                hiddenSize = 1024;
            }

            var config = new FlorenceConfig
            {
                Tokenizer = new FlorenceTokenizer(new TokenizerConfig
                {
                    EOS = 2,
                    Path = modelPath
                }),
                EncoderConfig = new EncoderConfig
                {
                    NumLayers = numLayers,
                    NumHeads = numHeads,
                    NumKVHeads = numKVHeads,
                    HiddenSize = hiddenSize,
                    VocabSize = vocabSize,
                    Path = Path.Combine(modelPath, encoderModel),
                },
                DecoderConfig = new DecoderConfig
                {
                    NumLayers = numLayers,
                    NumHeads = numHeads,
                    NumKVHeads = numKVHeads,
                    HiddenSize = hiddenSize,
                    VocabSize = vocabSize,
                    Path = Path.Combine(modelPath, decoderModel),
                },
                EmbedsConfig = new ModelConfig
                {
                    Path = Path.Combine(modelPath, embedModel),
                },
                VisionConfig = new ModelConfig
                {
                    Path = Path.Combine(modelPath, visionModel),
                }
            };

            config.EncoderConfig.SetProvider(encoderProvider);
            config.DecoderConfig.SetProvider(decoderProvider);
            config.EmbedsConfig.SetProvider(embedsProvider);
            config.VisionConfig.SetProvider(visionProvider);
            return new FlorencePipeline(config);
        }
    }
}