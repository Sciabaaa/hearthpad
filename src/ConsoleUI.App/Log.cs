using System.IO;

namespace ConsoleUI.Shell;

/// <summary>A small text log of errors in %LOCALAPPDATA%\Hearthpad\log.txt (kept under 512 KB). Nothing is sent anywhere.</summary>
internal static class Log
{
    private static readonly object Gate = new();
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Hearthpad");
    public static readonly string FilePath = Path.Combine(Folder, "log.txt");

    public static void Write(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 512 * 1024) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {text}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
