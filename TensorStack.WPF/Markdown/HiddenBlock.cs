using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace TensorStack.WPF.Services
{
    public sealed class HiddenBlock : ContainerBlock
    {
        public HiddenBlock(BlockParser parser, string name, string closeTag) : base(parser)
        {
            Name = name;
            CloseTag = closeTag;
            ClassName = $"message-{Name.ToLowerInvariant()}";
        }

        public string Name { get; }
        public string CloseTag { get; }
        public string ClassName { get; }
    }


    public sealed class HiddenBlockRenderer : HtmlObjectRenderer<HiddenBlock>
    {
        protected override void Write(HtmlRenderer renderer, HiddenBlock block)
        {
            WriteBlock(renderer, block);
        }

        public static void WriteBlock(HtmlRenderer renderer, HiddenBlock block)
        {
            renderer.WriteLine($"<div class=\"{block.ClassName}\">");
            renderer.WriteChildren(block);
            renderer.WriteLine("</div>");
        }
    }
}
