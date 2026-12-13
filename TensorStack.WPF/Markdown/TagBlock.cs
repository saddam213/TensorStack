using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Collections.Generic;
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
                    for (int i = 0; i < codeBlock.Lines.Count; i++)
                    {
                        var line = codeBlock.Lines.Lines[i];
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
                    WriteLines(renderer, leafBlock.Inline);
                }
            }
            renderer.WriteLine();
            if (block.Name == "User")
                renderer.WriteLine(Buttons);

            renderer.WriteLine("</div>");
        }


        /// <summary>
        /// Writes the text of a block, a paragraph for each line.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="container">The inlines of the block.</param>
        private static void WriteLines(HtmlRenderer renderer, ContainerInline container)
        {
            var isOpen = false;
            foreach (var inline in GetTextInlines(container))
            {
                if (inline is LineBreakInline)
                {
                    if (isOpen)
                        renderer.Write("</p>");

                    isOpen = false;
                    renderer.EnsureLine();
                    continue;
                }

                if (!isOpen)
                    renderer.Write("<p>");

                isOpen = true;
                if (inline is CodeInline codeInline)
                    renderer.WriteEscape(codeInline.Content);
                else
                    renderer.Write(inline);
            }

            if (isOpen)
                renderer.Write("</p>");
        }


        /// <summary>
        /// Gets the inlines without the formatting around them, a link is kept as it is.
        /// </summary>
        /// <param name="container">The inlines.</param>
        private static IEnumerable<Inline> GetTextInlines(ContainerInline container)
        {
            foreach (var inline in container)
            {
                if (inline is not ContainerInline formatting || inline is LinkInline)
                {
                    yield return inline;
                    continue;
                }

                foreach (var child in GetTextInlines(formatting))
                {
                    yield return child;
                }
            }
        }
    }
}
