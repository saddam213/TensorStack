using System;

namespace TensorStack.LLM.Common
{
    /// <summary>
    /// Finds the prompt template of a model from its template name.
    /// </summary>
    public static class PromptTemplates
    {
        // Longer names first, a name is matched by its start
        private static readonly PromptTemplate[] _templates =
        [
            PromptTemplate.Qwen30, PromptTemplate.Qwen35, PromptTemplate.Qwen36, PromptTemplate.Qwen38, PromptTemplate.Qwen4,
            PromptTemplate.Gemma4, PromptTemplate.Granite42, PromptTemplate.Nemotron35, PromptTemplate.LFM3, PromptTemplate.GptOss,
            PromptTemplate.MuseGlimmer, PromptTemplate.Inkling2, PromptTemplate.Mistral4
        ];


        /// <summary>
        /// Gets the prompt template a template name starts with, e.g. Qwen35 for Qwen35_IT.
        /// </summary>
        /// <param name="templateName">The template name of the model.</param>
        /// <param name="template">The prompt template.</param>
        /// <returns><c>true</c> when the name starts with a prompt template.</returns>
        public static bool TryGetTemplate(string templateName, out PromptTemplate template)
        {
            template = default;
            if (string.IsNullOrEmpty(templateName))
                return false;

            foreach (var candidate in _templates)
            {
                if (templateName.StartsWith(candidate.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    template = candidate;
                    return true;
                }
            }
            return false;
        }
    }
}
