using System;
using System.Diagnostics;
using System.Text;
using TensorStack.Common;

namespace TensorStack.LLM.Common
{
    /// <summary>
    /// Writes the response of a generation from its tokens: decodes each token to normalized text, holds a tool call back until
    /// it is complete, reports the text and builds the result. A backend samples and evaluates the tokens.
    /// </summary>
    public sealed class ResponseWriter
    {
        private readonly PromptFormatter _formatter;
        private readonly TokenVocabulary.TokenDecoder _decoder;
        private readonly Action<string, int, float> _tokenCallback;
        private readonly StringBuilder _result = new StringBuilder();
        private readonly int _promptTokens;
        private StringBuilder _toolCall;
        private string _responsePrefix;
        private long _timestamp;
        private int _tokenCount;
        private int _reportedCount;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResponseWriter"/> class.
        /// </summary>
        /// <param name="formatter">The prompt formatter.</param>
        /// <param name="decoder">The token decoder.</param>
        /// <param name="responsePrefix">The text the prompt already opened the response with.</param>
        /// <param name="promptTokens">The number of tokens of the prompt.</param>
        /// <param name="timestamp">The timestamp the generation started at, the time to the first text includes the prompt.</param>
        /// <param name="tokenCallback">The callback that receives the generated text, the token count and the milliseconds per token.</param>
        public ResponseWriter(PromptFormatter formatter, TokenVocabulary.TokenDecoder decoder, string responsePrefix, int promptTokens, long timestamp, Action<string, int, float> tokenCallback)
        {
            _formatter = formatter;
            _decoder = decoder;
            _responsePrefix = responsePrefix ?? string.Empty;
            _promptTokens = promptTokens;
            _timestamp = timestamp;
            _tokenCallback = tokenCallback;
        }

        /// <summary>
        /// Gets the number of tokens written.
        /// </summary>
        public int TokenCount => _tokenCount;


        /// <summary>
        /// Writes a generated token.
        /// </summary>
        /// <param name="token">The token.</param>
        public void Write(int token)
        {
            _tokenCount++;
            var text = _decoder.Decode(token);
            text = ToolCallNormalizer.Normalize(_formatter, text, ref _toolCall);
            if (text.Length == 0 && _toolCall == null)
                return;

            text = _responsePrefix + text;
            _responsePrefix = string.Empty;
            _result.Append(text);
            var elapsed = (float)Stopwatch.GetElapsedTime(_timestamp).TotalMilliseconds;
            _tokenCallback?.Invoke(text, _promptTokens + _tokenCount, _reportedCount == 0 ? elapsed : elapsed / (_tokenCount - _reportedCount));
            _reportedCount = _tokenCount;
            _timestamp = Stopwatch.GetTimestamp();
        }


        /// <summary>
        /// Completes the response, the reasoning or the tool call that is still open is closed.
        /// </summary>
        /// <param name="isStopped">if set to <c>true</c> the model ended the generation itself.</param>
        /// <returns>The response with the token count of the prompt and the response.</returns>
        public TextInput Complete(bool isStopped)
        {
            var completion = ToolCallNormalizer.Normalize(_formatter, _decoder.Complete(isStopped), ref _toolCall);
            if (completion.Length > 0)
            {
                completion = _responsePrefix + completion;
                _result.Append(completion);
                _tokenCallback?.Invoke(completion, _promptTokens + _tokenCount, 0);
            }

            if (_toolCall != null && _toolCall.Length > 0)
            {
                _result.Append(_toolCall);
                _tokenCallback?.Invoke(_toolCall.ToString(), _promptTokens + _tokenCount, 0);
            }

            return new TextInput(_result.ToString()) { TokenCount = _promptTokens + _tokenCount };
        }
    }
}
