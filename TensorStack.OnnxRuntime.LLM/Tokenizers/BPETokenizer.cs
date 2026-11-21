// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TensorStack.Common;

namespace TensorStack.OnnxRuntime.LLM.Tokenizers
{
    public partial class BPETokenizer : ITokenizer
    {
        private string[] _specialTokensByLength;

        /// <summary>
        /// Initializes a new instance of the <see cref="BPETokenizer"/> class.
        /// </summary>
        /// <param name="configuration">The configuration, tokenizer.json is read from its path, or vocab.json, merges.txt and tokenizer_config.json when there is none.</param>
        public BPETokenizer(TokenizerConfig configuration)
        {
            Configuration = configuration;
            UnicodeMap = CreateUnicodeMapping();
            var tokenizerJson = TokenizerJson.Load(configuration.Path);
            SpecialTokensMap = CreateSpecialTokenMapping(tokenizerJson);
            VocabularyMap = CreateVocabMapping(tokenizerJson);
            MergesMap = CreateMergesMapping(tokenizerJson);
            PreTokenizeRegex = CreatePreTokenizeRegex();
        }

        protected TokenizerConfig Configuration { get; }
        protected MapCollection<byte, char> UnicodeMap { get; }
        protected MapCollection<long, string> VocabularyMap { get; }
        protected Dictionary<MergeToken, int> MergesMap { get; }
        protected MapCollection<long, string> SpecialTokensMap { get; }
        protected Regex PreTokenizeRegex { get; }

        public long BOS => Configuration.BOS;
        public long EOS => Configuration.EOS;
        public IReadOnlyDictionary<long, string> SpecialTokens => SpecialTokensMap.AsReadOnly();


        /// <summary>
        /// Encodes the specified text to tokens.
        /// </summary>
        /// <param name="text">The text.</param>
        public virtual Task<TokenizerResult> EncodeAsync(ReadOnlySpan<char> text)
        {
            return Task.FromResult(EncodeString(text));
        }


        /// <summary>
        /// Decodes the specified tokens to string.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> decode special tokens.</param>
        public string Decode(IEnumerable<int> tokens, bool considerSpecialTokens = false)
        {
            return Decode([.. tokens.Select(Convert.ToInt64)], considerSpecialTokens);
        }


        /// <summary>
        /// Decodes the specified tokens to string.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> decode special tokens.</param>
        public string Decode(IEnumerable<long> tokens, bool considerSpecialTokens = false)
        {
            var tokenIds = considerSpecialTokens
                ? tokens.Select(IdToToken)
                : tokens.Where(token => !SpecialTokensMap.ContainsKey(token)).Select(IdToToken);

            return TokensToString(tokenIds);
        }


        /// <summary>
        /// Decodes the specified tokens to string.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> decode special tokens.</param>
        public Task<string> DecodeAsync(IEnumerable<int> tokens, bool considerSpecialTokens = false)
        {
            return Task.FromResult(Decode(tokens, considerSpecialTokens));
        }


        /// <summary>
        /// Decodes the specified tokens to string.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> decode special tokens.</param>
        public Task<string> DecodeAsync(IEnumerable<long> tokens, bool considerSpecialTokens = false)
        {
            return Task.FromResult(Decode(tokens, considerSpecialTokens));
        }


        /// <summary>
        /// Decodes the specified token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> decode special tokens.</param>
        public string Decode(int token, bool considerSpecialTokens = false)
        {
            return Decode((long)token, considerSpecialTokens);
        }


        /// <summary>
        /// Decodes the specified token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> decode special tokens.</param>
        public string Decode(long token, bool considerSpecialTokens = false)
        {
            if (!considerSpecialTokens && SpecialTokensMap.ContainsKey(token))
                return string.Empty;

            return TokensToString([IdToToken(token)]);
        }


        /// <summary>
        /// TokenId to Token.
        /// </summary>
        /// <param name="id">The identifier.</param>
        public string IdToToken(long id)
        {
            if (VocabularyMap.TryGetValue(id, out string token))
                return token;

            return VocabularyMap.TryGetValue(Configuration.UNK, out string unknownToken)
                ? unknownToken
                : string.Empty;
        }


        /// <summary>
        /// Token to TokenId.
        /// </summary>
        /// <param name="token">The token.</param>
        public long TokenToId(string token)
        {
            if (VocabularyMap.TryGetValue(token, out long tokenId))
            {
                return tokenId;
            }
            return Configuration.UNK;
        }


        /// <summary>
        /// Creates the pre tokenize regex.
        /// </summary>
        /// <returns>Regex.</returns>
        protected virtual Regex CreatePreTokenizeRegex()
        {
            return DefaultPreTokenizeRegex();
        }


        /// <summary>
        /// Pre-tokenize.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <returns>System.String[].</returns>
        protected virtual string[] PreTokenize(ReadOnlySpan<char> input)
        {
            return PreTokenizeText(input);
        }


        /// <summary>
        /// Splits text with the pre-tokenize regex and maps it to the byte-level unicode characters.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <returns>System.String[].</returns>
        protected string[] PreTokenizeText(ReadOnlySpan<char> input)
        {
            var tokens = PreTokenizeRegex.Matches(input.ToString())
                .Select(m => m.Value)
                .Select(t => new string([.. Encoding.UTF8.GetBytes(t).Select(b => UnicodeMap[b])])).ToArray();
            return tokens;
        }


        /// <summary>
        /// Pre-tokenize keeping special tokens (e.g. &lt;|en|&gt;) whole, the text between them goes through the pre-tokenize regex.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <returns>System.String[].</returns>
        protected string[] PreTokenizeWithSpecialTokens(ReadOnlySpan<char> input)
        {
            _specialTokensByLength ??= [.. SpecialTokensMap.Values
                .Where(x => !string.IsNullOrEmpty(x))
                .OrderByDescending(x => x.Length)];

            var text = input.ToString();
            var tokens = new List<string>();
            var segmentStart = 0;
            var index = 0;
            while (index < text.Length)
            {
                var match = text[index] == '<'
                    ? _specialTokensByLength.FirstOrDefault(s => string.CompareOrdinal(text, index, s, 0, s.Length) == 0)
                    : null;
                if (match is null)
                {
                    index++;
                    continue;
                }

                if (index > segmentStart)
                    tokens.AddRange(PreTokenizeText(text.AsSpan(segmentStart, index - segmentStart)));

                tokens.Add(match);
                index += match.Length;
                segmentStart = index;
            }

            if (text.Length > segmentStart)
                tokens.AddRange(PreTokenizeText(text.AsSpan(segmentStart)));

            return tokens.ToArray();
        }


        /// <summary>
        /// Encodes the string, BOS text EOS truncated to the max length.
        /// </summary>
        /// <param name="input">The input.</param>
        protected virtual TokenizerResult EncodeString(ReadOnlySpan<char> input)
        {
            var inputIds = StringToTokens(input);
            if (inputIds.Length > Configuration.MaxLength)
                inputIds = [.. inputIds[..(Configuration.MaxLength - 1)], Configuration.EOS];

            var inputMask = Enumerable.Repeat(1L, inputIds.Length).ToArray();
            return new TokenizerResult(inputIds, inputMask);
        }


        /// <summary>
        /// Tokens to string.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <returns>System.String.</returns>
        protected string TokensToString(IEnumerable<string> tokens)
        {
            byte[] byteArray = tokens
                .SelectMany(c => c)
                .Select(c => UnicodeMap[c])
                .ToArray();
            return Encoding.UTF8.GetString(byteArray);
        }


        /// <summary>
        /// String to TokenIds.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <returns>System.Int64[].</returns>
        protected long[] StringToTokens(ReadOnlySpan<char> input)
        {
            var tokens = PreTokenize(input)
                .SelectMany(ApplyMerges)
                .Select(TokenToId)
                .Prepend(Configuration.BOS)
                .Append(Configuration.EOS)
                .ToArray();
            return tokens;
        }


        /// <summary>
        /// Applies the merges.
        /// </summary>
        /// <param name="token">The token.</param>
        protected List<string> ApplyMerges(string token)
        {
            if (SpecialTokensMap.ContainsKey(token))
                return [token];

            var symbols = token.Select(c => c.ToString()).ToList();
            while (symbols.Count > 1)
            {
                int bestIndex = -1;
                int bestRank = int.MaxValue;
                for (int i = 0; i < symbols.Count - 1; i++)
                {
                    var pair = new MergeToken(symbols[i], symbols[i + 1]);
                    if (MergesMap.TryGetValue(pair, out int rank) && rank < bestRank)
                    {
                        bestRank = rank;
                        bestIndex = i;
                    }
                }

                if (bestIndex == -1)
                    break;

                string merged = symbols[bestIndex] + symbols[bestIndex + 1];
                symbols[bestIndex] = merged;
                symbols.RemoveAt(bestIndex + 1);
            }
            return symbols;
        }


        /// <summary>
        /// Creates the byte to unicode mapping.
        /// </summary>
        private static MapCollection<byte, char> CreateUnicodeMapping()
        {
            var byteToUnicodeMapping = Enumerable.Range('!', '~' - '!' + 1)
                .Concat(Enumerable.Range('¡', '¬' - '¡' + 1))
                .Concat(Enumerable.Range('®', 'ÿ' - '®' + 1))
                .ToDictionary(b => (byte)b, b => (char)b);
            var index = 0;
            int numChars = byte.MaxValue + 1;
            foreach (var b in Enumerable.Range(0, numChars))
            {
                if (!byteToUnicodeMapping.ContainsKey((byte)b))
                {
                    byteToUnicodeMapping.Add((byte)b, (char)(numChars + index));
                    ++index;
                }
            }
            return new MapCollection<byte, char>(byteToUnicodeMapping);
        }


        /// <summary>
        /// Creates the special token mapping from the tokenizer.json added tokens, or the tokenizer_config.json added_tokens_decoder.
        /// </summary>
        /// <param name="tokenizerJson">The tokenizer.json, or null.</param>
        private MapCollection<long, string> CreateSpecialTokenMapping(TokenizerJson tokenizerJson)
        {
            var specialTokenMap = new MapCollection<long, string>();
            if (tokenizerJson is not null)
            {
                foreach (var addedToken in tokenizerJson.AddedTokens)
                    specialTokenMap.TryAdd(addedToken.Key, addedToken.Value);
                return specialTokenMap;
            }

            var tokenizerFile = Path.Combine(Configuration.Path, "tokenizer_config.json");
            using (var tokenizerReader = File.OpenRead(tokenizerFile))
            {
                var config = JsonSerializer.Deserialize<TokenizerConfigJson>(tokenizerReader);
                foreach (var addedToken in config.AddedTokens)
                    specialTokenMap.TryAdd(long.Parse(addedToken.Key), addedToken.Value.Content);
                return specialTokenMap;
            }
        }


        /// <summary>
        /// Creates the vocab mapping from the tokenizer.json, or vocab.json, the special tokens are added to it.
        /// </summary>
        /// <param name="tokenizerJson">The tokenizer.json, or null.</param>
        private MapCollection<long, string> CreateVocabMapping(TokenizerJson tokenizerJson)
        {
            Dictionary<string, long> vocab;
            if (tokenizerJson is not null)
            {
                vocab = tokenizerJson.Vocabulary;
            }
            else
            {
                using (var vocabReader = File.OpenRead(Path.Combine(Configuration.Path, "vocab.json")))
                {
                    vocab = JsonSerializer.Deserialize<Dictionary<string, long>>(vocabReader);
                }
            }

            var vocabularyMap = new MapCollection<long, string>(vocab);
            foreach (var addedToken in SpecialTokensMap)
                vocabularyMap.TryAdd(addedToken.Key, addedToken.Value);
            return vocabularyMap;
        }


        /// <summary>
        /// Creates the merges mapping from the tokenizer.json, or merges.txt, the rank is the merge order.
        /// </summary>
        /// <param name="tokenizerJson">The tokenizer.json, or null.</param>
        private Dictionary<MergeToken, int> CreateMergesMapping(TokenizerJson tokenizerJson)
        {
            var mergesMap = new Dictionary<MergeToken, int>();
            if (tokenizerJson is not null)
            {
                foreach (var (partA, partB) in tokenizerJson.Merges)
                    mergesMap.TryAdd(new MergeToken(partA, partB), mergesMap.Count);
                return mergesMap;
            }

            foreach (var line in File.ReadLines(Path.Combine(Configuration.Path, "merges.txt")))
            {
                if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
                    continue;

                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2)
                    mergesMap.TryAdd(new MergeToken(parts[0], parts[1]), mergesMap.Count);
            }
            return mergesMap;
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public virtual void Dispose()
        {
            UnicodeMap.Clear();
            VocabularyMap.Clear();
            SpecialTokensMap.Clear();
            MergesMap.Clear();
        }


        protected record TokenizerConfigJson
        {
            [JsonPropertyName("added_tokens_decoder")]
            public Dictionary<string, AddedTokenJson> AddedTokens { get; set; }
        }


        protected record AddedTokenJson
        {
            [JsonPropertyName("content")]
            public string Content { get; set; }
        }


        /// <summary>
        /// A merge pair, a struct as one is created for every adjacent pair while merging.
        /// </summary>
        /// <param name="PartA">The left part.</param>
        /// <param name="PartB">The right part.</param>
        protected readonly record struct MergeToken(string PartA, string PartB);


        [GeneratedRegex(@"'s|'t|'re|'ve|'m|'ll|'d| ?\p{L}+| ?\p{N}+| ?[^\s\p{L}\p{N}]+|\s+(?!\S)|\s+")]
        private static partial Regex DefaultPreTokenizeRegex();
    }
}

