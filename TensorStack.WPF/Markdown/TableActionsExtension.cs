using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Renderers;
using System.Net;
using TensorStack.WPF.Resources;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// Gives tables copy and save buttons and lets a wide table scroll.
    /// </summary>
    public sealed class TableActionsExtension : IMarkdownExtension
    {
        /// <summary>
        /// Setups the specified pipeline.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        public void Setup(MarkdownPipelineBuilder pipeline) { }


        /// <summary>
        /// Setups the specified pipeline, the table renderer is replaced by the table actions renderer.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="renderer">The renderer.</param>
        public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
        {
            if (renderer is not HtmlRenderer htmlRenderer || htmlRenderer.ObjectRenderers.Contains<TableActionsRenderer>())
                return;

            var defaultRenderer = htmlRenderer.ObjectRenderers.Find<HtmlTableRenderer>();
            if (defaultRenderer != null)
                htmlRenderer.ObjectRenderers.Remove(defaultRenderer);

            htmlRenderer.ObjectRenderers.Add(new TableActionsRenderer());
        }
    }


    /// <summary>
    /// Renders a table inside a scrolling block with buttons that copy it and save it as CSV.
    /// </summary>
    public sealed class TableActionsRenderer : HtmlTableRenderer
    {
        public static readonly string Buttons = $"<div class=\"code-actions\"><button class=\"code-action save-table\" title=\"{WebUtility.HtmlEncode(Default.SaveAs)}\">{MarkdownIcons.Save}</button><button class=\"code-action copy-table\" title=\"{WebUtility.HtmlEncode(Default.Copy)}\">{MarkdownIcons.Copy}</button></div>";

        /// <summary>
        /// Writes the table.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="table">The table.</param>
        protected override void Write(HtmlRenderer renderer, Table table)
        {
            if (!renderer.EnableHtmlForBlock)
            {
                base.Write(renderer, table);
                return;
            }

            renderer.EnsureLine();
            renderer.WriteLine("<div class=\"table-block\">");
            renderer.WriteLine("<div class=\"table-content\">");
            base.Write(renderer, table);
            renderer.EnsureLine();
            renderer.WriteLine("</div>");
            renderer.WriteLine(Buttons);
            renderer.WriteLine("</div>");
        }
    }
}
