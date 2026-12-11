using Markdig;
using Markdig.Extensions.Mathematics;
using Markdig.Parsers.Inlines;
using Markdig.Renderers;
using Markdig.Renderers.Html;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// Reads LaTeX formulas written as \( \) and \[ \], the page typesets them.
    /// </summary>
    public sealed class LatexExtension : IMarkdownExtension
    {
        /// <summary>
        /// Adds the formula parsers.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        public void Setup(MarkdownPipelineBuilder pipeline)
        {
            if (!pipeline.BlockParsers.Contains<LatexBlockParser>())
                pipeline.BlockParsers.Insert(0, new LatexBlockParser());

            if (!pipeline.InlineParsers.Contains<LatexInlineParser>())
                pipeline.InlineParsers.InsertBefore<EscapeInlineParser>(new LatexInlineParser());
        }


        /// <summary>
        /// Adds the formula renderers.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="renderer">The renderer.</param>
        public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
        {
            if (renderer is not HtmlRenderer htmlRenderer)
                return;

            if (!htmlRenderer.ObjectRenderers.Contains<LatexBlockRenderer>())
                htmlRenderer.ObjectRenderers.Add(new LatexBlockRenderer());
            if (!htmlRenderer.ObjectRenderers.Contains<LatexInlineRenderer>())
                htmlRenderer.ObjectRenderers.Add(new LatexInlineRenderer());
            if (htmlRenderer.ObjectRenderers.Contains<DollarMathInlineRenderer>())
                return;

            var defaultRenderer = htmlRenderer.ObjectRenderers.Find<HtmlMathInlineRenderer>();
            if (defaultRenderer != null)
                htmlRenderer.ObjectRenderers.Remove(defaultRenderer);

            htmlRenderer.ObjectRenderers.Add(new DollarMathInlineRenderer());
        }
    }


    /// <summary>
    /// Renders a formula written between dollar signs, $$ inside a line is a display formula.
    /// </summary>
    public sealed class DollarMathInlineRenderer : HtmlObjectRenderer<MathInline>
    {
        /// <summary>
        /// Writes the formula.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="inline">The formula.</param>
        protected override void Write(HtmlRenderer renderer, MathInline inline)
        {
            if (!renderer.EnableHtmlForInline)
            {
                renderer.WriteEscape(inline.Content);
                return;
            }

            var isDisplay = inline.DelimiterCount > 1;
            renderer.Write(isDisplay ? "<span class=\"math math-block\">\\[" : "<span class=\"math\">\\(");
            renderer.WriteEscape(inline.Content);
            renderer.Write(isDisplay ? "\\]" : "\\)");
            renderer.Write("</span>");
        }
    }
}
