using System.Collections.Generic;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Models
{
    /// <summary>
    /// Prompt formatter for the Qwen 3.x family (ChatML), the prompt is rendered by the chat template of the version: Qwen 3.0, 3.5, 3.6 or 3.8.
    /// </summary>
    internal sealed class Qwen3Formatter : PromptFormatter
    {
        private const string ImagePlaceholder = "<|vision_start|><|image_pad|><|vision_end|>";
        private static readonly string[] _stopTokens = ["<|im_end|>", "<|endoftext|>"];
        private static readonly string[] _reservedTokens = ["<|im_start|>", "<|im_end|>", "<|endoftext|>", "<|vision_start|>", "<|vision_end|>", "<|image_pad|>", "<|video_pad|>"];
        private readonly bool _isImageSupported;

        /// <summary>
        /// Initializes a new instance of the <see cref="Qwen3Formatter"/> class.
        /// </summary>
        /// <param name="template">The template of the Qwen 3.x version.</param>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public Qwen3Formatter(PromptTemplate template, string mediaMarker)
            : base(template, mediaMarker)
        {
            _isImageSupported = template != PromptTemplate.Qwen30;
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
        /// Formats the conversation. The Qwen 3.0 template reads message content as text only, its images are written as media markers in the text.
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
                        items.Add(CreateMessage("user", CreateContent(message, content, media, _isImageSupported, false)));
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
            return new PromptResult(Render(context, ImagePlaceholder), media);
        }
    }
}
