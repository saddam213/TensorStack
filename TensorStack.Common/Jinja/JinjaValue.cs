using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace TensorStack.Common.Jinja
{
    /// <summary>
    /// A function a template can call: a macro or a function the engine provides.
    /// </summary>
    /// <param name="arguments">The positional arguments.</param>
    /// <param name="namedArguments">The keyword arguments.</param>
    public delegate JinjaValue JinjaFunction(IReadOnlyList<JinjaValue> arguments, IReadOnlyDictionary<string, JinjaValue> namedArguments);


    /// <summary>
    /// The type of a template value.
    /// </summary>
    public enum JinjaValueKind
    {
        Undefined = 0,
        None = 1,
        Boolean = 2,
        Integer = 3,
        Float = 4,
        String = 5,
        List = 6,
        Tuple = 7,
        Dictionary = 8,
        Namespace = 9,
        Function = 10
    }


    /// <summary>
    /// A value of the template language. It follows the Python rules chat templates are written against: truthiness, equality, ordering and the text a value prints as.
    /// </summary>
    public sealed class JinjaValue
    {
        public static readonly JinjaValue Undefined = new JinjaValue(JinjaValueKind.Undefined, null);
        public static readonly JinjaValue None = new JinjaValue(JinjaValueKind.None, null);
        public static readonly JinjaValue True = new JinjaValue(JinjaValueKind.Boolean, true);
        public static readonly JinjaValue False = new JinjaValue(JinjaValueKind.Boolean, false);
        public static readonly JinjaValue Empty = new JinjaValue(JinjaValueKind.String, string.Empty);
        private readonly JinjaValueKind _kind;
        private readonly object _value;
        private readonly string _text;

        /// <summary>
        /// Initializes a new instance of the <see cref="JinjaValue"/> class.
        /// </summary>
        /// <param name="kind">The type of the value.</param>
        /// <param name="value">The value.</param>
        /// <param name="text">The text a number read from JSON was written as, it is printed as it was written. Null for any other value.</param>
        private JinjaValue(JinjaValueKind kind, object value, string text = null)
        {
            _kind = kind;
            _value = value;
            _text = text;
        }

        public JinjaValueKind Kind => _kind;
        public bool Boolean => (bool)_value;
        public long Integer => (long)_value;
        public double Float => (double)_value;
        public string String => (string)_value;
        public List<JinjaValue> Items => (List<JinjaValue>)_value;
        public OrderedDictionary<string, JinjaValue> Entries => (OrderedDictionary<string, JinjaValue>)_value;
        public Dictionary<string, JinjaValue> Attributes => (Dictionary<string, JinjaValue>)_value;
        public JinjaFunction Function => (JinjaFunction)_value;
        public bool IsUndefined => _kind == JinjaValueKind.Undefined;
        public bool IsNone => _kind == JinjaValueKind.None;
        public bool IsString => _kind == JinjaValueKind.String;
        public bool IsDictionary => _kind == JinjaValueKind.Dictionary;
        public bool IsSequence => _kind == JinjaValueKind.List || _kind == JinjaValueKind.Tuple;
        public bool IsNumber => _kind == JinjaValueKind.Integer || _kind == JinjaValueKind.Float || _kind == JinjaValueKind.Boolean;


        /// <summary>
        /// Creates a boolean value.
        /// </summary>
        /// <param name="value">The value.</param>
        public static JinjaValue FromBoolean(bool value)
        {
            return value ? True : False;
        }


        /// <summary>
        /// Creates an integer value.
        /// </summary>
        /// <param name="value">The value.</param>
        public static JinjaValue FromInteger(long value)
        {
            return new JinjaValue(JinjaValueKind.Integer, value);
        }


        /// <summary>
        /// Creates a floating point value.
        /// </summary>
        /// <param name="value">The value.</param>
        public static JinjaValue FromFloat(double value)
        {
            return new JinjaValue(JinjaValueKind.Float, value);
        }


        /// <summary>
        /// Creates a string value, none when the string is null.
        /// </summary>
        /// <param name="value">The value.</param>
        public static JinjaValue FromString(string value)
        {
            if (value == null)
                return None;

            return value.Length == 0 ? Empty : new JinjaValue(JinjaValueKind.String, value);
        }


        /// <summary>
        /// Creates a list.
        /// </summary>
        /// <param name="items">The items.</param>
        public static JinjaValue FromList(IEnumerable<JinjaValue> items)
        {
            return new JinjaValue(JinjaValueKind.List, items.ToList());
        }


        /// <summary>
        /// Creates a tuple.
        /// </summary>
        /// <param name="items">The items.</param>
        public static JinjaValue FromTuple(IEnumerable<JinjaValue> items)
        {
            return new JinjaValue(JinjaValueKind.Tuple, items.ToList());
        }


        /// <summary>
        /// Creates an empty dictionary, its keys keep the order they are set in.
        /// </summary>
        public static JinjaValue CreateDictionary()
        {
            return new JinjaValue(JinjaValueKind.Dictionary, new OrderedDictionary<string, JinjaValue>(StringComparer.Ordinal));
        }


        /// <summary>
        /// Creates a namespace, the object a template stores values in that outlive a loop.
        /// </summary>
        /// <param name="attributes">The attributes.</param>
        public static JinjaValue CreateNamespace(IEnumerable<KeyValuePair<string, JinjaValue>> attributes)
        {
            return new JinjaValue(JinjaValueKind.Namespace, new Dictionary<string, JinjaValue>(attributes, StringComparer.Ordinal));
        }


        /// <summary>
        /// Creates a function value.
        /// </summary>
        /// <param name="function">The function.</param>
        public static JinjaValue FromFunction(JinjaFunction function)
        {
            return new JinjaValue(JinjaValueKind.Function, function);
        }


        /// <summary>
        /// Creates a value from JSON text.
        /// </summary>
        /// <param name="json">The JSON.</param>
        public static JinjaValue FromJson(string json)
        {
            using (var document = JsonDocument.Parse(json))
            {
                return FromJson(document.RootElement);
            }
        }


        /// <summary>
        /// Creates a value from a JSON element, objects keep their property order. A number that is not a 64-bit whole number keeps the text it is written as, so a large id or a number with an exponent prints unchanged.
        /// </summary>
        /// <param name="element">The element.</param>
        public static JinjaValue FromJson(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    var dictionary = CreateDictionary();
                    foreach (var property in element.EnumerateObject())
                    {
                        dictionary.Set(property.Name, FromJson(property.Value));
                    }
                    return dictionary;
                case JsonValueKind.Array:
                    return FromList(element.EnumerateArray().Select(FromJson));
                case JsonValueKind.String:
                    return FromString(element.GetString());
                case JsonValueKind.Number:
                    return element.TryGetInt64(out var integer) ? FromInteger(integer) : new JinjaValue(JinjaValueKind.Float, element.GetDouble(), element.GetRawText());
                case JsonValueKind.True:
                    return True;
                case JsonValueKind.False:
                    return False;
                default:
                    return None;
            }
        }


        /// <summary>
        /// Sets a key of a dictionary.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="value">The value.</param>
        public void Set(string key, JinjaValue value)
        {
            Entries[key] = value;
        }


        /// <summary>
        /// Gets a key of a dictionary, undefined when the value is not a dictionary or does not have the key.
        /// </summary>
        /// <param name="key">The key.</param>
        public JinjaValue Get(string key)
        {
            if (_kind == JinjaValueKind.Dictionary && Entries.TryGetValue(key, out var value))
                return value;

            return Undefined;
        }


        /// <summary>
        /// Determines whether the value counts as true: undefined, none, false, zero and empty strings and collections do not.
        /// </summary>
        public bool IsTruthy()
        {
            return _kind switch
            {
                JinjaValueKind.Undefined or JinjaValueKind.None => false,
                JinjaValueKind.Boolean => Boolean,
                JinjaValueKind.Integer => Integer != 0,
                JinjaValueKind.Float => Float != 0,
                JinjaValueKind.String => String.Length > 0,
                JinjaValueKind.List or JinjaValueKind.Tuple => Items.Count > 0,
                JinjaValueKind.Dictionary => Entries.Count > 0,
                _ => true
            };
        }


        /// <summary>
        /// Gets the length of a string or a collection, a string is measured in characters (code points) the way Python measures it.
        /// </summary>
        /// <exception cref="JinjaException">The value has no length.</exception>
        public int GetLength()
        {
            return _kind switch
            {
                JinjaValueKind.Undefined => 0,
                JinjaValueKind.String => String.Length - String.Count(char.IsLowSurrogate),
                JinjaValueKind.List or JinjaValueKind.Tuple => Items.Count,
                JinjaValueKind.Dictionary => Entries.Count,
                _ => throw new JinjaException($"A {GetTypeName()} value has no length.")
            };
        }


        /// <summary>
        /// Gets the number as a double, a boolean counts as one or zero.
        /// </summary>
        /// <exception cref="JinjaException">The value is not a number.</exception>
        public double ToDouble()
        {
            return _kind switch
            {
                JinjaValueKind.Integer => Integer,
                JinjaValueKind.Float => Float,
                JinjaValueKind.Boolean => Boolean ? 1 : 0,
                _ => throw new JinjaException($"A {GetTypeName()} value is not a number.")
            };
        }


        /// <summary>
        /// Gets the characters of a string for indexes and slices, null when every character is one UTF-16 unit and the string can be indexed as it is.
        /// </summary>
        public IReadOnlyList<string> GetCharacters()
        {
            if (!String.Any(char.IsSurrogate))
                return null;

            return String.EnumerateRunes().Select(x => x.ToString()).ToList();
        }


        /// <summary>
        /// Gets the items a loop over the value visits: the items of a list, the keys of a dictionary, the characters of a string, nothing for undefined.
        /// </summary>
        /// <exception cref="JinjaException">The value can not be iterated.</exception>
        public IReadOnlyList<JinjaValue> GetIterationItems()
        {
            return _kind switch
            {
                JinjaValueKind.Undefined => [],
                JinjaValueKind.List or JinjaValueKind.Tuple => Items,
                JinjaValueKind.Dictionary => Entries.Keys.Select(FromString).ToList(),
                JinjaValueKind.String => String.EnumerateRunes().Select(x => FromString(x.ToString())).ToList(),
                _ => throw new JinjaException($"A {GetTypeName()} value can not be iterated.")
            };
        }


        /// <summary>
        /// Determines whether two values are equal: numbers by value, strings and collections by content.
        /// </summary>
        /// <param name="other">The other value.</param>
        public bool IsEqual(JinjaValue other)
        {
            if (IsNumber && other.IsNumber)
            {
                if (_kind != JinjaValueKind.Float && other._kind != JinjaValueKind.Float)
                    return ToInteger() == other.ToInteger();

                return ToDouble() == other.ToDouble();
            }

            if (_kind != other._kind)
                return false;

            switch (_kind)
            {
                case JinjaValueKind.Undefined:
                case JinjaValueKind.None:
                    return true;
                case JinjaValueKind.String:
                    return string.Equals(String, other.String, StringComparison.Ordinal);
                case JinjaValueKind.List:
                case JinjaValueKind.Tuple:
                    return Items.Count == other.Items.Count && Items.Zip(other.Items, (x, y) => x.IsEqual(y)).All(x => x);
                case JinjaValueKind.Dictionary:
                    return Entries.Count == other.Entries.Count && Entries.All(x => other.Entries.TryGetValue(x.Key, out var value) && x.Value.IsEqual(value));
                default:
                    return ReferenceEquals(this, other);
            }
        }


        /// <summary>
        /// Compares two values: numbers by value, strings by code unit, lists item by item.
        /// </summary>
        /// <param name="other">The other value.</param>
        /// <exception cref="JinjaException">The values can not be ordered.</exception>
        public int CompareTo(JinjaValue other)
        {
            if (IsNumber && other.IsNumber)
            {
                if (_kind != JinjaValueKind.Float && other._kind != JinjaValueKind.Float)
                    return ToInteger().CompareTo(other.ToInteger());

                return ToDouble().CompareTo(other.ToDouble());
            }

            if (_kind == JinjaValueKind.String && other._kind == JinjaValueKind.String)
                return Math.Sign(string.CompareOrdinal(String, other.String));

            if (IsSequence && _kind == other._kind)
            {
                for (int i = 0; i < Math.Min(Items.Count, other.Items.Count); i++)
                {
                    var result = Items[i].CompareTo(other.Items[i]);
                    if (result != 0)
                        return result;
                }
                return Items.Count.CompareTo(other.Items.Count);
            }

            throw new JinjaException($"A {GetTypeName()} value can not be compared with a {other.GetTypeName()} value.");
        }


        /// <summary>
        /// Gets the name of the type of the value for error messages.
        /// </summary>
        public string GetTypeName()
        {
            return _kind.ToString().ToLowerInvariant();
        }


        /// <summary>
        /// Gets the text the value prints as: undefined prints nothing, none and booleans print as Python literals and collections print the way Python writes them.
        /// </summary>
        public override string ToString()
        {
            return _kind switch
            {
                JinjaValueKind.Undefined => string.Empty,
                JinjaValueKind.String => String,
                _ => ToLiteral()
            };
        }


        /// <summary>
        /// Gets the Python literal of the value, the text of an item inside a printed collection.
        /// </summary>
        public string ToLiteral()
        {
            switch (_kind)
            {
                case JinjaValueKind.Undefined:
                    return "Undefined";
                case JinjaValueKind.None:
                    return "None";
                case JinjaValueKind.Boolean:
                    return Boolean ? "True" : "False";
                case JinjaValueKind.Integer:
                    return Integer.ToString(CultureInfo.InvariantCulture);
                case JinjaValueKind.Float:
                    return _text ?? FormatFloat(Float);
                case JinjaValueKind.String:
                    return FormatString(String);
                case JinjaValueKind.List:
                    return $"[{string.Join(", ", Items.Select(x => x.ToLiteral()))}]";
                case JinjaValueKind.Tuple:
                    return Items.Count == 1 ? $"({Items[0].ToLiteral()},)" : $"({string.Join(", ", Items.Select(x => x.ToLiteral()))})";
                case JinjaValueKind.Dictionary:
                    return $"{{{string.Join(", ", Entries.Select(x => $"{FormatString(x.Key)}: {x.Value.ToLiteral()}"))}}}";
                case JinjaValueKind.Namespace:
                    return "<Namespace>";
                default:
                    return "<function>";
            }
        }


        /// <summary>
        /// Formats a floating point number the way Python does: the shortest text that reads back as the same number, always with a fraction or an exponent.
        /// </summary>
        /// <param name="value">The value.</param>
        public static string FormatFloat(double value)
        {
            if (double.IsNaN(value))
                return "nan";
            if (double.IsInfinity(value))
                return value > 0 ? "inf" : "-inf";
            if (value == 0)
                return double.IsNegative(value) ? "-0.0" : "0.0";

            var text = Math.Abs(value).ToString("R", CultureInfo.InvariantCulture);
            var exponent = 0;
            var exponentIndex = text.IndexOf('E');
            if (exponentIndex >= 0)
            {
                exponent = int.Parse(text[(exponentIndex + 1)..], CultureInfo.InvariantCulture);
                text = text[..exponentIndex];
            }

            var pointIndex = text.IndexOf('.');
            var digits = text.Replace(".", string.Empty);
            var pointPosition = (pointIndex < 0 ? text.Length : pointIndex) + exponent;
            var leadingZeros = digits.Length - digits.TrimStart('0').Length;
            digits = digits[leadingZeros..].TrimEnd('0');
            pointPosition -= leadingZeros;

            var sign = value < 0 ? "-" : string.Empty;
            if (pointPosition <= -4 || pointPosition > 16)
            {
                var fraction = digits.Length > 1 ? "." + digits[1..] : string.Empty;
                var power = pointPosition - 1;
                return $"{sign}{digits[0]}{fraction}e{(power < 0 ? '-' : '+')}{Math.Abs(power).ToString("00", CultureInfo.InvariantCulture)}";
            }

            if (pointPosition <= 0)
                return $"{sign}0.{new string('0', -pointPosition)}{digits}";
            if (pointPosition >= digits.Length)
                return $"{sign}{digits}{new string('0', pointPosition - digits.Length)}.0";

            return $"{sign}{digits[..pointPosition]}.{digits[pointPosition..]}";
        }


        /// <summary>
        /// Formats a string as a Python string literal: in single quotes, or in double quotes when it has a single quote and no double quote.
        /// </summary>
        /// <param name="value">The value.</param>
        private static string FormatString(string value)
        {
            var quote = value.Contains('\'') && !value.Contains('"') ? '"' : '\'';
            var builder = new StringBuilder();
            builder.Append(quote);
            foreach (var character in value)
            {
                switch (character)
                {
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (character == quote)
                            builder.Append('\\').Append(character);
                        else if (character < ' ' || character == '\x7f')
                            builder.Append("\\x").Append(((int)character).ToString("x2", CultureInfo.InvariantCulture));
                        else
                            builder.Append(character);
                        break;
                }
            }
            return builder.Append(quote).ToString();
        }


        /// <summary>
        /// Gets the whole number of an integer or a boolean.
        /// </summary>
        private long ToInteger()
        {
            return _kind == JinjaValueKind.Boolean ? (Boolean ? 1 : 0) : Integer;
        }
    }
}
