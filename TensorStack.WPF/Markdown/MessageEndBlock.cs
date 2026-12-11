using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using System.Net;
using TensorStack.WPF.Resources;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// The end of an assistant message, where its copy and retry buttons are shown.
    /// </summary>
    public sealed class MessageEndBlock : LeafBlock
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="MessageEndBlock"/> class.
        /// </summary>
        /// <param name="parser">The parser.</param>
        public MessageEndBlock(BlockParser parser) : base(parser) { }
    }


    /// <summary>
    /// Renders the buttons at the end of an assistant message.
    /// </summary>
    public sealed class MessageEndBlockRenderer : HtmlObjectRenderer<MessageEndBlock>
    {
        public static readonly string Buttons = $"<div class=\"message-actions message-end\"><button class=\"message-action\" data-action=\"copy\" title=\"{WebUtility.HtmlEncode(Default.Copy)}\">{MarkdownIcons.Copy}</button><button class=\"message-action\" data-action=\"retry\" title=\"{WebUtility.HtmlEncode(Default.Retry)}\">{MarkdownIcons.Retry}</button></div>";

        /// <summary>
        /// Writes the buttons.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="block">The block.</param>
        protected override void Write(HtmlRenderer renderer, MessageEndBlock block)
        {
            renderer.EnsureLine();
            renderer.WriteLine(Buttons);
        }
    }
}
