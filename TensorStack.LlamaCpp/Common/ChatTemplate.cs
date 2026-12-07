using System;
using System.Collections.Generic;
using System.IO;
using TensorStack.Common.Jinja;

namespace TensorStack.LlamaCpp.Common
{
    /// <summary>
    /// The chat template of a model family, the Jinja file named after the template in the Models folder of the family. The files are built into the assembly under their file name, a template is parsed once when the model is loaded.
    /// </summary>
    internal sealed class ChatTemplate
    {
        private readonly PromptTemplate _name;
        private readonly JinjaTemplate _template;

        /// <summary>
        /// Initializes a new instance of the <see cref="ChatTemplate"/> class.
        /// </summary>
        /// <param name="template">The template.</param>
        /// <exception cref="System.NotSupportedException">The template has no chat template file.</exception>
        /// <exception cref="System.Exception">The chat template file is not valid.</exception>
        public ChatTemplate(PromptTemplate template)
        {
            _name = template;
            using (var stream = typeof(ChatTemplate).Assembly.GetManifestResourceStream($"{template}.jinja"))
            {
                if (stream == null)
                    throw new NotSupportedException($"Prompt template '{template}' has no chat template.");

                using (var reader = new StreamReader(stream))
                {
                    try
                    {
                        _template = JinjaTemplate.Parse(reader.ReadToEnd());
                    }
                    catch (JinjaException ex)
                    {
                        throw new Exception($"The {template} chat template is not valid: {ex.Message}", ex);
                    }
                }
            }
        }


        /// <summary>
        /// Renders the prompt.
        /// </summary>
        /// <param name="context">The variables the template is rendered with: the messages, the tools and the options of the family.</param>
        /// <exception cref="System.Exception">The template can not format the conversation.</exception>
        public string Render(IReadOnlyDictionary<string, JinjaValue> context)
        {
            try
            {
                return _template.Render(context);
            }
            catch (JinjaException ex)
            {
                throw new Exception($"The {_name} chat template can not format the conversation: {ex.Message}", ex);
            }
        }
    }
}
