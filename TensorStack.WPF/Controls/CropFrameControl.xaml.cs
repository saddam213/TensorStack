// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// A crop frame over a picture: an area of a fixed shape that is dragged to move, and resized with its corners or the mouse wheel.
    /// The control is laid over the picture at the size it is shown, the area is in pixels of the picture.
    /// </summary>
    public partial class CropFrameControl : BaseControl
    {
        private const double ZoomStep = 1.05;
        private CropDragMode _dragMode;
        private Point _dragStart;
        private Rect _dragArea;
        private bool _isDragging;

        /// <summary>
        /// Initializes a new instance of the <see cref="CropFrameControl"/> class.
        /// </summary>
        public CropFrameControl()
        {
            InitializeComponent();
            SetResourceReference(StrokeProperty, "CropFrameBrush");
            SizeChanged += (s, e) => UpdateFrame();
        }

        public static readonly DependencyProperty SourceWidthProperty = DependencyProperty.Register(nameof(SourceWidth), typeof(double), typeof(CropFrameControl), new FrameworkPropertyMetadata(0d, OnSourceChanged));
        public static readonly DependencyProperty SourceHeightProperty = DependencyProperty.Register(nameof(SourceHeight), typeof(double), typeof(CropFrameControl), new FrameworkPropertyMetadata(0d, OnSourceChanged));
        public static readonly DependencyProperty AspectRatioProperty = DependencyProperty.Register(nameof(AspectRatio), typeof(double), typeof(CropFrameControl), new FrameworkPropertyMetadata(0d, OnSourceChanged));
        public static readonly DependencyProperty MinimumSizeProperty = DependencyProperty.Register(nameof(MinimumSize), typeof(double), typeof(CropFrameControl), new FrameworkPropertyMetadata(16d));
        public static readonly DependencyProperty AreaProperty = DependencyProperty.Register(nameof(Area), typeof(Rect), typeof(CropFrameControl), new FrameworkPropertyMetadata(Rect.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnAreaChanged, CoerceArea));
        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(CropFrameControl), new FrameworkPropertyMetadata(Brushes.DodgerBlue));
        public static readonly DependencyProperty MaskBrushProperty = DependencyProperty.Register(nameof(MaskBrush), typeof(Brush), typeof(CropFrameControl), new FrameworkPropertyMetadata(CreateMaskBrush()));

        /// <summary>
        /// Gets or sets the width of the picture in pixels.
        /// </summary>
        public double SourceWidth
        {
            get { return (double)GetValue(SourceWidthProperty); }
            set { SetValue(SourceWidthProperty, value); }
        }

        /// <summary>
        /// Gets or sets the height of the picture in pixels.
        /// </summary>
        public double SourceHeight
        {
            get { return (double)GetValue(SourceHeightProperty); }
            set { SetValue(SourceHeightProperty, value); }
        }

        /// <summary>
        /// Gets or sets the shape of the area, its width divided by its height, zero for the shape of the picture.
        /// </summary>
        public double AspectRatio
        {
            get { return (double)GetValue(AspectRatioProperty); }
            set { SetValue(AspectRatioProperty, value); }
        }

        /// <summary>
        /// Gets or sets the smallest side of the area in pixels of the picture.
        /// </summary>
        public double MinimumSize
        {
            get { return (double)GetValue(MinimumSizeProperty); }
            set { SetValue(MinimumSizeProperty, value); }
        }

        /// <summary>
        /// Gets or sets the area in pixels of the picture, it is kept inside the picture and in shape.
        /// An empty area is the largest area in the center of the picture.
        /// </summary>
        public Rect Area
        {
            get { return (Rect)GetValue(AreaProperty); }
            set { SetValue(AreaProperty, value); }
        }

        public Brush Stroke
        {
            get { return (Brush)GetValue(StrokeProperty); }
            set { SetValue(StrokeProperty, value); }
        }

        /// <summary>
        /// Gets or sets the brush the picture outside the area is covered with.
        /// </summary>
        public Brush MaskBrush
        {
            get { return (Brush)GetValue(MaskBrushProperty); }
            set { SetValue(MaskBrushProperty, value); }
        }

        public bool IsDragging
        {
            get { return _isDragging; }
            private set { SetProperty(ref _isDragging, value); }
        }

        private bool HasSource => SourceWidth > 0 && SourceHeight > 0;


        /// <summary>
        /// Resets the area to the largest area in the center of the picture.
        /// </summary>
        public void Reset()
        {
            SetArea(GetDefaultArea());
        }


        /// <summary>
        /// Sets the area, kept inside the picture and in shape before it is set.
        /// An area that is only kept there as it is set is shown right but is not the area a binding is given.
        /// </summary>
        /// <param name="area">The area.</param>
        private void SetArea(Rect area)
        {
            SetCurrentValue(AreaProperty, HasSource ? GetArea(area) : area);
        }


        /// <summary>
        /// Called when the picture or the shape of the area changes, the area is reset and there is none without a picture.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="DependencyPropertyChangedEventArgs"/> instance containing the event data.</param>
        private static void OnSourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is CropFrameControl control)
                control.Reset();
        }


        /// <summary>
        /// Called when the area changes.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="DependencyPropertyChangedEventArgs"/> instance containing the event data.</param>
        private static void OnAreaChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is CropFrameControl control)
                control.UpdateFrame();
        }


        /// <summary>
        /// Keeps the area inside the picture and in shape.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="value">The area.</param>
        private static object CoerceArea(DependencyObject sender, object value)
        {
            if (sender is CropFrameControl control && control.HasSource)
                return control.GetArea((Rect)value);

            return value;
        }


        /// <summary>
        /// Gets the shape of the area, its width divided by its height.
        /// </summary>
        private double GetAspectRatio()
        {
            var aspectRatio = AspectRatio;
            return aspectRatio > 0 && !double.IsInfinity(aspectRatio) ? aspectRatio : SourceWidth / SourceHeight;
        }


        /// <summary>
        /// Gets the width of the largest area that fits a width and height.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <param name="height">The height.</param>
        private double GetMaximumWidth(double width, double height)
        {
            return Math.Min(width, height * GetAspectRatio());
        }


        /// <summary>
        /// Gets the width of the smallest area.
        /// </summary>
        private double GetMinimumWidth()
        {
            var aspectRatio = GetAspectRatio();
            var minimumWidth = Math.Max(MinimumSize, MinimumSize * aspectRatio);
            return Math.Min(minimumWidth, GetMaximumWidth(SourceWidth, SourceHeight));
        }


        /// <summary>
        /// Gets the largest area in the center of the picture.
        /// </summary>
        private Rect GetDefaultArea()
        {
            if (!HasSource)
                return Rect.Empty;

            var width = GetMaximumWidth(SourceWidth, SourceHeight);
            var height = Math.Min(width / GetAspectRatio(), SourceHeight);
            return new Rect((SourceWidth - width) / 2, (SourceHeight - height) / 2, width, height);
        }


        /// <summary>
        /// Gets an area inside the picture and in shape, an area that is resized keeps its center.
        /// </summary>
        /// <param name="area">The area.</param>
        private Rect GetArea(Rect area)
        {
            if (area.IsEmpty || area.Width <= 0 || area.Height <= 0 || double.IsNaN(area.Width) || double.IsNaN(area.X) || double.IsNaN(area.Y))
                return GetDefaultArea();

            // The height of a shape can come out a hair more than the picture, it is kept to the picture so there is never less than no room to place the area in
            var width = Math.Clamp(area.Width, GetMinimumWidth(), GetMaximumWidth(SourceWidth, SourceHeight));
            var height = Math.Min(width / GetAspectRatio(), SourceHeight);
            var x = Math.Clamp(area.X + (area.Width - width) / 2, 0, Math.Max(0, SourceWidth - width));
            var y = Math.Clamp(area.Y + (area.Height - height) / 2, 0, Math.Max(0, SourceHeight - height));
            return new Rect(x, y, width, height);
        }


        /// <summary>
        /// Moves the frame and the mask to the area.
        /// </summary>
        private void UpdateFrame()
        {
            var area = Area;
            if (!HasSource || area.IsEmpty || ActualWidth <= 0 || ActualHeight <= 0)
            {
                FrameGrid.Visibility = Visibility.Collapsed;
                MaskPath.Data = null;
                return;
            }

            // Frame
            var scaleX = ActualWidth / SourceWidth;
            var scaleY = ActualHeight / SourceHeight;
            var frame = new Rect(area.X * scaleX, area.Y * scaleY, area.Width * scaleX, area.Height * scaleY);
            Canvas.SetLeft(FrameGrid, frame.X);
            Canvas.SetTop(FrameGrid, frame.Y);
            FrameGrid.Width = frame.Width;
            FrameGrid.Height = frame.Height;
            FrameGrid.Visibility = Visibility.Visible;

            // Mask
            var mask = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)), new RectangleGeometry(frame));
            mask.Freeze();
            MaskPath.Data = mask;
        }


        /// <summary>
        /// Starts moving or resizing the frame.
        /// </summary>
        /// <param name="dragMode">The drag mode.</param>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        private void StartDrag(CropDragMode dragMode, MouseButtonEventArgs e)
        {
            if (!HasSource)
                return;

            StartDrag(dragMode, e.GetPosition(this));
            CaptureMouse();
            e.Handled = true;
        }


        /// <summary>
        /// Starts moving or resizing the frame from a position.
        /// </summary>
        /// <param name="dragMode">The drag mode.</param>
        /// <param name="position">The position.</param>
        private void StartDrag(CropDragMode dragMode, Point position)
        {
            _dragMode = dragMode;
            _dragStart = position;
            _dragArea = Area;
            IsDragging = true;
        }


        /// <summary>
        /// Moves or resizes the frame to a position.
        /// </summary>
        /// <param name="position">The position.</param>
        private void Drag(Point position)
        {
            if (_dragMode == CropDragMode.None || !HasSource || ActualWidth <= 0 || ActualHeight <= 0)
                return;

            var deltaX = (position.X - _dragStart.X) * SourceWidth / ActualWidth;
            var deltaY = (position.Y - _dragStart.Y) * SourceHeight / ActualHeight;
            if (_dragMode == CropDragMode.Move)
            {
                var x = Math.Clamp(_dragArea.X + deltaX, 0, Math.Max(0, SourceWidth - _dragArea.Width));
                var y = Math.Clamp(_dragArea.Y + deltaY, 0, Math.Max(0, SourceHeight - _dragArea.Height));
                SetArea(new Rect(x, y, _dragArea.Width, _dragArea.Height));
                return;
            }
            SetArea(GetResizeArea(deltaX, deltaY));
        }


        /// <summary>
        /// Resizes the frame around its center.
        /// </summary>
        /// <param name="isLarger">if set to <c>true</c> the frame is made larger, smaller otherwise.</param>
        private void Zoom(bool isLarger)
        {
            if (!HasSource || _dragMode != CropDragMode.None)
                return;

            var area = Area;
            var width = area.Width * (isLarger ? ZoomStep : 1 / ZoomStep);
            var height = width / GetAspectRatio();
            SetArea(new Rect(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        }


        /// <summary>
        /// Stops moving or resizing the frame.
        /// </summary>
        private void StopDrag()
        {
            if (_dragMode == CropDragMode.None)
                return;

            _dragMode = CropDragMode.None;
            IsDragging = false;
            ReleaseMouseCapture();
        }


        /// <summary>
        /// Gets the area of the frame resized by a corner, the corner across from it stays where it is.
        /// </summary>
        /// <param name="deltaX">The pixels of the picture the corner has moved across.</param>
        /// <param name="deltaY">The pixels of the picture the corner has moved down.</param>
        private Rect GetResizeArea(double deltaX, double deltaY)
        {
            var isLeft = _dragMode == CropDragMode.TopLeft || _dragMode == CropDragMode.BottomLeft;
            var isTop = _dragMode == CropDragMode.TopLeft || _dragMode == CropDragMode.TopRight;
            var aspectRatio = GetAspectRatio();

            // The corner that stays, and the space from it to the edges of the picture
            var anchorX = isLeft ? _dragArea.Right : _dragArea.Left;
            var anchorY = isTop ? _dragArea.Bottom : _dragArea.Top;
            var spaceX = isLeft ? anchorX : SourceWidth - anchorX;
            var spaceY = isTop ? anchorY : SourceHeight - anchorY;

            // Size, the frame follows the mouse on the side it has moved furthest
            var widthAcross = _dragArea.Width + (isLeft ? -deltaX : deltaX);
            var widthDown = (_dragArea.Height + (isTop ? -deltaY : deltaY)) * aspectRatio;
            var width = Math.Abs(widthAcross - _dragArea.Width) >= Math.Abs(widthDown - _dragArea.Width) ? widthAcross : widthDown;
            var maximumWidth = GetMaximumWidth(spaceX, spaceY);
            width = Math.Clamp(width, Math.Min(GetMinimumWidth(), maximumWidth), maximumWidth);
            var height = width / aspectRatio;
            return new Rect(isLeft ? anchorX - width : anchorX, isTop ? anchorY - height : anchorY, width, height);
        }


        /// <summary>
        /// Handles the MouseLeftButtonDown event of the frame, the frame is moved.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        private void Frame_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            StartDrag(CropDragMode.Move, e);
        }


        /// <summary>
        /// Handles the MouseLeftButtonDown event of a corner, the frame is resized.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        private void Corner_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement corner && Enum.TryParse<CropDragMode>(corner.Tag as string, out var dragMode))
                StartDrag(dragMode, e);
        }


        /// <summary>
        /// Moves or resizes the frame with the mouse.
        /// </summary>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragMode != CropDragMode.None)
                Drag(e.GetPosition(this));
        }


        /// <summary>
        /// Stops moving or resizing the frame.
        /// </summary>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            StopDrag();
        }


        /// <summary>
        /// Stops moving or resizing the frame when the mouse is taken by something else.
        /// </summary>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            StopDrag();
        }


        /// <summary>
        /// Resizes the frame around its center with the mouse wheel.
        /// </summary>
        /// <param name="e">The <see cref="MouseWheelEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            Zoom(e.Delta > 0);
            e.Handled = true;
        }


        /// <summary>
        /// Creates the brush the picture outside the area is covered with.
        /// </summary>
        private static Brush CreateMaskBrush()
        {
            var brush = new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0));
            brush.Freeze();
            return brush;
        }


        private enum CropDragMode
        {
            None = 0,
            Move = 1,
            TopLeft = 2,
            TopRight = 3,
            BottomLeft = 4,
            BottomRight = 5
        }
    }
}
