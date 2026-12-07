using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace TensorStack.LlamaCpp.Tools
{
    /// <summary>
    /// A tool the model can call. A tool gives its name, description and parameters, the schema the chat templates need is built from them, and runs a call in <see cref="ExecuteAsync"/>.
    /// One instance takes every call, whatever a tool needs to run is given to its constructor.
    /// </summary>
    public abstract class ToolBase
    {
        private static readonly JsonSerializerOptions _schemaOptions = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static readonly JsonSerializerOptions _resultOptions = new JsonSerializerOptions
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() }
        };

        /// <summary>
        /// Gets the tool name, the name the model calls the tool by.
        /// </summary>
        public abstract string Name { get; }

        /// <summary>
        /// Gets the tool description, what the tool does.
        /// </summary>
        public abstract string Description { get; }

        /// <summary>
        /// Gets the instructions on when to use the tool, the model reads them after the description.
        /// </summary>
        public virtual string Instructions => null;

        /// <summary>
        /// Gets the parameters of the tool.
        /// </summary>
        public virtual IReadOnlyList<ToolParameter> Parameters => [];

        /// <summary>
        /// Gets the other names a call of the tool is accepted by, when no tool has the name and only one tool has the alias.
        /// </summary>
        public virtual IReadOnlyList<string> Aliases => [];

        /// <summary>
        /// Gets the tool schema, an OpenAI style function schema built from the name, description, instructions and parameters. Override it for a tool that has its schema already.
        /// </summary>
        public virtual string Schema => CreateSchema();

        /// <summary>
        /// Executes a call of the tool, the result is the text the model is given.
        /// </summary>
        /// <param name="call">The call with the arguments of the model.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        public abstract Task<string> ExecuteAsync(ToolCall call, CancellationToken cancellationToken = default);


        /// <summary>
        /// Gets the result.
        /// </summary>
        /// <param name="result">The result.</param>
        protected string SuccessResult(object result)
        {
            return JsonSerializer.Serialize(result, _resultOptions);
        }


        /// <summary>
        /// Error result.
        /// </summary>
        /// <param name="exception">The exception.</param>
        protected internal string ErrorResult(Exception exception)
        {
            return $"[Error] {Name} tool failed to execute, Exception: {exception.Message}";
        }


        /// <summary>
        /// Creates the schema of the tool.
        /// </summary>
        private string CreateSchema()
        {
            var properties = new JsonObject();
            var required = new JsonArray();
            foreach (var parameter in Parameters)
            {
                var property = new JsonObject();
                property["type"] = parameter.Type.ToString().ToLowerInvariant();
                if (parameter.Values != null)
                    property["enum"] = JsonSerializer.SerializeToNode(parameter.Values);
                if (!string.IsNullOrEmpty(parameter.Description))
                    property["description"] = parameter.Description;
                if (parameter.DefaultValue != null)
                    property["default"] = JsonSerializer.SerializeToNode(parameter.DefaultValue);

                properties[parameter.Name] = property;
                if (parameter.IsRequired)
                    required.Add(parameter.Name);
            }

            var parameters = new JsonObject();
            parameters["type"] = "object";
            parameters["properties"] = properties;
            if (required.Count > 0)
                parameters["required"] = required;

            var function = new JsonObject();
            function["name"] = Name;
            function["description"] = string.IsNullOrEmpty(Instructions) ? Description : $"{Description} {Instructions}";
            function["parameters"] = parameters;

            var schema = new JsonObject();
            schema["type"] = "function";
            schema["function"] = function;
            return schema.ToJsonString(_schemaOptions);
        }
    }
}
