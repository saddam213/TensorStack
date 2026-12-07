using System.Collections.Generic;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Models
{
    /// <summary>
    /// Prompt formatter for Liquid LFM3, the prompt is rendered by the LFM3 chat template (ChatML that starts with the begin token, the tool functions as JSON lines in the system turn, tool role turns, XML tool calls, generation starts inside the think block).
    /// </summary>
    internal sealed class Lfm3Formatter : PromptFormatter
    {
        private const string BeginToken = "<|startoftext|>";
        private const string ImagePlaceholder = "<|vision_start|><|image|><|vision_end|>";
        private const string ResponseThinkStart = "<think>\n";
        private static readonly string[] _stopTokens = ["<|im_end|>", "<|endoftext|>"];
        private static readonly string[] _reservedTokens = [BeginToken, "<|im_start|>", "<|im_end|>", "<|endoftext|>", "<|vision_start|>", "<|vision_end|>", "<|image|>", "<|video|>", "<|pad|>"];

        /// <summary>
        /// Initializes a new instance of the <see cref="Lfm3Formatter"/> class.
        /// </summary>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public Lfm3Formatter(string mediaMarker)
            : base(PromptTemplate.LFM3, mediaMarker)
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
        /// Formats the conversation. The begin token is passed to the template as the tokenizer of the model does not add it, and the prompt ends inside the think block so the response is prefixed with the opening think tag when thinking is enabled.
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
                        items.Add(CreateMessage("user", CreateContent(message, content, media, true, false)));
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
            context["bos_token"] = JinjaValue.FromString(BeginToken);
            var prompt = Render(context, ImagePlaceholder);
            return new PromptResult(prompt, media, isThinkingEnabled ? ResponseThinkStart : string.Empty);
        }
    }
}
