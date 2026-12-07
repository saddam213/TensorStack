using System.Collections.Generic;

namespace TensorStack.Common.Jinja
{
    /// <summary>
    /// A node of a parsed template: a statement or an expression.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    internal abstract record JinjaNode(int Line);


    /// <summary>
    /// Text that is written as it is.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Text">The text.</param>
    internal sealed record JinjaTextNode(int Line, string Text) : JinjaNode(Line);


    /// <summary>
    /// A variable tag, the value of its expression is written.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Expression">The expression.</param>
    internal sealed record JinjaOutputNode(int Line, JinjaNode Expression) : JinjaNode(Line);


    /// <summary>
    /// An if statement with its elif branches and else body.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Branches">The if and elif branches.</param>
    /// <param name="ElseBody">The else body, empty when there is none.</param>
    internal sealed record JinjaIfNode(int Line, IReadOnlyList<JinjaIfBranch> Branches, IReadOnlyList<JinjaNode> ElseBody) : JinjaNode(Line);


    /// <summary>
    /// A branch of an if statement.
    /// </summary>
    /// <param name="Condition">The condition.</param>
    /// <param name="Body">The body.</param>
    internal sealed record JinjaIfBranch(JinjaNode Condition, IReadOnlyList<JinjaNode> Body);


    /// <summary>
    /// A for loop.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Targets">The loop variables, more than one when each item is unpacked.</param>
    /// <param name="Iterable">The expression that is looped over.</param>
    /// <param name="Condition">The condition an item must meet to be visited, null when there is none.</param>
    /// <param name="Body">The body.</param>
    /// <param name="ElseBody">The body that runs when no item was visited, empty when there is none.</param>
    internal sealed record JinjaForNode(int Line, IReadOnlyList<string> Targets, JinjaNode Iterable, JinjaNode Condition, IReadOnlyList<JinjaNode> Body, IReadOnlyList<JinjaNode> ElseBody) : JinjaNode(Line);


    /// <summary>
    /// A set statement that assigns the value of an expression to a variable or to an attribute of a namespace.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Name">The variable.</param>
    /// <param name="Attribute">The attribute of the namespace, null when the variable itself is set.</param>
    /// <param name="Value">The expression.</param>
    internal sealed record JinjaSetNode(int Line, string Name, string Attribute, JinjaNode Value) : JinjaNode(Line);


    /// <summary>
    /// A set block that assigns the text its body writes to a variable.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Name">The variable.</param>
    /// <param name="Body">The body.</param>
    internal sealed record JinjaSetBlockNode(int Line, string Name, IReadOnlyList<JinjaNode> Body) : JinjaNode(Line);


    /// <summary>
    /// A macro definition.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Name">The name of the macro.</param>
    /// <param name="Parameters">The parameters.</param>
    /// <param name="Body">The body.</param>
    internal sealed record JinjaMacroNode(int Line, string Name, IReadOnlyList<JinjaMacroParameter> Parameters, IReadOnlyList<JinjaNode> Body) : JinjaNode(Line);


    /// <summary>
    /// A parameter of a macro.
    /// </summary>
    /// <param name="Name">The name.</param>
    /// <param name="Default">The expression of the default value, null when the parameter has none.</param>
    internal sealed record JinjaMacroParameter(string Name, JinjaNode Default);


    /// <summary>
    /// A block that only groups its body, such as the generation block that marks the text of the assistant.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Body">The body.</param>
    internal sealed record JinjaGroupNode(int Line, IReadOnlyList<JinjaNode> Body) : JinjaNode(Line);


    /// <summary>
    /// A constant value.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Value">The value.</param>
    internal sealed record JinjaLiteralNode(int Line, JinjaValue Value) : JinjaNode(Line);


    /// <summary>
    /// A variable.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Name">The name.</param>
    internal sealed record JinjaNameNode(int Line, string Name) : JinjaNode(Line);


    /// <summary>
    /// A list or a tuple written in the template.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Items">The item expressions.</param>
    /// <param name="IsTuple">if set to <c>true</c> the items are written in parentheses.</param>
    internal sealed record JinjaListNode(int Line, IReadOnlyList<JinjaNode> Items, bool IsTuple) : JinjaNode(Line);


    /// <summary>
    /// A dictionary written in the template.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Entries">The entries.</param>
    internal sealed record JinjaDictionaryNode(int Line, IReadOnlyList<JinjaDictionaryEntry> Entries) : JinjaNode(Line);


    /// <summary>
    /// An entry of a dictionary written in the template.
    /// </summary>
    /// <param name="Key">The key expression.</param>
    /// <param name="Value">The value expression.</param>
    internal sealed record JinjaDictionaryEntry(JinjaNode Key, JinjaNode Value);


    /// <summary>
    /// An attribute read with a dot.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Target">The expression the attribute is read from.</param>
    /// <param name="Name">The name of the attribute.</param>
    internal sealed record JinjaAttributeNode(int Line, JinjaNode Target, string Name) : JinjaNode(Line);


    /// <summary>
    /// An item read with square brackets.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Target">The expression the item is read from.</param>
    /// <param name="Index">The index or key expression.</param>
    internal sealed record JinjaIndexNode(int Line, JinjaNode Target, JinjaNode Index) : JinjaNode(Line);


    /// <summary>
    /// A slice of a string or a list.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Target">The expression the slice is taken from.</param>
    /// <param name="Start">The start expression, null when it is left out.</param>
    /// <param name="Stop">The stop expression, null when it is left out.</param>
    /// <param name="Step">The step expression, null when it is left out.</param>
    internal sealed record JinjaSliceNode(int Line, JinjaNode Target, JinjaNode Start, JinjaNode Stop, JinjaNode Step) : JinjaNode(Line);


    /// <summary>
    /// A call of a function, a macro or a method.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Target">The expression that is called.</param>
    /// <param name="Arguments">The arguments.</param>
    internal sealed record JinjaCallNode(int Line, JinjaNode Target, IReadOnlyList<JinjaArgument> Arguments) : JinjaNode(Line);


    /// <summary>
    /// An argument of a call, a filter or a test.
    /// </summary>
    /// <param name="Name">The name of a keyword argument, null for a positional argument.</param>
    /// <param name="Value">The expression.</param>
    internal sealed record JinjaArgument(string Name, JinjaNode Value);


    /// <summary>
    /// A filter applied to a value.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Target">The expression the filter is applied to.</param>
    /// <param name="Name">The name of the filter.</param>
    /// <param name="Arguments">The arguments.</param>
    internal sealed record JinjaFilterNode(int Line, JinjaNode Target, string Name, IReadOnlyList<JinjaArgument> Arguments) : JinjaNode(Line);


    /// <summary>
    /// A test of a value.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Target">The expression that is tested.</param>
    /// <param name="Name">The name of the test.</param>
    /// <param name="Arguments">The arguments.</param>
    /// <param name="IsNegated">if set to <c>true</c> the test is written with not.</param>
    internal sealed record JinjaTestNode(int Line, JinjaNode Target, string Name, IReadOnlyList<JinjaArgument> Arguments, bool IsNegated) : JinjaNode(Line);


    /// <summary>
    /// An operator with one operand: not, minus or plus.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Operator">The operator.</param>
    /// <param name="Operand">The operand.</param>
    internal sealed record JinjaUnaryNode(int Line, string Operator, JinjaNode Operand) : JinjaNode(Line);


    /// <summary>
    /// An operator with two operands.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Operator">The operator.</param>
    /// <param name="Left">The left operand.</param>
    /// <param name="Right">The right operand.</param>
    internal sealed record JinjaBinaryNode(int Line, string Operator, JinjaNode Left, JinjaNode Right) : JinjaNode(Line);


    /// <summary>
    /// A conditional expression: one value if a condition holds, otherwise another.
    /// </summary>
    /// <param name="Line">The template line the node starts on.</param>
    /// <param name="Condition">The condition.</param>
    /// <param name="TrueValue">The expression when the condition holds.</param>
    /// <param name="FalseValue">The expression when it does not, null when there is no else.</param>
    internal sealed record JinjaConditionalNode(int Line, JinjaNode Condition, JinjaNode TrueValue, JinjaNode FalseValue) : JinjaNode(Line);
}
