using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax.Inlines;
using System.Net;
using TensorStack.WPF.Resources;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// Shows links to local files as file cards.
    /// </summary>
    public sealed class FileLinkExtension : IMarkdownExtension
    {
        /// <summary>
        /// Setups the specified pipeline.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        public void Setup(MarkdownPipelineBuilder pipeline) { }


        /// <summary>
        /// Setups the specified pipeline, the link renderer is replaced by the file link renderer.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="renderer">The renderer.</param>
        public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
        {
            if (renderer is not HtmlRenderer htmlRenderer || htmlRenderer.ObjectRenderers.Contains<FileLinkRenderer>())
                return;

            var defaultRenderer = htmlRenderer.ObjectRenderers.Find<LinkInlineRenderer>();
            if (defaultRenderer != null)
                htmlRenderer.ObjectRenderers.Remove(defaultRenderer);

            htmlRenderer.ObjectRenderers.Add(new FileLinkRenderer());
        }
    }


    /// <summary>
    /// Renders a link to a local file as a file card: the link, which shows the file in its folder, and buttons that copy its path and open it. Every other link is rendered as usual.
    /// </summary>
    public sealed class FileLinkRenderer : LinkInlineRenderer
    {
        public const string CardOpen = "<span class=\"file-card\">";
        public const string CardClose = "</span>";
        public static readonly string Buttons = $"<span class=\"file-actions\"><button class=\"file-action file-copy\" title=\"{WebUtility.HtmlEncode(Default.CopyPath)}\">{MarkdownIcons.Copy}</button><button class=\"file-action file-open\" title=\"{WebUtility.HtmlEncode(Default.Open)}\">{MarkdownIcons.Open}</button></span>";

        /// <summary>
        /// Writes the link.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="link">The link.</param>
        protected override void Write(HtmlRenderer renderer, LinkInline link)
        {
            var url = link.GetDynamicUrl?.Invoke() ?? link.Url;
            if (link.IsImage || !renderer.EnableHtmlForInline || !MarkdownConverter.IsFileUrl(url))
            {
                base.Write(renderer, link);
                return;
            }

            if (!MarkdownConverter.TryGetFileName(url, out var name))
            {
                renderer.WriteChildren(link);
                return;
            }

            link.Clear();
            link.AppendChild(new LiteralInline(name));
            renderer.Write(CardOpen);
            base.Write(renderer, link);
            renderer.Write(Buttons);
            renderer.Write(CardClose);
        }
    }
}
