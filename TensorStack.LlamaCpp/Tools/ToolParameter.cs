namespace TensorStack.LlamaCpp.Tools
{
    /// <summary>
    /// A parameter of a tool, one property of the parameters object in the schema the model is given.
    /// </summary>
    public sealed record ToolParameter
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ToolParameter"/> class.
        /// </summary>
        /// <param name="name">The parameter name.</param>
        /// <param name="type">The parameter type.</param>
        /// <param name="description">The description the model reads.</param>
        /// <param name="isRequired">if set to <c>true</c> the model must give the parameter.</param>
        public ToolParameter(string name, ToolParameterType type, string description, bool isRequired = false)
        {
            Name = name;
            Type = type;
            Description = description;
            IsRequired = isRequired;
        }

        public string Name { get; }
        public ToolParameterType Type { get; }
        public string Description { get; }
        public bool IsRequired { get; }
        public string[] Values { get; init; }
        public object DefaultValue { get; init; }
    }


    /// <summary>
    /// The JSON schema type of a tool parameter.
    /// </summary>
    public enum ToolParameterType
    {
        String = 0,
        Integer = 1,
        Number = 2,
        Boolean = 3,
        Array = 4,
        Object = 5
    }
}
