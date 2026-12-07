using System.Collections.Generic;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Models
{
    /// <summary>
    /// Prompt formatter for IBM Granite 4.2, the prompt is rendered by the granite-4.2 chat template (ChatML with a system turn that is always written, the tool functions as JSON lines, XML tool calls, generation starts inside the think block).
    /// </summary>
    internal sealed class Granite42Formatter : PromptFormatter
    {
        private const string ResponseThinkStart = "<think>\n";
        private static readonly string[] _stopTokens = ["<|im_end|>", "</s>"];
        private static readonly string[] _reservedTokens = ["<|im_start|>", "<|im_end|>", "<s>", "</s>"];

        /// <summary>
        /// Initializes a new instance of the <see cref="Granite42Formatter"/> class.
        /// </summary>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public Granite42Formatter(string mediaMarker)
            : base(PromptTemplate.Granite42, mediaMarker)
        {
        }

        /// <summary>
        /// Gets the tokens that end the generation in addition to the end tokens the model declares.
        /// </summary>
        public override IReadOnlyList<string> StopTokens => _stopTokens;

        /// <summary>
        /// Gets the tokens of the prompt format, these are removed from message content so content can not alter the prompt structure.
        /// </summary>
        public override IReadOnlyList<string> ReservedTokens => _reservedTokens;


        /// <summary>
        /// Converts a generated tool call to a JSON object with name and arguments.
        /// </summary>
        /// <param name="toolCall">The text of the tool call as the model wrote it.</param>
        public override string NormalizeToolCall(string toolCall)
        {
            return NormalizeFunctionToolCall(toolCall);
        }


        /// <summary>
        /// Formats the conversation, the prompt ends inside the think block so the response is prefixed with the opening think tag when thinking is enabled.
        /// Granite is a text model and its template reads message content as text only, the media of a message is written as media markers in the text.
        /// </summary>
        /// <param name="messages">The messages.</param>
        /// <param name="tools">The tools, each an OpenAI style function JSON schema.</param>
        /// <param name="isThinkingEnabled">if set to <c>true</c> the model should think before it answers.</param>
        public override PromptResult Format(IReadOnlyList<ConversationMessage> messages, IReadOnlyList<string> tools, bool isThinkingEnabled)
        {
            var media = new List<PromptMedia>();
            var items = new List<JinjaValue>();
            var toolCalls = new PromptToolCalls();
            foreach (var message in messages)
            {
                var content = message.Content ?? string.Empty;
                switch (message.Role)
                {
                    case ConversationRole.System:
                        items.Add(CreateMessage("system", JinjaValue.FromString(content)));
                        break;
                    case ConversationRole.User:
                        items.Add(CreateMessage("user", CreateContent(message, content, media, false, false)));
                        break;
                    case ConversationRole.Assistant:
                        items.Add(CreateAssistantMessage(message, toolCalls));
                        break;
                    case ConversationRole.Tool:
                        items.Add(toolCalls.CreateResult(content));
                        break;
                }
            }

            var context = CreateContext(items, CreateTools(tools, false));
            context["enable_thinking"] = JinjaValue.FromBoolean(isThinkingEnabled);
            return new PromptResult(Render(context), media, isThinkingEnabled ? ResponseThinkStart : string.Empty);
        }
    }
}
