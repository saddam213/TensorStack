// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Collections.Generic;

namespace TensorStack.OnnxRuntime.LLM.Processing
{
    public sealed class EOSTokenProcessor : ITokenProcessor
    {
        private readonly int _minLength;
        private readonly HashSet<long> _eosTokenIds;

        /// <summary>
        /// Initializes a new instance of the <see cref="EOSTokenProcessor"/> class.
        /// </summary>
        /// <param name="minLength">The minimum sequence length, an earlier EOS makes the sequence invalid.</param>
        /// <param name="eosTokenIds">The EOS token identifiers.</param>
        public EOSTokenProcessor(int minLength, params long[] eosTokenIds)
        {
            _minLength = minLength;
            _eosTokenIds = [.. eosTokenIds];
        }


        /// <summary>
        /// Checks whether the sequence ended with an EOS token.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        /// <returns><c>true</c> if the sequence is complete.</returns>
        public bool Process(Sequence sequence)
        {
            var eosTokenFound = sequence.Tokens.Count > 0 && _eosTokenIds.Contains(sequence.Tokens[^1]);
            if (eosTokenFound && sequence.Length < _minLength)
                sequence.Score = float.NegativeInfinity;

            return eosTokenFound;
        }
    }
}