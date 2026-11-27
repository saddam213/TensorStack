// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace TensorStack.WPF.Controls
{
    /// <summary>
    /// Draws audio levels as a row of bars, one bar for each level from left to right.
    /// </summary>
    public sealed class AudioLevelElement : FrameworkElement
    {
        private const double MinBarWidth = 1;
        private const double MinBarHeight = 2;

        public static readonly DependencyProperty LevelsProperty = DependencyProperty.Register(nameof(Levels), typeof(IReadOnlyList<float>), typeof(AudioLevelElement), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(AudioLevelElement), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));
        public static readonly DependencyProperty BarSpacingProperty = DependencyProperty.Register(nameof(BarSpacing), typeof(double), typeof(AudioLevelElement), new FrameworkPropertyMetadata(2d, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>
        /// Gets or sets the levels, each from 0 to 1.
        /// </summary>
        public IReadOnlyList<float> Levels
        {
            get { return (IReadOnlyList<float>)GetValue(LevelsProperty); }
            set { SetValue(LevelsProperty, value); }
        }

        public Brush Fill
        {
            get { return (Brush)GetValue(FillProperty); }
            set { SetValue(FillProperty, value); }
        }

        public double BarSpacing
        {
            get { return (double)GetValue(BarSpacingProperty); }
            set { SetValue(BarSpacingProperty, value); }
        }


        /// <summary>
        /// Draws the level bars, centered vertically.
        /// </summary>
        /// <param name="drawingContext">The drawing context.</param>
        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);

            var levels = Levels;
            var width = ActualWidth;
            var height = ActualHeight;
            if (levels == null || levels.Count == 0 || width <= 0 || height <= 0)
                return;

            var fill = Fill;
            var barStep = width / levels.Count;
            var barWidth = Math.Max(MinBarWidth, barStep - BarSpacing);
            var barRadius = barWidth / 2;
            for (int i = 0; i < levels.Count; i++)
            {
                var barHeight = Math.Max(MinBarHeight, Math.Clamp(levels[i], 0f, 1f) * height);
                var bar = new Rect(i * barStep, (height - barHeight) / 2, barWidth, barHeight);
                drawingContext.DrawRoundedRectangle(fill, null, bar, barRadius, barRadius);
            }
        }
    }
}
