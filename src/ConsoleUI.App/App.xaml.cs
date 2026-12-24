using System.Windows;
using System.Windows.Threading;

namespace ConsoleUI.Shell;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (RunHelper(e.Args))
        {
            Shutdown();
            return;
        }
        _single = new Mutex(true, "Hearthpad.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }
        DispatcherUnhandledException += OnError;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Write("Crash: " + args.ExceptionObject);
        var window = new MainWindow();
        window.Show();
        ConsoleMode.Attach(window);
        QuietStart.Attach(window);
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        ConsoleMode.SessionEnding();
        base.OnSessionEnding(e);
    }

    /// <summary>Jobs without a window: the desktop watcher, the emergency restore and the uninstall clean-up.</summary>
    private static bool RunHelper(string[] args)
    {
        try
        {
            switch (args)
            {
                case ["--watch", var id] when int.TryParse(id, out var number):
                    ConsoleMode.Watch(number);
                    return true;
                case ["--console-on", .. var more]:
                    // Used by build.ps1 to put back what it switched off.
                    var result = ConsoleMode.Set(true, false);
                    if (result.Ok && more.Contains("--instant")) result = BootShell.Set(true);
                    if (!result.Ok) Log.Write("Helper: " + result.Message);
                    return true;
                case ["--restore-desktop"]:
                    ConsoleMode.Set(false);
                    return true;
                case ["--uninstall-cleanup"]:
                    ConsoleMode.Set(false);
                    AutoLogon.Undo();
                    return true;
                default:
                    return false;
            }
        }
        catch (Exception e)
        {
            Log.Write("Helper: " + e.Message);
            return true;
        }
    }

    private void OnError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // If the window never appeared there is nowhere to show the message: let the app close.
        if (MainWindow is not Shell.MainWindow { IsLoaded: true } window) return;
        Log.Write("Error: " + e.Exception);
        e.Handled = true;
        window.ShowError("Something went wrong", e.Exception.Message + "\nYou can keep using Hearthpad.");
    }
}
