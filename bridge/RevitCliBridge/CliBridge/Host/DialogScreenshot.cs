using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace RevitCliBridge.Host
{
    /// <summary>
    /// One PNG of a Revit window through PrintWindow, for an agent that
    /// needs to see the dialog it is asked about. The capture runs on its
    /// own thread with a time limit, because PrintWindow waits on the UI
    /// thread, which may be the thread that is stuck.
    /// </summary>
    public static class DialogScreenshot
    {
        /// <summary>How long a capture may take before it is given up.</summary>
        public const int CaptureTimeoutMs = 3000;

        private const uint PW_RENDERFULLCONTENT = 0x00000002;

        /// <summary>
        /// The PNG bytes, or null when the window is gone, has no size, or
        /// did not render in time.
        /// </summary>
        public static byte[]? CapturePng(long hwnd)
        {
            byte[]? png = null;
            var thread = new Thread(() => png = Capture(hwnd)) { IsBackground = true, Name = "RevitCliBridge.DialogShot" };
            thread.Start();
            return thread.Join(CaptureTimeoutMs) ? png : null;
        }

        private static byte[]? Capture(long hwnd)
        {
            var handle = (IntPtr)hwnd;
            if (!IsWindow(handle) || !GetWindowRect(handle, out RECT rect)) return null;
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0) return null;

            using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(bitmap);
            var hdc = graphics.GetHdc();
            try
            {
                if (!PrintWindow(handle, hdc, PW_RENDERFULLCONTENT)) return null;
            }
            finally
            {
                graphics.ReleaseHdc(hdc);
            }

            using var stream = new MemoryStream();
            bitmap.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint flags);
    }
}
