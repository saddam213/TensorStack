// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Collections.Generic;
using TensorStack.Common.Tensor;

namespace TensorStack.OnnxRuntime.LLM.Processing
{
    /// <summary>
    /// Forces the BOS token at a set position, e.g. BART-style models that start with &lt;/s&gt; then a forced &lt;s&gt;.
    /// </summary>
    public sealed class BOSLogitsProcessor : ILogitsProcessor
    {
        private readonly long _bosTokenId;
        private readonly int _position;

        /// <summary>
        /// Initializes a new instance of the <see cref="BOSLogitsProcessor"/> class.
        /// </summary>
        /// <param name="bosTokenId">The bos token identifier.</param>
        /// <param name="position">The sequence position the BOS token is forced at.</param>
        public BOSLogitsProcessor(long bosTokenId, int position = 1)
        {
            _bosTokenId = bosTokenId;
            _position = position;
        }


        /// <summary>
        /// Leaves only the BOS token selectable when the next token is at the forced position.
        /// </summary>
        /// <param name="inputs">The inputs.</param>
        /// <param name="logits">The logits.</param>
        public void Process(List<long> inputs, Tensor<float> logits)
        {
            if (inputs.Count != _position)
                return;

            logits.Fill(float.NegativeInfinity);
            logits[0, (int)_bosTokenId] = 0f;
        }
    }
}
