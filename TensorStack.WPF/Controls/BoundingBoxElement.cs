// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// A canvas of labelled boxes: a box is drawn by dragging over the empty canvas, dragged to move it and resized with the handles of the selected box.
    /// The boxes are fractions of the canvas, the element keeps the shape of the canvas and is laid out as large as it fits.
    /// </summary>
    public sealed class BoundingBoxElement : FrameworkElement
    {
        private const double HandleSize = 8;
        private const double HandleHitSize = 14;
        private const double LabelFontSize = 11;
        private readonly List<BoundingBox> _items = new List<BoundingBox>();
        private BoxDragMode _dragMode;
        private Point _dragStart;
        private Rect _dragBounds;
        private Rect _drawBounds = Rect.Empty;

        /// <summary>
        /// Initializes the <see cref="BoundingBoxElement"/> class.
        /// </summary>
        static BoundingBoxElement()
        {
            FocusableProperty.OverrideMetadata(typeof(BoundingBoxElement), new FrameworkPropertyMetadata(true));
            FocusVisualStyleProperty.OverrideMetadata(typeof(BoundingBoxElement), new FrameworkPropertyMetadata(null));
            ClipToBoundsProperty.OverrideMetadata(typeof(BoundingBoxElement), new FrameworkPropertyMetadata(true));
        }

        public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(nameof(ItemsSource), typeof(IEnumerable), typeof(BoundingBoxElement), new FrameworkPropertyMetadata(null, OnItemsSourceChanged));
        public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(nameof(SelectedItem), typeof(object), typeof(BoundingBoxElement), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
        public static readonly DependencyProperty AspectRatioProperty = DependencyProperty.Register(nameof(AspectRatio), typeof(double), typeof(BoundingBoxElement), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange));
        public static readonly DependencyProperty MinimumSizeProperty = DependencyProperty.Register(nameof(MinimumSize), typeof(double), typeof(BoundingBoxElement), new FrameworkPropertyMetadata(0.02d));
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(BoundingBoxElement), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(BoundingBoxElement), new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty GridBrushProperty = DependencyProperty.Register(nameof(GridBrush), typeof(Brush), typeof(BoundingBoxElement), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty LabelBrushProperty = DependencyProperty.Register(nameof(LabelBrush), typeof(Brush), typeof(BoundingBoxElement), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>
        /// Occurs when a box has been drawn on the empty canvas, the box is added by the handler.
        /// </summary>
        public event EventHandler<BoundingBoxEventArgs> BoxDrawn;

        /// <summary>
        /// Gets or sets the boxes, a box that is deleted with the keyboard is removed from a list.
        /// </summary>
        public IEnumerable ItemsSource
        {
            get { return (IEnumerable)GetValue(ItemsSourceProperty); }
            set { SetValue(ItemsSourceProperty, value); }
        }

        /// <summary>
        /// Gets or sets the selected box, an object so it binds both ways to a property of a type that derives from <see cref="BoundingBox"/>.
        /// </summary>
        public object SelectedItem
        {
            get { return GetValue(SelectedItemProperty); }
            set { SetValue(SelectedItemProperty, value); }
        }

        private BoundingBox SelectedBox => SelectedItem as BoundingBox;

        /// <summary>
        /// Gets or sets the shape of the canvas, its width divided by its height, zero to fill the space it is given.
        /// </summary>
        public double AspectRatio
        {
            get { return (double)GetValue(AspectRatioProperty); }
            set { SetValue(AspectRatioProperty, value); }
        }

        /// <summary>
        /// Gets or sets the smallest side of a box as a fraction of the canvas.
        /// </summary>
        public double MinimumSize
        {
            get { return (double)GetValue(MinimumSizeProperty); }
            set { SetValue(MinimumSizeProperty, value); }
        }

        public Brush Fill
        {
            get { return (Brush)GetValue(FillProperty); }
            set { SetValue(FillProperty, value); }
        }

        /// <summary>
        /// Gets or sets the brush of the boxes that have no brush of their own.
        /// </summary>
        public Brush Stroke
        {
            get { return (Brush)GetValue(StrokeProperty); }
            set { SetValue(StrokeProperty, value); }
        }

        /// <summary>
        /// Gets or sets the brush of the lines that divide the canvas in thirds, null for none.
        /// </summary>
        public Brush GridBrush
        {
            get { return (Brush)GetValue(GridBrushProperty); }
            set { SetValue(GridBrushProperty, value); }
        }

        public Brush LabelBrush
        {
            get { return (Brush)GetValue(LabelBrushProperty); }
            set { SetValue(LabelBrushProperty, value); }
        }


        /// <summary>
        /// Gets the size of the canvas, the largest of its shape that fits.
        /// </summary>
        /// <param name="availableSize">The available size.</param>
        protected override Size MeasureOverride(Size availableSize)
        {
            return GetCanvasSize(availableSize);
        }


        /// <summary>
        /// Arranges the canvas, the largest of its shape that fits.
        /// </summary>
        /// <param name="finalSize">The final size.</param>
        protected override Size ArrangeOverride(Size finalSize)
        {
            return GetCanvasSize(finalSize);
        }


        /// <summary>
        /// Draws the canvas, the boxes with their labels, the handles of the selected box and the box that is being drawn.
        /// </summary>
        /// <param name="drawingContext">The drawing context.</param>
        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);

            var width = ActualWidth;
            var height = ActualHeight;
            if (width <= 0 || height <= 0)
                return;

            // Canvas, the whole element takes the mouse
            drawingContext.DrawRectangle(Fill ?? Brushes.Transparent, null, new Rect(0, 0, width, height));

            // Thirds
            var gridBrush = GridBrush;
            if (gridBrush != null)
            {
                var gridPen = new Pen(gridBrush, 1);
                for (var i = 1; i < 3; i++)
                {
                    drawingContext.DrawLine(gridPen, new Point(width * i / 3, 0), new Point(width * i / 3, height));
                    drawingContext.DrawLine(gridPen, new Point(0, height * i / 3), new Point(width, height * i / 3));
                }
            }

            // Boxes
            var selectedItem = SelectedBox;
            var typeface = new Typeface(System.Windows.Documents.TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (var item in _items)
            {
                var bounds = GetBounds(item);
                var brush = item.Brush ?? Stroke;
                var isSelected = ReferenceEquals(item, selectedItem);
                drawingContext.PushOpacity(isSelected ? 0.3 : 0.16);
                drawingContext.DrawRectangle(brush, null, bounds);
                drawingContext.Pop();
                drawingContext.DrawRectangle(null, new Pen(brush, isSelected ? 2.5 : 1.5), bounds);
                DrawLabel(drawingContext, item.Label, bounds, brush, typeface, pixelsPerDip);
            }

            // Handles
            if (selectedItem != null && _items.Contains(selectedItem))
            {
                var handlePen = new Pen(selectedItem.Brush ?? Stroke, 1.5);
                foreach (var handle in GetHandles(GetBounds(selectedItem)))
                    drawingContext.DrawRectangle(Brushes.White, handlePen, new Rect(handle.Position.X - HandleSize / 2, handle.Position.Y - HandleSize / 2, HandleSize, HandleSize));
            }

            // Box that is being drawn
            if (_dragMode == BoxDragMode.Draw && !_drawBounds.IsEmpty)
            {
                var drawPen = new Pen(Stroke, 1.5) { DashStyle = DashStyles.Dash };
                drawingContext.DrawRectangle(null, drawPen, new Rect(_drawBounds.X * width, _drawBounds.Y * height, _drawBounds.Width * width, _drawBounds.Height * height));
            }
        }


        /// <summary>
        /// Starts drawing a box, or moving or resizing the box under the mouse.
        /// </summary>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (ActualWidth <= 0 || ActualHeight <= 0)
                return;

            Focus();
            StartDrag(e.GetPosition(this), Keyboard.Modifiers.HasFlag(ModifierKeys.Control));
            CaptureMouse();
            e.Handled = true;
        }


        /// <summary>
        /// Draws, moves or resizes a box, the cursor shows what the mouse is over.
        /// </summary>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var position = e.GetPosition(this);
            if (_dragMode == BoxDragMode.None)
            {
                Cursor = Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? Cursors.Cross : GetCursor(GetDragMode(position, out _));
                return;
            }
            Drag(position);
        }


        /// <summary>
        /// Stops drawing, moving or resizing.
        /// </summary>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            StopDrag();
        }


        /// <summary>
        /// Stops drawing, moving or resizing when the mouse is taken by something else.
        /// </summary>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            StopDrag();
        }


        /// <summary>
        /// Deletes the selected box with Delete and moves it with the arrow keys, a large step with Shift.
        /// </summary>
        /// <param name="e">The <see cref="KeyEventArgs"/> instance containing the event data.</param>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var item = SelectedBox;
            if (item is null || _dragMode != BoxDragMode.None)
                return;

            var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 0.05 : 0.01;
            switch (e.Key)
            {
                case Key.Delete: RemoveItem(item); break;
                case Key.Left: MoveItem(item, -step, 0); break;
                case Key.Right: MoveItem(item, step, 0); break;
                case Key.Up: MoveItem(item, 0, -step); break;
                case Key.Down: MoveItem(item, 0, step); break;
                default: return;
            }
            e.Handled = true;
        }


        /// <summary>
        /// Called when the boxes change, the changes of the new boxes are followed.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="DependencyPropertyChangedEventArgs"/> instance containing the event data.</param>
        private static void OnItemsSourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
        {
            if (sender is not BoundingBoxElement element)
                return;

            if (e.OldValue is INotifyCollectionChanged oldCollection)
                oldCollection.CollectionChanged -= element.Items_CollectionChanged;
            if (e.NewValue is INotifyCollectionChanged newCollection)
                newCollection.CollectionChanged += element.Items_CollectionChanged;

            element.UpdateItems();
        }


        /// <summary>
        /// Handles the CollectionChanged event of the boxes.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="NotifyCollectionChangedEventArgs"/> instance containing the event data.</param>
        private void Items_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            UpdateItems();
        }


        /// <summary>
        /// Handles the PropertyChanged event of a box.
        /// </summary>
        /// <param name="sender">The sender.</param>
        /// <param name="e">The <see cref="PropertyChangedEventArgs"/> instance containing the event data.</param>
        private void Item_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            InvalidateVisual();
        }


        /// <summary>
        /// Reads the boxes again, a selected box that is no longer there is deselected.
        /// </summary>
        private void UpdateItems()
        {
            foreach (var item in _items)
                item.PropertyChanged -= Item_PropertyChanged;

            _items.Clear();
            if (ItemsSource != null)
                _items.AddRange(ItemsSource.OfType<BoundingBox>());

            foreach (var item in _items)
                item.PropertyChanged += Item_PropertyChanged;

            if (SelectedItem != null && !_items.Contains(SelectedBox))
                SetCurrentValue(SelectedItemProperty, null);

            InvalidateVisual();
        }


        /// <summary>
        /// Starts a drag from a point: a handle of the selected box resizes it, a box is selected and moved, the empty canvas draws a box.
        /// </summary>
        /// <param name="point">The point.</param>
        /// <param name="isDraw">Whether a box is drawn whatever is at the point, so a box can be drawn over another box.</param>
        private void StartDrag(Point point, bool isDraw = false)
        {
            BoundingBox item = null;
            var dragMode = isDraw ? BoxDragMode.Draw : GetDragMode(point, out item);
            SetCurrentValue(SelectedItemProperty, item);
            _dragMode = dragMode;
            _dragStart = GetPosition(point);
            _dragBounds = item is null ? new Rect(_dragStart, _dragStart) : item.GetBounds();
            _drawBounds = Rect.Empty;
        }


        /// <summary>
        /// Draws, moves or resizes a box to a point.
        /// </summary>
        /// <param name="point">The point.</param>
        private void Drag(Point point)
        {
            var position = GetPosition(point);
            if (_dragMode == BoxDragMode.Draw)
            {
                _drawBounds = new Rect(_dragStart, position);
                InvalidateVisual();
                return;
            }

            var item = SelectedBox;
            if (item is null || _dragMode == BoxDragMode.None)
                return;

            var deltaX = position.X - _dragStart.X;
            var deltaY = position.Y - _dragStart.Y;
            item.SetBounds(_dragMode == BoxDragMode.Move ? GetMoveBounds(deltaX, deltaY) : GetResizeBounds(deltaX, deltaY));
        }


        /// <summary>
        /// Stops the drag, a box that was drawn large enough is reported.
        /// </summary>
        private void StopDrag()
        {
            var dragMode = _dragMode;
            if (dragMode == BoxDragMode.None)
                return;

            var drawBounds = _drawBounds;
            _dragMode = BoxDragMode.None;
            _drawBounds = Rect.Empty;
            ReleaseMouseCapture();
            InvalidateVisual();

            var minimumSize = GetMinimumSize();
            if (dragMode == BoxDragMode.Draw && !drawBounds.IsEmpty && drawBounds.Width >= minimumSize && drawBounds.Height >= minimumSize)
                BoxDrawn?.Invoke(this, new BoundingBoxEventArgs(drawBounds));
        }


        /// <summary>
        /// Gets the bounds of the box that is moved, it is kept on the canvas.
        /// </summary>
        /// <param name="deltaX">The fraction of the canvas the mouse has moved across.</param>
        /// <param name="deltaY">The fraction of the canvas the mouse has moved down.</param>
        private Rect GetMoveBounds(double deltaX, double deltaY)
        {
            var x = Math.Clamp(_dragBounds.X + deltaX, 0, Math.Max(0, 1 - _dragBounds.Width));
            var y = Math.Clamp(_dragBounds.Y + deltaY, 0, Math.Max(0, 1 - _dragBounds.Height));
            return new Rect(x, y, _dragBounds.Width, _dragBounds.Height);
        }


        /// <summary>
        /// Gets the bounds of the box that is resized, the sides the handle does not hold stay where they are.
        /// </summary>
        /// <param name="deltaX">The fraction of the canvas the mouse has moved across.</param>
        /// <param name="deltaY">The fraction of the canvas the mouse has moved down.</param>
        private Rect GetResizeBounds(double deltaX, double deltaY)
        {
            var minimumSize = GetMinimumSize();
            var left = _dragBounds.Left;
            var top = _dragBounds.Top;
            var right = _dragBounds.Right;
            var bottom = _dragBounds.Bottom;
            if (_dragMode is BoxDragMode.Left or BoxDragMode.TopLeft or BoxDragMode.BottomLeft)
                left = Math.Clamp(left + deltaX, 0, Math.Max(0, right - minimumSize));
            if (_dragMode is BoxDragMode.Right or BoxDragMode.TopRight or BoxDragMode.BottomRight)
                right = Math.Clamp(right + deltaX, Math.Min(1, left + minimumSize), 1);
            if (_dragMode is BoxDragMode.Top or BoxDragMode.TopLeft or BoxDragMode.TopRight)
                top = Math.Clamp(top + deltaY, 0, Math.Max(0, bottom - minimumSize));
            if (_dragMode is BoxDragMode.Bottom or BoxDragMode.BottomLeft or BoxDragMode.BottomRight)
                bottom = Math.Clamp(bottom + deltaY, Math.Min(1, top + minimumSize), 1);

            return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
        }


        /// <summary>
        /// Moves a box with the keyboard, it is kept on the canvas.
        /// </summary>
        /// <param name="item">The box.</param>
        /// <param name="deltaX">The fraction of the canvas to move across.</param>
        /// <param name="deltaY">The fraction of the canvas to move down.</param>
        private void MoveItem(BoundingBox item, double deltaX, double deltaY)
        {
            _dragBounds = item.GetBounds();
            item.SetBounds(GetMoveBounds(deltaX, deltaY));
        }


        /// <summary>
        /// Removes a box from the boxes when they are a list that can be changed.
        /// </summary>
        /// <param name="item">The box.</param>
        private void RemoveItem(BoundingBox item)
        {
            if (ItemsSource is not IList list || list.IsReadOnly || list.IsFixedSize)
                return;

            list.Remove(item);
            SetCurrentValue(SelectedItemProperty, null);
            UpdateItems();
        }


        /// <summary>
        /// Gets what a mouse press at a point does and the box it does it to.
        /// </summary>
        /// <param name="point">The point.</param>
        /// <param name="item">The box, null when a box is drawn.</param>
        private BoxDragMode GetDragMode(Point point, out BoundingBox item)
        {
            // The handles of the selected box win over the boxes under them
            item = SelectedBox;
            if (item != null && _items.Contains(item))
            {
                foreach (var handle in GetHandles(GetBounds(item)))
                {
                    if (Math.Abs(point.X - handle.Position.X) <= HandleHitSize / 2 && Math.Abs(point.Y - handle.Position.Y) <= HandleHitSize / 2)
                        return handle.DragMode;
                }
            }

            item = GetItem(point);
            return item is null ? BoxDragMode.Draw : BoxDragMode.Move;
        }


        /// <summary>
        /// Gets the box at a point, the smallest when boxes overlap so a box inside another can be reached.
        /// </summary>
        /// <param name="point">The point.</param>
        private BoundingBox GetItem(Point point)
        {
            BoundingBox result = null;
            var resultArea = double.MaxValue;
            foreach (var item in _items)
            {
                var bounds = GetBounds(item);
                if (!bounds.Contains(point))
                    continue;

                var area = bounds.Width * bounds.Height;
                if (area <= resultArea)
                {
                    result = item;
                    resultArea = area;
                }
            }
            return result;
        }


        /// <summary>
        /// Gets the handles of a box, its corners and the middle of its sides.
        /// </summary>
        /// <param name="bounds">The bounds of the box on the element.</param>
        private static (Point Position, BoxDragMode DragMode)[] GetHandles(Rect bounds)
        {
            var centerX = bounds.Left + bounds.Width / 2;
            var centerY = bounds.Top + bounds.Height / 2;
            return
            [
                (bounds.TopLeft, BoxDragMode.TopLeft),
                (bounds.TopRight, BoxDragMode.TopRight),
                (bounds.BottomLeft, BoxDragMode.BottomLeft),
                (bounds.BottomRight, BoxDragMode.BottomRight),
                (new Point(centerX, bounds.Top), BoxDragMode.Top),
                (new Point(centerX, bounds.Bottom), BoxDragMode.Bottom),
                (new Point(bounds.Left, centerY), BoxDragMode.Left),
                (new Point(bounds.Right, centerY), BoxDragMode.Right)
            ];
        }


        /// <summary>
        /// Gets the cursor that shows what a mouse press does.
        /// </summary>
        /// <param name="dragMode">The drag mode.</param>
        private static Cursor GetCursor(BoxDragMode dragMode)
        {
            return dragMode switch
            {
                BoxDragMode.Move => Cursors.SizeAll,
                BoxDragMode.Left or BoxDragMode.Right => Cursors.SizeWE,
                BoxDragMode.Top or BoxDragMode.Bottom => Cursors.SizeNS,
                BoxDragMode.TopLeft or BoxDragMode.BottomRight => Cursors.SizeNWSE,
                BoxDragMode.TopRight or BoxDragMode.BottomLeft => Cursors.SizeNESW,
                _ => Cursors.Cross
            };
        }


        /// <summary>
        /// Draws the label of a box on a tag in its top left corner, shortened to the width of the box.
        /// </summary>
        /// <param name="drawingContext">The drawing context.</param>
        /// <param name="label">The label.</param>
        /// <param name="bounds">The bounds of the box on the element.</param>
        /// <param name="brush">The brush of the box.</param>
        /// <param name="typeface">The typeface.</param>
        /// <param name="pixelsPerDip">The pixels per device independent pixel.</param>
        private void DrawLabel(DrawingContext drawingContext, string label, Rect bounds, Brush brush, Typeface typeface, double pixelsPerDip)
        {
            if (string.IsNullOrEmpty(label) || bounds.Width < 24 || bounds.Height < 16)
                return;

            var text = new FormattedText(label, CultureInfo.CurrentUICulture, FlowDirection, typeface, LabelFontSize, LabelBrush, pixelsPerDip)
            {
                MaxLineCount = 1,
                MaxTextWidth = Math.Max(1, bounds.Width - 10),
                Trimming = TextTrimming.CharacterEllipsis
            };
            drawingContext.DrawRectangle(brush, null, new Rect(bounds.Left, bounds.Top, Math.Min(bounds.Width, text.Width + 10), Math.Min(bounds.Height, text.Height + 4)));
            drawingContext.DrawText(text, new Point(bounds.Left + 5, bounds.Top + 2));
        }


        /// <summary>
        /// Gets the bounds of a box on the element.
        /// </summary>
        /// <param name="item">The box.</param>
        private Rect GetBounds(BoundingBox item)
        {
            var bounds = item.GetBounds();
            return new Rect(bounds.X * ActualWidth, bounds.Y * ActualHeight, bounds.Width * ActualWidth, bounds.Height * ActualHeight);
        }


        /// <summary>
        /// Gets a point of the element as fractions of the canvas, a point outside the canvas is its nearest edge.
        /// </summary>
        /// <param name="point">The point.</param>
        private Point GetPosition(Point point)
        {
            var width = ActualWidth;
            var height = ActualHeight;
            if (width <= 0 || height <= 0)
                return new Point(0, 0);

            return new Point(Math.Clamp(point.X / width, 0, 1), Math.Clamp(point.Y / height, 0, 1));
        }


        /// <summary>
        /// Gets the smallest side of a box as a fraction of the canvas.
        /// </summary>
        private double GetMinimumSize()
        {
            var minimumSize = MinimumSize;
            return double.IsNaN(minimumSize) ? 0 : Math.Clamp(minimumSize, 0, 1);
        }


        /// <summary>
        /// Gets the largest canvas of its shape that fits a size, a canvas without a shape fills the size.
        /// </summary>
        /// <param name="size">The size.</param>
        private Size GetCanvasSize(Size size)
        {
            var width = double.IsInfinity(size.Width) ? 0 : size.Width;
            var height = double.IsInfinity(size.Height) ? 0 : size.Height;
            var aspectRatio = AspectRatio;
            if (aspectRatio <= 0 || double.IsNaN(aspectRatio) || double.IsInfinity(aspectRatio))
                return new Size(width, height);

            if (width <= 0)
                return new Size(height * aspectRatio, height);
            if (height <= 0)
                return new Size(width, width / aspectRatio);

            return width / height > aspectRatio
                ? new Size(height * aspectRatio, height)
                : new Size(width, width / aspectRatio);
        }


        private enum BoxDragMode
        {
            None = 0,
            Draw = 1,
            Move = 2,
            Left = 3,
            Top = 4,
            Right = 5,
            Bottom = 6,
            TopLeft = 7,
            TopRight = 8,
            BottomLeft = 9,
            BottomRight = 10
        }
    }


    /// <summary>
    /// The bounds of a box that was drawn on a <see cref="BoundingBoxElement"/>, as fractions of the canvas.
    /// </summary>
    public sealed class BoundingBoxEventArgs : EventArgs
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="BoundingBoxEventArgs"/> class.
        /// </summary>
        /// <param name="bounds">The bounds of the box as fractions of the canvas.</param>
        public BoundingBoxEventArgs(Rect bounds)
        {
            Bounds = bounds;
        }

        public Rect Bounds { get; }
    }
}
