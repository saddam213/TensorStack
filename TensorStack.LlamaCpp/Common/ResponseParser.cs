using System.Collections.Generic;
using TensorStack.LlamaCpp.Native;

namespace TensorStack.LlamaCpp.Common
{
    /// <summary>
    /// Reads the generated text of a model that marks its reasoning and tool calls with tokens of its own, and writes them in the form every model is returned in: the think tags around the reasoning and the tool call tags around the text of each tool call. A parser is created for each generation.
    /// </summary>
    internal abstract class ResponseParser
    {
        private ResponseBlock _block;

        /// <summary>
        /// Gets the tokens the parser reads, a generated token in this list is passed to <see cref="OnMarker"/> and is not written as text.
        /// </summary>
        public abstract IReadOnlyList<string> Markers { get; }

        /// <summary>
        /// Gets the block the model is writing.
        /// </summary>
        protected ResponseBlock Block => _block;


        /// <summary>
        /// Reads a generated marker token.
        /// </summary>
        /// <param name="marker">The marker.</param>
        /// <returns>The text to output, empty when the marker has no text.</returns>
        public abstract string OnMarker(string marker);


        /// <summary>
        /// Reads generated text.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The text to output, empty when the text is not part of the response.</returns>
        public abstract string OnText(string text);


        /// <summary>
        /// Closes the reasoning or the tool call that is still open when the generation ends. A tool call the model did not finish, cut off by the length limit, stays open so it is not taken for a complete call.
        /// </summary>
        /// <param name="isStopped">if set to <c>true</c> the model ended the generation itself.</param>
        /// <returns>The text to output, empty when nothing is open.</returns>
        public string Complete(bool isStopped)
        {
            return isStopped || _block != ResponseBlock.ToolCall ? Close() : string.Empty;
        }


        /// <summary>
        /// Opens a block, the block that is open is closed first.
        /// </summary>
        /// <param name="block">The block.</param>
        /// <returns>The text to output: the closing tag of the previous block and the opening tag of the new one.</returns>
        protected string Open(ResponseBlock block)
        {
            var text = Close();
            _block = block;
            return block switch
            {
                ResponseBlock.Reasoning => text + LlamaVocabulary.ThinkStart,
                ResponseBlock.ToolCall => text + LlamaVocabulary.ToolCallStart,
                _ => text
            };
        }


        /// <summary>
        /// Closes the block that is open.
        /// </summary>
        /// <returns>The text to output: the closing tag of the block, empty when it has none.</returns>
        protected string Close()
        {
            var block = _block;
            _block = ResponseBlock.None;
            return block switch
            {
                ResponseBlock.Reasoning => LlamaVocabulary.ThinkEnd,
                ResponseBlock.ToolCall => LlamaVocabulary.ToolCallEnd,
                _ => string.Empty
            };
        }
    }


    /// <summary>
    /// The block of a response a model is writing.
    /// </summary>
    internal enum ResponseBlock
    {
        None = 0,
        Reasoning = 1,
        Content = 2,
        ToolCall = 3
    }
}
