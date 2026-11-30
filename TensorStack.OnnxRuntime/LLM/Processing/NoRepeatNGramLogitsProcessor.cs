// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Collections.Generic;
using TensorStack.Common.Tensor;

namespace TensorStack.OnnxRuntime.LLM.Processing
{
    public sealed class NoRepeatNGramLogitsProcessor : ILogitsProcessor
    {
        private readonly int _noRepeatNgramSize;

        /// <summary>
        /// Initializes a new instance of the <see cref="NoRepeatNGramLogitsProcessor"/> class.
        /// </summary>
        /// <param name="noRepeatNgramSize">Size of the no repeat ngram.</param>
        public NoRepeatNGramLogitsProcessor(int noRepeatNgramSize)
        {
            _noRepeatNgramSize = noRepeatNgramSize;
        }


        /// <summary>
        /// Bans every token that would complete an n-gram already present in the inputs.
        /// </summary>
        /// <param name="inputIds">The inputs.</param>
        /// <param name="logits">The logits.</param>
        public void Process(List<long> inputIds, Tensor<float> logits)
        {
            var ngramSize = _noRepeatNgramSize;
            if (ngramSize <= 0 || inputIds.Count + 1 < ngramSize)
                return;

            var vocabSize = logits.Dimensions[^1];
            var prefixStart = inputIds.Count - (ngramSize - 1);
            for (int start = 0; start + ngramSize <= inputIds.Count; start++)
            {
                if (!IsPrefixMatch(inputIds, start, prefixStart, ngramSize - 1))
                    continue;

                var bannedToken = inputIds[start + ngramSize - 1];
                if (bannedToken >= 0 && bannedToken < vocabSize)
                    logits[0, (int)bannedToken] = float.NegativeInfinity;
            }
        }


        /// <summary>
        /// Determines whether the tokens at the start index match the current prefix.
        /// </summary>
        /// <param name="inputIds">The input ids.</param>
        /// <param name="start">The start index of the candidate n-gram.</param>
        /// <param name="prefixStart">The start index of the current prefix.</param>
        /// <param name="length">The prefix length.</param>
        private static bool IsPrefixMatch(List<long> inputIds, int start, int prefixStart, int length)
        {
            for (int i = 0; i < length; i++)
            {
                if (inputIds[start + i] != inputIds[prefixStart + i])
                    return false;
            }
            return true;
        }
    }
}
