using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ConsoleUI.Shell;

/// <summary>
/// Console mode: Windows keeps running underneath (explorer stays the shell, so Store apps work) but taskbar,
/// desktop icons, wallpaper and notifications are hidden while Hearthpad is not minimized. What was there before
/// is saved first and comes back when the mode is off, Hearthpad is minimized or closed, or it crashes.
/// </summary>
internal static class ConsoleMode
{
    private sealed class State
    {
        public bool HadStartup { get; set; }
        public string Wallpaper { get; set; } = "";
        public string Background { get; set; } = "0 0 0";
        public bool AutoHide { get; set; }
        public bool Icons { get; set; } = true;
        public int? Toast { get; set; }
        public Dictionary<string, int?>? Quiet { get; set; }
        public Dictionary<string, string?>? QuietText { get; set; }
    }

    private const string ColorsKey = @"Control Panel\Colors";
    private const string ToastKey = @"Software\Microsoft\Windows\CurrentVersion\PushNotifications";
    private static readonly string StateFile = Path.Combine(Log.Folder, "console-mode.json");
    private static readonly object Gate = new();
    private static bool _watching, _ending;

    /// <summary>The mode is on exactly when the saved desktop exists.</summary>
    public static bool Enabled => File.Exists(StateFile);

    /// <param name="apply">False when the caller is about to exit: the app hides the desktop when it starts.</param>
    public static (bool Ok, string Message) Set(bool on, bool apply = true)
    {
        lock (Gate)
        {
            if (on == Enabled) return (true, "");
            if (on)
            {
                var state = Capture();
                var task = SystemControl.SetStartup(true);
                if (!task.Ok) return task;
                Directory.CreateDirectory(Log.Folder);
                File.WriteAllText(StateFile, JsonSerializer.Serialize(state));
                if (state.Quiet is { } numbers && state.QuietText is { } texts) QuietWindows.Apply(numbers, texts);
                if (apply) Apply();
                return (true, "");
            }
            var old = Load();
            BootShell.Set(false);
            Restore();
            QuietWindows.Restore(old?.Quiet, old?.QuietText);
            File.Delete(StateFile);
            return old is { HadStartup: false } ? SystemControl.SetStartup(false) : (true, "");
        }
    }

    /// <summary>Called once by the app: follows the window and keeps the desktop hidden.</summary>
    public static void Attach(Window window)
    {
        var ticks = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            ticks++;
            if (!Enabled || window.WindowState == WindowState.Minimized) return;
            Try(Apply);
            // Right after sign-in other things can take the focus, and the controller is read only in front.
            if (ticks <= 10 && !window.IsActive) window.Activate();
        };
        timer.Start();
        window.StateChanged += (_, _) =>
        {
            if (!Enabled) return;
            Try(window.WindowState == WindowState.Minimized ? Restore : Apply);
        };
        window.Closed += (_, _) => { timer.Stop(); if (!_ending && Enabled) Try(Restore); };
        if (Enabled) Try(Apply);
    }

    /// <summary>Windows is shutting down or signing out: leave things as they are, so the next sign-in starts clean.</summary>
    public static void SessionEnding() => _ending = true;

    /// <summary>A second copy of Hearthpad that only waits: if the first one dies, the desktop comes back.</summary>
    public static void Watch(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            process.WaitForExit();
        }
        catch (ArgumentException) { }
        if (GetSystemMetrics(0x2000) == 0 && Enabled) Try(Restore);
    }

    private static void StartWatcher()
    {
        if (_watching || Environment.ProcessPath is not { } path) return;
        var info = new ProcessStartInfo(path) { UseShellExecute = false };
        info.ArgumentList.Add("--watch");
        info.ArgumentList.Add(Environment.ProcessId.ToString());
        Process.Start(info)?.Dispose();
        _watching = true;
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch (Exception e) { Log.Write("Console mode: " + e.Message); }
    }

    private static State? Load()
    {
        try { return JsonSerializer.Deserialize<State>(File.ReadAllText(StateFile)); }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    private static State Capture()
    {
        using var colors = Registry.CurrentUser.OpenSubKey(ColorsKey);
        using var toast = Registry.CurrentUser.OpenSubKey(ToastKey);
        var (numbers, texts) = QuietWindows.Capture();
        return new State
        {
            HadStartup = SystemControl.StartupEnabled(),
            Wallpaper = CurrentWallpaper(),
            Background = colors?.GetValue("Background") as string ?? "0 0 0",
            AutoHide = (SHAppBarMessage(4, ref Bar()) & 1) != 0,
            Icons = IconsShown() ?? true,
            Toast = toast?.GetValue("ToastEnabled") as int?,
            Quiet = numbers,
            QuietText = texts
        };
    }

    private static void Apply()
    {
        lock (Gate)
        {
            if (!Enabled) return;
            StartWatcher();
            if (CurrentWallpaper().Length > 0) SetWallpaper("");
            SetBackground("0 0 0");
            SetAutoHide(true);
            SetIcons(false);
            ShowTaskbars(false);
            using var toast = Registry.CurrentUser.CreateSubKey(ToastKey);
            if (toast.GetValue("ToastEnabled") is not 0) toast.SetValue("ToastEnabled", 0, RegistryValueKind.DWord);
        }
    }

    private static void Restore()
    {
        lock (Gate)
        {
            // With no readable file, fall back to a normal desktop.
            var state = Load() ?? new State();
            ShowTaskbars(true);
            SetAutoHide(state.AutoHide);
            SetIcons(state.Icons);
            SetBackground(state.Background);
            if (state.Wallpaper.Length > 0 && CurrentWallpaper().Length == 0) SetWallpaper(state.Wallpaper);
            using var toast = Registry.CurrentUser.CreateSubKey(ToastKey);
            if (state.Toast is { } value) toast.SetValue("ToastEnabled", value, RegistryValueKind.DWord);
            else toast.DeleteValue("ToastEnabled", false);
        }
    }

    // ---------- Wallpaper and background colour ----------

    private static string CurrentWallpaper()
    {
        var text = new StringBuilder(520);
        SystemParametersInfo(0x73, text.Capacity, text, 0);
        return text.ToString();
    }

    private static void SetWallpaper(string path) => SystemParametersInfo(0x14, 0, new StringBuilder(path, 520), 3);

    private static void SetBackground(string rgb)
    {
        using var colors = Registry.CurrentUser.CreateSubKey(ColorsKey);
        if (colors.GetValue("Background") as string == rgb) return;
        var parts = rgb.Split(' ');
        if (parts.Length != 3 || !byte.TryParse(parts[0], out var r) || !byte.TryParse(parts[1], out var g) || !byte.TryParse(parts[2], out var b)) return;
        colors.SetValue("Background", rgb);
        SetSysColors(1, [1], [r | g << 8 | b << 16]);
    }

    // ---------- Desktop icons ----------

    private static IntPtr DesktopView()
    {
        var view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        var worker = IntPtr.Zero;
        while (view == IntPtr.Zero && (worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            view = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
        return view;
    }

    private static bool? IconsShown()
    {
        var list = FindWindowEx(DesktopView(), IntPtr.Zero, "SysListView32", null);
        return list == IntPtr.Zero ? null : IsWindowVisible(list);
    }

    private static void SetIcons(bool shown)
    {
        // 0x7402 is the desktop's own "Show desktop icons" switch, so Windows remembers it.
        if (IconsShown() is { } now && now != shown) SendMessageTimeout(DesktopView(), 0x111, 0x7402, 0, 2, 2000, out _);
    }

    // ---------- Taskbar ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public IntPtr Window;
        public int Message;
        public int Edge;
        public int Left, Top, Right, Bottom;
        public IntPtr Param;
    }

    private static AppBarData _bar;

    private static ref AppBarData Bar()
    {
        _bar = new AppBarData { Size = Marshal.SizeOf<AppBarData>(), Window = FindWindow("Shell_TrayWnd", null) };
        return ref _bar;
    }

    private static void SetAutoHide(bool on)
    {
        if (((SHAppBarMessage(4, ref Bar()) & 1) != 0) == on) return;
        ref var bar = ref Bar();
        bar.Param = on ? 1 : 2;
        SHAppBarMessage(10, ref bar);
    }

    private static void ShowTaskbars(bool show)
    {
        Show(FindWindow("Shell_TrayWnd", null));
        var other = IntPtr.Zero;
        while ((other = FindWindowEx(IntPtr.Zero, other, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) Show(other);

        void Show(IntPtr window)
        {
            if (window != IntPtr.Zero && IsWindowVisible(window) != show) ShowWindow(window, show ? 8 : 0);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string name, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string name, string? title);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr window, int message, nint wParam, nint lParam, int flags, int timeout, out nint result);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool SetSysColors(int count, int[] elements, int[] colors);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SystemParametersInfo(int action, int parameter, StringBuilder value, int flags);
    [DllImport("shell32.dll")] private static extern nint SHAppBarMessage(int message, ref AppBarData data);
}
