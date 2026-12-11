using ColorCode;
using ColorCode.Styling;
using Markdig;
using Markdig.Extensions.MediaLinks;
using Markdig.Syntax;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace TensorStack.WPF.Services
{
    public static class MarkdownConverter
    {
        private static readonly MarkdownPipeline _pipeline;
        private static readonly HtmlClassFormatter _formatter;
        private static readonly string _htmlStyleSheet;
        private static readonly string _htmlJavascript;
        private static readonly string _htmlMathScript;
        private static readonly Regex _fileCardRegex = new Regex(Regex.Escape(FileLinkRenderer.CardOpen) + "<a [^>]*>(?<name>[^<]*)</a>" + Regex.Escape(FileLinkRenderer.Buttons) + Regex.Escape(FileLinkRenderer.CardClose), RegexOptions.Compiled);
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
            { ".svg", "image/svg+xml" },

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
        /// The host of links to saved files inside the markdown page. A link holds a file name only, clicking it shows the file in its folder and an image is served as a preview.
        /// </summary>
        public const string FileHost = "https://file.amuse/";

        /// <summary>
        /// Gets or sets the function that gives the display name of a tool for the label of a tool call, the name of the tool as the model wrote it is passed in. A tool it returns nothing for is shown by its own name.
        /// </summary>
        public static Func<string, string> ToolNameResolver { get; set; }


        /// <summary>
        /// Initializes static members of the <see cref="MarkdownConverter"/> class.
        /// </summary>
        static MarkdownConverter()
        {
            _htmlStyleSheet = Common.GetEmbeddedResource("TensorStack.WPF.Controls.MarkdownElement.css");
            _htmlJavascript = Common.GetEmbeddedResource("TensorStack.WPF.Controls.MarkdownElement.js");
            _htmlMathScript = Common.GetEmbeddedResource("TensorStack.WPF.Controls.katex.min.js");
            _formatter = new HtmlClassFormatter();
            _formatter.Styles.Add(new Style(CodeLanguage.DiffAddedScope) { ReferenceName = "diffAdded" });
            _formatter.Styles.Add(new Style(CodeLanguage.DiffRemovedScope) { ReferenceName = "diffRemoved" });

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
                .Use(new LatexExtension())
                .Use(new ColorCodeExtension(_formatter))
                .Use(new SanitizeExtension())
                .Use(new FileLinkExtension())
                .Use(new TableActionsExtension())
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
            if (bodyContent.Contains(ColorCodeBlockRenderer.Buttons))
                bodyContent = bodyContent.Replace(ColorCodeBlockRenderer.Buttons, string.Empty);

            if (bodyContent.Contains(TableActionsRenderer.Buttons))
                bodyContent = bodyContent.Replace(TableActionsRenderer.Buttons, string.Empty);

            if (bodyContent.Contains(TagBlockRenderer.Buttons))
                bodyContent = bodyContent.Replace(TagBlockRenderer.Buttons, string.Empty);

            if (bodyContent.Contains(MessageEndBlockRenderer.Buttons))
                bodyContent = bodyContent.Replace(MessageEndBlockRenderer.Buttons, string.Empty);

            if (bodyContent.Contains(FileLinkRenderer.CardOpen))
                bodyContent = _fileCardRegex.Replace(bodyContent, "${name}");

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

            return RenderBody(Markdown.Parse(markdown, _pipeline), isThinkingVisible);
        }


        /// <summary>
        /// Builds the HTML body of content that is still being written, split at its checkpoint.
        /// </summary>
        /// <param name="markdown">The markdown.</param>
        /// <param name="isThinkingVisible">if set to <c>true</c> [is thinking visible].</param>
        public static MarkdownStreamBody BuildStreamBody(string markdown, bool isThinkingVisible)
        {
            if (string.IsNullOrEmpty(markdown))
                return new MarkdownStreamBody(string.Empty, string.Empty, 0);

            var document = Markdown.Parse(markdown, _pipeline);
            var checkpoint = GetCheckpoint(document, markdown);
            var bodyHtml = RenderBody(document, isThinkingVisible);
            if (checkpoint == 0)
                return new MarkdownStreamBody(string.Empty, bodyHtml, 0);

            var checkpointHtml = BuildBody(markdown[..checkpoint], isThinkingVisible);
            var streamHtml = BuildBody(markdown[checkpoint..], isThinkingVisible);
            if (!string.Equals(string.Concat(checkpointHtml, streamHtml), bodyHtml, StringComparison.Ordinal))
                return new MarkdownStreamBody(string.Empty, bodyHtml, 0);

            return new MarkdownStreamBody(checkpointHtml, streamHtml, checkpoint);
        }


        /// <summary>
        /// Renders a parsed document as an HTML body.
        /// </summary>
        /// <param name="document">The document.</param>
        /// <param name="isThinkingVisible">if set to <c>true</c> [is thinking visible].</param>
        private static string RenderBody(MarkdownDocument document, bool isThinkingVisible)
        {
            var markdownHtml = document.ToHtml(_pipeline);
            if (isThinkingVisible && markdownHtml.Contains(ThinkBlockRenderer.ContainerClosed))
                markdownHtml = markdownHtml.Replace(ThinkBlockRenderer.ContainerClosed, ThinkBlockRenderer.ContainerOpened);

            return markdownHtml;
        }


        /// <summary>
        /// Gets the checkpoint of content that is still being written, the start of its last top level block that later text can no longer merge with the blocks before it.
        /// </summary>
        /// <param name="document">The parsed document.</param>
        /// <param name="markdown">The markdown.</param>
        /// <returns>The offset of the checkpoint, 0 if there is none.</returns>
        private static int GetCheckpoint(MarkdownDocument document, string markdown)
        {
            if (document.Count < 2)
                return 0;

            var checkpoint = 0;
            var previous = 0;
            var blockStart = -1;
            foreach (var block in document)
            {
                previous = blockStart;
                blockStart = GetBlockStart(markdown, block);
                if (blockStart <= previous)
                    return 0;

                checkpoint = blockStart;
            }

            if (GetLineStart(markdown, document[document.Count - 1].Line + 1) < 0)
                checkpoint = document.Count < 3 ? 0 : previous;

            return checkpoint;
        }


        /// <summary>
        /// Gets the offset of the line a block starts on.
        /// </summary>
        /// <param name="markdown">The markdown.</param>
        /// <param name="block">The block.</param>
        /// <returns>The offset, -1 if it is not known.</returns>
        private static int GetBlockStart(string markdown, Block block)
        {
            var lineStart = GetLineStart(markdown, block.Line);
            var spanStart = block.Span.Start;
            if (lineStart < 0 || spanStart < 0 || spanStart > markdown.Length)
                return -1;

            if (spanStart >= lineStart)
                return lineStart;

            return markdown.AsSpan(0, spanStart).LastIndexOfAny('\r', '\n') + 1;
        }


        /// <summary>
        /// Gets the offset a line of the text starts at.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="line">The zero based line.</param>
        /// <returns>The offset, -1 if the text has no such line.</returns>
        private static int GetLineStart(string text, int line)
        {
            var offset = 0;
            for (var i = 0; i < line; i++)
            {
                var lineEnd = text.AsSpan(offset).IndexOfAny('\r', '\n');
                if (lineEnd < 0)
                    return -1;

                offset += lineEnd + 1;
                if (text[offset - 1] == '\r' && offset < text.Length && text[offset] == '\n')
                    offset++;
            }
            return offset;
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
                    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src {{ResourceHost}} {{FileHost}} data:; media-src {{ResourceHost}}; style-src 'unsafe-inline'; script-src 'nonce-{{scriptNonce}}'; base-uri 'none'; form-action 'none'">
                    <script nonce="{{scriptNonce}}">
                        {{_htmlMathScript}}
                    </script>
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
                    {{MarkdownIcons.Symbols}}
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
        /// Gets the URL of a link to a saved file inside the markdown page. The link holds the file name only, the folder is resolved when the link is used.
        /// </summary>
        /// <param name="filename">The filename, with or without a folder.</param>
        /// <returns>The URL, or <c>null</c> if the file has no valid name.</returns>
        public static string GetFileUrl(string filename)
        {
            var name = Path.GetFileName(filename);
            if (!IsFileName(name))
                return null;

            return FileHost + Uri.EscapeDataString(name);
        }


        /// <summary>
        /// Gets the name of the saved file a file link points to.
        /// </summary>
        /// <param name="url">The URL.</param>
        /// <param name="name">The file name, without a folder.</param>
        /// <returns><c>true</c> if the URL is a link to a file name; otherwise, <c>false</c>.</returns>
        public static bool TryGetFileName(string url, out string name)
        {
            name = null;
            if (!IsFileUrl(url))
                return false;

            try
            {
                var value = url[FileHost.Length..];
                var valueEnd = value.IndexOfAny(['?', '#']);
                if (valueEnd >= 0)
                    value = value[..valueEnd];

                value = Uri.UnescapeDataString(value);
                if (!IsFileName(value))
                    return false;

                name = value;
                return true;
            }
            catch (Exception)
            {
                name = null;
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
        /// Determines whether the URL is a link to a local file.
        /// </summary>
        /// <param name="url">The URL.</param>
        internal static bool IsFileUrl(string url)
        {
            return !string.IsNullOrEmpty(url) && url.StartsWith(FileHost, StringComparison.OrdinalIgnoreCase);
        }


        /// <summary>
        /// Determines whether the URL is an absolute web link.
        /// </summary>
        /// <param name="url">The URL.</param>
        internal static bool IsExternalUrl(string url)
        {
            if (string.IsNullOrEmpty(url) || IsResourceUrl(url) || IsFileUrl(url))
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
            return IsLocalFile(filename) && _resourceContentTypes.ContainsKey(Path.GetExtension(filename));
        }


        /// <summary>
        /// Determines whether the text is a plain file name, without a folder, drive or invalid characters.
        /// </summary>
        /// <param name="name">The name.</param>
        private static bool IsFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 255 || name.Trim(' ', '.').Length == 0)
                return false;

            return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }


        /// <summary>
        /// Determines whether the file is on a local drive.
        /// </summary>
        /// <param name="filename">The filename.</param>
        private static bool IsLocalFile(string filename)
        {
            if (string.IsNullOrWhiteSpace(filename) || filename.Length < 4)
                return false;

            // Drive letter paths only, no UNC, device or relative paths
            if (!char.IsAsciiLetter(filename[0]) || filename[1] != ':' || (filename[2] != '\\' && filename[2] != '/'))
                return false;

            // No alternate data streams or invalid characters
            return filename.IndexOf(':', 2) < 0 && filename.IndexOfAny(Path.GetInvalidPathChars()) < 0;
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
        /// Gets the response text, the answer without the reasoning and tool calls before it. A response with tool calls holds a generation per round of the tool loop,
        /// so the answer is the text after the last tool call without the reasoning of the round it was written in.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="isConversation">if set to <c>true</c> the content is a conversation and the response is its last assistant message.</param>
        /// <param name="tagOpen">The tag open.</param>
        /// <param name="tagClose">The tag close.</param>
        /// <returns>System.String.</returns>
        public static string GetResponseText(string content, bool isConversation = false, string tagOpen = "<think>", string tagClose = "</think>")
        {
            if (isConversation)
                content = GetLastMessage(content);

            content = StripToolCalls(content);
            if (string.IsNullOrEmpty(content))
                return string.Empty;

            if (content.StartsWith(tagOpen, StringComparison.OrdinalIgnoreCase))
            {
                var start = content.IndexOf(tagClose, StringComparison.OrdinalIgnoreCase);
                if (start > 0)
                    return content[(start + tagClose.Length)..].Trim();
            }
            return content;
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
    /// The HTML of content that is still being written: the blocks before the checkpoint are complete, the rest is rendered again as text arrives.
    /// </summary>
    /// <param name="CheckpointHtml">The HTML of the content before the checkpoint.</param>
    /// <param name="StreamHtml">The HTML of the content after the checkpoint.</param>
    /// <param name="Checkpoint">The offset of the checkpoint in the markdown, 0 if there is none.</param>
    public sealed record MarkdownStreamBody(string CheckpointHtml, string StreamHtml, int Checkpoint);
}
