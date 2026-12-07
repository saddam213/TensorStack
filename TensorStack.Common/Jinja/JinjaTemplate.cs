using System.Collections.Generic;

namespace TensorStack.Common.Jinja
{
    /// <summary>
    /// A parsed Jinja template. It is rendered the way Hugging Face transformers renders a chat template: with trim_blocks and lstrip_blocks, and with the raise_exception and strftime_now functions.
    /// </summary>
    public sealed class JinjaTemplate
    {
        private readonly IReadOnlyList<JinjaNode> _nodes;

        /// <summary>
        /// Initializes a new instance of the <see cref="JinjaTemplate"/> class.
        /// </summary>
        /// <param name="nodes">The nodes of the template.</param>
        private JinjaTemplate(IReadOnlyList<JinjaNode> nodes)
        {
            _nodes = nodes;
        }


        /// <summary>
        /// Parses a template, a template is parsed once and can be rendered many times.
        /// </summary>
        /// <param name="source">The template source.</param>
        /// <exception cref="JinjaException">The template is not valid or uses syntax that is not supported.</exception>
        public static JinjaTemplate Parse(string source)
        {
            return new JinjaTemplate(JinjaParser.Parse(source));
        }


        /// <summary>
        /// Renders the template.
        /// </summary>
        /// <param name="context">The variables the template is rendered with.</param>
        /// <exception cref="JinjaException">The template failed or raised an exception.</exception>
        public string Render(IReadOnlyDictionary<string, JinjaValue> context)
        {
            return new JinjaInterpreter(context).Render(_nodes);
        }
    }
}
