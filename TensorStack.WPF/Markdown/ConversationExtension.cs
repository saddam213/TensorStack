using Markdig;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Syntax;
using System;
using TensorStack.WPF.Resources;

namespace TensorStack.WPF.Services
{
    public sealed class ConversationExtension : IMarkdownExtension
    {
        public void Setup(MarkdownPipelineBuilder pipeline)
        {
            if (!pipeline.BlockParsers.Contains<ConversationBlockParser>())
                pipeline.BlockParsers.Insert(0, new ConversationBlockParser());
        }

        public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
        {
            if (renderer is HtmlRenderer htmlRenderer)
            {
                if (!htmlRenderer.ObjectRenderers.Contains<TagBlockRenderer>())
                    htmlRenderer.ObjectRenderers.Add(new TagBlockRenderer());
                if (!htmlRenderer.ObjectRenderers.Contains<ThinkBlockRenderer>())
                    htmlRenderer.ObjectRenderers.Add(new ThinkBlockRenderer());
                if (!htmlRenderer.ObjectRenderers.Contains<HiddenBlockRenderer>())
                    htmlRenderer.ObjectRenderers.Add(new HiddenBlockRenderer());
                if (!htmlRenderer.ObjectRenderers.Contains<MessageEndBlockRenderer>())
                    htmlRenderer.ObjectRenderers.Add(new MessageEndBlockRenderer());
            }
        }
    }


    public sealed class ConversationBlockParser : BlockParser
    {
        private const string ThinkClose = "</think>";
        private readonly string[] _stripTags;

        public ConversationBlockParser()
        {
            OpeningCharacters = ['<'];
            _stripTags = ["<assistant>", "</assistant>"];
        }

        public override BlockState TryOpen(BlockProcessor processor)
        {
            if (processor.Line.Match("<think>"))
            {
                processor.NewBlocks.Push(new ThinkBlock(this, $"{Default.Thinking}...", ThinkClose) { Span = new SourceSpan(processor.Start, processor.Line.End) });
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }
            if (processor.Line.Match("<user>"))
            {
                processor.NewBlocks.Push(new TagBlock(this, "User", "</user>") { Span = new SourceSpan(processor.Start, processor.Line.End) });
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }
            if (processor.Line.Match("<system>"))
            {
                processor.NewBlocks.Push(new HiddenBlock(this, "System", "</system>") { Span = new SourceSpan(processor.Start, processor.Line.End) });
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }
            if (processor.Line.Match("<context>"))
            {
                processor.NewBlocks.Push(new HiddenBlock(this, "Context", "</context>") { Span = new SourceSpan(processor.Start, processor.Line.End) });
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }
            if (processor.Line.Match("<tool_call>"))
            {
                processor.NewBlocks.Push(new ThinkBlock(this, $"{Default.ToolCall}...", "</tool_call>") { IsToolCall = true, Span = new SourceSpan(processor.Start, processor.Line.End) });
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }

            if (processor.Line.Match("</assistant>") && processor.CurrentContainer is MarkdownDocument)
            {
                processor.NewBlocks.Push(new MessageEndBlock(this) { Line = processor.LineIndex, Column = processor.Column, Span = new SourceSpan(processor.Start, processor.Line.End) });
                return BlockState.BreakDiscard;
            }

            foreach (var stripTags in _stripTags)
            {
                if (processor.Line.Match(stripTags))
                {
                    processor.GoToColumn(processor.Line.End + 1);
                    return BlockState.None;
                }
            }

            if (processor.Line.AsSpan().Trim().SequenceEqual(ThinkClose))
                processor.GoToColumn(processor.Line.End + 1);

            return BlockState.None;
        }


        public override BlockState TryContinue(BlockProcessor processor, Block block)
        {
            if (block is ThinkBlock thinkBlock && processor.Line.Match(thinkBlock.CloseTag))
            {
                thinkBlock.IsClosed = true;
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.BreakDiscard;
            }
            if (block is ThinkBlock toolBlock && toolBlock.IsToolCall)
                toolBlock.AddToolLine(processor.Line.ToString());

            if (block is TagBlock tagblock && processor.Line.Match(tagblock.CloseTag))
            {
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.BreakDiscard;
            }
            if (block is HiddenBlock hiddenBlock && processor.Line.Match(hiddenBlock.CloseTag))
            {
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.BreakDiscard;
            }
            return BlockState.Continue;
        }
    }
}
