using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Markup;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Controls
{
    [MarkupExtensionReturnType(typeof(string))]
    public class LocalizeExtension : MarkupExtension
    {
        private const string LabelSuffix = ":";

        public LocalizeExtension(string key)
        {
            Key = key;
        }

        public string Key { get; }
        public string Format { get; set; }
        public string Append { get; set; }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var binding = new Binding($"[{Key}]")
            {
                Source = LocalizationService.Instance,
                Mode = BindingMode.OneWay
            };

            if (Append == LabelSuffix)
            {
                binding.Converter = LocalizeLabelConverter.Instance;
            }
            else if (!string.IsNullOrEmpty(Append))
            {
                Format = string.IsNullOrEmpty(Format)
                    ? $"{{0}}{Append}"
                    : string.Concat(Format, Append);
            }

            binding.StringFormat = Format;
            return binding.ProvideValue(serviceProvider);
        }
    }


    /// <summary>
    /// Appends the label suffix of the current UI language to a localized label, e.g. "Model:".
    /// </summary>
    [ValueConversion(typeof(string), typeof(string))]
    public sealed class LocalizeLabelConverter : IValueConverter
    {
        public static readonly LocalizeLabelConverter Instance = new LocalizeLabelConverter();

        /// <summary>
        /// Appends the localized label suffix to the value.
        /// </summary>
        /// <param name="value">The localized label.</param>
        /// <param name="targetType">The target type.</param>
        /// <param name="parameter">The converter parameter.</param>
        /// <param name="culture">The culture.</param>
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return string.Concat(value, LocalizationService.Instance[nameof(Default.LabelSuffix)]);
        }


        /// <summary>
        /// Not supported.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <param name="targetType">The target type.</param>
        /// <param name="parameter">The converter parameter.</param>
        /// <param name="culture">The culture.</param>
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
