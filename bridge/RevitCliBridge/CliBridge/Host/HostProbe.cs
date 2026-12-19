using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace RevitCliBridge.Host
{
    /// <summary>
    /// The Win32 reader behind <see cref="HostMonitor"/>. Runs on the
    /// monitor's thread. It reads windows and text and never clicks or
    /// posts anything: the only messages it sends are WM_NULL to the main
    /// window and WM_GETTEXT to a dialog's children. A window with
    /// buttons comes first among the candidates and a window that shows
    /// neither text nor a button comes last.
    ///
    /// The pump check is asynchronous. A synchronous send to a window of
    /// the same process does not honor its timeout while that thread is
    /// stuck, so it would freeze this probe too. WM_NULL goes out through
    /// SendMessageCallback; the answer comes back as a callback that
    /// <see cref="Tick"/> drains with PeekMessage, and at most one probe
    /// is in flight.
    /// </summary>
    public sealed class HostProbe
    {
        /// <summary>How long one tick spends reading the text of windows.</summary>
        public const int TextBudgetMs = 300;

        private const uint WM_NULL = 0x0000;
        private const uint WM_GETTEXT = 0x000D;
        private const uint WM_GETTEXTLENGTH = 0x000E;
        private const uint SMTO_ABORTIFHUNG = 0x0002;
        private const uint GW_OWNER = 4;
        private const uint PM_REMOVE = 0x0001;
        private const int MinDialogWidth = 100;
        private const int MinDialogHeight = 60;
        private const int MaxTextChars = 2048;
        private const int MinimizedWindowLeft = -30000;

        private static readonly SendCallbackProc Answered = OnAnswered;
        private static long _startedTicks = Stopwatch.GetTimestamp();
        private static long _lastAnswerTicks;
        private static int _probeInFlight;

        private readonly uint _processId;
        private long _mainWindow;
        private int _reading;

        /// <param name="processId">The Revit process the windows belong to.</param>
        public HostProbe(uint processId)
        {
            _processId = processId;
            Interlocked.Exchange(ref _startedTicks, Stopwatch.GetTimestamp());
            Interlocked.Exchange(ref _lastAnswerTicks, 0);
        }

        public ProbeResult Tick()
        {
            var main = ResolveMainWindow();
            if (main == 0)
                return new ProbeResult { MainWindow = 0, MainWindowEnabled = true };

            uint uiThread = GetWindowThreadProcessId((IntPtr)main, out _);
            long lastPumpMs = SinceLastAnswer();
            if (Interlocked.CompareExchange(ref _probeInFlight, 1, 0) == 0
                && !SendMessageCallback((IntPtr)main, WM_NULL, IntPtr.Zero, IntPtr.Zero, Answered, UIntPtr.Zero))
                Interlocked.Exchange(ref _probeInFlight, 0);

            return new ProbeResult
            {
                MainWindow = main,
                MainWindowEnabled = IsWindowEnabled((IntPtr)main),
                LastPumpMs = lastPumpMs,
                Windows = Rank(ReadWindows(main, uiThread))
            };
        }

        /// <summary>
        /// Reads the candidate windows on a reader thread and waits at most
        /// <see cref="TextBudgetMs"/>. Reading text is a synchronous send,
        /// which does not time out inside one process while the owning
        /// thread is stuck, so a reader that overstays is abandoned and no
        /// second one starts until it returns.
        /// </summary>
        private List<WindowSighting> ReadWindows(long main, uint uiThread)
        {
            var windows = new List<WindowSighting>();
            if (Interlocked.CompareExchange(ref _reading, 1, 0) != 0) return windows;
            var reader = new Thread(() =>
            {
                try
                {
                    EnumerateDialogs((IntPtr)main, uiThread, windows);
                }
                finally
                {
                    Interlocked.Exchange(ref _reading, 0);
                }
            }) { IsBackground = true, Name = "RevitCliBridge.HostProbe.Reader" };
            reader.Start();
            return reader.Join(TextBudgetMs) ? windows : new List<WindowSighting>();
        }

        /// <summary>
        /// Two passes, because reading text is the expensive half. The
        /// first pass collects every candidate with its title, which never
        /// waits. The second reads the children inside the budget, native
        /// dialogs first, so a WinForms content pane on top of a dialog
        /// cannot spend the budget before the dialog's buttons are read.
        /// A candidate that got no reading still counts with its title.
        /// </summary>
        private void EnumerateDialogs(IntPtr main, uint uiThread, List<WindowSighting> windows)
        {
            var candidates = new List<(IntPtr Hwnd, string ClassName, string Title)>();
            EnumWindows((hwnd, _) =>
            {
                if (hwnd == main) return true;
                if (GetWindowThreadProcessId(hwnd, out uint pid) != uiThread || pid != _processId) return true;
                if (!IsWindowVisible(hwnd) || !IsWindowEnabled(hwnd)) return true;
                if (!GetWindowRect(hwnd, out RECT rect)) return true;
                if (rect.Right - rect.Left < MinDialogWidth || rect.Bottom - rect.Top < MinDialogHeight) return true;

                var title = new StringBuilder(256);
                GetWindowText(hwnd, title, title.Capacity);
                if (IsOwnedBySettingsWindow(hwnd, title)) return true;
                var className = new StringBuilder(256);
                GetClassName(hwnd, className, className.Capacity);
                candidates.Add((hwnd, className.ToString(), title.ToString()));
                return true;
            }, IntPtr.Zero);

            var budget = Stopwatch.StartNew();
            foreach (var candidate in candidates.OrderByDescending(c => c.ClassName == "#32770"))
            {
                var texts = new List<string>();
                var buttons = new List<string>();
                if (budget.ElapsedMilliseconds <= TextBudgetMs) ReadChildren(candidate.Hwnd, texts, buttons, budget);
                var text = Longest(texts);
                if (candidate.Title.Length == 0 && text.Length == 0 && buttons.Count == 0) continue;
                windows.Add(new WindowSighting(candidate.Hwnd.ToInt64(), candidate.ClassName, candidate.Title, text, buttons));
            }
        }

        private static long SinceLastAnswer()
        {
            while (PeekMessageW(out _, IntPtr.Zero, 0, 0, PM_REMOVE)) { }
            long last = Interlocked.Read(ref _lastAnswerTicks);
            return (long)((Stopwatch.GetTimestamp() - (last == 0 ? _startedTicks : last)) * 1000.0 / Stopwatch.Frequency);
        }

        private static void OnAnswered(IntPtr hWnd, uint message, UIntPtr data, IntPtr result)
        {
            Interlocked.Exchange(ref _lastAnswerTicks, Stopwatch.GetTimestamp());
            Interlocked.Exchange(ref _probeInFlight, 0);
        }

        /// <summary>
        /// A Revit task dialog is two windows: a native frame that carries
        /// the title and the buttons, and a content pane placed beside it
        /// that carries the text. The frame comes first, so the tracker
        /// names a window that answers to a close, and it borrows the text
        /// of the first window that has one.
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
        /// owner, read again on every tick because Revit's main window
        /// does not exist when the bridge loads and its start page, a
        /// browser with its own thread, is the largest window until then.
        /// A minimized window is skipped, because its rectangle shrinks to
        /// nothing. The choice is logged whenever it changes.
        /// </summary>
        private long ResolveMainWindow()
        {
            long best = 0;
            long bestArea = 0;
            var bestClass = string.Empty;
            EnumWindows((hwnd, _) =>
            {
                if (GetWindowThreadProcessId(hwnd, out uint pid) == 0 || pid != _processId) return true;
                if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return true;
                if (!GetWindowRect(hwnd, out RECT rect)) return true;
                if (rect.Left <= MinimizedWindowLeft) return true;
                var className = new StringBuilder(256);
                GetClassName(hwnd, className, className.Capacity);
                if (className.ToString().StartsWith("Chrome_WidgetWin", StringComparison.Ordinal)) return true;
                long area = (long)Math.Max(0, rect.Right - rect.Left) * Math.Max(0, rect.Bottom - rect.Top);
                if (area > bestArea)
                {
                    bestArea = area;
                    best = hwnd.ToInt64();
                    bestClass = className.ToString();
                }
                return true;
            }, IntPtr.Zero);
            if (best != _mainWindow)
            {
                _mainWindow = best;
                CliLogger.Info("host_main_window", ("hwnd", best), ("class", bestClass));
            }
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

        private delegate void SendCallbackProc(IntPtr hWnd, uint message, UIntPtr data, IntPtr result);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr Hwnd;
            public uint Message;
            public IntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public int X;
            public int Y;
            public uint Private;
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

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SendMessageCallback(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam,
            SendCallbackProc callback, UIntPtr data);

        [DllImport("user32.dll")]
        private static extern bool PeekMessageW(out MSG message, IntPtr hWnd, uint min, uint max, uint remove);
    }
}
