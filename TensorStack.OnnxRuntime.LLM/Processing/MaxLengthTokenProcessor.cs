// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
namespace TensorStack.OnnxRuntime.LLM.Processing
{
    public sealed class MaxLengthTokenProcessor : ITokenProcessor
    {
        private readonly int _maxLength;

        /// <summary>
        /// Initializes a new instance of the <see cref="MaxLengthTokenProcessor"/> class.
        /// </summary>
        /// <param name="maxLength">The maximum sequence length.</param>
        public MaxLengthTokenProcessor(int maxLength)
        {
            _maxLength = maxLength;
        }


        /// <summary>
        /// Checks whether the sequence reached the maximum length.
        /// </summary>
        /// <param name="sequence">The sequence.</param>
        /// <returns><c>true</c> if the sequence is complete.</returns>
        public bool Process(Sequence sequence)
        {
            return sequence.Tokens.Count >= _maxLength;
        }
    }
}
