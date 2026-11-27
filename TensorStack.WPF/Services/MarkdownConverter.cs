using ColorCode;
using Markdig;
using Markdig.Extensions.MediaLinks;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Windows.Media;
using TensorStack.WPF.Resources;

namespace TensorStack.WPF.Services
{
    public static class MarkdownConverter
    {
        private static readonly MarkdownPipeline _pipeline;
        private static readonly HtmlClassFormatter _formatter;
        private static readonly string _htmlStyleSheet;
        private static readonly string _htmlJavascript;
        private static readonly Dictionary<string, string> _resourceContentTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            // Images
            { ".png", "image/png" },
            { ".jpg", "image/jpeg" },
            { ".jpeg", "image/jpeg" },
            { ".gif", "image/gif" },
            { ".webp", "image/webp" },
            { ".bmp", "image/bmp" },
            { ".tif", "image/tiff" },
            { ".tiff", "image/tiff" },
            { ".ico", "image/x-icon" },

            // Audio
            { ".mp3", "audio/mpeg" },
            { ".wav", "audio/wav" },
            { ".ogg", "audio/ogg" },
            { ".aac", "audio/aac" },
            { ".m4a", "audio/mp4" },
            { ".flac", "audio/flac" },

            // Video
            { ".mp4", "video/mp4" },
            { ".webm", "video/webm" },
            { ".ogv", "video/ogg" },
            { ".mov", "video/quicktime" },
            { ".mkv", "video/x-matroska" }
        };

        /// <summary>
        /// The host that local media files are served from inside the markdown page.
        /// </summary>
        public const string ResourceHost = "https://resource.amuse/";

        /// <summary>
        /// Initializes static members of the <see cref="MarkdownConverter"/> class.
        /// </summary>
        static MarkdownConverter()
        {
            _htmlStyleSheet = Common.GetEmbeddedResource("TensorStack.WPF.Controls.MarkdownElement.css");
            _htmlJavascript = Common.GetEmbeddedResource("TensorStack.WPF.Controls.MarkdownElement.js");
            _formatter = new HtmlClassFormatter();

            // Local video/audio tags only, no embedded players from remote hosts
            var mediaOptions = new MediaOptions();
            mediaOptions.Hosts.Clear();

            // The advanced extensions without GenericAttributes, AutoIdentifiers, CustomContainers and Diagrams
            // Those let the content set attributes, ids and classes on the generated HTML
            _pipeline = new MarkdownPipelineBuilder()
                .UseAlertBlocks()
                .UseAbbreviations()
                .UseCitations()
                .UseDefinitionLists()
                .UseEmphasisExtras()
                .UseFigures()
                .UseFooters()
                .UseFootnotes()
                .UseGridTables()
                .UseMathematics()
                .UseMediaLinks(mediaOptions)
                .UsePipeTables()
                .UseListExtras()
                .UseTaskLists()
                .UseAutoLinks()
                .DisableHtml()
                .UseSmartyPants()
                .UseEmojiAndSmiley()
                .UseSoftlineBreakAsHardlineBreak()
                .Use(new ConversationExtension())
                .Use(new ColorCodeExtension(_formatter))
                .Use(new SanitizeExtension())
                .Build();
        }


        /// <summary>
        /// Builds an HTML page with styles and scripts.
        /// </summary>
        /// <param name="markdown">The markdown.</param>
        /// <param name="fontSize">Size of the font.</param>
        /// <param name="fontFamily">The font family.</param>
        /// <param name="isThinkingVisible">if set to <c>true</c> [is thinking visible].</param>
        public static string BuildHtml(string markdown, double fontSize, FontFamily fontFamily, bool isThinkingVisible)
        {
            var htmlBody = BuildBody(markdown, isThinkingVisible);
            return FormatHtmlPage(htmlBody, fontSize, fontFamily);
        }


        /// <summary>
        /// Builds an empty HTML page with styles and scripts ready for streaming updates
        /// </summary>
        /// <param name="fontSize">Size of the font.</param>
        /// <param name="fontFamily">The font family.</param>
        public static string BuildEmptyHtml(double fontSize, FontFamily fontFamily)
        {
            return FormatHtmlPage(string.Empty, fontSize, fontFamily);
        }


        /// <summary>
        /// Builds an HTML page without styles and scripts.
        /// </summary>
        /// <param name="markdown">The markdown.</param>
        public static string BuildCleanHtml(string markdown)
        {
            var bodyContent = BuildBody(markdown, true);
            if (bodyContent.Contains(ColorCodeBlockRenderer.Button))
                bodyContent = bodyContent.Replace(ColorCodeBlockRenderer.Button, string.Empty);

            return FormatCleanHtmlPage(bodyContent);
        }


        /// <summary>
        /// Builds an HTML body.
        /// </summary>
        /// <param name="markdown">The markdown.</param>
        /// <param name="isThinkingVisible">if set to <c>true</c> [is thinking visible].</param>
        public static string BuildBody(string markdown, bool isThinkingVisible)
        {
            if (string.IsNullOrEmpty(markdown))
                return string.Empty;

            var markdownHtml = Markdown.ToHtml(markdown, _pipeline);
            if (isThinkingVisible && markdownHtml.Contains(ThinkBlockRenderer.ContainerClosed))
                markdownHtml = markdownHtml.Replace(ThinkBlockRenderer.ContainerClosed, ThinkBlockRenderer.ContainerOpened);

            return markdownHtml;
        }


        /// <summary>
        /// Formats an HTML page with styles and scripts.
        /// </summary>
        /// <param name="bodyContent">Content of the body.</param>
        /// <param name="fontSize">Size of the font.</param>
        /// <param name="fontFamily">The font family.</param>
        public static string FormatHtmlPage(ReadOnlySpan<char> bodyContent, double fontSize, FontFamily fontFamily)
        {
            // Only the page script (nonce) may run, only local media may load, nothing else
            var scriptNonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var fontSizeValue = fontSize.ToString(CultureInfo.InvariantCulture);
            var themeClass = ThemeDictionary.Theme == ThemeType.Light ? "theme-light" : "theme-dark";
            return $$"""
            <!DOCTYPE html>
            <html class="{{themeClass}}">
                <head>
                    <meta charset="UTF-8">
                    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src {{ResourceHost}}; media-src {{ResourceHost}}; style-src 'unsafe-inline'; script-src 'nonce-{{scriptNonce}}'; base-uri 'none'; form-action 'none'">
                    <script nonce="{{scriptNonce}}">
                        {{_htmlJavascript}}
                    </script>
                    <style>
                        body,p,span,pre,li,th,td {
                            font-size:{{fontSizeValue}}px;
                            font-family:"{{fontFamily.Source}}";
                        }
                        {{_htmlStyleSheet}}
                    </style>
                </head>
                <body>
                    {{bodyContent}}
                </body>
            </html>
            """;
        }


        /// <summary>
        /// Formats an HTML page without styles and scripts.
        /// </summary>
        /// <param name="bodyContent">Content of the body.</param>
        public static string FormatCleanHtmlPage(ReadOnlySpan<char> bodyContent)
        {
            return $$"""
            <!DOCTYPE html>
            <html>
                <head>
                    <meta charset="UTF-8">
                    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src * data:; media-src *; style-src 'unsafe-inline'">
                </head>
                <body>
                    {{bodyContent}}
                </body>
            </html>
            """;
        }


        /// <summary>
        /// Gets the URL a local media file is served from inside the markdown page.
        /// </summary>
        /// <param name="filename">The filename.</param>
        /// <returns>The URL, or <c>null</c> if the file is not a local media file.</returns>
        public static string GetResourceUrl(string filename)
        {
            if (!IsResourceFile(filename))
                return null;

            return ResourceHost + Uri.EscapeDataString(filename);
        }


        /// <summary>
        /// Gets the local media file a resource URL points to.
        /// </summary>
        /// <param name="url">The URL.</param>
        /// <param name="filename">The filename.</param>
        /// <returns><c>true</c> if the URL points to a local media file; otherwise, <c>false</c>.</returns>
        public static bool TryGetResourcePath(string url, out string filename)
        {
            filename = null;
            if (!IsResourceUrl(url))
                return false;

            try
            {
                var path = url[ResourceHost.Length..];
                var pathEnd = path.IndexOfAny(['?', '#']);
                if (pathEnd >= 0)
                    path = path[..pathEnd];

                path = Uri.UnescapeDataString(path);
                if (!IsResourceFile(path))
                    return false;

                filename = Path.GetFullPath(path);
                return IsResourceFile(filename);
            }
            catch (Exception)
            {
                filename = null;
                return false;
            }
        }


        /// <summary>
        /// Gets the content type of a local media file.
        /// </summary>
        /// <param name="filename">The filename.</param>
        public static string GetResourceContentType(string filename)
        {
            return _resourceContentTypes.TryGetValue(Path.GetExtension(filename), out var contentType)
                ? contentType
                : "application/octet-stream";
        }


        /// <summary>
        /// Determines whether the URL is served by the local media host.
        /// </summary>
        /// <param name="url">The URL.</param>
        internal static bool IsResourceUrl(string url)
        {
            return !string.IsNullOrEmpty(url) && url.StartsWith(ResourceHost, StringComparison.OrdinalIgnoreCase);
        }


        /// <summary>
        /// Determines whether the URL is an absolute web link.
        /// </summary>
        /// <param name="url">The URL.</param>
        internal static bool IsExternalUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || IsResourceUrl(url))
                return false;

            return Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
        }


        /// <summary>
        /// Determines whether the file is a media file on a local drive.
        /// </summary>
        /// <param name="filename">The filename.</param>
        private static bool IsResourceFile(string filename)
        {
            if (string.IsNullOrWhiteSpace(filename) || filename.Length < 4)
                return false;

            // Drive letter paths only, no UNC, device or relative paths
            if (!char.IsAsciiLetter(filename[0]) || filename[1] != ':' || (filename[2] != '\\' && filename[2] != '/'))
                return false;

            // No alternate data streams or invalid characters
            if (filename.IndexOf(':', 2) >= 0 || filename.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                return false;

            return _resourceContentTypes.ContainsKey(Path.GetExtension(filename));
        }


        /// <summary>
        /// Gets the thinking text.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="tagOpen">The tag open.</param>
        /// <param name="tagClose">The tag close.</param>
        public static string GetThinkingText(string content, bool isConversation = false, string tagOpen = "<think>", string tagClose = "</think>")
        {
            if (isConversation)
                content = GetLastMessage(content);

            if (string.IsNullOrEmpty(content))
                return default;

            if (content.StartsWith(tagOpen, StringComparison.OrdinalIgnoreCase))
            {
                var start = tagOpen.Length;
                var end = content.IndexOf(tagClose, StringComparison.OrdinalIgnoreCase);
                if (end > start)
                    return content[start..end].Trim();
            }
            return default;
        }


        /// <summary>
        /// Gets the response text.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="tagOpen">The tag open.</param>
        /// <param name="tagClose">The tag close.</param>
        /// <returns>System.String.</returns>
        public static string GetResponseText(string content, bool isConversation = false, string tagOpen = "<think>", string tagClose = "</think>")
        {
            if (isConversation)
                content = StripToolCalls(GetLastMessage(content));

            if (string.IsNullOrEmpty(content))
                return string.Empty;

            if (content.StartsWith(tagOpen, StringComparison.OrdinalIgnoreCase))
            {
                var start = content.IndexOf(tagClose, StringComparison.OrdinalIgnoreCase);
                if (start > 0)
                    return StripToolCalls(content[(start + tagClose.Length)..].Trim());
            }
            return StripToolCalls(content);
        }


        /// <summary>
        /// Gets the last complete assistant message.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="tagOpen">The tag open.</param>
        /// <param name="tagClose">The tag close.</param>
        /// <returns>The message, or an empty string if there is no complete assistant message.</returns>
        public static string GetLastMessage(string content, string tagOpen = "\n<assistant>\n", string tagClose = $"\n</assistant>\n")
        {
            if (string.IsNullOrEmpty(content))
                return string.Empty;

            int end = content.LastIndexOf(tagClose, StringComparison.Ordinal);
            if (end < 0)
                return string.Empty;

            int start = content.LastIndexOf(tagOpen, end, StringComparison.Ordinal);
            if (start < 0)
                return string.Empty;

            start += tagOpen.Length;
            return content[start..end];
        }


        /// <summary>
        /// Strips the tool calls, returning the content after the last one.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="tagClose">The tag close.</param>
        private static string StripToolCalls(string content, string tagClose = "</tool_call>")
        {
            if (string.IsNullOrEmpty(content))
                return string.Empty;

            var end = content.LastIndexOf(tagClose, StringComparison.Ordinal);
            if (end < 0)
                return content;

            return content[(end + tagClose.Length)..].Trim('\n');
        }
    }


    /// <summary>
    /// Removes everything from the parsed document that could load remote content or run script.
    /// </summary>
    public sealed class SanitizeExtension : IMarkdownExtension
    {
        /// <summary>
        /// Setups the specified pipeline.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        public void Setup(MarkdownPipelineBuilder pipeline)
        {
            pipeline.DocumentProcessed -= SanitizeDocument;
            pipeline.DocumentProcessed += SanitizeDocument;
        }


        /// <summary>
        /// Setups the specified pipeline.
        /// </summary>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="renderer">The renderer.</param>
        public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer) { }


        /// <summary>
        /// Sanitizes the links and images of the document.
        /// </summary>
        /// <param name="document">The document.</param>
        private static void SanitizeDocument(MarkdownDocument document)
        {
            foreach (var link in document.Descendants<LinkInline>().ToList())
            {
                var url = link.GetDynamicUrl?.Invoke() ?? link.Url;
                link.GetDynamicUrl = null;
                link.Url = url;

                // Local media
                if (link.IsImage && MarkdownConverter.IsResourceUrl(url))
                    continue;

                // Web links, a remote image is shown as a link so nothing is fetched
                if (MarkdownConverter.IsExternalUrl(url))
                {
                    if (link.IsImage)
                    {
                        link.IsImage = false;
                        if (link.FirstChild == null)
                            link.AppendChild(new LiteralInline(url));
                    }
                    continue;
                }

                // Anything else is reduced to its text
                var text = link.FirstChild;
                if (text is LiteralInline && text.NextSibling == null)
                {
                    text.Remove();
                    link.ReplaceBy(text, false);
                    continue;
                }
                link.ReplaceBy(new ContainerInline(), true);
            }

            foreach (var autolink in document.Descendants<AutolinkInline>().ToList())
            {
                if (!autolink.IsEmail && MarkdownConverter.IsExternalUrl(autolink.Url))
                    continue;

                autolink.ReplaceBy(new LiteralInline(autolink.Url ?? string.Empty), false);
            }
        }
    }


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
            }
        }
    }


    public sealed class ConversationBlockParser : BlockParser
    {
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
                processor.NewBlocks.Push(new ThinkBlock(this, $"{Default.Thinking}...", "</think>"));
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }
            if (processor.Line.Match("<user>"))
            {
                processor.NewBlocks.Push(new TagBlock(this, "User", "</user>"));
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }
            if (processor.Line.Match("<system>"))
            {
                processor.NewBlocks.Push(new HiddenBlock(this, "System", "</system>"));
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }
            if (processor.Line.Match("<context>"))
            {
                processor.NewBlocks.Push(new HiddenBlock(this, "Context", "</context>"));
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }
            if (processor.Line.Match("<tool_call>"))
            {
                processor.NewBlocks.Push(new ThinkBlock(this, $"{Default.ToolCall}...", "</tool_call>"));
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.ContinueDiscard;
            }

            foreach (var stripTags in _stripTags)
            {
                if (processor.Line.Match(stripTags))
                {
                    processor.GoToColumn(processor.Line.End + 1);
                    return BlockState.None;
                }
            }
            return BlockState.None;
        }


        public override BlockState TryContinue(BlockProcessor processor, Block block)
        {
            if (block is ThinkBlock thinkBlock && processor.Line.Match(thinkBlock.CloseTag))
            {
                processor.GoToColumn(processor.Line.End + 1);
                return BlockState.BreakDiscard;
            }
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


    public sealed class ThinkBlock : ContainerBlock
    {
        public ThinkBlock(BlockParser parser, string label, string closeTag) : base(parser)
        {
            Label = label;
            CloseTag = closeTag;
        }
        public string Label { get; }
        public string CloseTag { get; }
    }


    public sealed class ThinkBlockRenderer : HtmlObjectRenderer<ThinkBlock>
    {
        protected override void Write(HtmlRenderer renderer, ThinkBlock block)
        {
            renderer.WriteLine(ContainerClosed);
            renderer.WriteLine($"<summary class=\"thinking-summary\">{block.Label}</summary>");
            renderer.WriteLine("<div>");
            renderer.WriteChildren(block);
            renderer.WriteLine("</div>");
            renderer.Write("</details>");
        }

        public const string ContainerOpened = "<details class=\"thinking-panel\" open>";
        public const string ContainerClosed = "<details class=\"thinking-panel\">";
    }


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


    public sealed class ColorCodeExtension : IMarkdownExtension
    {
        private readonly HtmlClassFormatter _formatter;

        public ColorCodeExtension(HtmlClassFormatter formatter)
        {
            _formatter = formatter;
        }

        public void Setup(MarkdownPipelineBuilder pipeline) { }

        public void Setup(MarkdownPipeline pipeline, IMarkdownRenderer renderer)
        {
            if (renderer is HtmlRenderer htmlRenderer)
            {
                var defaultRenderer = htmlRenderer.ObjectRenderers.Find<CodeBlockRenderer>();
                if (defaultRenderer != null)
                {
                    htmlRenderer.ObjectRenderers.Remove(defaultRenderer);
                }
                htmlRenderer.ObjectRenderers.Add(new ColorCodeBlockRenderer(_formatter));
            }
        }
    }


    public sealed class ColorCodeBlockRenderer : HtmlObjectRenderer<CodeBlock>
    {
        private readonly HtmlClassFormatter _formatter;

        public ColorCodeBlockRenderer(HtmlClassFormatter formatter)
        {
            _formatter = formatter;
        }

        public const string Button = "<button class=\"copy-code\">📋</button>";

        protected override void Write(HtmlRenderer renderer, CodeBlock block)
        {
            var codeContent = block.Lines.ToString();
            var codeLanguage = GetCodeLanguage(block);
            if (codeLanguage == null)
            {
                renderer.Write(FormatCodeSection($"<pre>{WebUtility.HtmlEncode(codeContent)}</pre>"));
                return;
            }

            var formattedHtmlSpan = _formatter.GetHtmlString(codeContent, codeLanguage).AsSpan();
            var codeSectionStart = formattedHtmlSpan.IndexOf("<pre>");
            var codeSectionEnd = formattedHtmlSpan.LastIndexOf("</pre>") + 6;
            if (codeSectionEnd > codeSectionStart)
                formattedHtmlSpan = FormatCodeSection(formattedHtmlSpan[codeSectionStart..codeSectionEnd]);

            renderer.Write(formattedHtmlSpan);
        }


        private static string FormatCodeSection(ReadOnlySpan<char> codeContent)
        {
            return $$"""
            <div class="copy-block">
                <div class="copy-content">
                    {{codeContent}}
                </div>
                {{Button}}
            </div>
            """;
        }


        private static ILanguage GetCodeLanguage(CodeBlock codeBlock)
        {
            try
            {
                var language = GetCodeBlockLanguage(codeBlock);
                if (string.IsNullOrEmpty(language))
                    return null;

                if (AlternateLanguages.TryGetValue(language, out var alternateLanguage))
                    return Languages.FindById(alternateLanguage);

                return Languages.FindById(language);
            }
            catch (Exception)
            {
                return null;
            }
        }


        private static string GetCodeBlockLanguage(CodeBlock codeBlock)
        {
            if (codeBlock is not FencedCodeBlock fencedCodeBlock || string.IsNullOrEmpty(fencedCodeBlock.Info))
                return string.Empty;

            var info = fencedCodeBlock.Info.AsSpan();
            int end = info.IndexOfAny(' ', '\t');
            if (end >= 0)
                info = info[..end];
            return info.Trim().ToString();
        }


        /// <summary>
        /// The alternate language mapping
        /// </summary>
        private static readonly Dictionary<string, string> AlternateLanguages = new()
        {
            {"md", "markdown" },
            {"jsx", "html" },
            {"tsx", "html" },
            {"bash", "powershell" },
            {"kotlin", "csharp" },
            {"rust", "cplusplus" }
        };
    }
}
