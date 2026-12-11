using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System;
using System.Buffers;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// A formula inside a line of text.
    /// </summary>
    public sealed class LatexInline : LeafInline
    {
        public string Content { get; init; }
        public bool IsDisplay { get; init; }
    }


    /// <summary>
    /// Reads a formula inside a line of text, \( \) or \[ \].
    /// </summary>
    public sealed class LatexInlineParser : InlineParser
    {
        private static readonly SearchValues<char> _citationChars = SearchValues.Create("0123456789, ");

        /// <summary>
        /// Initializes a new instance of the <see cref="LatexInlineParser"/> class.
        /// </summary>
        public LatexInlineParser()
        {
            OpeningCharacters = ['\\'];
        }


        /// <summary>
        /// Reads a formula at the current position.
        /// </summary>
        /// <param name="processor">The processor.</param>
        /// <param name="slice">The text.</param>
        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            var open = slice.PeekChar();
            if (open != '(' && open != '[')
                return false;

            var start = slice.Start + 2;
            var close = FindClose(slice.Text, start, slice.End, open == '(' ? ')' : ']');
            if (close < 0 || slice.Text.AsSpan(start, close - start).IsWhiteSpace())
                return false;

            if (open == '[' && !slice.Text.AsSpan(start, close - start).ContainsAnyExcept(_citationChars))
                return false;

            processor.Inline = new LatexInline
            {
                Content = slice.Text.Substring(start, close - start),
                IsDisplay = open == '[',
                Span = new SourceSpan(processor.GetSourcePosition(slice.Start, out var line, out var column), processor.GetSourcePosition(close + 1)),
                Line = line,
                Column = column
            };
            slice.Start = close + 2;
            return true;
        }


        /// <summary>
        /// Finds the closing delimiter of a formula.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="start">The first character of the formula.</param>
        /// <param name="end">The last character to look at.</param>
        /// <param name="close">The closing bracket.</param>
        /// <returns>The offset of the backslash of the delimiter, -1 if there is none.</returns>
        internal static int FindClose(string text, int start, int end, char close)
        {
            for (var i = start; i < end; i++)
            {
                if (text[i] != '\\')
                    continue;

                if (text[i + 1] == close)
                    return i;

                i++;
            }
            return -1;
        }
    }


    /// <summary>
    /// Renders a formula inside a line of text.
    /// </summary>
    public sealed class LatexInlineRenderer : HtmlObjectRenderer<LatexInline>
    {
        /// <summary>
        /// Writes the formula.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="inline">The formula.</param>
        protected override void Write(HtmlRenderer renderer, LatexInline inline)
        {
            if (!renderer.EnableHtmlForInline)
            {
                renderer.WriteEscape(inline.Content);
                return;
            }

            renderer.Write(inline.IsDisplay ? "<span class=\"math math-block\">\\[" : "<span class=\"math\">\\(");
            renderer.WriteEscape(inline.Content);
            renderer.Write(inline.IsDisplay ? "\\]" : "\\)");
            renderer.Write("</span>");
        }
    }
}
