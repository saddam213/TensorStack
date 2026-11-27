// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using TensorStack.WPF.Controls;
using static TensorStack.WPF.Native;

namespace TensorStack.WPF
{
    public static class WindowExtensions
    {
        private const double MinimumDialogScale = 0.5;

        public static void RegisterDisplayMonitor(this WindowBase window)
        {
            HwndSource.FromHwnd(window.Handle).AddHook(new HwndSourceHook(HookProc));
            window.ApplyStartupSizing();
        }

        public static void RegisterDisplayMonitor(this DialogControl dialog)
        {
            HwndSource.FromHwnd(dialog.Handle).AddHook(new HwndSourceHook(HookProc));
        }

        private static IntPtr HookProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_SYSCOMMAND && (wParam.ToInt64() & 0xFFF0) == SC_KEYMENU && lParam == IntPtr.Zero)
            {
                // A lone Alt or F10 would put the window into system menu mode. There is no menu bar to
                // activate, and until Esc, Alt or a click ends it the whole window ignores the mouse wheel.
                // Alt+Space (lParam is the key) still opens the system menu.
                handled = true;
                return IntPtr.Zero;
            }

            if (msg == WM_GETMINMAXINFO)
            {
                // We need to tell the system what our size should be when maximized. Otherwise it will
                // cover the whole screen, including the task bar.
                MINMAXINFO mmi = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));

                // Adjust the maximized size and position to fit the work area of the correct monitor
                IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);

                if (monitor != IntPtr.Zero)
                {
                    MONITORINFO monitorInfo = new MONITORINFO();
                    monitorInfo.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                    GetMonitorInfo(monitor, ref monitorInfo);
                    RECT rcWorkArea = monitorInfo.rcWork;
                    RECT rcMonitorArea = monitorInfo.rcMonitor;

                    var x = rcWorkArea.Left - rcMonitorArea.Left;
                    var y = rcWorkArea.Top - rcMonitorArea.Top;
                    var width = rcWorkArea.Right - rcWorkArea.Left;
                    var height = rcWorkArea.Bottom - rcWorkArea.Top;

                    mmi.ptMaxPosition.X = x;
                    mmi.ptMaxPosition.Y = y;
                    mmi.ptMaxSize.X = width;
                    mmi.ptMaxSize.Y = height;
                    mmi.ptMaxTrackSize.X = width;
                    mmi.ptMaxTrackSize.Y = height;
                }

                Marshal.StructureToPtr(mmi, lParam, true);
            }

            return IntPtr.Zero;
        }


        /// <summary>
        /// Fits a dialog to the work area of its monitor: content that is larger than the work area is scaled down, and the dialog is kept inside the work area.
        /// A dialog sizes to its content, so without this a tall dialog on a small screen has its buttons under the task bar.
        /// </summary>
        /// <param name="dialog">The dialog.</param>
        public static void FitToWorkArea(this DialogControl dialog)
        {
            if (dialog.Content is not FrameworkElement content || content.ActualWidth <= 0 || content.ActualHeight <= 0)
                return;

            var source = PresentationSource.FromVisual(dialog);
            IntPtr monitor = MonitorFromWindow(dialog.Handle, MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero || source?.CompositionTarget == null)
                return;

            MONITORINFO monitorInfo = new MONITORINFO();
            monitorInfo.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            GetMonitorInfo(monitor, ref monitorInfo);

            // Work Area, in WPF units
            var unitsX = source.CompositionTarget.TransformFromDevice.M11;
            var unitsY = source.CompositionTarget.TransformFromDevice.M22;
            var workLeft = monitorInfo.rcWork.Left * unitsX;
            var workTop = monitorInfo.rcWork.Top * unitsY;
            var workWidth = (monitorInfo.rcWork.Right - monitorInfo.rcWork.Left) * unitsX;
            var workHeight = (monitorInfo.rcWork.Bottom - monitorInfo.rcWork.Top) * unitsY;

            // Scale, up to the UI scale, the part of the dialog around its content keeps its size
            var uiScale = dialog.UIScale;
            var currentScale = content.LayoutTransform is ScaleTransform currentTransform ? currentTransform.ScaleX : 1;
            var chromeWidth = Math.Max(0, dialog.ActualWidth - content.ActualWidth * currentScale);
            var chromeHeight = Math.Max(0, dialog.ActualHeight - content.ActualHeight * currentScale);
            var scale = Math.Min((workWidth - chromeWidth) / content.ActualWidth, (workHeight - chromeHeight) / content.ActualHeight);
            scale = Math.Clamp(scale, Math.Min(MinimumDialogScale, uiScale), uiScale);
            if (Math.Abs(scale - currentScale) > 0.001)
                dialog.ApplyScale(scale);

            // Position, the dialog keeps its center and stays inside the work area
            if (double.IsNaN(dialog.Left) || double.IsNaN(dialog.Top))
                return;

            var width = chromeWidth + content.ActualWidth * scale;
            var height = chromeHeight + content.ActualHeight * scale;
            var left = dialog.Left + (dialog.ActualWidth - width) / 2;
            var top = dialog.Top + (dialog.ActualHeight - height) / 2;
            left = Math.Max(workLeft, Math.Min(left, workLeft + workWidth - width));
            top = Math.Max(workTop, Math.Min(top, workTop + workHeight - height));
            if (Math.Abs(left - dialog.Left) > 0.5)
                dialog.Left = left;
            if (Math.Abs(top - dialog.Top) > 0.5)
                dialog.Top = top;
        }


        public static Point GetMousePosition(Visual visualElement, bool dpiScale = false)
        {
            if (!GetCursorPos(out POINT point))
                return new Point(0, 0);

            if (dpiScale)
            {
                var source = PresentationSource.FromVisual(visualElement);
                if (source == null)
                    return new Point(0, 0);

                double scaleX = point.X * source.CompositionTarget.TransformFromDevice.M11;
                double scaleY = point.Y * source.CompositionTarget.TransformFromDevice.M22;
                return visualElement.PointFromScreen(new Point(scaleX, scaleY));
            }

            return visualElement.PointFromScreen(new Point(point.X, point.Y));
        }


        private static void ApplyStartupSizing(this Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                MONITORINFO monitorInfo = new MONITORINFO();
                monitorInfo.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                GetMonitorInfo(monitor, ref monitorInfo);

                RECT rcWorkArea = monitorInfo.rcWork;

                // Get physical dimensions of this screen's work area
                double monitorWidthPixels = rcWorkArea.Right - rcWorkArea.Left;
                double monitorHeightPixels = rcWorkArea.Bottom - rcWorkArea.Top;

                // CRITICAL: Convert physical pixels into WPF units using presentation source
                var source = PresentationSource.FromVisual(window);
                if (source?.CompositionTarget != null)
                {
                    double scaleX = source.CompositionTarget.TransformFromDevice.M11; // e.g., 0.6666 for 150%
                    double scaleY = source.CompositionTarget.TransformFromDevice.M22;

                    // Convert monitor sizes to WPF Device Independent Units
                    double maxWpfWidth = monitorWidthPixels * scaleX;
                    double maxWpfHeight = monitorHeightPixels * scaleY;
                    double wpfLeftBound = rcWorkArea.Left * scaleX;
                    double wpfTopBound = rcWorkArea.Top * scaleY;

                    // Get the window's current requested size
                    double targetWidth = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
                    double targetHeight = window.ActualHeight > 0 ? window.ActualHeight : window.Height;

                    // Clamp sizes if they exceed this specific monitor
                    if (targetWidth > maxWpfWidth) targetWidth = maxWpfWidth;
                    if (targetHeight > maxWpfHeight) targetHeight = maxWpfHeight;

                    // Apply sizes directly back into WPF's property system (overriding XAML defaults)
                    window.Width = targetWidth;
                    window.Height = targetHeight;

                    // Manually calculate the exact center relative to this monitor's grid offset
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = wpfLeftBound + (maxWpfWidth - targetWidth) / 2;
                    window.Top = wpfTopBound + (maxWpfHeight - targetHeight) / 2;
                }
            }
        }
    }
}
