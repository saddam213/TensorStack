using System;
using System.Collections.Generic;
using System.Text;
using TensorStack.LLM.Common;

namespace TensorStack.LlamaCpp.Native
{
    /// <summary>
    /// The vocabulary of a llama.cpp model.
    /// </summary>
    internal sealed unsafe class LlamaVocabulary : TokenVocabulary
    {
        private readonly nint _vocab;
        private readonly int _tokenCount;

        /// <summary>
        /// Initializes a new instance of the <see cref="LlamaVocabulary"/> class.
        /// </summary>
        /// <param name="vocab">The native vocabulary.</param>
        /// <param name="formatter">The prompt formatter.</param>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public LlamaVocabulary(nint vocab, PromptFormatter formatter, string mediaMarker)
        {
            _vocab = vocab;
            _tokenCount = NativeApi.llama_vocab_n_tokens(vocab);
            Initialize(formatter, mediaMarker);
        }

        /// <summary>
        /// Gets the number of tokens in the vocabulary.
        /// </summary>
        public override int TokenCount => _tokenCount;


        /// <summary>
        /// Tokenizes the text.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="isAddSpecial">if set to <c>true</c> the begin token is added when the model requires it.</param>
        /// <param name="isParseSpecial">if set to <c>true</c> special tokens in the text are parsed as tokens.</param>
        public override int[] Tokenize(string text, bool isAddSpecial, bool isParseSpecial)
        {
            var bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
            var tokens = new int[bytes.Length + 8];
            fixed (byte* bytesPtr = bytes)
            fixed (int* tokensPtr = tokens)
            {
                var count = NativeApi.llama_tokenize(_vocab, bytesPtr, bytes.Length, tokensPtr, tokens.Length, isAddSpecial, isParseSpecial);
                if (count >= 0)
                    return tokens.AsSpan(0, count).ToArray();

                // A negative count is the size that is required
                tokens = new int[-count];
                fixed (int* resizedPtr = tokens)
                {
                    count = NativeApi.llama_tokenize(_vocab, bytesPtr, bytes.Length, resizedPtr, tokens.Length, isAddSpecial, isParseSpecial);
                    if (count < 0)
                        throw new Exception("llama.cpp failed to tokenize the prompt.");

                    return tokens.AsSpan(0, count).ToArray();
                }
            }
        }


        /// <summary>
        /// Gets the control tokens of the vocabulary with their text.
        /// </summary>
        protected override IEnumerable<KeyValuePair<int, string>> GetControlTokens()
        {
            var controlTokens = new List<KeyValuePair<int, string>>();
            for (int token = 0; token < _tokenCount; token++)
            {
                if (NativeApi.llama_vocab_get_attr(_vocab, token).HasFlag(NativeApi.TokenAttribute.Control))
                    controlTokens.Add(new KeyValuePair<int, string>(token, NativeApi.PtrToString(NativeApi.llama_vocab_get_text(_vocab, token))));
            }
            return controlTokens;
        }


        /// <summary>
        /// Gets the UTF8 bytes of a token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="buffer">The buffer.</param>
        /// <returns>The number of bytes written.</returns>
        protected override int GetTokenBytes(int token, ref byte[] buffer)
        {
            fixed (byte* bufferPtr = buffer)
            {
                var count = NativeApi.llama_token_to_piece(_vocab, token, bufferPtr, buffer.Length, 0, true);
                if (count >= 0)
                    return count;
            }

            // A negative count is the size that is required
            buffer = new byte[-NativeApi.llama_token_to_piece(_vocab, token, null, 0, 0, true)];
            fixed (byte* bufferPtr = buffer)
            {
                return Math.Max(0, NativeApi.llama_token_to_piece(_vocab, token, bufferPtr, buffer.Length, 0, true));
            }
        }


        /// <summary>
        /// Determines whether the model marks the token as the end of the generation.
        /// </summary>
        /// <param name="token">The token.</param>
        protected override bool IsEndToken(int token)
        {
            return NativeApi.llama_vocab_is_eog(_vocab, token);
        }
    }
}
