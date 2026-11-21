// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using Microsoft.ML.OnnxRuntime;
using System;
using System.Collections.Generic;
using TensorStack.Common.Tensor;
using TensorStack.OnnxRuntime.LLM.Cache;

namespace TensorStack.OnnxRuntime.LLM
{
    public sealed class Sequence : IDisposable
    {
        private IKVCache _cache;
        private Tensor<float> _lastHiddenState;

        /// <summary>
        /// Initializes a new instance of the <see cref="Sequence"/> class.
        /// </summary>
        /// <param name="cache">The cache.</param>
        /// <param name="startSequence">The start tokens, e.g. BOS or a decoder prompt.</param>
        public Sequence(IKVCache cache, params List<long> startSequence)
        {
            _cache = cache;
            Tokens = startSequence;
        }


        /// <summary>
        /// Initializes a new instance of the <see cref="Sequence"/> class.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="score">The score.</param>
        /// <param name="cache">The cache.</param>
        private Sequence(List<long> tokens, float score, IKVCache cache)
        {
            Score = score;
            Tokens = tokens;
            _cache = cache;
        }

        /// <summary>
        /// Gets the tokens.
        /// </summary>
        public List<long> Tokens { get; }

        /// <summary>
        /// Gets or sets a value indicating whether this sequence is complete.
        /// </summary>
        public bool IsComplete { get; set; }

        /// <summary>
        /// Gets the sequence length.
        /// </summary>
        public int Length => Tokens.Count;

        /// <summary>
        /// Gets the cache.
        /// </summary>
        public OrtValue[] Cache => _cache.Values;

        /// <summary>
        /// Gets the LastHiddenState.
        /// </summary>
        public Tensor<float> LastHiddenState => _lastHiddenState;

        /// <summary>
        /// Gets or sets the sequence score, the sum of the token log probabilities.
        /// </summary>
        public float Score { get; set; }

        /// <summary>
        /// Gets or sets the penalty score.
        /// </summary>
        public float PenaltyScore { get; set; }

        /// <summary>
        /// Returns true if the sequence is valid.
        /// </summary>
        public bool IsValid => !float.IsNegativeInfinity(Score);


        /// <summary>
        /// Initializes the cache with the specified initial length if it is not initialized yet.
        /// </summary>
        /// <param name="initialLength">The initial length.</param>
        /// <returns><c>true</c> if the cache was already initialized, i.e. the decoder should use the cache branch.</returns>
        public bool Initialize(int initialLength)
        {
            var isInitialized = _cache.IsInitialized;
            if (!isInitialized)
                _cache.Initialize(initialLength);
            return isInitialized;
        }


        /// <summary>
        /// Updates the cache, the cache takes ownership of the values.
        /// </summary>
        /// <param name="currentValues">The present key/values.</param>
        /// <param name="useBranchCache">if set to <c>true</c> the decoder ran with the cache branch.</param>
        /// <param name="lastHiddenState">The last hidden state, if captured.</param>
        public void UpdateCache(OrtValue[] currentValues, bool useBranchCache, Tensor<float> lastHiddenState = default)
        {
            _lastHiddenState = lastHiddenState;
            _cache.Update(currentValues, useBranchCache);
        }


        /// <summary>
        /// Gets the sequence this one was branched from, set until <see cref="AttachCache(bool)"/> is called.
        /// </summary>
        public Sequence Parent { get; private set; }


        /// <summary>
        /// Clones this sequence.
        /// </summary>
        /// <returns>Sequence.</returns>
        public Sequence Clone()
        {
            return new Sequence([.. Tokens], Score, _cache.Clone());
        }


        /// <summary>
        /// Branches this sequence without copying the cache, call <see cref="AttachCache(bool)"/> before running it.
        /// Lets beam search score many candidates and only copy the cache of the ones it keeps.
        /// </summary>
        /// <returns>The branched sequence.</returns>
        public Sequence Branch()
        {
            return new Sequence([.. Tokens], Score, null) { Parent = this };
        }


        /// <summary>
        /// Attaches the parent's cache to a branched sequence.
        /// </summary>
        /// <param name="takeOwnership">if set to <c>true</c> the parent's cache is moved instead of cloned, the parent is left without one.</param>
        public void AttachCache(bool takeOwnership)
        {
            if (Parent is null)
                return;

            if (takeOwnership)
            {
                _cache = Parent._cache;
                Parent._cache = null;
            }
            else
            {
                _cache = Parent._cache.Clone();
            }
            Parent = null;
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            Tokens.Clear();
            _cache?.Dispose();
            _cache = null;
            Parent = null;
        }
    }
}
