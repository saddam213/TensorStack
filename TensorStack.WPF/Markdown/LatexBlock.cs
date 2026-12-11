using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using System;
using System.Text;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// A formula on lines of its own.
    /// </summary>
    public sealed class LatexBlock : LeafBlock
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="LatexBlock"/> class.
        /// </summary>
        /// <param name="parser">The parser.</param>
        public LatexBlock(BlockParser parser) : base(parser) { }

        public StringBuilder Content { get; } = new StringBuilder();
        public bool IsClosed { get; set; }
    }


    /// <summary>
    /// Reads a formula on lines of its own, from \[ to \].
    /// </summary>
    public sealed class LatexBlockParser : BlockParser
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="LatexBlockParser"/> class.
        /// </summary>
        public LatexBlockParser()
        {
            OpeningCharacters = ['\\'];
        }


        /// <summary>
        /// Opens a formula on a line that is \[ alone or a whole formula.
        /// </summary>
        /// <param name="processor">The processor.</param>
        public override BlockState TryOpen(BlockProcessor processor)
        {
            if (processor.IsCodeIndent)
                return BlockState.None;

            var line = processor.Line.ToString().TrimEnd();
            if (!line.StartsWith("\\[", StringComparison.Ordinal))
                return BlockState.None;

            var block = new LatexBlock(this)
            {
                Line = processor.LineIndex,
                Column = processor.Column,
                Span = new SourceSpan(processor.Start, processor.Line.End)
            };
            if (line.Length == 2)
            {
                processor.NewBlocks.Push(block);
                return BlockState.ContinueDiscard;
            }

            var close = LatexInlineParser.FindClose(line, 2, line.Length - 1, ']');
            if (close != line.Length - 2 || line.AsSpan(2, close - 2).IsWhiteSpace())
                return BlockState.None;

            block.Content.Append(line, 2, close - 2);
            block.IsClosed = true;
            processor.NewBlocks.Push(block);
            return BlockState.BreakDiscard;
        }


        /// <summary>
        /// Adds a line to the formula, a line ending in \] closes it and an empty line or a tag ends it unclosed.
        /// </summary>
        /// <param name="processor">The processor.</param>
        /// <param name="block">The block.</param>
        public override BlockState TryContinue(BlockProcessor processor, Block block)
        {
            if (processor.IsBlankLine || processor.CurrentChar == '<')
                return BlockState.None;

            var latexBlock = (LatexBlock)block;
            var line = processor.Line.ToString();
            var text = line.TrimEnd();
            block.UpdateSpanEnd(processor.Line.End);
            if (text.Length >= 2 && LatexInlineParser.FindClose(text, 0, text.Length - 1, ']') == text.Length - 2)
            {
                latexBlock.Content.Append(text, 0, text.Length - 2);
                latexBlock.IsClosed = true;
                return BlockState.BreakDiscard;
            }

            latexBlock.Content.Append(line).Append('\n');
            return BlockState.ContinueDiscard;
        }
    }


    /// <summary>
    /// Renders a formula on lines of its own, one without its closing \] is shown as written.
    /// </summary>
    public sealed class LatexBlockRenderer : HtmlObjectRenderer<LatexBlock>
    {
        /// <summary>
        /// Writes the formula.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="block">The formula.</param>
        protected override void Write(HtmlRenderer renderer, LatexBlock block)
        {
            renderer.EnsureLine();
            if (block.IsClosed)
            {
                renderer.Write("<div class=\"math\">\\[");
                renderer.WriteEscape(block.Content.ToString());
                renderer.WriteLine("\\]</div>");
                return;
            }

            renderer.Write("<p class=\"math-pending\">\\[\n");
            renderer.WriteEscape(block.Content.ToString().TrimEnd());
            renderer.WriteLine("</p>");
        }
    }
}
