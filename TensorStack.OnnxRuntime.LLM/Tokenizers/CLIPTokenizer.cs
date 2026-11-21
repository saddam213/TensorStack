// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using Microsoft.ML.Tokenizers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TensorStack.Common;

namespace TensorStack.OnnxRuntime.LLM.Tokenizers
{
    public sealed class CLIPTokenizer : ITokenizer
    {
        private const long BOSToken = 49406;
        private const long EOSToken = 49407;
        private const string UnknownToken = "<|endoftext|>";
        private const string EndOfWordSuffix = "</w>";
        private readonly TokenizerConfig _configuration;
        private readonly BpeTokenizer _tokenizer;
        private readonly IReadOnlyDictionary<long, string> _specialTokens;
        private readonly Dictionary<long, string> _vocabulary;

        /// <summary>
        /// Initializes a new instance of the <see cref="CLIPTokenizer"/> class.
        /// </summary>
        /// <param name="configuration">The configuration, its path (or the folder of it) holds the tokenizer.json, or vocab.json and merges.txt.</param>
        public CLIPTokenizer(TokenizerConfig configuration)
        {
            _configuration = configuration;
            _tokenizer = CreateTokenizer();
            _specialTokens = _tokenizer.SpecialTokens?.ToDictionary(k => (long)k.Value, v => v.Key) ?? [];
            _vocabulary = new Dictionary<long, string>();
            foreach (var entry in _tokenizer.Vocabulary)
                _vocabulary.TryAdd(entry.Value, entry.Key);
        }

        public long BOS => BOSToken;
        public long EOS => EOSToken;
        public IReadOnlyDictionary<long, string> SpecialTokens => _specialTokens;


        /// <summary>
        /// Encodes the text to tokens.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <param name="includeBOSAndEOSTokens">if set to <c>true</c> the tokens are wrapped with BOS and EOS.</param>
        public Task<TokenizerResult> EncodeAsync(ReadOnlySpan<char> input, bool includeBOSAndEOSTokens = true)
        {
            var tokenIds = _tokenizer
                .EncodeToIds(input)
                .ToArray()
                .ToLong();

            var resultTokenIds = new List<long>(tokenIds.Length + 2);
            if (includeBOSAndEOSTokens)
                resultTokenIds.Add(BOSToken);
            resultTokenIds.AddRange(tokenIds);
            if (includeBOSAndEOSTokens)
                resultTokenIds.Add(EOSToken);

            var attentionMask = Enumerable.Repeat(1L, resultTokenIds.Count).ToArray();
            return Task.FromResult(new TokenizerResult(resultTokenIds.ToArray(), attentionMask));
        }


        /// <summary>
        /// Encodes the text to tokens wrapped with BOS and EOS.
        /// </summary>
        /// <param name="input">The input.</param>
        public Task<TokenizerResult> EncodeAsync(ReadOnlySpan<char> input)
        {
            return EncodeAsync(input, true);
        }


        /// <summary>
        /// Decodes the specified token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        public string Decode(int token, bool considerSpecialTokens = false)
        {
            return Decode((long)token, considerSpecialTokens);
        }


        /// <summary>
        /// Decodes the specified token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        public string Decode(long token, bool considerSpecialTokens = false)
        {
            if (_specialTokens.TryGetValue(token, out var specialToken))
                return considerSpecialTokens ? specialToken : string.Empty;

            return _vocabulary.TryGetValue(token, out var vocabToken)
                ? vocabToken
                : string.Empty;
        }


        /// <summary>
        /// Decodes the specified tokens to text.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        public string Decode(IEnumerable<int> tokens, bool considerSpecialTokens = false)
        {
            return _tokenizer.Decode(tokens, considerSpecialTokens);
        }


        /// <summary>
        /// Decodes the specified tokens to text.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        public string Decode(IEnumerable<long> tokens, bool considerSpecialTokens = false)
        {
            return Decode(tokens.Select(Convert.ToInt32), considerSpecialTokens);
        }


        /// <summary>
        /// Decodes the specified tokens to text.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        public Task<string> DecodeAsync(IEnumerable<int> tokens, bool considerSpecialTokens = false)
        {
            return Task.FromResult(Decode(tokens, considerSpecialTokens));
        }


        /// <summary>
        /// Decodes the specified tokens to text.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        public Task<string> DecodeAsync(IEnumerable<long> tokens, bool considerSpecialTokens = false)
        {
            return Task.FromResult(Decode(tokens, considerSpecialTokens));
        }


        /// <summary>
        /// Creates the tokenizer.
        /// </summary>
        private BpeTokenizer CreateTokenizer()
        {
            var directory = Directory.Exists(_configuration.Path) ? _configuration.Path : Path.GetDirectoryName(_configuration.Path);
            var tokenizerJson = TokenizerJson.Load(directory);
            if (tokenizerJson is not null)
            {
                var vocabulary = tokenizerJson.Vocabulary.Select(x => new KeyValuePair<string, int>(x.Key, (int)x.Value));
                return BpeTokenizer.Create(new BpeOptions(vocabulary)
                {
                    Merges = tokenizerJson.Merges.Select(x => $"{x.PartA} {x.PartB}"),
                    Normalizer = new LowerCaseNormalizer(),
                    UnknownToken = UnknownToken,
                    EndOfWordSuffix = EndOfWordSuffix
                });
            }

            var vocabFile = Path.Combine(directory, "vocab.json");
            var mergesFile = Path.Combine(directory, "merges.txt");
            return BpeTokenizer.Create(vocabFile, mergesFile, normalizer: new LowerCaseNormalizer(), unknownToken: UnknownToken, endOfWordSuffix: EndOfWordSuffix);
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            _vocabulary.Clear();
        }
    }
}
