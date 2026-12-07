using System.Collections.Generic;
using System.Text;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Models
{
    /// <summary>
    /// Prompt formatter for NVIDIA Nemotron 3.5 (Lightning and Bolt), the prompt is rendered by the Nemotron 3.5 Bolt chat template which renders text conversations the same as the Lightning one (ChatML with a system turn that is always written, the tool functions declared as XML, XML tool calls, generation starts inside the think block).
    /// </summary>
    internal sealed class Nemotron35Formatter : PromptFormatter
    {
        private const string ResponseThinkStart = "<think>\n";
        private static readonly string[] _stopTokens = ["<|im_end|>", "</s>"];
        private static readonly string[] _reservedTokens = ["<|im_start|>", "<|im_end|>", "<s>", "</s>"];

        /// <summary>
        /// Initializes a new instance of the <see cref="Nemotron35Formatter"/> class.
        /// </summary>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public Nemotron35Formatter(string mediaMarker)
            : base(PromptTemplate.Nemotron35, mediaMarker)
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
                        items.Add(CreateMessage("user", JinjaValue.FromString(GetUserText(message, media))));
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


        /// <summary>
        /// Gets the text of a user message with its media: the images before the text, numbered when there are several, and the audios after it. The media is written as media markers in the text rather than as content parts, the image placeholder of the template is plain text a message can contain.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="media">The media.</param>
        private string GetUserText(ConversationMessage message, List<PromptMedia> media)
        {
            var builder = new StringBuilder();
            var images = message.ImageIndex ?? [];
            for (int i = 0; i < images.Length; i++)
            {
                if (images.Length > 1)
                    builder.Append("<image ").Append(i + 1).Append('>');

                builder.Append(MediaMarker);
                media.Add(new PromptMedia(false, images[i]));
            }

            builder.Append(message.Content ?? string.Empty);
            foreach (var index in message.AudioIndex ?? [])
            {
                builder.Append(MediaMarker);
                media.Add(new PromptMedia(true, index));
            }
            return builder.ToString();
        }
    }
}
