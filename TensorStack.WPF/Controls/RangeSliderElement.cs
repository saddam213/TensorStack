// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// Selects a range of a timeline: the range is dragged to move it and its ends are dragged to change its length.
    /// The timeline outside the range is covered and a position inside it is marked, the element is laid over what it selects from (a film strip, a waveform).
    /// </summary>
    public sealed class RangeSliderElement : FrameworkElement
    {
        private const double MinRangeWidth = 20;
        private RangeDragMode _dragMode;
        private double _dragOffset;

        /// <summary>
        /// Initializes the <see cref="RangeSliderElement"/> class.
        /// </summary>
        static RangeSliderElement()
        {
            FocusableProperty.OverrideMetadata(typeof(RangeSliderElement), new FrameworkPropertyMetadata(true));
            FocusVisualStyleProperty.OverrideMetadata(typeof(RangeSliderElement), new FrameworkPropertyMetadata(null));
        }

        public static readonly DependencyProperty MinimumProperty = DependencyProperty.Register(nameof(Minimum), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(nameof(Maximum), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty RangeStartProperty = DependencyProperty.Register(nameof(RangeStart), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
        public static readonly DependencyProperty RangeEndProperty = DependencyProperty.Register(nameof(RangeEnd), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
        public static readonly DependencyProperty IsRangeFixedProperty = DependencyProperty.Register(nameof(IsRangeFixed), typeof(bool), typeof(RangeSliderElement), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty MinimumRangeProperty = DependencyProperty.Register(nameof(MinimumRange), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(0d));
        public static readonly DependencyProperty MaximumRangeProperty = DependencyProperty.Register(nameof(MaximumRange), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(0d));
        public static readonly DependencyProperty TickFrequencyProperty = DependencyProperty.Register(nameof(TickFrequency), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(0d));
        public static readonly DependencyProperty SmallChangeProperty = DependencyProperty.Register(nameof(SmallChange), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(1d));
        public static readonly DependencyProperty LargeChangeProperty = DependencyProperty.Register(nameof(LargeChange), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(10d));
        public static readonly DependencyProperty PositionProperty = DependencyProperty.Register(nameof(Position), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(RangeSliderElement), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty MaskBrushProperty = DependencyProperty.Register(nameof(MaskBrush), typeof(Brush), typeof(RangeSliderElement), new FrameworkPropertyMetadata(CreateBrush(0xB0, 0, 0, 0), FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty PositionBrushProperty = DependencyProperty.Register(nameof(PositionBrush), typeof(Brush), typeof(RangeSliderElement), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty HandleWidthProperty = DependencyProperty.Register(nameof(HandleWidth), typeof(double), typeof(RangeSliderElement), new FrameworkPropertyMetadata(8d, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>
        /// Occurs when the range is changed with the mouse or the keyboard.
        /// </summary>
        public event EventHandler RangeChanged;

        public double Minimum
        {
            get { return (double)GetValue(MinimumProperty); }
            set { SetValue(MinimumProperty, value); }
        }

        public double Maximum
        {
            get { return (double)GetValue(MaximumProperty); }
            set { SetValue(MaximumProperty, value); }
        }

        public double RangeStart
        {
            get { return (double)GetValue(RangeStartProperty); }
            set { SetValue(RangeStartProperty, value); }
        }

        public double RangeEnd
        {
            get { return (double)GetValue(RangeEndProperty); }
            set { SetValue(RangeEndProperty, value); }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the length of the range is fixed, the range is moved but its ends are not.
        /// </summary>
        public bool IsRangeFixed
        {
            get { return (bool)GetValue(IsRangeFixedProperty); }
            set { SetValue(IsRangeFixedProperty, value); }
        }

        /// <summary>
        /// Gets or sets the shortest length the range is given by its ends.
        /// </summary>
        public double MinimumRange
        {
            get { return (double)GetValue(MinimumRangeProperty); }
            set { SetValue(MinimumRangeProperty, value); }
        }

        /// <summary>
        /// Gets or sets the longest length the range is given by its ends, zero for any length.
        /// </summary>
        public double MaximumRange
        {
            get { return (double)GetValue(MaximumRangeProperty); }
            set { SetValue(MaximumRangeProperty, value); }
        }

        /// <summary>
        /// Gets or sets the step the start and end of the range are kept on, zero for any value.
        /// </summary>
        public double TickFrequency
        {
            get { return (double)GetValue(TickFrequencyProperty); }
            set { SetValue(TickFrequencyProperty, value); }
        }

        /// <summary>
        /// Gets or sets how far the range is moved by an arrow key or a step of the mouse wheel.
        /// </summary>
        public double SmallChange
        {
            get { return (double)GetValue(SmallChangeProperty); }
            set { SetValue(SmallChangeProperty, value); }
        }

        /// <summary>
        /// Gets or sets how far the range is moved by an arrow key or a step of the mouse wheel with Shift, or by Page Up and Page Down.
        /// </summary>
        public double LargeChange
        {
            get { return (double)GetValue(LargeChangeProperty); }
            set { SetValue(LargeChangeProperty, value); }
        }

        /// <summary>
        /// Gets or sets the position marked on the timeline, not a number for none.
        /// </summary>
        public double Position
        {
            get { return (double)GetValue(PositionProperty); }
            set { SetValue(PositionProperty, value); }
        }

        public Brush Fill
        {
            get { return (Brush)GetValue(FillProperty); }
            set { SetValue(FillProperty, value); }
        }

        /// <summary>
        /// Gets or sets the brush the timeline outside the range is covered with.
        /// </summary>
        public Brush MaskBrush
        {
            get { return (Brush)GetValue(MaskBrushProperty); }
            set { SetValue(MaskBrushProperty, value); }
        }

        public Brush PositionBrush
        {
            get { return (Brush)GetValue(PositionBrushProperty); }
            set { SetValue(PositionBrushProperty, value); }
        }

        public double HandleWidth
        {
            get { return (double)GetValue(HandleWidthProperty); }
            set { SetValue(HandleWidthProperty, value); }
        }


        /// <summary>
        /// Moves the range, its length is kept.
        /// </summary>
        /// <param name="start">The start of the range.</param>
        public void MoveRange(double start)
        {
            var length = Math.Min(RangeEnd - RangeStart, Maximum - Minimum);
            start = Math.Clamp(Snap(start), Minimum, Math.Max(Minimum, Maximum - length));
            SetRange(start, start + length);
        }


        /// <summary>
        /// Draws the cover outside the range, the range with its handles and the position.
        /// </summary>
        /// <param name="drawingContext">The drawing context.</param>
        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);

            var width = ActualWidth;
            var height = ActualHeight;
            if (width <= 0 || height <= 0)
                return;

            // The whole element takes the mouse
            drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));
            if (Maximum <= Minimum)
                return;

            // Cover
            var range = GetRangeBounds();
            var maskBrush = MaskBrush;
            if (range.Left > 0)
                drawingContext.DrawRectangle(maskBrush, null, new Rect(0, 0, range.Left, height));
            if (range.Right < width)
                drawingContext.DrawRectangle(maskBrush, null, new Rect(range.Right, 0, width - range.Right, height));

            // Range, the handles are its left and right sides
            var fill = Fill;
            var handleWidth = Math.Min(HandleWidth, range.Width / 2);
            drawingContext.DrawRectangle(fill, null, new Rect(range.Left, 0, range.Width, 2));
            drawingContext.DrawRectangle(fill, null, new Rect(range.Left, height - 2, range.Width, 2));
            drawingContext.DrawRoundedRectangle(fill, null, new Rect(range.Left, 0, handleWidth, height), 2, 2);
            drawingContext.DrawRoundedRectangle(fill, null, new Rect(range.Right - handleWidth, 0, handleWidth, height), 2, 2);

            // Grips, the ends of a range of a fixed length are not dragged
            if (!IsRangeFixed && handleWidth >= 6 && height >= 20)
            {
                var gripBrush = PositionBrush;
                var gripHeight = Math.Min(14, height / 3);
                drawingContext.DrawRoundedRectangle(gripBrush, null, new Rect(range.Left + handleWidth / 2 - 1, (height - gripHeight) / 2, 2, gripHeight), 1, 1);
                drawingContext.DrawRoundedRectangle(gripBrush, null, new Rect(range.Right - handleWidth / 2 - 1, (height - gripHeight) / 2, 2, gripHeight), 1, 1);
            }

            // Position
            var position = Position;
            if (!double.IsNaN(position) && position >= RangeStart && position <= RangeEnd)
            {
                var x = Math.Clamp(GetOffset(position), range.Left + handleWidth, Math.Max(range.Left + handleWidth, range.Right - handleWidth));
                drawingContext.DrawRectangle(PositionBrush, null, new Rect(x - 1, 2, 2, Math.Max(0, height - 4)));
            }
        }


        /// <summary>
        /// Starts dragging the range or one of its ends, a click outside the range moves the range there.
        /// </summary>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            if (Maximum <= Minimum || ActualWidth <= 0)
                return;

            Focus();
            StartDrag(e.GetPosition(this).X);
            CaptureMouse();
            e.Handled = true;
        }


        /// <summary>
        /// Drags the range or one of its ends, the cursor shows what the mouse is over.
        /// </summary>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var x = e.GetPosition(this).X;
            if (_dragMode == RangeDragMode.None)
            {
                Cursor = GetDragMode(x, GetRangeBounds()) == RangeDragMode.Move ? Cursors.Hand : Cursors.SizeWE;
                return;
            }
            Drag(x);
        }


        /// <summary>
        /// Stops dragging.
        /// </summary>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            StopDrag();
        }


        /// <summary>
        /// Stops dragging when the mouse is taken by something else.
        /// </summary>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            StopDrag();
        }


        /// <summary>
        /// Moves the range a step with the mouse wheel, a large step with Shift.
        /// </summary>
        /// <param name="e">The <see cref="MouseWheelEventArgs"/> instance containing the event data.</param>
        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (_dragMode != RangeDragMode.None || Maximum <= Minimum)
                return;

            var change = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? LargeChange : SmallChange;
            MoveRange(RangeStart + (e.Delta > 0 ? -change : change));
            e.Handled = true;
        }


        /// <summary>
        /// Moves the range with the keyboard: the arrow keys a step, with Shift or Page Up and Page Down a large step, Home and End to the ends.
        /// </summary>
        /// <param name="e">The <see cref="KeyEventArgs"/> instance containing the event data.</param>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (Maximum <= Minimum)
                return;

            var change = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? LargeChange : SmallChange;
            switch (e.Key)
            {
                case Key.Left: MoveRange(RangeStart - change); break;
                case Key.Right: MoveRange(RangeStart + change); break;
                case Key.PageUp: MoveRange(RangeStart - LargeChange); break;
                case Key.PageDown: MoveRange(RangeStart + LargeChange); break;
                case Key.Home: MoveRange(Minimum); break;
                case Key.End: MoveRange(Maximum); break;
                default: return;
            }
            e.Handled = true;
        }


        /// <summary>
        /// Sets the range, the bindings of the start and end are kept.
        /// </summary>
        /// <param name="start">The start.</param>
        /// <param name="end">The end.</param>
        private void SetRange(double start, double end)
        {
            if (start == RangeStart && end == RangeEnd)
                return;

            SetCurrentValue(RangeStartProperty, start);
            SetCurrentValue(RangeEndProperty, end);
            RangeChanged?.Invoke(this, EventArgs.Empty);
        }


        /// <summary>
        /// Starts dragging the range or one of its ends from an offset, a press outside the range moves the range there.
        /// </summary>
        /// <param name="x">The offset.</param>
        private void StartDrag(double x)
        {
            var range = GetRangeBounds();
            _dragMode = GetDragMode(x, range);
            if (_dragMode != RangeDragMode.Move)
                return;

            // Outside the range, the range is centered on the mouse
            if (x < range.Left || x > range.Right)
                MoveRange(GetValue(x) - (RangeEnd - RangeStart) / 2);

            _dragOffset = GetValue(x) - RangeStart;
        }


        /// <summary>
        /// Drags the range or one of its ends to an offset.
        /// </summary>
        /// <param name="x">The offset.</param>
        private void Drag(double x)
        {
            var value = GetValue(x);
            if (_dragMode == RangeDragMode.Move)
            {
                MoveRange(value - _dragOffset);
            }
            else if (_dragMode == RangeDragMode.Start)
            {
                // The shortest length wins over the longest
                var end = RangeEnd;
                var start = Math.Max(GetLimit(end, -MaximumRange, Minimum), Snap(value));
                SetRange(Math.Min(start, Math.Max(Minimum, end - GetMinimumRange())), end);
            }
            else if (_dragMode == RangeDragMode.End)
            {
                var start = RangeStart;
                var end = Math.Min(GetLimit(start, MaximumRange, Maximum), Snap(value));
                SetRange(start, Math.Max(end, Math.Min(Maximum, start + GetMinimumRange())));
            }
        }


        /// <summary>
        /// Stops dragging.
        /// </summary>
        private void StopDrag()
        {
            if (_dragMode == RangeDragMode.None)
                return;

            _dragMode = RangeDragMode.None;
            ReleaseMouseCapture();
        }


        /// <summary>
        /// Gets what a mouse press at an offset drags: an end of the range when it is on a handle, the range anywhere else.
        /// </summary>
        /// <param name="x">The offset.</param>
        /// <param name="range">The bounds of the range.</param>
        private RangeDragMode GetDragMode(double x, Rect range)
        {
            if (IsRangeFixed || x < range.Left || x > range.Right)
                return RangeDragMode.Move;

            var handleWidth = Math.Min(HandleWidth, range.Width / 2);
            if (x <= range.Left + handleWidth)
                return RangeDragMode.Start;
            if (x >= range.Right - handleWidth)
                return RangeDragMode.End;

            return RangeDragMode.Move;
        }


        /// <summary>
        /// Gets the bounds the range is drawn in, a range too short to take hold of is drawn wider.
        /// </summary>
        private Rect GetRangeBounds()
        {
            var width = ActualWidth;
            var left = GetOffset(RangeStart);
            var right = GetOffset(RangeEnd);
            var minimumWidth = Math.Min(MinRangeWidth, width);
            if (right - left < minimumWidth)
            {
                left = Math.Clamp((left + right - minimumWidth) / 2, 0, width - minimumWidth);
                right = left + minimumWidth;
            }
            return new Rect(left, 0, right - left, ActualHeight);
        }


        /// <summary>
        /// Gets the offset of a value on the timeline.
        /// </summary>
        /// <param name="value">The value.</param>
        private double GetOffset(double value)
        {
            var length = Maximum - Minimum;
            return length <= 0 ? 0 : Math.Clamp((value - Minimum) / length, 0, 1) * ActualWidth;
        }


        /// <summary>
        /// Gets the value at an offset on the timeline.
        /// </summary>
        /// <param name="offset">The offset.</param>
        private double GetValue(double offset)
        {
            var width = ActualWidth;
            return width <= 0 ? Minimum : Minimum + Math.Clamp(offset / width, 0, 1) * (Maximum - Minimum);
        }


        /// <summary>
        /// Gets the shortest length the range is given by its ends, never more than the timeline.
        /// </summary>
        private double GetMinimumRange()
        {
            var minimumRange = Math.Max(MinimumRange, TickFrequency);
            return Math.Min(Math.Max(0, minimumRange), Maximum - Minimum);
        }


        /// <summary>
        /// Gets the limit of an end of the range from the longest length, the end of the timeline when the range can be any length.
        /// </summary>
        /// <param name="value">The other end of the range.</param>
        /// <param name="maximumRange">The longest length, negative for the start of the range.</param>
        /// <param name="limit">The end of the timeline.</param>
        private static double GetLimit(double value, double maximumRange, double limit)
        {
            if (maximumRange == 0)
                return limit;

            return maximumRange < 0 ? Math.Max(limit, value + maximumRange) : Math.Min(limit, value + maximumRange);
        }


        /// <summary>
        /// Rounds a value to the tick frequency.
        /// </summary>
        /// <param name="value">The value.</param>
        private double Snap(double value)
        {
            var tickFrequency = TickFrequency;
            if (tickFrequency <= 0)
                return value;

            return Minimum + Math.Round((value - Minimum) / tickFrequency, MidpointRounding.AwayFromZero) * tickFrequency;
        }


        /// <summary>
        /// Creates a brush.
        /// </summary>
        /// <param name="a">The alpha.</param>
        /// <param name="r">The red.</param>
        /// <param name="g">The green.</param>
        /// <param name="b">The blue.</param>
        private static Brush CreateBrush(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            brush.Freeze();
            return brush;
        }


        private enum RangeDragMode
        {
            None = 0,
            Move = 1,
            Start = 2,
            End = 3
        }
    }
}
