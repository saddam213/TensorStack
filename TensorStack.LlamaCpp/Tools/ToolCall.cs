using System;
using System.Collections.Generic;
using System.Text.Json;

namespace TensorStack.LlamaCpp.Tools
{
    /// <summary>
    /// One call of a tool by the model, the name it asked for and the arguments it gave. A tool reads its arguments from the call and adds the files it saved for the user to it.
    /// </summary>
    public sealed class ToolCall
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ToolCall"/> class.
        /// </summary>
        /// <param name="name">The tool name the model asked for.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="json">The tool call as the model wrote it, a JSON object with name and arguments.</param>
        public ToolCall(string name, Dictionary<string, JsonElement> arguments = null, string json = null)
        {
            Name = name;
            Arguments = arguments ?? new Dictionary<string, JsonElement>();
            Json = json;
        }

        /// <summary>
        /// Gets the tool name the model asked for.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets the tool call as the model wrote it, a JSON object with name and arguments.
        /// </summary>
        public string Json { get; }

        /// <summary>
        /// Gets the arguments.
        /// </summary>
        public Dictionary<string, JsonElement> Arguments { get; }

        /// <summary>
        /// Gets the files the call saved for the user.
        /// </summary>
        public List<string> OutputFiles { get; } = [];


        /// <summary>
        /// Gets the argument.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <exception cref="System.ArgumentNullException"></exception>
        public T GetArgument<T>(string name)
        {
            if (Arguments.TryGetValue(name, out var argument))
                return argument.Deserialize<T>();
            throw new ArgumentNullException(name);
        }


        /// <summary>
        /// Gets the argument or default.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="defaultValue">The default value.</param>
        public T GetArgumentOrDefault<T>(string name, T defaultValue = default)
        {
            if (Arguments.TryGetValue(name, out var argument))
            {
                return argument.Deserialize<T>();
            }
            return defaultValue;
        }


        /// <summary>
        /// Gets the name of the tool a tool call asks for, <c>null</c> when the tool call is not a JSON object with a name.
        /// </summary>
        /// <param name="json">The tool call.</param>
        public static string GetName(string json)
        {
            try
            {
                using (var document = JsonDocument.Parse(json))
                {
                    if (document.RootElement.ValueKind != JsonValueKind.Object)
                        return null;

                    var name = GetProperty(document.RootElement, "name");
                    return name.ValueKind == JsonValueKind.String ? name.GetString() : null;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }


        /// <summary>
        /// Creates a call from the tool call JSON of the model.
        /// </summary>
        /// <param name="json">The tool call, a JSON object with name and arguments.</param>
        /// <exception cref="System.Text.Json.JsonException">The arguments are not a JSON object.</exception>
        public static ToolCall Parse(string json)
        {
            using (var document = JsonDocument.Parse(json))
            {
                var arguments = GetProperty(document.RootElement, "arguments");
                if (arguments.ValueKind == JsonValueKind.String)
                    return new ToolCall(GetName(json), JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(arguments.GetString()), json);

                if (arguments.ValueKind == JsonValueKind.Undefined || arguments.ValueKind == JsonValueKind.Null)
                    return new ToolCall(GetName(json), null, json);

                if (arguments.ValueKind != JsonValueKind.Object)
                    throw new JsonException("The arguments of the tool call are not a JSON object.");

                return new ToolCall(GetName(json), arguments.Deserialize<Dictionary<string, JsonElement>>(), json);
            }
        }


        /// <summary>
        /// Gets a property of a JSON object by its name, the case of the name is ignored.
        /// </summary>
        /// <param name="element">The JSON object.</param>
        /// <param name="name">The property name.</param>
        private static JsonElement GetProperty(JsonElement element, string name)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                    return property.Value;
            }
            return default;
        }
    }
}
