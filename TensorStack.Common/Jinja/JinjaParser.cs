using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TensorStack.Common.Jinja
{
    /// <summary>
    /// Parses the tokens of a template into nodes. It covers the part of Jinja chat templates are written in, anything else is reported as not supported rather than rendered wrong.
    /// </summary>
    internal sealed class JinjaParser
    {
        private static readonly string[] _comparisons = ["==", "!=", "<", ">", "<=", ">="];
        private static readonly string[] _testEndNames = ["else", "or", "and"];
        private readonly List<JinjaToken> _tokens;
        private int _index;

        /// <summary>
        /// Initializes a new instance of the <see cref="JinjaParser"/> class.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        private JinjaParser(List<JinjaToken> tokens)
        {
            _tokens = tokens;
        }

        private JinjaToken Current => _tokens[_index];


        /// <summary>
        /// Parses a template.
        /// </summary>
        /// <param name="source">The template source.</param>
        /// <exception cref="JinjaException">The template is not valid or uses syntax that is not supported.</exception>
        public static IReadOnlyList<JinjaNode> Parse(string source)
        {
            var parser = new JinjaParser(JinjaLexer.Tokenize(source));
            return parser.ParseBody();
        }


        /// <summary>
        /// Parses statements up to a block tag with one of the end names, the name itself is left for the caller to read. Without end names the whole template is parsed.
        /// </summary>
        /// <param name="endNames">The names of the tags that end the body.</param>
        private List<JinjaNode> ParseBody(params string[] endNames)
        {
            var nodes = new List<JinjaNode>();
            while (true)
            {
                var token = Current;
                switch (token.Kind)
                {
                    case JinjaTokenKind.Text:
                        nodes.Add(new JinjaTextNode(token.Line, token.Text));
                        _index++;
                        break;
                    case JinjaTokenKind.VariableStart:
                        _index++;
                        nodes.Add(new JinjaOutputNode(token.Line, ParseExpression()));
                        Expect(JinjaTokenKind.VariableEnd);
                        break;
                    case JinjaTokenKind.BlockStart:
                        _index++;
                        if (Current.Kind == JinjaTokenKind.Name && endNames.Contains(Current.Text))
                            return nodes;

                        nodes.Add(ParseStatement());
                        break;
                    default:
                        if (endNames.Length > 0)
                            throw new JinjaException($"The template ended where '{string.Join("' or '", endNames)}' was expected.", token.Line);

                        return nodes;
                }
            }
        }


        /// <summary>
        /// Parses the statement of a block tag.
        /// </summary>
        private JinjaNode ParseStatement()
        {
            var token = Current;
            var name = ExpectName();
            switch (name)
            {
                case "if":
                    return ParseIf(token.Line);
                case "for":
                    return ParseFor(token.Line);
                case "set":
                    return ParseSet(token.Line);
                case "macro":
                    return ParseMacro(token.Line);
                case "generation":
                    Expect(JinjaTokenKind.BlockEnd);
                    return new JinjaGroupNode(token.Line, ParseEnd("endgeneration"));
                default:
                    throw new JinjaException($"The '{name}' statement is not supported.", token.Line);
            }
        }


        /// <summary>
        /// Parses a body and the tag that ends it.
        /// </summary>
        /// <param name="endName">The name of the tag that ends the body.</param>
        private List<JinjaNode> ParseEnd(string endName)
        {
            var body = ParseBody(endName);
            _index++;
            Expect(JinjaTokenKind.BlockEnd);
            return body;
        }


        /// <summary>
        /// Parses an if statement.
        /// </summary>
        /// <param name="line">The line of the statement.</param>
        private JinjaNode ParseIf(int line)
        {
            var branches = new List<JinjaIfBranch>();
            var elseBody = new List<JinjaNode>();
            while (true)
            {
                var condition = ParseExpression();
                Expect(JinjaTokenKind.BlockEnd);
                branches.Add(new JinjaIfBranch(condition, ParseBody("elif", "else", "endif")));
                var name = ExpectName();
                if (name == "elif")
                    continue;

                if (name == "else")
                {
                    Expect(JinjaTokenKind.BlockEnd);
                    elseBody = ParseBody("endif");
                    _index++;
                }
                Expect(JinjaTokenKind.BlockEnd);
                return new JinjaIfNode(line, branches, elseBody);
            }
        }


        /// <summary>
        /// Parses a for loop.
        /// </summary>
        /// <param name="line">The line of the statement.</param>
        private JinjaNode ParseFor(int line)
        {
            var targets = new List<string>();
            var isGrouped = IsOperator("(");
            if (isGrouped)
                _index++;

            targets.Add(ExpectName());
            while (IsOperator(","))
            {
                _index++;
                targets.Add(ExpectName());
            }

            if (isGrouped)
                ExpectOperator(")");

            if (ExpectName() != "in")
                throw new JinjaException("A for loop needs 'in' after its variables.", line);

            var iterable = ParseOr();
            var condition = default(JinjaNode);
            if (IsName("if"))
            {
                _index++;
                condition = ParseExpression();
            }

            Expect(JinjaTokenKind.BlockEnd);
            var body = ParseBody("else", "endfor");
            var elseBody = new List<JinjaNode>();
            if (ExpectName() == "else")
            {
                Expect(JinjaTokenKind.BlockEnd);
                elseBody = ParseBody("endfor");
                _index++;
            }
            Expect(JinjaTokenKind.BlockEnd);
            return new JinjaForNode(line, targets, iterable, condition, body, elseBody);
        }


        /// <summary>
        /// Parses a set statement or a set block.
        /// </summary>
        /// <param name="line">The line of the statement.</param>
        private JinjaNode ParseSet(int line)
        {
            var name = ExpectName();
            var attribute = default(string);
            if (IsOperator("."))
            {
                _index++;
                attribute = ExpectName();
            }

            if (IsOperator("="))
            {
                _index++;
                var value = ParseExpression();
                Expect(JinjaTokenKind.BlockEnd);
                return new JinjaSetNode(line, name, attribute, value);
            }

            if (attribute != null)
                throw new JinjaException("A set block can not assign to an attribute.", line);

            Expect(JinjaTokenKind.BlockEnd);
            return new JinjaSetBlockNode(line, name, ParseEnd("endset"));
        }


        /// <summary>
        /// Parses a macro definition.
        /// </summary>
        /// <param name="line">The line of the statement.</param>
        private JinjaNode ParseMacro(int line)
        {
            var name = ExpectName();
            var parameters = new List<JinjaMacroParameter>();
            ExpectOperator("(");
            while (!IsOperator(")"))
            {
                var parameter = ExpectName();
                var defaultValue = default(JinjaNode);
                if (IsOperator("="))
                {
                    _index++;
                    defaultValue = ParseExpression();
                }

                parameters.Add(new JinjaMacroParameter(parameter, defaultValue));
                if (!IsOperator(","))
                    break;

                _index++;
            }
            ExpectOperator(")");
            Expect(JinjaTokenKind.BlockEnd);
            return new JinjaMacroNode(line, name, parameters, ParseEnd("endmacro"));
        }


        /// <summary>
        /// Parses an expression.
        /// </summary>
        private JinjaNode ParseExpression()
        {
            var line = Current.Line;
            var value = ParseOr();
            while (IsName("if"))
            {
                _index++;
                var condition = ParseOr();
                var other = default(JinjaNode);
                if (IsName("else"))
                {
                    _index++;
                    other = ParseExpression();
                }
                value = new JinjaConditionalNode(line, condition, value, other);
            }
            return value;
        }


        /// <summary>
        /// Parses an or expression.
        /// </summary>
        private JinjaNode ParseOr()
        {
            var line = Current.Line;
            var left = ParseAnd();
            while (IsName("or"))
            {
                _index++;
                left = new JinjaBinaryNode(line, "or", left, ParseAnd());
            }
            return left;
        }


        /// <summary>
        /// Parses an and expression.
        /// </summary>
        private JinjaNode ParseAnd()
        {
            var line = Current.Line;
            var left = ParseNot();
            while (IsName("and"))
            {
                _index++;
                left = new JinjaBinaryNode(line, "and", left, ParseNot());
            }
            return left;
        }


        /// <summary>
        /// Parses a not expression.
        /// </summary>
        private JinjaNode ParseNot()
        {
            if (!IsName("not"))
                return ParseCompare();

            var line = Current.Line;
            _index++;
            return new JinjaUnaryNode(line, "not", ParseNot());
        }


        /// <summary>
        /// Parses a comparison, a chain of comparisons holds when each pair of neighbours does.
        /// </summary>
        private JinjaNode ParseCompare()
        {
            var line = Current.Line;
            var left = ParseAdditive();
            var result = default(JinjaNode);
            while (true)
            {
                var op = default(string);
                if (Current.Kind == JinjaTokenKind.Operator && _comparisons.Contains(Current.Text))
                    op = Current.Text;
                else if (IsName("in"))
                    op = "in";
                else if (IsName("not") && _tokens[_index + 1].Kind == JinjaTokenKind.Name && _tokens[_index + 1].Text == "in")
                    op = "not in";
                else
                    return result ?? left;

                _index += op == "not in" ? 2 : 1;
                var right = ParseAdditive();
                var comparison = new JinjaBinaryNode(line, op, left, right);
                result = result == null ? comparison : new JinjaBinaryNode(line, "and", result, comparison);
                left = right;
            }
        }


        /// <summary>
        /// Parses additions and subtractions.
        /// </summary>
        private JinjaNode ParseAdditive()
        {
            var line = Current.Line;
            var left = ParseConcat();
            while (IsOperator("+") || IsOperator("-"))
            {
                var op = Current.Text;
                _index++;
                left = new JinjaBinaryNode(line, op, left, ParseConcat());
            }
            return left;
        }


        /// <summary>
        /// Parses text concatenations.
        /// </summary>
        private JinjaNode ParseConcat()
        {
            var line = Current.Line;
            var left = ParseMultiplicative();
            while (IsOperator("~"))
            {
                _index++;
                left = new JinjaBinaryNode(line, "~", left, ParseMultiplicative());
            }
            return left;
        }


        /// <summary>
        /// Parses multiplications, divisions and remainders.
        /// </summary>
        private JinjaNode ParseMultiplicative()
        {
            var line = Current.Line;
            var left = ParsePower();
            while (IsOperator("*") || IsOperator("/") || IsOperator("//") || IsOperator("%"))
            {
                var op = Current.Text;
                _index++;
                left = new JinjaBinaryNode(line, op, left, ParsePower());
            }
            return left;
        }


        /// <summary>
        /// Parses powers.
        /// </summary>
        private JinjaNode ParsePower()
        {
            var line = Current.Line;
            var left = ParseUnary(true);
            while (IsOperator("**"))
            {
                _index++;
                left = new JinjaBinaryNode(line, "**", left, ParseUnary(true));
            }
            return left;
        }


        /// <summary>
        /// Parses a value with its sign, the attributes, items and calls that follow it and its filters and tests.
        /// </summary>
        /// <param name="isFiltered">if set to <c>true</c> filters and tests are read, they bind tighter than a sign.</param>
        private JinjaNode ParseUnary(bool isFiltered)
        {
            var token = Current;
            var node = default(JinjaNode);
            if (IsOperator("-") || IsOperator("+"))
            {
                _index++;
                node = new JinjaUnaryNode(token.Line, token.Text, ParseUnary(false));
            }
            else
            {
                node = ParsePrimary();
            }

            node = ParsePostfix(node);
            return isFiltered ? ParseFilters(node) : node;
        }


        /// <summary>
        /// Parses a name, a constant or a collection.
        /// </summary>
        private JinjaNode ParsePrimary()
        {
            var token = Current;
            _index++;
            switch (token.Kind)
            {
                case JinjaTokenKind.Name:
                    return token.Text switch
                    {
                        "true" or "True" => new JinjaLiteralNode(token.Line, JinjaValue.True),
                        "false" or "False" => new JinjaLiteralNode(token.Line, JinjaValue.False),
                        "none" or "None" => new JinjaLiteralNode(token.Line, JinjaValue.None),
                        _ => new JinjaNameNode(token.Line, token.Text)
                    };
                case JinjaTokenKind.String:
                    var text = new StringBuilder(token.Text);
                    while (Current.Kind == JinjaTokenKind.String)
                    {
                        text.Append(Current.Text);
                        _index++;
                    }
                    return new JinjaLiteralNode(token.Line, JinjaValue.FromString(text.ToString()));
                case JinjaTokenKind.Integer:
                    return new JinjaLiteralNode(token.Line, JinjaValue.FromInteger(long.Parse(token.Text, CultureInfo.InvariantCulture)));
                case JinjaTokenKind.Float:
                    return new JinjaLiteralNode(token.Line, JinjaValue.FromFloat(double.Parse(token.Text, CultureInfo.InvariantCulture)));
                case JinjaTokenKind.Operator when token.Text == "(":
                    return ParseGroup(token.Line);
                case JinjaTokenKind.Operator when token.Text == "[":
                    return new JinjaListNode(token.Line, ParseItems("]"), false);
                case JinjaTokenKind.Operator when token.Text == "{":
                    return ParseDictionary(token.Line);
                default:
                    throw new JinjaException($"Unexpected {Describe(token)}.", token.Line);
            }
        }


        /// <summary>
        /// Parses an expression in parentheses, a tuple when it has a comma.
        /// </summary>
        /// <param name="line">The line of the opening parenthesis.</param>
        private JinjaNode ParseGroup(int line)
        {
            if (IsOperator(")"))
            {
                _index++;
                return new JinjaListNode(line, [], true);
            }

            var first = ParseExpression();
            if (!IsOperator(","))
            {
                ExpectOperator(")");
                return first;
            }

            _index++;
            var items = new List<JinjaNode> { first };
            items.AddRange(ParseItems(")"));
            return new JinjaListNode(line, items, true);
        }


        /// <summary>
        /// Parses expressions separated by commas up to a closing bracket.
        /// </summary>
        /// <param name="end">The closing bracket.</param>
        private List<JinjaNode> ParseItems(string end)
        {
            var items = new List<JinjaNode>();
            while (!IsOperator(end))
            {
                items.Add(ParseExpression());
                if (!IsOperator(","))
                    break;

                _index++;
            }
            ExpectOperator(end);
            return items;
        }


        /// <summary>
        /// Parses a dictionary.
        /// </summary>
        /// <param name="line">The line of the opening brace.</param>
        private JinjaNode ParseDictionary(int line)
        {
            var entries = new List<JinjaDictionaryEntry>();
            while (!IsOperator("}"))
            {
                var key = ParseExpression();
                ExpectOperator(":");
                entries.Add(new JinjaDictionaryEntry(key, ParseExpression()));
                if (!IsOperator(","))
                    break;

                _index++;
            }
            ExpectOperator("}");
            return new JinjaDictionaryNode(line, entries);
        }


        /// <summary>
        /// Parses the attributes, items, slices and calls that follow a value.
        /// </summary>
        /// <param name="node">The value.</param>
        private JinjaNode ParsePostfix(JinjaNode node)
        {
            while (true)
            {
                var line = Current.Line;
                if (IsOperator("."))
                {
                    _index++;
                    var token = Current;
                    if (token.Kind != JinjaTokenKind.Name && token.Kind != JinjaTokenKind.Integer)
                        throw new JinjaException($"Expected a name after '.' but found {Describe(token)}.", token.Line);

                    _index++;
                    node = token.Kind == JinjaTokenKind.Name
                        ? new JinjaAttributeNode(line, node, token.Text)
                        : new JinjaIndexNode(line, node, new JinjaLiteralNode(line, JinjaValue.FromInteger(long.Parse(token.Text, CultureInfo.InvariantCulture))));
                }
                else if (IsOperator("["))
                {
                    _index++;
                    node = ParseSubscript(line, node);
                }
                else if (IsOperator("("))
                {
                    node = new JinjaCallNode(line, node, ParseArguments());
                }
                else
                {
                    return node;
                }
            }
        }


        /// <summary>
        /// Parses an index or a slice in square brackets.
        /// </summary>
        /// <param name="line">The line of the opening bracket.</param>
        /// <param name="target">The value that is indexed.</param>
        private JinjaNode ParseSubscript(int line, JinjaNode target)
        {
            var start = default(JinjaNode);
            var stop = default(JinjaNode);
            var step = default(JinjaNode);
            if (!IsOperator(":"))
            {
                start = ParseExpression();
                if (IsOperator("]"))
                {
                    _index++;
                    return new JinjaIndexNode(line, target, start);
                }
            }

            ExpectOperator(":");
            if (!IsOperator(":") && !IsOperator("]"))
                stop = ParseExpression();

            if (IsOperator(":"))
            {
                _index++;
                if (!IsOperator("]"))
                    step = ParseExpression();
            }
            ExpectOperator("]");
            return new JinjaSliceNode(line, target, start, stop, step);
        }


        /// <summary>
        /// Parses the filters, tests and calls that follow a value.
        /// </summary>
        /// <param name="node">The value.</param>
        private JinjaNode ParseFilters(JinjaNode node)
        {
            while (true)
            {
                var line = Current.Line;
                if (IsOperator("|"))
                {
                    _index++;
                    var name = ExpectName();
                    node = new JinjaFilterNode(line, node, name, IsOperator("(") ? ParseArguments() : []);
                }
                else if (IsName("is"))
                {
                    _index++;
                    node = ParseTest(line, node);
                }
                else if (IsOperator("("))
                {
                    node = new JinjaCallNode(line, node, ParseArguments());
                }
                else
                {
                    return node;
                }
            }
        }


        /// <summary>
        /// Parses a test, its argument is written in parentheses or as one value after the name.
        /// </summary>
        /// <param name="line">The line of the test.</param>
        /// <param name="target">The value that is tested.</param>
        private JinjaNode ParseTest(int line, JinjaNode target)
        {
            var isNegated = IsName("not");
            if (isNegated)
                _index++;

            var name = ExpectName();
            var arguments = new List<JinjaArgument>();
            var token = Current;
            if (IsOperator("("))
                arguments = ParseArguments();
            else if (token.Kind == JinjaTokenKind.String || token.Kind == JinjaTokenKind.Integer || token.Kind == JinjaTokenKind.Float || IsOperator("[") || IsOperator("{") || (token.Kind == JinjaTokenKind.Name && !_testEndNames.Contains(token.Text)))
                arguments.Add(new JinjaArgument(null, ParsePostfix(ParsePrimary())));

            return new JinjaTestNode(line, target, name, arguments, isNegated);
        }


        /// <summary>
        /// Parses the arguments of a call in parentheses.
        /// </summary>
        private List<JinjaArgument> ParseArguments()
        {
            var arguments = new List<JinjaArgument>();
            ExpectOperator("(");
            while (!IsOperator(")"))
            {
                var name = default(string);
                if (Current.Kind == JinjaTokenKind.Name && _tokens[_index + 1].Kind == JinjaTokenKind.Operator && _tokens[_index + 1].Text == "=")
                {
                    name = Current.Text;
                    _index += 2;
                }
                else if (arguments.Any(x => x.Name != null))
                {
                    throw new JinjaException("A positional argument can not follow a keyword argument.", Current.Line);
                }

                arguments.Add(new JinjaArgument(name, ParseExpression()));
                if (!IsOperator(","))
                    break;

                _index++;
            }
            ExpectOperator(")");
            return arguments;
        }


        /// <summary>
        /// Determines whether the current token is the name.
        /// </summary>
        /// <param name="name">The name.</param>
        private bool IsName(string name)
        {
            return Current.Kind == JinjaTokenKind.Name && Current.Text == name;
        }


        /// <summary>
        /// Determines whether the current token is the operator.
        /// </summary>
        /// <param name="op">The operator.</param>
        private bool IsOperator(string op)
        {
            return Current.Kind == JinjaTokenKind.Operator && Current.Text == op;
        }


        /// <summary>
        /// Reads a token of the type.
        /// </summary>
        /// <param name="kind">The type of the token.</param>
        /// <exception cref="JinjaException">The current token is of another type.</exception>
        private void Expect(JinjaTokenKind kind)
        {
            if (Current.Kind != kind)
                throw new JinjaException($"Expected {(kind == JinjaTokenKind.VariableEnd ? "'}}'" : "'%}'")} but found {Describe(Current)}.", Current.Line);

            _index++;
        }


        /// <summary>
        /// Reads a name.
        /// </summary>
        /// <exception cref="JinjaException">The current token is not a name.</exception>
        private string ExpectName()
        {
            var token = Current;
            if (token.Kind != JinjaTokenKind.Name)
                throw new JinjaException($"Expected a name but found {Describe(token)}.", token.Line);

            _index++;
            return token.Text;
        }


        /// <summary>
        /// Reads the operator.
        /// </summary>
        /// <param name="op">The operator.</param>
        /// <exception cref="JinjaException">The current token is not the operator.</exception>
        private void ExpectOperator(string op)
        {
            if (!IsOperator(op))
                throw new JinjaException($"Expected '{op}' but found {Describe(Current)}.", Current.Line);

            _index++;
        }


        /// <summary>
        /// Describes a token for an error message.
        /// </summary>
        /// <param name="token">The token.</param>
        private static string Describe(JinjaToken token)
        {
            return token.Kind switch
            {
                JinjaTokenKind.End => "the end of the template",
                JinjaTokenKind.BlockEnd => "'%}'",
                JinjaTokenKind.VariableEnd => "'}}'",
                JinjaTokenKind.Text => "text",
                _ => $"'{token.Text}'"
            };
        }
    }
}
