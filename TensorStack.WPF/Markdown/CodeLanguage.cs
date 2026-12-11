using ColorCode;
using ColorCode.Common;
using System;
using System.Collections.Generic;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// A highlighting language for code that ColorCode has no rules for. Every pattern runs in linear time, code that is still streaming has open strings and comments.
    /// </summary>
    public sealed class CodeLanguage : ILanguage
    {
        public const string DiffAddedScope = "Diff Added";
        public const string DiffRemovedScope = "Diff Removed";

        private const string LineComment = @"//[^\r\n]*";
        private const string BlockComment = @"/\*[\s\S]*?\*/";
        private const string HashComment = @"(?:^|(?<=\s))#[^\r\n]*";
        private const string DoubleString = @"""[^""\\\r\n]*(?:\\[^\r\n][^""\\\r\n]*)*""";
        private const string SingleString = @"'[^'\\\r\n]*(?:\\[^\r\n][^'\\\r\n]*)*'";
        private const string Number = @"\b(?:0[xX][0-9a-fA-F_]+|0[bB][01_]+|[0-9][0-9_]*(?:\.[0-9][0-9_]*)?(?:[eE][-+]?[0-9]+)?)\b";

        public static readonly CodeLanguage Go = new CodeLanguage("go", "Go",
        [
            Rule(LineComment, ScopeName.Comment),
            Rule(BlockComment, ScopeName.Comment),
            Rule(DoubleString, ScopeName.String),
            Rule(@"`[^`]*`", ScopeName.String),
            Rule(@"'(?:[^'\\\r\n]|\\[^\r\n]{1,9})'", ScopeName.String),
            Rule(@"\b(?:break|case|chan|const|continue|default|defer|else|fallthrough|for|func|go|goto|if|import|interface|map|package|range|return|select|struct|switch|type|var)\b", ScopeName.Keyword),
            Rule(@"\b(?:any|bool|byte|complex64|complex128|error|float32|float64|int|int8|int16|int32|int64|rune|string|uint|uint8|uint16|uint32|uint64|uintptr)\b", ScopeName.Type),
            Rule(@"\b(?:true|false|nil|iota)\b", ScopeName.BuiltinValue),
            Rule(@"\b(?:append|cap|clear|close|copy|delete|len|make|max|min|new|panic|print|println|recover)\b(?=\()", ScopeName.BuiltinFunction),
            Rule(Number, ScopeName.Number)
        ]);

        public static readonly CodeLanguage Rust = new CodeLanguage("rust", "Rust",
        [
            Rule(LineComment, ScopeName.Comment),
            Rule(BlockComment, ScopeName.Comment),
            Rule(DoubleString, ScopeName.String),
            Rule(@"'(?:[^'\\\r\n]|\\[^\r\n]{1,9})'", ScopeName.String),
            Rule(@"#!?\[[^\]\r\n]*\]", ScopeName.Attribute),
            Rule(@"\b(?:as|async|await|break|const|continue|crate|dyn|else|enum|extern|fn|for|if|impl|in|let|loop|match|mod|move|mut|pub|ref|return|self|Self|static|struct|super|trait|type|unsafe|use|where|while)\b", ScopeName.Keyword),
            Rule(@"\b(?:bool|char|str|String|i8|i16|i32|i64|i128|isize|u8|u16|u32|u64|u128|usize|f32|f64|Vec|Option|Result|Box|Rc|Arc|HashMap|HashSet)\b", ScopeName.Type),
            Rule(@"\b(?:true|false|None|Some|Ok|Err)\b", ScopeName.BuiltinValue),
            Rule(@"\b[a-z_][a-z0-9_]*!", ScopeName.BuiltinFunction),
            Rule(Number, ScopeName.Number)
        ]);

        public static readonly CodeLanguage Yaml = new CodeLanguage("yaml", "YAML",
        [
            Rule(HashComment, ScopeName.Comment),
            Rule(@"^[ \t]*(?:-[ \t]+)*([A-Za-z0-9_][A-Za-z0-9_.\-/ ]*?)[ \t]*:(?=\s|$)", ScopeName.JsonKey, 1),
            Rule(DoubleString, ScopeName.String),
            Rule(SingleString, ScopeName.String),
            Rule(@"(?<=[:\-\[,][ \t]*)(?i:true|false|null|yes|no|on|off|~)(?=[ \t]*(?:[,\]#]|$))", ScopeName.BuiltinValue),
            Rule(@"(?<=[:\-\[,][ \t]*)-?[0-9]+(?:\.[0-9]+)?(?=[ \t]*(?:[,\]#]|$))", ScopeName.Number)
        ]);

        public static readonly CodeLanguage Toml = new CodeLanguage("toml", "TOML",
        [
            Rule(@"(?:^|(?<=\s))[#;][^\r\n]*", ScopeName.Comment),
            Rule(@"^[ \t]*\[\[?[^\]\r\n]+\]\]?", ScopeName.Keyword),
            Rule(@"^[ \t]*([A-Za-z0-9_.\-]+)[ \t]*(?==)", ScopeName.JsonKey, 1),
            Rule(DoubleString, ScopeName.String),
            Rule(SingleString, ScopeName.String),
            Rule(@"\b(?:true|false)\b", ScopeName.BuiltinValue),
            Rule(@"(?<==[ \t]*|[\[,][ \t]*)[-+]?[0-9][0-9_.:TZ\-+]*(?=[ \t]*(?:[,\]#]|$))", ScopeName.Number)
        ]);

        public static readonly CodeLanguage Shell = new CodeLanguage("shell", "Shell",
        [
            Rule(HashComment, ScopeName.Comment),
            Rule(DoubleString, ScopeName.String),
            Rule(@"'[^'\r\n]*'", ScopeName.String),
            Rule(@"\$(?:\{[^}\r\n]*\}|[A-Za-z_][A-Za-z0-9_]*|[0-9@#?*!$-])", ScopeName.PowerShellVariable),
            Rule(@"(?<![\w./-])(?:if|then|else|elif|fi|for|while|until|do|done|case|esac|in|function|select|return|break|continue|exit|local|export|readonly|declare|unset|source|alias)(?![\w./-])", ScopeName.Keyword),
            Rule(@"(?<![\w./-])(?:echo|printf|read|cd|ls|cat|grep|sed|awk|find|mkdir|rm|cp|mv|touch|chmod|chown|curl|wget|tar|git|docker|npm|npx|pip|python|python3|node|dotnet|sudo|apt|apt-get|yum|brew|make|ssh|scp|kill|eval|exec|set|test)(?![\w./=-])", ScopeName.BuiltinFunction)
        ]);

        public static readonly CodeLanguage Diff = new CodeLanguage("diff", "Diff",
        [
            Rule(@"^(?:\+\+\+|---|diff|index)[ \t][^\r\n]*", ScopeName.ClassName),
            Rule(@"^@@[^\r\n]*", ScopeName.Keyword),
            Rule(@"^\+[^\r\n]*", DiffAddedScope),
            Rule(@"^-[^\r\n]*", DiffRemovedScope)
        ]);

        private static readonly Dictionary<string, CodeLanguage> _languages = new(StringComparer.OrdinalIgnoreCase)
        {
            {"go", Go },
            {"golang", Go },
            {"rust", Rust },
            {"rs", Rust },
            {"yaml", Yaml },
            {"yml", Yaml },
            {"toml", Toml },
            {"ini", Toml },
            {"bash", Shell },
            {"sh", Shell },
            {"shell", Shell },
            {"zsh", Shell },
            {"dockerfile", Shell },
            {"makefile", Shell },
            {"diff", Diff },
            {"patch", Diff }
        };

        /// <summary>
        /// Initializes a new instance of the <see cref="CodeLanguage"/> class.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="name">The name.</param>
        /// <param name="rules">The rules.</param>
        private CodeLanguage(string id, string name, List<LanguageRule> rules)
        {
            Id = $"{id}-custom";
            Name = name;
            CssClassName = id;
            Rules = rules;
        }

        public string Id { get; }
        public string FirstLinePattern => null;
        public string Name { get; }
        public string CssClassName { get; }
        public IList<LanguageRule> Rules { get; }


        /// <summary>
        /// Gets the language of a fence.
        /// </summary>
        /// <param name="name">The language of the fence.</param>
        /// <returns>The language, <c>null</c> if there is none for the fence.</returns>
        public static CodeLanguage Find(string name)
        {
            return _languages.TryGetValue(name, out var language) ? language : null;
        }


        /// <summary>
        /// Determines whether the language has the alias, it has none.
        /// </summary>
        /// <param name="lang">The alias.</param>
        public bool HasAlias(string lang)
        {
            return false;
        }


        /// <summary>
        /// Creates a rule that gives one group of a pattern a scope.
        /// </summary>
        /// <param name="pattern">The pattern.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="group">The group, 0 for the whole match.</param>
        private static LanguageRule Rule(string pattern, string scope, int group = 0)
        {
            return new LanguageRule(pattern, new Dictionary<int, string> { { group, scope } });
        }
    }
}
