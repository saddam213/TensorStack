using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace TensorStack.Common.Jinja
{
    /// <summary>
    /// The type of a template token.
    /// </summary>
    internal enum JinjaTokenKind
    {
        Text = 0,
        VariableStart = 1,
        VariableEnd = 2,
        BlockStart = 3,
        BlockEnd = 4,
        Name = 5,
        String = 6,
        Integer = 7,
        Float = 8,
        Operator = 9,
        End = 10
    }


    /// <summary>
    /// A token of a template.
    /// </summary>
    /// <param name="Kind">The type of the token.</param>
    /// <param name="Text">The text of the token, the decoded value for a string.</param>
    /// <param name="Line">The template line the token starts on.</param>
    internal sealed record JinjaToken(JinjaTokenKind Kind, string Text, int Line);


    /// <summary>
    /// Splits a template into text and the tokens of its tags. White space is handled the way chat templates are rendered: a minus sign in a tag removes the white space beside it, the line break after a block tag is removed (trim_blocks) and so is the indent in front of one (lstrip_blocks).
    /// </summary>
    internal sealed class JinjaLexer
    {
        private static readonly string[] _operators = ["//", "**", "==", "!=", "<=", ">=", "+", "-", "*", "/", "%", "~", "<", ">", "=", ".", ":", "|", ",", "(", ")", "[", "]", "{", "}"];
        private readonly List<JinjaToken> _tokens = new List<JinjaToken>();
        private readonly string _source;
        private int _position;
        private int _line = 1;
        private int _depth;
        private bool _isLineStart = true;

        /// <summary>
        /// Initializes a new instance of the <see cref="JinjaLexer"/> class.
        /// </summary>
        /// <param name="source">The template source.</param>
        private JinjaLexer(string source)
        {
            var text = source.Replace("\r\n", "\n").Replace('\r', '\n');
            _source = text.EndsWith('\n') ? text[..^1] : text;
        }


        /// <summary>
        /// Splits a template into tokens.
        /// </summary>
        /// <param name="source">The template source.</param>
        /// <exception cref="JinjaException">The template has a tag that is not closed or a character that is not part of the language.</exception>
        public static List<JinjaToken> Tokenize(string source)
        {
            var lexer = new JinjaLexer(source);
            lexer.Read();
            return lexer._tokens;
        }


        /// <summary>
        /// Reads the template: text up to the next tag, then the tag.
        /// </summary>
        private void Read()
        {
            while (_position < _source.Length)
            {
                var start = FindTagStart();
                if (start < 0)
                {
                    AddText(_source[_position..]);
                    break;
                }

                var text = _source[_position..start];
                var type = _source[start + 1];
                var sign = start + 2 < _source.Length ? _source[start + 2] : '\0';
                var hasSign = sign == '-' || sign == '+';
                if (sign == '-')
                    AddText(text, text.TrimEnd());
                else if (sign != '+' && type != '{')
                    AddText(text, RemoveIndent(text));
                else
                    AddText(text);

                _position = start + (hasSign ? 3 : 2);
                if (type == '#')
                    ReadComment();
                else
                    ReadTag(type == '%');
            }
            _tokens.Add(new JinjaToken(JinjaTokenKind.End, string.Empty, _line));
        }


        /// <summary>
        /// Finds the start of the next tag, -1 when the rest of the template is text.
        /// </summary>
        private int FindTagStart()
        {
            for (int i = _position; i < _source.Length - 1; i++)
            {
                if (_source[i] == '{' && (_source[i + 1] == '{' || _source[i + 1] == '%' || _source[i + 1] == '#'))
                    return i;
            }
            return -1;
        }


        /// <summary>
        /// Removes the indent in front of a block tag or a comment when the tag is the first thing on its line.
        /// </summary>
        /// <param name="text">The text in front of the tag.</param>
        private string RemoveIndent(string text)
        {
            var lineStart = text.LastIndexOf('\n') + 1;
            if (lineStart == 0 && !_isLineStart)
                return text;

            return string.IsNullOrWhiteSpace(text[lineStart..]) ? text[..lineStart] : text;
        }


        /// <summary>
        /// Adds a text token.
        /// </summary>
        /// <param name="text">The text.</param>
        private void AddText(string text)
        {
            AddText(text, text);
        }


        /// <summary>
        /// Adds a text token for the part of the text that is left after its white space was removed, the lines of all of the text are counted.
        /// </summary>
        /// <param name="text">The text as it is in the template.</param>
        /// <param name="output">The text to output.</param>
        private void AddText(string text, string output)
        {
            if (output.Length > 0)
                _tokens.Add(new JinjaToken(JinjaTokenKind.Text, output, _line));

            CountLines(text);
        }


        /// <summary>
        /// Counts the line breaks of template text that was read.
        /// </summary>
        /// <param name="text">The text.</param>
        private void CountLines(string text)
        {
            foreach (var character in text)
            {
                if (character == '\n')
                    _line++;
            }
        }


        /// <summary>
        /// Reads a comment, it produces no token.
        /// </summary>
        private void ReadComment()
        {
            var end = _source.IndexOf("#}", _position, StringComparison.Ordinal);
            if (end < 0)
                throw new JinjaException("The comment is not closed.", _line);

            var sign = end > _position ? _source[end - 1] : '\0';
            CountLines(_source[_position..end]);
            _position = end + 2;
            SkipAfterTag(sign, true);
        }


        /// <summary>
        /// Reads the tokens of a tag up to its end.
        /// </summary>
        /// <param name="isBlock">if set to <c>true</c> the tag is a block tag, otherwise a variable tag.</param>
        private void ReadTag(bool isBlock)
        {
            var startLine = _line;
            var end = isBlock ? "%}" : "}}";
            _tokens.Add(new JinjaToken(isBlock ? JinjaTokenKind.BlockStart : JinjaTokenKind.VariableStart, string.Empty, _line));
            _depth = 0;
            while (true)
            {
                SkipWhiteSpace();
                if (_position >= _source.Length)
                    throw new JinjaException("The tag is not closed.", startLine);

                if (_depth == 0)
                {
                    var sign = _source[_position];
                    var hasSign = sign == '-' || (isBlock && sign == '+');
                    if (string.CompareOrdinal(_source, _position + (hasSign ? 1 : 0), end, 0, 2) == 0)
                    {
                        _tokens.Add(new JinjaToken(isBlock ? JinjaTokenKind.BlockEnd : JinjaTokenKind.VariableEnd, string.Empty, _line));
                        _position += hasSign ? 3 : 2;
                        SkipAfterTag(hasSign ? sign : '\0', isBlock);
                        return;
                    }
                }
                ReadToken();
            }
        }


        /// <summary>
        /// Skips the text a tag end removes: all white space after a minus sign, otherwise the line break after a block tag or a comment.
        /// </summary>
        /// <param name="sign">The sign in front of the tag end.</param>
        /// <param name="isBlock">if set to <c>true</c> the tag is a block tag or a comment.</param>
        private void SkipAfterTag(char sign, bool isBlock)
        {
            _isLineStart = false;
            if (sign == '-')
            {
                var start = _position;
                SkipWhiteSpace();
                _isLineStart = _position > start && _source[_position - 1] == '\n';
            }
            else if (isBlock && sign != '+' && _position < _source.Length && _source[_position] == '\n')
            {
                _position++;
                _line++;
                _isLineStart = true;
            }
        }


        /// <summary>
        /// Skips white space and counts its line breaks.
        /// </summary>
        private void SkipWhiteSpace()
        {
            while (_position < _source.Length && char.IsWhiteSpace(_source[_position]))
            {
                if (_source[_position] == '\n')
                    _line++;

                _position++;
            }
        }


        /// <summary>
        /// Reads one token of a tag: a name, a number, a string or an operator.
        /// </summary>
        private void ReadToken()
        {
            var character = _source[_position];
            if (char.IsLetter(character) || character == '_')
            {
                var start = _position;
                while (_position < _source.Length && (char.IsLetterOrDigit(_source[_position]) || _source[_position] == '_'))
                {
                    _position++;
                }
                _tokens.Add(new JinjaToken(JinjaTokenKind.Name, _source[start.._position], _line));
                return;
            }

            if (char.IsAsciiDigit(character))
            {
                ReadNumber();
                return;
            }

            if (character == '\'' || character == '"')
            {
                ReadString(character);
                return;
            }

            foreach (var op in _operators)
            {
                if (string.CompareOrdinal(_source, _position, op, 0, op.Length) != 0)
                    continue;

                if (op == "(" || op == "[" || op == "{")
                    _depth++;
                else if (op == ")" || op == "]" || op == "}")
                    _depth--;

                _tokens.Add(new JinjaToken(JinjaTokenKind.Operator, op, _line));
                _position += op.Length;
                return;
            }
            throw new JinjaException($"Unexpected character '{character}'.", _line);
        }


        /// <summary>
        /// Reads a whole or a floating point number.
        /// </summary>
        private void ReadNumber()
        {
            var start = _position;
            var isFloat = false;
            ReadDigits();
            if (_position + 1 < _source.Length && _source[_position] == '.' && char.IsAsciiDigit(_source[_position + 1]))
            {
                isFloat = true;
                _position++;
                ReadDigits();
            }

            if (_position < _source.Length && (_source[_position] == 'e' || _source[_position] == 'E'))
            {
                var exponent = _position + 1;
                if (exponent < _source.Length && (_source[exponent] == '+' || _source[exponent] == '-'))
                    exponent++;

                if (exponent < _source.Length && char.IsAsciiDigit(_source[exponent]))
                {
                    isFloat = true;
                    _position = exponent;
                    ReadDigits();
                }
            }
            _tokens.Add(new JinjaToken(isFloat ? JinjaTokenKind.Float : JinjaTokenKind.Integer, _source[start.._position], _line));
        }


        /// <summary>
        /// Reads a run of digits.
        /// </summary>
        private void ReadDigits()
        {
            while (_position < _source.Length && char.IsAsciiDigit(_source[_position]))
            {
                _position++;
            }
        }


        /// <summary>
        /// Reads a string and decodes its escape sequences the way Python does, a sequence that is not known is kept as it is written.
        /// </summary>
        /// <param name="quote">The quote the string is written in.</param>
        private void ReadString(char quote)
        {
            var startLine = _line;
            var builder = new StringBuilder();
            _position++;
            while (true)
            {
                if (_position >= _source.Length)
                    throw new JinjaException("The string is not closed.", startLine);

                var character = _source[_position++];
                if (character == quote)
                    break;

                if (character == '\n')
                    _line++;

                if (character != '\\' || _position >= _source.Length)
                {
                    builder.Append(character);
                    continue;
                }

                var escape = _source[_position++];
                switch (escape)
                {
                    case '\n': _line++; break;
                    case '\\': builder.Append('\\'); break;
                    case '\'': builder.Append('\''); break;
                    case '"': builder.Append('"'); break;
                    case 'n': builder.Append('\n'); break;
                    case 'r': builder.Append('\r'); break;
                    case 't': builder.Append('\t'); break;
                    case 'a': builder.Append('\a'); break;
                    case 'b': builder.Append('\b'); break;
                    case 'f': builder.Append('\f'); break;
                    case 'v': builder.Append('\v'); break;
                    case 'x': AppendCodePoint(builder, escape, 2); break;
                    case 'u': AppendCodePoint(builder, escape, 4); break;
                    case 'U': AppendCodePoint(builder, escape, 8); break;
                    default:
                        if (escape >= '0' && escape <= '7')
                        {
                            var value = escape - '0';
                            for (int i = 0; i < 2 && _position < _source.Length && _source[_position] >= '0' && _source[_position] <= '7'; i++)
                            {
                                value = value * 8 + (_source[_position++] - '0');
                            }
                            builder.Append((char)value);
                        }
                        else
                        {
                            builder.Append('\\').Append(escape);
                        }
                        break;
                }
            }
            _tokens.Add(new JinjaToken(JinjaTokenKind.String, builder.ToString(), startLine));
        }


        /// <summary>
        /// Appends the character of a hexadecimal escape sequence.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="escape">The letter of the escape sequence.</param>
        /// <param name="length">The number of hexadecimal digits.</param>
        private void AppendCodePoint(StringBuilder builder, char escape, int length)
        {
            if (_position + length > _source.Length || !int.TryParse(_source.AsSpan(_position, length), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var codePoint))
                throw new JinjaException($"The escape sequence \\{escape} is not valid.", _line);

            builder.Append(char.ConvertFromUtf32(codePoint));
            _position += length;
        }
    }
}
