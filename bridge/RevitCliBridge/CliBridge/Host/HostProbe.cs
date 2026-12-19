using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace RevitCliBridge.Host
{
    /// <summary>
    /// The Win32 reader behind <see cref="HostMonitor"/>. Runs on the
    /// monitor's thread. It reads windows and text and never clicks or
    /// posts anything: the only messages it sends are WM_NULL to the main
    /// window and WM_GETTEXT to a dialog's children. A window that shows
    /// neither text nor a button comes last among the candidates, and a
    /// window with buttons comes first.
    /// </summary>
    public sealed class HostProbe
    {
        /// <summary>How long the main window has to answer WM_NULL.</summary>
        public const uint PumpTimeoutMs = 100;

        /// <summary>How long one tick spends reading the text of windows.</summary>
        public const int TextBudgetMs = 300;

        private const uint WM_NULL = 0x0000;
        private const uint WM_GETTEXT = 0x000D;
        private const uint WM_GETTEXTLENGTH = 0x000E;
        private const uint SMTO_BLOCK = 0x0001;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private const uint GW_OWNER = 4;
        private const int MinDialogWidth = 100;
        private const int MinDialogHeight = 60;
        private const int MaxTextChars = 2048;
        private const int MinimizedWindowLeft = -30000;

        private readonly uint _processId;
        private long _mainWindow;

        /// <param name="processId">The Revit process the windows belong to.</param>
        public HostProbe(uint processId)
        {
            _processId = processId;
        }

        public ProbeResult Tick()
        {
            var main = ResolveMainWindow();
            if (main == 0)
                return new ProbeResult { MainWindow = 0, MainWindowEnabled = true, PumpAnswered = true };

            uint uiThread = GetWindowThreadProcessId((IntPtr)main, out _);
            bool answered = SendMessageTimeout((IntPtr)main, WM_NULL, IntPtr.Zero, IntPtr.Zero,
                SMTO_BLOCK | SMTO_ABORTIFHUNG, PumpTimeoutMs, out _) != IntPtr.Zero;

            var windows = new List<WindowSighting>();
            var budget = Stopwatch.StartNew();
            EnumWindows((hwnd, _) =>
            {
                if (hwnd == (IntPtr)main) return true;
                if (GetWindowThreadProcessId(hwnd, out uint pid) != uiThread || pid != _processId) return true;
                if (!IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd)) return true;
                if (!GetWindowRect(hwnd, out RECT rect)) return true;
                if (rect.Right - rect.Left < MinDialogWidth || rect.Bottom - rect.Top < MinDialogHeight) return true;
                if (budget.ElapsedMilliseconds > TextBudgetMs) return false;

                var title = new StringBuilder(256);
                GetWindowText(hwnd, title, title.Capacity);
                if (IsOwnedBySettingsWindow(hwnd, title)) return true;
                var texts = new List<string>();
                var buttons = new List<string>();
                ReadChildren(hwnd, texts, buttons, budget);
                var text = Longest(texts);
                if (title.Length == 0 && text.Length == 0 && buttons.Count == 0) return true;

                var className = new StringBuilder(256);
                GetClassName(hwnd, className, className.Capacity);
                windows.Add(new WindowSighting(hwnd.ToInt64(), className.ToString(), title.ToString(), text, buttons));
                return true;
            }, IntPtr.Zero);

            return new ProbeResult
            {
                MainWindow = main,
                MainWindowEnabled = IsWindowEnabled((IntPtr)main),
                PumpAnswered = answered,
                Windows = Rank(windows)
            };
        }

        /// <summary>
        /// A Revit task dialog is two windows: a native frame that carries
        /// the title and the buttons, and a content pane placed beside it
        /// that carries the text. The frame comes first, so the tracker
        /// names a window that answers to a close, and it borrows the text
        /// of the first window that has one. A window with neither text
        /// nor a button comes last.
        /// </summary>
        private static List<WindowSighting> Rank(List<WindowSighting> windows)
        {
            var ranked = windows
                .OrderBy(w => w.Buttons.Count == 0)
                .ThenBy(w => w.Text.Length == 0)
                .ToList();
            if (ranked.Count > 1 && ranked[0].Text.Length == 0 && ranked.FirstOrDefault(w => w.Text.Length > 0) is { } content)
            {
                var best = ranked[0];
                ranked[0] = new WindowSighting(best.Hwnd, best.ClassName, best.Title, content.Text, best.Buttons);
            }
            return ranked;
        }

        /// <summary>
        /// The largest visible top-level window of the process without an
        /// owner, kept while the handle lives. A minimized window is
        /// skipped, because its rectangle shrinks to nothing.
        /// </summary>
        private long ResolveMainWindow()
        {
            if (_mainWindow != 0 && IsWindow((IntPtr)_mainWindow)
                && GetWindowThreadProcessId((IntPtr)_mainWindow, out uint pid) != 0 && pid == _processId)
                return _mainWindow;

            long best = 0;
            long bestArea = 0;
            EnumWindows((hwnd, _) =>
            {
                if (GetWindowThreadProcessId(hwnd, out uint pid) == 0 || pid != _processId) return true;
                if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true;
                if (!GetWindowRect(hwnd, out RECT rect)) return true;
                if (rect.Left <= MinimizedWindowLeft) return true;
                long area = (long)Math.Max(0, rect.Right - rect.Left) * Math.Max(0, rect.Bottom - rect.Top);
                if (area > bestArea)
                {
                    bestArea = area;
                    best = hwnd.ToInt64();
                }
                return true;
            }, IntPtr.Zero);
            _mainWindow = best;
            return best;
        }

        private static bool IsOwnedBySettingsWindow(IntPtr hwnd, StringBuilder title)
        {
            if (title.ToString().StartsWith(HostMonitor.SettingsWindowTitlePrefix, StringComparison.OrdinalIgnoreCase)) return true;
            var owner = GetWindow(hwnd, GW_OWNER);
            if (owner == IntPtr.Zero) return false;
            var ownerTitle = new StringBuilder(256);
            GetWindowText(owner, ownerTitle, ownerTitle.Capacity);
            return ownerTitle.ToString().StartsWith(HostMonitor.SettingsWindowTitlePrefix, StringComparison.OrdinalIgnoreCase);
        }

        private static void ReadChildren(IntPtr parent, List<string> texts, List<string> buttons, Stopwatch budget)
        {
            EnumChildWindows(parent, (child, _) =>
            {
                if (budget.ElapsedMilliseconds > TextBudgetMs) return false;
                if (!IsWindowVisible(child)) return true;
                var text = ReadText(child, budget);
                if (text.Length == 0) return true;
                var className = new StringBuilder(64);
                GetClassName(child, className, className.Capacity);
                if (className.ToString() == "Button") buttons.Add(text.Replace("&", string.Empty));
                else texts.Add(text);
                return true;
            }, IntPtr.Zero);
        }

        private static string ReadText(IntPtr hwnd, Stopwatch budget)
        {
            uint remaining = (uint)Math.Max(0, TextBudgetMs - budget.ElapsedMilliseconds);
            if (remaining == 0 || SendMessageTimeout(hwnd, WM_GETTEXTLENGTH, IntPtr.Zero, IntPtr.Zero,
                    SMTO_ABORTIFHUNG, Math.Min(remaining, 50), out IntPtr length) == IntPtr.Zero)
                return string.Empty;
            int chars = Math.Min((int)length.ToInt64(), MaxTextChars);
            if (chars == 0) return string.Empty;

            var buffer = new StringBuilder(chars + 1);
            if (SendMessageTimeoutText(hwnd, WM_GETTEXT, (IntPtr)buffer.Capacity, buffer,
                    SMTO_ABORTIFHUNG, Math.Min(remaining, 100), out _) == IntPtr.Zero)
                return string.Empty;
            return buffer.ToString();
        }

        private static string Longest(List<string> texts)
        {
            var best = string.Empty;
            foreach (var text in texts)
                if (text.Length > best.Length) best = text;
            return best;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder text, int max);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam,
            uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeout")]
        private static extern IntPtr SendMessageTimeoutText(IntPtr hWnd, uint message, IntPtr wParam, StringBuilder lParam,
            uint flags, uint timeout, out IntPtr result);
    }
}
