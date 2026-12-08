using System.Collections.Generic;
using TensorStack.LlamaCpp.Common;

namespace TensorStack.LlamaCpp.Tools
{
    /// <summary>
    /// The messages to add to the conversation and the tool schemas for the next generation of a tool run.
    /// </summary>
    /// <param name="Messages">The messages added since the last request, empty for the first.</param>
    /// <param name="Tools">The tool schemas, empty when the model must answer without tools.</param>
    public sealed record ToolRequest(IReadOnlyList<ConversationMessage> Messages, string[] Tools);
}
