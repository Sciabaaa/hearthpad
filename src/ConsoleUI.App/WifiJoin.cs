using System.Diagnostics;
using System.IO;
using System.Security;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

/// <summary>Joins a Wi-Fi network that is not saved yet: writes a temporary profile, adds it with netsh and connects.</summary>
internal static class WifiJoin
{
    public static Task<(bool Ok, string Message)> JoinAsync(string ssid, string password, bool hidden) =>
        Task.Run(() => Join(ssid.Trim(), password, hidden));

    private static (bool Ok, string Message) Join(string ssid, string password, bool hidden)
    {
        if (ssid.Length == 0) return (false, "The network name is empty.");
        // No password = open network. Otherwise try WPA2 first, then WPA3.
        string[] modes = password.Length == 0 ? ["open"] : ["WPA2PSK", "WPA3SAE"];
        var last = "Windows could not connect. Check the password and that the network is in range.";
        // A profile that was already saved under this name is the user's: it is never deleted here.
        var existed = Run("wlan", "show", "profile", "name=" + ssid).Code == 0;
        foreach (var mode in modes)
        {
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(file, Profile(ssid, password, mode, hidden));
                var add = Run("wlan", "add", "profile", "filename=" + file);
                if (add.Code != 0) { last = add.Text.Trim(); continue; }
            }
            finally
            {
                try { File.Delete(file); } catch (IOException) { }
            }
            Run("wlan", "connect", "name=" + ssid, "ssid=" + ssid);
            for (var i = 0; i < 16; i++)
            {
                Thread.Sleep(500);
                if (Netsh.ConnectedSsid(Run("wlan", "show", "interfaces").Text) == ssid) return (true, "");
            }
            if (!existed) Run("wlan", "delete", "profile", "name=" + ssid); // it did not work: do not leave a broken profile
        }
        return (false, last);
    }

    private static string Profile(string ssid, string password, string mode, bool hidden)
    {
        var name = SecurityElement.Escape(ssid);
        var security = mode == "open"
            ? "<authEncryption><authentication>open</authentication><encryption>none</encryption><useOneX>false</useOneX></authEncryption>"
            : $"<authEncryption><authentication>{mode}</authentication><encryption>AES</encryption><useOneX>false</useOneX></authEncryption>"
              + $"<sharedKey><keyType>passPhrase</keyType><protected>false</protected><keyMaterial>{SecurityElement.Escape(password)}</keyMaterial></sharedKey>";
        return $"""
            <?xml version="1.0"?>
            <WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1">
              <name>{name}</name>
              <SSIDConfig><SSID><name>{name}</name></SSID><nonBroadcast>{(hidden ? "true" : "false")}</nonBroadcast></SSIDConfig>
              <connectionType>ESS</connectionType>
              <connectionMode>auto</connectionMode>
              <MSM><security>{security}</security></MSM>
            </WLANProfile>
            """;
    }

    private static (int Code, string Text) Run(params string[] arguments)
    {
        var info = new ProcessStartInfo("netsh.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        using var process = Process.Start(info);
        if (process is null) return (-1, "netsh could not start.");
        var text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(15000);
        return (process.HasExited ? process.ExitCode : -1, text);
    }
}
