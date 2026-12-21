using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

/// <summary>One update that Windows Update offers: Kind is "Windows" or "Driver".</summary>
internal sealed record UpdateEntry(string Kind, string Title, string Kb, long Size, bool Reboot, string Severity,
    string Description, string Maker, string Model, string Date, string Class, string Id);

/// <summary>One line of the Windows Update history. Result: 2 installed, 3 installed with errors, 4 failed, 5 stopped.</summary>
internal sealed record HistoryEntry(string Title, DateTime When, int Result);

/// <summary>A driver that is installed now.</summary>
internal sealed record DriverEntry(string Name, string Maker, string Version, DateTime? Date, string Class);

/// <summary>What can be read in a few seconds: history, installed drivers, a restart waiting.</summary>
internal sealed record LocalInfo(List<HistoryEntry> History, List<DriverEntry> Drivers, bool Reboot, List<string> Problems);

/// <summary>Where an installation is: Stage is restore, search, download or install.</summary>
internal sealed record InstallProgress(string Stage, int Index, int Total, string Title);

/// <summary>The outcome of one update. Result: 2 installed, 3 installed with warnings, 4 failed, 5 stopped.</summary>
internal sealed record InstallResult(string Title, int Result, bool Reboot, string Message);

/// <summary>The outcome of an installation. Restore is "ok", empty (none asked) or the reason there is no restore point.</summary>
internal sealed record InstallReport(List<InstallResult> Results, bool Reboot, string Restore, List<string> Problems);

/// <summary>The result of asking Windows Update what is missing.</summary>
internal sealed record SearchInfo(List<UpdateEntry> Updates, DateTime At, List<string> Problems);

/// <summary>
/// Reads the state of Windows Update and of the installed drivers through the Windows Update Agent
/// (run in a hidden PowerShell). This step only reads: nothing is downloaded or installed, and no
/// administrator rights are needed. Installing needs them: Hearthpad runs as administrator. Hearthpad itself sends
/// nothing anywhere; Windows Update is asked, and downloads, by Windows as it does on its own.
/// </summary>
internal static class Updates
{
    private const string Prelude = """
        $ErrorActionPreference = 'Stop'
        function Emit($o) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $o -Depth 6 -Compress))) }
        """;

    private const string LocalScript = Prelude + """

        $out = @{ history = @(); drivers = @(); reboot = $false; problems = @() }
        try {
            $session = New-Object -ComObject Microsoft.Update.Session
            $searcher = $session.CreateUpdateSearcher()
            $count = [int]$searcher.GetTotalHistoryCount()
            $take = [Math]::Min($count, 40)
            $h = @()
            if ($take -gt 0) {
                foreach ($e in $searcher.QueryHistory(0, $take)) {
                    if ([int]$e.Operation -ne 1) { continue }
                    $h += @{ title = [string]$e.Title; when = ([datetime]$e.Date).ToUniversalTime().ToString('o'); result = [int]$e.ResultCode }
                }
            }
            $out.history = @($h)
        } catch { $out.problems += ('History: ' + $_.Exception.Message) }
        try {
            $classes = 'DISPLAY', 'NET', 'MEDIA', 'BLUETOOTH'
            $found = Get-CimInstance Win32_PnPSignedDriver | Where-Object { $classes -contains $_.DeviceClass -and $_.DeviceName -and $_.DriverVersion }
            $seen = @{}
            $list = @()
            foreach ($x in $found) {
                $key = [string]$x.DeviceName + '|' + [string]$x.DriverVersion
                if ($seen[$key]) { continue }
                $seen[$key] = $true
                $date = ''
                if ($x.DriverDate) { $date = ([datetime]$x.DriverDate).ToString('yyyy-MM-dd') }
                $list += @{ name = [string]$x.DeviceName; maker = [string]$x.Manufacturer; version = [string]$x.DriverVersion; date = $date; class = [string]$x.DeviceClass }
            }
            $out.drivers = @($list)
        } catch { $out.problems += ('Drivers: ' + $_.Exception.Message) }
        try { $out.reboot = [bool]((New-Object -ComObject Microsoft.Update.SystemInfo).RebootRequired) } catch { }
        Emit $out
        """;

    private const string SearchScript = Prelude + """

        $out = @{ updates = @(); problems = @() }
        try {
            $session = New-Object -ComObject Microsoft.Update.Session
            $searcher = $session.CreateUpdateSearcher()
            $result = $searcher.Search('IsInstalled=0 and IsHidden=0')
            $list = @()
            foreach ($u in $result.Updates) {
                $isDriver = ([int]$u.Type -eq 2)
                $kb = (@($u.KBArticleIDs) -join ', ')
                $desc = [string]$u.Description
                if ($desc.Length -gt 700) { $desc = $desc.Substring(0, 700) + '...' }
                $item = @{
                    kind = $(if ($isDriver) { 'Driver' } else { 'Windows' }); title = [string]$u.Title; kb = $kb
                    size = [double]$u.MaxDownloadSize; reboot = ([int]$u.InstallationBehavior.RebootBehavior -ne 0)
                    severity = [string]$u.MsrcSeverity; description = $desc; maker = ''; model = ''; date = ''; class = ''; id = [string]$u.Identity.UpdateID
                }
                if ($isDriver) {
                    try {
                        $item.maker = [string]$u.DriverManufacturer
                        $item.model = [string]$u.DriverModel
                        $item.class = [string]$u.DriverClass
                        $item.date = ([datetime]$u.DriverVerDate).ToString('yyyy-MM-dd')
                    } catch { }
                }
                $list += $item
            }
            $out.updates = @($list)
        } catch { $out.problems += ('Windows Update: ' + $_.Exception.Message) }
        Emit $out
        """;

    // {IDS} is a list of update identifiers (GUIDs that Hearthpad checked), {RESTORE} is $true or $false.
    // Progress lines: P|stage|index|total|title in base64. The last line: R|result in base64.
    private const string InstallScript = """
        $ErrorActionPreference = 'Stop'
        function B64($t) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string]$t)) }
        function Say($stage, $i, $n, $title) { Write-Output ('P|' + $stage + '|' + $i + '|' + $n + '|' + (B64 $title)) }
        $ids = @({IDS})
        $out = @{ results = @(); restore = ''; reboot = $false; problems = @() }
        try {
            if ({RESTORE}) {
                Say 'restore' 0 0 'Restore point'
                try {
                    Checkpoint-Computer -Description 'Hearthpad: before driver updates' -RestorePointType MODIFY_SETTINGS -ErrorAction Stop
                    $out.restore = 'ok'
                } catch { $out.restore = $_.Exception.Message }
            }
            Say 'search' 0 0 'Looking for the updates'
            $session = New-Object -ComObject Microsoft.Update.Session
            $searcher = $session.CreateUpdateSearcher()
            $found = $searcher.Search('IsInstalled=0 and IsHidden=0')
            $todo = @()
            foreach ($u in $found.Updates) { if ($ids -contains [string]$u.Identity.UpdateID) { $todo += $u } }
            $n = $todo.Count
            $i = 0
            foreach ($u in $todo) {
                $i++
                $title = [string]$u.Title
                $one = @{ title = $title; result = 4; reboot = $false; message = '' }
                try {
                    if (-not $u.EulaAccepted) { $u.AcceptEula() }
                    $c = New-Object -ComObject Microsoft.Update.UpdateColl
                    [void]$c.Add($u)
                    if (-not $u.IsDownloaded) {
                        Say 'download' $i $n $title
                        $d = $session.CreateUpdateDownloader()
                        $d.Updates = $c
                        $dr = $d.Download()
                        if ([int]$dr.ResultCode -ne 2) { throw ('The download failed (code ' + [int]$dr.ResultCode + ').') }
                    }
                    Say 'install' $i $n $title
                    $inst = $session.CreateUpdateInstaller()
                    $inst.Updates = $c
                    $inst.AllowSourcePrompts = $false
                    $ir = $inst.Install()
                    $one.result = [int]$ir.ResultCode
                    $one.reboot = [bool]$ir.RebootRequired
                    if ($one.reboot) { $out.reboot = $true }
                    if ($one.result -ne 2 -and $one.result -ne 3) {
                        try { $one.message = ('Windows error 0x{0:X8}' -f [int]$ir.GetUpdateResult(0).HResult) } catch { $one.message = 'Windows could not install it.' }
                    }
                } catch { $one.message = $_.Exception.Message }
                $out.results += $one
            }
        } catch { $out.problems += $_.Exception.Message }
        Write-Output ('R|' + (B64 (ConvertTo-Json -InputObject $out -Depth 6 -Compress)))
        """;

    public static async Task<LocalInfo> ReadLocalAsync()
    {
        var root = await Connections.RunAsync(LocalScript, 60_000);
        var history = new List<HistoryEntry>();
        foreach (var e in Connections.Items(root, "history"))
            history.Add(new HistoryEntry(Connections.Text(e, "title"), ParseWhen(Connections.Text(e, "when")), (int)Number(e, "result")));
        var drivers = new List<DriverEntry>();
        foreach (var d in Connections.Items(root, "drivers"))
        {
            var name = Connections.Text(d, "name");
            if (name.Length > 0)
                drivers.Add(new DriverEntry(name, Connections.Text(d, "maker"), Connections.Text(d, "version"), ParseDay(Connections.Text(d, "date")), Connections.Text(d, "class")));
        }
        var reboot = root.TryGetProperty("reboot", out var r) && r.ValueKind == JsonValueKind.True;
        return new LocalInfo(history.OrderByDescending(h => h.When).ToList(), drivers, reboot, Problems(root));
    }

    public static async Task<SearchInfo> SearchAsync()
    {
        var root = await Connections.RunAsync(SearchScript, 240_000);
        var updates = new List<UpdateEntry>();
        foreach (var u in Connections.Items(root, "updates"))
        {
            var title = Connections.Text(u, "title");
            if (title.Length == 0) continue;
            updates.Add(new UpdateEntry(
                Connections.Text(u, "kind"), title, Connections.Text(u, "kb"), (long)Number(u, "size"),
                u.TryGetProperty("reboot", out var r) && r.ValueKind == JsonValueKind.True, Connections.Text(u, "severity"),
                Connections.Text(u, "description"), Connections.Text(u, "maker"), Connections.Text(u, "model"),
                Connections.Text(u, "date"), Connections.Text(u, "class"), Connections.Text(u, "id")));
        }
        return new SearchInfo(updates, DateTime.Now, Problems(root));
    }

    /// <summary>Downloads and installs the given updates one by one, reporting where it is. Needs administrator rights.</summary>
    public static async Task<InstallReport> InstallAsync(IReadOnlyList<UpdateEntry> items, bool restorePoint, Action<InstallProgress> onProgress)
    {
        var ids = items.Select(i => Guid.TryParse(i.Id, out var g) ? "'" + g + "'" : "").Where(i => i.Length > 0).Distinct().ToList();
        if (ids.Count == 0) return new InstallReport([], false, "", ["Windows Update gave no identifier for this update."]);
        var script = InstallScript.Replace("{IDS}", string.Join(",", ids)).Replace("{RESTORE}", restorePoint ? "$true" : "$false");
        var root = await RunStreamAsync(script, 3 * 60 * 60 * 1000, line =>
        {
            var p = line.Split('|');
            if (p.Length >= 5 && int.TryParse(p[2], out var index) && int.TryParse(p[3], out var total))
                onProgress(new InstallProgress(p[1], index, total, Decode(p[4])));
        });
        var results = new List<InstallResult>();
        foreach (var r in Connections.Items(root, "results"))
            results.Add(new InstallResult(Connections.Text(r, "title"), (int)Number(r, "result"),
                r.TryGetProperty("reboot", out var b) && b.ValueKind == JsonValueKind.True, Connections.Text(r, "message")));
        var reboot = root.TryGetProperty("reboot", out var rb) && rb.ValueKind == JsonValueKind.True;
        return new InstallReport(results, reboot, Connections.Text(root, "restore"), Problems(root));
    }

    /// <summary>Restarts the PC in a few seconds (the person has just agreed, inside Hearthpad).</summary>
    public static void Restart() =>
        Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 8 /c \"Hearthpad: restarting to finish the updates\"")
        { UseShellExecute = false, CreateNoWindow = true })?.Dispose();

    private static string Decode(string base64)
    {
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(base64)); }
        catch (FormatException) { return ""; }
    }

    /// <summary>Runs a hidden PowerShell and passes on its progress lines while it works.</summary>
    private static async Task<JsonElement> RunStreamAsync(string script, int timeoutMs, Action<string> onLine)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var start = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("PowerShell did not start.");
        var errors = process.StandardError.ReadToEndAsync();
        string? result = null;
        var reader = Task.Run(async () =>
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync()) is not null)
            {
                if (line.StartsWith("R|", StringComparison.Ordinal)) result = line[2..].Trim();
                else if (line.StartsWith("P|", StringComparison.Ordinal)) onLine(line.Trim());
            }
        });
        using var limit = new CancellationTokenSource(timeoutMs);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            throw new TimeoutException("The installation took too long.");
        }
        await reader;
        if (result is null)
        {
            var error = (await errors).Trim();
            throw new InvalidOperationException(error.Length > 0 ? error.Split('\n')[0].Trim() : "Windows gave no answer.");
        }
        return JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(result))).RootElement.Clone();
    }

    private static List<string> Problems(JsonElement root) =>
        Connections.Items(root, "problems").Select(p => p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : p.ToString())
            .Where(p => p.Length > 0).ToList();

    private static double Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    private static DateTime ParseWhen(string text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var when) ? when.LocalDateTime : DateTime.MinValue;

    private static DateTime? ParseDay(string text) =>
        DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
}
