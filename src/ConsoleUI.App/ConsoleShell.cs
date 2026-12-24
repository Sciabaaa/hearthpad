using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace ConsoleUI.Shell;

/// <summary>
/// Starts things with normal rights. With the desktop running, explorer.exe does it. In console mode there is no
/// desktop: the request is written to a file that the console shell script (not elevated) reads and runs.
/// </summary>
internal static class ConsoleShell
{
    private static readonly string RequestFile = Path.Combine(Log.Folder, "launch.txt");

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    /// <summary>True when no Windows desktop is running.</summary>
    public static bool Active => GetShellWindow() == IntPtr.Zero;

    public static void Open(string target)
    {
        QuietStart.Stop();
        if (Active) Send(target);
        else Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = false })?.Dispose();
    }

    public static void OpenDesktop() => Send("desktop:");

    private static void Send(string target)
    {
        Directory.CreateDirectory(Log.Folder);
        File.WriteAllText(RequestFile + ".tmp", target);
        File.Move(RequestFile + ".tmp", RequestFile, true);
        // The script deletes the file as soon as it takes the request.
        for (var i = 0; i < 30; i++)
        {
            if (!File.Exists(RequestFile)) return;
            Thread.Sleep(100);
        }
        File.Delete(RequestFile);
        throw new InvalidOperationException("The console shell script is not answering.");
    }
}
