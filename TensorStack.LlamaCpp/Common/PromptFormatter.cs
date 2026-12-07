using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TensorStack.Common.Jinja;
using TensorStack.LlamaCpp.Models;
using TensorStack.LlamaCpp.Native;

namespace TensorStack.LlamaCpp.Common
{
    /// <summary>
    /// Formats a conversation into the prompt a model family was trained with. The prompt is rendered by the chat template of the family, a formatter turns the conversation into the messages its template reads and covers what a template does not: the stop tokens, the reserved tokens, the media markers and the tool calls the model writes.
    /// </summary>
    internal abstract class PromptFormatter
    {
        private static readonly JsonSerializerOptions _toolCallJsonOptions = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        private static readonly Regex _functionRegex = new Regex(@"^<function(?:=|\s+name="")(?<name>[^>""]+)""?\s*>", RegexOptions.Compiled);
        private static readonly Regex _functionSplitRegex = new Regex(@"(?<=</function>)\s*(?=<function[=\s])", RegexOptions.Compiled);
        private static readonly Regex _parameterRegex = new Regex(@"<parameter=(?<name>[^>]+)>(?<value>.*?)</parameter>(?=\s*(?:<parameter=|</function>|$))", RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex _namedParameterRegex = new Regex(@"<parameter\s+name=""(?<name>[^""]+)""\s*>(?<value>.*?)</parameter>(?=\s*(?:<parameter\s|</function>|$))", RegexOptions.Compiled | RegexOptions.Singleline);
        private readonly ChatTemplate _template;
        private readonly string _mediaMarker;

        /// <summary>
        /// Initializes a new instance of the <see cref="PromptFormatter"/> class.
        /// </summary>
        /// <param name="template">The template, its chat template renders the prompt.</param>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        protected PromptFormatter(PromptTemplate template, string mediaMarker)
        {
            _template = new ChatTemplate(template);
            _mediaMarker = mediaMarker;
        }

        /// <summary>
        /// Gets the marker that is replaced by an input image or audio.
        /// </summary>
        protected string MediaMarker => _mediaMarker;

        /// <summary>
        /// Gets the tokens that end the generation in addition to the end tokens the model declares.
        /// </summary>
        public abstract IReadOnlyList<string> StopTokens { get; }

        /// <summary>
        /// Gets the tokens of the prompt format, these are removed from message content so content can not alter the prompt structure.
        /// </summary>
        public abstract IReadOnlyList<string> ReservedTokens { get; }

        /// <summary>
        /// Converts a generated tool call to a JSON object with name and arguments. A generated tool call is held back until it is complete and then converted, so every model returns its tool calls in the same form.
        /// </summary>
        /// <param name="toolCall">The text of the tool call as the model wrote it.</param>
        public abstract string NormalizeToolCall(string toolCall);


        /// <summary>
        /// Creates the parser for the generated text of a model that marks its reasoning and tool calls with tokens of its own, <c>null</c> when the model writes the think and tool call tags.
        /// </summary>
        public virtual ResponseParser CreateResponseParser()
        {
            return null;
        }


        /// <summary>
        /// Formats the conversation.
        /// </summary>
        /// <param name="messages">The messages.</param>
        /// <param name="tools">The tools, each an OpenAI style function JSON schema.</param>
        /// <param name="isThinkingEnabled">if set to <c>true</c> the model should think before it answers.</param>
        public abstract PromptResult Format(IReadOnlyList<ConversationMessage> messages, IReadOnlyList<string> tools, bool isThinkingEnabled);


        /// <summary>
        /// Creates the formatter for the template.
        /// </summary>
        /// <param name="template">The template.</param>
        /// <param name="mediaMarker">The marker that is replaced by an input image or audio.</param>
        public static PromptFormatter Create(PromptTemplate template, string mediaMarker)
        {
            return template switch
            {
                PromptTemplate.Qwen30 => new Qwen3Formatter(template, mediaMarker),
                PromptTemplate.Qwen35 => new Qwen3Formatter(template, mediaMarker),
                PromptTemplate.Qwen36 => new Qwen3Formatter(template, mediaMarker),
                PromptTemplate.Qwen38 => new Qwen3Formatter(template, mediaMarker),
                PromptTemplate.Qwen4 => new Qwen4Formatter(mediaMarker),
                PromptTemplate.Gemma4 => new Gemma4Formatter(mediaMarker),
                PromptTemplate.Granite42 => new Granite42Formatter(mediaMarker),
                PromptTemplate.Nemotron35 => new Nemotron35Formatter(mediaMarker),
                PromptTemplate.LFM3 => new Lfm3Formatter(mediaMarker),
                PromptTemplate.GptOss => new GptOssFormatter(mediaMarker),
                PromptTemplate.MuseGlimmer => new MuseGlimmerFormatter(mediaMarker),
                PromptTemplate.Inkling2 => new Inkling2Formatter(mediaMarker),
                PromptTemplate.Mistral4 => new Mistral4Formatter(mediaMarker),
                _ => throw new NotSupportedException($"Prompt template '{template}' is not supported.")
            };
        }


        /// <summary>
        /// Creates the variables every chat template is rendered with: the messages, the tools and the request to end the prompt where the response starts. A formatter adds the options of its family, such as the thinking setting.
        /// </summary>
        /// <param name="messages">The messages.</param>
        /// <param name="tools">The tools.</param>
        protected static Dictionary<string, JinjaValue> CreateContext(IEnumerable<JinjaValue> messages, JinjaValue tools)
        {
            return new Dictionary<string, JinjaValue>
            {
                ["messages"] = JinjaValue.FromList(messages),
                ["tools"] = tools,
                ["add_generation_prompt"] = JinjaValue.True
            };
        }


        /// <summary>
        /// Renders the prompt with the chat template of the family and replaces the placeholders the template wrote for the media parts with the media marker. Text of the conversation or the tools that reads like a placeholder is not media, it is kept as it is written.
        /// </summary>
        /// <param name="context">The variables the template is rendered with.</param>
        /// <param name="placeholders">The placeholders of the template, the text it writes for an image or an audio part.</param>
        protected string Render(Dictionary<string, JinjaValue> context, params string[] placeholders)
        {
            foreach (var key in context.Keys.ToList())
            {
                context[key] = Protect(context[key], placeholders);
            }

            var prompt = _template.Render(context);
            foreach (var placeholder in placeholders)
            {
                prompt = prompt.Replace(placeholder, _mediaMarker, StringComparison.Ordinal).Replace(GetProtected(placeholder), placeholder, StringComparison.Ordinal);
            }
            return prompt;
        }


        /// <summary>
        /// Creates the tools of the render context from their JSON schemas, none when there are no tools.
        /// </summary>
        /// <param name="tools">The tools, each an OpenAI style function JSON schema.</param>
        /// <param name="isWrapped">if set to <c>true</c> a schema that is only the function is wrapped as a function tool, for templates that read the function of a tool.</param>
        protected static JinjaValue CreateTools(IReadOnlyList<string> tools, bool isWrapped)
        {
            if (tools == null || tools.Count == 0)
                return JinjaValue.None;

            var items = new List<JinjaValue>();
            foreach (var tool in tools)
            {
                var item = JinjaValue.FromJson(tool);
                if (!item.IsDictionary)
                    throw new ArgumentException("A tool must be a JSON object with the schema of a function.");

                if (isWrapped && !item.Get("function").IsDictionary)
                {
                    var wrapper = JinjaValue.CreateDictionary();
                    wrapper.Set("type", JinjaValue.FromString("function"));
                    wrapper.Set("function", item);
                    item = wrapper;
                }
                items.Add(item);
            }
            return JinjaValue.FromList(items);
        }


        /// <summary>
        /// Creates a message of the render context.
        /// </summary>
        /// <param name="role">The role.</param>
        /// <param name="content">The content.</param>
        protected static JinjaValue CreateMessage(string role, JinjaValue content)
        {
            var message = JinjaValue.CreateDictionary();
            message.Set("role", JinjaValue.FromString(role));
            message.Set("content", content);
            return message;
        }


        /// <summary>
        /// Creates an assistant message: its response as the content, its reasoning (the text inside the think tags) as reasoning_content and its tool calls.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="toolCalls">The tool calls of the conversation.</param>
        protected static JinjaValue CreateAssistantMessage(ConversationMessage message, PromptToolCalls toolCalls)
        {
            var content = message.Content ?? string.Empty;
            var result = CreateMessage("assistant", JinjaValue.FromString(SplitReasoning(content, out var reasoning)));
            if (content.Contains("</think>", StringComparison.Ordinal))
                result.Set("reasoning_content", JinjaValue.FromString(reasoning));

            var calls = toolCalls.Create(message);
            if (calls.Count > 0)
                result.Set("tool_calls", JinjaValue.FromList(calls));

            return result;
        }


        /// <summary>
        /// Creates the content of a message with its media and records the media in prompt order, images precede the text and audios follow it. Media the template supports is passed as a content part and written by the template as a placeholder, see <see cref="Render"/>. Other media is written into the text as a media marker, so it is reported as not supported rather than left out.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="text">The text of the message.</param>
        /// <param name="media">The media.</param>
        /// <param name="isImageSupported">if set to <c>true</c> the template reads image parts.</param>
        /// <param name="isAudioSupported">if set to <c>true</c> the template reads audio parts.</param>
        protected JinjaValue CreateContent(ConversationMessage message, string text, List<PromptMedia> media, bool isImageSupported, bool isAudioSupported)
        {
            var images = message.ImageIndex ?? [];
            var audios = message.AudioIndex ?? [];
            media.AddRange(images.Select(x => new PromptMedia(false, x)));
            media.AddRange(audios.Select(x => new PromptMedia(true, x)));
            if (!isImageSupported)
                text = string.Concat(Enumerable.Repeat(_mediaMarker, images.Length)) + text;
            if (!isAudioSupported)
                text += string.Concat(Enumerable.Repeat(_mediaMarker, audios.Length));

            var parts = new List<JinjaValue>();
            if (isImageSupported)
                parts.AddRange(images.Select(x => CreatePart("image")));
            if (isAudioSupported)
                parts.AddRange(audios.Select(x => CreatePart("audio")));
            if (parts.Count == 0)
                return JinjaValue.FromString(text);

            if (text.Length > 0)
            {
                var textPart = CreatePart("text");
                textPart.Set("text", JinjaValue.FromString(text));
                parts.Insert(isImageSupported ? images.Length : 0, textPart);
            }
            return JinjaValue.FromList(parts);
        }


        /// <summary>
        /// Splits assistant content into its reasoning and response, the reasoning is the text inside the think tags.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="reasoning">The reasoning.</param>
        /// <returns>The response without the reasoning.</returns>
        protected static string SplitReasoning(string content, out string reasoning)
        {
            const string thinkStart = "<think>";
            const string thinkEnd = "</think>";
            reasoning = string.Empty;
            var endIndex = content.LastIndexOf(thinkEnd, StringComparison.Ordinal);
            if (endIndex < 0)
                return content;

            var firstEndIndex = content.IndexOf(thinkEnd, StringComparison.Ordinal);
            reasoning = content.Substring(0, firstEndIndex).TrimEnd('\n');
            var startIndex = reasoning.LastIndexOf(thinkStart, StringComparison.Ordinal);
            if (startIndex >= 0)
                reasoning = reasoning.Substring(startIndex + thinkStart.Length);

            reasoning = reasoning.TrimStart('\n');
            return content.Substring(endIndex + thinkEnd.Length).TrimStart('\n');
        }


        /// <summary>
        /// Creates the JSON object with name and arguments a generated tool call is converted to, characters are escaped only where JSON requires it.
        /// </summary>
        /// <param name="name">The function name.</param>
        /// <param name="arguments">The arguments.</param>
        protected static string CreateToolCall(string name, JsonNode arguments)
        {
            var result = new JsonObject
            {
                ["name"] = name,
                ["arguments"] = arguments
            };
            return result.ToJsonString(_toolCallJsonOptions);
        }


        /// <summary>
        /// Converts a tool call written as an XML function with parameters to the JSON object with name and arguments. The parameter values are read as raw text so file content with markup or code is kept as written.
        /// The parameters are read in the form the function tag is written in, &lt;parameter=name&gt; or &lt;parameter name="name"&gt;. Several functions in one tool call are returned as consecutive tool calls. A tool call that is already a JSON object is rewritten in the same compact form, any other text is returned as it is.
        /// </summary>
        /// <param name="toolCall">The text of the tool call as the model wrote it.</param>
        protected static string NormalizeFunctionToolCall(string toolCall)
        {
            var text = toolCall.Trim();
            if (!_functionRegex.IsMatch(text))
                return NormalizeJsonToolCall(toolCall);

            return string.Join(LlamaVocabulary.ToolCallEnd + LlamaVocabulary.ToolCallStart, _functionSplitRegex.Split(text).Select(NormalizeFunction));
        }


        /// <summary>
        /// Converts one XML function with its parameters to the JSON object with name and arguments.
        /// </summary>
        /// <param name="text">The function.</param>
        private static string NormalizeFunction(string text)
        {
            var function = _functionRegex.Match(text);
            var arguments = new JsonObject();
            var isNamed = !text.StartsWith("<function=", StringComparison.Ordinal);
            foreach (Match parameter in (isNamed ? _namedParameterRegex : _parameterRegex).Matches(text))
            {
                var name = parameter.Groups["name"].Value.Trim();
                if (name.Length > 0)
                    arguments[name] = ReadParameterValue(parameter.Groups["value"].Value.Trim());
            }
            return CreateToolCall(function.Groups["name"].Value.Trim(), arguments);
        }


        /// <summary>
        /// Rewrites a tool call written as a JSON object in the same compact form as the converted tool calls. Text that is not a JSON object with a name is returned as it is.
        /// </summary>
        /// <param name="toolCall">The text of the tool call as the model wrote it.</param>
        private static string NormalizeJsonToolCall(string toolCall)
        {
            try
            {
                if (JsonNode.Parse(toolCall) is JsonObject call && call["name"] is JsonValue name)
                    return CreateToolCall(name.ToString(), call["arguments"] == null ? new JsonObject() : call["arguments"].DeepClone());
            }
            catch (JsonException)
            {
                // The text is not JSON
            }
            return toolCall;
        }


        /// <summary>
        /// Reads a parameter value: a number, boolean, null, object or array when it is written as JSON, a string otherwise. Text in quotes is kept as it is written.
        /// </summary>
        /// <param name="value">The value.</param>
        private static JsonNode ReadParameterValue(string value)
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
        /// Marks the text in a value of the render context that reads like a media placeholder, so it is told apart from the placeholders the template writes.
        /// </summary>
        /// <param name="value">The value, the items of a list and the values of a dictionary are marked in place.</param>
        /// <param name="placeholders">The placeholders of the template.</param>
        private static JinjaValue Protect(JinjaValue value, string[] placeholders)
        {
            switch (value.Kind)
            {
                case JinjaValueKind.String:
                    var text = value.String;
                    foreach (var placeholder in placeholders)
                    {
                        text = text.Replace(placeholder, GetProtected(placeholder), StringComparison.Ordinal);
                    }
                    return text == value.String ? value : JinjaValue.FromString(text);
                case JinjaValueKind.List:
                case JinjaValueKind.Tuple:
                    for (int i = 0; i < value.Items.Count; i++)
                    {
                        value.Items[i] = Protect(value.Items[i], placeholders);
                    }
                    return value;
                case JinjaValueKind.Dictionary:
                    foreach (var key in value.Entries.Keys.ToList())
                    {
                        value.Set(key, Protect(value.Entries[key], placeholders));
                    }
                    return value;
                default:
                    return value;
            }
        }


        /// <summary>
        /// Gets the marked form of a placeholder, the placeholder with a private use character after its first character.
        /// </summary>
        /// <param name="placeholder">The placeholder.</param>
        private static string GetProtected(string placeholder)
        {
            return placeholder.Insert(1, "\uE000");
        }


        /// <summary>
        /// Creates a content part of a type.
        /// </summary>
        /// <param name="type">The type: text, image or audio.</param>
        private static JinjaValue CreatePart(string type)
        {
            var part = JinjaValue.CreateDictionary();
            part.Set("type", JinjaValue.FromString(type));
            return part;
        }
    }


    /// <summary>
    /// The formatted prompt and the media it references in prompt order.
    /// </summary>
    /// <param name="Prompt">The prompt, each media is represented by the media marker.</param>
    /// <param name="Media">The media in the order the markers appear in the prompt.</param>
    /// <param name="ResponsePrefix">The text the response starts with when the prompt already opened it (e.g. the think tag), empty when the model generates the whole response.</param>
    internal sealed record PromptResult(string Prompt, IReadOnlyList<PromptMedia> Media, string ResponsePrefix = "");


    /// <summary>
    /// A media reference of the prompt.
    /// </summary>
    /// <param name="IsAudio">if set to <c>true</c> the index refers to the input audios, otherwise the input images.</param>
    /// <param name="Index">The input index.</param>
    internal sealed record PromptMedia(bool IsAudio, int Index);
}
