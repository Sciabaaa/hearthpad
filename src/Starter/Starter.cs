// HearthpadStart.exe: the Windows shell while "Instant start" is on. It runs with normal rights, shows the
// Hearthpad screen at once, starts Hearthpad (through its task, so no UAC prompt) and loads the Windows
// desktop underneath. Built with the compiler that ships with Windows (C# 5): no newer syntax here.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Starter
{
    private const string Winlogon = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr window);

    [STAThread]
    private static void Main()
    {
        // A desktop is already running: there is nothing to start.
        if (GetShellWindow() != IntPtr.Zero) return;

        SetProcessDPIAware();
        var screen = new Splash();

        string own = null;
        var ready = DateTime.MaxValue;
        var fading = DateTime.MaxValue;
        var app = IntPtr.Zero;
        var started = DateTime.UtcNow;
        var ticks = 0;
        var timer = new Timer { Interval = 30 };
        timer.Tick += delegate
        {
            var now = DateTime.UtcNow;
            var seconds = (now - started).TotalSeconds;
            screen.Animate(seconds);

            if (fading != DateTime.MaxValue)
            {
                var left = 1 - (now - fading).TotalSeconds / 0.4;
                if (left > 0) { screen.Opacity = left; return; }
                // The controller is read only by the window in front: hand it over to Hearthpad.
                if (app != IntPtr.Zero) SetForegroundWindow(app);
                screen.Close();
                return;
            }
            if (++ticks % 7 != 0) return;

            var desktop = GetShellWindow() != IntPtr.Zero;
            if (own != null && (desktop || seconds > 15))
            {
                SetShell(own);
                own = null;
            }
            if (app == IntPtr.Zero)
            {
                app = HearthpadWindow();
                if (app != IntPtr.Zero) ready = now;
            }
            // A moment more, so the app has drawn its first screen before this one fades away.
            var done = own == null && desktop && app != IntPtr.Zero && (now - ready).TotalSeconds > 1.2;
            if (done || seconds > 30) fading = now;
        };
        screen.Shown += delegate
        {
            Cursor.Hide();
            screen.Refresh();
            Run("schtasks.exe", "/run /tn Hearthpad");
            // Explorer becomes the desktop only if it is the registered shell while it starts.
            using (var key = Registry.CurrentUser.OpenSubKey(Winlogon))
                own = key == null ? null : key.GetValue("Shell") as string;
            if (own != null) SetShell("explorer.exe");
            Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "");
            timer.Start();
        };

        try { Application.Run(screen); }
        finally
        {
            if (own != null) SetShell(own);
            // Never leave the person with a black screen and no desktop.
            if (GetShellWindow() == IntPtr.Zero) Run("explorer.exe", "");
        }
    }

    private static void SetShell(string value)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(Winlogon))
            key.SetValue("Shell", value);
    }

    private static IntPtr HearthpadWindow()
    {
        foreach (var process in Process.GetProcessesByName("Hearthpad"))
            if (process.MainWindowHandle != IntPtr.Zero) return process.MainWindowHandle;
        return IntPtr.Zero;
    }

    private static void Run(string file, string arguments)
    {
        try { Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true }); }
        catch (Exception) { }
    }
}
