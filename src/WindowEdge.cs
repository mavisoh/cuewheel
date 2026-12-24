using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace CopilotRadial
{
    /// <summary>
    /// Native hit-testing for borderless console windows. WPF's custom chrome
    /// has no non-client frame, so the edges must report the resize hit codes
    /// themselves; everything inside stays HTCLIENT and keeps normal input.
    /// </summary>
    internal static class WindowEdge
    {
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;
        private const int WM_SYSCOMMAND = 0x0112;
        private const int SC_MAXIMIZE = 0xF030;

        public static bool IsMaximizeCommand(int msg, IntPtr wParam)
        {
            // These windows have no maximize affordance; letting Aero Snap or
            // Win+Up maximize them would cover the taskbar because the custom
            // chrome removes the whole non-client area.
            return msg == WM_SYSCOMMAND && (wParam.ToInt32() & 0xFFF0) == SC_MAXIMIZE;
        }

        public static IntPtr HitTest(Window window, IntPtr lParam, double borderDip)
        {
            IntPtr client = new IntPtr(Nat.HTCLIENT);
            if (window == null || window.WindowState != WindowState.Normal) return client;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero) return client;
                Nat.RECT rect;
                if (!Nat.GetWindowRect(hwnd, out rect)) return client;

                long raw = lParam.ToInt64();
                int x = (short)(raw & 0xFFFF);
                int y = (short)((raw >> 16) & 0xFFFF);

                double scale = 1.0;
                DpiScale dpi = VisualTreeHelper.GetDpi(window);
                if (dpi.DpiScaleX > 0) scale = dpi.DpiScaleX;
                int border = (int)Math.Round(Math.Max(4.0, borderDip) * scale);
                if (border < 4) border = 4;

                bool left = x >= rect.Left && x < rect.Left + border;
                bool right = x >= rect.Right - border && x < rect.Right;
                bool top = y >= rect.Top && y < rect.Top + border;
                bool bottom = y >= rect.Bottom - border && y < rect.Bottom;

                if (top && left) return new IntPtr(HTTOPLEFT);
                if (top && right) return new IntPtr(HTTOPRIGHT);
                if (bottom && left) return new IntPtr(HTBOTTOMLEFT);
                if (bottom && right) return new IntPtr(HTBOTTOMRIGHT);
                if (left) return new IntPtr(HTLEFT);
                if (right) return new IntPtr(HTRIGHT);
                if (top) return new IntPtr(HTTOP);
                if (bottom) return new IntPtr(HTBOTTOM);
            }
            catch
            {
            }
            return client;
        }
    }
}
