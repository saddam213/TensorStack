using System;
using System.Text;

namespace TensorStack.LLM.Common
{
    /// <summary>
    /// Holds back the text of a tool call while it is generated and writes it in the normalized form once it is complete.
    /// </summary>
    public static class ToolCallNormalizer
    {
        /// <summary>
        /// Holds back the text of a tool call until it is complete, then returns it converted by the formatter.
        /// </summary>
        /// <param name="formatter">The prompt formatter.</param>
        /// <param name="text">The generated text.</param>
        /// <param name="toolCall">The text of the tool call being generated, null outside a tool call.</param>
        /// <returns>The text to output, empty while a tool call is held back.</returns>
        public static string Normalize(PromptFormatter formatter, string text, ref StringBuilder toolCall)
        {
            if (toolCall == null && !text.Contains(TokenVocabulary.ToolCallStart, StringComparison.Ordinal))
                return text;

            var output = new StringBuilder();
            var index = 0;
            while (index < text.Length)
            {
                if (toolCall == null)
                {
                    var start = text.IndexOf(TokenVocabulary.ToolCallStart, index, StringComparison.Ordinal);
                    if (start < 0)
                    {
                        output.Append(text, index, text.Length - index);
                        break;
                    }

                    start += TokenVocabulary.ToolCallStart.Length;
                    output.Append(text, index, start - index);
                    toolCall = new StringBuilder();
                    index = start;
                    continue;
                }

                var end = text.IndexOf(TokenVocabulary.ToolCallEnd, index, StringComparison.Ordinal);
                var restart = GetRestart(text, index);
                if (restart >= 0 && (end < 0 || restart < end))
                {
                    output.Append(toolCall).Append(text, index, restart - index);
                    toolCall = null;
                    index = restart;
                    continue;
                }

                if (end < 0)
                {
                    toolCall.Append(text, index, text.Length - index);
                    break;
                }

                toolCall.Append(text, index, end - index);
                output.Append(formatter.NormalizeToolCall(toolCall.ToString())).Append(TokenVocabulary.ToolCallEnd);
                toolCall = null;
                index = end + TokenVocabulary.ToolCallEnd.Length;
            }
            return output.ToString();
        }


        /// <summary>
        /// Gets the index of the text that ends an unclosed tool call, -1 when there is none.
        /// </summary>
        /// <param name="text">The generated text.</param>
        /// <param name="index">The index to search from.</param>
        /// <returns>The index, -1 when the text has neither.</returns>
        private static int GetRestart(string text, int index)
        {
            var thinkEnd = text.IndexOf(TokenVocabulary.ThinkEnd, index, StringComparison.Ordinal);
            var start = text.IndexOf(TokenVocabulary.ToolCallStart, index, StringComparison.Ordinal);
            if (thinkEnd < 0 || start < 0)
                return Math.Max(thinkEnd, start);

            return Math.Min(thinkEnd, start);
        }
    }
}
