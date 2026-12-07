using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Common;
using TensorStack.LlamaCpp.Native;

namespace TensorStack.LlamaCpp.Models
{
    /// <summary>
    /// Prompt formatter for Meta Muse Glimmer, the prompt is rendered by the Muse Glimmer chat template (the ATEM format: a system message with the reasoning strength, the tool functions and the valid recipients, and assistant messages addressed to self for the reasoning, to the user for the response and to a function for a tool call). The BOS token is added by the tokenizer.
    /// </summary>
    internal sealed class MuseGlimmerFormatter : PromptFormatter
    {
        private const string StartToken = "<|start|>";
        private const string MessageToken = "<|message|>";
        private const string EndOfMessageToken = "<|eom|>";
        private const string EndOfTurnToken = "<|eot|>";
        private const string InvokeStart = "<atem:invoke";
        private const string InvokeEnd = "</atem:invoke>";
        private const string ParameterStart = "<atem:parameter";
        private const string ParameterEnd = "</atem:parameter>";
        private const string NameAttribute = "name=\"";
        private const string ToolNamespace = "functions.";
        private const string ImagePlaceholder = "<|patch|>";
        private static readonly string[] _stopTokens = [EndOfTurnToken, "<|end_of_text|>"];
        private static readonly string[] _reservedTokens = [StartToken, MessageToken, EndOfMessageToken, EndOfTurnToken, "<|begin_of_text|>", "<|end_of_text|>", ImagePlaceholder, "<|image|>", "<|video|>", "<|image_start|>", "<|image_end|>"];

        /// <summary>
        /// Initializes a new instance of the <see cref="MuseGlimmerFormatter"/> class.
        /// </summary>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public MuseGlimmerFormatter(string mediaMarker)
            : base(PromptTemplate.MuseGlimmer, mediaMarker)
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
        /// Formats the conversation, the prompt ends at the header of the assistant message so the model selects the recipient.
        /// </summary>
        /// <param name="messages">The messages.</param>
        /// <param name="tools">The tools, each an OpenAI style function JSON schema.</param>
        /// <param name="isThinkingEnabled">if set to <c>true</c> the model reasons with high strength, otherwise with low strength.</param>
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
                        AddAssistant(items, message, toolCalls);
                        break;
                    case ConversationRole.Tool:
                        items.Add(toolCalls.CreateResult(content));
                        break;
                }
            }

            var context = CreateContext(items, CreateFunctionTools(tools));
            context["reasoning_strength"] = JinjaValue.FromString(isThinkingEnabled ? "high" : "low");
            context["bos_token"] = JinjaValue.Empty;
            return new PromptResult(Render(context, ImagePlaceholder), media);
        }


        /// <summary>
        /// Creates the parser that reads the recipients of a generated response.
        /// </summary>
        public override ResponseParser CreateResponseParser()
        {
            return new Parser();
        }


        /// <summary>
        /// Converts a generated function call block to a JSON object with name and arguments for each function it invokes, several are returned as consecutive tool calls. Text without a function invoke is returned as it is.
        /// </summary>
        /// <param name="toolCall">The text of the tool call as the model wrote it.</param>
        public override string NormalizeToolCall(string toolCall)
        {
            var toolCalls = new List<string>();
            var position = 0;
            while (true)
            {
                var start = toolCall.IndexOf(InvokeStart, position, StringComparison.Ordinal);
                if (start < 0)
                    break;

                var name = ReadName(toolCall, start + InvokeStart.Length, out var bodyStart);
                if (name == null)
                    break;

                var end = toolCall.IndexOf(InvokeEnd, bodyStart, StringComparison.Ordinal);
                if (end < 0)
                    end = toolCall.Length;

                toolCalls.Add(CreateToolCall(GetToolName(name), ReadParameters(toolCall[bodyStart..end])));
                position = Math.Min(toolCall.Length, end + InvokeEnd.Length);
            }

            if (toolCalls.Count == 0)
                return toolCall;

            return string.Join(LlamaVocabulary.ToolCallEnd + LlamaVocabulary.ToolCallStart, toolCalls);
        }


        /// <summary>
        /// Adds an assistant message in the form the template reads, its tool calls are addressed to the function names the model sees. The template writes no response beside tool calls, so a response with tool calls is added as a message to the user that does not end the turn, followed by the message with the calls.
        /// </summary>
        /// <param name="items">The messages of the render context.</param>
        /// <param name="message">The message.</param>
        /// <param name="toolCalls">The tool calls of the conversation.</param>
        private static void AddAssistant(List<JinjaValue> items, ConversationMessage message, PromptToolCalls toolCalls)
        {
            var response = SplitReasoning(message.Content ?? string.Empty, out var reasoning);
            var item = CreateMessage("assistant", JinjaValue.FromString(response));
            if (reasoning.Length > 0)
                item.Set("reasoning_content", JinjaValue.FromString(reasoning));

            var calls = toolCalls.Create(message);
            foreach (var call in calls)
            {
                var function = call.Get("function");
                function.Set("name", JinjaValue.FromString(GetFunctionName(function.Get("name").String)));
            }

            items.Add(item);
            if (calls.Count == 0)
                return;

            if (response.Length > 0)
            {
                item.Set("end_turn", JinjaValue.False);
                item = CreateMessage("assistant", JinjaValue.Empty);
                items.Add(item);
            }
            item.Set("tool_calls", JinjaValue.FromList(calls));
        }


        /// <summary>
        /// Creates the tools of the render context with the function names the model sees. The template writes the description and the parameters of every function, so a function without them gets an empty description and no parameters.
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
                function.Set("name", JinjaValue.FromString(GetFunctionName(function.Get("name").ToString())));
                if (function.Get("description").IsUndefined)
                    function.Set("description", JinjaValue.Empty);
                if (function.Get("parameters").IsUndefined)
                    function.Set("parameters", JinjaValue.CreateDictionary());
            }
            return items;
        }


        /// <summary>
        /// Gets the name of a tool as the model sees it. The model addresses every tool as namespace.function, so a tool without a namespace is put in the shared functions namespace; otherwise it becomes a namespace of its own and the model calls it as name.name.
        /// </summary>
        /// <param name="name">The tool name.</param>
        private static string GetFunctionName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Contains('.'))
                return name;

            return ToolNamespace + name;
        }


        /// <summary>
        /// Gets the tool name of a function the model invoked, without the shared functions namespace.
        /// </summary>
        /// <param name="name">The function name as the model wrote it.</param>
        private static string GetToolName(string name)
        {
            if (!name.StartsWith(ToolNamespace, StringComparison.Ordinal) || name.IndexOf('.', ToolNamespace.Length) >= 0)
                return name;

            return name[ToolNamespace.Length..];
        }


        /// <summary>
        /// Reads the name attribute of a tag, the name ends at its closing quote or, when the model left the quote out, at the end of the tag.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="index">The index after the tag name.</param>
        /// <param name="tagEnd">The index after the tag.</param>
        /// <returns>The name, <c>null</c> when the tag has no name or is not closed.</returns>
        private static string ReadName(string text, int index, out int tagEnd)
        {
            tagEnd = -1;
            var nameStart = text.IndexOf(NameAttribute, index, StringComparison.Ordinal);
            if (nameStart < 0)
                return null;

            nameStart += NameAttribute.Length;
            var nameEnd = text.IndexOfAny(['"', '>', '<'], nameStart);
            if (nameEnd < 0)
                return null;

            if (text[nameEnd] == '<')
            {
                tagEnd = nameEnd;
                return text[nameStart..nameEnd].Trim();
            }

            var close = text.IndexOf('>', nameEnd);
            if (close < 0)
                return null;

            tagEnd = close + 1;
            return text[nameStart..nameEnd].Trim();
        }


        /// <summary>
        /// Reads the parameters of a function invoke, each the raw text between its tags.
        /// </summary>
        /// <param name="body">The text inside the invoke tags.</param>
        private static JsonObject ReadParameters(string body)
        {
            var arguments = new JsonObject();
            var position = 0;
            while (true)
            {
                var start = body.IndexOf(ParameterStart, position, StringComparison.Ordinal);
                if (start < 0)
                    break;

                var name = ReadName(body, start + ParameterStart.Length, out var valueStart);
                if (name == null)
                    break;

                var end = body.IndexOf(ParameterEnd, valueStart, StringComparison.Ordinal);
                if (end < 0)
                    end = body.Length;

                arguments[name] = ReadValue(body[valueStart..end]);
                position = Math.Min(body.Length, end + ParameterEnd.Length);
            }
            return arguments;
        }


        /// <summary>
        /// Reads a parameter value: a number, boolean, null, object or array when it is written as JSON, otherwise the text as it is written.
        /// </summary>
        /// <param name="value">The value.</param>
        private static JsonNode ReadValue(string value)
        {
            try
            {
                var node = JsonNode.Parse(value);
                if (node == null || node.GetValueKind() != JsonValueKind.String)
                    return node;
            }
            catch (JsonException)
            {
                // The value is text
            }
            return JsonValue.Create(value);
        }


        /// <summary>
        /// Reads the recipients of a generated response. The prompt ends at the header of the assistant message, so the response starts inside a header: the recipient up to the message token. A message to self is the reasoning, a message to the user is the response and a message to any other recipient is a tool call.
        /// </summary>
        private sealed class Parser : ResponseParser
        {
            private const string RecipientPrefix = "to=";
            private static readonly string[] _markers = [StartToken, MessageToken, EndOfMessageToken, EndOfTurnToken];
            private readonly StringBuilder _header = new StringBuilder();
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
                if (marker == MessageToken)
                    return _isHeader ? OpenMessage() : string.Empty;

                if (marker != StartToken)
                    return Close();

                var text = Close();
                _isHeader = true;
                _header.Clear();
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
            /// Opens the block of the message the header addresses.
            /// </summary>
            /// <returns>The text to output.</returns>
            private string OpenMessage()
            {
                var header = _header.ToString();
                var index = header.IndexOf(RecipientPrefix, StringComparison.Ordinal);
                var recipient = index < 0 ? string.Empty : header[(index + RecipientPrefix.Length)..].Trim();
                _isHeader = false;
                if (recipient == "self")
                    return Open(ResponseBlock.Reasoning);

                if (recipient.Length > 0 && recipient != "user")
                    return Open(ResponseBlock.ToolCall);

                var separator = _hasContent ? "\n\n" : string.Empty;
                _hasContent = true;
                return Open(ResponseBlock.Content) + separator;
            }
        }
    }
}
