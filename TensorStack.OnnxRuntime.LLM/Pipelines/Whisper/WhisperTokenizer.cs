// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Linq;
using TensorStack.OnnxRuntime.LLM.Tokenizers;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Whisper
{
    public sealed class WhisperTokenizer : BPETokenizer
    {
        private readonly int[] _suppressTokens = [1, 2, 7, 8, 9, 10, 14, 25, 26, 27, 28, 29, 31, 58, 59, 60, 61, 62, 63, 90, 91, 92, 93, 359, 503, 522, 542, 873, 893, 902, 918, 922, 931, 1350, 1853, 1982, 2460, 2627, 3246, 3253, 3268, 3536, 3846, 3961, 4183, 4667, 6585, 6647, 7273, 9061, 9383, 10428, 10929, 11938, 12033, 12331, 12562, 13793, 14157, 14635, 15265, 15618, 16553, 16604, 18362, 18956, 20075, 21675, 22520, 26130, 26161, 26435, 28279, 29464, 31650, 32302, 32470, 36865, 42863, 47425, 49870, 50254];
        private readonly Dictionary<string, long> _specialTokenIds;

        /// <summary>
        /// Initializes a new instance of the <see cref="WhisperTokenizer"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public WhisperTokenizer(TokenizerConfig configuration)
            : base(configuration)
        {
            _specialTokenIds = SpecialTokensMap
                .GroupBy(x => x.Value)
                .ToDictionary(x => x.Key, x => x.Min(t => t.Key));

            StartOfTranscriptToken = GetSpecialToken("<|startoftranscript|>", configuration.BOS);
            NoTimestampsToken = GetSpecialToken("<|notimestamps|>", 50363);
        }

        public long StartOfTranscriptToken { get; }
        public long NoTimestampsToken { get; }
        public int[] SuppressTokens => _suppressTokens;
        public long[] BeginSuppressTokens => [220, EOS];


        /// <summary>
        /// Gets the language token, e.g. &lt;|en|&gt;.
        /// </summary>
        /// <param name="language">The language.</param>
        public long GetLanguageToken(LanguageType language)
        {
            return GetSpecialToken($"<|{language.ToString().ToLowerInvariant()}|>", (long)language);
        }


        /// <summary>
        /// Gets the task token, e.g. &lt;|transcribe|&gt;.
        /// </summary>
        /// <param name="task">The task.</param>
        public long GetTaskToken(TaskType task)
        {
            return GetSpecialToken($"<|{task.ToString().ToLowerInvariant()}|>", (long)task);
        }


        /// <summary>
        /// Gets a special token id by its content.
        /// </summary>
        /// <param name="content">The token content.</param>
        /// <param name="defaultId">The default id.</param>
        private long GetSpecialToken(string content, long defaultId)
        {
            return _specialTokenIds.TryGetValue(content, out var tokenId) ? tokenId : defaultId;
        }


        /// <summary>
        /// Pre-tokenize, special tokens are kept whole and the text between them goes through the BPE regex.
        /// </summary>
        /// <param name="input">The input.</param>
        /// <returns>System.String[].</returns>
        protected override string[] PreTokenize(ReadOnlySpan<char> input)
        {
            return PreTokenizeWithSpecialTokens(input);
        }
    }
}
