// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using TensorStack.Common.Tensor;

namespace TensorStack.OnnxRuntime.LLM.Tokenizers
{
    public record TokenizerResult
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TokenizerResult"/> class.
        /// </summary>
        /// <param name="inputIds">The input ids [1, length].</param>
        /// <param name="mask">The attention mask [1, length].</param>
        /// <param name="weights">The optional token weights.</param>
        /// <param name="normalizedInput">The optional normalized input text.</param>
        public TokenizerResult(Tensor<long> inputIds, Tensor<long> mask, Tensor<float> weights = default, string normalizedInput = default)
        {
            Mask = mask;
            Weights = weights;
            InputIds = inputIds;
            NormalizedInput = normalizedInput;
        }


        /// <summary>
        /// Initializes a new instance of the <see cref="TokenizerResult"/> class.
        /// </summary>
        /// <param name="inputIds">The input ids.</param>
        /// <param name="mask">The attention mask.</param>
        /// <param name="weights">The optional token weights.</param>
        /// <param name="normalizedInput">The optional normalized input text.</param>
        public TokenizerResult(long[] inputIds, long[] mask, float[] weights = default, string normalizedInput = default)
        {
            Mask = new Tensor<long>(mask, [1, mask.Length]);
            InputIds = new Tensor<long>(inputIds, [1, inputIds.Length]);
            NormalizedInput = normalizedInput;
            if (weights != null)
                Weights = new Tensor<float>(weights, [1, weights.Length]);
        }

        public Tensor<long> Mask { get; set; }
        public Tensor<long> InputIds { get; set; }
        public Tensor<float> Weights { get; set; }
        public string NormalizedInput { get; set; }
        public int Length => (int)InputIds.Length;
    }
}
