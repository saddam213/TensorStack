// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace TensorStack.OnnxRuntime.LLM.Tokenizers
{
    public sealed class SentencePieceBPETokenizer : ITokenizer
    {
        private const char Metaspace = '▁';
        private readonly TokenizerConfig _configuration;
        private readonly Dictionary<string, long> _vocabulary;
        private readonly Dictionary<long, string> _tokens;
        private readonly Dictionary<(string, string), int> _merges;
        private readonly Dictionary<long, string> _specialTokens;
        private readonly Dictionary<string, long> _specialTokenIds;
        private readonly string[] _specialTokensByLength;
        private readonly long[] _byteTokens;
        private readonly Dictionary<long, byte> _byteValues;
        private readonly long _unknownToken;

        /// <summary>
        /// Initializes a new instance of the <see cref="SentencePieceBPETokenizer"/> class.
        /// </summary>
        /// <param name="configuration">The configuration, its path is the folder with the tokenizer.json.</param>
        /// <exception cref="FileNotFoundException">The folder has no tokenizer.json.</exception>
        /// <exception cref="NotSupportedException">The tokenizer.json is not a BPE model.</exception>
        public SentencePieceBPETokenizer(TokenizerConfig configuration)
        {
            _configuration = configuration;
            var tokenizerJson = TokenizerJson.Load(configuration.Path)
                ?? throw new FileNotFoundException("tokenizer.json not found", TokenizerJson.GetPath(configuration.Path));
            if (!string.Equals(tokenizerJson.ModelType, "BPE", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"tokenizer.json model type '{tokenizerJson.ModelType}' is not BPE");

            _vocabulary = tokenizerJson.Vocabulary;
            _tokens = new Dictionary<long, string>(_vocabulary.Count);
            foreach (var entry in _vocabulary)
                _tokens.TryAdd(entry.Value, entry.Key);

            _specialTokens = tokenizerJson.AddedTokens;
            _specialTokenIds = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var specialToken in _specialTokens)
            {
                _tokens.TryAdd(specialToken.Key, specialToken.Value);
                _specialTokenIds.TryAdd(specialToken.Value, specialToken.Key);
            }
            _specialTokensByLength = _specialTokens.Values
                .Where(x => !string.IsNullOrEmpty(x))
                .OrderByDescending(x => x.Length)
                .ToArray();

            _merges = new Dictionary<(string, string), int>(tokenizerJson.Merges.Count);
            foreach (var merge in tokenizerJson.Merges)
                _merges.TryAdd(merge, _merges.Count);

            _byteValues = new Dictionary<long, byte>(256);
            _byteTokens = new long[256];
            for (int i = 0; i < 256; i++)
            {
                _byteTokens[i] = tokenizerJson.ByteFallback && _vocabulary.TryGetValue($"<0x{i:X2}>", out var byteToken) ? byteToken : -1;
                if (_byteTokens[i] >= 0)
                    _byteValues[_byteTokens[i]] = (byte)i;
            }
            _unknownToken = tokenizerJson.UnknownToken is not null && _vocabulary.TryGetValue(tokenizerJson.UnknownToken, out var unknownToken) ? unknownToken : 0;
        }

        public long BOS => _configuration.BOS;
        public long EOS => _configuration.EOS;
        public IReadOnlyDictionary<long, string> SpecialTokens => _specialTokens;


        /// <summary>
        /// Encodes the specified text to tokens, no BOS or EOS is added.
        /// </summary>
        /// <param name="input">The input text.</param>
        public Task<TokenizerResult> EncodeAsync(ReadOnlySpan<char> input)
        {
            var tokens = new List<long>();
            var isFirstSegment = true;
            foreach (var (segment, isSpecial) in SplitSpecialTokens(input.ToString()))
            {
                if (isSpecial)
                {
                    tokens.Add(_specialTokenIds[segment]);
                    continue;
                }

                var normalized = segment.Replace(' ', Metaspace);
                if (isFirstSegment)
                    normalized = Metaspace + normalized;

                isFirstSegment = false;
                EncodeSegment(normalized, tokens);
            }

            var inputIds = tokens.ToArray();
            var mask = Enumerable.Repeat(1L, inputIds.Length).ToArray();
            return Task.FromResult(new TokenizerResult(inputIds, mask));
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
        /// Decodes the specified token, ▁ is returned as a space.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        public string Decode(long token, bool considerSpecialTokens = false)
        {
            return DecodeTokens([token], considerSpecialTokens, stripLeadingSpace: false);
        }


        /// <summary>
        /// Decodes the specified tokens to text.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        public string Decode(IEnumerable<int> tokens, bool considerSpecialTokens = false)
        {
            return Decode(tokens.Select(Convert.ToInt64), considerSpecialTokens);
        }


        /// <summary>
        /// Decodes the specified tokens to text, the leading space from the ▁ prefix is removed.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        public string Decode(IEnumerable<long> tokens, bool considerSpecialTokens = false)
        {
            return DecodeTokens(tokens, considerSpecialTokens, stripLeadingSpace: true);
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
        /// Splits the text into special tokens and the text between them, longest special token first.
        /// </summary>
        /// <param name="text">The text.</param>
        private IEnumerable<(string Segment, bool IsSpecial)> SplitSpecialTokens(string text)
        {
            var index = 0;
            var segmentStart = 0;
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
                    yield return (text[segmentStart..index], false);

                yield return (match, true);
                index += match.Length;
                segmentStart = index;
            }

            if (text.Length > segmentStart)
                yield return (text[segmentStart..], false);
        }


        /// <summary>
        /// Encodes a normalized segment with BPE, merging the lowest ranked pair first.
        /// </summary>
        /// <param name="segment">The normalized segment.</param>
        /// <param name="tokens">The tokens to add to.</param>
        private void EncodeSegment(string segment, List<long> tokens)
        {
            var symbols = new List<string>();
            foreach (var rune in segment.EnumerateRunes())
                symbols.Add(rune.ToString());

            var count = symbols.Count;
            var next = new int[count];
            var previous = new int[count];
            var alive = new bool[count];
            for (int i = 0; i < count; i++)
            {
                next[i] = i + 1 < count ? i + 1 : -1;
                previous[i] = i - 1;
                alive[i] = true;
            }

            var queue = new PriorityQueue<(int Left, int Right), (int Rank, int Position)>();
            void Enqueue(int left)
            {
                var right = left >= 0 ? next[left] : -1;
                if (right >= 0 && _merges.TryGetValue((symbols[left], symbols[right]), out var rank))
                    queue.Enqueue((left, right), (rank, left));
            }

            for (int i = 0; i < count; i++)
                Enqueue(i);

            while (queue.TryDequeue(out var pair, out var priority))
            {
                var (left, right) = pair;
                if (!alive[left] || !alive[right] || next[left] != right)
                    continue;
                if (!_merges.TryGetValue((symbols[left], symbols[right]), out var rank) || rank != priority.Rank)
                    continue;

                symbols[left] += symbols[right];
                alive[right] = false;
                next[left] = next[right];
                if (next[right] >= 0)
                    previous[next[right]] = left;

                Enqueue(previous[left]);
                Enqueue(left);
            }

            for (int i = 0; i < count; i++)
            {
                if (!alive[i])
                    continue;

                if (_vocabulary.TryGetValue(symbols[i], out var tokenId))
                {
                    tokens.Add(tokenId);
                    continue;
                }

                foreach (var b in Encoding.UTF8.GetBytes(symbols[i]))
                    tokens.Add(_byteTokens[b] >= 0 ? _byteTokens[b] : _unknownToken);
            }
        }


        /// <summary>
        /// Decodes the tokens, &lt;0xXX&gt; byte tokens are joined into UTF-8 text and ▁ becomes a space.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="considerSpecialTokens">if set to <c>true</c> special tokens are decoded.</param>
        /// <param name="stripLeadingSpace">if set to <c>true</c> one leading space is removed.</param>
        private string DecodeTokens(IEnumerable<long> tokens, bool considerSpecialTokens, bool stripLeadingSpace)
        {
            var text = new StringBuilder();
            var bytes = new List<byte>();
            foreach (var token in tokens)
            {
                if (_byteValues.TryGetValue(token, out var byteValue))
                {
                    bytes.Add(byteValue);
                    continue;
                }

                FlushBytes(text, bytes);
                if (_specialTokens.TryGetValue(token, out var specialToken))
                {
                    if (considerSpecialTokens)
                        text.Append(specialToken);
                    continue;
                }

                if (_tokens.TryGetValue(token, out var value))
                    text.Append(value.Replace(Metaspace, ' '));
            }
            FlushBytes(text, bytes);

            if (stripLeadingSpace && text.Length > 0 && text[0] == ' ')
                text.Remove(0, 1);
            return text.ToString();
        }


        /// <summary>
        /// Appends the pending byte tokens as UTF-8 text.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="bytes">The pending bytes, cleared.</param>
        private static void FlushBytes(StringBuilder text, List<byte> bytes)
        {
            if (bytes.Count == 0)
                return;

            text.Append(Encoding.UTF8.GetString(bytes.ToArray()));
            bytes.Clear();
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            _tokens.Clear();
            _merges.Clear();
        }
    }
}
