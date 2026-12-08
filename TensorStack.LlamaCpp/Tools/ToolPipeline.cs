using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TensorStack.Common;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Tools
{
    /// <summary>
    /// Runs the tool loop of a conversation turn until the model answers.
    /// </summary>
    public sealed class ToolPipeline
    {
        private const string TagOpen = "<tool_call>";
        private const string TagClose = "</tool_call>";
        private const string ToolLimitResult = "[Error] The tool call limit is reached, no more tools can be called. Answer the user now with the results you already have, and say what is left undone.";
        private const string ToolContextResult = "[Error] The conversation is too long for the context, no more tools can be called. Answer the user now with the results you already have, and say what is left undone.";
        private const int CharactersPerToken = 3;
        private const int ToolCallTokens = 64;
        private const int MinAnswerTokens = 1024;
        private const int MinToolResultLength = 512;
        private const int MaxToolContextSize = 32768;
        private readonly ILogger _logger;
        private readonly List<ToolBase> _tools;

        /// <summary>
        /// Initializes a new instance of the <see cref="ToolPipeline"/> class.
        /// </summary>
        /// <param name="tools">The tools the model can call, the first tool with a name takes the calls for it.</param>
        /// <param name="logger">The logger.</param>
        public ToolPipeline(IEnumerable<ToolBase> tools, ILogger logger = null)
        {
            _logger = logger;
            _tools = tools == null ? [] : tools.Where(x => x != null).DistinctBy(x => x.Name).ToList();
        }

        /// <summary>
        /// Gets the tools the model can call.
        /// </summary>
        public IReadOnlyList<ToolBase> Tools => _tools;

        /// <summary>
        /// Gets or sets the most rounds of tool calls in a run.
        /// </summary>
        public int MaxRounds { get; set; } = 16;

        /// <summary>
        /// Gets or sets the context size of the model in tokens, the tool results are cut to fit it.
        /// </summary>
        public int ContextSize { get; set; }


        /// <summary>
        /// Runs the tool loop.
        /// </summary>
        /// <param name="generate">Generates a response for a request.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The answer of the model, with the files the tool calls saved as its output files.</returns>
        public async Task<TextInput> RunAsync(Func<ToolRequest, CancellationToken, Task<TextInput>> generate, CancellationToken cancellationToken = default)
        {
            var files = new List<string>();
            var schemas = _tools.Select(x => x.Schema).ToArray();
            var textResult = await generate(new ToolRequest([], schemas), cancellationToken);
            var maxRounds = Math.Max(1, MaxRounds);
            for (int round = 0; ; round++)
            {
                if (_tools.Count == 0 || !IsToolResponse(textResult))
                    return CreateResult(textResult, files);

                var toolResponse = ParseResponse(textResult);
                if (toolResponse == null)
                {
                    _logger?.LogWarning("[ToolPipeline] Tool call could not be read, the response is returned as it is");
                    return CreateResult(textResult, files);
                }

                if (round == maxRounds)
                {
                    _logger?.LogWarning("[ToolPipeline] Tool call limit reached, Rounds: {Rounds}", maxRounds);
                    return CreateResult(await AnswerWithoutToolsAsync(generate, toolResponse, ToolLimitResult, cancellationToken), files);
                }

                var maxResultLength = GetToolResultLength(textResult, toolResponse.Calls.Count);
                if (maxResultLength < MinToolResultLength)
                {
                    _logger?.LogWarning("[ToolPipeline] Context is full, Tokens: {Tokens}, Context: {ContextSize}", textResult.TokenCount, ContextSize);
                    return CreateResult(await AnswerWithoutToolsAsync(generate, toolResponse, ToolContextResult, cancellationToken), files);
                }

                var messages = new List<ConversationMessage>();
                messages.Add(new ConversationMessage(ConversationRole.Assistant, toolResponse.Content, ToolCalls: toolResponse.GetToolCalls()));
                foreach (var parsedCall in toolResponse.Calls)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var content = $"[Error] {parsedCall.Error}";
                    if (parsedCall.Tool == null)
                    {
                        _logger?.LogWarning("[ToolPipeline] Tool call failed, Error: {Error}, ToolCall: {ToolCall}", parsedCall.Error, parsedCall.Json);
                    }
                    else
                    {
                        content = await ExecuteAsync(parsedCall, cancellationToken);
                        files.AddRange(parsedCall.Call.OutputFiles);
                    }
                    messages.Add(new ConversationMessage(ConversationRole.Tool, LimitToolResult(content, maxResultLength)));
                }

                cancellationToken.ThrowIfCancellationRequested();
                textResult = await generate(new ToolRequest(messages, schemas), cancellationToken);
            }
        }


        /// <summary>
        /// Gets the result of a run, the response with the files the tool calls saved.
        /// </summary>
        /// <param name="textResult">The last response of the model.</param>
        /// <param name="files">The files the tool calls saved for the user.</param>
        private static TextInput CreateResult(TextInput textResult, List<string> files)
        {
            if (textResult != null)
                textResult.OutputFiles = files;

            return textResult;
        }


        /// <summary>
        /// Executes a tool call, a tool that fails gives the model its error.
        /// </summary>
        /// <param name="parsedCall">The tool call.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private async Task<string> ExecuteAsync(ParsedCall parsedCall, CancellationToken cancellationToken)
        {
            try
            {
                return await parsedCall.Tool.ExecuteAsync(parsedCall.Call, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "[ToolPipeline] Tool failed to execute, Tool: {Tool}", parsedCall.Tool.Name);
                return parsedCall.Tool.ErrorResult(ex);
            }
        }


        /// <summary>
        /// Answers the tool calls with the reason no more tools can be called and generates without tools.
        /// </summary>
        /// <param name="generate">Generates a response.</param>
        /// <param name="toolResponse">The tool calls that are not run.</param>
        /// <param name="toolResult">The result given for each tool call.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        private async Task<TextInput> AnswerWithoutToolsAsync(Func<ToolRequest, CancellationToken, Task<TextInput>> generate, ParsedResponse toolResponse, string toolResult, CancellationToken cancellationToken)
        {
            var messages = new List<ConversationMessage>();
            messages.Add(new ConversationMessage(ConversationRole.Assistant, toolResponse.Content, ToolCalls: toolResponse.GetToolCalls()));
            foreach (var parsedCall in toolResponse.Calls)
            {
                messages.Add(new ConversationMessage(ConversationRole.Tool, toolResult));
            }

            cancellationToken.ThrowIfCancellationRequested();
            var textResult = await generate(new ToolRequest(messages, []), cancellationToken);
            if (IsToolResponse(textResult))
                _logger?.LogWarning("[ToolPipeline] Tool call after the tools were stopped, the response is returned as it is");

            return textResult;
        }


        /// <summary>
        /// Determines whether the response contains tool calls.
        /// </summary>
        /// <param name="response">The response.</param>
        private static bool IsToolResponse(TextInput response)
        {
            return response?.Text != null && response.Text.Contains(TagClose);
        }


        /// <summary>
        /// Parses the tool calls of a response, <c>null</c> when it has none that can be answered.
        /// </summary>
        /// <param name="response">The response.</param>
        private ParsedResponse ParseResponse(TextInput response)
        {
            var calls = new List<ParsedCall>();
            foreach (var json in ParseToolCalls(response.Text))
            {
                var name = ToolCall.GetName(json);
                if (string.IsNullOrEmpty(name))
                    continue;

                try
                {
                    var tool = GetTool(name);
                    if (tool == null)
                        throw new Exception($"Tool '{name}' is not a known tool.");

                    calls.Add(new ParsedCall(json, tool, ToolCall.Parse(json), null));
                }
                catch (Exception ex)
                {
                    calls.Add(new ParsedCall(json, null, null, ex.Message));
                }
            }
            if (calls.Count == 0)
                return null;

            return new ParsedResponse(GetContent(response.Text), calls);
        }


        /// <summary>
        /// Gets the tool with the name or, when no tool has it, the only tool with it as an alias.
        /// </summary>
        /// <param name="name">The tool name.</param>
        private ToolBase GetTool(string name)
        {
            var tool = _tools.FirstOrDefault(x => x.Name == name);
            if (tool != null)
                return tool;

            var aliasTools = _tools
                .Where(x => x.Aliases != null && x.Aliases.Contains(name, StringComparer.OrdinalIgnoreCase))
                .ToArray();
            return aliasTools.Length == 1 ? aliasTools[0] : null;
        }


        /// <summary>
        /// Gets the text the model wrote before its first tool call, its reasoning and any reply text.
        /// </summary>
        /// <param name="content">The content.</param>
        private static string GetContent(string content)
        {
            var index = content.IndexOf(TagOpen, StringComparison.Ordinal);
            return index < 0 ? string.Empty : content[..index].Trim();
        }


        /// <summary>
        /// Parses the tool calls.
        /// </summary>
        /// <param name="content">The content.</param>
        private static List<string> ParseToolCalls(string content)
        {
            var toolCalls = new List<string>();
            if (string.IsNullOrWhiteSpace(content))
                return toolCalls;

            int position = 0;
            while (true)
            {
                int start = content.IndexOf(TagOpen, position, StringComparison.Ordinal);
                if (start == -1)
                    break;

                start += TagOpen.Length;
                int end = content.IndexOf(TagClose, start, StringComparison.Ordinal);
                if (end == -1)
                    break;

                toolCalls.Add(content[start..end].Trim());
                position = end + TagClose.Length;
            }
            return toolCalls;
        }


        /// <summary>
        /// Gets the most characters each tool result of a round may have to fit the context.
        /// </summary>
        /// <param name="textResult">The response with the tool calls, its token count is the prompt and the response.</param>
        /// <param name="toolCount">The number of tool calls.</param>
        /// <returns>The characters per tool result, <see cref="int.MaxValue"/> when the token count is not known.</returns>
        private int GetToolResultLength(TextInput textResult, int toolCount)
        {
            var usedTokens = textResult.TokenCount;
            if (usedTokens <= 0)
                return int.MaxValue;

            var contextSize = ContextSize > 0 ? Math.Min(ContextSize, MaxToolContextSize) : MaxToolContextSize;
            var answerTokens = Math.Max(MinAnswerTokens, contextSize / 8);
            var resultTokens = (long)contextSize - usedTokens - answerTokens - toolCount * ToolCallTokens;
            if (resultTokens <= 0)
                return 0;

            return (int)Math.Min(int.MaxValue, resultTokens * CharactersPerToken / Math.Max(1, toolCount));
        }


        /// <summary>
        /// Cuts a tool result to the most characters it may have, with a note to the model that it is cut.
        /// </summary>
        /// <param name="content">The tool result.</param>
        /// <param name="maxLength">The most characters.</param>
        private string LimitToolResult(string content, int maxLength)
        {
            if (content == null || content.Length <= maxLength)
                return content;

            var length = char.IsHighSurrogate(content[maxLength - 1]) ? maxLength - 1 : maxLength;
            _logger?.LogWarning("[ToolPipeline] Tool result cut to fit the context, Length: {Length}, Original: {Original}", length, content.Length);
            return $"{content[..length]}\n[Truncated: the result is cut to {length} of {content.Length} characters to fit the context]";
        }


        /// <summary>
        /// A tool call of a response, with the tool and the call to run or the error for the model.
        /// </summary>
        /// <param name="Json">The tool call as the model wrote it.</param>
        /// <param name="Tool">The tool, <c>null</c> when the call can not be run.</param>
        /// <param name="Call">The call, <c>null</c> when the call can not be run.</param>
        /// <param name="Error">The error, <c>null</c> when the call can be run.</param>
        private sealed record ParsedCall(string Json, ToolBase Tool, ToolCall Call, string Error);


        /// <summary>
        /// A response with tool calls.
        /// </summary>
        /// <param name="Content">The text before the first tool call.</param>
        /// <param name="Calls">The tool calls.</param>
        private sealed record ParsedResponse(string Content, List<ParsedCall> Calls)
        {
            /// <summary>
            /// Gets the tool calls as the model wrote them.
            /// </summary>
            public string[] GetToolCalls()
            {
                return Calls.Select(x => x.Json).ToArray();
            }
        }
    }
}
