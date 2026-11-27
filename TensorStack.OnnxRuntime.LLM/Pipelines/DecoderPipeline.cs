// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common.Tensor;
using TensorStack.OnnxRuntime.LLM.Common;
using TensorStack.OnnxRuntime.LLM.Processing;
using TensorStack.OnnxRuntime.LLM.Sampler;
using TensorStack.OnnxRuntime.LLM.Tokenizers;

namespace TensorStack.OnnxRuntime.LLM.Pipelines
{
    public abstract class DecoderPipeline<O> : IDisposable where O : GenerateOptions
    {
        private readonly DecoderConfig _decoderConfig;
        private readonly ModelSession _decoder;
        private readonly ITokenizer _tokenizer;
        private readonly SequenceComparer _sequenceComparer;
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="DecoderPipeline{O}"/> class.
        /// </summary>
        /// <param name="tokenizer">The tokenizer.</param>
        /// <param name="decoderConfig">The decoder configuration.</param>
        public DecoderPipeline(ITokenizer tokenizer, DecoderConfig decoderConfig)
        {
            _tokenizer = tokenizer;
            _decoderConfig = decoderConfig;
            _decoder = new ModelSession(_decoderConfig);
            _sequenceComparer = new SequenceComparer();
        }

        protected ITokenizer Tokenizer => _tokenizer;
        protected ModelSession Decoder => _decoder;
        protected DecoderConfig DecoderConfig => _decoderConfig;
        protected TokenizerResult TokenizerOutput { get; set; }


        /// <summary>
        /// Creates the start sequence and its cache, running any prompt pre-fill.
        /// </summary>
        /// <param name="options">The options.</param>
        protected abstract Task<Sequence> InitializeAsync(O options);


        /// <summary>
        /// Runs the decoder for the newest sequence token(s) and updates the sequence cache.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        /// <returns>The next-token logits [1, vocab].</returns>
        protected abstract Task<Tensor<float>> RunDecoderAsync(Sequence sequence);


        /// <summary>
        /// Loads the models.
        /// </summary>
        public virtual async Task LoadAsync(CancellationToken cancellationToken = default)
        {
            await _decoder.LoadAsync(cancellationToken: cancellationToken);
        }


        /// <summary>
        /// Unloads the models.
        /// </summary>
        public virtual async Task UnloadAsync(CancellationToken cancellationToken = default)
        {
            await _decoder.UnloadAsync();
        }


        /// <summary>
        /// Gets the logits processors.
        /// </summary>
        /// <param name="options">The options.</param>
        protected virtual ILogitsProcessor[] GetLogitsProcessor(O options)
        {
            return
            [
               new NoRepeatNGramLogitsProcessor(options.NoRepeatNgramSize)
            ];
        }


        /// <summary>
        /// Gets the token processors.
        /// </summary>
        /// <param name="options">The options.</param>
        protected virtual ITokenProcessor[] GetTokenProcessors(O options)
        {
            return
            [
                new EOSTokenProcessor(options.MinLength, _tokenizer.EOS),
                new MaxLengthTokenProcessor(options.MaxLength)
            ];
        }


        /// <summary>
        /// Tokenize the prompt
        /// </summary>
        /// <param name="options">The options.</param>
        /// <returns>A Task representing the asynchronous operation.</returns>
        protected virtual async Task TokenizePromptAsync(O options)
        {
            TokenizerOutput = await Tokenizer.EncodeAsync(options.Prompt);
        }


        /// <summary>
        /// Gets the sampler.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="isBeamSearch">if set to <c>true</c> the sampler is for beam search.</param>
        protected virtual SamplerBase GetSampler(O options, bool isBeamSearch)
        {
            return isBeamSearch
                ? new MultinomialSampler(options)
                : new GreedySampler(options);
        }


        /// <summary>
        /// Greedy search
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>The sequence, the caller disposes it.</returns>
        protected virtual async Task<Sequence> GreedySearchAsync(O options, IProgress<GenerateProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var sampler = GetSampler(options, false);
            var tokenProcessors = GetTokenProcessors(options);
            ILogitsProcessor[] logitsProcessors = [.. GetLogitsProcessor(options), .. tokenProcessors.OfType<ILogitsProcessor>()];
            var streamDecoder = new TokenStreamDecoder(_tokenizer);

            var sequence = await InitializeAsync(options);
            try
            {
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    // Compute Logits
                    var logits = await RunDecoderAsync(sequence);

                    // Logit Processors
                    foreach (var logitsProcessor in logitsProcessors)
                        logitsProcessor.Process(sequence.Tokens, logits);

                    // Sample
                    var sample = sampler.Sample(logits, temperature: options.Temperature)[0];
                    sequence.Tokens.Add(sample.TokenId);
                    sequence.Score += sample.LogProbability;

                    // Notify
                    NotifyProgress(progressCallback, sequence, streamDecoder);

                    // Check Completion
                    if (tokenProcessors.Any(x => x.Process(sequence)))
                        return sequence;
                }
            }
            catch
            {
                sequence.Dispose();
                throw;
            }
        }


        /// <summary>
        /// Beam search
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="cancellationToken">The cancellation token that can be used by other objects or threads to receive notice of cancellation.</param>
        /// <returns>The completed sequences best first, the caller disposes them.</returns>
        protected virtual async Task<Sequence[]> BeamSearchAsync(O options, IProgress<GenerateProgress> progressCallback = null, CancellationToken cancellationToken = default)
        {
            var sampler = GetSampler(options, true);
            var tokenProcessors = GetTokenProcessors(options);
            ILogitsProcessor[] logitsProcessors = [.. GetLogitsProcessor(options), .. tokenProcessors.OfType<ILogitsProcessor>()];
            var streamDecoder = new TokenStreamDecoder(_tokenizer);
            var sequence = await InitializeAsync(options);
            var activeBeams = new SequenceCollection(sequence, options.Beams);
            var beamCandidates = new SequenceCollection();
            try
            {
                return await BeamSearchInternalAsync(options, progressCallback, sampler, logitsProcessors, tokenProcessors, streamDecoder, activeBeams, beamCandidates, cancellationToken);
            }
            catch
            {
                beamCandidates.Clear();
                activeBeams.Clear();
                throw;
            }
        }


        /// <summary>
        /// Runs the beam search steps until every beam is complete or early stopping.
        /// </summary>
        /// <param name="options">The options.</param>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="sampler">The sampler.</param>
        /// <param name="logitsProcessors">The logits processors.</param>
        /// <param name="tokenProcessors">The token processors.</param>
        /// <param name="streamDecoder">The stream decoder.</param>
        /// <param name="activeBeams">The active beams, starting with the initial sequence.</param>
        /// <param name="beamCandidates">The candidate collection reused each step.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private async Task<Sequence[]> BeamSearchInternalAsync(O options, IProgress<GenerateProgress> progressCallback, SamplerBase sampler, ILogitsProcessor[] logitsProcessors, ITokenProcessor[] tokenProcessors, TokenStreamDecoder streamDecoder, SequenceCollection activeBeams, SequenceCollection beamCandidates, CancellationToken cancellationToken)
        {
            var initialPass = true;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                foreach (var beam in activeBeams)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (beam.IsComplete)
                    {
                        beamCandidates.Add(beam);
                        continue;
                    }

                    // Compute Logits
                    var logits = await RunDecoderAsync(beam);

                    // Logit Processors
                    foreach (var logitsProcessor in logitsProcessors)
                        logitsProcessor.Process(beam.Tokens, logits);

                    // Sample
                    var samples = initialPass
                        ? sampler.Sample(logits, Math.Max(options.Beams, options.TopK), 1, options.Temperature)
                        : sampler.Sample(logits, options.TopK, options.TopP, options.Temperature);
                    foreach (var sample in samples)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        var beamCandidate = beam.Branch();
                        beamCandidate.Tokens.Add(sample.TokenId);
                        beamCandidate.Score += sample.LogProbability;
                        beamCandidate.PenaltyScore = GetLengthPenalty(beamCandidate, options.LengthPenalty);
                        beamCandidates.Add(beamCandidate);
                    }

                    initialPass = false;
                }

                // Select new active candidates
                var selected = GetSequenceCandidates(beamCandidates, options).ToArray();
                AttachCaches(selected);

                // Clear old active candidates
                activeBeams.Remove(selected);
                activeBeams.Clear();

                // Set new active candidates
                foreach (var candidate in selected)
                {
                    activeBeams.Add(candidate);
                    beamCandidates.Remove(candidate);
                }
                beamCandidates.Clear();

                if (activeBeams.Count == 0)
                    break;

                // Process Beams
                var bestBeam = activeBeams[0];
                foreach (var beam in activeBeams)
                {
                    if (beam.IsComplete)
                        continue;

                    if (tokenProcessors.Any(x => x.Process(beam)))
                    {
                        beam.IsComplete = true;
                    }
                }

                // Notify
                NotifyProgress(progressCallback, bestBeam, streamDecoder);

                // Check Completion
                if (activeBeams.All(x => x.IsComplete) || IsSearchComplete(activeBeams, options))
                    break;

                // Check Early Stopping
                if (IsEarlyStopping(activeBeams, options))
                    break;
            }

            return NormalizeAndSort(activeBeams, options);
        }


        /// <summary>
        /// Attaches the parent cache to each selected branch, the last branch of each parent takes the cache and the others clone it.
        /// </summary>
        /// <param name="selected">The selected candidates.</param>
        private static void AttachCaches(Sequence[] selected)
        {
            foreach (var branches in selected.Where(x => x.Parent is not null).GroupBy(x => x.Parent))
            {
                var children = branches.ToArray();
                for (int i = 0; i < children.Length; i++)
                    children[i].AttachCache(takeOwnership: i == children.Length - 1);
            }
        }


        /// <summary>
        /// Gets the next sequence candidates.
        /// </summary>
        /// <param name="candidates">The sequences.</param>
        /// <param name="options">The options.</param>
        protected virtual IEnumerable<Sequence> GetSequenceCandidates(SequenceCollection candidates, O options)
        {
            var completed = candidates
                .Where(x => x.IsValid && x.IsComplete)
                .OrderByDescending(s => s.PenaltyScore)
                .Take(options.Beams);

            var newCandidates = candidates
                .Where(x => x.IsValid && !x.IsComplete)
                .GroupBy(g => g, _sequenceComparer)
                .Select(g => g.OrderByDescending(s => s.Score).First())
                .OrderByDescending(s => s.PenaltyScore)
                .Take(options.Beams);

            return completed
                .Concat(newCandidates)
                .OrderByDescending(s => s.PenaltyScore);
        }


        /// <summary>
        /// Determines whether the search is complete, enough beams have finished and no unfinished beam scores higher than the worst of them.
        /// </summary>
        /// <param name="sequences">The sequences.</param>
        /// <param name="options">The options.</param>
        protected virtual bool IsSearchComplete(SequenceCollection sequences, O options)
        {
            var finished = sequences
                .Where(x => x.IsValid && x.IsComplete)
                .OrderByDescending(x => x.PenaltyScore)
                .Take(options.Beams)
                .ToArray();
            if (finished.Length < options.Beams)
                return false;

            var unfinished = sequences.Where(x => x.IsValid && !x.IsComplete).ToArray();
            return unfinished.Length == 0 || finished[^1].PenaltyScore >= unfinished.Max(x => x.PenaltyScore);
        }


        /// <summary>
        /// Determines whether early stop is required.
        /// </summary>
        /// <param name="sequences">The sequences.</param>
        /// <param name="options">The options.</param>
        protected virtual bool IsEarlyStopping(SequenceCollection sequences, O options)
        {
            if (options.EarlyStopping != EarlyStopping.None)
            {
                var finished = sequences.Where(x => x.IsValid && x.IsComplete);
                if (options.EarlyStopping == EarlyStopping.BestBeam)
                {
                    var unfinished = sequences.Where(x => !x.IsComplete);
                    if (finished.Any())
                    {
                        var bestFinished = finished.Max(b => b.PenaltyScore);
                        var bestUnfinished = unfinished.Max(b => b.PenaltyScore);
                        if (bestFinished >= bestUnfinished)
                            return true;
                    }
                }
                else if (options.EarlyStopping == EarlyStopping.BeamCount)
                {
                    if (finished.Count() >= options.Beams)
                        return true;
                }
            }
            return false;
        }


        /// <summary>
        /// Gets the length penalty.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        /// <param name="penalty">The penalty.</param>
        protected virtual float GetLengthPenalty(Sequence sequence, float penalty)
        {
            return sequence.Score / MathF.Pow((5.0f + sequence.Length) / 6.0f, penalty);
        }


        /// <summary>
        /// Gets the best completed sequences, at most Beams, the others are disposed.
        /// </summary>
        /// <param name="sequences">The sequences.</param>
        /// <param name="options">The options.</param>
        protected virtual Sequence[] NormalizeAndSort(SequenceCollection sequences, O options)
        {
            var resultSequences = sequences
                .Where(x => x.IsValid && x.IsComplete)
                .OrderByDescending(s => s.PenaltyScore)
                .Take(options.Beams)
                .ToArray();

            sequences.Remove(resultSequences);
            sequences.Clear();
            return resultSequences;
        }


        /// <summary>
        /// Gets the PositionIds.
        /// </summary>
        /// <param name="metadata">The metadata.</param>
        /// <param name="startPosition">The start position.</param>
        /// <param name="endPosition">The end position (exclusive), 0 for the single position <paramref name="startPosition"/>.</param>
        /// <returns>The position ids, or null when the model has no position_ids input.</returns>
        protected virtual Tensor<long> GetPositionIds(ModelMetadata metadata, int startPosition, int endPosition = 0)
        {
            var hasPositionIds = metadata.Inputs.Any(x => x.Name == "position_ids");
            if (!hasPositionIds)
                return default;

            if (endPosition == 0)
                return new Tensor<long>(new long[] { startPosition }, [1, 1]);

            var positionIds = Enumerable.Range(startPosition, endPosition - startPosition)
                .Select(Convert.ToInt64)
                .ToArray();
            return new Tensor<long>(positionIds, [1, positionIds.Length]);
        }


        /// <summary>
        /// Adds the decoder-only inputs by name in the model's input order, models differ (e.g. Phi-3 is input_ids, position_ids, attention_mask).
        /// </summary>
        /// <param name="parameters">The parameters.</param>
        /// <param name="metadata">The decoder metadata.</param>
        /// <param name="sequence">The sequence, its cache supplies the past_key_values in order.</param>
        /// <param name="inputIds">The input ids.</param>
        /// <param name="attentionMask">The attention mask.</param>
        /// <param name="positionIds">The position ids, null when the model has none.</param>
        protected void AddDecoderInputs(ModelParameters parameters, ModelMetadata metadata, Sequence sequence, Tensor<long> inputIds, Tensor<long> attentionMask, Tensor<long> positionIds)
        {
            var cacheIndex = 0;
            foreach (var input in metadata.Inputs)
            {
                switch (input.Name)
                {
                    case "input_ids":
                        parameters.AddInput(inputIds);
                        break;
                    case "attention_mask":
                        parameters.AddInput(attentionMask);
                        break;
                    case "position_ids":
                        parameters.AddInput(positionIds);
                        break;
                    default:
                        parameters.AddInput(sequence.Cache[cacheIndex++], false);
                        break;
                }
            }
        }


        /// <summary>
        /// Gets the decoder-only KV cache dimensions from the past_key_values.{i}.key inputs [batch, kvHeads, sequence, headDimension],
        /// falling back to the configuration when they are dynamic.
        /// </summary>
        /// <param name="metadata">The decoder metadata.</param>
        protected (int NumLayers, int NumKVHeads, int HeadDimension) GetCacheDimensions(ModelMetadata metadata)
        {
            var pastKeys = metadata.Inputs
                .Where(x => x.Name.StartsWith("past_key_values.") && x.Name.EndsWith(".key"))
                .ToArray();

            var numLayers = pastKeys.Length > 0 ? pastKeys.Length : _decoderConfig.NumLayers;
            var numKVHeads = _decoderConfig.NumKVHeads;
            var headDimension = _decoderConfig.HiddenSize / _decoderConfig.NumHeads;
            if (pastKeys.Length > 0)
            {
                var dimensions = pastKeys[0].Dimensions;
                if (dimensions.Length == 4 && dimensions[1] > 0)
                    numKVHeads = dimensions[1];
                if (dimensions.Length == 4 && dimensions[3] > 0)
                    headDimension = dimensions[3];
            }
            return (numLayers, numKVHeads, headDimension);
        }


        /// <summary>
        /// Notify token progress.
        /// </summary>
        /// <param name="progressCallback">The progress callback.</param>
        /// <param name="sequence">The sequence.</param>
        /// <param name="streamDecoder">The stream decoder tracking the text already reported.</param>
        protected void NotifyProgress(IProgress<GenerateProgress> progressCallback, Sequence sequence, TokenStreamDecoder streamDecoder)
        {
            if (progressCallback == null)
                return;

            progressCallback.Report(streamDecoder.Next(GetOutputTokens(sequence)));
        }


        /// <summary>
        /// Gets the sequence tokens that form the generated output, all tokens by default.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        protected virtual IEnumerable<long> GetOutputTokens(Sequence sequence)
        {
            return sequence.Tokens;
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }


        /// <summary>
        /// Releases the tokenizer and decoder.
        /// </summary>
        /// <param name="disposing"><c>true</c> when called from <see cref="Dispose()"/>.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
                return;

            if (disposing)
            {
                _tokenizer.Dispose();
                _decoder.Dispose();
            }
            _disposed = true;
        }
    }
}