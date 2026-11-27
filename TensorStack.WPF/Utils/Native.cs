using System;
using System.Runtime.InteropServices;

namespace TensorStack.WPF
{
    public static class Native
    {
        public const int WM_GETMINMAXINFO = 0x0024;
        public const int WM_SYSCOMMAND = 0x0112;
        public const int SC_KEYMENU = 0xF100;
        public const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

        [DllImport("USER32.DLL")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("USER32.DLL")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("USER32.DLL")]
        public static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);

        [DllImport("USER32.DLL")]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("USER32.DLL")]
        public static extern int GetDpiForWindow(IntPtr hwnd);

        [DllImport("USER32.dll")]
        public static extern int SetWindowRgn(nint hWnd, nint hRgn, bool bRedraw);

        [DllImport("GDI32.dll")]
        public static extern nint CreateRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

        [Serializable]
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;

            public RECT(int left, int top, int right, int bottom)
            {
                Left = left;
                Top = top;
                Right = right;
                Bottom = bottom;
            }
        }


        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }


        [Serializable]
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;

            public POINT(int x, int y)
            {
                X = x;
                Y = y;
            }
        }


        [StructLayout(LayoutKind.Sequential)]
        public struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }


        [StructLayout(LayoutKind.Sequential)]
        public struct WINDOWPOS
        {
            public IntPtr hwnd;             // The window handle
            public IntPtr hwndInsertAfter;  // Z-index placement (where it sits in the stack)
            public int x;                   // Left position coordinate (in physical pixels)
            public int y;                   // Top position coordinate (in physical pixels)
            public int cx;                  // Width (in physical pixels)
            public int cy;                  // Height (in physical pixels)
            public uint flags;              // Window sizing flags (e.g., SWP_NOSIZE, SWP_NOMOVE)
        }
    }
}
