// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Collections.Generic;
using TensorStack.Common.Tensor;

namespace TensorStack.OnnxRuntime.LLM.Processing
{
    public sealed class SuppressTokenLogitsProcessor : ILogitsProcessor
    {
        private readonly int[] _suppressTokens;

        /// <summary>
        /// Initializes a new instance of the <see cref="SuppressTokenLogitsProcessor"/> class.
        /// </summary>
        /// <param name="suppressTokens">The token ids to suppress.</param>
        public SuppressTokenLogitsProcessor(int[] suppressTokens)
        {
            _suppressTokens = suppressTokens;
        }


        /// <summary>
        /// Sets the suppressed tokens to -inf so they are never selected.
        /// </summary>
        /// <param name="inputs">The inputs.</param>
        /// <param name="logits">The logits.</param>
        public void Process(List<long> inputs, Tensor<float> logits)
        {
            var vocabSize = logits.Dimensions[^1];
            foreach (var suppressToken in _suppressTokens)
            {
                if (suppressToken >= 0 && suppressToken < vocabSize)
                    logits[0, suppressToken] = float.NegativeInfinity;
            }
        }
    }
}
