// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
namespace TensorStack.OnnxRuntime.LLM.Processing
{
    /// <summary>
    /// Decides whether a sequence is complete after each generated token.
    /// </summary>
    public interface ITokenProcessor
    {
        /// <summary>
        /// Processes the sequence after a token was added.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        /// <returns><c>true</c> if the sequence is complete.</returns>
        bool Process(Sequence sequence);
    }
}
