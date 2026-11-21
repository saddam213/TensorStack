// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using Microsoft.ML.Tokenizers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace TensorStack.OnnxRuntime.LLM.Tokenizers
{
    public sealed class T5Tokenizer : ITokenizer
    {
        private readonly TokenizerConfig _configuration;
        private readonly SentencePieceTokenizer _tokenizer;
        private readonly IReadOnlyDictionary<long, string> _specialTokens;
        private readonly Dictionary<long, string> _vocabulary;

        /// <summary>
        /// Initializes a new instance of the <see cref="T5Tokenizer"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public T5Tokenizer(TokenizerConfig configuration)
        {
            _configuration = configuration;
            _tokenizer = CreateTokenizer();
            _specialTokens = (_tokenizer.SpecialTokens ?? new Dictionary<string, int>()).ToDictionary(k => (long)k.Value, v => v.Key);
            _vocabulary = new Dictionary<long, string>();
            foreach (var entry in _tokenizer.Vocabulary)
                _vocabulary.TryAdd(entry.Value, entry.Key);
        }

        /// <summary>
        /// Gets the BOS token.
        /// </summary>
        public long BOS => _configuration.BOS;

        /// <summary>
        /// Gets the EOS token.
        /// </summary>
        public long EOS => _configuration.EOS;

        /// <summary>
        /// Gets the special tokens.
        /// </summary>
        public IReadOnlyDictionary<long, string> SpecialTokens => _specialTokens;


        /// <summary>
        /// Encodes the text to tokens.
        /// </summary>
        /// <param name="text">The text.</param>
        public Task<TokenizerResult> EncodeAsync(ReadOnlySpan<char> text)
        {
            var tokens = _tokenizer.EncodeToTokens(text, out var normalizedText, false, false);
            var inputIds = tokens.Select(x => Convert.ToInt64(x.Id)).ToArray();
            var attentionMask = Enumerable.Repeat<long>(1, inputIds.Length).ToArray();
            return Task.FromResult(new TokenizerResult(inputIds, attentionMask, normalizedInput: normalizedText));
        }


        /// <summary>
        /// Decodes the tokens to text.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> [consider special tokens].</param>
        public string Decode(IEnumerable<int> tokens, bool considerSpecialTokens = false)
        {
            return _tokenizer.Decode(tokens, considerSpecialTokens);
        }


        /// <summary>
        /// Decodes the tokens to text.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> [consider special tokens].</param>
        public string Decode(IEnumerable<long> tokens, bool considerSpecialTokens = false)
        {
            return Decode([.. tokens.Select(Convert.ToInt32)], considerSpecialTokens);
        }


        /// <summary>
        /// Decodes the tokens to text.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> [consider special tokens].</param>
        public Task<string> DecodeAsync(IEnumerable<int> tokens, bool considerSpecialTokens = false)
        {
            return Task.FromResult(Decode(tokens, considerSpecialTokens));
        }


        /// <summary>
        /// Decodes the tokens to text.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> [consider special tokens].</param>
        public Task<string> DecodeAsync(IEnumerable<long> tokens, bool considerSpecialTokens = false)
        {
            return Task.FromResult(Decode([.. tokens.Select(Convert.ToInt32)], considerSpecialTokens));
        }


        /// <summary>
        /// Decodes the specified token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> [consider special tokens].</param>
        public string Decode(int token, bool considerSpecialTokens = false)
        {
            return Decode((long)token, considerSpecialTokens);
        }


        /// <summary>
        /// Decodes the specified token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> [consider special tokens].</param>
        public string Decode(long token, bool considerSpecialTokens = false)
        {
            if (_specialTokens.TryGetValue(token, out var specialToken))
                return considerSpecialTokens ? specialToken : string.Empty;

            if (_vocabulary.TryGetValue(token, out var vocabToken))
                return vocabToken.Replace('▁', ' ');

            return string.Empty;
        }


        /// <summary>
        /// Creates the tokenizer, a Unigram tokenizer.json (T5) is preferred, otherwise the SentencePiece model file is read.
        /// The configuration path is the model file or its folder, Microsoft.ML.Tokenizers 3.0 fails to load T5 spiece.model files.
        /// </summary>
        private SentencePieceTokenizer CreateTokenizer()
        {
            var folder = Directory.Exists(_configuration.Path) ? _configuration.Path : Path.GetDirectoryName(_configuration.Path);
            var tokenizerJson = TokenizerJson.Load(folder);
            if (string.Equals(tokenizerJson?.ModelType, "Unigram", StringComparison.OrdinalIgnoreCase))
            {
                using (var jsonStream = File.OpenRead(TokenizerJson.GetPath(folder)))
                {
                    return SentencePieceTokenizer.CreateFromTokenizerJson(jsonStream, addBeginningOfSentence: false, addEndOfSentence: true);
                }
            }

            var specialTokens = tokenizerJson?.AddedTokens.ToDictionary(k => k.Value, v => (int)v.Key);
            using (var fileStream = File.OpenRead(_configuration.Path))
            {
                return SentencePieceTokenizer.Create(fileStream, addBeginningOfSentence: false, addEndOfSentence: true, specialTokens);
            }
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose() { }
    }
}
