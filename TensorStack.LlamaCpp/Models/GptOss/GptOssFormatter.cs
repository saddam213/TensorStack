using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Models
{
    /// <summary>
    /// Prompt formatter for OpenAI gpt-oss (the Harmony format).
    /// </summary>
    internal sealed class GptOssFormatter : PromptFormatter
    {
        private const string StartToken = "<|start|>";
        private const string EndToken = "<|end|>";
        private const string MessageToken = "<|message|>";
        private const string ChannelToken = "<|channel|>";
        private const string ConstrainToken = "<|constrain|>";
        private const string CallToken = "<|call|>";
        private const string FunctionsPrefix = "functions.";
        private static readonly string[] _stopTokens = ["<|return|>", CallToken, "<|endoftext|>"];
        private static readonly string[] _reservedTokens = [StartToken, EndToken, MessageToken, ChannelToken, ConstrainToken, CallToken, "<|return|>", "<|startoftext|>", "<|endoftext|>", "<|endofprompt|>"];

        /// <summary>
        /// Initializes a new instance of the <see cref="GptOssFormatter"/> class.
        /// </summary>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public GptOssFormatter(string mediaMarker)
            : base(PromptTemplate.GptOss, mediaMarker)
        {
        }

        /// <summary>
        /// Gets the tokens that end the generation in addition to the end tokens the model declares.
        /// </summary>
        public override IReadOnlyList<string> StopTokens => _stopTokens;

        /// <summary>
        /// Gets the tokens of the prompt format, these are removed from message content.
        /// </summary>
        public override IReadOnlyList<string> ReservedTokens => _reservedTokens;


        /// <summary>
        /// Formats the conversation.
        /// </summary>
        /// <param name="messages">The messages.</param>
        /// <param name="tools">The tools, each an OpenAI style function JSON schema.</param>
        /// <param name="isThinkingEnabled">if set to <c>true</c> the model reasons with high effort, otherwise with low effort.</param>
        public override PromptResult Format(IReadOnlyList<ConversationMessage> messages, IReadOnlyList<string> tools, bool isThinkingEnabled)
        {
            var media = new List<PromptMedia>();
            var items = new List<JinjaValue>();
            var toolCalls = new PromptToolCalls();
            for (int i = 0; i < messages.Count; i++)
            {
                var message = messages[i];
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
                        i = AddAssistant(items, messages, i, toolCalls);
                        break;
                    case ConversationRole.Tool:
                        items.Add(toolCalls.CreateResult(content));
                        break;
                }
            }

            var context = CreateContext(items, CreateFunctionTools(tools));
            context["reasoning_effort"] = JinjaValue.FromString(isThinkingEnabled ? "high" : "low");
            return new PromptResult(Render(context), media);
        }


        /// <summary>
        /// Creates the parser that reads the channels of a generated response.
        /// </summary>
        public override ResponseParser CreateResponseParser()
        {
            return new Parser();
        }


        /// <summary>
        /// Converts a generated tool call, a function name and JSON arguments, to a JSON object.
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
        /// Adds an assistant message in the form the template reads, one message for each tool call.
        /// </summary>
        /// <param name="items">The messages of the render context.</param>
        /// <param name="messages">The messages.</param>
        /// <param name="index">The index of the message.</param>
        /// <param name="toolCalls">The tool calls of the conversation.</param>
        /// <returns>The index of the last message that was added.</returns>
        private static int AddAssistant(List<JinjaValue> items, IReadOnlyList<ConversationMessage> messages, int index, PromptToolCalls toolCalls)
        {
            var message = messages[index];
            var response = SplitReasoning(message.Content ?? string.Empty, out var reasoning);
            var calls = toolCalls.Create(message);
            if (calls.Count == 0)
            {
                items.Add(CreateMessage("assistant", JinjaValue.FromString(response)));
                return index;
            }

            var analysis = reasoning.Length > 0 ? reasoning : response;
            for (int i = 0; i < calls.Count; i++)
            {
                var item = JinjaValue.CreateDictionary();
                item.Set("role", JinjaValue.FromString("assistant"));
                item.Set("tool_calls", JinjaValue.FromList([calls[i]]));
                if (i == 0 && analysis.Length > 0)
                    item.Set("thinking", JinjaValue.FromString(analysis));
                if (i == 0 && reasoning.Length > 0 && response.Length > 0)
                    item.Set("preamble", JinjaValue.FromString(response));

                items.Add(item);
                if (index + 1 < messages.Count && messages[index + 1].Role == ConversationRole.Tool)
                    items.Add(toolCalls.CreateResult(messages[++index].Content));
            }
            return index;
        }


        /// <summary>
        /// Creates the tools of the render context, a function without a description gets an empty one.
        /// </summary>
        /// <param name="tools">The tools, each an OpenAI style function JSON schema.</param>
        private static JinjaValue CreateFunctionTools(IReadOnlyList<string> tools)
        {
            var items = CreateTools(tools, true);
            if (items.IsNone)
                return items;

            foreach (var tool in items.Items)
            {
                var function = tool.Get("function");
                if (!function.Get("description").IsString)
                    function.Set("description", JinjaValue.Empty);
            }
            return items;
        }


        /// <summary>
        /// Reads the channels of a generated response: reasoning, tool calls and the response.
        /// </summary>
        private sealed class Parser : ResponseParser
        {
            private const string RecipientPrefix = "to=";
            private static readonly string[] _markers = [StartToken, ChannelToken, ConstrainToken, MessageToken, EndToken];
            private readonly StringBuilder _header = new StringBuilder();
            private int _channelIndex = -1;
            private bool _isHeader = true;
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
                if (marker == EndToken)
                    return Close();

                if (marker == MessageToken)
                    return _isHeader ? OpenMessage() : string.Empty;

                var text = string.Empty;
                if (!_isHeader && marker != ConstrainToken)
                {
                    text = Close();
                    _isHeader = true;
                    _channelIndex = -1;
                    _header.Clear();
                }

                if (_isHeader)
                {
                    _header.Append(' ');
                    if (marker == ChannelToken)
                        _channelIndex = _header.Length;
                }
                return text;
            }


            /// <summary>
            /// Reads generated text, the text of a header is kept until the message starts.
            /// </summary>
            /// <param name="text">The text.</param>
            /// <returns>The text to output, empty when the text is part of a message header.</returns>
            public override string OnText(string text)
            {
                if (!_isHeader)
                    return text;

                _header.Append(text);
                return string.Empty;
            }


            /// <summary>
            /// Opens the block of the message the header describes.
            /// </summary>
            /// <returns>The text to output.</returns>
            private string OpenMessage()
            {
                var header = _header.ToString();
                var channel = _channelIndex >= 0 ? GetWord(header, _channelIndex) : string.Empty;
                var recipientIndex = header.IndexOf(RecipientPrefix, StringComparison.Ordinal);
                var recipient = recipientIndex >= 0 ? GetWord(header, recipientIndex + RecipientPrefix.Length) : string.Empty;
                _isHeader = false;
                if (recipient.Length > 0)
                    return Open(ResponseBlock.ToolCall) + (recipient.StartsWith(FunctionsPrefix, StringComparison.Ordinal) ? recipient[FunctionsPrefix.Length..] : recipient) + "\n";

                if (channel == "analysis")
                    return Open(ResponseBlock.Reasoning);

                var separator = _hasContent ? "\n\n" : string.Empty;
                _hasContent = true;
                return Open(ResponseBlock.Content) + separator;
            }


            /// <summary>
            /// Gets the word that starts at the index, white space before it is skipped.
            /// </summary>
            /// <param name="text">The text.</param>
            /// <param name="index">The index.</param>
            private static string GetWord(string text, int index)
            {
                while (index < text.Length && char.IsWhiteSpace(text[index]))
                {
                    index++;
                }

                var end = index;
                while (end < text.Length && !char.IsWhiteSpace(text[end]))
                {
                    end++;
                }
                return text[index..end];
            }
        }
    }
}
