using System.Collections.Generic;
using System.Text.Json;
using TensorStack.Common.Jinja;

namespace TensorStack.LlamaCpp.Common
{
    /// <summary>
    /// Creates the tool calls and tool results of a conversation in the form chat templates read. Each call gets an id and each result the id and name of the call it answers, the calls of an assistant message are answered in order by the tool messages that follow it.
    /// </summary>
    internal sealed class PromptToolCalls
    {
        private readonly Queue<JinjaValue> _unanswered = new Queue<JinjaValue>();
        private int _count;

        /// <summary>
        /// Creates the tool calls of an assistant message, each with an id, the function type and the function with its name and its arguments as an object.
        /// </summary>
        /// <param name="message">The message, each of its tool calls a JSON object with name and arguments or with a function that has them.</param>
        public List<JinjaValue> Create(ConversationMessage message)
        {
            var toolCalls = new List<JinjaValue>();
            if (message.ToolCalls == null)
                return toolCalls;

            foreach (var toolCall in message.ToolCalls)
            {
                if (string.IsNullOrWhiteSpace(toolCall))
                    continue;

                var call = JinjaValue.FromJson(toolCall);
                var source = call.Get("function").IsDictionary ? call.Get("function") : call;
                var function = JinjaValue.CreateDictionary();
                function.Set("name", source.Get("name").IsString ? source.Get("name") : JinjaValue.Empty);
                function.Set("arguments", GetArguments(source.Get("arguments")));

                var item = JinjaValue.CreateDictionary();
                item.Set("id", JinjaValue.FromString($"call_{++_count}"));
                item.Set("type", JinjaValue.FromString("function"));
                item.Set("function", function);
                toolCalls.Add(item);
            }

            if (toolCalls.Count > 0)
            {
                _unanswered.Clear();
                foreach (var toolCall in toolCalls)
                {
                    _unanswered.Enqueue(toolCall);
                }
            }
            return toolCalls;
        }


        /// <summary>
        /// Creates the message of a tool result with the id and the name of the next tool call that has no result yet.
        /// </summary>
        /// <param name="content">The content of the tool message.</param>
        public JinjaValue CreateResult(string content)
        {
            var message = JinjaValue.CreateDictionary();
            message.Set("role", JinjaValue.FromString("tool"));
            message.Set("content", JinjaValue.FromString(content ?? string.Empty));
            if (_unanswered.Count > 0)
            {
                var toolCall = _unanswered.Dequeue();
                message.Set("tool_call_id", toolCall.Get("id"));
                message.Set("name", toolCall.Get("function").Get("name"));
            }
            return message;
        }


        /// <summary>
        /// Gets the arguments of a tool call as an object. Arguments written as JSON text are parsed, anything that is not an object is a call without arguments.
        /// </summary>
        /// <param name="arguments">The arguments.</param>
        private static JinjaValue GetArguments(JinjaValue arguments)
        {
            if (arguments.IsDictionary)
                return arguments;

            if (arguments.IsString)
            {
                try
                {
                    var parsed = JinjaValue.FromJson(arguments.String);
                    if (parsed.IsDictionary)
                        return parsed;
                }
                catch (JsonException)
                {
                    // The arguments are not JSON
                }
            }
            return JinjaValue.CreateDictionary();
        }
    }
}
