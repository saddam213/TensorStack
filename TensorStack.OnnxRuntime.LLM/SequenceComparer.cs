// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;

namespace TensorStack.OnnxRuntime.LLM
{
    public sealed class SequenceComparer : IEqualityComparer<Sequence>
    {
        /// <summary>
        /// Determines whether the sequences have identical tokens.
        /// </summary>
        /// <param name="x">The first sequence.</param>
        /// <param name="y">The second sequence.</param>
        /// <returns><c>true</c> if the sequences are duplicates; otherwise, <c>false</c>.</returns>
        public bool Equals(Sequence x, Sequence y)
        {
            if (ReferenceEquals(x, y))
                return true;
            if (x is null || y is null)
                return false;

            var xTokens = x.Tokens;
            var yTokens = y.Tokens;
            if (xTokens.Count != yTokens.Count)
                return false;

            for (int i = xTokens.Count - 1; i >= 0; i--)
            {
                if (xTokens[i] != yTokens[i])
                    return false;
            }
            return true;
        }


        /// <summary>
        /// Returns a hash code of the sequence tokens.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        public int GetHashCode(Sequence sequence)
        {
            var hash = new HashCode();
            foreach (var token in sequence.Tokens)
                hash.Add(token);
            return hash.ToHashCode();
        }
    }
}
