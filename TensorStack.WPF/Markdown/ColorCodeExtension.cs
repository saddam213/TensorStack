using ColorCode;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using TensorStack.WPF.Resources;

namespace TensorStack.WPF.Services
{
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

        private const int MaxLanguageLength = 20;
        private const int MaxSvgPreviewLength = 1024 * 1024;

        public static readonly string Buttons = $"<div class=\"code-actions\"><button class=\"code-action save-code\" title=\"{WebUtility.HtmlEncode(Default.SaveAs)}\">{MarkdownIcons.Save}</button><button class=\"code-action copy-code\" title=\"{WebUtility.HtmlEncode(Default.Copy)}\">{MarkdownIcons.Copy}</button></div>";

        protected override void Write(HtmlRenderer renderer, CodeBlock block)
        {
            var codeContent = block.Lines.ToString();
            var language = GetCodeBlockLanguage(block);
            var fileExtension = GetFileExtension(language);
            var isInThinkBlock = IsInThinkBlock(block);
            if (!isInThinkBlock && IsSvgPreview(language, codeContent))
                renderer.WriteLine($"<img class=\"svg-preview\" alt=\"\" src=\"data:image/svg+xml;base64,{Convert.ToBase64String(Encoding.UTF8.GetBytes(codeContent))}\">");

            var codeLanguage = isInThinkBlock ? null : GetCodeLanguage(block);
            if (codeLanguage == null)
            {
                renderer.Write(FormatCodeSection($"<pre>{WebUtility.HtmlEncode(codeContent)}</pre>", fileExtension, language));
                return;
            }

            var formattedHtmlSpan = _formatter.GetHtmlString(codeContent, codeLanguage).AsSpan();
            var codeSectionStart = formattedHtmlSpan.IndexOf("<pre>");
            var codeSectionEnd = formattedHtmlSpan.LastIndexOf("</pre>") + 6;
            if (codeSectionEnd > codeSectionStart)
                formattedHtmlSpan = FormatCodeSection(formattedHtmlSpan[codeSectionStart..codeSectionEnd], fileExtension, language);

            renderer.Write(formattedHtmlSpan);
        }


        /// <summary>
        /// Determines whether a code block is a complete SVG drawing that is shown above its code.
        /// </summary>
        /// <param name="language">The language of the fence.</param>
        /// <param name="codeContent">The code.</param>
        private static bool IsSvgPreview(string language, string codeContent)
        {
            return string.Equals(language, "svg", StringComparison.OrdinalIgnoreCase)
                && codeContent.Length <= MaxSvgPreviewLength
                && codeContent.Contains("<svg", StringComparison.OrdinalIgnoreCase)
                && codeContent.Contains("</svg>", StringComparison.OrdinalIgnoreCase);
        }


        /// <summary>
        /// Formats a code section with its language label, copy and save buttons.
        /// </summary>
        /// <param name="codeContent">The HTML of the code.</param>
        /// <param name="fileExtension">The file extension the code is saved with.</param>
        /// <param name="language">The language of the fence.</param>
        private static string FormatCodeSection(ReadOnlySpan<char> codeContent, string fileExtension, string language)
        {
            var label = language.Length > MaxLanguageLength ? string.Empty : WebUtility.HtmlEncode(language);
            return $$"""
            <div class="copy-block" data-ext="{{fileExtension}}" data-lang="{{label}}">
                <div class="copy-content">
                    {{codeContent}}
                </div>
                {{Buttons}}
            </div>
            """;
        }


        /// <summary>
        /// Gets the file extension a code block is saved with from the language of its fence, a language that is not known is saved as text.
        /// </summary>
        /// <param name="language">The language of the fence.</param>
        private static string GetFileExtension(string language)
        {
            if (!string.IsNullOrEmpty(language) && FileExtensions.TryGetValue(language, out var fileExtension))
                return fileExtension;

            return "txt";
        }


        /// <summary>
        /// Determines whether the code block is inside a thinking or tool call section, which is not highlighted.
        /// </summary>
        /// <param name="codeBlock">The code block.</param>
        private static bool IsInThinkBlock(CodeBlock codeBlock)
        {
            for (var parent = codeBlock.Parent; parent != null; parent = parent.Parent)
            {
                if (parent is ThinkBlock)
                    return true;
            }
            return false;
        }


        private static ILanguage GetCodeLanguage(CodeBlock codeBlock)
        {
            try
            {
                var language = GetCodeBlockLanguage(codeBlock);
                if (string.IsNullOrEmpty(language))
                    return null;

                if (string.Equals(language, JsonLanguage.LanguageName, StringComparison.OrdinalIgnoreCase))
                    return JsonLanguage.Instance;

                var codeLanguage = CodeLanguage.Find(language);
                if (codeLanguage != null)
                    return codeLanguage;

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
        private static readonly Dictionary<string, string> AlternateLanguages = new(StringComparer.OrdinalIgnoreCase)
        {
            {"md", "markdown" },
            {"jsx", "html" },
            {"tsx", "html" },
            {"svg", "xml" },
            {"scss", "css" },
            {"less", "css" },
            {"kotlin", "csharp" },
            {"swift", "csharp" },
            {"dart", "csharp" },
            {"scala", "java" },
            {"groovy", "java" },
            {"objc", "cpp" },
            {"h", "cpp" },
            {"hpp", "cpp" },
            {"ruby", "python" },
            {"rb", "python" },
            {"r", "python" }
        };


        /// <summary>
        /// The file extension of each fence language
        /// </summary>
        private static readonly Dictionary<string, string> FileExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            {"bash", "sh" },
            {"bat", "bat" },
            {"batch", "bat" },
            {"c", "c" },
            {"c#", "cs" },
            {"c++", "cpp" },
            {"cmd", "bat" },
            {"cpp", "cpp" },
            {"cs", "cs" },
            {"csharp", "cs" },
            {"css", "css" },
            {"csv", "csv" },
            {"dart", "dart" },
            {"diff", "diff" },
            {"dockerfile", "dockerfile" },
            {"fsharp", "fs" },
            {"go", "go" },
            {"haskell", "hs" },
            {"html", "html" },
            {"ini", "ini" },
            {"java", "java" },
            {"javascript", "js" },
            {"js", "js" },
            {"json", "json" },
            {"jsx", "jsx" },
            {"kotlin", "kt" },
            {"latex", "tex" },
            {"lua", "lua" },
            {"markdown", "md" },
            {"md", "md" },
            {"perl", "pl" },
            {"php", "php" },
            {"powershell", "ps1" },
            {"ps1", "ps1" },
            {"py", "py" },
            {"python", "py" },
            {"r", "r" },
            {"ruby", "rb" },
            {"rust", "rs" },
            {"scala", "scala" },
            {"scss", "scss" },
            {"sh", "sh" },
            {"shell", "sh" },
            {"sql", "sql" },
            {"svg", "svg" },
            {"swift", "swift" },
            {"toml", "toml" },
            {"ts", "ts" },
            {"tsx", "tsx" },
            {"typescript", "ts" },
            {"vb", "vb" },
            {"xaml", "xaml" },
            {"xml", "xml" },
            {"yaml", "yaml" },
            {"yml", "yml" }
        };
    }
}
