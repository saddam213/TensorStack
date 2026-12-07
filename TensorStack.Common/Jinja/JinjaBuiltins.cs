using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TensorStack.Common.Jinja
{
    /// <summary>
    /// The filters, tests, methods and functions a template can use. They are the ones chat templates are written with and behave as they do in Python, one that is not here is reported as not supported.
    /// </summary>
    internal static class JinjaBuiltins
    {
        private static readonly Comparer<JinjaValue> _comparer = Comparer<JinjaValue>.Create((x, y) => x.CompareTo(y));
        private static readonly Dictionary<string, string[]> _filterArguments = new Dictionary<string, string[]>
        {
            ["default"] = ["default_value", "boolean"],
            ["d"] = ["default_value", "boolean"],
            ["tojson"] = ["ensure_ascii", "indent", "separators", "sort_keys"],
            ["dictsort"] = ["case_sensitive", "by", "reverse"],
            ["sort"] = ["reverse", "case_sensitive", "attribute"],
            ["join"] = ["d", "attribute"],
            ["map"] = ["attribute"],
            ["replace"] = ["old", "new", "count"],
            ["int"] = ["default"],
            ["float"] = ["default"],
            ["trim"] = ["chars"]
        };
        private static readonly KeyValuePair<string, JinjaValue>[] _functions =
        [
            new KeyValuePair<string, JinjaValue>("namespace", JinjaValue.FromFunction((arguments, namedArguments) => JinjaValue.CreateNamespace(namedArguments))),
            new KeyValuePair<string, JinjaValue>("range", JinjaValue.FromFunction(Range)),
            new KeyValuePair<string, JinjaValue>("raise_exception", JinjaValue.FromFunction((arguments, namedArguments) => throw new JinjaException(arguments.Count > 0 ? arguments[0].ToString() : "The template raised an exception."))),
            new KeyValuePair<string, JinjaValue>("strftime_now", JinjaValue.FromFunction((arguments, namedArguments) => JinjaValue.FromString(FormatTime(DateTime.Now, arguments.Count > 0 ? arguments[0].ToString() : string.Empty))))
        ];


        /// <summary>
        /// Gets the functions every template can call: namespace, range, raise_exception and strftime_now.
        /// </summary>
        public static IReadOnlyList<KeyValuePair<string, JinjaValue>> GetFunctions()
        {
            return _functions;
        }


        /// <summary>
        /// Applies a filter to a value.
        /// </summary>
        /// <param name="name">The name of the filter.</param>
        /// <param name="value">The value.</param>
        /// <param name="arguments">The positional arguments.</param>
        /// <param name="namedArguments">The keyword arguments.</param>
        /// <exception cref="JinjaException">The filter or one of its arguments is not supported.</exception>
        public static JinjaValue ApplyFilter(string name, JinjaValue value, IReadOnlyList<JinjaValue> arguments, IReadOnlyDictionary<string, JinjaValue> namedArguments)
        {
            var unknown = namedArguments.Keys.FirstOrDefault(x => !_filterArguments.TryGetValue(name, out var names) || !names.Contains(x));
            if (unknown != null)
                throw new JinjaException($"The argument '{unknown}' of the filter '{name}' is not supported.");

            switch (name)
            {
                case "default":
                case "d":
                    var fallback = GetArgument(arguments, namedArguments, 0, "default_value") ?? JinjaValue.Empty;
                    var isFalseReplaced = GetArgument(arguments, namedArguments, 1, "boolean")?.IsTruthy() ?? false;
                    return value.IsUndefined || (isFalseReplaced && !value.IsTruthy()) ? fallback : value;
                case "length":
                case "count":
                    return JinjaValue.FromInteger(value.GetLength());
                case "string":
                case "safe":
                    return value.IsString ? value : JinjaValue.FromString(value.ToString());
                case "trim":
                    var trimCharacters = GetArgument(arguments, namedArguments, 0, "chars");
                    return JinjaValue.FromString(trimCharacters == null || trimCharacters.IsNone ? value.ToString().Trim() : value.ToString().Trim(trimCharacters.ToString().ToCharArray()));
                case "upper":
                    return JinjaValue.FromString(value.ToString().ToUpperInvariant());
                case "lower":
                    return JinjaValue.FromString(value.ToString().ToLowerInvariant());
                case "tojson":
                    return JinjaValue.FromString(ToJson(value, arguments, namedArguments));
                case "items":
                    if (!value.IsUndefined && !value.IsDictionary)
                        throw new JinjaException("The filter 'items' needs a dictionary.");

                    return GetPairs(value);
                case "dictsort":
                    return SortDictionary(value, arguments, namedArguments);
                case "list":
                    return JinjaValue.FromList(value.GetIterationItems());
                case "map":
                    return Map(value, arguments, namedArguments);
                case "join":
                    var separator = GetArgument(arguments, namedArguments, 0, "d")?.ToString() ?? string.Empty;
                    var joinAttribute = GetArgument(arguments, namedArguments, 1, "attribute");
                    return JinjaValue.FromString(string.Join(separator, value.GetIterationItems().Select(x => joinAttribute == null ? x.ToString() : x.Get(joinAttribute.ToString()).ToString())));
                case "first":
                    return value.GetIterationItems().FirstOrDefault() ?? JinjaValue.Undefined;
                case "last":
                    return value.GetIterationItems().LastOrDefault() ?? JinjaValue.Undefined;
                case "replace":
                    return JinjaValue.FromString(Replace(value.ToString(), GetArgument(arguments, namedArguments, 0, "old"), GetArgument(arguments, namedArguments, 1, "new"), GetArgument(arguments, namedArguments, 2, "count")));
                case "int":
                    return ToInteger(value, GetArgument(arguments, namedArguments, 0, "default") ?? JinjaValue.FromInteger(0));
                case "float":
                    return ToFloat(value, GetArgument(arguments, namedArguments, 0, "default") ?? JinjaValue.FromFloat(0));
                case "sort":
                    return Sort(value, arguments, namedArguments);
                default:
                    throw new JinjaException($"The filter '{name}' is not supported.");
            }
        }


        /// <summary>
        /// Tests a value.
        /// </summary>
        /// <param name="name">The name of the test.</param>
        /// <param name="value">The value.</param>
        /// <param name="arguments">The arguments.</param>
        /// <exception cref="JinjaException">The test is not supported.</exception>
        public static bool Test(string name, JinjaValue value, IReadOnlyList<JinjaValue> arguments)
        {
            switch (name)
            {
                case "defined":
                    return !value.IsUndefined;
                case "undefined":
                    return value.IsUndefined;
                case "none":
                    return value.IsNone;
                case "string":
                    return value.IsString;
                case "mapping":
                    return value.IsDictionary;
                case "sequence":
                case "iterable":
                    return value.IsString || value.IsSequence || value.IsDictionary || value.IsUndefined;
                case "boolean":
                    return value.Kind == JinjaValueKind.Boolean;
                case "true":
                    return value.Kind == JinjaValueKind.Boolean && value.Boolean;
                case "false":
                    return value.Kind == JinjaValueKind.Boolean && !value.Boolean;
                case "number":
                    return value.IsNumber;
                case "integer":
                    return value.Kind == JinjaValueKind.Integer;
                case "float":
                    return value.Kind == JinjaValueKind.Float;
                case "callable":
                    return value.Kind == JinjaValueKind.Function;
                case "eq":
                case "equalto":
                    return arguments.Count == 1 && value.IsEqual(arguments[0]);
                case "ne":
                    return arguments.Count == 1 && !value.IsEqual(arguments[0]);
                default:
                    throw new JinjaException($"The test '{name}' is not supported.");
            }
        }


        /// <summary>
        /// Calls a method of a string or a dictionary.
        /// </summary>
        /// <param name="target">The value the method is called on.</param>
        /// <param name="name">The name of the method.</param>
        /// <param name="arguments">The positional arguments.</param>
        /// <param name="namedArguments">The keyword arguments.</param>
        /// <exception cref="JinjaException">The method is not supported on the value.</exception>
        public static JinjaValue CallMethod(JinjaValue target, string name, IReadOnlyList<JinjaValue> arguments, IReadOnlyDictionary<string, JinjaValue> namedArguments)
        {
            if (target.IsString)
            {
                var text = target.String;
                var first = GetArgument(arguments, namedArguments, 0, string.Empty);
                switch (name)
                {
                    case "split":
                        return Split(text, GetArgument(arguments, namedArguments, 0, "sep"), GetArgument(arguments, namedArguments, 1, "maxsplit"));
                    case "strip":
                        return JinjaValue.FromString(first == null || first.IsNone ? text.Trim() : text.Trim(first.ToString().ToCharArray()));
                    case "lstrip":
                        return JinjaValue.FromString(first == null || first.IsNone ? text.TrimStart() : text.TrimStart(first.ToString().ToCharArray()));
                    case "rstrip":
                        return JinjaValue.FromString(first == null || first.IsNone ? text.TrimEnd() : text.TrimEnd(first.ToString().ToCharArray()));
                    case "startswith":
                        return JinjaValue.FromBoolean(GetAffixes(name, first).Any(x => text.StartsWith(x, StringComparison.Ordinal)));
                    case "endswith":
                        return JinjaValue.FromBoolean(GetAffixes(name, first).Any(x => text.EndsWith(x, StringComparison.Ordinal)));
                    case "upper":
                        return JinjaValue.FromString(text.ToUpperInvariant());
                    case "lower":
                        return JinjaValue.FromString(text.ToLowerInvariant());
                    case "replace":
                        return JinjaValue.FromString(Replace(text, first, GetArgument(arguments, namedArguments, 1, string.Empty), GetArgument(arguments, namedArguments, 2, string.Empty)));
                }
            }
            else if (target.IsDictionary)
            {
                switch (name)
                {
                    case "get":
                        var key = GetArgument(arguments, namedArguments, 0, string.Empty);
                        if (key != null && key.IsString && target.Entries.TryGetValue(key.String, out var value))
                            return value;

                        return GetArgument(arguments, namedArguments, 1, string.Empty) ?? JinjaValue.None;
                    case "items":
                        return GetPairs(target);
                    case "keys":
                        return JinjaValue.FromList(target.Entries.Keys.Select(JinjaValue.FromString));
                    case "values":
                        return JinjaValue.FromList(target.Entries.Values);
                }
            }
            throw new JinjaException($"The method '{name}' is not supported on a {target.GetTypeName()} value.");
        }


        /// <summary>
        /// Writes a value as JSON the way the Python json module does: ", " and ": " separators, and characters that are not ASCII kept as they are.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="arguments">The positional arguments of the tojson filter.</param>
        /// <param name="namedArguments">The keyword arguments of the tojson filter: ensure_ascii, indent, separators and sort_keys.</param>
        private static string ToJson(JinjaValue value, IReadOnlyList<JinjaValue> arguments, IReadOnlyDictionary<string, JinjaValue> namedArguments)
        {
            var indent = GetArgument(arguments, namedArguments, 1, "indent");
            var separators = GetArgument(arguments, namedArguments, 2, "separators");
            var hasIndent = indent != null && !indent.IsNone;
            if (hasIndent && indent.Kind != JinjaValueKind.Integer)
                throw new JinjaException("The indent of the filter 'tojson' must be a whole number.");

            var hasSeparators = separators != null && !separators.IsNone;
            if (hasSeparators && (!separators.IsSequence || separators.Items.Count != 2))
                throw new JinjaException("The separators of the filter 'tojson' must be an item separator and a key separator.");

            var format = new JsonFormat
            (
                GetArgument(arguments, namedArguments, 0, "ensure_ascii")?.IsTruthy() ?? false,
                GetArgument(arguments, namedArguments, 3, "sort_keys")?.IsTruthy() ?? false,
                hasSeparators ? separators.Items[0].ToString() : (hasIndent ? "," : ", "),
                hasSeparators ? separators.Items[1].ToString() : ": ",
                hasIndent ? (int)indent.Integer : -1
            );
            var builder = new StringBuilder();
            WriteJson(builder, value, format, 0);
            return builder.ToString();
        }


        /// <summary>
        /// Writes a value as JSON.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="value">The value.</param>
        /// <param name="format">The layout.</param>
        /// <param name="level">The nesting level.</param>
        private static void WriteJson(StringBuilder builder, JinjaValue value, JsonFormat format, int level)
        {
            switch (value.Kind)
            {
                case JinjaValueKind.None:
                    builder.Append("null");
                    break;
                case JinjaValueKind.Boolean:
                    builder.Append(value.Boolean ? "true" : "false");
                    break;
                case JinjaValueKind.Integer:
                    builder.Append(value.Integer.ToString(CultureInfo.InvariantCulture));
                    break;
                case JinjaValueKind.Float:
                    if (double.IsNaN(value.Float))
                        builder.Append("NaN");
                    else if (double.IsInfinity(value.Float))
                        builder.Append(value.Float > 0 ? "Infinity" : "-Infinity");
                    else
                        builder.Append(value.ToLiteral());
                    break;
                case JinjaValueKind.String:
                    WriteJsonString(builder, value.String, format.IsAscii);
                    break;
                case JinjaValueKind.List:
                case JinjaValueKind.Tuple:
                    builder.Append('[');
                    for (int i = 0; i < value.Items.Count; i++)
                    {
                        WriteJsonSeparator(builder, format, level + 1, i == 0);
                        WriteJson(builder, value.Items[i], format, level + 1);
                    }

                    if (value.Items.Count > 0)
                        WriteJsonIndent(builder, format, level);

                    builder.Append(']');
                    break;
                case JinjaValueKind.Dictionary:
                    var entries = format.IsSorted ? value.Entries.OrderBy(x => x.Key, StringComparer.Ordinal).ToList() : value.Entries.ToList();
                    builder.Append('{');
                    for (int i = 0; i < entries.Count; i++)
                    {
                        WriteJsonSeparator(builder, format, level + 1, i == 0);
                        WriteJsonString(builder, entries[i].Key, format.IsAscii);
                        builder.Append(format.KeySeparator);
                        WriteJson(builder, entries[i].Value, format, level + 1);
                    }

                    if (entries.Count > 0)
                        WriteJsonIndent(builder, format, level);

                    builder.Append('}');
                    break;
                default:
                    throw new JinjaException($"A {value.GetTypeName()} value can not be written as JSON.");
            }
        }


        /// <summary>
        /// Writes the separator in front of an item of a JSON array or object and its indent.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="format">The layout.</param>
        /// <param name="level">The nesting level of the item.</param>
        /// <param name="isFirst">if set to <c>true</c> the item is the first one.</param>
        private static void WriteJsonSeparator(StringBuilder builder, JsonFormat format, int level, bool isFirst)
        {
            if (!isFirst)
                builder.Append(format.ItemSeparator);

            WriteJsonIndent(builder, format, level);
        }


        /// <summary>
        /// Writes a line break and the indent of a nesting level when the JSON is indented.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="format">The layout.</param>
        /// <param name="level">The nesting level.</param>
        private static void WriteJsonIndent(StringBuilder builder, JsonFormat format, int level)
        {
            if (format.Indent >= 0)
                builder.Append('\n').Append(' ', format.Indent * level);
        }


        /// <summary>
        /// Writes a JSON string.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="value">The value.</param>
        /// <param name="isAscii">if set to <c>true</c> characters that are not ASCII are escaped.</param>
        private static void WriteJsonString(StringBuilder builder, string value, bool isAscii)
        {
            builder.Append('"');
            foreach (var character in value)
            {
                switch (character)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    case '\b': builder.Append("\\b"); break;
                    case '\f': builder.Append("\\f"); break;
                    default:
                        if (character < ' ' || (isAscii && character > '~'))
                            builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            builder.Append(character);
                        break;
                }
            }
            builder.Append('"');
        }


        /// <summary>
        /// Gets the keys and values of a dictionary as a list of pairs.
        /// </summary>
        /// <param name="value">The dictionary, undefined gives an empty list.</param>
        private static JinjaValue GetPairs(JinjaValue value)
        {
            if (value.IsUndefined)
                return JinjaValue.FromList([]);

            return JinjaValue.FromList(value.Entries.Select(x => JinjaValue.FromTuple([JinjaValue.FromString(x.Key), x.Value])));
        }


        /// <summary>
        /// Gets the pairs of a dictionary sorted by key or by value (the dictsort filter), case is ignored unless asked for.
        /// </summary>
        /// <param name="value">The dictionary.</param>
        /// <param name="arguments">The positional arguments.</param>
        /// <param name="namedArguments">The keyword arguments: case_sensitive, by and reverse.</param>
        private static JinjaValue SortDictionary(JinjaValue value, IReadOnlyList<JinjaValue> arguments, IReadOnlyDictionary<string, JinjaValue> namedArguments)
        {
            if (!value.IsDictionary)
                throw new JinjaException("The filter 'dictsort' needs a dictionary.");

            var isCaseSensitive = GetArgument(arguments, namedArguments, 0, "case_sensitive")?.IsTruthy() ?? false;
            var position = (GetArgument(arguments, namedArguments, 1, "by")?.ToString() ?? "key") == "value" ? 1 : 0;
            var isReversed = GetArgument(arguments, namedArguments, 2, "reverse")?.IsTruthy() ?? false;
            return SortBy(GetPairs(value).Items, x => x.Items[position], isCaseSensitive, isReversed);
        }


        /// <summary>
        /// Sorts the items of a value (the sort filter), by an attribute when one is given. Case is ignored unless asked for and items that compare equal keep their order.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="arguments">The positional arguments.</param>
        /// <param name="namedArguments">The keyword arguments: reverse, case_sensitive and attribute.</param>
        private static JinjaValue Sort(JinjaValue value, IReadOnlyList<JinjaValue> arguments, IReadOnlyDictionary<string, JinjaValue> namedArguments)
        {
            var isReversed = GetArgument(arguments, namedArguments, 0, "reverse")?.IsTruthy() ?? false;
            var isCaseSensitive = GetArgument(arguments, namedArguments, 1, "case_sensitive")?.IsTruthy() ?? false;
            var attribute = GetArgument(arguments, namedArguments, 2, "attribute");
            if (attribute == null || attribute.IsNone)
                return SortBy(value.GetIterationItems(), x => x, isCaseSensitive, isReversed);

            var name = attribute.ToString();
            return SortBy(value.GetIterationItems(), x => x.Get(name), isCaseSensitive, isReversed);
        }


        /// <summary>
        /// Sorts items by a key.
        /// </summary>
        /// <param name="items">The items.</param>
        /// <param name="keySelector">Gets the key of an item.</param>
        /// <param name="isCaseSensitive">if set to <c>true</c> the case of a string key counts.</param>
        /// <param name="isReversed">if set to <c>true</c> the largest key comes first.</param>
        private static JinjaValue SortBy(IReadOnlyList<JinjaValue> items, Func<JinjaValue, JinjaValue> keySelector, bool isCaseSensitive, bool isReversed)
        {
            Func<JinjaValue, JinjaValue> getKey = x =>
            {
                var key = keySelector(x);
                return isCaseSensitive || !key.IsString ? key : JinjaValue.FromString(key.String.ToLowerInvariant());
            };
            return JinjaValue.FromList(isReversed ? items.OrderByDescending(getKey, _comparer) : items.OrderBy(getKey, _comparer));
        }


        /// <summary>
        /// Applies a filter to each item of a value, or reads an attribute of each item (the map filter).
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="arguments">The positional arguments, the name of the filter and its arguments.</param>
        /// <param name="namedArguments">The keyword arguments: attribute.</param>
        private static JinjaValue Map(JinjaValue value, IReadOnlyList<JinjaValue> arguments, IReadOnlyDictionary<string, JinjaValue> namedArguments)
        {
            if (namedArguments.TryGetValue("attribute", out var attribute))
                return JinjaValue.FromList(value.GetIterationItems().Select(x => x.Get(attribute.ToString())));

            if (arguments.Count == 0 || !arguments[0].IsString)
                throw new JinjaException("The filter 'map' needs the name of a filter or an attribute.");

            var filterArguments = arguments.Skip(1).ToList();
            return JinjaValue.FromList(value.GetIterationItems().Select(x => ApplyFilter(arguments[0].String, x, filterArguments, namedArguments)));
        }


        /// <summary>
        /// Replaces text in a string.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="oldValue">The text to replace.</param>
        /// <param name="newValue">The text to replace it with.</param>
        /// <param name="count">The number of replacements, null or none for all.</param>
        private static string Replace(string text, JinjaValue oldValue, JinjaValue newValue, JinjaValue count)
        {
            if (oldValue == null || newValue == null || oldValue.ToString().Length == 0)
                throw new JinjaException("A replace needs the text to replace and the text to replace it with.");

            if (count == null || count.IsNone)
                return text.Replace(oldValue.ToString(), newValue.ToString(), StringComparison.Ordinal);

            if (count.Kind != JinjaValueKind.Integer)
                throw new JinjaException("The count of a replace must be a whole number.");

            var builder = new StringBuilder();
            var position = 0;
            for (long i = 0; i < count.Integer; i++)
            {
                var index = text.IndexOf(oldValue.ToString(), position, StringComparison.Ordinal);
                if (index < 0)
                    break;

                builder.Append(text, position, index - position).Append(newValue.ToString());
                position = index + oldValue.ToString().Length;
            }
            return builder.Append(text, position, text.Length - position).ToString();
        }


        /// <summary>
        /// Splits a string at a separator, or at white space when there is none.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="separator">The separator, null or none to split at white space.</param>
        /// <param name="limit">The largest number of splits, null for no limit.</param>
        private static JinjaValue Split(string text, JinjaValue separator, JinjaValue limit)
        {
            var hasLimit = limit != null && limit.Kind == JinjaValueKind.Integer && limit.Integer >= 0;
            if (separator == null || separator.IsNone)
            {
                if (hasLimit)
                    throw new JinjaException("A split at white space with a limit is not supported.");

                return JinjaValue.FromList(text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(JinjaValue.FromString));
            }

            if (!separator.IsString || separator.String.Length == 0)
                throw new JinjaException("The separator of a split must be text.");

            var count = hasLimit ? (int)limit.Integer + 1 : int.MaxValue;
            return JinjaValue.FromList(text.Split(separator.String, count, StringSplitOptions.None).Select(JinjaValue.FromString));
        }


        /// <summary>
        /// Gets the texts a startswith or endswith call checks for, one string or a tuple of strings.
        /// </summary>
        /// <param name="name">The name of the method.</param>
        /// <param name="value">The argument.</param>
        private static IEnumerable<string> GetAffixes(string name, JinjaValue value)
        {
            if (value != null && value.IsString)
                return [value.String];

            if (value != null && value.IsSequence && value.Items.All(x => x.IsString))
                return value.Items.Select(x => x.String);

            throw new JinjaException($"The method '{name}' needs a string or a tuple of strings.");
        }


        /// <summary>
        /// Converts a value to a whole number (the int filter), the default when it can not be converted.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="fallback">The default.</param>
        private static JinjaValue ToInteger(JinjaValue value, JinjaValue fallback)
        {
            if (value.IsNumber)
                return JinjaValue.FromInteger((long)Math.Truncate(value.ToDouble()));

            if (!value.IsString)
                return fallback;

            if (long.TryParse(value.String.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer))
                return JinjaValue.FromInteger(integer);

            if (double.TryParse(value.String.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
                return JinjaValue.FromInteger((long)Math.Truncate(number));

            return fallback;
        }


        /// <summary>
        /// Converts a value to a floating point number (the float filter), the default when it can not be converted.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="fallback">The default.</param>
        private static JinjaValue ToFloat(JinjaValue value, JinjaValue fallback)
        {
            if (value.IsNumber)
                return JinjaValue.FromFloat(value.ToDouble());

            if (value.IsString && double.TryParse(value.String.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                return JinjaValue.FromFloat(number);

            return fallback;
        }


        /// <summary>
        /// Creates the list of whole numbers of a range call: a stop, a start and a stop, or a start, a stop and a step.
        /// </summary>
        /// <param name="arguments">The positional arguments.</param>
        /// <param name="namedArguments">The keyword arguments.</param>
        private static JinjaValue Range(IReadOnlyList<JinjaValue> arguments, IReadOnlyDictionary<string, JinjaValue> namedArguments)
        {
            if (arguments.Count < 1 || arguments.Count > 3 || arguments.Any(x => x.Kind != JinjaValueKind.Integer))
                throw new JinjaException("A range needs one to three whole numbers.");

            var start = arguments.Count > 1 ? arguments[0].Integer : 0;
            var stop = arguments.Count > 1 ? arguments[1].Integer : arguments[0].Integer;
            var step = arguments.Count > 2 ? arguments[2].Integer : 1;
            if (step == 0)
                throw new JinjaException("The step of a range can not be zero.");

            var items = new List<JinjaValue>();
            for (long i = start; step > 0 ? i < stop : i > stop; i += step)
            {
                items.Add(JinjaValue.FromInteger(i));
            }
            return JinjaValue.FromList(items);
        }


        /// <summary>
        /// Formats a time with a Python strftime format.
        /// </summary>
        /// <param name="time">The time.</param>
        /// <param name="format">The format.</param>
        /// <exception cref="JinjaException">The format has a code that is not supported.</exception>
        private static string FormatTime(DateTime time, string format)
        {
            var builder = new StringBuilder();
            for (int i = 0; i < format.Length; i++)
            {
                if (format[i] != '%' || i == format.Length - 1)
                {
                    builder.Append(format[i]);
                    continue;
                }

                var code = format[++i];
                builder.Append(code switch
                {
                    'Y' => time.ToString("yyyy", CultureInfo.InvariantCulture),
                    'y' => time.ToString("yy", CultureInfo.InvariantCulture),
                    'm' => time.ToString("MM", CultureInfo.InvariantCulture),
                    'd' => time.ToString("dd", CultureInfo.InvariantCulture),
                    'H' => time.ToString("HH", CultureInfo.InvariantCulture),
                    'I' => time.ToString("hh", CultureInfo.InvariantCulture),
                    'M' => time.ToString("mm", CultureInfo.InvariantCulture),
                    'S' => time.ToString("ss", CultureInfo.InvariantCulture),
                    'p' => time.ToString("tt", CultureInfo.InvariantCulture),
                    'B' => time.ToString("MMMM", CultureInfo.InvariantCulture),
                    'b' => time.ToString("MMM", CultureInfo.InvariantCulture),
                    'A' => time.ToString("dddd", CultureInfo.InvariantCulture),
                    'a' => time.ToString("ddd", CultureInfo.InvariantCulture),
                    'j' => time.DayOfYear.ToString("000", CultureInfo.InvariantCulture),
                    '%' => "%",
                    _ => throw new JinjaException($"The time format code '%{code}' is not supported.")
                });
            }
            return builder.ToString();
        }


        /// <summary>
        /// Gets an argument by position or by name, null when it is not given.
        /// </summary>
        /// <param name="arguments">The positional arguments.</param>
        /// <param name="namedArguments">The keyword arguments.</param>
        /// <param name="index">The position of the argument.</param>
        /// <param name="name">The name of the argument.</param>
        private static JinjaValue GetArgument(IReadOnlyList<JinjaValue> arguments, IReadOnlyDictionary<string, JinjaValue> namedArguments, int index, string name)
        {
            if (index < arguments.Count)
                return arguments[index];

            return namedArguments.TryGetValue(name, out var value) ? value : null;
        }


        /// <summary>
        /// The layout of JSON output.
        /// </summary>
        /// <param name="IsAscii">if set to <c>true</c> characters that are not ASCII are escaped.</param>
        /// <param name="IsSorted">if set to <c>true</c> the keys of an object are sorted.</param>
        /// <param name="ItemSeparator">The text between two items.</param>
        /// <param name="KeySeparator">The text between a key and its value.</param>
        /// <param name="Indent">The number of spaces a nesting level is indented with, -1 to write the JSON on one line.</param>
        private sealed record JsonFormat(bool IsAscii, bool IsSorted, string ItemSeparator, string KeySeparator, int Indent);
    }
}
