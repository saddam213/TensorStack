// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using TensorStack.OnnxRuntime.LLM.Tokenizers;

namespace TensorStack.OnnxRuntime.LLM.Common
{
    /// <summary>
    /// Turns a growing token sequence into text deltas for progress streaming.
    /// Decodes the whole sequence each step so characters split across tokens (UTF-8 multi-byte) are emitted whole.
    /// </summary>
    public sealed class TokenStreamDecoder
    {
        private const char ReplacementChar = '�';
        private readonly ITokenizer _tokenizer;
        private string _text = string.Empty;

        /// <summary>
        /// Initializes a new instance of the <see cref="TokenStreamDecoder"/> class.
        /// </summary>
        /// <param name="tokenizer">The tokenizer.</param>
        public TokenStreamDecoder(ITokenizer tokenizer)
        {
            _tokenizer = tokenizer;
        }


        /// <summary>
        /// Decodes the tokens and returns the progress since the last call.
        /// </summary>
        /// <param name="tokens">The full token sequence.</param>
        /// <returns>The new text, or the full text with IsReset when the sequence no longer extends the previous text.</returns>
        public GenerateProgress Next(IEnumerable<long> tokens)
        {
            // Hold back a trailing incomplete character until the next token completes it
            var text = _tokenizer.Decode(tokens);
            var length = text.Length;
            while (length > 0 && text[length - 1] == ReplacementChar)
                length--;
            text = text[..length];

            // Delta
            if (text.StartsWith(_text, StringComparison.Ordinal))
            {
                var delta = text[_text.Length..];
                _text = text;
                return new GenerateProgress { Result = delta };
            }

            // Reset
            _text = text;
            return new GenerateProgress { Result = text, IsReset = true };
        }
    }
}
