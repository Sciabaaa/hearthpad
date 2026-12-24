// HearthpadStart.exe: the Windows shell while "Instant start" is on. It runs with normal rights, shows the
// Hearthpad screen at once, starts Hearthpad (through its task, so no UAC prompt) and loads the Windows
// desktop underneath. Built with the compiler that ships with Windows (C# 5): no newer syntax here.
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class Starter
{
    private const string Winlogon = @"Software\Microsoft\Windows NT\CurrentVersion\Winlogon";

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [STAThread]
    private static void Main()
    {
        // A desktop is already running: there is nothing to start.
        if (GetShellWindow() != IntPtr.Zero) return;

        var screen = new Form
        {
            FormBorderStyle = FormBorderStyle.None, BackColor = Color.Black, ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Bounds = Screen.PrimaryScreen.Bounds, TopMost = true
        };
        screen.Controls.Add(new Label
        {
            Text = "Hearthpad", ForeColor = Color.White, Font = new Font("Segoe UI Light", 48),
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter
        });

        string own = null;
        var started = DateTime.UtcNow;
        var timer = new Timer { Interval = 200 };
        timer.Tick += delegate
        {
            var seconds = (DateTime.UtcNow - started).TotalSeconds;
            var desktop = GetShellWindow() != IntPtr.Zero;
            if (own != null && (desktop || seconds > 15))
            {
                SetShell(own);
                own = null;
            }
            if ((own == null && desktop && HearthpadShown()) || seconds > 30) screen.Close();
        };
        screen.Shown += delegate
        {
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

    private static bool HearthpadShown()
    {
        foreach (var process in Process.GetProcessesByName("Hearthpad"))
            if (process.MainWindowHandle != IntPtr.Zero) return true;
        return false;
    }

    private static void Run(string file, string arguments)
    {
        try { Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true }); }
        catch (Exception) { }
    }
}
