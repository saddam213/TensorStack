using System;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TensorStack.WPF.Image;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;
using TensorStack.WPF.Utils;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// Interaction logic for ImageElement.xaml
    /// </summary>
    public partial class ImageElement : ImageElementBase
    {
        private Point _dragStartPoint;
        private bool _isDraggingInProgress;

        public ImageElement()
        {
            LoadOverlayCommand = new AsyncRelayCommand(LoadOverlayAsync, CanLoadOverlay);
            SaveOverlayCommand = new AsyncRelayCommand(SaveOverlayAsync, CanSaveOverlay);
            CopyOverlayCommand = new AsyncRelayCommand(CopyOverlayAsync, CanCopyOverlay);
            SaveCanvasCommand = new AsyncRelayCommand(SaveCanvasAsync, CanSaveCanvas);
            CopyCanvasCommand = new AsyncRelayCommand(CopyCanvasAsync, CanCopyCanvas);
            InitializeComponent();
        }

        public static readonly DependencyProperty OverlaySourceProperty = DependencyProperty.Register(nameof(OverlaySource), typeof(ImageInput), typeof(ImageElement), new PropertyMetadata<ImageElement>((c) => c.OnValueChanged()));
        public static readonly DependencyProperty SplitterPositionProperty = DependencyProperty.Register(nameof(SplitterPosition), typeof(SplitterPosition), typeof(ImageElement), new PropertyMetadata<ImageElement>((c) => c.OnValueChanged()));
        public static readonly DependencyProperty SplitterVisibilityProperty = DependencyProperty.Register(nameof(SplitterVisibility), typeof(SplitterVisibility), typeof(ImageElement), new PropertyMetadata<ImageElement>((c) => c.OnValueChanged()));
        public static readonly DependencyProperty SplitterDirectionProperty = DependencyProperty.Register(nameof(SplitterDirection), typeof(SplitterDirection), typeof(ImageElement), new PropertyMetadata<ImageElement>((c) => c.OnValueChanged()));
        public static readonly DependencyProperty IsLoadOverlayEnabledProperty = DependencyProperty.Register(nameof(IsLoadOverlayEnabled), typeof(bool), typeof(ImageElement));
        public static readonly DependencyProperty IsSaveOverlayEnabledProperty = DependencyProperty.Register(nameof(IsSaveOverlayEnabled), typeof(bool), typeof(ImageElement));
        public static readonly DependencyProperty IsSaveCanvasEnabledProperty = DependencyProperty.Register(nameof(IsSaveCanvasEnabled), typeof(bool), typeof(ImageElement));
        public static readonly DependencyProperty PreviewProperty = DependencyProperty.Register(nameof(Preview), typeof(ImageInput), typeof(ImageElement));

        public ImageInput OverlaySource
        {
            get { return (ImageInput)GetValue(OverlaySourceProperty); }
            set { SetValue(OverlaySourceProperty, value); }
        }

        public SplitterPosition SplitterPosition
        {
            get { return (SplitterPosition)GetValue(SplitterPositionProperty); }
            set { SetValue(SplitterPositionProperty, value); }
        }

        public SplitterVisibility SplitterVisibility
        {
            get { return (SplitterVisibility)GetValue(SplitterVisibilityProperty); }
            set { SetValue(SplitterVisibilityProperty, value); }
        }

        public SplitterDirection SplitterDirection
        {
            get { return (SplitterDirection)GetValue(SplitterDirectionProperty); }
            set { SetValue(SplitterDirectionProperty, value); }
        }

        public bool IsLoadOverlayEnabled
        {
            get { return (bool)GetValue(IsLoadOverlayEnabledProperty); }
            set { SetValue(IsLoadOverlayEnabledProperty, value); }
        }

        public bool IsSaveOverlayEnabled
        {
            get { return (bool)GetValue(IsSaveOverlayEnabledProperty); }
            set { SetValue(IsSaveOverlayEnabledProperty, value); }
        }

        public bool IsSaveCanvasEnabled
        {
            get { return (bool)GetValue(IsSaveCanvasEnabledProperty); }
            set { SetValue(IsSaveCanvasEnabledProperty, value); }
        }

        public ImageInput Preview
        {
            get { return (ImageInput)GetValue(PreviewProperty); }
            set { SetValue(PreviewProperty, value); }
        }

        public AsyncRelayCommand LoadOverlayCommand { get; }
        public AsyncRelayCommand SaveOverlayCommand { get; }
        public AsyncRelayCommand SaveCanvasCommand { get; }
        public AsyncRelayCommand CopyOverlayCommand { get; }
        public AsyncRelayCommand CopyCanvasCommand { get; }
        public bool HasOverlayImage => OverlaySource != null;


        /// <summary>
        /// Called when DependencyProperty changeded.
        /// </summary>
        protected override async Task OnValueChanged()
        {
            await base.OnValueChanged();
            if (HasOverlayImage && HasSourceImage)
            {
                AutoHideSplitter();
                if (SplitterPosition == SplitterPosition.Source)
                {
                    GridSplitterColumn.Width = SplitterDirection == SplitterDirection.LeftToRight
                        ? new GridLength(0)
                        : new GridLength(GridSplitterContainer.ActualWidth + 45);
                }
                else if (SplitterPosition == SplitterPosition.Center)
                {
                    GridSplitterColumn.Width = new GridLength(0);
                    await Task.Delay(10);
                    GridSplitterColumn.Width = new GridLength(GridSplitterContainer.ActualWidth / 2);
                }
                else if (SplitterPosition == SplitterPosition.Overlay)
                {
                    GridSplitterColumn.Width = SplitterDirection == SplitterDirection.RightToLeft
                        ? new GridLength(0)
                        : new GridLength(GridSplitterContainer.ActualWidth + 45);
                }
            }
        }


        /// <summary>
        /// Clears thes control
        /// </summary>
        protected override Task ClearAsync()
        {
            Source = null;
            OverlaySource = null;
            GridSplitterContainer.Visibility = Visibility.Hidden;
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether this instance can clear.
        /// </summary>
        /// <returns><c>true</c> if this instance can clear; otherwise, <c>false</c>.</returns>
        protected override bool CanClear()
        {
            return (HasSourceImage || HasOverlayImage) && IsRemoveEnabled;
        }


        /// <summary>
        /// Load overlay
        /// </summary>
        private async Task LoadOverlayAsync()
        {
            var image = await LoadImageAsync();
            if (image != null)
                OverlaySource = image;
        }


        /// <summary>
        /// Determines whether this instance can load overlay.
        /// </summary>
        /// <returns><c>true</c> if this instance can load overlay; otherwise, <c>false</c>.</returns>
        private bool CanLoadOverlay()
        {
            return IsLoadOverlayEnabled && IsInputEnabled;
        }


        /// <summary>
        /// Save the overlay
        /// </summary>
        private async Task SaveOverlayAsync()
        {
            var saveFilename = await DialogService.SaveFileAsync(Default.SaveOverlay, Default.Overlay, filter: $"{string.Format(Default.FilesFormat, "PNG")} (*.png)|*.png", defualtExt: "png");
            if (!string.IsNullOrEmpty(saveFilename))
            {
                await OverlaySource.SaveAsync(saveFilename);
            }
        }


        /// <summary>
        /// Determines whether this instance can save overlay.
        /// </summary>
        /// <returns><c>true</c> if this instance can save overlay; otherwise, <c>false</c>.</returns>
        private bool CanSaveOverlay()
        {
            return HasOverlayImage;
        }


        /// <summary>
        /// Save the canvas
        /// </summary>
        private async Task SaveCanvasAsync()
        {
            var saveFilename = await DialogService.SaveFileAsync(Default.SaveCanvas, Default.Canvas, filter: $"{string.Format(Default.FilesFormat, "PNG")} (*.png)|*.png", defualtExt: "png");
            if (!string.IsNullOrEmpty(saveFilename))
            {
                var canvasSource = CreateCanvasSource();
                using (var imageInput = new ImageInput(canvasSource))
                {
                    await imageInput.SaveAsync(saveFilename);
                }
            }
        }


        /// <summary>
        /// Determines whether this instance can save canvas.
        /// </summary>
        /// <returns><c>true</c> if this instance can save canvas; otherwise, <c>false</c>.</returns>
        private bool CanSaveCanvas()
        {
            return HasSourceImage && HasOverlayImage;
        }


        /// <summary>
        /// Copies the overlay.
        /// </summary>
        private Task CopyOverlayAsync()
        {
            Clipboard.SetImage(OverlaySource.Image);
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether this instance can copy overlay.
        /// </summary>
        /// <returns><c>true</c> if this instance can copy overlay; otherwise, <c>false</c>.</returns>
        private bool CanCopyOverlay()
        {
            return HasOverlayImage;
        }


        /// <summary>
        /// Copies the canvas.
        /// </summary>
        private Task CopyCanvasAsync()
        {
            var canvasSource = CreateCanvasSource();
            Clipboard.SetImage(canvasSource);
            return Task.CompletedTask;
        }


        /// <summary>
        /// Determines whether this instance can copy canvas.
        /// </summary>
        /// <returns><c>true</c> if this instance can copy canvas; otherwise, <c>false</c>.</returns>
        private bool CanCopyCanvas()
        {
            return HasSourceImage && HasOverlayImage;
        }


        /// <summary>
        /// Auto hide splitter.
        /// </summary>
        private async void AutoHideSplitter()
        {
            GridSplitterContainer.Visibility = Visibility.Visible;
            if (SplitterVisibility == SplitterVisibility.Auto)
            {
                await Task.Delay(3000);
            }

            if (!IsMouseOver || SplitterVisibility == SplitterVisibility.Manual)
            {
                GridSplitterContainer.Visibility = Visibility.Hidden;
            }
        }


        /// <summary>
        /// Creates the canvas BitmapSource.
        /// </summary>
        /// <returns>BitmapSource.</returns>
        private BitmapSource CreateCanvasSource()
        {
            var visual = new DrawingVisual();
            var renderBitmap = new RenderTargetBitmap(Source.Width, Source.Height, 96, 96, PixelFormats.Bgra32);
            using (var drawingContext = visual.RenderOpen())
            {
                drawingContext.DrawRectangle(new VisualBrush(SourceContainer), null, new Rect(new Point(0, 0), new Point(Source.Width, Source.Height)));
            }
            renderBitmap.Render(visual);
            return renderBitmap;
        }


        /// <summary>
        /// GridSplitter SizeChanged event, Update Overlay Clip
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="SizeChangedEventArgs"/> instance containing the event data.</param>
        private void GridSplitter_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            ImageOverlayControl.Clip = SplitterDirection == SplitterDirection.LeftToRight
                ? new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height))
                : new RectangleGeometry(new Rect(e.NewSize.Width, 0, ImageOverlayControl.ActualWidth, ImageOverlayControl.ActualHeight));
        }


        /// <summary>
        /// MouseEnter
        /// </summary>
        /// <param name="e">The <see cref="T:System.Windows.Input.MouseEventArgs" /> that contains the event data.</param>
        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            if (HasOverlayImage && SplitterVisibility != SplitterVisibility.Manual)
                GridSplitterContainer.Visibility = Visibility.Visible;

            if (!IsKeyboardFocusWithin)
                Focus();
        }


        /// <summary>
        /// MouseLeave
        /// </summary>
        /// <param name="e">The <see cref="T:System.Windows.Input.MouseEventArgs" /> that contains the event data.</param>
        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (HasOverlayImage && SplitterVisibility != SplitterVisibility.Manual)
                GridSplitterContainer.Visibility = Visibility.Hidden;
        }


        /// <summary>
        /// MouseLeftButtonDown
        /// </summary>
        /// <param name="e">The <see cref="T:System.Windows.Input.MouseButtonEventArgs" /> that contains the event data. The event data reports that the left mouse button was pressed.</param>
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            _dragStartPoint = e.GetPosition(this);
            _isDraggingInProgress = false;
        }


        /// <summary>
        /// Invoked when an unhandled <see cref="E:System.Windows.Input.Mouse.MouseMove" /> attached event reaches an element in its route that is derived from this class. Implement this method to add class handling for this event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.Windows.Input.MouseEventArgs" /> that contains the event data.</param>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.LeftButton == MouseButtonState.Pressed && !_isDraggingInProgress)
            {
                if (e.OriginalSource is not System.Windows.Controls.Image image)
                    return;

                var currentPosition = e.GetPosition(this);
                var diffPosition = _dragStartPoint - currentPosition;
                if (Math.Abs(diffPosition.X) > Common.DragDistance || Math.Abs(diffPosition.Y) > Common.DragDistance)
                {
                    if (image.Source is BitmapSource bitmapSource)
                    {
                        _isDraggingInProgress = true;
                        DragDropHelper.DoDragDropObject(this, bitmapSource, DragDropType.Image, ImageControl, 4);
                        _isDraggingInProgress = false;
                    }
                }
            }
        }


        /// <summary>
        /// Handles the MouseLeftButtonUp event of the MainContent control, a click crops the source again when it no longer matches the crop size.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        private async void MainContent_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!IsCropRequired || !CanCropSource())
                return;

            e.Handled = true;
            await CropSourceAsync();
        }


        /// <summary>
        /// Handles the PreviewMouseDown event of the SplitterControl control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        private void SplitterControl_PreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            SplitterControl.CaptureMouse();
        }


        /// <summary>
        /// Handles the PreviewMouseUp event of the SplitterControl control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        private void SplitterControl_PreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            SplitterControl.ReleaseMouseCapture();
        }


        /// <summary>
        /// Load image as an image from file
        /// </summary>
        /// <param name="initialFilename">The initial filename.</param>
        /// <param name="initialImage">The initial image.</param>
        protected override Task<ImageInput> LoadImageAsync(string initialFilename = null, BitmapSource initialImage = null)
        {
            var newImage = base.LoadImageAsync(initialFilename, initialImage);
            if (newImage != null)
                OverlaySource = default;
            return newImage;
        }
    }

    public enum SplitterPosition
    {
        [Display(Name = "SplitterPosition0", ResourceType = typeof(Enums))]
        Source,

        [Display(Name = "SplitterPosition1", ResourceType = typeof(Enums))]
        Center,

        [Display(Name = "SplitterPosition2", ResourceType = typeof(Enums))]
        Overlay
    }

    public enum SplitterDirection
    {
        [Display(Name = "SplitterDirection0", ResourceType = typeof(Enums))]
        LeftToRight,

        [Display(Name = "SplitterDirection1", ResourceType = typeof(Enums))]
        RightToLeft
    }

    public enum SplitterVisibility
    {
        [Display(Name = "SplitterVisibility0", ResourceType = typeof(Enums))]
        Auto,

        [Display(Name = "SplitterVisibility1", ResourceType = typeof(Enums))]
        Mouse,

        [Display(Name = "SplitterVisibility2", ResourceType = typeof(Enums))]
        Manual
    }
}
