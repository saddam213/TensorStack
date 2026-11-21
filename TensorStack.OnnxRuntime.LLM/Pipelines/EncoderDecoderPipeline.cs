// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.Common.Tensor;
using TensorStack.OnnxRuntime.LLM.Cache;
using TensorStack.OnnxRuntime.LLM.Common;

namespace TensorStack.OnnxRuntime.LLM.Pipelines
{
    public abstract class EncoderDecoderPipeline<O> : DecoderPipeline<O> where O : GenerateOptions
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="EncoderDecoderPipeline{O}"/> class.
        /// </summary>
        /// <param name="configuration">The configuration with the tokenizer, encoder and decoder.</param>
        public EncoderDecoderPipeline(TransformerConfig configuration)
            : base(configuration.Tokenizer, configuration.DecoderConfig)
        {
            Configuration = configuration;
            Encoder = new ModelSession(EncoderConfig);
        }

        public TransformerConfig Configuration { get; }
        protected ModelSession Encoder { get; }
        protected EncoderConfig EncoderConfig => Configuration.EncoderConfig;
        protected Tensor<float> EncoderOutput { get; set; }


        /// <summary>
        /// Loads the models.
        /// </summary>
        public override async Task LoadAsync(CancellationToken cancellationToken = default)
        {
            await base.LoadAsync(cancellationToken);
            await Encoder.LoadAsync(cancellationToken: cancellationToken);
        }


        /// <summary>
        /// Unloads the models.
        /// </summary>
        public override async Task UnloadAsync(CancellationToken cancellationToken = default)
        {
            await base.UnloadAsync(cancellationToken: cancellationToken);
            await Encoder.UnloadAsync();
        }


        /// <summary>
        /// Tokenize the prompt and run the encoder.
        /// </summary>
        /// <param name="options">The options.</param>
        protected override async Task TokenizePromptAsync(O options)
        {
            await base.TokenizePromptAsync(options);
            EncoderOutput = await RunEncoderAsync();
        }


        /// <summary>
        /// Releases the per-run tokenizer and encoder outputs so the pipeline does not hold them between runs.
        /// </summary>
        protected virtual void ResetState()
        {
            TokenizerOutput = null;
            EncoderOutput = null;
        }


        /// <summary>
        /// Run encoder model on the tokenizer output.
        /// </summary>
        protected virtual async Task<Tensor<float>> RunEncoderAsync()
        {
            var modelMetadata = await Encoder.LoadAsync();
            using (var parameters = new ModelParameters(modelMetadata))
            {
                parameters.AddInput(TokenizerOutput.InputIds);
                parameters.AddInput(TokenizerOutput.Mask);
                parameters.AddOutput([1, TokenizerOutput.Length, GetEncoderHiddenSize(modelMetadata)]);
                using (var results = await Encoder.RunInferenceAsync(parameters))
                {
                    return results[0].ToTensor();
                }
            }
        }


        /// <summary>
        /// Run decoder model for the newest token.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        protected override async Task<Tensor<float>> RunDecoderAsync(Sequence sequence)
        {
            var modelMetadata = await Decoder.LoadAsync();
            var useCacheBranch = sequence.Initialize(TokenizerOutput.Length);
            var inputIds = new Tensor<long>(new long[] { sequence.Tokens[^1] }, [1, 1]);
            using (var parameters = new ModelParameters(modelMetadata))
            {
                // Inputs
                parameters.AddInput(TokenizerOutput.Mask);
                parameters.AddInput(inputIds);
                parameters.AddInput(EncoderOutput);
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
                    var logits = logitsResult.ToTensor();
                    var presentKeyValues = modelResult.ToArray()[1..];

                    sequence.UpdateCache(presentKeyValues, useCacheBranch);
                    return logits.Reshape([logits.Dimensions[0], logits.Dimensions[2]]);
                }
            }
        }


        /// <summary>
        /// Initialize decoder cache
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>A Task&lt;Sequence&gt; representing the asynchronous operation.</returns>
        protected override async Task<Sequence> InitializeAsync(O options)
        {
            return new Sequence(await CreateCacheAsync(), Tokenizer.BOS);
        }


        /// <summary>
        /// Creates the decoder cache, the dimensions are read from the decoder model.
        /// </summary>
        protected async Task<KVCacheEncoderDecoder> CreateCacheAsync()
        {
            var modelMetadata = await Decoder.LoadAsync();
            var (numLayers, numHeads, headDimension) = GetEncoderDecoderCacheDimensions(modelMetadata);
            return new KVCacheEncoderDecoder(modelMetadata, numHeads, numLayers, numHeads * headDimension);
        }


        /// <summary>
        /// Gets the encoder-decoder KV cache dimensions from the past_key_values.{i}.decoder.key inputs [batch, heads, sequence, headDimension],
        /// falling back to the configuration when they are dynamic.
        /// </summary>
        /// <param name="metadata">The decoder metadata.</param>
        protected (int NumLayers, int NumHeads, int HeadDimension) GetEncoderDecoderCacheDimensions(ModelMetadata metadata)
        {
            var pastKeys = metadata.Inputs
                .Where(x => x.Name.StartsWith("past_key_values.") && x.Name.EndsWith(".decoder.key"))
                .ToArray();

            var numLayers = pastKeys.Length > 0 ? pastKeys.Length : DecoderConfig.NumLayers;
            var numHeads = DecoderConfig.NumHeads;
            var headDimension = DecoderConfig.HiddenSize / DecoderConfig.NumHeads;
            if (pastKeys.Length > 0)
            {
                var dimensions = pastKeys[0].Dimensions;
                if (dimensions.Length == 4 && dimensions[1] > 0)
                    numHeads = dimensions[1];
                if (dimensions.Length == 4 && dimensions[3] > 0)
                    headDimension = dimensions[3];
            }
            return (numLayers, numHeads, headDimension);
        }


        /// <summary>
        /// Gets the encoder hidden size from the last_hidden_state output, falling back to the configuration when it is dynamic.
        /// </summary>
        /// <param name="metadata">The encoder metadata.</param>
        protected int GetEncoderHiddenSize(ModelMetadata metadata)
        {
            var dimensions = metadata.Outputs[0].Dimensions;
            return dimensions.Length == 3 && dimensions[2] > 0
                ? dimensions[2]
                : EncoderConfig.HiddenSize;
        }


        /// <summary>
        /// Releases unmanaged and - optionally - managed resources.
        /// </summary>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Encoder?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}