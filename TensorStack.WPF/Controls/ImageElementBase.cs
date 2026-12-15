using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using TensorStack.Common;
using TensorStack.Common.Common;
using TensorStack.WPF.Dialogs;
using TensorStack.WPF.Image;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Controls
{
    public class ImageElementBase : BaseControl
    {
        private bool _isContextMenuEnabled = true;
        private BitmapSource _cropSource;
        private ImageInput _cropResult;

        /// <summary>
        /// Initializes a new instance of the <see cref="ImageElementBase"/> class.
        /// </summary>
        public ImageElementBase()
        {
            ClearCommand = new AsyncRelayCommand(ClearAsync, CanClear);
            SaveSourceCommand = new AsyncRelayCommand(SaveSourceAsync, CanSaveSource);
            LoadSourceCommand = new AsyncRelayCommand(LoadSourceAsync, CanLoadSource);
            CopySourceCommand = new AsyncRelayCommand(CopySourceAsync, CanCopySource);
            PasteSourceCommand = new AsyncRelayCommand(PasteSourceAsync, CanPasteSource);
            CaptureSourceCommand = new AsyncRelayCommand(CaptureSourceAsync, CanCaptureSource);
            CropSourceCommand = new AsyncRelayCommand(CropSourceAsync, CanCropSource);
        }

        public static readonly DependencyProperty SourceProperty = DependencyProperty.Register(nameof(Source), typeof(ImageInput), typeof(ImageElementBase), new PropertyMetadata<ImageElementBase>((c) => c.OnValueChanged()));
        public static readonly DependencyProperty CropWidthProperty = DependencyProperty.Register(nameof(CropWidth), typeof(int), typeof(ImageElementBase), new PropertyMetadata<ImageElementBase>((c) => c.OnCropChanged()));
        public static readonly DependencyProperty CropHeightProperty = DependencyProperty.Register(nameof(CropHeight), typeof(int), typeof(ImageElementBase), new PropertyMetadata<ImageElementBase>((c) => c.OnCropChanged()));
        public static readonly DependencyProperty IsCropOptionalProperty = DependencyProperty.Register(nameof(IsCropOptional), typeof(bool), typeof(ImageElementBase), new PropertyMetadata<ImageElementBase>((c) => c.OnCropChanged()));
        public static readonly DependencyProperty IsToolbarEnabledProperty = DependencyProperty.Register(nameof(IsToolbarEnabled), typeof(bool), typeof(ImageElementBase), new PropertyMetadata(true));
        public static readonly DependencyProperty IsLoadEnabledProperty = DependencyProperty.Register(nameof(IsLoadEnabled), typeof(bool), typeof(ImageElementBase), new PropertyMetadata(true));
        public static readonly DependencyProperty IsCaptureEnabledProperty = DependencyProperty.Register(nameof(IsCaptureEnabled), typeof(bool), typeof(ImageElementBase), new PropertyMetadata(true));
        public static readonly DependencyProperty IsSaveEnabledProperty = DependencyProperty.Register(nameof(IsSaveEnabled), typeof(bool), typeof(ImageElementBase), new PropertyMetadata(true));
        public static readonly DependencyProperty IsRemoveEnabledProperty = DependencyProperty.Register(nameof(IsRemoveEnabled), typeof(bool), typeof(ImageElementBase), new PropertyMetadata(true));
        public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(nameof(Progress), typeof(ProgressInfo), typeof(ImageElementBase));
        public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(nameof(Placeholder), typeof(BitmapSource), typeof(ImageElementBase));
        public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(ImageElementBase));
        public static readonly DependencyProperty IsInputEnabledProperty = DependencyProperty.Register(nameof(IsInputEnabled), typeof(bool), typeof(ImageElementBase), new PropertyMetadata(true));
        public event EventHandler<ImageInput> SourceChanged;
        public event EventHandler<MediaImportEventArgs> OnMediaImport;

        public ImageInput Source
        {
            get { return (ImageInput)GetValue(SourceProperty); }
            set { SetValue(SourceProperty, value); }
        }

        public int CropWidth
        {
            get { return (int)GetValue(CropWidthProperty); }
            set { SetValue(CropWidthProperty, value); }
        }

        public int CropHeight
        {
            get { return (int)GetValue(CropHeightProperty); }
            set { SetValue(CropHeightProperty, value); }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the source keeps its own size until it is cropped with the crop button, otherwise it is cropped when it is loaded.
        /// </summary>
        public bool IsCropOptional
        {
            get { return (bool)GetValue(IsCropOptionalProperty); }
            set { SetValue(IsCropOptionalProperty, value); }
        }

        public bool IsToolbarEnabled
        {
            get { return (bool)GetValue(IsToolbarEnabledProperty); }
            set { SetValue(IsToolbarEnabledProperty, value); }
        }

        public bool IsLoadEnabled
        {
            get { return (bool)GetValue(IsLoadEnabledProperty); }
            set { SetValue(IsLoadEnabledProperty, value); }
        }

        public bool IsCaptureEnabled
        {
            get { return (bool)GetValue(IsCaptureEnabledProperty); }
            set { SetValue(IsCaptureEnabledProperty, value); }
        }

        public bool IsSaveEnabled
        {
            get { return (bool)GetValue(IsSaveEnabledProperty); }
            set { SetValue(IsSaveEnabledProperty, value); }
        }

        public bool IsRemoveEnabled
        {
            get { return (bool)GetValue(IsRemoveEnabledProperty); }
            set { SetValue(IsRemoveEnabledProperty, value); }
        }

        public bool IsInputEnabled
        {
            get { return (bool)GetValue(IsInputEnabledProperty); }
            set { SetValue(IsInputEnabledProperty, value); }
        }

        public ProgressInfo Progress
        {
            get { return (ProgressInfo)GetValue(ProgressProperty); }
            set { SetValue(ProgressProperty, value); }
        }

        public BitmapSource Placeholder
        {
            get { return (BitmapSource)GetValue(PlaceholderProperty); }
            set { SetValue(PlaceholderProperty, value); }
        }

        public string Title
        {
            get { return (string)GetValue(TitleProperty); }
            set { SetValue(TitleProperty, value); }
        }

        public bool IsContextMenuEnabled
        {
            get { return _isContextMenuEnabled; }
            set { SetProperty(ref _isContextMenuEnabled, value); }
        }

        public AsyncRelayCommand ClearCommand { get; }
        public AsyncRelayCommand LoadSourceCommand { get; }
        public AsyncRelayCommand SaveSourceCommand { get; }
        public AsyncRelayCommand CopySourceCommand { get; }
        public AsyncRelayCommand PasteSourceCommand { get; }
        public AsyncRelayCommand CaptureSourceCommand { get; }
        public AsyncRelayCommand CropSourceCommand { get; }
        public bool HasSourceImage => Source != null;

        /// <summary>
        /// Gets a value indicating whether the source no longer matches the crop size, so it needs to be cropped again.
        /// </summary>
        public bool IsCropRequired => !IsCropOptional && HasSourceImage && CropWidth > 0 && CropHeight > 0 && (Source.Width != CropWidth || Source.Height != CropHeight);

        /// <summary>
        /// Gets the message shown when the source needs to be cropped again.
        /// </summary>
        public string CropRequiredMessage => string.Format(Default.CropRequired, $"{CropWidth} x {CropHeight}");


        /// <summary>
        /// Called when DependencyProperty changeded.
        /// </summary>
        protected virtual Task OnValueChanged()
        {
            if (Source != _cropResult)
            {
                _cropSource = null;
                _cropResult = null;
            }

            SourceChanged?.Invoke(this, Source);
            NotifyCropChanged();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Called when the crop size has changed.
        /// </summary>
        private Task OnCropChanged()
        {
            NotifyCropChanged();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Notifies that the crop state has changed.
        /// </summary>
        private void NotifyCropChanged()
        {
            NotifyPropertyChanged(nameof(IsCropRequired));
            NotifyPropertyChanged(nameof(CropRequiredMessage));
        }


        /// <summary>
        /// Clears thes control
        /// </summary>
        protected virtual Task ClearAsync()
        {
            Source = null;
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether this instance can clear.
        /// </summary>
        /// <returns><c>true</c> if this instance can clear; otherwise, <c>false</c>.</returns>
        protected virtual bool CanClear()
        {
            return HasSourceImage && IsRemoveEnabled;
        }


        /// <summary>
        /// Load source
        /// </summary>
        protected virtual async Task LoadSourceAsync()
        {
            var image = await LoadImageAsync();
            if (image != null)
                Source = image;
        }


        /// <summary>
        /// Determines whether this instance can load source.
        /// </summary>
        /// <returns><c>true</c> if this instance can load source; otherwise, <c>false</c>.</returns>
        protected virtual bool CanLoadSource()
        {
            return IsLoadEnabled && IsInputEnabled;
        }


        /// <summary>
        /// Saves the source
        /// </summary>
        protected virtual async Task SaveSourceAsync()
        {
            var saveFilename = await DialogService.SaveFileAsync(Default.SaveImage, Default.Image, filter: $"{string.Format(Default.FilesFormat, "PNG")} (*.png)|*.png", defualtExt: "png");
            if (!string.IsNullOrEmpty(saveFilename))
            {
                await Source.SaveAsync(saveFilename);
            }
        }


        /// <summary>
        /// Determines whether this instance can save source.
        /// </summary>
        /// <returns><c>true</c> if this instance can save source; otherwise, <c>false</c>.</returns>
        protected virtual bool CanSaveSource()
        {
            return HasSourceImage;
        }


        /// <summary>
        /// Copies the source.
        /// </summary>
        protected virtual Task CopySourceAsync()
        {
            Clipboard.SetImage(Source.Image);
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether this instance can copy source.
        /// </summary>
        /// <returns><c>true</c> if this instance can copy source; otherwise, <c>false</c>.</returns>
        protected virtual bool CanCopySource()
        {
            return HasSourceImage;
        }


        /// <summary>
        /// Paste source
        /// </summary>
        protected virtual async Task PasteSourceAsync()
        {
            if (!IsLoadEnabled || !IsInputEnabled)
                return;

            if (Clipboard.ContainsImage())
            {
                var image = await LoadImageAsync(initialImage: Clipboard.GetImage());
                if (image != null)
                    Source = image;
            }
            else if (Clipboard.ContainsFileDropList())
            {
                var imageFilename = Clipboard.GetFileDropList()
                    .OfType<string>()
                    .FirstOrDefault();
                var image = await LoadImageAsync(imageFilename);
                if (image != null)
                    Source = image;
            }
        }


        /// <summary>
        /// Determines whether this instance can paste source.
        /// </summary>
        /// <returns><c>true</c> if this instance can paste source; otherwise, <c>false</c>.</returns>
        protected virtual bool CanPasteSource()
        {
            return IsLoadEnabled && IsInputEnabled;
        }


        /// <summary>
        /// Captures the source from a camera, the image is captured at the crop size
        /// </summary>
        protected virtual async Task CaptureSourceAsync()
        {
            var captureDialog = DialogService.GetDialog<CaptureDialog>();
            var captureOptions = new CaptureOptions { CropWidth = CropWidth, CropHeight = CropHeight };
            if (!await captureDialog.ShowDialogAsync(MediaType.Image, captureOptions))
                return;

            await captureDialog.GetResultFileAsync();
            captureDialog.GetImageResult()?.Dispose();
            var captureFile = captureDialog.MoveResultToHistory();
            var image = await LoadImageAsync(captureFile);
            if (image?.SourceFile != captureFile)
                FileHelper.QueueDeleteFile(captureFile);
            if (image != null)
                Source = image;
        }


        /// <summary>
        /// Determines whether this instance can capture source.
        /// </summary>
        /// <returns><c>true</c> if this instance can capture source; otherwise, <c>false</c>.</returns>
        protected virtual bool CanCaptureSource()
        {
            return IsLoadEnabled && IsCaptureEnabled && IsInputEnabled;
        }


        /// <summary>
        /// Crops the source again at the crop size, from the image it was cropped from when that is known.
        /// </summary>
        protected virtual async Task CropSourceAsync()
        {
            var cropSource = _cropResult == Source && _cropSource != null ? _cropSource : Source.Image;
            var cropImageDialog = DialogService.GetDialog<CropImageDialog>();
            if (!await cropImageDialog.ShowDialogAsync(cropSource, new CropImageOptions { Width = CropWidth, Height = CropHeight }))
                return;

            Source = SetCropResult(cropSource, await CreateCropResultAsync(cropImageDialog));
        }


        /// <summary>
        /// Determines whether this instance can crop source.
        /// </summary>
        /// <returns><c>true</c> if this instance can crop source; otherwise, <c>false</c>.</returns>
        protected virtual bool CanCropSource()
        {
            return HasSourceImage && CropWidth > 0 && CropHeight > 0 && IsLoadEnabled && IsInputEnabled;
        }


        /// <summary>
        /// Creates the image of a crop, saved to the history folder and imported so it can be loaded again.
        /// </summary>
        /// <param name="cropImageDialog">The crop dialog that made the crop.</param>
        /// <returns>The crop.</returns>
        private async Task<ImageInput> CreateCropResultAsync(CropImageDialog cropImageDialog)
        {
            var imageFile = await cropImageDialog.SaveImageResultAsync();
            var image = new ImageInput(cropImageDialog.GetImageResult(), imageFile);
            if (!string.IsNullOrEmpty(imageFile))
                OnMediaImport?.Invoke(this, new MediaImportEventArgs(imageFile, image));

            return image;
        }


        /// <summary>
        /// Keeps the image a crop was made from, so the crop can be made again from it.
        /// </summary>
        /// <param name="cropSource">The image the crop was made from.</param>
        /// <param name="cropResult">The crop.</param>
        /// <returns>The crop.</returns>
        private ImageInput SetCropResult(BitmapSource cropSource, ImageInput cropResult)
        {
            _cropSource = cropSource;
            _cropResult = cropResult;
            return cropResult;
        }


        /// <summary>
        /// Load image as an image from file
        /// </summary>
        /// <param name="initialFilename">The initial filename.</param>
        /// <param name="initialImage">The initial image.</param>
        /// <returns>ImageInput</returns>
        protected virtual async Task<ImageInput> LoadImageAsync(string initialFilename = null, BitmapSource initialImage = null)
        {
            if (!IsCropOptional && CropWidth > 0 && CropHeight > 0)
            {
                if (!string.IsNullOrEmpty(initialFilename))
                    initialImage = await ImageService.LoadFromFileAsync(initialFilename);

                if (initialImage?.PixelWidth == CropWidth && initialImage?.PixelHeight == CropHeight)
                {
                    var imageInput = SetCropResult(initialImage, new ImageInput(initialImage, initialFilename));
                    if (!string.IsNullOrEmpty(initialFilename))
                        OnMediaImport?.Invoke(this, new MediaImportEventArgs(initialFilename, initialImage));

                    return imageInput;
                }

                var loadImageDialog = DialogService.GetDialog<CropImageDialog>();
                if (await loadImageDialog.ShowDialogAsync(initialImage, new CropImageOptions { Width = CropWidth, Height = CropHeight }))
                {
                    return SetCropResult(initialImage ?? loadImageDialog.InternalImage, await CreateCropResultAsync(loadImageDialog));
                }
            }
            else if (initialImage is not null)
            {
                return new ImageInput(initialImage);
            }
            else
            {
                var imageFilename = initialFilename ?? await DialogService.OpenFileAsync(Default.OpenImage, filter: $"{Default.ImageFiles} |*.bmp;*.jpg;*.jpeg;*.png;*.gif;*.tif;*.tiff|{Default.AllFiles}|*.*");
                if (!string.IsNullOrEmpty(imageFilename))
                {
                    try
                    {
                        var imageInput = new ImageInput(imageFilename);
                        OnMediaImport?.Invoke(this, new MediaImportEventArgs(imageFilename, imageInput));
                        return imageInput;
                    }
                    catch (Exception)
                    {
                        // A file that is damaged or is not an image can't be opened
                        await DialogService.ShowErrorAsync(Default.OpenImage, Errors.ImageLoadFailed);
                    }
                }
            }
            return null;
        }


        /// <summary>
        /// On Drop
        /// </summary>
        /// <param name="e">The <see cref="T:System.Windows.DragEventArgs" /> that contains the event data.</param>
        protected override async void OnDrop(DragEventArgs e)
        {
            base.OnDrop(e);
            if (!IsLoadEnabled || !IsInputEnabled)
                return;

            Progress?.Indeterminate();

            var image = GetDropImage(e);
            if (image != null)
                Source = await image;

            Progress?.Clear();
        }


        protected async Task<ImageInput> GetDropImage(DragEventArgs e)
        {
            var fileNames = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (!fileNames.IsNullOrEmpty())
            {
                return await LoadImageAsync(fileNames.FirstOrDefault());
            }
            else
            {
                var bitmapImage = e.Data.GetData(typeof(BitmapSource)) as BitmapSource;
                if (bitmapImage is not null)
                {
                    return await LoadImageAsync(initialImage: bitmapImage);
                }
            }
            return null;
        }
    }
}
