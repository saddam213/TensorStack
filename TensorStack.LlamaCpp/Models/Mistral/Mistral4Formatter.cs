using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Models
{
    /// <summary>
    /// Prompt formatter for Mistral Small 4, the prompt is rendered by the Mistral Small 4 chat template (a default system prompt with the date when the conversation has none, the tools and the reasoning effort in front of the first user message, instruction turns for the user and assistant turns that end with the end token). The BOS token is added by the tokenizer.
    /// </summary>
    internal sealed class Mistral4Formatter : PromptFormatter
    {
        private const string ThinkStartToken = "[THINK]";
        private const string ThinkEndToken = "[/THINK]";
        private const string ToolCallsToken = "[TOOL_CALLS]";
        private const string ArgumentsToken = "[ARGS]";
        private const string CallIdToken = "[CALL_ID]";
        private const string EndToken = "</s>";
        private const string ImagePlaceholder = "[IMG]";
        private static readonly string[] _stopTokens = [EndToken];
        private static readonly string[] _reservedTokens =
        [
            "<s>", EndToken, "[INST]", "[/INST]", "[SYSTEM_PROMPT]", "[/SYSTEM_PROMPT]", "[AVAILABLE_TOOLS]", "[/AVAILABLE_TOOLS]", "[MODEL_SETTINGS]", "[/MODEL_SETTINGS]",
            ToolCallsToken, ArgumentsToken, CallIdToken, "[TOOL_RESULTS]", "[/TOOL_RESULTS]", "[TOOL_CONTENT]", ThinkStartToken, ThinkEndToken, ImagePlaceholder, "[IMG_BREAK]", "[IMG_END]"
        ];

        /// <summary>
        /// Initializes a new instance of the <see cref="Mistral4Formatter"/> class.
        /// </summary>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public Mistral4Formatter(string mediaMarker)
            : base(PromptTemplate.Mistral4, mediaMarker)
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
        /// Formats the conversation, the prompt ends after the last message so the model starts its turn. The template joins consecutive user messages and consecutive assistant messages into one turn.
        /// </summary>
        /// <param name="messages">The messages.</param>
        /// <param name="tools">The tools, each an OpenAI style function JSON schema.</param>
        /// <param name="isThinkingEnabled">if set to <c>true</c> the model reasons with high effort, otherwise it does not reason.</param>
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

            var context = CreateContext(items, CreateTools(tools, true));
            context["reasoning_effort"] = JinjaValue.FromString(isThinkingEnabled ? "high" : "none");
            context["bos_token"] = JinjaValue.Empty;
            context["eos_token"] = JinjaValue.FromString(EndToken);
            return new PromptResult(Render(context, ImagePlaceholder), media);
        }


        /// <summary>
        /// Creates the parser that reads the thinking and tool call tokens of a generated response.
        /// </summary>
        public override ResponseParser CreateResponseParser()
        {
            return new Parser();
        }


        /// <summary>
        /// Converts a generated tool call, the function name on the first line and the JSON arguments after it, to a JSON object with name and arguments. Text that is not in that form is returned as it is.
        /// </summary>
        /// <param name="toolCall">The text of the tool call as the parser wrote it.</param>
        public override string NormalizeToolCall(string toolCall)
        {
            var separator = toolCall.IndexOf('\n');
            if (separator < 0)
                return toolCall;

            try
            {
                var arguments = toolCall[(separator + 1)..].Trim();
                return CreateToolCall(toolCall[..separator].Trim(), arguments.Length == 0 ? new JsonObject() : JsonNode.Parse(arguments));
            }
            catch (JsonException)
            {
                return toolCall;
            }
        }


        /// <summary>
        /// Reads the thinking and tool call tokens of a generated response. Text between the thinking tokens is the reasoning, each tool call token starts a tool call with the function name, the arguments token and the JSON arguments, and every other text is the response.
        /// </summary>
        private sealed class Parser : ResponseParser
        {
            private static readonly string[] _markers = [ThinkStartToken, ThinkEndToken, ToolCallsToken, ArgumentsToken, CallIdToken];
            private bool _isCallId;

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
                _isCallId = marker == CallIdToken;
                return marker switch
                {
                    ThinkStartToken => Open(ResponseBlock.Reasoning),
                    ThinkEndToken => Close(),
                    ToolCallsToken => Open(ResponseBlock.ToolCall),
                    ArgumentsToken => Block == ResponseBlock.ToolCall ? "\n" : string.Empty,
                    _ => string.Empty
                };
            }


            /// <summary>
            /// Reads generated text, the id of a tool call is not part of the response.
            /// </summary>
            /// <param name="text">The text.</param>
            /// <returns>The text to output, empty when the text is the id of a tool call.</returns>
            public override string OnText(string text)
            {
                return _isCallId ? string.Empty : text;
            }
        }
    }
}
