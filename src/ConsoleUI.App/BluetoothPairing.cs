using Windows.Devices.Enumeration;

namespace ConsoleUI.Shell;

internal sealed record NearbyDevice(string Id, string Name);

/// <summary>Looks for Bluetooth devices that are not paired yet and pairs one (Windows Runtime, no PowerShell).</summary>
internal static class BluetoothPairing
{
    // Protocol ids of Bluetooth classic and Bluetooth LE; only devices that are not paired yet.
    private const string Unpaired =
        "(System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\")"
        + " AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#False";

    public static async Task<List<NearbyDevice>> ScanAsync(int seconds)
    {
        var found = new Dictionary<string, NearbyDevice>();
        var watcher = DeviceInformation.CreateWatcher(Unpaired, [], DeviceInformationKind.AssociationEndpoint);
        watcher.Added += (_, info) =>
        {
            if (string.IsNullOrWhiteSpace(info.Name)) return;
            lock (found) found[info.Id] = new NearbyDevice(info.Id, info.Name);
        };
        watcher.Start();
        await Task.Delay(seconds * 1000);
        try
        {
            if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop();
        }
        catch (InvalidOperationException) { }
        lock (found) return found.Values.OrderBy(d => d.Name).ToList();
    }

    public static async Task<(bool Ok, string Message)> PairAsync(string id)
    {
        try
        {
            var info = await DeviceInformation.CreateFromIdAsync(id, [], DeviceInformationKind.AssociationEndpoint);
            if (info.Pairing.IsPaired) return (true, "");
            var result = await info.Pairing.PairAsync();
            return result.Status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired
                ? (true, "")
                : (false, $"Windows answered: {result.Status}. If the device asks for a PIN, pair it once in the Windows settings.");
        }
        catch (Exception e)
        {
            return (false, e.Message);
        }
    }
}
