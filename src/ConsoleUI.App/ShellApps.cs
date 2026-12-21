using System.Runtime.InteropServices;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

/// <summary>Reads the Start menu (desktop and Store apps). Must run on an STA thread.</summary>
internal static class ShellApps
{
    public static List<StartApp> List()
    {
        var type = Type.GetTypeFromProgID("Shell.Application")
            ?? throw new InvalidOperationException("Windows Shell is not available.");
        dynamic shell = Activator.CreateInstance(type)!;
        var apps = new List<StartApp>();
        try
        {
            dynamic folder = shell.NameSpace("shell:AppsFolder");
            foreach (dynamic item in folder.Items())
            {
                string name = item.Name;
                string id = item.Path;
                if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(id))
                    apps.Add(new StartApp(id, name));
            }
        }
        finally
        {
            Marshal.FinalReleaseComObject(shell);
        }
        return apps;
    }
}
