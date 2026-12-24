using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ConsoleUI.Shell;

/// <summary>
/// For a while after sign-in, programs that start with Windows open their windows on top of everything. In console
/// mode Hearthpad stays above them and minimizes the ones that take its place: they keep running. It ends after
/// 90 seconds, or as soon as the person opens something.
/// </summary>
internal static class QuietStart
{
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(90);

    // Windows the person must be able to use, and our own start screen.
    private static readonly HashSet<string> Keep = new(StringComparer.OrdinalIgnoreCase)
        { "HearthpadStart", "TextInputHost", "consent", "LogonUI", "CredentialUIBroker" };

    private static volatile bool _running;

    public static bool Running => _running;

    public static void Stop() => _running = false;

    public static void Attach(Window window)
    {
        if (!ConsoleMode.Enabled || !JustSignedIn()) return;
        _running = true;
        window.Topmost = true;
        var clock = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) =>
        {
            if (!_running || clock.Elapsed > Length || window.WindowState == WindowState.Minimized || !ConsoleMode.Enabled)
            {
                timer.Stop();
                _running = false;
                window.Topmost = false;
                return;
            }
            try { PutAway(window); }
            catch (Exception e) { Log.Write("Quiet start: " + e.Message); }
        };
        timer.Start();
    }

    /// <summary>True when the desktop is not up yet, or came up less than a minute ago.</summary>
    private static bool JustSignedIn()
    {
        try
        {
            using var me = Process.GetCurrentProcess();
            var oldest = DateTime.MaxValue;
            foreach (var explorer in Process.GetProcessesByName("explorer"))
                using (explorer)
                    if (explorer.SessionId == me.SessionId && explorer.StartTime < oldest) oldest = explorer.StartTime;
            return oldest == DateTime.MaxValue || DateTime.Now - oldest < TimeSpan.FromSeconds(60);
        }
        catch (Exception e)
        {
            Log.Write("Quiet start: " + e.Message);
            return false;
        }
    }

    private static void PutAway(Window window)
    {
        var front = GetForegroundWindow();
        var own = new WindowInteropHelper(window).Handle;
        if (front == own) return;
        if (front != IntPtr.Zero)
        {
            GetWindowThreadProcessId(front, out var id);
            if (id == Environment.ProcessId) return;
            string name;
            try
            {
                using var process = Process.GetProcessById((int)id);
                name = process.ProcessName;
            }
            catch (ArgumentException) { return; }
            if (Keep.Contains(name)) return;

            var text = new char[64];
            var kind = new string(text, 0, GetClassName(front, text, text.Length));
            // The desktop and the taskbar only need to lose the focus.
            if (kind is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") && IsWindowVisible(front))
                ShowWindow(front, 6);
        }
        Focus(own);
    }

    /// <summary>Windows lets only the program in front hand over the focus: join it for a moment.</summary>
    private static void Focus(IntPtr window)
    {
        var front = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var mine = GetCurrentThreadId();
        var joined = front != 0 && front != mine && AttachThreadInput(mine, front, true);
        SetForegroundWindow(window);
        if (joined) AttachThreadInput(mine, front, false);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] private static extern int GetClassName(IntPtr window, [Out] char[] name, int length);
}
