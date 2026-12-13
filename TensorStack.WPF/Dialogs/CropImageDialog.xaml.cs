// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TensorStack.Common.Common;
using TensorStack.WPF.Controls;
using TensorStack.WPF.Image;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Dialogs
{
    /// <summary>
    /// Interaction logic for CropImageDialog.xaml
    /// </summary>
    public partial class CropImageDialog : DialogControl
    {
        private const double MaxPreviewWidth = 640;
        private const double MaxPreviewHeight = 420;
        private const double MaxPreviewScale = 4;

        private readonly IUIConfiguration _configuration;
        private CropImageOptions _options = new CropImageOptions();
        private BitmapSource _internalImage;
        private WriteableBitmap _resultImage;
        private Rect _cropArea = Rect.Empty;
        private string _imageFile;
        private string _statusMessage;
        private double _previewWidth = MaxPreviewWidth;
        private double _previewHeight = MaxPreviewWidth * 9 / 16;
        private bool _hasInitialImage;
        private bool _isResultUnchanged;

        /// <summary>
        /// Initializes a new instance of the <see cref="CropImageDialog"/> class.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        public CropImageDialog(IUIConfiguration configuration)
        {
            _configuration = configuration;
            SaveCommand = new AsyncRelayCommand(SaveAsync, CanExecuteSave);
            ResetCommand = new AsyncRelayCommand(ResetAsync, CanReset);
            InitializeComponent();
        }

        public AsyncRelayCommand SaveCommand { get; }
        public AsyncRelayCommand ResetCommand { get; }

        public int SourceWidth => _internalImage?.PixelWidth ?? 0;
        public int SourceHeight => _internalImage?.PixelHeight ?? 0;
        public int ResultWidth => GetResultSize().Width;
        public int ResultHeight => GetResultSize().Height;
        public double CropAspectRatio => ResultHeight > 0 ? (double)ResultWidth / ResultHeight : 0;
        public string SourceText => _internalImage == null ? null : $"{SourceWidth} x {SourceHeight}";
        public string ResultText => ResultWidth > 0 ? $"{ResultWidth} x {ResultHeight}" : null;
        public string CropText => _cropArea.IsEmpty ? null : $"{Math.Round(_cropArea.Width)} x {Math.Round(_cropArea.Height)}";

        /// <summary>
        /// Gets the image that is cropped, the image the dialog was given or the image file that was chosen in it.
        /// </summary>
        public BitmapSource InternalImage
        {
            get { return _internalImage; }
            private set { SetProperty(ref _internalImage, value); }
        }

        /// <summary>
        /// Gets or sets the image file that is cropped, chosen in the dialog when it is not given an image.
        /// </summary>
        public string ImageFile
        {
            get { return _imageFile; }
            set
            {
                if (SetProperty(ref _imageFile, value))
                    SetImage(LoadImageFile(value), !string.IsNullOrEmpty(value));
            }
        }

        public bool HasInitialImage
        {
            get { return _hasInitialImage; }
            private set { SetProperty(ref _hasInitialImage, value); }
        }

        /// <summary>
        /// Gets or sets the area of the image the result is made from, in pixels of the image.
        /// </summary>
        public Rect CropArea
        {
            get { return _cropArea; }
            set
            {
                if (!SetProperty(ref _cropArea, value))
                    return;

                NotifyPropertyChanged(nameof(CropText));
                NotifyPropertyChanged(nameof(ResultText));
                UpdateStatus();
            }
        }

        public double PreviewWidth
        {
            get { return _previewWidth; }
            private set { SetProperty(ref _previewWidth, value); }
        }

        public double PreviewHeight
        {
            get { return _previewHeight; }
            private set { SetProperty(ref _previewHeight, value); }
        }

        public string StatusMessage
        {
            get { return _statusMessage; }
            private set { SetProperty(ref _statusMessage, value); }
        }


        /// <summary>
        /// Shows the dialog to crop an image: an area of it, scaled to the size of the options.
        /// </summary>
        /// <param name="image">The image, null to choose an image file in the dialog.</param>
        /// <param name="options">The options, the size the image is cropped to, null for the defaults.</param>
        /// <returns><c>true</c> if the image was cropped, it is read with <see cref="GetImageResult"/>.</returns>
        public Task<bool> ShowDialogAsync(BitmapSource image, CropImageOptions options = default)
        {
            _options = options ?? new CropImageOptions();
            HasInitialImage = image != null;
            SetImage(image, false);
            return ShowDialogAsync();
        }


        /// <summary>
        /// Gets the cropped image, null if the dialog was cancelled.
        /// </summary>
        public WriteableBitmap GetImageResult()
        {
            return _resultImage?.Clone();
        }


        /// <summary>
        /// Saves the cropped image to the history folder, or gives the chosen file when the crop left it unchanged.
        /// </summary>
        /// <returns>The file, null if there is no cropped image or it could not be saved.</returns>
        public async Task<string> SaveImageResultAsync()
        {
            if (_resultImage is null)
                return null;

            if (_isResultUnchanged && !string.IsNullOrEmpty(_imageFile))
                return _imageFile;

            if (string.IsNullOrEmpty(_configuration?.DirectoryHistory))
                return null;

            try
            {
                Directory.CreateDirectory(_configuration.DirectoryHistory);
                var imageFile = Path.Combine(_configuration.DirectoryHistory, $"Crop_{FileHelper.RandomFileName("png")}");
                await new ImageInput(_resultImage.Clone()).SaveAsync(imageFile);
                return imageFile;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CropImageDialog] Failed to save cropped image: {ex.Message}");
                return null;
            }
        }


        /// <summary>
        /// Crops the image and closes the dialog.
        /// </summary>
        protected override async Task SaveAsync()
        {
            try
            {
                _resultImage = CropImage();
                await base.SaveAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[CropImageDialog] Failed to crop image: {ex.Message}");
                _resultImage = null;
                await DialogService.ShowErrorAsync(Errors.CropErrorTitle, ex.Message);
            }
        }


        /// <summary>
        /// Determines whether there is an image to crop.
        /// </summary>
        protected override bool CanExecuteSave()
        {
            return _internalImage != null;
        }


        /// <summary>
        /// Resets the area of the image the result is made from.
        /// </summary>
        private Task ResetAsync()
        {
            CropControl.Reset();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether the area of the image can be reset.
        /// </summary>
        private bool CanReset()
        {
            return _internalImage != null;
        }


        /// <summary>
        /// Sets the image that is cropped, the preview takes its shape and the area is reset.
        /// </summary>
        /// <param name="image">The image, null for none.</param>
        /// <param name="isFailureShown">if set to <c>true</c> a notice is shown when there is no image.</param>
        private void SetImage(BitmapSource image, bool isFailureShown)
        {
            // Preview, the image is shown whole inside the largest preview
            if (image != null)
            {
                var scale = Math.Min(MaxPreviewScale, Math.Min(MaxPreviewWidth / image.PixelWidth, MaxPreviewHeight / image.PixelHeight));
                PreviewWidth = Math.Max(1, Math.Round(image.PixelWidth * scale));
                PreviewHeight = Math.Max(1, Math.Round(image.PixelHeight * scale));
            }

            // Image
            _cropArea = Rect.Empty;
            InternalImage = image;
            NotifyPropertyChanged(nameof(SourceWidth));
            NotifyPropertyChanged(nameof(SourceHeight));
            NotifyPropertyChanged(nameof(SourceText));
            NotifyPropertyChanged(nameof(ResultWidth));
            NotifyPropertyChanged(nameof(ResultHeight));
            NotifyPropertyChanged(nameof(ResultText));
            NotifyPropertyChanged(nameof(CropAspectRatio));

            // Area, the largest in the center of the image
            CropControl.Reset();
            _cropArea = CropControl.Area;
            NotifyPropertyChanged(nameof(CropText));
            StatusMessage = image == null && isFailureShown ? Errors.ImageLoadFailed : null;
            UpdateStatus();
            CommandManager.InvalidateRequerySuggested();
        }


        /// <summary>
        /// Gets the size the image is cropped to, a size with only a width or a height keeps the shape of the image.
        /// </summary>
        private (int Width, int Height) GetResultSize()
        {
            var width = Math.Max(0, _options.Width);
            var height = Math.Max(0, _options.Height);
            if ((width > 0 && height > 0) || _internalImage == null)
                return (width, height);
            if (width > 0)
                return (width, Math.Max(1, (int)Math.Round((double)SourceHeight * width / SourceWidth)));
            if (height > 0)
                return (Math.Max(1, (int)Math.Round((double)SourceWidth * height / SourceHeight)), height);

            // No size, the result is the area as it is
            return _cropArea.IsEmpty
                ? (SourceWidth, SourceHeight)
                : (Math.Max(1, (int)Math.Round(_cropArea.Width)), Math.Max(1, (int)Math.Round(_cropArea.Height)));
        }


        /// <summary>
        /// Shows a notice when the area the result is made from is smaller than the result.
        /// </summary>
        private void UpdateStatus()
        {
            if (_internalImage == null)
                return;

            StatusMessage = !_cropArea.IsEmpty && _options.Width > 0 && Math.Round(_cropArea.Width) < ResultWidth
                ? Default.CropAreaScaledUp
                : null;
        }


        /// <summary>
        /// Crops the area out of the image and scales it to the size of the result.
        /// </summary>
        private WriteableBitmap CropImage()
        {
            // Area, in whole pixels inside the image
            var area = _cropArea.IsEmpty ? new Rect(0, 0, SourceWidth, SourceHeight) : _cropArea;
            var width = Math.Clamp((int)Math.Round(area.Width), 1, SourceWidth);
            var height = Math.Clamp((int)Math.Round(area.Height), 1, SourceHeight);
            var x = Math.Clamp((int)Math.Round(area.X), 0, SourceWidth - width);
            var y = Math.Clamp((int)Math.Round(area.Y), 0, SourceHeight - height);
            var croppedBitmap = new CroppedBitmap(_internalImage, new Int32Rect(x, y, width, height));

            // Size
            var resultSize = GetResultSize();
            var isUnscaled = resultSize.Width <= 0 || resultSize.Height <= 0 || (resultSize.Width == width && resultSize.Height == height);
            _isResultUnchanged = isUnscaled && width == SourceWidth && height == SourceHeight;
            if (isUnscaled)
                return new WriteableBitmap(croppedBitmap);

            var scaleTransform = new ScaleTransform((double)resultSize.Width / width, (double)resultSize.Height / height);
            return new WriteableBitmap(new TransformedBitmap(croppedBitmap, scaleTransform));
        }


        /// <summary>
        /// Loads the image file, null if the file is missing or is not an image.
        /// </summary>
        /// <param name="filename">The filename.</param>
        private static BitmapSource LoadImageFile(string filename)
        {
            try
            {
                return ImageService.LoadFromFile(filename);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }


    /// <summary>
    /// The options of an image crop: the size the image is cropped to, for the model that receives it.
    /// </summary>
    public sealed record CropImageOptions
    {
        /// <summary>
        /// Gets the width of the result, zero for the width of the area that is chosen.
        /// An area of the shape of the result is chosen in the image and scaled to the size.
        /// </summary>
        public int Width { get; init; }

        /// <summary>
        /// Gets the height of the result, zero for the height of the area that is chosen.
        /// </summary>
        public int Height { get; init; }
    }
}
