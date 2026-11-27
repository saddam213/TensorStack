using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// Interaction logic for FilePickerTextBox.xaml
    /// </summary>
    public partial class FilePickerTextBox : BaseControl
    {
        public FilePickerTextBox()
        {
            ClearFileCommand = new RelayCommand(ClearFile, CanExecuteClearFile);
            OpenFileDialogCommand = new AsyncRelayCommand(OpenPicker, CanExecuteOpenPicker);
            IsEnabledChanged += (s, e) => Revalidate();
            InitializeComponent();
        }

        public static readonly DependencyProperty FileNameProperty = DependencyProperty.Register(nameof(FileName), typeof(string), typeof(FilePickerTextBox));
        public static readonly DependencyProperty FilterProperty = DependencyProperty.Register(nameof(Filter), typeof(string), typeof(FilePickerTextBox));
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(FilePickerTextBox));
        public static readonly DependencyProperty InitialDirectoryProperty = DependencyProperty.Register(nameof(InitialDirectory), typeof(string), typeof(FilePickerTextBox));
        public static readonly DependencyProperty DefaultExtProperty = DependencyProperty.Register(nameof(DefaultExt), typeof(string), typeof(FilePickerTextBox));
        public static readonly DependencyProperty IsRequiredProperty = DependencyProperty.Register(nameof(IsRequired), typeof(bool), typeof(FilePickerTextBox), new PropertyMetadata(false, OnValidationPropertyChanged));
        public static readonly DependencyProperty IsFolderPickerProperty = DependencyProperty.Register(nameof(IsFolderPicker), typeof(bool), typeof(FilePickerTextBox), new PropertyMetadata(false, OnValidationPropertyChanged));
        public static readonly DependencyProperty IsReadOnlyProperty = DependencyProperty.Register(nameof(IsReadOnly), typeof(bool), typeof(FilePickerTextBox));
        public event EventHandler<string> FileNameChanged;

        /// <summary>
        /// Gets or sets the clear file command.
        /// </summary>
        public RelayCommand ClearFileCommand { get; set; }

        /// <summary>
        /// Gets or sets the open file dialog command.
        /// </summary>
        public AsyncRelayCommand OpenFileDialogCommand { get; set; }


        /// <summary>
        /// Gets or sets a string containing the file name selected in the file dialog box.
        /// </summary>
        public string FileName
        {
            get { return (string)GetValue(FileNameProperty); }
            set { SetValue(FileNameProperty, value); }
        }


        /// <summary>
        /// Gets or sets the file dialog box title.
        /// </summary>
        public string Title
        {
            get { return (string)GetValue(TitleProperty); }
            set { SetValue(TitleProperty, value); }
        }


        /// <summary>
        /// Gets or sets the initial directory displayed by the file dialog box.
        /// </summary>
        public string InitialDirectory
        {
            get { return (string)GetValue(InitialDirectoryProperty); }
            set { SetValue(InitialDirectoryProperty, value); }
        }

        /// <summary>
        /// Gets or sets the current file name filter string, which determines the choices that appear in the "Save as file type" or "Files of type" box in the dialog box.
        /// </summary>
        /// <example>"Text files (*.txt)|*.txt|All files (*.*)|*.*";</example>
        public string Filter
        {
            get { return (string)GetValue(FilterProperty); }
            set { SetValue(FilterProperty, value); }
        }


        /// <summary>
        /// Gets or sets the default ext.
        /// </summary>
        /// <value>
        /// The default file name extension. The returned string does not include the period. The default value is an empty string ("").
        /// </value>
        public string DefaultExt
        {
            get { return (string)GetValue(DefaultExtProperty); }
            set { SetValue(DefaultExtProperty, value); }
        }


        /// <summary>
        /// Gets or sets a value indicating whether this file is required.
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is required; otherwise, <c>false</c>.
        /// </value>
        public bool IsRequired
        {
            get { return (bool)GetValue(IsRequiredProperty); }
            set { SetValue(IsRequiredProperty, value); }
        }


        /// <summary>
        /// Gets or sets a value indicating whether this instance is folder picker.
        /// </summary>
        /// <value>
        ///   <c>true</c> if this instance is folder picker; otherwise, <c>false</c>.
        /// </value>
        public bool IsFolderPicker
        {
            get { return (bool)GetValue(IsFolderPickerProperty); }
            set { SetValue(IsFolderPickerProperty, value); }
        }

        /// <summary>
        /// Gets or sets a value indicating whether this instance is read only.
        /// </summary>
        /// <value><c>true</c> if this instance is read only; otherwise, <c>false</c>.</value>
        public bool IsReadOnly
        {
            get { return (bool)GetValue(IsReadOnlyProperty); }
            set { SetValue(IsReadOnlyProperty, value); }
        }


        /// <summary>
        /// Opens the picker.
        /// </summary>
        private Task OpenPicker()
        {
            if (IsFolderPicker)
            {
                return OpenFolderPicker();
            }

            return OpenFilePicker();
        }


        /// <summary>
        /// Determines whether this instance can execute OpenPicker.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if this instance can execute OpenPicker; otherwise, <c>false</c>.
        /// </returns>
        private bool CanExecuteOpenPicker()
        {
            return true;
        }


        /// <summary>
        /// Opens the file picker.
        /// </summary>
        private async Task OpenFilePicker()
        {
            var filepath = await DialogService.OpenFileAsync(Title, InitialDirectory, Filter, DefaultExt);
            if (!string.IsNullOrEmpty(filepath))
            {
                FileName = filepath;
                FileNameChanged?.Invoke(this, filepath);
            }
        }


        /// <summary>
        /// Opens the folder picker.
        /// </summary>
        private async Task OpenFolderPicker()
        {
            var filepath = await DialogService.OpenFolderAsync(Title, InitialDirectory);
            if (!string.IsNullOrEmpty(filepath))
            {
                FileName = filepath;
                FileNameChanged?.Invoke(this, filepath);
            }
        }


        /// <summary>
        /// Clears the file.
        /// </summary>
        private void ClearFile()
        {
            FileName = string.Empty;
            FileNameChanged?.Invoke(this, string.Empty);
        }


        /// <summary>
        /// Determines whether this instance can execute ClearFile.
        /// </summary>
        /// <returns>
        ///   <c>true</c> if this instance can execute ClearFile; otherwise, <c>false</c>.
        /// </returns>
        private bool CanExecuteClearFile()
        {
            return !IsRequired;
        }


        /// <summary>
        /// Validates the file name again with the current picker settings.
        /// </summary>
        private void Revalidate()
        {
            PathTextBox?.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
        }


        /// <summary>
        /// Called when a property the validation depends on changes.
        /// </summary>
        /// <param name="d">The picker.</param>
        /// <param name="e">The event args.</param>
        private static void OnValidationPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is FilePickerTextBox picker)
                picker.Revalidate();
        }
    }


    /// <summary>
    /// ValidationRule to check if a file exists if its required.
    /// Inside a <see cref="FilePickerTextBox"/> the picker's IsEnabled, IsRequired and IsFolderPicker are used.
    /// </summary>
    /// <seealso cref="System.Windows.Controls.ValidationRule" />
    public class FileExistsValidationRule : ValidationRule
    {
        public bool IsFolder { get; set; }
        public bool IsRequired { get; set; }

        /// <summary>
        /// Validates the file name with the settings of the picker that owns the binding, or of the rule when there is none.
        /// </summary>
        /// <param name="value">The file name.</param>
        /// <param name="cultureInfo">The culture.</param>
        /// <param name="owner">The binding expression.</param>
        public override ValidationResult Validate(object value, CultureInfo cultureInfo, BindingExpressionBase owner)
        {
            var picker = FindPicker(owner?.Target);
            if (picker == null)
                return Validate(value, IsRequired, IsFolder);

            if (!picker.IsEnabled || !picker.IsRequired)
                return ValidationResult.ValidResult;

            return Validate(value, true, picker.IsFolderPicker);
        }


        /// <summary>
        /// Validates the file name with the settings of the rule.
        /// </summary>
        /// <param name="value">The file name.</param>
        /// <param name="cultureInfo">The culture.</param>
        public override ValidationResult Validate(object value, CultureInfo cultureInfo)
        {
            return Validate(value, IsRequired, IsFolder);
        }


        /// <summary>
        /// Validates the file name.
        /// </summary>
        /// <param name="value">The file name.</param>
        /// <param name="isRequired">Whether a file name is required.</param>
        /// <param name="isFolder">Whether the file name is a folder.</param>
        private static ValidationResult Validate(object value, bool isRequired, bool isFolder)
        {
            var filename = value?.ToString() ?? string.Empty;
            if (!isRequired && string.IsNullOrEmpty(filename))
                return ValidationResult.ValidResult;

            if (!isFolder && !IsValidFileFormat(filename))
                return new ValidationResult(false, Errors.FileNotExists);

            if (isFolder && !Directory.Exists(filename))
                return new ValidationResult(false, Errors.DirectoryNotExists);

            return ValidationResult.ValidResult;
        }


        /// <summary>
        /// Finds the picker the element belongs to.
        /// </summary>
        /// <param name="element">The binding target.</param>
        private static FilePickerTextBox FindPicker(DependencyObject element)
        {
            while (element != null && element is not FilePickerTextBox)
            {
                element = LogicalTreeHelper.GetParent(element) ?? (element is Visual ? VisualTreeHelper.GetParent(element) : null);
            }
            return element as FilePickerTextBox;
        }


        private static bool IsValidFileFormat(string input)
        {
            // Check Web URL
            if (Uri.TryCreate(input, UriKind.Absolute, out Uri uriResult) && (uriResult.Scheme == Uri.UriSchemeHttp || uriResult.Scheme == Uri.UriSchemeHttps))
                return !string.IsNullOrEmpty(Path.GetExtension(uriResult.LocalPath));

            // Check Local Path
            return File.Exists(input);
        }
    }
}
