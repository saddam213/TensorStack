// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Collections.Generic;
using TensorStack.Common.Tensor;

namespace TensorStack.OnnxRuntime.LLM.Processing
{
    public sealed class EOSTokenProcessor : ITokenProcessor, ILogitsProcessor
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
            return sequence.Tokens.Count > 0 && _eosTokenIds.Contains(sequence.Tokens[^1]);
        }


        /// <summary>
        /// Suppresses the EOS tokens while the sequence is shorter than the minimum length.
        /// </summary>
        /// <param name="inputs">The sequence tokens so far.</param>
        /// <param name="logits">The next-token logits [1, vocab].</param>
        public void Process(List<long> inputs, Tensor<float> logits)
        {
            if (inputs.Count + 1 >= _minLength)
                return;

            var vocabSize = logits.Dimensions[^1];
            foreach (var eosTokenId in _eosTokenIds)
            {
                if (eosTokenId >= 0 && eosTokenId < vocabSize)
                    logits[0, (int)eosTokenId] = float.NegativeInfinity;
            }
        }
    }
}