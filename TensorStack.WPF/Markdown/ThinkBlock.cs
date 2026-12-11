using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TensorStack.WPF.Resources;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// An argument of a tool call.
    /// </summary>
    /// <param name="Name">The name.</param>
    /// <param name="Value">The value.</param>
    public sealed record ToolArgument(string Name, string Value);


    public sealed class ThinkBlock : ContainerBlock
    {
        private static readonly Regex _toolNameRegex = new Regex(@"""name""\s*:\s*""(?<json>[^""]+)""|<function(?:=|\s+name="")(?<tag>[^>""]+)", RegexOptions.Compiled);
        private static readonly Regex _toolParameterRegex = new Regex(@"<parameter=(?<name>[^>\r\n]+)>(?<value>[^<]*(?:<(?!/parameter>)[^<]*)*)</parameter>", RegexOptions.Compiled);
        private readonly StringBuilder _toolText = new StringBuilder();

        public ThinkBlock(BlockParser parser, string label, string closeTag) : base(parser)
        {
            Label = label;
            CloseTag = closeTag;
        }
        public string Label { get; private set; }
        public string CloseTag { get; }
        public bool IsToolCall { get; init; }
        public bool IsClosed { get; set; }
        public bool HasToolName { get; private set; }


        /// <summary>
        /// Adds a line of the tool call.
        /// </summary>
        /// <param name="line">The line of the tool call.</param>
        public void AddToolLine(string line)
        {
            _toolText.Append(line).Append('\n');
            if (!HasToolName)
                SetToolName(line);
        }


        /// <summary>
        /// Gets the arguments of the tool call, written as JSON or as parameter tags.
        /// </summary>
        /// <returns>The arguments, <c>null</c> if the tool call can not be read.</returns>
        public IReadOnlyList<ToolArgument> GetToolArguments()
        {
            var text = _toolText.ToString().Trim();
            if (text.StartsWith('{'))
                return GetJsonArguments(text);

            if (!text.StartsWith("<function"))
                return null;

            var arguments = new List<ToolArgument>();
            foreach (Match match in _toolParameterRegex.Matches(text))
            {
                arguments.Add(new ToolArgument(match.Groups["name"].Value.Trim(), match.Groups["value"].Value.Trim('\r', '\n')));
            }
            return arguments;
        }


        /// <summary>
        /// Gets the arguments of a tool call written as JSON.
        /// </summary>
        /// <param name="text">The tool call.</param>
        /// <returns>The arguments, <c>null</c> if the JSON can not be read.</returns>
        private static IReadOnlyList<ToolArgument> GetJsonArguments(string text)
        {
            try
            {
                using (var document = JsonDocument.Parse(text))
                {
                    var arguments = new List<ToolArgument>();
                    var root = document.RootElement;
                    if (root.ValueKind != JsonValueKind.Object)
                        return null;

                    if (!root.TryGetProperty("arguments", out var element) && !root.TryGetProperty("parameters", out element))
                        return arguments;

                    if (element.ValueKind != JsonValueKind.Object)
                        return null;

                    foreach (var property in element.EnumerateObject())
                    {
                        var value = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : property.Value.GetRawText();
                        arguments.Add(new ToolArgument(property.Name, value));
                    }
                    return arguments;
                }
            }
            catch (JsonException)
            {
                return null;
            }
        }


        /// <summary>
        /// Sets the label to the name of the tool when the line of the tool call holds it, written as JSON ("name":"file_read") or as a function tag (&lt;function=file_read&gt;). The name shown is the one <see cref="MarkdownConverter.ToolNameResolver"/> gives, otherwise the tool name as it is written.
        /// </summary>
        /// <param name="line">The line of the tool call.</param>
        private void SetToolName(string line)
        {
            var match = _toolNameRegex.Match(line);
            if (!match.Success)
                return;

            var name = (match.Groups["json"].Success ? match.Groups["json"].Value : match.Groups["tag"].Value).Trim();
            if (name.Length == 0)
                return;

            var displayName = MarkdownConverter.ToolNameResolver?.Invoke(name);
            Label = $"{Default.ToolCall}: {WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(displayName) ? name : displayName)}";
            HasToolName = true;
        }
    }


    /// <summary>
    /// Renders thinking and tool calls as panels, a finished tool call shows its arguments as a list.
    /// </summary>
    public sealed class ThinkBlockRenderer : HtmlObjectRenderer<ThinkBlock>
    {
        public const string ContainerOpened = "<details class=\"thinking-panel\" open>";
        public const string ContainerClosed = "<details class=\"thinking-panel\">";
        private const int MaxArgumentLength = 200;
        private static readonly string _doneLabel = WebUtility.HtmlEncode(Default.ThoughtFor);

        /// <summary>
        /// Writes the panel.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="block">The block.</param>
        protected override void Write(HtmlRenderer renderer, ThinkBlock block)
        {
            var arguments = block.IsToolCall && block.IsClosed ? block.GetToolArguments() : null;
            renderer.WriteLine(ContainerClosed);
            if (block.IsToolCall)
                renderer.WriteLine($"<summary class=\"thinking-summary tool-summary\">{block.Label}</summary>");
            else
                renderer.WriteLine($"<summary class=\"thinking-summary{(block.IsClosed ? string.Empty : " thinking-active")}\" data-done=\"{_doneLabel}\">{block.Label}</summary>");

            renderer.WriteLine("<div>");
            if (arguments == null)
                renderer.WriteChildren(block);
            else
                WriteArguments(renderer, arguments);

            renderer.WriteLine("</div>");
            renderer.Write("</details>");
        }


        /// <summary>
        /// Writes the arguments of a tool call, a line with the name and the value each. A long value is cut short.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="arguments">The arguments.</param>
        private static void WriteArguments(HtmlRenderer renderer, IReadOnlyList<ToolArgument> arguments)
        {
            foreach (var argument in arguments)
            {
                var value = argument.Value.ReplaceLineEndings(" ");
                if (value.Length > MaxArgumentLength)
                    value = string.Concat(value.AsSpan(0, MaxArgumentLength), "\u2026");

                renderer.Write("<div class=\"tool-argument\"><span class=\"tool-argument-name\">");
                renderer.WriteEscape(argument.Name);
                renderer.Write("</span><span class=\"tool-argument-value\">");
                renderer.WriteEscape(value);
                renderer.WriteLine("</span></div>");
            }
        }
    }
}
