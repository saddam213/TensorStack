// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Collections.Generic;
using TensorStack.Common.Tensor;

namespace TensorStack.OnnxRuntime.LLM.Processing
{
    /// <summary>
    /// Adjusts the next-token logits before sampling.
    /// </summary>
    public interface ILogitsProcessor
    {
        /// <summary>
        /// Processes the logits for the next token in place.
        /// </summary>
        /// <param name="inputs">The sequence tokens so far.</param>
        /// <param name="logits">The next-token logits [1, vocab].</param>
        void Process(List<long> inputs, Tensor<float> logits);
    }
}
