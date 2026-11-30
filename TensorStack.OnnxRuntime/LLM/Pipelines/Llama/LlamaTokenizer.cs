// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TensorStack.OnnxRuntime.LLM.Tokenizers;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Llama
{
    /// <summary>
    /// Llama 3 byte-level BPE tokenizer, read from tokenizer.json (or vocab.json, merges.txt and tokenizer_config.json).
    /// </summary>
    public sealed partial class LlamaTokenizer : BPETokenizer
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="LlamaTokenizer"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public LlamaTokenizer(TokenizerConfig configuration)
            : base(configuration) { }


        /// <summary>
        /// Gets a special token id by its content, e.g. &lt;|eot_id|&gt;.
        /// </summary>
        /// <param name="content">The token content.</param>
        /// <param name="defaultId">The id returned when the token is not found.</param>
        public long GetSpecialToken(string content, long defaultId)
        {
            return SpecialTokensMap.TryGetValue(content, out long tokenId) ? tokenId : defaultId;
        }


        /// <summary>
        /// Encodes the text, BOS is added unless the text already starts with it and no EOS is appended.
        /// </summary>
        /// <param name="input">The input.</param>
        protected override TokenizerResult EncodeString(ReadOnlySpan<char> input)
        {
            var tokens = new List<long>();
            foreach (var preToken in PreTokenize(input))
            {
                // Whole word in the vocabulary (and special tokens) skip the merges, as Llama 3 sets ignore_merges
                if (VocabularyMap.TryGetValue(preToken, out long tokenId))
                {
                    tokens.Add(tokenId);
                    continue;
                }

                tokens.AddRange(ApplyMerges(preToken).Select(TokenToId));
            }

            // BOS
            if (tokens.Count == 0 || tokens[0] != BOS)
                tokens.Insert(0, BOS);

            // Result
            if (tokens.Count > Configuration.MaxLength)
                tokens.RemoveRange(1, tokens.Count - Configuration.MaxLength);

            var inputIds = tokens.ToArray();
            var mask = Enumerable.Repeat(1L, inputIds.Length).ToArray();
            return new TokenizerResult(inputIds, mask);
        }


        /// <summary>
        /// Pre-tokenize, special tokens are kept whole.
        /// </summary>
        /// <param name="input">The input.</param>
        protected override string[] PreTokenize(ReadOnlySpan<char> input)
        {
            return PreTokenizeWithSpecialTokens(input);
        }


        /// <summary>
        /// Creates the Llama 3 pre-tokenize regex.
        /// </summary>
        protected override Regex CreatePreTokenizeRegex()
        {
            return Llama3PreTokenizeRegex();
        }


        [GeneratedRegex(@"(?i:'s|'t|'re|'ve|'m|'ll|'d)|[^\r\n\p{L}\p{N}]?\p{L}+|\p{N}{1,3}| ?[^\s\p{L}\p{N}]+[\r\n]*|\s*[\r\n]+|\s+(?!\S)|\s+")]
        private static partial Regex Llama3PreTokenizeRegex();
    }
}
