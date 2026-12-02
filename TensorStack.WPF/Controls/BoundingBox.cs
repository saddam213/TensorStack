// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System.Windows;
using System.Windows.Media;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// A labelled box on a canvas, edited with the <see cref="BoundingBoxElement"/>.
    /// Its position and size are fractions of the canvas (0 to 1), so the box keeps its place whatever size the canvas is shown or generated at.
    /// </summary>
    public class BoundingBox : BaseModel
    {
        private double _x;
        private double _y;
        private double _width;
        private double _height;
        private string _label;
        private Brush _brush;

        public double X
        {
            get { return _x; }
            set { SetProperty(ref _x, value); }
        }

        public double Y
        {
            get { return _y; }
            set { SetProperty(ref _y, value); }
        }

        public double Width
        {
            get { return _width; }
            set { SetProperty(ref _width, value); }
        }

        public double Height
        {
            get { return _height; }
            set { SetProperty(ref _height, value); }
        }

        public string Label
        {
            get { return _label; }
            set { SetProperty(ref _label, value); }
        }

        /// <summary>
        /// Gets or sets the brush the box is drawn with, null for the brush of the element.
        /// </summary>
        public Brush Brush
        {
            get { return _brush; }
            set { SetProperty(ref _brush, value); }
        }


        /// <summary>
        /// Gets the bounds of the box as fractions of the canvas.
        /// </summary>
        public Rect GetBounds()
        {
            return new Rect(_x, _y, _width < 0 ? 0 : _width, _height < 0 ? 0 : _height);
        }


        /// <summary>
        /// Sets the bounds of the box as fractions of the canvas.
        /// </summary>
        /// <param name="bounds">The bounds.</param>
        public void SetBounds(Rect bounds)
        {
            X = bounds.X;
            Y = bounds.Y;
            Width = bounds.Width;
            Height = bounds.Height;
        }
    }
}
