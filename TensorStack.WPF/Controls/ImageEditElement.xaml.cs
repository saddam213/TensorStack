using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using TensorStack.WPF.Adorner;
using TensorStack.WPF.Image;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// Interaction logic for ImageEditElement.xaml
    /// </summary>
    public partial class ImageEditElement : ImageElementBase
    {
        private const int MaskHistoryLimit = 30;
        private readonly ResizeAdorner _resizeImageAdorner;
        private readonly List<MaskEdit> _maskUndo;
        private readonly List<MaskEdit> _maskRedo;
        private WriteableBitmap _maskBackground;
        private ImageInput _maskSource;
        private Point _segmentStartPoint;
        private Rectangle _segmentRectangle;
        private bool _isSegmentEnabled;
        private bool _isSegmenting;
        private int _maskDrawSize;
        private bool _isMaskInvertEnabled;
        private DrawingAttributes _maskAttributes;
        private InkCanvasEditingMode _maskEditingMode;
        private ImageEditMode _selectedEditMode;
        private Point _selectionStartPoint;
        private Rectangle _selectionRectangle;
        private int _selectionSize;
        private bool _isSelectionFilled;
        private bool _isResizeEnabled;
        private bool _isSelectEnabled;
        private bool _isMaskEnabled;

        /// <summary>
        /// Initializes a new instance of the <see cref="ImageEditElement"/> class.
        /// </summary>
        public ImageEditElement()
        {
            MaskDrawSize = 20;
            SelectionSize = 4;
            Progress = new ProgressInfo();
            _maskUndo = new List<MaskEdit>();
            _maskRedo = new List<MaskEdit>();
            MaskEditingMode = InkCanvasEditingMode.None;

            ChangeModeCommand = new AsyncRelayCommand<ImageEditMode>(ChangeModeAsync);
            SaveCanvasCommand = new AsyncRelayCommand(SaveCanvasAsync, CanSaveCanvas);
            CopyCanvasCommand = new AsyncRelayCommand(CopyCanvasAsync, CanCopyCanvas);

            LoadMaskCommand = new AsyncRelayCommand(LoadMaskAsync, CanLoadMask);
            SaveMaskCommand = new AsyncRelayCommand(SaveMaskAsync, CanSaveMask);
            CopyMaskCommand = new AsyncRelayCommand(CopyMaskAsync, CanCopyMask);
            MaskClearCommand = new AsyncRelayCommand(MaskClear);
            MaskUndoCommand = new AsyncRelayCommand(MaskUndo, CanMaskUndo);
            MaskRedoCommand = new AsyncRelayCommand(MaskRedo, CanMaskRedo);
            UndoCommand = new AsyncRelayCommand(UndoAsync, CanUndo);

            InitializeComponent();
            _resizeImageAdorner = new ResizeAdorner(ResizeContainer, true, 3f, x => NotifyPropertyChanged(nameof(IsResizeModified)));
            TurnHighContrastOff();
            Loaded += ImageEditElement_Loaded;
            Unloaded += ImageEditElement_Unloaded;
        }

        public static readonly DependencyProperty SourceMaskProperty = DependencyProperty.Register(nameof(SourceMask), typeof(ImageInput), typeof(ImageEditElement), new PropertyMetadata<ImageEditElement>((c) => c.OnMaskValueChanged()));
        public static readonly DependencyProperty CanvasWidthProperty = DependencyProperty.Register(nameof(CanvasWidth), typeof(int), typeof(ImageEditElement), new PropertyMetadata<ImageEditElement>((c) => c.OnSizeChanged()) { DefaultValue = 512 });
        public static readonly DependencyProperty CanvasHeightProperty = DependencyProperty.Register(nameof(CanvasHeight), typeof(int), typeof(ImageEditElement), new PropertyMetadata<ImageEditElement>((c) => c.OnSizeChanged()) { DefaultValue = 512 });
        public static readonly DependencyProperty IsLoadMaskEnabledProperty = DependencyProperty.Register(nameof(IsLoadMaskEnabled), typeof(bool), typeof(ImageEditElement));
        public static readonly DependencyProperty IsSaveMaskEnabledProperty = DependencyProperty.Register(nameof(IsSaveMaskEnabled), typeof(bool), typeof(ImageEditElement));
        public static readonly DependencyProperty IsSaveCanvasEnabledProperty = DependencyProperty.Register(nameof(IsSaveCanvasEnabled), typeof(bool), typeof(ImageEditElement));
        public static readonly DependencyProperty MaskColorProperty = DependencyProperty.Register(nameof(MaskColor), typeof(Color), typeof(ImageEditElement), new PropertyMetadata<ImageEditElement>((c) => c.OnMaskColorChanged()) { DefaultValue = Color.FromArgb(128, 255, 0, 0) });
        public static readonly DependencyProperty CanvasColorProperty = DependencyProperty.Register(nameof(CanvasColor), typeof(Color), typeof(ImageEditElement), new PropertyMetadata(Color.FromArgb(255, 128, 128, 128)));
        public static readonly DependencyProperty SelectionColorProperty = DependencyProperty.Register(nameof(SelectionColor), typeof(Color), typeof(ImageEditElement), new PropertyMetadata(Colors.Red));
        public AsyncRelayCommand<ImageEditMode> ChangeModeCommand { get; }
        public AsyncRelayCommand SaveCanvasCommand { get; }
        public AsyncRelayCommand LoadMaskCommand { get; }
        public AsyncRelayCommand SaveMaskCommand { get; }
        public AsyncRelayCommand CopyMaskCommand { get; }
        public AsyncRelayCommand CopyCanvasCommand { get; }
        public AsyncRelayCommand MaskClearCommand { get; }
        public AsyncRelayCommand MaskUndoCommand { get; }
        public AsyncRelayCommand MaskRedoCommand { get; }
        public AsyncRelayCommand UndoCommand { get; }
        public event EventHandler CanvasSizeChanged;
        public bool HasMaskImage => SourceMask != null;
        public bool HasImage => HasSourceImage || HasMaskImage;

        public int CanvasWidth
        {
            get { return (int)GetValue(CanvasWidthProperty); }
            set { SetValue(CanvasWidthProperty, value); }
        }

        public int CanvasHeight
        {
            get { return (int)GetValue(CanvasHeightProperty); }
            set { SetValue(CanvasHeightProperty, value); }
        }

        public ImageInput SourceMask
        {
            get { return (ImageInput)GetValue(SourceMaskProperty); }
            set { SetValue(SourceMaskProperty, value); }
        }

        public bool IsLoadMaskEnabled
        {
            get { return (bool)GetValue(IsLoadMaskEnabledProperty); }
            set { SetValue(IsLoadMaskEnabledProperty, value); }
        }

        public bool IsSaveMaskEnabled
        {
            get { return (bool)GetValue(IsSaveMaskEnabledProperty); }
            set { SetValue(IsSaveMaskEnabledProperty, value); }
        }

        public bool IsSaveCanvasEnabled
        {
            get { return (bool)GetValue(IsSaveCanvasEnabledProperty); }
            set { SetValue(IsSaveCanvasEnabledProperty, value); }
        }

        public Color MaskColor
        {
            get { return (Color)GetValue(MaskColorProperty); }
            set { SetValue(MaskColorProperty, value); }
        }

        public Color CanvasColor
        {
            get { return (Color)GetValue(CanvasColorProperty); }
            set { SetValue(CanvasColorProperty, value); }
        }

        public Color SelectionColor
        {
            get { return (Color)GetValue(SelectionColorProperty); }
            set { SetValue(SelectionColorProperty, value); }
        }

        public bool IsMaskEnabled
        {
            get { return _isMaskEnabled; }
            set { SetProperty(ref _isMaskEnabled, value); }
        }

        public bool IsResizeEnabled
        {
            get { return _isResizeEnabled; }
            set { SetProperty(ref _isResizeEnabled, value); }
        }

        public bool IsSelectEnabled
        {
            get { return _isSelectEnabled; }
            set { SetProperty(ref _isSelectEnabled, value); }
        }

        public bool IsSegmentEnabled
        {
            get { return _isSegmentEnabled; }
            set { SetProperty(ref _isSegmentEnabled, value); }
        }

        public bool IsSegmenting
        {
            get { return _isSegmenting; }
            private set { SetProperty(ref _isSegmenting, value); }
        }

        /// <summary>
        /// Creates the object mask for a click or box in Segment mode, <c>null</c> when it failed.
        /// </summary>
        public Func<SegmentRequest, Task<ImageInput>> SegmentFunc { get; set; }

        public ImageEditMode SelectedEditMode
        {
            get { return _selectedEditMode; }
            set
            {
                SetProperty(ref _selectedEditMode, value);
                UpdateEditModeAsync();
            }
        }

        public InkCanvasEditingMode MaskEditingMode
        {
            get { return _maskEditingMode; }
            set { SetProperty(ref _maskEditingMode, value); }
        }

        public DrawingAttributes MaskAttributes
        {
            get { return _maskAttributes; }
            set { SetProperty(ref _maskAttributes, value); }
        }

        public bool IsMaskInvertEnabled
        {
            get { return _isMaskInvertEnabled; }
            set { SetProperty(ref _isMaskInvertEnabled, value); }
        }

        public int MaskDrawSize
        {
            get { return _maskDrawSize; }
            set
            {
                SetProperty(ref _maskDrawSize, value);
                UpdateMaskAttributes();
            }
        }

        public int SelectionSize
        {
            get { return _selectionSize; }
            set { SetProperty(ref _selectionSize, value); UpdateSelectionSize(); }
        }

        public bool IsSelectionFilled
        {
            get { return _isSelectionFilled; }
            set { SetProperty(ref _isSelectionFilled, value); }
        }


        /// <summary>
        /// Gets a value indicating whether mask canvas is modified.
        /// </summary>
        public bool IsMaskModified => MaskCanvas?.Strokes.Count > 0 || _maskBackground != null;

        /// <summary>
        /// Gets a value indicating whether resize canvas is modified.
        /// </summary>
        public bool IsResizeModified => IsResizeCanvasChanged();

        /// <summary>
        /// Gets a value indicating whether selection rectangle is modified.
        /// </summary>
        public bool IsSelectionModified => _selectionRectangle != null;


        /// <summary>
        /// Gets the input image.
        /// </summary>
        public ImageInput GetImage()
        {
            if (IsResizeModified)
                return new ImageInput(CreateBitmap(ImageContainer));

            return Source;
        }


        /// <summary>
        /// Gets the input image mask.
        /// </summary>
        public ImageInput GetImageMask()
        {
            return new ImageInput(GetMaskBitmap().ToBlackWhiteMask(_isMaskInvertEnabled));
        }


        /// <summary>
        /// Gets the mask at canvas size, painted pixels are non-zero, before any invert.
        /// </summary>
        private BitmapSource GetMaskBitmap()
        {
            if (IsSelectionModified)
                return CreateBitmap(MaskContainer);

            return _maskBackground ?? new WriteableBitmap(CanvasWidth, CanvasHeight, 96, 96, PixelFormats.Pbgra32, null);
        }


        /// <summary>
        /// Gets the input image canvas.
        /// </summary>
        public ImageInput GetImageCanvas()
        {
            if (IsMaskModified || IsSelectionModified || IsResizeModified)
                return new ImageInput(CreateBitmap(SourceContainer));

            return Source;
        }


        /// <summary>
        /// Places the image on the canvas at a share of its fitted size, aligned within the free space.
        /// </summary>
        /// <param name="scale">The size as a share of the size that fits the canvas.</param>
        /// <param name="alignX">The horizontal position, 0 left, 0.5 centre, 1 right.</param>
        /// <param name="alignY">The vertical position, 0 top, 0.5 centre, 1 bottom.</param>
        public void SetImagePlacement(double scale, double alignX, double alignY)
        {
            if (!HasSourceImage || CanvasWidth <= 0 || CanvasHeight <= 0)
                return;

            var fit = Math.Min(CanvasWidth / (double)Source.Width, CanvasHeight / (double)Source.Height);
            var width = Source.Width * fit * scale;
            var height = Source.Height * fit * scale;
            ResizeContainer.Width = width;
            ResizeContainer.Height = height;
            Canvas.SetLeft(ResizeContainer, (CanvasWidth - width) * alignX);
            Canvas.SetTop(ResizeContainer, (CanvasHeight - height) * alignY);
            NotifyPropertyChanged(nameof(IsResizeModified));
        }


        /// <summary>
        /// Gets where the image is drawn on the canvas in canvas pixels, empty when there is no image.
        /// </summary>
        public Rect GetImageBounds()
        {
            if (!HasSourceImage || ResizeContainer.Child is not FrameworkElement image || image.ActualWidth <= 0 || image.ActualHeight <= 0)
                return Rect.Empty;

            return image.TransformToAncestor(ImageCanvas).TransformBounds(new Rect(0, 0, image.ActualWidth, image.ActualHeight));
        }


        /// <summary>
        /// Called when DependencyProperty changeded.
        /// </summary>
        protected override async Task OnValueChanged()
        {
            await base.OnValueChanged();
            if (!ReferenceEquals(_maskSource, Source))
            {
                _maskSource = Source;
                if (IsMaskEnabled)
                {
                    ClearSelection();
                    ResetMask();
                }
            }
            UpdateMaskAttributes();
            NotifyPropertyChanged(nameof(HasImage));
        }


        /// <summary>
        /// Called when DependencyProperty changeded.
        /// </summary>
        private Task OnMaskValueChanged()
        {
            if (HasMaskImage)
                ApplyMask(ToMaskLayer(SourceMask.Image), false, true);

            UpdateMaskAttributes();
            NotifyPropertyChanged(nameof(HasImage));
            return Task.CompletedTask;
        }


        /// <summary>
        /// Clears the control
        /// </summary>
        protected override Task ClearAsync()
        {
            Source = null;
            SourceMask = null;
            ResetCanvas();
            ClearSelection();
            ResetMask();
            NotifyPropertyChanged(nameof(HasImage));
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether this instance can clear.
        /// </summary>
        /// <returns><c>true</c> if this instance can clear; otherwise, <c>false</c>.</returns>
        protected override bool CanClear()
        {
            return (HasSourceImage || HasMaskImage) && IsRemoveEnabled;
        }


        /// <summary>
        /// Load Mask
        /// </summary>
        private async Task LoadMaskAsync()
        {
            var maskFile = await DialogService.OpenFileAsync(Default.OpenImage, filter: $"{Default.ImageFiles} |*.bmp;*.jpg;*.jpeg;*.png;*.gif;*.tif;*.tiff|{Default.AllFiles}|*.*");
            if (string.IsNullOrEmpty(maskFile))
                return;

            SourceMask = new ImageInput(maskFile);
        }


        /// <summary>
        /// Determines whether this instance can load Mask.
        /// </summary>
        /// <returns><c>true</c> if this instance can load overMasklay; otherwise, <c>false</c>.</returns>
        private bool CanLoadMask()
        {
            return IsLoadMaskEnabled && IsInputEnabled;
        }


        /// <summary>
        /// Save the Mask
        /// </summary>
        private async Task SaveMaskAsync()
        {
            var saveFilename = await DialogService.SaveFileAsync(Default.SaveMask, Default.Mask, filter: $"{string.Format(Default.FilesFormat, "PNG")} (*.png)|*.png", defualtExt: "png");
            if (!string.IsNullOrEmpty(saveFilename))
            {
                var maskImage = new ImageInput(GetMaskBitmap().ToBlackWhiteMask(false));
                await maskImage.SaveAsync(saveFilename);
            }
        }


        /// <summary>
        /// Determines whether this instance can save Mask.
        /// </summary>
        /// <returns><c>true</c> if this instance can save Mask; otherwise, <c>false</c>.</returns>
        private bool CanSaveMask()
        {
            return HasSourceImage && (IsMaskModified || IsSelectionModified);
        }


        /// <summary>
        /// Save the canvas
        /// </summary>
        private async Task SaveCanvasAsync()
        {
            var saveFilename = await DialogService.SaveFileAsync(Default.SaveCanvas, Default.Canvas, filter: $"{string.Format(Default.FilesFormat, "PNG")} (*.png)|*.png", defualtExt: "png");
            if (!string.IsNullOrEmpty(saveFilename))
            {
                var canvasImage = GetImageCanvas();
                await canvasImage.SaveAsync(saveFilename);
            }
        }


        /// <summary>
        /// Determines whether this instance can save canvas.
        /// </summary>
        /// <returns><c>true</c> if this instance can save canvas; otherwise, <c>false</c>.</returns>
        private bool CanSaveCanvas()
        {
            return HasSourceImage && (IsMaskModified || IsResizeModified || IsSelectionModified);
        }


        /// <summary>
        /// Copies the Mask.
        /// </summary>
        private Task CopyMaskAsync()
        {
            var maskImage = new ImageInput(GetMaskBitmap().ToBlackWhiteMask(false));
            Clipboard.SetImage(maskImage.Image);
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether this instance can copy Mask.
        /// </summary>
        /// <returns><c>true</c> if this instance can copy Mask; otherwise, <c>false</c>.</returns>
        private bool CanCopyMask()
        {
            return HasSourceImage && (IsMaskModified || IsSelectionModified);
        }


        /// <summary>
        /// Copies the canvas.
        /// </summary>
        private Task CopyCanvasAsync()
        {
            var canvasImage = GetImageCanvas();
            Clipboard.SetImage(canvasImage.Image);
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether this instance can copy canvas.
        /// </summary>
        /// <returns><c>true</c> if this instance can copy canvas; otherwise, <c>false</c>.</returns>
        private bool CanCopyCanvas()
        {
            return HasSourceImage;
        }


        /// <summary>
        /// Clears the mask and selection, without a mask it resets the Resize mode or clears the selection.
        /// </summary>
        private Task MaskClear()
        {
            if (!IsMaskEnabled)
            {
                if (_selectedEditMode == ImageEditMode.Resize)
                    ResetCanvas();
                else
                    ClearSelection();

                return Task.CompletedTask;
            }

            ClearSelection();
            if (_maskBackground is not null)
                PushMaskEdit(_maskBackground, null);

            return Task.CompletedTask;
        }


        /// <summary>
        /// Removes the mask and its undo history.
        /// </summary>
        private void ResetMask()
        {
            MaskCanvas.Strokes.Clear();
            SetMaskBackground(null);
            _maskUndo.Clear();
            _maskRedo.Clear();
        }


        /// <summary>
        /// Undo the last mask change.
        /// </summary>
        private Task MaskUndo()
        {
            if (_maskUndo.Count == 0)
                return Task.CompletedTask;

            var maskEdit = _maskUndo[^1];
            _maskUndo.RemoveAt(_maskUndo.Count - 1);
            _maskRedo.Add(maskEdit);
            SetMaskBackground(maskEdit.Before);
            return Task.CompletedTask;
        }


        /// <summary>
        /// Can undo the last mask change.
        /// </summary>
        private bool CanMaskUndo()
        {
            return _maskUndo.Count > 0;
        }


        /// <summary>
        /// Redo the last undone mask change.
        /// </summary>
        private Task MaskRedo()
        {
            if (_maskRedo.Count == 0)
                return Task.CompletedTask;

            var maskEdit = _maskRedo[^1];
            _maskRedo.RemoveAt(_maskRedo.Count - 1);
            _maskUndo.Add(maskEdit);
            SetMaskBackground(maskEdit.After);
            return Task.CompletedTask;
        }


        /// <summary>
        /// Can redo the last undone mask change.
        /// </summary>
        private bool CanMaskRedo()
        {
            return _maskRedo.Count > 0;
        }


        /// <summary>
        /// Ctrl+Z, undoes the last mask change when the mask is enabled, otherwise clears the control.
        /// </summary>
        private async Task UndoAsync()
        {
            if (IsMaskEnabled)
                await MaskUndo();
            else if (CanClear())
                await ClearAsync();
        }


        /// <summary>
        /// Determines whether Ctrl+Z can run.
        /// </summary>
        private bool CanUndo()
        {
            return IsMaskEnabled ? CanMaskUndo() : CanClear();
        }


        /// <summary>
        /// Adds an object mask to the mask, or removes it from the mask.
        /// </summary>
        /// <param name="mask">The white on black object mask.</param>
        /// <param name="isSubtract">if set to <c>true</c> the object is removed from the mask.</param>
        private void MergeMask(BitmapSource mask, bool isSubtract)
        {
            ApplyMask(ToMaskLayer(mask), isSubtract);
        }


        /// <summary>
        /// Adds a mask layer to the mask, removes it, or replaces the mask with it, as one undo step.
        /// </summary>
        /// <param name="maskLayer">The mask layer at canvas size, painted pixels are non-zero.</param>
        /// <param name="isSubtract">if set to <c>true</c> the layer is removed from the mask.</param>
        /// <param name="isReplace">if set to <c>true</c> the layer replaces the mask.</param>
        private void ApplyMask(WriteableBitmap maskLayer, bool isSubtract, bool isReplace = false)
        {
            var before = _maskBackground;
            var current = isReplace || before is null ? null : ScaleMask(before);
            PushMaskEdit(before, CombineMasks(current, maskLayer, isSubtract));
        }


        /// <summary>
        /// Shows the mask and adds the change to the undo history.
        /// </summary>
        /// <param name="before">The mask before the change.</param>
        /// <param name="after">The mask after the change.</param>
        private void PushMaskEdit(WriteableBitmap before, WriteableBitmap after)
        {
            SetMaskBackground(after);
            _maskUndo.Add(new MaskEdit(before, _maskBackground));
            if (_maskUndo.Count > MaskHistoryLimit)
                _maskUndo.RemoveAt(0);

            _maskRedo.Clear();
        }


        /// <summary>
        /// Sets the mask shown on the canvas, an empty mask is no mask.
        /// </summary>
        /// <param name="mask">The mask at canvas size, painted pixels are white, <c>null</c> for none.</param>
        private void SetMaskBackground(WriteableBitmap mask)
        {
            _maskBackground = mask is null || IsMaskEmpty(mask) ? null : mask;
            MaskLayer.OpacityMask = _maskBackground is null ? null : new ImageBrush(_maskBackground) { Stretch = Stretch.Fill };
            MaskLayer.Visibility = _maskBackground is null ? Visibility.Collapsed : Visibility.Visible;
            NotifyPropertyChanged(nameof(IsMaskModified));
        }


        /// <summary>
        /// Scales a mask to the canvas size.
        /// </summary>
        /// <param name="mask">The mask.</param>
        private WriteableBitmap ScaleMask(WriteableBitmap mask)
        {
            if (mask.PixelWidth == CanvasWidth && mask.PixelHeight == CanvasHeight)
                return mask;

            return ToMaskLayer(mask);
        }


        /// <summary>
        /// Scales an image to the canvas size.
        /// </summary>
        /// <param name="image">The image.</param>
        private BitmapSource ScaleToCanvas(BitmapSource image)
        {
            if (image.PixelWidth == CanvasWidth && image.PixelHeight == CanvasHeight)
                return image;

            var drawingVisual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(drawingVisual, BitmapScalingMode.NearestNeighbor);
            using (var drawingContext = drawingVisual.RenderOpen())
            {
                drawingContext.DrawImage(image, new Rect(0, 0, CanvasWidth, CanvasHeight));
            }

            var renderBitmap = new RenderTargetBitmap(CanvasWidth, CanvasHeight, 96, 96, PixelFormats.Pbgra32);
            renderBitmap.Render(drawingVisual);
            renderBitmap.Freeze();
            return renderBitmap;
        }


        /// <summary>
        /// Draws a shape on an empty canvas-size mask layer.
        /// </summary>
        /// <param name="draw">Draws the shape in white.</param>
        private WriteableBitmap DrawMaskLayer(Action<DrawingContext> draw)
        {
            var drawingVisual = new DrawingVisual();
            using (var drawingContext = drawingVisual.RenderOpen())
            {
                draw(drawingContext);
            }

            var renderBitmap = new RenderTargetBitmap(CanvasWidth, CanvasHeight, 96, 96, PixelFormats.Pbgra32);
            renderBitmap.Render(drawingVisual);
            return ToMaskLayer(renderBitmap);
        }


        /// <summary>
        /// Converts an image to a canvas-size mask layer, from its transparency or else its brightness.
        /// </summary>
        /// <param name="image">The image, white or opaque where the mask is.</param>
        private WriteableBitmap ToMaskLayer(BitmapSource image)
        {
            var source = new WriteableBitmap(new FormatConvertedBitmap(ScaleToCanvas(image), PixelFormats.Pbgra32, null, 0));
            var result = new WriteableBitmap(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32, null);
            source.Lock();
            result.Lock();
            unsafe
            {
                const int white = unchecked((int)0xFFFFFFFF);
                var sourceBuffer = (uint*)source.BackBuffer;
                var resultBuffer = (int*)result.BackBuffer;
                var pixelCount = source.PixelWidth * source.PixelHeight;
                var hasTransparency = false;
                for (int i = 0; i < pixelCount && !hasTransparency; i++)
                {
                    hasTransparency = (sourceBuffer[i] >> 24) < 250;
                }

                for (int i = 0; i < pixelCount; i++)
                {
                    var pixel = sourceBuffer[i];
                    var luminance = (((pixel >> 16) & 0xFF) * 299 + ((pixel >> 8) & 0xFF) * 587 + (pixel & 0xFF) * 114) / 1000;
                    var isMasked = hasTransparency ? (pixel >> 24) >= 128 : luminance >= 128;
                    resultBuffer[i] = isMasked ? white : 0;
                }
            }
            result.AddDirtyRect(new Int32Rect(0, 0, result.PixelWidth, result.PixelHeight));
            result.Unlock();
            source.Unlock();
            result.Freeze();
            return result;
        }


        /// <summary>
        /// Combines a mask with a mask layer of the same size, the union or the mask without the layer.
        /// </summary>
        /// <param name="mask">The current mask, <c>null</c> for none.</param>
        /// <param name="maskLayer">The mask layer.</param>
        /// <param name="isSubtract">if set to <c>true</c> the layer is removed from the mask.</param>
        private static WriteableBitmap CombineMasks(WriteableBitmap mask, WriteableBitmap maskLayer, bool isSubtract)
        {
            var result = mask is null ? new WriteableBitmap(maskLayer.PixelWidth, maskLayer.PixelHeight, 96, 96, PixelFormats.Pbgra32, null) : new WriteableBitmap(mask);
            result.Lock();
            unsafe
            {
                const int white = unchecked((int)0xFFFFFFFF);
                var resultBuffer = (int*)result.BackBuffer;
                var layerBuffer = (int*)maskLayer.BackBuffer;
                var pixelCount = Math.Min(result.PixelWidth * result.PixelHeight, maskLayer.PixelWidth * maskLayer.PixelHeight);
                for (int i = 0; i < pixelCount; i++)
                {
                    if (layerBuffer[i] != 0)
                        resultBuffer[i] = isSubtract ? 0 : white;
                }
            }
            result.AddDirtyRect(new Int32Rect(0, 0, result.PixelWidth, result.PixelHeight));
            result.Unlock();
            result.Freeze();
            return result;
        }


        /// <summary>
        /// Determines whether a mask has no painted pixels.
        /// </summary>
        /// <param name="mask">The mask.</param>
        private static bool IsMaskEmpty(WriteableBitmap mask)
        {
            unsafe
            {
                var buffer = (int*)mask.BackBuffer;
                var pixelCount = mask.PixelWidth * mask.PixelHeight;
                for (int i = 0; i < pixelCount; i++)
                {
                    if (buffer[i] != 0)
                        return false;
                }
            }
            return true;
        }


        /// <summary>
        /// Change mask mode
        /// </summary>
        /// <param name="mode">The mode.</param>
        private Task ChangeModeAsync(ImageEditMode mode)
        {
            SelectedEditMode = mode;
            return Task.CompletedTask;
        }


        /// <summary>
        /// Updates the EditMode.
        /// </summary>
        /// <returns>Task.</returns>
        private Task UpdateEditModeAsync()
        {
            MaskEditingMode = InkCanvasEditingMode.None;
            AdornerLayer.GetAdornerLayer(ResizeContainer)?.Remove(_resizeImageAdorner);
            switch (_selectedEditMode)
            {
                case ImageEditMode.None:
                    MaskCanvas.Cursor = Cursors.Arrow;
                    break;
                case ImageEditMode.Draw:
                    MaskCanvas.Cursor = Cursors.Pen;
                    MaskEditingMode = InkCanvasEditingMode.Ink;
                    break;
                case ImageEditMode.Erase:
                    MaskCanvas.Cursor = Cursors.Pen;
                    MaskEditingMode = InkCanvasEditingMode.Ink;
                    break;
                case ImageEditMode.Resize:
                    MaskCanvas.Cursor = Cursors.SizeAll;
                    AdornerLayer.GetAdornerLayer(ResizeContainer)?.Add(_resizeImageAdorner);
                    break;
                case ImageEditMode.Select:
                    MaskCanvas.Cursor = Cursors.Arrow;
                    break;
                case ImageEditMode.Segment:
                    MaskCanvas.Cursor = Cursors.Cross;
                    break;
                default:
                    break;
            }
            UpdateMaskAttributes();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Updates the brush, its size follows the canvas size and erasing shows in white.
        /// </summary>
        private void UpdateMaskAttributes()
        {
            var scale = Math.Max(1.0, Math.Max(CanvasWidth, CanvasHeight) / 512.0);
            MaskAttributes = new DrawingAttributes
            {
                Color = _selectedEditMode == ImageEditMode.Erase ? Color.FromArgb(160, 255, 255, 255) : MaskColor,
                Height = _maskDrawSize * scale,
                Width = _maskDrawSize * scale,
                IgnorePressure = true
            };
        }


        /// <summary>
        /// Resets the canvas.
        /// </summary>
        private void ResetCanvas()
        {
            ResizeContainer.Width = CanvasWidth;
            ResizeContainer.Height = CanvasHeight;
            Canvas.SetLeft(ResizeContainer, 0.0);
            Canvas.SetTop(ResizeContainer, 0.0);
            NotifyPropertyChanged(nameof(IsResizeModified));
        }


        /// <summary>
        /// Called when canvas size changed.
        /// </summary>
        /// <returns>Task.</returns>
        private Task OnSizeChanged()
        {
            if (CanvasWidth > 0 && CanvasHeight > 0)
            {
                ResetCanvas();
                UpdateMaskAttributes();
                if (_maskBackground is not null && (_maskBackground.PixelWidth != CanvasWidth || _maskBackground.PixelHeight != CanvasHeight))
                {
                    SetMaskBackground(ScaleMask(_maskBackground));
                    _maskUndo.Clear();
                    _maskRedo.Clear();
                }
                CanvasSizeChanged?.Invoke(this, EventArgs.Empty);
            }
            return Task.CompletedTask;
        }


        /// <summary>
        /// Called when MaskColor changed.
        /// </summary>
        private Task OnMaskColorChanged()
        {
            UpdateMaskAttributes();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether if the resize canvas changed.
        /// </summary>
        /// <returns><c>true</c> if [is resize canvas changed]; otherwise, <c>false</c>.</returns>
        private bool IsResizeCanvasChanged()
        {
            if (Source is null || ResizeContainer is null || ImageCanvas is null)
                return false;

            return ResizeContainer.Width != ImageCanvas.Width || ResizeContainer.Height != ImageCanvas.Height || Canvas.GetLeft(ResizeContainer) != 0 || Canvas.GetTop(ResizeContainer) != 0;
        }


        /// <summary>
        /// Creates the selection rectangle.
        /// </summary>
        /// <param name="position">The position.</param>
        private void CreateSelection(Point position)
        {
            ClearSelection();
            var transform = TransformToDescendant(SelectionCanvas);
            var selectionBrush = new SolidColorBrush(SelectionColor);
            _selectionStartPoint = transform.Transform(position);
            _selectionRectangle = new Rectangle
            {
                Width = 1,
                Height = 1
            };

            if (IsSelectionFilled)
            {
                _selectionRectangle.Fill = selectionBrush;
            }
            else
            {
                _selectionRectangle.Stroke = selectionBrush;
                _selectionRectangle.StrokeThickness = _selectionSize;
            }

            Canvas.SetLeft(_selectionRectangle, _selectionStartPoint.X);
            Canvas.SetTop(_selectionRectangle, _selectionStartPoint.Y);
            SelectionCanvas.Children.Add(_selectionRectangle);
        }


        /// <summary>
        /// Updates the selection rectangle.
        /// </summary>
        /// <param name="position">The position.</param>
        private void UpdateSelection(Point position)
        {
            if (_selectionRectangle == null)
                return;

            var transform = TransformToDescendant(SelectionCanvas);
            var canvasPoint = transform.Transform(position);
            double left = Math.Min(_selectionStartPoint.X, canvasPoint.X);
            double top = Math.Min(_selectionStartPoint.Y, canvasPoint.Y);
            double width = Math.Abs(canvasPoint.X - _selectionStartPoint.X);
            double height = Math.Abs(canvasPoint.Y - _selectionStartPoint.Y);

            Canvas.SetLeft(_selectionRectangle, left);
            Canvas.SetTop(_selectionRectangle, top);
            _selectionRectangle.Width = width;
            _selectionRectangle.Height = height;
        }


        /// <summary>
        /// Updates the size of the selection rectangle.
        /// </summary>
        private void UpdateSelectionSize()
        {
            if (_selectionRectangle != null)
                _selectionRectangle.StrokeThickness = _selectionSize;
        }


        /// <summary>
        /// Clears the selection rectangle.
        /// </summary>
        private void ClearSelection()
        {
            if (_selectionRectangle == null)
                return;

            SelectionCanvas.Children.Remove(_selectionRectangle);
            _selectionRectangle = null;
            NotifyPropertyChanged(nameof(IsSelectionModified));
        }


        /// <summary>
        /// Starts the object box in Segment mode.
        /// </summary>
        /// <param name="position">The position.</param>
        private void CreateSegmentBox(Point position)
        {
            ClearSegmentBox();
            _segmentStartPoint = TransformToDescendant(SelectionCanvas).Transform(position);
            _segmentRectangle = new Rectangle
            {
                Width = 0,
                Height = 0,
                Stroke = new SolidColorBrush(SelectionColor),
                StrokeThickness = 2,
                StrokeDashArray = [4, 2]
            };
            Canvas.SetLeft(_segmentRectangle, _segmentStartPoint.X);
            Canvas.SetTop(_segmentRectangle, _segmentStartPoint.Y);
            SelectionCanvas.Children.Add(_segmentRectangle);
        }


        /// <summary>
        /// Updates the object box in Segment mode.
        /// </summary>
        /// <param name="position">The position.</param>
        private void UpdateSegmentBox(Point position)
        {
            if (_segmentRectangle == null)
                return;

            var canvasPoint = TransformToDescendant(SelectionCanvas).Transform(position);
            Canvas.SetLeft(_segmentRectangle, Math.Min(_segmentStartPoint.X, canvasPoint.X));
            Canvas.SetTop(_segmentRectangle, Math.Min(_segmentStartPoint.Y, canvasPoint.Y));
            _segmentRectangle.Width = Math.Abs(canvasPoint.X - _segmentStartPoint.X);
            _segmentRectangle.Height = Math.Abs(canvasPoint.Y - _segmentStartPoint.Y);
        }


        /// <summary>
        /// Removes the object box.
        /// </summary>
        private void ClearSegmentBox()
        {
            if (_segmentRectangle == null)
                return;

            SelectionCanvas.Children.Remove(_segmentRectangle);
            _segmentRectangle = null;
        }


        /// <summary>
        /// Creates the object mask for the click or box and merges it into the mask, a box under a few pixels is a click.
        /// </summary>
        /// <param name="position">The mouse up position.</param>
        private async Task SegmentAsync(Point position)
        {
            if (_segmentRectangle == null)
                return;

            var endPoint = TransformToDescendant(SelectionCanvas).Transform(position);
            ClearSegmentBox();
            if (SegmentFunc is null || _isSegmenting || !HasSourceImage)
                return;

            var image = GetImage();
            var scaleX = image.Width / (double)CanvasWidth;
            var scaleY = image.Height / (double)CanvasHeight;
            var left = Math.Min(_segmentStartPoint.X, endPoint.X);
            var top = Math.Min(_segmentStartPoint.Y, endPoint.Y);
            var width = Math.Abs(endPoint.X - _segmentStartPoint.X);
            var height = Math.Abs(endPoint.Y - _segmentStartPoint.Y);
            var isBox = width >= 4 && height >= 4;
            var request = new SegmentRequest
            {
                Image = image,
                X = (int)((isBox ? left : endPoint.X) * scaleX),
                Y = (int)((isBox ? top : endPoint.Y) * scaleY),
                Width = isBox ? (int)(width * scaleX) : 0,
                Height = isBox ? (int)(height * scaleY) : 0,
                IsSubtract = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)
            };

            try
            {
                IsSegmenting = true;
                MaskCanvas.Cursor = Cursors.Wait;
                Progress?.Indeterminate();
                var mask = await SegmentFunc(request);
                if (mask is not null)
                    MergeMask(mask.Image, request.IsSubtract);
            }
            finally
            {
                Progress?.Clear();
                IsSegmenting = false;
                if (_selectedEditMode == ImageEditMode.Segment)
                    MaskCanvas.Cursor = Cursors.Cross;
            }
        }


        /// <summary>
        /// Creates the bitmap source.
        /// </summary>
        private RenderTargetBitmap CreateBitmap(UIElement element)
        {
            return element.CreateBitmap(CanvasWidth, CanvasHeight);
        }


        /// <summary>
        /// Applies the edit mode again once loaded, a mode set before the adorner layer existed has no resize handles.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="RoutedEventArgs"/> instance containing the event data.</param>
        private void ImageEditElement_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateEditModeAsync();
            SystemParameters.StaticPropertyChanged += SystemParameters_StaticPropertyChanged;
            TurnHighContrastOff();
        }


        /// <summary>
        /// Stops listening for high contrast changes.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="RoutedEventArgs"/> instance containing the event data.</param>
        private void ImageEditElement_Unloaded(object sender, RoutedEventArgs e)
        {
            SystemParameters.StaticPropertyChanged -= SystemParameters_StaticPropertyChanged;
        }


        /// <summary>
        /// Turns high contrast off again after WPF turns it on for the mask canvas.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="PropertyChangedEventArgs"/> instance containing the event data.</param>
        private void SystemParameters_StaticPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast))
                Dispatcher.InvokeAsync(TurnHighContrastOff, DispatcherPriority.Background);
        }


        /// <summary>
        /// Stops WPF drawing the mask strokes in the system text colour under high contrast.
        /// </summary>
        private void TurnHighContrastOff()
        {
            var inkPresenter = typeof(InkCanvas).GetProperty("InkPresenter", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(MaskCanvas);
            var callbackType = typeof(InkPresenter).GetNestedType("InkPresenterHighContrastCallback", BindingFlags.NonPublic);
            var callbackConstructor = callbackType?.GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, [typeof(InkPresenter)]);
            var turnOffMethod = callbackType?.GetMethod("TurnHighContrastOff", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (inkPresenter is null || callbackConstructor is null || turnOffMethod is null)
                return;

            turnOffMethod.Invoke(callbackConstructor.Invoke([inkPresenter]), null);
        }


        /// <summary>
        /// Takes keyboard focus on a click rather than on hover, so other inputs keep their focus.
        /// </summary>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            if (!IsKeyboardFocusWithin)
                Keyboard.Focus(this);

            base.OnPreviewMouseDown(e);
        }


        /// <summary>
        /// Handles the MouseLeftButtonDown event of the MaskCanvas control, a click re-crops a mismatched source.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="System.Windows.Input.MouseButtonEventArgs"/> instance containing the event data.</param>
        private async void MaskCanvas_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (IsCropRequired && CanCropSource())
            {
                e.Handled = true;
                await CropSourceAsync();
                return;
            }

            if (_selectedEditMode == ImageEditMode.Select)
            {
                MaskCanvas.CaptureMouse();
                CreateSelection(e.GetPosition(this));
            }
            else if (_selectedEditMode == ImageEditMode.Segment)
            {
                MaskCanvas.CaptureMouse();
                CreateSegmentBox(e.GetPosition(this));
            }
        }


        /// <summary>
        /// Handles the MouseLeftButtonUp event of the MaskCanvas control, a selection joins the mask.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="System.Windows.Input.MouseButtonEventArgs"/> instance containing the event data.</param>
        private async void MaskCanvas_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (MaskCanvas.IsMouseCaptured)
                MaskCanvas.ReleaseMouseCapture();

            if (_selectedEditMode == ImageEditMode.Segment)
            {
                await SegmentAsync(e.GetPosition(this));
            }
            else if (_selectedEditMode == ImageEditMode.Select && IsMaskEnabled && _selectionRectangle != null)
            {
                var selection = new Rect(Canvas.GetLeft(_selectionRectangle), Canvas.GetTop(_selectionRectangle), _selectionRectangle.Width, _selectionRectangle.Height);
                ClearSelection();
                if (selection.Width >= 1 && selection.Height >= 1)
                    ApplyMask(DrawMaskLayer(x => x.DrawRectangle(Brushes.White, null, selection)), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            }

            NotifyPropertyChanged(nameof(IsMaskModified));
            NotifyPropertyChanged(nameof(IsResizeModified));
            NotifyPropertyChanged(nameof(IsSelectionModified));
        }


        /// <summary>
        /// Handles the StrokeCollected event of the MaskCanvas control, the stroke is drawn into the mask.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="InkCanvasStrokeCollectedEventArgs"/> instance containing the event data.</param>
        private void MaskCanvas_StrokeCollected(object sender, InkCanvasStrokeCollectedEventArgs e)
        {
            MaskCanvas.Strokes.Remove(e.Stroke);
            var attributes = e.Stroke.DrawingAttributes.Clone();
            attributes.Color = Colors.White;
            attributes.IsHighlighter = false;
            var isSubtract = (_selectedEditMode == ImageEditMode.Erase) != Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            ApplyMask(DrawMaskLayer(x => e.Stroke.Draw(x, attributes)), isSubtract);
        }


        /// <summary>
        /// Handles the StrokeErased event of the MaskCanvas control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="RoutedEventArgs"/> instance containing the event data.</param>
        private void MaskCanvas_StrokeErased(object sender, RoutedEventArgs e)
        {
            NotifyPropertyChanged(nameof(IsMaskModified));
        }


        /// <summary>
        /// Handles the PreviewMouseMove event of the MaskCanvas control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        private void MaskCanvas_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Released)
                return;

            if (_selectedEditMode == ImageEditMode.Select)
            {
                if (_selectionRectangle == null)
                    return;

                UpdateSelection(e.GetPosition(this));
            }
            else if (_selectedEditMode == ImageEditMode.Segment)
            {
                UpdateSegmentBox(e.GetPosition(this));
            }
        }


        /// <summary>
        /// Handles the OnMouseWheel event of the MaskCanvas control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseWheelEventArgs"/> instance containing the event data.</param>
        private void MaskCanvas_OnMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_selectedEditMode == ImageEditMode.Select)
            {
                SelectionSize = e.Delta > 0
                    ? Math.Min(100, _selectionSize + 1)
                    : Math.Max(1, _selectionSize - 1);

            }
            else if (_selectedEditMode == ImageEditMode.Draw || _selectedEditMode == ImageEditMode.Erase)
            {
                MaskDrawSize = e.Delta > 0
                    ? Math.Min(100, MaskDrawSize + 1)
                    : Math.Max(1, MaskDrawSize - 1);
            }
        }


        /// <summary>
        /// On Drop, with the mask enabled the right half takes a mask, which is used as it is.
        /// </summary>
        /// <param name="e">The <see cref="T:System.Windows.DragEventArgs" /> that contains the event data.</param>
        protected override async void OnDrop(DragEventArgs e)
        {
            try
            {
                Progress?.Indeterminate();
                if (IsMaskEnabled && e.GetPosition(this).X >= ActualWidth / 2.0)
                {
                    if (IsLoadMaskEnabled)
                        SourceMask = GetDropMask(e) ?? SourceMask;

                    return;
                }

                if (!IsLoadEnabled)
                    return;

                var image = await GetDropImage(e);
                if (image != null)
                    Source = image;
            }
            finally
            {
                Progress?.Clear();
            }
        }


        /// <summary>
        /// Gets a dropped mask without cropping it, <c>null</c> when the drop is not an image.
        /// </summary>
        /// <param name="e">The <see cref="DragEventArgs"/> instance containing the event data.</param>
        private static ImageInput GetDropMask(DragEventArgs e)
        {
            try
            {
                if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } fileNames)
                    return new ImageInput(fileNames[0]);

                return e.Data.GetData(typeof(BitmapSource)) is BitmapSource bitmap ? new ImageInput(bitmap) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }


        /// <summary>
        /// A mask change, the mask before and after it.
        /// </summary>
        private sealed record MaskEdit(WriteableBitmap Before, WriteableBitmap After);
    }


    /// <summary>
    /// A click or box on the image to create an object mask for, in image pixels.
    /// </summary>
    public sealed record SegmentRequest
    {
        public ImageInput Image { get; init; }
        public int X { get; init; }
        public int Y { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public bool IsSubtract { get; init; }
    }

    public enum ImageEditMode
    {
        [Display(Name = "ImageEditMode0", ResourceType = typeof(Enums))]
        None = 0,

        [Display(Name = "ImageEditMode1", ResourceType = typeof(Enums))]
        Draw = 1,

        [Display(Name = "ImageEditMode2", ResourceType = typeof(Enums))]
        Erase = 2,

        [Display(Name = "ImageEditMode3", ResourceType = typeof(Enums))]
        Resize = 3,

        [Display(Name = "ImageEditMode4", ResourceType = typeof(Enums))]
        Select = 4,

        [Display(Name = "ImageEditMode5", ResourceType = typeof(Enums))]
        Segment = 5
    }
}
