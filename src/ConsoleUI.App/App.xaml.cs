using System.Windows;
using System.Windows.Threading;

namespace ConsoleUI.Shell;

public partial class App : Application
{
    private Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _single = new Mutex(true, "Hearthpad.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }
        DispatcherUnhandledException += OnError;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => Log.Write("Crash: " + args.ExceptionObject);
        new MainWindow().Show();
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
