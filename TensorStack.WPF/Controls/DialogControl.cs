// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace TensorStack.WPF.Controls
{
    public class DialogControl : Window, INotifyPropertyChanged, System.Windows.Forms.IWin32Window
    {
        private readonly WindowInteropHelper _interopHelper;
        private Task _closeTask;
        private bool _isClosed;
        private bool _isRescaling;
        private double _scale = 1;
        private WindowLimits _limits;

        public DialogControl()
        {
            _interopHelper = new WindowInteropHelper(this);
            AllowsTransparency = true;
            SnapsToDevicePixels = true;
            WindowStyle = WindowStyle.None;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Fant);
            RenderOptions.SetClearTypeHint(this, ClearTypeHint.Enabled);
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
            TextOptions.SetTextHintingMode(this, TextHintingMode.Fixed);

            CloseCommand = new AsyncRelayCommand(CloseAsync);
            Loaded += (s, e) => { this.FitToWorkArea(); OnLoaded(); };
            SizeChanged += OnSizeChanged;
        }



        public static readonly DependencyProperty TitleBackgroundProperty = DependencyProperty.Register(nameof(TitleBackground), typeof(Brush), typeof(DialogControl));

        /// <summary>
        /// Gets or sets the background of the title bar, a message dialog colours it by its style.
        /// </summary>
        public Brush TitleBackground
        {
            get { return (Brush)GetValue(TitleBackgroundProperty); }
            set { SetValue(TitleBackgroundProperty, value); }
        }

        public nint Handle => _interopHelper.Handle;
        public AsyncRelayCommand CloseCommand { get; }
        public WindowBase OwnerWindow => Owner as WindowBase;
        public double UIScale => OwnerWindow?.UIScale ?? 1;


        public virtual new bool ShowDialog()
        {
            Opacity = 0;
            InitializeUIScale();
            return base.ShowDialog() ?? false;
        }


        public virtual Task<bool> ShowDialogAsync()
        {
            Opacity = 0;
            return Task.FromResult(ShowDialog());
        }


        protected virtual void OnLoaded()
        {
            CreateOpenAnimation();
        }


        protected virtual Task CloseAsync()
        {
            // A dialog that is fading out closes with the result it was given
            if (_closeTask != null)
                return _closeTask;

            Close();
            return Task.CompletedTask;
        }


        protected virtual Task SaveAsync()
        {
            return CreateCloseAnimation(true);
        }


        protected virtual bool CanExecuteSave()
        {
            return true;
        }


        protected virtual Task CancelAsync()
        {
            return CreateCloseAnimation(false);
        }


        protected virtual bool CanExecuteCancel()
        {
            return true;
        }


        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _interopHelper.EnsureHandle();
            this.RegisterDisplayMonitor();
        }


        /// <summary>
        /// Scales the dialog by the UI scale of its owner before it is shown, so it opens centered at its scaled size, and follows changes to it.
        /// </summary>
        private void InitializeUIScale()
        {
            _limits ??= new WindowLimits(MinWidth, MaxWidth, MinHeight, MaxHeight, Width, Height);
            ApplyScale(UIScale);
            if (OwnerWindow != null)
            {
                OwnerWindow.PropertyChanged -= OwnerWindow_PropertyChanged;
                OwnerWindow.PropertyChanged += OwnerWindow_PropertyChanged;
            }
        }


        /// <summary>
        /// Scales the dialog content, its title bar, and the size limits set on the dialog.
        /// </summary>
        /// <param name="scale">The scale, the UI scale or a smaller one that fits the dialog in the work area.</param>
        internal void ApplyScale(double scale)
        {
            _scale = scale;
            if (Content is FrameworkElement content)
                content.LayoutTransform = GetScaleTransform(scale);

            ApplyTitleScale();

            if (_limits == null)
                return;

            MinWidth = _limits.MinWidth * scale;
            MaxWidth = _limits.MaxWidth * scale;
            MinHeight = _limits.MinHeight * scale;
            MaxHeight = _limits.MaxHeight * scale;
            if (!double.IsNaN(_limits.Width))
                Width = _limits.Width * scale;
            if (!double.IsNaN(_limits.Height))
                Height = _limits.Height * scale;
        }


        /// <summary>
        /// Scales the title bar of a template that is applied after the dialog was scaled.
        /// </summary>
        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            ApplyTitleScale();
        }


        /// <summary>
        /// Scales the title bar of the template, and the caption height of the window chrome so the whole title bar drags the dialog.
        /// </summary>
        private void ApplyTitleScale()
        {
            if (GetTemplateChild("WindowTitlePanel") is FrameworkElement titlePanel)
                titlePanel.LayoutTransform = GetScaleTransform(_scale);

            var windowChrome = WindowChrome.GetWindowChrome(this);
            if (windowChrome == null)
                return;

            var captionHeight = SystemParameters.WindowNonClientFrameThickness.Top * _scale;
            if (Math.Abs(windowChrome.CaptionHeight - captionHeight) < 0.01)
                return;

            var scaledChrome = (WindowChrome)windowChrome.Clone();
            scaledChrome.CaptionHeight = captionHeight;
            WindowChrome.SetWindowChrome(this, scaledChrome);
        }


        /// <summary>
        /// Gets the layout transform for a scale.
        /// </summary>
        /// <param name="scale">The scale.</param>
        private static Transform GetScaleTransform(double scale)
        {
            return scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        }


        /// <summary>
        /// Rescales the dialog when the UI scale of its owner changes.
        /// </summary>
        /// <param name="sender">The owner window.</param>
        /// <param name="e">The property that changed.</param>
        private void OwnerWindow_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(WindowBase.UIScale))
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, UpdateUIScale);
        }


        /// <summary>
        /// Applies the UI scale of the owner, the dialog keeps its center when its size changes.
        /// </summary>
        private void UpdateUIScale()
        {
            if (_isClosed)
                return;

            _isRescaling = IsLoaded;
            ApplyScale(UIScale);
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _isRescaling = false);
        }


        /// <summary>
        /// Keeps the center of a dialog that is rescaled, and keeps the dialog inside the work area.
        /// </summary>
        /// <param name="sender">The dialog.</param>
        /// <param name="e">The size change.</param>
        private void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (!IsLoaded)
                return;

            if (_isRescaling)
            {
                _isRescaling = false;
                Left -= (e.NewSize.Width - e.PreviousSize.Width) / 2;
                Top -= (e.NewSize.Height - e.PreviousSize.Height) / 2;
            }

            this.FitToWorkArea();
        }


        private void CreateOpenAnimation()
        {
            OwnerWindow.IsDialogVisible = true; // Dialog Open
            var fadeInAnimation = new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = new Duration(TimeSpan.FromMilliseconds(200)),
                FillBehavior = FillBehavior.Stop,
                EasingFunction = new ExponentialEase() { EasingMode = EasingMode.EaseOut }
            };
            fadeInAnimation.Completed += (s, e) => { Opacity = 1; };
            BeginAnimation(OpacityProperty, fadeInAnimation);
        }


        /// <summary>
        /// Fades the dialog out and closes it with the result. A dialog that is fading out is already closing: it takes no more input,
        /// and another close is not started, it waits for the one that is running so the dialog closes with the first result.
        /// </summary>
        /// <param name="dialogResult">The dialog result.</param>
        private Task CreateCloseAnimation(bool dialogResult)
        {
            if (_closeTask != null)
                return _closeTask;

            OwnerWindow.IsDialogVisible = false;  // Dialog Closed
            var tcs = new TaskCompletionSource();
            var fadeOutAnimation = new DoubleAnimation
            {
                From = 1,
                To = 0,
                Duration = new Duration(TimeSpan.FromMilliseconds(200)),
                FillBehavior = FillBehavior.Stop,
                EasingFunction = new ExponentialEase() { EasingMode = EasingMode.EaseOut }
            };

            fadeOutAnimation.Completed += (s, e) =>
            {
                try
                {
                    // The result can no longer be set when the dialog was closed while it faded out
                    if (!_isClosed)
                        DialogResult = dialogResult;
                }
                finally
                {
                    _closeTask = null;
                    tcs.SetResult();
                }
            };
            _closeTask = tcs.Task;
            BeginAnimation(OpacityProperty, fadeOutAnimation);
            return tcs.Task;
        }


        /// <summary>
        /// Ignores the keyboard while the dialog fades out, so its default and cancel buttons cannot close it a second time.
        /// </summary>
        /// <param name="e">The <see cref="KeyEventArgs"/> instance containing the event data.</param>
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (_closeTask != null)
                e.Handled = true;

            base.OnPreviewKeyDown(e);
        }


        /// <summary>
        /// Ignores the mouse while the dialog fades out, so another of its buttons cannot be clicked once it is closing.
        /// </summary>
        /// <param name="e">The <see cref="MouseButtonEventArgs"/> instance containing the event data.</param>
        protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
        {
            if (_closeTask != null)
                e.Handled = true;

            base.OnPreviewMouseDown(e);
        }


        protected override void OnClosed(EventArgs e)
        {
            _isClosed = true;
            if (OwnerWindow != null)
                OwnerWindow.PropertyChanged -= OwnerWindow_PropertyChanged;

            base.OnClosed(e);
            OwnerWindow.IsDialogVisible = false;
        }


        #region INotifyPropertyChanged
        public event PropertyChangedEventHandler PropertyChanged;
        public void NotifyPropertyChanged([CallerMemberName] string property = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }

        protected bool SetProperty<T>(ref T field, T newValue, [CallerMemberName] string propertyName = null)
        {
            if (!Equals(field, newValue))
            {
                field = newValue;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
                return true;
            }

            return false;
        }
        #endregion


        /// <summary>
        /// The size limits set on a dialog, at 100%.
        /// </summary>
        private sealed record WindowLimits(double MinWidth, double MaxWidth, double MinHeight, double MaxHeight, double Width, double Height);
    }


    public readonly record struct DialogResult
    {
        private readonly bool _result;
        private readonly bool _dontAskAgain;

        public DialogResult(bool result, bool dontAskAgain)
        {
            _result = result;
            _dontAskAgain = dontAskAgain;
        }

        public readonly bool Result => _result;
        public readonly bool DontAskAgain => _dontAskAgain;

        public static implicit operator bool(DialogResult dialogResult)
        {
            return dialogResult._result;
        }

        public static implicit operator DialogResult(bool result)
        {
            return new DialogResult(result, false);
        }

        public static bool operator true(DialogResult dialogResult)
        {
            return dialogResult._result;
        }

        public static bool operator false(DialogResult dialogResult)
        {
            return !dialogResult._result;
        }
    }
}
