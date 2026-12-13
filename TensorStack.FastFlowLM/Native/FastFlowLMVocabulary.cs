using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using TensorStack.LLM.Common;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// The vocabulary of a FastFlowLM model.
    /// </summary>
    internal sealed unsafe class FastFlowLMVocabulary : TokenVocabulary
    {
        private const string TokenizerFile = "tokenizer.json";
        private readonly nint _model;
        private readonly int _tokenCount;
        private readonly int _beginToken;
        private readonly HashSet<int> _endTokens = [];
        private readonly Dictionary<int, string> _specialTokens = [];

        /// <summary>
        /// Initializes a new instance of the <see cref="FastFlowLMVocabulary"/> class.
        /// </summary>
        /// <param name="model">The native model.</param>
        /// <param name="modelDirectory">The model folder.</param>
        /// <param name="formatter">The prompt formatter.</param>
        public FastFlowLMVocabulary(nint model, string modelDirectory, PromptFormatter formatter)
        {
            _model = model;
            _tokenCount = NativeApi.ThrowOnError(NativeApi.flm_vocab_size(model), "read the vocabulary");
            _beginToken = NativeApi.flm_bos_id(model);

            // End tokens
            var count = 0;
            NativeApi.flm_eos_ids(model, null, ref count);
            var endTokens = new int[count];
            fixed (int* endTokensPtr = endTokens)
            {
                NativeApi.ThrowOnError(NativeApi.flm_eos_ids(model, endTokensPtr, ref count), "read the end tokens");
            }
            _endTokens.UnionWith(endTokens);

            ReadSpecialTokens(Path.Combine(modelDirectory, TokenizerFile));
            Initialize(formatter, null);
        }

        /// <summary>
        /// Gets the number of tokens in the vocabulary.
        /// </summary>
        public override int TokenCount => _tokenCount;


        /// <summary>
        /// Tokenizes the text, special tokens in the text are always parsed as tokens.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="isAddSpecial">Not used, a begin token the tokenizer puts in front of the text is removed.</param>
        /// <param name="isParseSpecial">Not used, the FastFlowLM tokenizer always parses special tokens.</param>
        public override int[] Tokenize(string text, bool isAddSpecial, bool isParseSpecial)
        {
            text ??= string.Empty;
            var count = 0;
            var result = NativeApi.flm_tokenize(_model, text, null, ref count);
            if (result != NativeApi.ErrorBuffer)
                NativeApi.ThrowOnError(result, "tokenize the prompt");

            var tokens = new int[count];
            fixed (int* tokensPtr = tokens)
            {
                NativeApi.ThrowOnError(NativeApi.flm_tokenize(_model, text, tokensPtr, ref count), "tokenize the prompt");
            }

            // A begin token the tokenizer put in front is not part of the text
            if (_beginToken < 0 || (_specialTokens.TryGetValue(_beginToken, out var beginText) && text.StartsWith(beginText, StringComparison.Ordinal)))
                return tokens;

            var skip = 0;
            while (skip < tokens.Length && tokens[skip] == _beginToken)
                skip++;

            return skip == 0 ? tokens : tokens.AsSpan(skip).ToArray();
        }


        /// <summary>
        /// Gets the control tokens of the vocabulary with their text.
        /// </summary>
        protected override IEnumerable<KeyValuePair<int, string>> GetControlTokens()
        {
            return _specialTokens;
        }


        /// <summary>
        /// Gets the UTF8 bytes of a token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="buffer">The buffer.</param>
        /// <returns>The number of bytes written.</returns>
        protected override int GetTokenBytes(int token, ref byte[] buffer)
        {
            var count = buffer.Length;
            fixed (byte* bufferPtr = buffer)
            {
                var result = NativeApi.flm_token_text(_model, token, bufferPtr, ref count);
                if (result >= 0)
                    return count;
                if (result != NativeApi.ErrorBuffer)
                    return 0;
            }

            // The count is the size that is required
            buffer = new byte[count];
            fixed (byte* bufferPtr = buffer)
            {
                return NativeApi.flm_token_text(_model, token, bufferPtr, ref count) >= 0 ? count : 0;
            }
        }


        /// <summary>
        /// Determines whether the model marks the token as the end of the generation.
        /// </summary>
        /// <param name="token">The token.</param>
        protected override bool IsEndToken(int token)
        {
            return _endTokens.Contains(token);
        }


        /// <summary>
        /// Reads the tokens the tokenizer flags as special, they are the control tokens of the model.
        /// </summary>
        /// <param name="tokenizerFile">The tokenizer.json of the model.</param>
        private void ReadSpecialTokens(string tokenizerFile)
        {
            if (!File.Exists(tokenizerFile))
                throw new Exception($"Failed to find the tokenizer of the model: {tokenizerFile}");

            using (var stream = File.OpenRead(tokenizerFile))
            using (var document = JsonDocument.Parse(stream))
            {
                if (!document.RootElement.TryGetProperty("added_tokens", out var addedTokens) || addedTokens.ValueKind != JsonValueKind.Array)
                    return;

                foreach (var addedToken in addedTokens.EnumerateArray())
                {
                    if (!addedToken.TryGetProperty("special", out var special) || special.ValueKind != JsonValueKind.True)
                        continue;
                    if (!addedToken.TryGetProperty("id", out var id) || !addedToken.TryGetProperty("content", out var content))
                        continue;

                    _specialTokens[id.GetInt32()] = content.GetString();
                }
            }
        }
    }
}
