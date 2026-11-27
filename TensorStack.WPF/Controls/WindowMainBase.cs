// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using TensorStack.Common;
using TensorStack.WPF.Adorner;
using TensorStack.WPF.Resources;

namespace TensorStack.WPF.Controls
{
    public class WindowMainBase : WindowBase, ILifetimeSingleton
    {
        private int _mouseX;
        private int _mouseY;
        private bool _isDragDrop;
        private bool _isExternalDragDrop;
        private DragDropType _dragDropType;
        private DragAdorner _dragAdorner;
        private AdornerLayer _adornerLayer;
        private IUIConfiguration _configuration;
        private Size _defaultSize;
        private Size _minimumSize;

        public WindowMainBase()
        {
            AllowDrop = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }


        /// <summary>
        /// Scales the window by the UI scale of the configuration and follows changes to it, the dialogs it owns use the same scale.
        /// </summary>
        /// <param name="configuration">The configuration.</param>
        /// <param name="defaultSize">The size of the window at 100%.</param>
        /// <param name="minimumSize">The minimum size of the window at 100%.</param>
        protected void InitializeUIScale(IUIConfiguration configuration, Size defaultSize, Size minimumSize)
        {
            _configuration = configuration;
            _defaultSize = defaultSize;
            _minimumSize = minimumSize;
            UIScale = configuration.UIScale;
            SetWindowSize();
            if (configuration is INotifyPropertyChanged notifyConfiguration)
                notifyConfiguration.PropertyChanged += Configuration_PropertyChanged;
        }


        /// <summary>
        /// Updates the scale when the UI scale of the configuration changes.
        /// </summary>
        /// <param name="sender">The configuration.</param>
        /// <param name="e">The property that changed.</param>
        private void Configuration_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(IUIConfiguration.UIScale))
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, UpdateUIScale);
        }


        /// <summary>
        /// Updates the scale and the window size from the UI scale of the configuration.
        /// </summary>
        private void UpdateUIScale()
        {
            UIScale = _configuration.UIScale;
            SetWindowSize();
        }


        /// <summary>
        /// Sets the window size and minimum size from the UI scale, the size is kept within the screen work area.
        /// A window that is already shown grows and shrinks around its center.
        /// </summary>
        private void SetWindowSize()
        {
            var workArea = SystemParameters.WorkArea;
            var previousWidth = ActualWidth;
            var previousHeight = ActualHeight;
            MinWidth = Math.Min(_minimumSize.Width * UIScale, workArea.Width);
            MinHeight = Math.Min(_minimumSize.Height * UIScale, workArea.Height);
            Width = Math.Min(_defaultSize.Width * UIScale, workArea.Width);
            Height = Math.Min(_defaultSize.Height * UIScale, workArea.Height);
            if (IsLoaded && WindowState == WindowState.Normal && previousWidth > 0 && previousHeight > 0)
            {
                Left -= (Width - previousWidth) / 2;
                Top -= (Height - previousHeight) / 2;
            }
        }


        public bool IsDragDrop
        {
            get { return _isDragDrop; }
            set { SetProperty(ref _isDragDrop, value); }
        }

        public DragDropType DragDropType
        {
            get { return _dragDropType; }
            set { SetProperty(ref _dragDropType, value); }
        }

        public int MouseX
        {
            get { return _mouseX; }
            set
            {
                if (SetProperty(ref _mouseX, value))
                {
                    UpdateDragAdorner();
                }
            }
        }

        public int MouseY
        {
            get { return _mouseY; }
            set
            {
                if (SetProperty(ref _mouseY, value))
                {
                    UpdateDragAdorner();
                }
            }
        }


        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            var point = e.GetPosition(this);
            MouseX = (int)point.X;
            MouseY = (int)point.Y;

            if (e.LeftButton != MouseButtonState.Pressed && _isExternalDragDrop)
            {
                OnExternalDragEnd();
            }
        }


        protected override void OnGiveFeedback(GiveFeedbackEventArgs e)
        {
            base.OnGiveFeedback(e);
            var point = WindowExtensions.GetMousePosition(this);
            MouseX = (int)point.X;
            MouseY = (int)point.Y;
        }


        private void UpdateDragAdorner()
        {
            if (_dragAdorner != null && _adornerLayer != null)
            {
                _dragAdorner.SetOffset(new Point(MouseX - (_dragAdorner.Size.Width / 2), MouseY - (_dragAdorner.Size.Height / 2)));
            }
        }


        public DragDropEffects DoDragDropFile(DependencyObject dragSource, string filename, DragDropType dataType, UIElement visual = null, double visualScale = 1f)
        {
            var dropData = new DataObject(DataFormats.FileDrop, new[] { filename });
            return DoDragDropData(dragSource, dropData, dataType, visual, visualScale);
        }


        public DragDropEffects DoDragDropObject<T>(DependencyObject dragSource, T dropObject, DragDropType dataType, UIElement visual = null, double visualScale = 1f)
        {
            var dropData = new DataObject(typeof(T), dropObject);
            return DoDragDropData(dragSource, dropData, dataType, visual, visualScale);
        }

        public virtual void OnDragBegin(DragDropType type) { }
        public virtual void OnDragEnd() { }


        private DragDropEffects DoDragDropData(DependencyObject dragSource, DataObject dropData, DragDropType dataType, UIElement visual = null, double visualScale = 1f)
        {
            try
            {
                DragDropType = dataType;
                IsDragDrop = true;
                OnDragBegin(dataType);
                if (visual != null)
                {
                    var root = Content as UIElement;
                    _adornerLayer ??= AdornerLayer.GetAdornerLayer(root);
                    if (_adornerLayer != null && _dragAdorner == null)
                    {
                        _dragAdorner = new DragAdorner(root, visual, visualScale);
                        _adornerLayer.Add(_dragAdorner);
                    }
                }

                return DragDrop.DoDragDrop(dragSource, dropData, DragDropEffects.Copy | DragDropEffects.Move);
            }
            catch { return DragDropEffects.None; }
            finally
            {
                ClearAdorner();

                DragDropType = DragDropType.None;
                IsDragDrop = false;
                OnDragEnd();
            }
        }


        protected override void OnPreviewDragEnter(DragEventArgs e)
        {
            if (IsDragDrop)
                return;

            if (_isExternalDragDrop == false)
            {
                var fileNames = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (fileNames.IsNullOrEmpty())
                    return;

                OnExternalDragBegin(fileNames[0]);

                e.Effects = DragDropEffects.None;
            }
            base.OnPreviewDragEnter(e);
        }


        protected override void OnPreviewDragLeave(DragEventArgs e)
        {
            var point = e.GetPosition(this);
            if (point.X == 0 && point.Y == 0 && _isExternalDragDrop)
            {
                OnExternalDragEnd();
            }
            base.OnPreviewDragLeave(e);
        }


        protected override void OnPreviewDrop(DragEventArgs e)
        {
            if (_isExternalDragDrop)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (_isExternalDragDrop)
                        OnExternalDragEnd();
                });
            }
            base.OnPreviewDrop(e);
        }


        private void OnExternalDragBegin(string filename)
        {
            var extension = Path.GetExtension(filename);
            if (Common.ImageFileExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                DragDropType = DragDropType.Image;
            }
            else if (Common.VideoFileExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                DragDropType = DragDropType.Video;
            }
            else if (Common.TextFileExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                DragDropType = DragDropType.Text;
            }
            else if (Common.AudioFileExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                DragDropType = DragDropType.Audio;
            }

            if (DragDropType != DragDropType.None)
            {
                _isExternalDragDrop = true;

                IsDragDrop = true;
                OnDragBegin(DragDropType);
                Debug.WriteLine($"OnExternalDragBegin: {DragDropType}");
            }
        }


        private void OnExternalDragEnd()
        {
            DragDropType = DragDropType.None;
            IsDragDrop = false;
            OnDragEnd();
            _isExternalDragDrop = false;
            Debug.WriteLine("OnExternalDragEnd");
        }


        private void ClearAdorner()
        {
            _dragAdorner = null;
            if (_adornerLayer == null)
                return;

            var root = Content as UIElement;
            var adorners = _adornerLayer.GetAdorners(root);
            if (adorners.IsNullOrEmpty())
                return;

            foreach (var adorner in adorners)
            {
                _adornerLayer.Remove(adorner);
            }
        }
    }


    public enum DragDropType
    {
        [Display(Name = "DragDropType0", ResourceType = typeof(Enums))]
        None = 0,

        [Display(Name = "DragDropType1", ResourceType = typeof(Enums))]
        Text = 1,

        [Display(Name = "DragDropType2", ResourceType = typeof(Enums))]
        Image = 2,

        [Display(Name = "DragDropType3", ResourceType = typeof(Enums))]
        Video = 3,

        [Display(Name = "DragDropType4", ResourceType = typeof(Enums))]
        Audio = 4,

        [Display(Name = "DragDropType5", ResourceType = typeof(Enums))]
        Conversation = 5
    }
}
