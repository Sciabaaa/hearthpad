using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

// Settings > Maintenance: app updates (winget), graphics driver, library report, controllers.
public partial class MainWindow
{
    private const int MaintPage = 6;
    private static readonly string[] KnownLaunchers = ["Steam", "Epic Games", "GOG", "Ubisoft", "Xbox", "EA", "Battle.net", "Rockstar", "Riot"];

    private List<AppUpdate>? _appUpdates;
    private List<GpuInfo> _gpus = [];
    private bool _maintBusy;
    private int _maintRow = -1;
    private List<SetRow> _maintRows = [];

    private void ShowMaintenance()
    {
        Status.Text = _maintBusy ? "Working…" : "";
        _gpus = Maintenance.Gpus();
        UpdateHints();
        PaintMaintenance();
    }

    private List<SetRow> MaintRowsNow()
    {
        var rows = new List<SetRow>();
        rows.Add(new("App updates", "", "", false, null, null, true));
        if (_appUpdates is null)
            rows.Add(new("Check for app updates", "Uses winget, the Windows package manager", "", false, CheckApps));
        else
        {
            rows.Add(new("Check again", "", "", false, CheckApps));
            if (_appUpdates.Count == 0) rows.Add(new("All your apps are up to date", "", "", false, null));
            else
            {
                rows.Add(new($"Update all ({_appUpdates.Count})", "One after the other, quietly", "", false, UpdateAllApps));
                foreach (var update in _appUpdates)
                {
                    var u = update;
                    rows.Add(new(u.Name, $"{u.Current} → {u.Available}", "Update", false, () => UpdateOneApp(u)));
                }
            }
        }

        rows.Add(new("Graphics driver", "", "", false, null, null, true));
        foreach (var gpu in _gpus)
        {
            var maker = Maintenance.Maker(gpu.Name);
            rows.Add(new(gpu.Name, $"Driver {gpu.Version} · {gpu.Date}", maker?.Maker ?? "", false,
                maker is { } m ? () => OpenPage(m.Url) : null));
        }
        if (_gpus.Count == 0) rows.Add(new("No graphics card found", "", "", false, null));
        else rows.Add(new("The maker's own driver usually arrives before Windows Update", "Press A on your card to open its download page", "", false, null));

        rows.Add(new("Game library", "", "", false, null, null, true));
        var games = _found?.Games ?? [];
        foreach (var name in KnownLaunchers)
        {
            var count = games.Count(g => g.Store.StartsWith(name, StringComparison.OrdinalIgnoreCase));
            rows.Add(new(name, count == 0 ? "None found" : "", count == 0 ? "—" : count == 1 ? "1 game" : $"{count} games", false, null));
        }
        rows.Add(new("Rescan library", "Same as Y on Home and Games", "", false, () => _ = ScanAsync()));

        rows.Add(new("Error log", Log.FilePath, "", false, () => OpenPage(Log.Folder)));

        rows.Add(new("Controllers", "", "", false, null, null, true));
        rows.Add(new("Xbox controller (XInput)", "", _xinput.Status().Connected ? "Connected" : "None", false, null));
        foreach (var (name, detail) in _xinput.Raw.Describe()) rows.Add(new(name, detail, "", false, null));
        return rows;
    }

    private void PaintMaintenance()
    {
        _maintRows = MaintRowsNow();
        if (_maintRow < 0 || _maintRow >= _maintRows.Count || _maintRows[_maintRow].Run is null)
            _maintRow = _maintRows.FindIndex(r => r.Run is not null);
        MaintList.Children.Clear();
        for (var i = 0; i < _maintRows.Count; i++)
        {
            var index = i;
            MaintList.Children.Add(MakeSetRow(_maintRows[i], _maintRow == i, () =>
            {
                if (_maintRows[index].Run is null) return;
                _maintRow = index;
                PaintMaintenance();
                ActMaintRow();
            }));
        }
    }

    private void ActMaintenance(PadButton button)
    {
        if (_maintBusy) return;
        var step = button == PadButton.Down ? 1 : button == PadButton.Up ? -1 : 0;
        if (step != 0)
        {
            for (var i = _maintRow + step; i >= 0 && i < _maintRows.Count; i += step)
            {
                if (_maintRows[i].Run is null) continue;
                _maintRow = i;
                PaintMaintenance();
                UpdateLayout();
                ((FrameworkElement)MaintList.Children[i]).BringIntoView(new Rect(0, -60, 1680, 160));
                break;
            }
        }
        else if (button == PadButton.Accept) ActMaintRow();
    }

    private void ActMaintRow()
    {
        if (_maintBusy || _maintRow < 0 || _maintRow >= _maintRows.Count) return;
        _maintRows[_maintRow].Run?.Invoke();
    }

    private void OpenPage(string url)
    {
        try { ConsoleShell.Open(url); }
        catch (Exception e) { ShowError("The page did not open", e.Message); }
    }

    // ---------- Actions ----------

    private async Task MaintWorkAsync(string status, Func<Task> work)
    {
        if (_maintBusy) return;
        _maintBusy = true;
        Status.Text = status;
        PaintMaintenance();
        try { await work(); }
        catch (Exception e) { ShowError("Something went wrong", e.Message); }
        finally
        {
            _maintBusy = false;
            if (_page == MaintPage)
            {
                Status.Text = "";
                PaintMaintenance();
            }
        }
    }

    private void CheckApps() => _ = MaintWorkAsync("Checking for app updates…", async () =>
    {
        var result = await Task.Run(Maintenance.ListUpdates);
        if (result.Ok) _appUpdates = result.Updates;
        else ShowError("App updates could not be checked", result.Message);
    });

    private void UpdateOneApp(AppUpdate app) =>
        ShowOverlay($"Update {app.Name}?", $"{app.Current} → {app.Available}. It is installed quietly; if the app is open, close it first.",
            ("Cancel", CloseOverlay),
            ("Update", () =>
            {
                CloseOverlay();
                _ = MaintWorkAsync($"Updating {app.Name}…", async () =>
                {
                    var result = await Task.Run(() => Maintenance.Upgrade(app.Id));
                    if (!result.Ok) ShowError($"{app.Name} could not be updated", result.Message);
                    _appUpdates = (await Task.Run(Maintenance.ListUpdates)).Updates;
                });
            }));

    private void UpdateAllApps()
    {
        var apps = _appUpdates?.ToList() ?? [];
        if (apps.Count == 0) return;
        ShowOverlay($"Update {apps.Count} apps?", "They are installed one after the other, quietly. Close apps that are open first.",
            ("Cancel", CloseOverlay),
            ("Update all", () =>
            {
                CloseOverlay();
                _ = MaintWorkAsync("Updating apps…", async () =>
                {
                    var failed = new List<string>();
                    for (var i = 0; i < apps.Count; i++)
                    {
                        Status.Text = $"Updating {i + 1} of {apps.Count}: {apps[i].Name}";
                        var id = apps[i].Id;
                        var result = await Task.Run(() => Maintenance.Upgrade(id));
                        if (!result.Ok) failed.Add(apps[i].Name);
                    }
                    _appUpdates = (await Task.Run(Maintenance.ListUpdates)).Updates;
                    ShowError(failed.Count == 0 ? "All apps updated" : "Some apps were not updated",
                        failed.Count == 0 ? "Everything is up to date." : "These need a manual update: " + string.Join(", ", failed));
                });
            }));
    }
}
