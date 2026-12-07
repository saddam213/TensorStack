using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Nodes;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Models
{
    /// <summary>
    /// Prompt formatter for Gemma 4, the prompt is rendered by the Gemma 4 chat template. The BOS token is added by the tokenizer.
    /// </summary>
    internal sealed class Gemma4Formatter : PromptFormatter
    {
        private const string Quote = "<|\"|>";
        private const string ToolCallPrefix = "call:";
        private const string ThinkStart = "<think>";
        private const string ThinkEnd = "</think>";
        private const string ChannelStart = "<|channel>";
        private const string ChannelEnd = "<channel|>";
        private const string ImagePlaceholder = "<|image|>";
        private const string AudioPlaceholder = "<|audio|>";
        private static readonly string[] _stopTokens = ["<turn|>", "<|tool_response>"];
        private static readonly string[] _reservedTokens =
        [
            "<|turn>", "<turn|>", "<|think|>", ChannelStart, ChannelEnd, "<|tool>", "<tool|>", "<|tool_call>", "<tool_call|>",
            "<|tool_response>", "<tool_response|>", ImagePlaceholder, AudioPlaceholder, "<|video|>", Quote
        ];

        /// <summary>
        /// Initializes a new instance of the <see cref="Gemma4Formatter"/> class.
        /// </summary>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public Gemma4Formatter(string mediaMarker)
            : base(PromptTemplate.Gemma4, mediaMarker)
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
        /// Formats the conversation. The thinking of a model message is passed in the channel tokens the model writes it in, the template removes it from the content.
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
                        items.Add(CreateMessage("user", CreateContent(message, content, media, true, true)));
                        break;
                    case ConversationRole.Assistant:
                        var thinking = content.Replace(ThinkStart, ChannelStart, StringComparison.Ordinal).Replace(ThinkEnd, ChannelEnd, StringComparison.Ordinal);
                        var assistant = CreateMessage("assistant", CreateContent(message, thinking, media, true, true));
                        var calls = toolCalls.Create(message);
                        if (calls.Count > 0)
                            assistant.Set("tool_calls", JinjaValue.FromList(calls));

                        items.Add(assistant);
                        break;
                    case ConversationRole.Tool:
                        items.Add(toolCalls.CreateResult(content));
                        break;
                }
            }

            var context = CreateContext(items, CreateTools(tools, true));
            context["enable_thinking"] = JinjaValue.FromBoolean(isThinkingEnabled);
            context["bos_token"] = JinjaValue.Empty;
            return new PromptResult(Render(context, ImagePlaceholder, AudioPlaceholder), media);
        }


        /// <summary>
        /// Converts a generated tool call from the Gemma notation (call:name{key:value}) to a JSON object with name and arguments. Text that is not in the Gemma notation, or that can not be read without guessing where a value ends, is returned as it is.
        /// </summary>
        /// <param name="toolCall">The text of the tool call as the model wrote it.</param>
        public override string NormalizeToolCall(string toolCall)
        {
            var text = toolCall.Trim();
            var start = text.IndexOf('{');
            if (start < 0 || !text.StartsWith(ToolCallPrefix, StringComparison.Ordinal))
                return toolCall;

            try
            {
                var index = start;
                return CreateToolCall(text[ToolCallPrefix.Length..start].Trim(), ReadArgument(text, ref index));
            }
            catch (Exception)
            {
                return toolCall;
            }
        }


        /// <summary>
        /// Reads a value in the Gemma argument notation: a string in quote tokens, an object with unquoted keys, an array or a literal.
        /// </summary>
        /// <param name="text">The arguments text.</param>
        /// <param name="index">The index to read from, moved past the value.</param>
        /// <exception cref="System.FormatException">The arguments are not valid.</exception>
        private static JsonNode ReadArgument(string text, ref int index)
        {
            SkipWhiteSpace(text, ref index);
            if (index >= text.Length)
                throw new FormatException("The tool call arguments ended unexpectedly.");

            if (string.CompareOrdinal(text, index, Quote, 0, Quote.Length) == 0)
                return JsonValue.Create(ReadString(text, ref index, Quote));

            if (text[index] == '"')
                return JsonValue.Create(ReadString(text, ref index, "\""));

            if (text[index] == '{')
            {
                index++;
                var result = new JsonObject();
                while (true)
                {
                    SkipWhiteSpace(text, ref index);
                    if (index >= text.Length)
                        throw new FormatException("The tool call arguments have an object that is not closed.");

                    if (text[index] == '}')
                    {
                        index++;
                        return result;
                    }

                    if (text[index] == ',')
                    {
                        index++;
                        continue;
                    }

                    var key = ReadKey(text, ref index);
                    result[key] = ReadArgument(text, ref index);
                }
            }

            if (text[index] == '[')
            {
                index++;
                var result = new JsonArray();
                while (true)
                {
                    SkipWhiteSpace(text, ref index);
                    if (index >= text.Length)
                        throw new FormatException("The tool call arguments have an array that is not closed.");

                    if (text[index] == ']')
                    {
                        index++;
                        return result;
                    }

                    if (text[index] == ',')
                    {
                        index++;
                        continue;
                    }

                    result.Add(ReadArgument(text, ref index));
                }
            }

            var end = text.IndexOfAny([',', '}', ']'], index);
            if (end < 0)
                end = text.Length;

            var literal = text[index..end].Trim();
            index = end;
            if (literal == "null")
                return null;

            if (literal == "true" || literal == "false")
                return JsonValue.Create(literal == "true");

            if (long.TryParse(literal, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
                return JsonValue.Create(integer);

            if (double.TryParse(literal, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
                return JsonValue.Create(number);

            throw new FormatException($"The tool call arguments have a value that is not a string, number, boolean or null: {literal}");
        }


        /// <summary>
        /// Reads a string, the raw text between two quotes.
        /// </summary>
        /// <param name="text">The arguments text.</param>
        /// <param name="index">The index of the opening quote, moved past the closing one.</param>
        /// <param name="quote">The quote, the Gemma quote token or a plain quote.</param>
        /// <exception cref="System.FormatException">The string is not closed.</exception>
        private static string ReadString(string text, ref int index, string quote)
        {
            var start = index + quote.Length;
            var end = text.IndexOf(quote, start, StringComparison.Ordinal);
            if (end < 0)
                throw new FormatException("The tool call arguments have a string that is not closed.");

            index = end + quote.Length;
            return text[start..end];
        }


        /// <summary>
        /// Reads an object key, plain or in quotes, and the colon after it.
        /// </summary>
        /// <param name="text">The arguments text.</param>
        /// <param name="index">The index of the key, moved past the colon.</param>
        /// <exception cref="System.FormatException">The key has no value.</exception>
        private static string ReadKey(string text, ref int index)
        {
            var key = default(string);
            if (string.CompareOrdinal(text, index, Quote, 0, Quote.Length) == 0)
                key = ReadString(text, ref index, Quote);
            else if (text[index] == '"')
                key = ReadString(text, ref index, "\"");

            var colon = text.IndexOf(':', index);
            if (colon < 0)
                throw new FormatException("The tool call arguments have a key without a value.");

            key ??= text[index..colon].Trim();
            index = colon + 1;
            return key;
        }


        /// <summary>
        /// Moves the index past any white space.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="index">The index.</param>
        private static void SkipWhiteSpace(string text, ref int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
            {
                index++;
            }
        }
    }
}
