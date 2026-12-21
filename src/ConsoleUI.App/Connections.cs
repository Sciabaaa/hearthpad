using System.Diagnostics;
using System.Globalization;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

internal sealed record BluetoothEntry(string Name, bool Connected);

/// <summary>What Hearthpad knows about the connections of this PC at one moment.</summary>
internal sealed record ConnState(
    bool HasEthernet, bool EthernetUp, string EthernetSpeed,
    bool HasWifi, string WifiRadio, string? WifiSsid, List<WifiNetwork> Networks,
    string BluetoothRadio, List<BluetoothEntry> Devices, List<string> Problems, string EthernetName, bool EthernetDisabled, string WifiNote = "");

/// <summary>
/// Reads the state of Ethernet, Wi-Fi and Bluetooth and switches the Wi-Fi and Bluetooth radios.
/// Radios go through the Windows Runtime "Radios" API (run in a hidden PowerShell: it needs no administrator),
/// saved Wi-Fi networks through "netsh wlan". Nothing here sends data anywhere.
/// </summary>
internal static class Connections
{
    // Starts every PowerShell script: lets it wait for Windows Runtime calls.
    private const string Prelude = """
        $ErrorActionPreference = 'Stop'
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $asTask = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object { $_.Name -eq 'AsTask' -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
        function Await($op, $type) { $t = $asTask.MakeGenericMethod($type).Invoke($null, @($op)); [void]$t.Wait(-1); $t.Result }
        function Emit($o) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $o -Depth 6 -Compress))) }
        [Windows.Devices.Radios.Radio, Windows.System.Devices, ContentType = WindowsRuntime] | Out-Null
        [Windows.Devices.Radios.RadioAccessStatus, Windows.System.Devices, ContentType = WindowsRuntime] | Out-Null
        [Windows.Devices.Radios.RadioState, Windows.System.Devices, ContentType = WindowsRuntime] | Out-Null
        """;

    private const string ReadScript = Prelude + """

        $out = @{ radios = @(); devices = @(); ethernet = @(); wifiInfo = ''; wifiProfiles = ''; wifiNetworks = ''; problems = @() }
        try {
            [void](Await ([Windows.Devices.Radios.Radio]::RequestAccessAsync()) ([Windows.Devices.Radios.RadioAccessStatus]))
            $radios = Await ([Windows.Devices.Radios.Radio]::GetRadiosAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.Devices.Radios.Radio]])
            $out.radios = @($radios | ForEach-Object { @{ kind = [string]$_.Kind; state = [string]$_.State } })
        } catch { $out.problems += ('Radios: ' + $_.Exception.Message) }
        try {
            [Windows.Devices.Enumeration.DeviceInformation, Windows.Devices.Enumeration, ContentType = WindowsRuntime] | Out-Null
            [Windows.Devices.Enumeration.DeviceInformationCollection, Windows.Devices.Enumeration, ContentType = WindowsRuntime] | Out-Null
            [Windows.Devices.Bluetooth.BluetoothDevice, Windows.Devices.Bluetooth, ContentType = WindowsRuntime] | Out-Null
            [Windows.Devices.Bluetooth.BluetoothLEDevice, Windows.Devices.Bluetooth, ContentType = WindowsRuntime] | Out-Null
            $devices = @()
            foreach ($kind in 'Classic', 'LE') {
                try {
                    if ($kind -eq 'Classic') { $sel = [Windows.Devices.Bluetooth.BluetoothDevice]::GetDeviceSelectorFromPairingState($true) }
                    else { $sel = [Windows.Devices.Bluetooth.BluetoothLEDevice]::GetDeviceSelectorFromPairingState($true) }
                    $infos = Await ([Windows.Devices.Enumeration.DeviceInformation]::FindAllAsync($sel)) ([Windows.Devices.Enumeration.DeviceInformationCollection])
                    foreach ($i in $infos) {
                        try {
                            if ($kind -eq 'Classic') { $d = Await ([Windows.Devices.Bluetooth.BluetoothDevice]::FromIdAsync($i.Id)) ([Windows.Devices.Bluetooth.BluetoothDevice]) }
                            else { $d = Await ([Windows.Devices.Bluetooth.BluetoothLEDevice]::FromIdAsync($i.Id)) ([Windows.Devices.Bluetooth.BluetoothLEDevice]) }
                            $devices += @{ name = [string]$i.Name; connected = ([string]$d.ConnectionStatus -eq 'Connected') }
                            $d.Dispose()
                        } catch { }
                    }
                } catch { }
            }
            $out.devices = @($devices)
        } catch { $out.problems += ('Bluetooth devices: ' + $_.Exception.Message) }
        try {
            $out.ethernet = @(Get-NetAdapter -Physical -ErrorAction Stop | Where-Object { $_.MediaType -eq '802.3' } | ForEach-Object { @{ name = [string]$_.Name; desc = [string]$_.InterfaceDescription; status = [string]$_.Status } })
        } catch { }
        try { $out.wifiInfo = (netsh wlan show interfaces | Out-String) } catch { }
        try { $out.wifiProfiles = (netsh wlan show profiles | Out-String) } catch { }
        try { $out.wifiNetworks = (netsh wlan show networks mode=bssid | Out-String) } catch { }
        Emit $out
        """;

    // {KIND} is WiFi or Bluetooth, {STATE} is On or Off. Both are fixed words chosen by Hearthpad, never typed by a person.
    private const string RadioScript = Prelude + """

        try {
            [void](Await ([Windows.Devices.Radios.Radio]::RequestAccessAsync()) ([Windows.Devices.Radios.RadioAccessStatus]))
            $radios = Await ([Windows.Devices.Radios.Radio]::GetRadiosAsync()) ([System.Collections.Generic.IReadOnlyList[Windows.Devices.Radios.Radio]])
            $r = $radios | Where-Object { [string]$_.Kind -eq '{KIND}' } | Select-Object -First 1
            if (-not $r) { throw 'This PC has no such radio.' }
            $status = Await ($r.SetStateAsync([Windows.Devices.Radios.RadioState]'{STATE}')) ([Windows.Devices.Radios.RadioAccessStatus])
            Emit @{ ok = ([string]$status -eq 'Allowed'); message = [string]$status }
        } catch { Emit @{ ok = $false; message = $_.Exception.Message } }
        """;

    // {NAME} is an adapter name that Windows gave (quotes doubled), {STATE} is On or Off.
    private const string EthernetScript = """
        $ErrorActionPreference = 'Stop'
        try {
            if ('{STATE}' -eq 'On') { Enable-NetAdapter -Name '{NAME}' -Confirm:$false } else { Disable-NetAdapter -Name '{NAME}' -Confirm:$false }
            $r = @{ ok = $true; message = '' }
        } catch { $r = @{ ok = $false; message = $_.Exception.Message } }
        [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $r -Compress)))
        """;

    private const string ConnectScript = """
        $name = '{NAME}'
        $text = (netsh wlan connect name="$name" | Out-String)
        $ok = ($LASTEXITCODE -eq 0)
        [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject @{ ok = $ok; message = $text.Trim() } -Compress)))
        """;

    private const string DisconnectScript = """
        $text = (netsh wlan disconnect | Out-String)
        $ok = ($LASTEXITCODE -eq 0)
        [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject @{ ok = $ok; message = $text.Trim() } -Compress)))
        """;

    public static async Task<ConnState> ReadAsync()
    {
        var problems = new List<string>();
        var ethernet = Task.Run(Ethernet);
        JsonElement? data = null;
        try
        {
            data = await RunAsync(ReadScript, 40_000);
        }
        catch (Exception e)
        {
            problems.Add("Wi-Fi and Bluetooth could not be read: " + e.Message);
        }
        var (hasEthernet, up, speed, hasWifi) = await ethernet;
        var ethernetName = "";
        var ethernetDisabled = false;

        var wifiRadio = "None";
        var btRadio = "None";
        string? ssid = null;
        var wifiNote = "";
        var networks = new List<WifiNetwork>();
        var devices = new List<BluetoothEntry>();
        if (data is { } root)
        {
            foreach (var radio in Items(root, "radios"))
            {
                var kind = Text(radio, "kind");
                var state = Text(radio, "state");
                if (kind == "WiFi") wifiRadio = state;
                else if (kind == "Bluetooth") btRadio = state;
            }
            foreach (var device in Items(root, "devices"))
            {
                var name = Text(device, "name");
                if (name.Length == 0) continue;
                var connected = device.TryGetProperty("connected", out var c) && c.ValueKind == JsonValueKind.True;
                var known = devices.FindIndex(d => d.Name == name);
                if (known < 0) devices.Add(new BluetoothEntry(name, connected));
                else if (connected) devices[known] = new BluetoothEntry(name, true);
            }
            var adapters = Items(root, "ethernet")
                .Select(a => (Name: Text(a, "name"), Words: (Text(a, "name") + " " + Text(a, "desc")).ToLowerInvariant(), Status: Text(a, "status")))
                .Where(a => a.Name.Length > 0 && !NotPhysical.Any(word => a.Words.Contains(word)))
                .ToList();
            var adapter = adapters.FirstOrDefault(a => a.Status == "Up");
            if (adapter.Name is null) adapter = adapters.FirstOrDefault();
            if (adapter.Name is { Length: > 0 })
            {
                ethernetName = adapter.Name;
                hasEthernet = true;
                ethernetDisabled = adapter.Status == "Disabled";
                if (ethernetDisabled) up = false;
            }
            ssid = Netsh.ConnectedSsid(Text(root, "wifiInfo"));
            var saved = Netsh.Profiles(Text(root, "wifiProfiles"));
            networks = Netsh.Visible(Text(root, "wifiNetworks"), saved);
            if (networks.Count == 0)
            {
                // What Windows itself said (for example that it needs the Location setting): shown under "No networks found".
                var said = string.Join(" ", Text(root, "wifiNetworks").Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Take(3));
                wifiNote = said.Length > 170 ? said[..170] + "…" : said;
            }
            foreach (var problem in Items(root, "problems")) problems.Add(problem.ValueKind == JsonValueKind.String ? problem.GetString() ?? "" : problem.ToString());
        }
        return new ConnState(hasEthernet, up, speed, hasWifi || wifiRadio != "None", wifiRadio, ssid, networks, btRadio, devices, problems, ethernetName, ethernetDisabled, wifiNote);
    }

    public static async Task<(bool Ok, string Message)> SetRadioAsync(string kind, bool on)
    {
        if (kind is not ("WiFi" or "Bluetooth")) return (false, "Unknown radio.");
        var script = RadioScript.Replace("{KIND}", kind).Replace("{STATE}", on ? "On" : "Off");
        return await RunResultAsync(script);
    }

    public static Task<(bool Ok, string Message)> SetEthernetAsync(string adapterName, bool on) =>
        RunResultAsync(EthernetScript.Replace("{STATE}", on ? "On" : "Off").Replace("{NAME}", adapterName.Replace("'", "''")));

    public static Task<(bool Ok, string Message)> ConnectAsync(string profile) =>
        RunResultAsync(ConnectScript.Replace("{NAME}", profile.Replace("'", "''")));

    public static Task<(bool Ok, string Message)> DisconnectAsync() => RunResultAsync(DisconnectScript);

    private static async Task<(bool Ok, string Message)> RunResultAsync(string script)
    {
        try
        {
            var root = await RunAsync(script, 30_000);
            var ok = root.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;
            return (ok, Text(root, "message"));
        }
        catch (Exception e)
        {
            return (false, e.Message);
        }
    }

    // ---------- Ethernet (read inside Hearthpad, no PowerShell) ----------

    private static readonly string[] NotPhysical =
        ["virtual", "vethernet", "hyper-v", "vmware", "virtualbox", "vbox", "tap-", "vpn", "wan miniport", "loopback",
         "pseudo", "bluetooth", "npcap", "tailscale", "zerotier", "wireguard", "tunnel"];

    private static (bool Has, bool Up, string Speed, bool HasWifi) Ethernet()
    {
        try
        {
            var all = NetworkInterface.GetAllNetworkInterfaces();
            var cables = all.Where(n => n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
                    or NetworkInterfaceType.FastEthernetT or NetworkInterfaceType.FastEthernetFx)
                .Where(n =>
                {
                    var text = (n.Name + " " + n.Description).ToLowerInvariant();
                    return !NotPhysical.Any(word => text.Contains(word));
                })
                .ToList();
            var live = cables.FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up);
            var shown = live ?? cables.FirstOrDefault();
            var speed = "";
            if (live is not null && live.Speed > 0)
                speed = live.Speed >= 1_000_000_000
                    ? (live.Speed / 1e9).ToString("0.#", CultureInfo.InvariantCulture) + " Gbps"
                    : (live.Speed / 1e6).ToString("0", CultureInfo.InvariantCulture) + " Mbps";
            return (shown is not null, live is not null, speed, all.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211));
        }
        catch (Exception e) when (e is NetworkInformationException or InvalidOperationException)
        {
            return (false, false, "", false);
        }
    }

    // ---------- Running PowerShell ----------

    /// <summary>Runs a script in a hidden PowerShell and reads back the JSON it printed (as base64, so accents survive).</summary>
    internal static async Task<JsonElement> RunAsync(string script, int timeoutMs)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var start = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("PowerShell did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(timeoutMs);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            throw new TimeoutException("Windows did not answer in time.");
        }
        var text = (await output).Trim();
        if (text.Length == 0)
        {
            var error = (await errors).Trim();
            throw new InvalidOperationException(error.Length > 0 ? error.Split('\n')[0].Trim() : "Windows gave no answer.");
        }
        // The last line is ours; anything printed before it (warnings) is ignored.
        var last = text.Split('\n')[^1].Trim();
        return JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(last))).RootElement.Clone();
    }

    // PowerShell prints a list of one item as a single object: accept both.
    internal static IEnumerable<JsonElement> Items(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) yield break;
        if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) yield return item;
        else if (value.ValueKind is JsonValueKind.Object or JsonValueKind.String)
            yield return value;
    }

    internal static string Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}
