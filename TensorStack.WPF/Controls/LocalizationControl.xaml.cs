using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// Interaction logic for LocalizationControl.xaml
    /// </summary>
    public partial class LocalizationControl : BaseControl
    {
        private LocalizationItem _selectedItem;

        public LocalizationControl()
        {
            Items =
            [
                new LocalizationItem("en", "English"),
                new LocalizationItem("de", "Deutsch"),
                new LocalizationItem("es", "Español"),
                new LocalizationItem("fr", "Français"),
                new LocalizationItem("pt-BR", "Português (Brasil)"),
                new LocalizationItem("ru", "Русский"),
                new LocalizationItem("ja", "日本語"),
                new LocalizationItem("ko", "한국어"),
                new LocalizationItem("zh-Hans", "简体中文")
            ];
            InitializeComponent();
        }

        public static readonly DependencyProperty UILanguageProperty = DependencyProperty.Register(nameof(UILanguage), typeof(string), typeof(LocalizationControl), new PropertyMetadata<LocalizationControl>((c) => c.OnLanguageChanged()) { DefaultValue = "" });
        public LocalizationItem[] Items { get; }

        public string UILanguage
        {
            get { return (string)GetValue(UILanguageProperty); }
            set { SetValue(UILanguageProperty, value); }
        }

        public LocalizationItem SelectedItem
        {
            get { return _selectedItem; }
            set
            {
                if (SetProperty(ref _selectedItem, value))
                {
                    if (_selectedItem == null)
                        return;

                    LocalizationService.Instance.SetLanguage(_selectedItem.Key);
                }
            }
        }


        private Task OnLanguageChanged()
        {
            if (string.IsNullOrEmpty(UILanguage))
            {
                SelectedItem = GetCultureItem(CultureInfo.CurrentUICulture);
            }
            return Task.CompletedTask;
        }


        /// <summary>
        /// Gets the item that best matches the culture, trying the culture and its parents before any item of the same language.
        /// </summary>
        /// <param name="culture">The culture.</param>
        private LocalizationItem GetCultureItem(CultureInfo culture)
        {
            for (var current = culture; !string.IsNullOrEmpty(current.Name); current = current.Parent)
            {
                var item = Items.FirstOrDefault(x => x.Key.Equals(current.Name, StringComparison.OrdinalIgnoreCase));
                if (item != null)
                    return item;
            }

            return Items.FirstOrDefault(x => CultureInfo.GetCultureInfo(x.Key).TwoLetterISOLanguageName.Equals(culture.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase)) ?? Items[0];
        }

    }

    public record LocalizationItem(string Key, string Name);
}
