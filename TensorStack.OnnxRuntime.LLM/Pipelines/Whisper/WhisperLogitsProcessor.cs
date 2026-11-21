// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Collections.Generic;
using TensorStack.Common.Tensor;
using TensorStack.OnnxRuntime.LLM.Processing;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Whisper
{
    public sealed class WhisperLogitsProcessor : ILogitsProcessor
    {
        private readonly WhisperTokenizer _tokenizer;
        private readonly int _promptLength;

        /// <summary>
        /// Initializes a new instance of the <see cref="WhisperLogitsProcessor"/> class.
        /// </summary>
        /// <param name="tokenizer">The tokenizer.</param>
        /// <param name="promptLength">The decoder prompt length.</param>
        public WhisperLogitsProcessor(WhisperTokenizer tokenizer, int promptLength)
        {
            _tokenizer = tokenizer;
            _promptLength = promptLength;
        }


        /// <summary>
        /// Suppresses the text suppress tokens, every special and timestamp token, and blank or EOS as the first token.
        /// </summary>
        /// <param name="inputs">The inputs.</param>
        /// <param name="logits">The logits.</param>
        public void Process(List<long> inputs, Tensor<float> logits)
        {
            var vocabSize = logits.Dimensions[^1];
            foreach (var token in _tokenizer.SuppressTokens)
            {
                if (token < vocabSize)
                    logits[0, token] = float.NegativeInfinity;
            }

            for (var token = (int)_tokenizer.StartOfTranscriptToken; token < vocabSize; token++)
                logits[0, token] = float.NegativeInfinity;

            if (inputs.Count == _promptLength)
            {
                foreach (var token in _tokenizer.BeginSuppressTokens)
                {
                    if (token < vocabSize)
                        logits[0, (int)token] = float.NegativeInfinity;
                }
            }
        }
    }
}
