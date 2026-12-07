using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Models
{
    /// <summary>
    /// Prompt formatter for Thinking Machines Inkling 2, the prompt is rendered by the Inkling 2 chat template (each message is a role token, a content type token, the content and an end token: the tools are declared in a system message, the thinking effort is a system message in front of the first message that is not a system message, and an assistant turn is a thinking, a text and a tool call message that ends with the end of sampling token).
    /// </summary>
    internal sealed class Inkling2Formatter : PromptFormatter
    {
        private const string UserToken = "<|message_user|>";
        private const string ModelToken = "<|message_model|>";
        private const string SystemToken = "<|message_system|>";
        private const string ToolToken = "<|message_tool|>";
        private const string TextToken = "<|content_text|>";
        private const string ImageToken = "<|content_image|>";
        private const string ThinkingToken = "<|content_thinking|>";
        private const string XmlToken = "<|content_xml|>";
        private const string InvokeToolToken = "<|content_invoke_tool_json|>";
        private const string InvokeToolTextToken = "<|content_invoke_tool_text|>";
        private const string ToolErrorToken = "<|content_tool_error|>";
        private const string EndMessageToken = "<|end_message|>";
        private const string EndSamplingToken = "<|content_model_end_sampling|>";
        private const string ImagePlaceholder = ImageToken + "<|unused_200054|>";
        private static readonly string[] _stopTokens = [EndSamplingToken, "<|endoftext|>"];
        private static readonly string[] _reservedTokens =
        [
            UserToken, ModelToken, SystemToken, ToolToken, TextToken, ImageToken, ThinkingToken, XmlToken, InvokeToolToken, InvokeToolTextToken, ToolErrorToken,
            EndMessageToken, EndSamplingToken, "<|begin_of_text|>", "<|endoftext|>"
        ];

        /// <summary>
        /// Initializes a new instance of the <see cref="Inkling2Formatter"/> class.
        /// </summary>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public Inkling2Formatter(string mediaMarker)
            : base(PromptTemplate.Inkling2, mediaMarker)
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
        /// Formats the conversation, the prompt ends after the last message so the model starts its turn with the message token. The image placeholder of the template includes the image content token as the projector writes that token itself in front of an image.
        /// </summary>
        /// <param name="messages">The messages.</param>
        /// <param name="tools">The tools, each an OpenAI style function JSON schema.</param>
        /// <param name="isThinkingEnabled">if set to <c>true</c> the model thinks with high effort, otherwise it does not think.</param>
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
            context["reasoning_effort"] = JinjaValue.FromFloat(isThinkingEnabled ? 0.9 : 0);
            return new PromptResult(Render(context, ImagePlaceholder), media);
        }


        /// <summary>
        /// Creates the parser that reads the content types of a generated response.
        /// </summary>
        public override ResponseParser CreateResponseParser()
        {
            return new Parser();
        }


        /// <summary>
        /// Converts a generated tool call, a JSON object with name and args, to a JSON object with name and arguments. Text that is not in that form is returned as it is.
        /// </summary>
        /// <param name="toolCall">The text of the tool call as the model wrote it.</param>
        public override string NormalizeToolCall(string toolCall)
        {
            try
            {
                var node = JsonNode.Parse(toolCall);
                if (node is not JsonObject call || call["name"] == null)
                    return toolCall;

                var arguments = call["args"] ?? call["arguments"];
                return CreateToolCall(call["name"].ToString(), arguments == null ? new JsonObject() : arguments.DeepClone());
            }
            catch (JsonException)
            {
                return toolCall;
            }
        }


        /// <summary>
        /// Reads the content types of a generated response. The model opens each message with the model token, a name for a tool call and a content type token: thinking is the reasoning, a tool invoke is a tool call and every other type is the response.
        /// </summary>
        private sealed class Parser : ResponseParser
        {
            private static readonly string[] _markers = [ModelToken, ThinkingToken, TextToken, InvokeToolToken, InvokeToolTextToken, ToolErrorToken, EndMessageToken];
            private bool _isHeader;
            private bool _hasContent;

            /// <summary>
            /// Gets the tokens the parser reads.
            /// </summary>
            public override IReadOnlyList<string> Markers => _markers;


            /// <summary>
            /// Reads a generated marker token.
            /// </summary>
            /// <param name="marker">The marker.</param>
            /// <returns>The text to output, empty when the marker has no text.</returns>
            public override string OnMarker(string marker)
            {
                if (marker == EndMessageToken)
                    return Close();

                _isHeader = marker == ModelToken;
                if (_isHeader)
                    return Close();

                if (marker == ThinkingToken)
                    return Open(ResponseBlock.Reasoning);

                if (marker == InvokeToolToken)
                    return Open(ResponseBlock.ToolCall);

                var separator = _hasContent ? "\n\n" : string.Empty;
                _hasContent = true;
                return Open(ResponseBlock.Content) + separator;
            }


            /// <summary>
            /// Reads generated text, the name between the model token and the content type token is not part of the response.
            /// </summary>
            /// <param name="text">The text.</param>
            /// <returns>The text to output, empty when the text is part of a message header.</returns>
            public override string OnText(string text)
            {
                return _isHeader ? string.Empty : text;
            }
        }
    }
}
