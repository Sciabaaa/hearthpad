using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ConsoleUI.Shell;

internal sealed record AppUpdate(string Name, string Id, string Current, string Available);
internal sealed record GpuInfo(string Name, string Version, string Date);

/// <summary>App updates through winget, and what Windows knows about the graphics driver.</summary>
internal static class Maintenance
{
    private static (int Code, string Text) Winget(TimeSpan limit, params string[] arguments)
    {
        var info = new ProcessStartInfo("winget.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("winget did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit((int)limit.TotalMilliseconds))
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            throw new TimeoutException("winget took too long.");
        }
        return (process.ExitCode, output.Result + errors.Result);
    }

    public static (bool Ok, List<AppUpdate> Updates, string Message) ListUpdates()
    {
        var list = new List<AppUpdate>();
        try
        {
            var (_, text) = Winget(TimeSpan.FromMinutes(3), "upgrade", "--accept-source-agreements", "--disable-interactivity");
            // Progress spinners are redrawn with \r: keep what is after the last one on each line.
            var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.Contains('\r') ? l[(l.LastIndexOf('\r') + 1)..] : l).ToList();
            var dashes = lines.FindIndex(l => l.Length > 20 && l.All(c => c == '-'));
            if (dashes < 1) return (true, list, ""); // no table: nothing to update
            var header = lines[dashes - 1];
            // Columns are separated by 2+ spaces; the language of the headers does not matter.
            var starts = Regex.Matches(header, @"\S+(?: \S+)*").Select(m => m.Index).ToList();
            if (starts.Count < 4) return (false, list, "winget answered in a format Hearthpad does not know.");
            for (var i = dashes + 1; i < lines.Count; i++)
            {
                var line = lines[i];
                if (line.Trim().Length == 0) break;
                if (line.Length <= starts[3]) continue;
                string Cut(int from, int to) => line.Length <= from ? "" : line[from..Math.Min(to, line.Length)].Trim();
                var id = Cut(starts[1], starts[2]);
                if (id.Length == 0 || id.Contains(' ')) continue;
                list.Add(new AppUpdate(Cut(0, starts[1]), id, Cut(starts[2], starts[3]), Cut(starts[3], starts.Count > 4 ? starts[4] : int.MaxValue)));
            }
            return (true, list, "");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception)
        {
            return (false, list, "winget was not found on this PC (it comes with Windows 11 as \"App Installer\").");
        }
        catch (Exception e)
        {
            return (false, list, e.Message);
        }
    }

    public static (bool Ok, string Message) Upgrade(string id)
    {
        try
        {
            var (code, text) = Winget(TimeSpan.FromMinutes(30), "upgrade", "--id", id, "--exact", "--silent",
                "--accept-package-agreements", "--accept-source-agreements", "--disable-interactivity");
            if (code == 0) return (true, "");
            var tail = string.Join("\n", text.Replace("\r", "").Split('\n').Where(l => l.Trim().Length > 3).TakeLast(3));
            return (false, tail.Length > 0 ? tail : $"winget stopped with code {code}.");
        }
        catch (Exception e)
        {
            return (false, e.Message);
        }
    }

    public static List<GpuInfo> Gpus()
    {
        var list = new List<GpuInfo>();
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            foreach (var name in cls?.GetSubKeyNames() ?? [])
            {
                if (name.Length == 0 || !name.All(char.IsDigit)) continue;
                using var key = cls!.OpenSubKey(name);
                if (key?.GetValue("DriverDesc") is not string desc || string.IsNullOrWhiteSpace(desc)) continue;
                list.Add(new GpuInfo(desc, key.GetValue("DriverVersion") as string ?? "", key.GetValue("DriverDate") as string ?? ""));
            }
        }
        catch { }
        return list;
    }

    /// <summary>The maker's driver page for a graphics card name, or null if the maker is not known.</summary>
    public static (string Maker, string Url)? Maker(string gpuName)
    {
        var n = gpuName.ToLowerInvariant();
        if (n.Contains("nvidia") || n.Contains("geforce")) return ("NVIDIA", "https://www.nvidia.com/Download/index.aspx");
        if (n.Contains("amd") || n.Contains("radeon")) return ("AMD", "https://www.amd.com/en/support/download/drivers.html");
        if (n.Contains("intel")) return ("Intel", "https://www.intel.com/content/www/us/en/download-center/home.html");
        return null;
    }
}
