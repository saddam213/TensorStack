using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace TensorStack.Common.Jinja
{
    /// <summary>
    /// Renders the nodes of a parsed template. Variables are scoped the way Jinja scopes them: a loop body and a macro have variables of their own, and a macro reads the variables of the template rather than those of its caller.
    /// </summary>
    internal sealed class JinjaInterpreter
    {
        private static readonly Dictionary<string, JinjaValue> _noNamedArguments = new Dictionary<string, JinjaValue>();
        private readonly Scope _globals = new Scope(null);
        private int _line;

        /// <summary>
        /// Initializes a new instance of the <see cref="JinjaInterpreter"/> class.
        /// </summary>
        /// <param name="context">The variables the template is rendered with.</param>
        public JinjaInterpreter(IEnumerable<KeyValuePair<string, JinjaValue>> context)
        {
            foreach (var function in JinjaBuiltins.GetFunctions())
            {
                _globals.Set(function.Key, function.Value);
            }

            foreach (var variable in context)
            {
                _globals.Set(variable.Key, variable.Value);
            }
        }


        /// <summary>
        /// Renders the template.
        /// </summary>
        /// <param name="nodes">The nodes of the template.</param>
        /// <exception cref="JinjaException">The template failed or raised an exception.</exception>
        public string Render(IReadOnlyList<JinjaNode> nodes)
        {
            try
            {
                var output = new StringBuilder();
                Execute(nodes, _globals, output);
                return output.ToString();
            }
            catch (JinjaException ex) when (ex.Line == 0)
            {
                throw new JinjaException(ex.Message, _line);
            }
            catch (InvalidCastException)
            {
                throw new JinjaException("A value of the wrong type was used.", _line);
            }
        }


        /// <summary>
        /// Executes statements.
        /// </summary>
        /// <param name="nodes">The statements.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="output">The output.</param>
        private void Execute(IReadOnlyList<JinjaNode> nodes, Scope scope, StringBuilder output)
        {
            foreach (var node in nodes)
            {
                _line = node.Line;
                switch (node)
                {
                    case JinjaTextNode text:
                        output.Append(text.Text);
                        break;
                    case JinjaOutputNode variable:
                        output.Append(Evaluate(variable.Expression, scope).ToString());
                        break;
                    case JinjaIfNode condition:
                        var branch = condition.Branches.FirstOrDefault(x => Evaluate(x.Condition, scope).IsTruthy());
                        Execute(branch == null ? condition.ElseBody : branch.Body, scope, output);
                        break;
                    case JinjaForNode loop:
                        ExecuteFor(loop, scope, output);
                        break;
                    case JinjaSetNode assignment:
                        ExecuteSet(assignment, scope);
                        break;
                    case JinjaSetBlockNode block:
                        var blockOutput = new StringBuilder();
                        Execute(block.Body, new Scope(scope), blockOutput);
                        scope.Set(block.Name, JinjaValue.FromString(blockOutput.ToString()));
                        break;
                    case JinjaMacroNode macro:
                        scope.Set(macro.Name, JinjaValue.FromFunction(CreateMacro(macro, scope)));
                        break;
                    case JinjaGroupNode group:
                        Execute(group.Body, scope, output);
                        break;
                    default:
                        throw new JinjaException("An expression can not be used as a statement.", node.Line);
                }
            }
        }


        /// <summary>
        /// Executes a for loop, each item is visited with a scope of its own that holds the loop variables and the loop object.
        /// </summary>
        /// <param name="node">The loop.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="output">The output.</param>
        private void ExecuteFor(JinjaForNode node, Scope scope, StringBuilder output)
        {
            var items = Evaluate(node.Iterable, scope).GetIterationItems();
            if (node.Condition != null)
                items = items.Where(x => Evaluate(node.Condition, CreateLoopScope(node, scope, x)).IsTruthy()).ToList();

            if (items.Count == 0)
            {
                Execute(node.ElseBody, scope, output);
                return;
            }

            for (int i = 0; i < items.Count; i++)
            {
                var loopScope = CreateLoopScope(node, scope, items[i]);
                loopScope.Set("loop", JinjaValue.CreateNamespace(new Dictionary<string, JinjaValue>
                {
                    ["index"] = JinjaValue.FromInteger(i + 1),
                    ["index0"] = JinjaValue.FromInteger(i),
                    ["revindex"] = JinjaValue.FromInteger(items.Count - i),
                    ["revindex0"] = JinjaValue.FromInteger(items.Count - i - 1),
                    ["first"] = JinjaValue.FromBoolean(i == 0),
                    ["last"] = JinjaValue.FromBoolean(i == items.Count - 1),
                    ["length"] = JinjaValue.FromInteger(items.Count),
                    ["previtem"] = i > 0 ? items[i - 1] : JinjaValue.Undefined,
                    ["nextitem"] = i < items.Count - 1 ? items[i + 1] : JinjaValue.Undefined
                }));
                Execute(node.Body, loopScope, output);
            }
        }


        /// <summary>
        /// Creates the scope of one loop item and assigns the loop variables, an item is unpacked when the loop has several.
        /// </summary>
        /// <param name="node">The loop.</param>
        /// <param name="scope">The scope the loop is in.</param>
        /// <param name="item">The item.</param>
        private static Scope CreateLoopScope(JinjaForNode node, Scope scope, JinjaValue item)
        {
            var loopScope = new Scope(scope);
            if (node.Targets.Count == 1)
            {
                loopScope.Set(node.Targets[0], item);
                return loopScope;
            }

            if (!item.IsSequence || item.Items.Count != node.Targets.Count)
                throw new JinjaException($"A loop item can not be unpacked into {node.Targets.Count} variables.", node.Line);

            for (int i = 0; i < node.Targets.Count; i++)
            {
                loopScope.Set(node.Targets[i], item.Items[i]);
            }
            return loopScope;
        }


        /// <summary>
        /// Executes a set statement.
        /// </summary>
        /// <param name="node">The statement.</param>
        /// <param name="scope">The scope.</param>
        private void ExecuteSet(JinjaSetNode node, Scope scope)
        {
            var value = Evaluate(node.Value, scope);
            if (node.Attribute == null)
            {
                scope.Set(node.Name, value);
                return;
            }

            var target = scope.Get(node.Name);
            if (target.Kind != JinjaValueKind.Namespace)
                throw new JinjaException($"'{node.Name}' is not a namespace, only a namespace can have an attribute set.", node.Line);

            target.Attributes[node.Attribute] = value;
        }


        /// <summary>
        /// Creates the function of a macro. A call renders the body with the arguments in a scope below the one the macro is defined in and returns the text.
        /// </summary>
        /// <param name="macro">The macro.</param>
        /// <param name="scope">The scope the macro is defined in.</param>
        private JinjaFunction CreateMacro(JinjaMacroNode macro, Scope scope)
        {
            return (arguments, namedArguments) =>
            {
                if (arguments.Count > macro.Parameters.Count)
                    throw new JinjaException($"The macro '{macro.Name}' takes {macro.Parameters.Count} arguments but was called with {arguments.Count}.");

                var unknown = namedArguments.Keys.FirstOrDefault(x => macro.Parameters.All(p => p.Name != x));
                if (unknown != null)
                    throw new JinjaException($"The macro '{macro.Name}' has no argument '{unknown}'.");

                var macroScope = new Scope(scope);
                for (int i = 0; i < macro.Parameters.Count; i++)
                {
                    var parameter = macro.Parameters[i];
                    if (i < arguments.Count)
                        macroScope.Set(parameter.Name, arguments[i]);
                    else if (namedArguments.TryGetValue(parameter.Name, out var value))
                        macroScope.Set(parameter.Name, value);
                    else
                        macroScope.Set(parameter.Name, parameter.Default == null ? JinjaValue.Undefined : Evaluate(parameter.Default, macroScope));
                }

                var line = _line;
                var output = new StringBuilder();
                Execute(macro.Body, macroScope, output);
                _line = line;
                return JinjaValue.FromString(output.ToString());
            };
        }


        /// <summary>
        /// Evaluates an expression.
        /// </summary>
        /// <param name="node">The expression.</param>
        /// <param name="scope">The scope.</param>
        private JinjaValue Evaluate(JinjaNode node, Scope scope)
        {
            _line = node.Line;
            switch (node)
            {
                case JinjaLiteralNode literal:
                    return literal.Value;
                case JinjaNameNode name:
                    return scope.Get(name.Name);
                case JinjaListNode list:
                    var items = list.Items.Select(x => Evaluate(x, scope)).ToList();
                    return list.IsTuple ? JinjaValue.FromTuple(items) : JinjaValue.FromList(items);
                case JinjaDictionaryNode dictionary:
                    return EvaluateDictionary(dictionary, scope);
                case JinjaAttributeNode attribute:
                    return GetAttribute(Evaluate(attribute.Target, scope), attribute.Name);
                case JinjaIndexNode index:
                    return GetItem(Evaluate(index.Target, scope), Evaluate(index.Index, scope));
                case JinjaSliceNode slice:
                    return GetSlice(slice, scope);
                case JinjaCallNode call:
                    return Call(call, scope);
                case JinjaFilterNode filter:
                    var filterValue = Evaluate(filter.Target, scope);
                    return JinjaBuiltins.ApplyFilter(filter.Name, filterValue, GetArguments(filter.Arguments, scope), GetNamedArguments(filter.Arguments, scope));
                case JinjaTestNode test:
                    var testValue = Evaluate(test.Target, scope);
                    return JinjaValue.FromBoolean(JinjaBuiltins.Test(test.Name, testValue, GetArguments(test.Arguments, scope)) != test.IsNegated);
                case JinjaUnaryNode unary:
                    return EvaluateUnary(unary, scope);
                case JinjaBinaryNode binary:
                    return EvaluateBinary(binary, scope);
                case JinjaConditionalNode conditional:
                    if (Evaluate(conditional.Condition, scope).IsTruthy())
                        return Evaluate(conditional.TrueValue, scope);

                    return conditional.FalseValue == null ? JinjaValue.Undefined : Evaluate(conditional.FalseValue, scope);
                default:
                    throw new JinjaException("A statement can not be used as an expression.", node.Line);
            }
        }


        /// <summary>
        /// Evaluates a dictionary written in the template.
        /// </summary>
        /// <param name="node">The dictionary.</param>
        /// <param name="scope">The scope.</param>
        private JinjaValue EvaluateDictionary(JinjaDictionaryNode node, Scope scope)
        {
            var dictionary = JinjaValue.CreateDictionary();
            foreach (var entry in node.Entries)
            {
                var key = Evaluate(entry.Key, scope);
                if (!key.IsString)
                    throw new JinjaException("Only strings are supported as dictionary keys.", node.Line);

                dictionary.Set(key.String, Evaluate(entry.Value, scope));
            }
            return dictionary;
        }


        /// <summary>
        /// Evaluates the positional arguments of a call.
        /// </summary>
        /// <param name="arguments">The arguments.</param>
        /// <param name="scope">The scope.</param>
        private List<JinjaValue> GetArguments(IReadOnlyList<JinjaArgument> arguments, Scope scope)
        {
            return arguments.Where(x => x.Name == null).Select(x => Evaluate(x.Value, scope)).ToList();
        }


        /// <summary>
        /// Evaluates the keyword arguments of a call.
        /// </summary>
        /// <param name="arguments">The arguments.</param>
        /// <param name="scope">The scope.</param>
        private Dictionary<string, JinjaValue> GetNamedArguments(IReadOnlyList<JinjaArgument> arguments, Scope scope)
        {
            if (arguments.All(x => x.Name == null))
                return _noNamedArguments;

            return arguments.Where(x => x.Name != null).ToDictionary(x => x.Name, x => Evaluate(x.Value, scope));
        }


        /// <summary>
        /// Calls a function or a macro, or a method when the call is written on an attribute.
        /// </summary>
        /// <param name="node">The call.</param>
        /// <param name="scope">The scope.</param>
        private JinjaValue Call(JinjaCallNode node, Scope scope)
        {
            if (node.Target is JinjaAttributeNode method)
            {
                var target = Evaluate(method.Target, scope);
                return JinjaBuiltins.CallMethod(target, method.Name, GetArguments(node.Arguments, scope), GetNamedArguments(node.Arguments, scope));
            }

            var function = Evaluate(node.Target, scope);
            if (function.Kind != JinjaValueKind.Function)
                throw new JinjaException($"{(node.Target is JinjaNameNode name ? $"'{name.Name}'" : "The value")} is not a function.", node.Line);

            return function.Function(GetArguments(node.Arguments, scope), GetNamedArguments(node.Arguments, scope));
        }


        /// <summary>
        /// Reads an attribute: a key of a dictionary or an attribute of a namespace. Anything else has no attributes, reading one from an undefined value is an error.
        /// </summary>
        /// <param name="target">The value.</param>
        /// <param name="name">The name of the attribute.</param>
        private static JinjaValue GetAttribute(JinjaValue target, string name)
        {
            switch (target.Kind)
            {
                case JinjaValueKind.Undefined:
                    throw new JinjaException($"'{name}' can not be read from an undefined value.");
                case JinjaValueKind.Dictionary:
                    return target.Get(name);
                case JinjaValueKind.Namespace:
                    return target.Attributes.TryGetValue(name, out var value) ? value : JinjaValue.Undefined;
                default:
                    return JinjaValue.Undefined;
            }
        }


        /// <summary>
        /// Reads an item: a key of a dictionary, or an index of a list or a string where a negative index counts from the end. An item that does not exist is undefined.
        /// </summary>
        /// <param name="target">The value.</param>
        /// <param name="index">The key or the index.</param>
        private static JinjaValue GetItem(JinjaValue target, JinjaValue index)
        {
            if (target.IsUndefined)
                throw new JinjaException("An item can not be read from an undefined value.");

            if (index.IsString)
                return GetAttribute(target, index.String);

            if (index.Kind != JinjaValueKind.Integer || (!target.IsSequence && !target.IsString))
                return JinjaValue.Undefined;

            var length = target.GetLength();
            var position = index.Integer < 0 ? index.Integer + length : index.Integer;
            if (position < 0 || position >= length)
                return JinjaValue.Undefined;

            if (!target.IsString)
                return target.Items[(int)position];

            var characters = target.GetCharacters();
            return JinjaValue.FromString(characters == null ? target.String[(int)position].ToString() : characters[(int)position]);
        }


        /// <summary>
        /// Takes a slice of a string or a list with the Python rules for a start, stop and step that are left out, negative or out of range.
        /// </summary>
        /// <param name="node">The slice.</param>
        /// <param name="scope">The scope.</param>
        private JinjaValue GetSlice(JinjaSliceNode node, Scope scope)
        {
            var target = Evaluate(node.Target, scope);
            if (!target.IsSequence && !target.IsString)
                throw new JinjaException($"A {target.GetTypeName()} value can not be sliced.", node.Line);

            var length = target.GetLength();
            var step = GetSliceBound(node.Step, scope) ?? 1;
            if (step == 0)
                throw new JinjaException("The step of a slice can not be zero.", node.Line);

            var first = step > 0 ? 0 : -1;
            var last = step > 0 ? length : length - 1;
            var start = GetSliceBound(node.Start, scope);
            var stop = GetSliceBound(node.Stop, scope);
            var from = start == null ? (step > 0 ? first : last) : Math.Clamp(start.Value < 0 ? start.Value + length : start.Value, first, last);
            var to = stop == null ? (step > 0 ? last : first) : Math.Clamp(stop.Value < 0 ? stop.Value + length : stop.Value, first, last);
            var indexes = new List<int>();
            for (long i = from; step > 0 ? i < to : i > to; i += step)
            {
                indexes.Add((int)i);
            }

            if (target.IsString)
            {
                var characters = target.GetCharacters();
                return JinjaValue.FromString(characters == null ? string.Concat(indexes.Select(x => target.String[x])) : string.Concat(indexes.Select(x => characters[x])));
            }

            var items = indexes.Select(x => target.Items[x]);
            return target.Kind == JinjaValueKind.Tuple ? JinjaValue.FromTuple(items) : JinjaValue.FromList(items);
        }


        /// <summary>
        /// Evaluates a bound of a slice, null when it is left out or none.
        /// </summary>
        /// <param name="node">The expression of the bound.</param>
        /// <param name="scope">The scope.</param>
        private long? GetSliceBound(JinjaNode node, Scope scope)
        {
            if (node == null)
                return null;

            var value = Evaluate(node, scope);
            if (value.IsNone)
                return null;

            if (value.Kind != JinjaValueKind.Integer)
                throw new JinjaException("The bounds of a slice must be whole numbers.", node.Line);

            return value.Integer;
        }


        /// <summary>
        /// Evaluates an operator with one operand.
        /// </summary>
        /// <param name="node">The operator.</param>
        /// <param name="scope">The scope.</param>
        private JinjaValue EvaluateUnary(JinjaUnaryNode node, Scope scope)
        {
            var operand = Evaluate(node.Operand, scope);
            if (node.Operator == "not")
                return JinjaValue.FromBoolean(!operand.IsTruthy());

            if (operand.Kind == JinjaValueKind.Float)
                return node.Operator == "-" ? JinjaValue.FromFloat(-operand.Float) : operand;

            var number = (long)operand.ToDouble();
            return JinjaValue.FromInteger(node.Operator == "-" ? -number : number);
        }


        /// <summary>
        /// Evaluates an operator with two operands, and and or return one of their operands and only evaluate the right one when it decides the result.
        /// </summary>
        /// <param name="node">The operator.</param>
        /// <param name="scope">The scope.</param>
        private JinjaValue EvaluateBinary(JinjaBinaryNode node, Scope scope)
        {
            var left = Evaluate(node.Left, scope);
            if (node.Operator == "and")
                return left.IsTruthy() ? Evaluate(node.Right, scope) : left;
            if (node.Operator == "or")
                return left.IsTruthy() ? left : Evaluate(node.Right, scope);

            var right = Evaluate(node.Right, scope);
            switch (node.Operator)
            {
                case "==":
                    return JinjaValue.FromBoolean(left.IsEqual(right));
                case "!=":
                    return JinjaValue.FromBoolean(!left.IsEqual(right));
                case "<":
                    return JinjaValue.FromBoolean(left.CompareTo(right) < 0);
                case ">":
                    return JinjaValue.FromBoolean(left.CompareTo(right) > 0);
                case "<=":
                    return JinjaValue.FromBoolean(left.CompareTo(right) <= 0);
                case ">=":
                    return JinjaValue.FromBoolean(left.CompareTo(right) >= 0);
                case "in":
                    return JinjaValue.FromBoolean(Contains(right, left));
                case "not in":
                    return JinjaValue.FromBoolean(!Contains(right, left));
                case "~":
                    return JinjaValue.FromString(left.ToString() + right.ToString());
                case "+":
                    return Add(left, right);
                default:
                    return Calculate(node.Operator, left, right);
            }
        }


        /// <summary>
        /// Determines whether a container has an item: a part of a string, an item of a list or a key of a dictionary.
        /// </summary>
        /// <param name="container">The container.</param>
        /// <param name="item">The item.</param>
        private static bool Contains(JinjaValue container, JinjaValue item)
        {
            switch (container.Kind)
            {
                case JinjaValueKind.Undefined:
                    return false;
                case JinjaValueKind.String:
                    if (!item.IsString)
                        throw new JinjaException($"A {item.GetTypeName()} value can not be searched for in a string.");

                    return container.String.Contains(item.String, StringComparison.Ordinal);
                case JinjaValueKind.List:
                case JinjaValueKind.Tuple:
                    return container.Items.Any(x => x.IsEqual(item));
                case JinjaValueKind.Dictionary:
                    return item.IsString && container.Entries.ContainsKey(item.String);
                default:
                    throw new JinjaException($"A {container.GetTypeName()} value can not be searched.");
            }
        }


        /// <summary>
        /// Adds two numbers or joins two strings, two lists or two tuples.
        /// </summary>
        /// <param name="left">The left operand.</param>
        /// <param name="right">The right operand.</param>
        private static JinjaValue Add(JinjaValue left, JinjaValue right)
        {
            if (left.IsString && right.IsString)
                return JinjaValue.FromString(left.String + right.String);

            if (left.IsSequence && left.Kind == right.Kind)
            {
                var items = left.Items.Concat(right.Items);
                return left.Kind == JinjaValueKind.Tuple ? JinjaValue.FromTuple(items) : JinjaValue.FromList(items);
            }

            if (left.IsNumber && right.IsNumber)
                return Calculate("+", left, right);

            throw new JinjaException($"A {left.GetTypeName()} value and a {right.GetTypeName()} value can not be added.");
        }


        /// <summary>
        /// Calculates with two numbers, whole numbers stay whole except for a division.
        /// </summary>
        /// <param name="op">The operator.</param>
        /// <param name="left">The left operand.</param>
        /// <param name="right">The right operand.</param>
        private static JinjaValue Calculate(string op, JinjaValue left, JinjaValue right)
        {
            if (!left.IsNumber || !right.IsNumber)
                throw new JinjaException($"The operator '{op}' is not supported between a {left.GetTypeName()} value and a {right.GetTypeName()} value.");

            var x = left.ToDouble();
            var y = right.ToDouble();
            if (y == 0 && (op == "/" || op == "//" || op == "%"))
                throw new JinjaException("A number can not be divided by zero.");

            var isWhole = left.Kind != JinjaValueKind.Float && right.Kind != JinjaValueKind.Float && op != "/" && !(op == "**" && y < 0);
            if (isWhole)
            {
                var a = (long)x;
                var b = (long)y;
                return JinjaValue.FromInteger(op switch
                {
                    "+" => a + b,
                    "-" => a - b,
                    "*" => a * b,
                    "//" => a / b - (a % b != 0 && (a < 0) != (b < 0) ? 1 : 0),
                    "%" => a % b + (a % b != 0 && (a % b < 0) != (b < 0) ? b : 0),
                    "**" => Power(a, b),
                    _ => throw new JinjaException($"The operator '{op}' is not supported.")
                });
            }

            return JinjaValue.FromFloat(op switch
            {
                "+" => x + y,
                "-" => x - y,
                "*" => x * y,
                "/" => x / y,
                "//" => Math.Floor(x / y),
                "%" => x - Math.Floor(x / y) * y,
                "**" => Math.Pow(x, y),
                _ => throw new JinjaException($"The operator '{op}' is not supported.")
            });
        }


        /// <summary>
        /// Raises a whole number to a whole power that is not negative.
        /// </summary>
        /// <param name="value">The number.</param>
        /// <param name="exponent">The power.</param>
        private static long Power(long value, long exponent)
        {
            var result = 1L;
            while (exponent > 0)
            {
                if ((exponent & 1) == 1)
                    result *= value;

                value *= value;
                exponent >>= 1;
            }
            return result;
        }


        /// <summary>
        /// The variables of a part of a template, a variable that is not set here is read from the scope around it.
        /// </summary>
        private sealed class Scope
        {
            private readonly Dictionary<string, JinjaValue> _variables = new Dictionary<string, JinjaValue>(StringComparer.Ordinal);
            private readonly Scope _parent;

            /// <summary>
            /// Initializes a new instance of the <see cref="Scope"/> class.
            /// </summary>
            /// <param name="parent">The scope around this one, null for the scope of the template.</param>
            public Scope(Scope parent)
            {
                _parent = parent;
            }


            /// <summary>
            /// Gets a variable, undefined when it is not set.
            /// </summary>
            /// <param name="name">The name.</param>
            public JinjaValue Get(string name)
            {
                for (var scope = this; scope != null; scope = scope._parent)
                {
                    if (scope._variables.TryGetValue(name, out var value))
                        return value;
                }
                return JinjaValue.Undefined;
            }


            /// <summary>
            /// Sets a variable in this scope.
            /// </summary>
            /// <param name="name">The name.</param>
            /// <param name="value">The value.</param>
            public void Set(string name, JinjaValue value)
            {
                _variables[name] = value;
            }
        }
    }
}
