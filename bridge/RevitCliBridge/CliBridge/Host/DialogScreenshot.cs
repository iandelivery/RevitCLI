using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace RevitCliBridge.Host
{
    /// <summary>
    /// One PNG of a Revit window through PrintWindow, for an agent that
    /// needs to see the dialog it is asked about. The capture runs on a
    /// thread of its own with a time limit, because PrintWindow waits on
    /// the UI thread, which may be the thread that is stuck.
    /// </summary>
    public sealed class DialogScreenshot
    {
        /// <summary>How long a caller waits for the capture before it is given up.</summary>
        public const int CaptureTimeoutMs = 3000;

        /// <summary>
        /// The one every request uses, capturing through PrintWindow.
        /// </summary>
        public static DialogScreenshot Current { get; } = new(CaptureWindow);

        private const uint PW_RENDERFULLCONTENT = 0x00000002;

        private readonly Func<long, byte[]?> _capture;

        /// <param name="capture">Reads one window as PNG bytes, or null when
        /// there is nothing to show. Runs on a thread of its own and may not
        /// return for as long as the UI thread is stuck.</param>
        public DialogScreenshot(Func<long, byte[]?> capture)
        {
            _capture = capture;
        }

        /// <summary>
        /// The PNG bytes, or null when the window is gone, has no size, or
        /// did not render within <see cref="CaptureTimeoutMs"/> of this call.
        /// </summary>
        public async Task<byte[]?> CapturePngAsync(long hwnd)
        {
            var flight = Start(hwnd);
            return await Task.WhenAny(flight, Task.Delay(CaptureTimeoutMs)) == flight ? await flight : null;
        }

        private Task<byte[]?> Start(long hwnd)
        {
            var done = new TaskCompletionSource<byte[]?>();
            new Thread(() =>
            {
                try
                {
                    done.SetResult(_capture(hwnd));
                }
                catch (Exception ex)
                {
                    done.SetException(ex);
                }
            }) { IsBackground = true, Name = "RevitCliBridge.DialogShot" }.Start();
            return done.Task;
        }

        private static byte[]? CaptureWindow(long hwnd)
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
