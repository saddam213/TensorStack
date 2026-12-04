using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Templates
{
    /// <summary>
    /// Prompt formatter for Qwen4, a port of the Qwen4 chat template (reasoning effort system turn, tool role turns, generation starts inside the think block).
    /// </summary>
    internal sealed class Qwen4Formatter : PromptFormatter
    {
        private const string ThinkStart = "<think>";
        private const string ThinkEnd = "</think>";
        private const string ResponseThinkStart = "<think>\n";
        private const string ToolsHeader = "# Tools\n\nYou may call one or more functions to assist with the user query.\n\nYou are provided with function signatures within <tools></tools> XML tags:\n<tools>\n";
        private const string ToolsFooter = "</tools>\n\nIf you choose to call a function, use exactly this format:\n<tool_call>\n<function={function-name}>\n<parameter={parameter-name}>\n{parameter-value}\n</parameter>\n</function>\n</tool_call>";
        private static readonly string[] _stopTokens = ["<|im_end|>", "<|endoftext|>"];
        private static readonly string[] _reservedTokens = ["<|im_start|>", "<|im_end|>", "<|endoftext|>", "<|vision_start|>", "<|vision_end|>", "<|image_pad|>", "<|video_pad|>", "<|audio_start|>", "<|audio_end|>", "<|audio_pad|>"];

        /// <summary>
        /// Initializes a new instance of the <see cref="Qwen4Formatter"/> class.
        /// </summary>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public Qwen4Formatter(string mediaMarker)
            : base(mediaMarker)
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
        /// Formats the conversation, the prompt ends inside the think block so the response is prefixed with the opening think tag when thinking is enabled.
        /// </summary>
        /// <param name="messages">The messages.</param>
        /// <param name="tools">The tools, each an OpenAI style function JSON schema.</param>
        /// <param name="isThinkingEnabled">if set to <c>true</c> the model should think before it answers.</param>
        public override PromptResult Format(IReadOnlyList<ConversationMessage> messages, IReadOnlyList<string> tools, bool isThinkingEnabled)
        {
            var builder = new StringBuilder();
            var media = new List<PromptMedia>();

            builder.Append("<|im_start|>system\nReasoning effort is set to ").Append(isThinkingEnabled ? "high" : "off").Append('.');
            if (tools != null && tools.Count > 0)
                AppendTools(builder, tools);

            builder.Append("<|im_end|>\n");

            foreach (var message in messages)
            {
                switch (message.Role)
                {
                    case ConversationRole.System:
                        if (!string.IsNullOrWhiteSpace(message.Content))
                            builder.Append("<|im_start|>system\n").Append(message.Content).Append("<|im_end|>\n");
                        break;
                    case ConversationRole.User:
                        builder.Append("<|im_start|>user\n");
                        AppendImages(builder, message, media);
                        builder.Append(message.Content ?? string.Empty);
                        AppendAudios(builder, message, media);
                        builder.Append("<|im_end|>\n");
                        break;
                    case ConversationRole.Assistant:
                        AppendAssistant(builder, message);
                        break;
                    case ConversationRole.Tool:
                        builder.Append("<|im_start|>tool\n").Append(message.Content ?? string.Empty).Append("\n<|im_end|>\n");
                        break;
                }
            }

            builder.Append("<|im_start|>assistant\n").Append(ThinkStart);
            if (!isThinkingEnabled)
                builder.Append(ThinkEnd);

            return new PromptResult(builder.ToString(), media, isThinkingEnabled ? ResponseThinkStart : string.Empty);
        }


        /// <summary>
        /// Appends the tool schemas to the reasoning effort system turn, each wrapped as a function tool on its own line.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="tools">The tools.</param>
        private static void AppendTools(StringBuilder builder, IReadOnlyList<string> tools)
        {
            builder.Append("\n\n").Append(ToolsHeader);
            foreach (var tool in tools)
            {
                using (var document = JsonDocument.Parse(tool))
                {
                    var root = document.RootElement;
                    var hasFunction = root.ValueKind == JsonValueKind.Object && root.TryGetProperty("function", out var function);
                    var isFunctionTool = hasFunction && root.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "function";
                    if (isFunctionTool)
                        builder.Append(ToJson(root));
                    else
                        builder.Append("{\"type\": \"function\", \"function\": ").Append(ToJson(hasFunction ? root.GetProperty("function") : root)).Append('}');

                    builder.Append('\n');
                }
            }
            builder.Append(ToolsFooter);
        }


        /// <summary>
        /// Appends an assistant message, its reasoning is always kept and its tool calls follow the content without a separator.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="message">The message.</param>
        private static void AppendAssistant(StringBuilder builder, ConversationMessage message)
        {
            var content = SplitReasoning(message.Content ?? string.Empty, out var reasoning);
            builder.Append("<|im_start|>assistant\n").Append(ThinkStart).Append(reasoning.Trim()).Append(ThinkEnd).Append(content.Trim());
            foreach (var toolCall in ParseToolCalls(message))
            {
                builder.Append("<tool_call>\n<function=").Append(toolCall.Name).Append(">\n");
                if (toolCall.HasArguments && toolCall.Arguments.ValueKind == JsonValueKind.Object)
                {
                    foreach (var argument in toolCall.Arguments.EnumerateObject())
                    {
                        builder.Append("<parameter=").Append(argument.Name).Append(">\n").Append(ToText(argument.Value, false)).Append("\n</parameter>\n");
                    }
                }
                builder.Append("</function>\n</tool_call>");
            }
            builder.Append("<|im_end|>\n");
        }
    }
}
