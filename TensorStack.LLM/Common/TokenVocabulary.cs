using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TensorStack.LLM.Common
{
    /// <summary>
    /// The vocabulary of a model as a prompt formatter needs it: stop tokens, control tokens that are kept out of content and output,
    /// and a decoder that writes thinking and tool calls with the same tags for every model. A backend supplies the tokenizer.
    /// </summary>
    public abstract class TokenVocabulary
    {
        public const string ThinkStart = "<think>\n";
        public const string ThinkEnd = "\n</think>\n";
        public const string ToolCallStart = "\n<tool_call>\n";
        public const string ToolCallEnd = "\n</tool_call>\n";
        private static readonly char[] _sanitizeTrim = ['[', ']', '<', '>', '|'];
        private static readonly TokenReplacement[] _replacements =
        [
            new TokenReplacement("<|tool_call>", ToolCallStart), new TokenReplacement("<tool_call>", ToolCallStart),
            new TokenReplacement("<tool_call|>", ToolCallEnd), new TokenReplacement("</tool_call>", ToolCallEnd),
            new TokenReplacement("<think>", ThinkStart), new TokenReplacement("<|channel>", ThinkStart),
            new TokenReplacement("</think>", ThinkEnd), new TokenReplacement("<channel|>", ThinkEnd),
            new TokenReplacement("<|\"|>", "<|\"|>")
        ];

        private readonly HashSet<int> _controlTokens = [];
        private readonly HashSet<int> _stopTokens = [];
        private readonly Dictionary<int, string> _tokenReplacements = [];
        private readonly Dictionary<int, string> _markerTokens = [];
        private readonly HashSet<string> _sanitizeTokens = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<char> _sanitizeStarts = [];
        private PromptFormatter _formatter;
        private int[] _sanitizeLengths = [];
        private char[] _sanitizeStartChars = [];

        /// <summary>
        /// Gets the number of tokens in the vocabulary.
        /// </summary>
        public abstract int TokenCount { get; }


        /// <summary>
        /// Tokenizes the text.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="isAddSpecial">if set to <c>true</c> the begin token is added when the model requires it.</param>
        /// <param name="isParseSpecial">if set to <c>true</c> special tokens in the text are parsed as tokens.</param>
        public abstract int[] Tokenize(string text, bool isAddSpecial, bool isParseSpecial);


        /// <summary>
        /// Gets the control tokens of the vocabulary with their text, they are removed from the output and from message content.
        /// </summary>
        protected abstract IEnumerable<KeyValuePair<int, string>> GetControlTokens();


        /// <summary>
        /// Gets the UTF8 bytes of a token.
        /// </summary>
        /// <param name="token">The token.</param>
        /// <param name="buffer">The buffer, replaced by a larger one when the token does not fit.</param>
        /// <returns>The number of bytes written.</returns>
        protected abstract int GetTokenBytes(int token, ref byte[] buffer);


        /// <summary>
        /// Determines whether the model itself marks the token as the end of the generation.
        /// </summary>
        /// <param name="token">The token.</param>
        protected abstract bool IsEndToken(int token);


        /// <summary>
        /// Reads the vocabulary for a prompt formatter, the backend calls this once its tokenizer is ready.
        /// </summary>
        /// <param name="formatter">The prompt formatter.</param>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio, null when the backend has none.</param>
        protected void Initialize(PromptFormatter formatter, string mediaMarker)
        {
            _formatter = formatter;

            // Control tokens, they are removed from the output and from message content
            foreach (var controlToken in GetControlTokens())
            {
                _controlTokens.Add(controlToken.Key);
                AddSanitizeToken(controlToken.Value);
            }

            foreach (var reservedToken in formatter.ReservedTokens)
            {
                AddSanitizeToken(reservedToken);
            }
            AddSanitizeToken(mediaMarker);
            _sanitizeLengths = [.. _sanitizeTokens.Select(x => x.Length).Distinct().OrderByDescending(x => x)];
            _sanitizeStartChars = [.. _sanitizeStarts];

            // Stop tokens
            foreach (var stopToken in formatter.StopTokens)
            {
                if (TryGetToken(stopToken, out var token))
                    _stopTokens.Add(token);
            }

            // Output replacements, thinking and tool call tokens are normalized to the same tags for every model
            foreach (var replacement in _replacements)
            {
                if (TryGetToken(replacement.Token, out var token))
                    _tokenReplacements[token] = replacement.Replacement;
            }

            var parser = formatter.CreateResponseParser();
            if (parser != null)
            {
                foreach (var marker in parser.Markers)
                {
                    if (TryGetToken(marker, out var token))
                        _markerTokens[token] = marker;
                }
            }
        }


        /// <summary>
        /// Determines whether the token ends the generation.
        /// </summary>
        /// <param name="token">The token.</param>
        public bool IsStopToken(int token)
        {
            return _stopTokens.Contains(token) || IsEndToken(token);
        }


        /// <summary>
        /// Creates a decoder that converts generated tokens to normalized text.
        /// </summary>
        public TokenDecoder CreateDecoder()
        {
            return new TokenDecoder(this, _formatter.CreateResponseParser());
        }


        /// <summary>
        /// Removes special tokens from message content so content can not alter the prompt structure.
        /// </summary>
        /// <param name="content">The content.</param>
        public string Sanitize(string content)
        {
            if (string.IsNullOrEmpty(content) || content.IndexOfAny(_sanitizeStartChars) < 0)
                return content;

            var builder = new StringBuilder(content.Length);
            var index = 0;
            while (index < content.Length)
            {
                var match = _sanitizeStarts.Contains(content[index]) ? FindSanitizeToken(content, index) : null;
                if (match == null)
                {
                    builder.Append(content[index++]);
                    continue;
                }

                builder.Append(match.Trim(_sanitizeTrim));
                index += match.Length;
            }
            return builder.ToString();
        }


        /// <summary>
        /// Gets the messages of a request with special tokens removed from their content, a prompt without a conversation is one user message.
        /// </summary>
        /// <param name="options">The options.</param>
        public List<ConversationMessage> SanitizeMessages(GenerateTextOptions options)
        {
            var messages = options.Conversation;
            if (messages == null || messages.Count == 0)
                messages = [new ConversationMessage(ConversationRole.User, options.Prompt ?? string.Empty)];

            return [.. messages.Select(x => x with { Content = Sanitize(x.Content) })];
        }


        /// <summary>
        /// Finds the longest special token that starts at the index.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="index">The index.</param>
        private string FindSanitizeToken(string content, int index)
        {
            var lookup = _sanitizeTokens.GetAlternateLookup<ReadOnlySpan<char>>();
            foreach (var length in _sanitizeLengths)
            {
                if (index + length > content.Length)
                    continue;

                if (lookup.TryGetValue(content.AsSpan(index, length), out var token))
                    return token;
            }
            return null;
        }


        /// <summary>
        /// Adds a token that is removed from message content.
        /// </summary>
        /// <param name="token">The token.</param>
        private void AddSanitizeToken(string token)
        {
            // Only delimited tokens can be stripped, plain word tokens are left as text
            if (string.IsNullOrEmpty(token) || token.Trim(_sanitizeTrim).Length == token.Length)
                return;

            _sanitizeTokens.Add(token);
            _sanitizeStarts.Add(token[0]);
        }


        /// <summary>
        /// Gets the token of a text that is a single token in the vocabulary.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="token">The token.</param>
        private bool TryGetToken(string text, out int token)
        {
            var tokens = Tokenize(text, false, true);
            token = tokens.Length == 1 ? tokens[0] : -1;
            return tokens.Length == 1;
        }


        /// <summary>
        /// Converts generated tokens to text, incomplete characters are held until they are complete.
        /// </summary>
        public sealed class TokenDecoder
        {
            private readonly TokenVocabulary _vocabulary;
            private readonly ResponseParser _parser;
            private readonly Decoder _decoder = Encoding.UTF8.GetDecoder();
            private byte[] _byteBuffer = new byte[256];
            private char[] _charBuffer = new char[256];

            /// <summary>
            /// Initializes a new instance of the <see cref="TokenDecoder"/> class.
            /// </summary>
            /// <param name="vocabulary">The vocabulary.</param>
            /// <param name="parser">The response parser of the generation, null when the model has none.</param>
            internal TokenDecoder(TokenVocabulary vocabulary, ResponseParser parser)
            {
                _vocabulary = vocabulary;
                _parser = parser;
            }


            /// <summary>
            /// Decodes the token to normalized text.
            /// </summary>
            /// <param name="token">The token.</param>
            /// <returns>The text, empty when the token has no visible text yet.</returns>
            public string Decode(int token)
            {
                if (_parser == null)
                    return _vocabulary._tokenReplacements.TryGetValue(token, out var replacement) ? replacement : DecodeText(token);

                if (_vocabulary._markerTokens.TryGetValue(token, out var marker))
                    return _parser.OnMarker(marker);

                var text = DecodeText(token);
                return text.Length == 0 ? string.Empty : _parser.OnText(text);
            }


            /// <summary>
            /// Closes the reasoning or the tool call the response parser still has open when the generation ends.
            /// </summary>
            /// <param name="isStopped">if set to <c>true</c> the model ended the generation itself.</param>
            /// <returns>The text, empty without a response parser or when nothing is open.</returns>
            public string Complete(bool isStopped)
            {
                return _parser == null ? string.Empty : _parser.Complete(isStopped);
            }


            /// <summary>
            /// Decodes the text of a token, control tokens have no text.
            /// </summary>
            /// <param name="token">The token.</param>
            /// <returns>The text, empty when the token has no visible text yet.</returns>
            private string DecodeText(int token)
            {
                if (_vocabulary._controlTokens.Contains(token))
                    return string.Empty;

                var byteCount = _vocabulary.GetTokenBytes(token, ref _byteBuffer);
                if (byteCount == 0)
                    return string.Empty;

                var charCount = _decoder.GetCharCount(_byteBuffer, 0, byteCount, false);
                if (charCount > _charBuffer.Length)
                    _charBuffer = new char[charCount];

                charCount = _decoder.GetChars(_byteBuffer, 0, byteCount, _charBuffer, 0, false);
                return charCount == 0 ? string.Empty : new string(_charBuffer, 0, charCount);
            }
        }


        /// <summary>
        /// A token and the text it is written as.
        /// </summary>
        /// <param name="Token">The token text.</param>
        /// <param name="Replacement">The text that replaces it.</param>
        private sealed record TokenReplacement(string Token, string Replacement);
    }
}
