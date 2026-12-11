using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Net;
using TensorStack.WPF.Resources;

namespace TensorStack.WPF.Services
{
    public sealed class TagBlock : ContainerBlock
    {
        public TagBlock(BlockParser parser, string name, string closeTag) : base(parser)
        {
            Name = name;
            CloseTag = closeTag;
            ClassName = $"message-{Name.ToLowerInvariant()}";
        }

        public string Name { get; }
        public string CloseTag { get; }
        public string ClassName { get; }
    }


    public sealed class TagBlockRenderer : HtmlObjectRenderer<TagBlock>
    {
        public static readonly string Buttons = $"<div class=\"message-actions\"><button class=\"message-action\" data-action=\"edit\" title=\"{WebUtility.HtmlEncode(Default.Edit)}\">{MarkdownIcons.Edit}</button></div>";

        protected override void Write(HtmlRenderer renderer, TagBlock block)
        {
            Block lastProcessedBlock = null;
            renderer.WriteLine($"<div class=\"{block.ClassName}\">");
            foreach (var subBlock in block.Descendants<Block>())
            {
                if (subBlock is HiddenBlock hiddenBlock)
                {
                    HiddenBlockRenderer.WriteBlock(renderer, hiddenBlock);
                    continue;
                }

                if (subBlock.Parent is HiddenBlock)
                    continue;

                if (subBlock is LatexBlock latexBlock)
                {
                    lastProcessedBlock = subBlock;
                    renderer.Write(latexBlock);
                    continue;
                }

                if (subBlock is CodeBlock codeBlock)
                {
                    if (lastProcessedBlock != null)
                        renderer.EnsureLine();

                    lastProcessedBlock = subBlock;
                    foreach (var line in codeBlock.Lines.Lines)
                    {
                        if (line.Slice.Length > 0)
                        {
                            renderer.WriteEscape(line.Slice);
                            if (line.NewLine != Markdig.Helpers.NewLine.None)
                                renderer.EnsureLine();
                        }
                    }
                    continue;
                }

                if (subBlock is LeafBlock leafBlock && leafBlock.Inline != null)
                {
                    if (lastProcessedBlock != null && lastProcessedBlock != subBlock)
                        renderer.EnsureLine();

                    lastProcessedBlock = subBlock;
                    Inline inline = leafBlock.Inline;
                    while (inline != null)
                    {
                        RenderInlineFiltered(renderer, inline);
                        inline = inline.NextSibling;
                    }
                }
            }
            renderer.WriteLine();
            if (block.Name == "User")
                renderer.WriteLine(Buttons);

            renderer.WriteLine("</div>");
        }


        private static void RenderInlineFiltered(HtmlRenderer renderer, Inline inline)
        {
            switch (inline)
            {
                case LiteralInline:
                    renderer.Write(inline);
                    break;
                case LinkInline:
                case AutolinkInline:
                    renderer.Write(inline);
                    break;
                case CodeInline codeInline:
                    renderer.WriteEscape(codeInline.Content);
                    break;
                case LineBreakInline:
                    renderer.EnsureLine();
                    break;
                case ContainerInline container:
                    var child = container.FirstChild;
                    bool isOpen = false;
                    while (child != null)
                    {
                        if (IsTextInline(child) && !isOpen)
                        {
                            isOpen = true;
                            renderer.Write("<p>");
                        }
                        RenderInlineFiltered(renderer, child);
                        child = child.NextSibling;
                        if (!IsTextInline(child) && isOpen)
                        {
                            isOpen = false;
                            renderer.Write("</p>");
                        }
                    }
                    break;
                default:
                    renderer.Write(inline);
                    break;
            }
        }


        /// <summary>
        /// Determines whether the inline is text that belongs in the current paragraph, such as a literal, typographic quote or entity.
        /// </summary>
        /// <param name="inline">The inline.</param>
        private static bool IsTextInline(Inline inline)
        {
            return inline is LeafInline
                && inline is not CodeInline
                && inline is not LineBreakInline
                && inline is not AutolinkInline;
        }
    }
}
