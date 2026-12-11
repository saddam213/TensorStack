using Markdig;
using Markdig.Renderers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Linq;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// Removes everything from the parsed document that could load remote content or run script.
    /// </summary>
    public sealed class SanitizeExtension : IMarkdownExtension
    {
        /// <summary>
        /// Setups the specified pipeline.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        public void Setup(MarkdownPipelineBuilder pipeline)
        {
            pipeline.DocumentProcessed -= SanitizeDocument;
            pipeline.DocumentProcessed += SanitizeDocument;
        }


        /// <summary>
        /// Setups the specified pipeline.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="renderer">The renderer.</param>
        public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer) { }


        /// <summary>
        /// Sanitizes the links and images of the document.
        /// </summary>
        /// <param name="document">The document.</param>
        private static void SanitizeDocument(MarkdownDocument document)
        {
            foreach (var link in document.Descendants<LinkInline>().ToList())
            {
                var url = link.GetDynamicUrl?.Invoke() ?? link.Url;
                link.GetDynamicUrl = null;
                link.Url = url;

                // Local media
                if (link.IsImage && (MarkdownConverter.IsResourceUrl(url) || MarkdownConverter.IsFileUrl(url)))
                    continue;

                if (!link.IsImage && MarkdownConverter.IsFileUrl(url))
                    continue;

                // Web links, a remote image is shown as a link so nothing is fetched
                if (MarkdownConverter.IsExternalUrl(url))
                {
                    if (link.IsImage)
                    {
                        link.IsImage = false;
                        if (link.FirstChild == null)
                            link.AppendChild(new LiteralInline(url));
                    }
                    continue;
                }

                // Anything else is reduced to its text
                var text = link.FirstChild;
                if (text is LiteralInline && text.NextSibling == null)
                {
                    text.Remove();
                    link.ReplaceBy(text, false);
                    continue;
                }
                link.ReplaceBy(new ContainerInline(), true);
            }

            foreach (var autolink in document.Descendants<AutolinkInline>().ToList())
            {
                if (!autolink.IsEmail && MarkdownConverter.IsExternalUrl(autolink.Url))
                    continue;

                autolink.ReplaceBy(new LiteralInline(autolink.Url ?? string.Empty), false);
            }
        }
    }
}
