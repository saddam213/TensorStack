using ColorCode;
using ColorCode.Common;
using System.Collections.Generic;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// The JSON highlighting rules of ColorCode with string patterns that run in linear time. The string pattern of ColorCode's own JSON language nests one repeat inside another, so a string without its closing quote, such as JSON that is still streaming, backtracks without end and freezes the UI.
    /// </summary>
    public sealed class JsonLanguage : ILanguage
    {
        private const string StringPattern = @"""[^""\\\r\n]*(?:\\[^\r\n][^""\\\r\n]*)*""";

        public const string LanguageName = "json";
        public static readonly JsonLanguage Instance = new JsonLanguage();

        /// <summary>
        /// Initializes a new instance of the <see cref="JsonLanguage"/> class.
        /// </summary>
        private JsonLanguage()
        {
            Rules = new List<LanguageRule>
            {
                new LanguageRule(@"[,\{]\s*(" + StringPattern + @")\s*:", new Dictionary<int, string> { { 1, ScopeName.JsonKey } }),
                new LanguageRule(StringPattern, new Dictionary<int, string> { { 0, ScopeName.JsonString } }),
                new LanguageRule(@"-?(?:0|[1-9][0-9]*)(?:\.[0-9]*)?(?:[eE][-+]?[0-9]+)?", new Dictionary<int, string> { { 0, ScopeName.JsonNumber } }),
                new LanguageRule(@"\b(true|false|null)\b", new Dictionary<int, string> { { 1, ScopeName.JsonConst } })
            };
        }

        public string Id => "json-linear";
        public string FirstLinePattern => null;
        public string Name => "JSON";
        public string CssClassName => LanguageName;
        public IList<LanguageRule> Rules { get; }


        /// <summary>
        /// Determines whether the language has the alias, it has none.
        /// </summary>
        /// <param name="lang">The alias.</param>
        public bool HasAlias(string lang)
        {
            return false;
        }
    }
}
