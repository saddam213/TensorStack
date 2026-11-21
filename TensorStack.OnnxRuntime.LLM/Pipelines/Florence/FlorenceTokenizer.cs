// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Linq;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.OnnxRuntime.LLM.Tokenizers;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Florence
{
    public sealed class FlorenceTokenizer : BPETokenizer
    {
        private readonly MapCollection<long, int> _coordinateMap;

        /// <summary>
        /// Initializes a new instance of the <see cref="FlorenceTokenizer"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public FlorenceTokenizer(TokenizerConfig configuration)
            : base(configuration)
        {
            _coordinateMap = CreateCoordinateMapping();
        }


        /// <summary>
        /// Encodes the specified text to tokens.
        /// </summary>
        /// <param name="text">The text.</param>
        public override Task<TokenizerResult> EncodeAsync(ReadOnlySpan<char> text)
        {
            return EncodeAsync(text, default);
        }


        /// <summary>
        /// Encodes the specified text to tokens, with the coordinates appended as &lt;loc_N&gt; tokens.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="coordinates">The coordinates (0-999), or null.</param>
        public Task<TokenizerResult> EncodeAsync(ReadOnlySpan<char> text, int[] coordinates)
        {
            return Task.FromResult(EncodeString(text, coordinates));
        }


        /// <summary>
        /// Tries to get the coordinate (0-999) of a &lt;loc_N&gt; token.
        /// </summary>
        /// <param name="tokenId">The token identifier.</param>
        /// <param name="coordinate">The coordinate.</param>
        /// <returns><c>true</c> if the token is a location token, <c>false</c> otherwise.</returns>
        public bool TryGetCoordinate(long tokenId, out int coordinate)
        {
            return _coordinateMap.TryGetValue(tokenId, out coordinate);
        }


        /// <summary>
        /// Pre-tokenize with the GPT-2 (BART) regex, special tokens such as &lt;loc_123&gt; are kept whole.
        /// </summary>
        /// <param name="input">The input.</param>
        protected override string[] PreTokenize(ReadOnlySpan<char> input)
        {
            return PreTokenizeWithSpecialTokens(input);
        }


        /// <summary>
        /// Encodes the string, &lt;s&gt; text [coordinates] &lt;/s&gt;.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <param name="coordinates">The coordinates.</param>
        private TokenizerResult EncodeString(ReadOnlySpan<char> input, int[] coordinates)
        {
            var tokenized = StringToTokens(input);
            if (!coordinates.IsNullOrEmpty())
            {
                var coordinateTokens = ParseCoordinateTokens(coordinates);
                if (coordinateTokens.Length > 0)
                    tokenized = [.. tokenized[..^1], .. coordinateTokens, EOS];
            }

            // Truncate, keeping the EOS
            if (tokenized.Length > Configuration.MaxLength)
                tokenized = [.. tokenized[..(Configuration.MaxLength - 1)], EOS];

            var inputMask = Enumerable.Repeat(1L, tokenized.Length).ToArray();
            return new TokenizerResult(tokenized, inputMask);
        }


        /// <summary>
        /// Parses the coordinate of a &lt;loc_N&gt; token.
        /// </summary>
        /// <param name="input">The token content.</param>
        /// <exception cref="FormatException">The token is not a location token.</exception>
        private static int ParseCoordinate(string input)
        {
            if (!int.TryParse(input.Replace("<loc_", "").Replace(">", ""), out int position))
                throw new FormatException($"Failed to parse {input} token");

            return position;
        }


        /// <summary>
        /// Parses the coordinate tokens.
        /// </summary>
        /// <param name="coordinates">The coordinates.</param>
        /// <returns>The location token ids, empty if any coordinate is out of range.</returns>
        private long[] ParseCoordinateTokens(int[] coordinates)
        {
            var coordinateTokens = new long[coordinates.Length];
            for (int i = 0; i < coordinates.Length; i++)
            {
                int coordinate = coordinates[i];
                if (!_coordinateMap.TryGetValue(coordinate, out long tokenId))
                    return [];

                coordinateTokens[i] = tokenId;
            }
            return coordinateTokens;
        }


        /// <summary>
        /// Creates the coordinate mapping.
        /// </summary>
        private MapCollection<long, int> CreateCoordinateMapping()
        {
            var coordinateMap = new MapCollection<long, int>();
            foreach (var token in SpecialTokensMap)
            {
                if (token.Value.StartsWith("<loc_"))
                    coordinateMap.Add(token.Key, ParseCoordinate(token.Value));
            }
            return coordinateMap;
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public override void Dispose()
        {
            _coordinateMap.Clear();
            base.Dispose();
        }
    }
}