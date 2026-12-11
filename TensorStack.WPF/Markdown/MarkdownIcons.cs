using System;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TensorStack.WPF.Services
{
    /// <summary>
    /// The icons of the buttons in the markdown page, drawn from the FontAwesome font of the theme so they match the rest of the UI. Without the font a button shows a character.
    /// </summary>
    public static class MarkdownIcons
    {
        private const string FontResource = "FontAwesomeSharpLight";
        private static readonly StringBuilder _symbols = new StringBuilder();

        public static readonly string Save = Create("save", 0xf0c7, "💾");
        public static readonly string Copy = Create("copy", 0xf0c5, "📋");
        public static readonly string Edit = Create("edit", 0xf304, "\u270E");
        public static readonly string Retry = Create("retry", 0xf01e, "\u21BB");
        public static readonly string Open = Create("open", 0xf08e, "\u2197");
        public static readonly string Done = Create("done", 0xf00c, "\u2713");

        /// <summary>
        /// Gets the hidden element of the page that holds the outline of every icon, empty without the font.
        /// </summary>
        public static string Symbols
        {
            get { return _symbols.Length == 0 ? string.Empty : $"<svg id=\"page-icons\" style=\"display:none\">{_symbols}</svg>"; }
        }


        /// <summary>
        /// Creates the markup of an icon and adds its outline to the symbols.
        /// </summary>
        /// <param name="name">The name of the icon.</param>
        /// <param name="code">The character of the icon in the font.</param>
        /// <param name="fallback">The character shown without the font.</param>
        private static string Create(string name, int code, string fallback)
        {
            try
            {
                if (Application.Current?.TryFindResource(FontResource) is not FontFamily fontFamily)
                    return fallback;

                var typeface = new Typeface(fontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                if (!typeface.TryGetGlyphTypeface(out var glyphTypeface) || !glyphTypeface.CharacterToGlyphMap.TryGetValue(code, out var glyph))
                    return fallback;

                var outline = PathGeometry.CreateFromGeometry(glyphTypeface.GetGlyphOutline(glyph, 512, 512));
                var bounds = outline.Bounds;
                if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0)
                    return fallback;

                var path = outline.ToString(CultureInfo.InvariantCulture).AsSpan().TrimStart("F01 ");
                var viewBox = string.Create(CultureInfo.InvariantCulture, $"{bounds.X:0.##} {bounds.Y:0.##} {bounds.Width:0.##} {bounds.Height:0.##}");
                _symbols.Append($"<symbol id=\"icon-{name}\" viewBox=\"{viewBox}\"><path d=\"{path}\"/></symbol>");
                return $"<svg class=\"icon\"><use href=\"#icon-{name}\"/></svg>";
            }
            catch (Exception)
            {
                return fallback;
            }
        }
    }
}
