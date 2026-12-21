using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ConsoleUI.Clean;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

// Clean section, areas 2-5 (CleanWin steps CW2 and CW3): Safe Vault, Temp files, Startup, System Repair.
// LB / RB change the area. Lines, painting and keys are shared with the uninstall area (MainWindow.Clean.cs).
public partial class MainWindow
{
    private const int AreaPrograms = 0, AreaVault = 1, AreaTemp = 2, AreaStartup = 3, AreaRepair = 4;
    private static readonly string[] AreaNames = ["Uninstall", "Safe Vault", "Temp files", "Startup", "System Repair"];

    /// <summary>A two-line row: tick box or switch, icon, risk dot, title, text, chip.</summary>
    private sealed record InfoRow(string Title, string Detail, string Chip = "", Color? ChipColor = null,
        bool? Tick = null, Color? Dot = null, ImageSource? Icon = null, bool Dim = false);

    private int _cleanArea;
    private readonly List<Border> _cleanPills = [];

    private static readonly Color Green = Color.FromRgb(0x4C, 0xC3, 0x8A);
    private static readonly Color Red = Color.FromRgb(0xE5, 0x57, 0x4B);

    private static Color RiskColor(int risk) => risk switch { 1 => Green, 2 => Amber, _ => Red };

    private bool CleanFree => _cleanWatch is null && !_cleanBusy && !_cleanFinishing;

    // ---------- Area bar ----------

    private void BuildCleanBar()
    {
        if (_cleanPills.Count > 0) return;
        for (var i = 0; i < AreaNames.Length; i++)
        {
            var area = i;
            var pill = new Border
            {
                CornerRadius = new CornerRadius(24), Padding = new Thickness(22, 9, 22, 11), Margin = new Thickness(0, 0, 10, 0),
                BorderThickness = new Thickness(2), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = AreaNames[i], FontSize = 19 }
            };
            pill.MouseLeftButtonUp += (_, _) => SetArea(area);
            CleanBar.Children.Add(pill);
            _cleanPills.Add(pill);
        }
    }

    private void PaintCleanBar()
    {
        for (var i = 0; i < _cleanPills.Count; i++)
        {
            var current = i == _cleanArea;
            _cleanPills[i].Background = current ? Theme("Text") : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            ((TextBlock)_cleanPills[i].Child).Foreground = Theme(current ? "Background" : "Text");
        }
    }

    private void StepArea(int by)
    {
        var next = _cleanArea + by;
        if (next >= 0 && next < AreaNames.Length) SetArea(next);
    }

    private void SetArea(int area)
    {
        if (_cleanBusy || area == _cleanArea) return;
        _cleanArea = area;
        _cleanRow = -1;
        _vaultOpen = null;
        _vaultTicks.Clear();
        EnterArea();
    }

    private void EnterArea()
    {
        PaintCleanBar();
        switch (_cleanArea)
        {
            case AreaVault: _ = ReloadVaultAsync(); break;
            case AreaTemp: if (!_tempBusy) _ = ScanTempAsync(); else PaintClean(); break;
            case AreaStartup: _ = ReloadStartupAsync(); break;
            case AreaRepair: PaintClean(); break;
            default:
                if (!_cleanLoaded && !_cleanLoading) _ = LoadCleanAsync();
                else PaintClean();
                break;
        }
    }

    // ---------- Dispatch from the shared code ----------

    private List<CLine> AreaLines() => _cleanArea switch
    {
        AreaVault => VaultLines(),
        AreaTemp => TempLines(),
        AreaStartup => StartupLines(),
        _ => RepairLines(),
    };

    private (string Title, string Sub) AreaHeading() => _cleanArea switch
    {
        AreaVault => VaultHeading(),
        AreaTemp => ("Temp files", TempTotal()),
        AreaStartup => ("Startup", _stServicesView
            ? "Services that Windows starts in the background. Switching one off sets it to Manual: it no longer starts with Windows but can start when needed. The change applies from the next restart."
            : "Apps that start when you sign in. Switching one off does not delete it: you can switch it on again."),
        _ => ("System Repair", RepairTotal()),
    };

    private List<(string, string)> AreaHints() => _cleanArea switch
    {
        AreaVault when _vaultOpen is not null => [("A", "Tick"), ("X", "All / none"), ("Y", "Restore"), ("LB RB", "Sections"), ("B", "Back")],
        AreaVault => [("A", "Open"), ("LB RB", "Sections"), ("Y", "Refresh"), ("B", "Back")],
        AreaTemp => [("A", "Tick"), ("X", "All / none"), ("Y", "Clean"), ("LB RB", "Sections"), ("B", "Back")],
        AreaStartup => [("A", "Switch"), ("◀ ▶", "View"), ("Y", "Refresh"), ("LB RB", "Sections"), ("B", "Back")],
        _ => [("A", "Select"), ("X", "All / none"), ("Y", _repairRunning ? "Stop" : "Start"), ("LB RB", "Sections"), ("B", "Back")],
    };

    /// <summary>Keys that only mean something in one area. true: handled.</summary>
    private bool ActArea(PadButton button)
    {
        switch (_cleanArea)
        {
            case AreaVault:
                if (button == PadButton.Options && _vaultOpen is not null) { VaultToggleAll(); return true; }
                if (button == PadButton.Refresh) { if (_vaultOpen is not null) VaultRestore(); else _ = ReloadVaultAsync(); return true; }
                break;
            case AreaTemp:
                if (button == PadButton.Options) { TempToggleAll(); return true; }
                if (button == PadButton.Refresh) { CleanTemp(); return true; }
                break;
            case AreaStartup:
                if (button == PadButton.Refresh) { _ = ReloadStartupAsync(); return true; }
                break;
            case AreaRepair:
                if (button == PadButton.Options) { RepairToggleAll(); return true; }
                if (button == PadButton.Refresh) { RepairStartOrStop(); return true; }
                break;
        }
        return false;
    }

    /// <summary>B: true if it was used inside the area, false to leave the section.</summary>
    private bool BackArea()
    {
        if (_cleanArea == AreaVault && _vaultOpen is not null)
        {
            _vaultOpen = null;
            _vaultTicks.Clear();
            _cleanRow = -1;
            PaintClean();
            return true;
        }
        return false;
    }

    private Border MakeInfoRow(InfoRow r)
    {
        var lead = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (r.Tick is bool ticked)
            lead.Children.Add(new Border
            {
                Width = 34, Height = 34, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2.5), Margin = new Thickness(0, 0, 18, 0),
                BorderBrush = Theme("Soft"), Background = ticked ? Theme("Text") : Brushes.Transparent,
                Child = ticked
                    ? new TextBlock { Text = "✓", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Theme("Background"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                    : null
            });
        if (r.Icon is { } icon)
            lead.Children.Add(new Image { Source = icon, Width = 40, Height = 40, Margin = new Thickness(0, 0, 18, 0) });
        if (r.Dot is { } dot)
            lead.Children.Add(new System.Windows.Shapes.Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(dot), Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center });

        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = r.Title, FontSize = 24, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme(r.Dim ? "Muted" : "Text") });
        if (r.Detail.Length > 0)
            texts.Children.Add(new TextBlock { Text = r.Detail, FontSize = 17, Foreground = Theme("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });

        var grid = new Grid { Margin = new Thickness(28, 0, 28, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(lead);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        if (r.Chip.Length > 0)
        {
            var chip = MakeChip(r.Chip, r.ChipColor ?? LightText);
            chip.Margin = new Thickness(16, 0, 0, 0);
            chip.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(chip, 2);
            grid.Children.Add(chip);
        }
        return CleanFrame(grid);
    }

    private static CLine Plain(string title, string detail, string chip, bool locked, Action? run, Action<int>? adjust = null, bool header = false) =>
        new(new(title, detail, chip, locked, run, adjust, header));

    private static CLine Info(InfoRow row, Action? run) => new(new(row.Title, "", "", false, run), null, null, row);

    // =====================================================================
    //  CW2 - Safe Vault
    // =====================================================================

    private List<QuarantineSession> _vault = [];
    private QuarantineSession? _vaultOpen;
    private readonly HashSet<QuarantineItem> _vaultTicks = [];
    private readonly Dictionary<QuarantineItem, long> _vaultSizes = [];
    private bool _vaultLoading;
    private long _vaultKb;

    private async Task ReloadVaultAsync()
    {
        if (_vaultLoading) return;
        _vaultLoading = true;
        PaintClean();
        try
        {
            var data = await Task.Run(() =>
            {
                try { Quarantine.PurgeExpired(); }
                catch { /* try again next time */ }
                return (Quarantine.Load(), Quarantine.SizeKb());
            });
            (_vault, _vaultKb) = data;
            if (_vaultOpen is not null)
            {
                _vaultOpen = _vault.FirstOrDefault(s => s.Id == _vaultOpen.Id);
                if (_vaultOpen is null) _vaultTicks.Clear();
            }
            if (_vaultOpen is not null)
            {
                var items = _vaultOpen.Items.ToHashSet();
                _vaultTicks.RemoveWhere(i => !items.Contains(i));
            }
        }
        catch (Exception e)
        {
            ShowError("The Safe Vault could not be read", e.Message);
        }
        finally
        {
            _vaultLoading = false;
            if (_page == CleanPage && _cleanArea == AreaVault) PaintClean();
        }
        if (_vaultOpen is not null) _ = MeasureVaultAsync(_vaultOpen);
    }

    // Folders can be large: sizes arrive after the list, and the list is painted once more.
    private async Task MeasureVaultAsync(QuarantineSession session)
    {
        var items = session.Items.Where(i => i.Stored.Length > 0 && !_vaultSizes.ContainsKey(i)).ToList();
        if (items.Count == 0) return;
        var sizes = await Task.Run(() => items.Select(i => (i, Quarantine.ItemKb(i))).ToList());
        foreach (var (item, kb) in sizes) _vaultSizes[item] = kb;
        if (_page == CleanPage && _cleanArea == AreaVault && _vaultOpen == session && !_cleanBusy) PaintClean();
    }

    private (string, string) VaultHeading()
    {
        var days = AppSettings.Current.VaultDays;
        if (_vaultOpen is { } s)
            return (s.Program, "Removed " + VaultText.When(s.Created) + "  ·  " + VaultText.DaysLeft(s.Created) + "  ·  "
                + Words.Count(s.Count, "item", "items") + "  ·  " + VaultText.Summary(s.Items));
        var size = ProgramScanner.FormatSize(_vaultKb);
        return ("Safe Vault", "What you remove after an uninstall is kept here for " + days + " days, so you can bring it back. "
            + Words.Count(_vault.Count, "removal", "removals") + "  ·  " + Words.Count(_vault.Sum(x => x.Count), "item", "items")
            + "  ·  " + (size.Length > 0 ? size : "< 1 MB"));
    }

    private List<CLine> VaultLines()
    {
        var lines = new List<CLine>();
        if (_vaultLoading && _vault.Count == 0)
        {
            lines.Add(Plain("Reading the Safe Vault…", "", "", false, null, null, true));
            return lines;
        }

        if (_vaultOpen is { } open)
        {
            var ticked = open.Items.Count(i => _vaultTicks.Contains(i));
            lines.Add(Plain(ticked == 0 ? "Restore" : "Restore " + ticked, "Puts the ticked items back where they were", "", ticked == 0,
                ticked == 0 ? null : VaultRestore));
            lines.Add(Plain(ticked == 0 ? "Delete permanently" : "Delete " + ticked + " permanently", "Cannot be undone", "", ticked == 0,
                ticked == 0 ? null : VaultDelete));
            lines.Add(Plain(open.Items.All(_vaultTicks.Contains) ? "Clear selection" : "Select all", "", "", false, VaultToggleAll));
            foreach (var item in open.Items)
            {
                var it = item;
                var (name, where) = VaultText.Describe(it);
                var kind = VaultText.Kind(it);
                var size = _vaultSizes.TryGetValue(it, out var kb) && kb >= 0 ? ProgramScanner.FormatSize(kb) : "";
                if (size.Length == 0 && kb >= 0 && _vaultSizes.ContainsKey(it)) size = "< 1 MB";
                lines.Add(Info(new InfoRow(name, where, size.Length > 0 ? kind + " · " + size : kind, null, _vaultTicks.Contains(it)),
                    () => { if (!_vaultTicks.Remove(it)) _vaultTicks.Add(it); PaintClean(); }));
            }
            return lines;
        }

        lines.Add(Plain("Keep removed items for", "Then they are deleted for good", AppSettings.Current.VaultDays + " days", false,
            () => CycleVaultDays(1, true), by => CycleVaultDays(by, false)));
        if (_vault.Count == 0)
        {
            lines.Add(Plain("The vault is empty", "", "", false, null));
            return lines;
        }
        foreach (var session in _vault)
        {
            var s = session;
            lines.Add(Info(new InfoRow(s.Program,
                    Words.Count(s.Count, "item", "items") + "  ·  " + VaultText.Summary(s.Items) + "  ·  removed " + VaultText.When(s.Created),
                    VaultText.DaysLeft(s.Created)),
                () => { _vaultOpen = s; _vaultTicks.Clear(); _cleanRow = -1; PaintClean(); _ = MeasureVaultAsync(s); }));
        }
        return lines;
    }

    // A goes round (wrap); Left / Right stop at the ends.
    private void CycleVaultDays(int by, bool wrap)
    {
        var choices = AppSettings.VaultChoices;
        var now = Array.IndexOf(choices, AppSettings.Current.VaultDays);
        var index = now + (by > 0 ? 1 : -1);
        index = wrap ? (index + choices.Length) % choices.Length : Math.Clamp(index, 0, choices.Length - 1);
        AppSettings.Current.VaultDays = choices[index];
        AppSettings.Current.Save();
        PaintClean();
    }

    private void VaultToggleAll()
    {
        if (_vaultOpen is not { } open) return;
        if (open.Items.All(_vaultTicks.Contains)) _vaultTicks.Clear();
        else foreach (var i in open.Items) _vaultTicks.Add(i);
        PaintClean();
    }

    private void VaultRestore()
    {
        if (_vaultOpen is not { } session || _cleanBusy) return;
        var chosen = session.Items.Where(_vaultTicks.Contains).ToList();
        if (chosen.Count == 0) return;
        _ = VaultRestoreAsync(session, chosen);
    }

    private async Task VaultRestoreAsync(QuarantineSession session, List<QuarantineItem> chosen)
    {
        _cleanBusy = true;
        Status.Text = "Restoring…";
        var failed = 0;
        var error = "";
        try
        {
            // A file whose folder is also in the vault brings the folder back with it: say so.
            var folderCameToo = session.Items.Any(f => f.IsFolder && f.Stored.Length > 0 && !chosen.Contains(f)
                && chosen.Any(i => i.Stored.Length > 0 && i.Original.StartsWith(f.Original + @"\", StringComparison.OrdinalIgnoreCase)));
            var restart = chosen.Any(i => i.Type is "service" or "firewall" or "path");
            try { failed = await Task.Run(() => Quarantine.Restore(session, chosen)); }
            catch (Exception e) { error = e.Message; }

            var message = error;
            if (failed > 0)
                message += (message.Length > 0 ? "\n\n" : "") + Words.Count(failed, "item", "items") + " could not be restored and "
                           + (failed == 1 ? "is" : "are") + " still in the Safe Vault.";
            var ok = message.Length == 0;
            if (ok) message = "Everything you chose is back in its place.";
            if (ok && folderCameToo) message += "\n\nThe folder that contained a chosen file came back with it.";
            if (restart) message += "\n\nRestart Windows to complete the change.";
            ShowOverlay(ok ? "Restored" : "Not everything was restored", message, ("OK", CloseOverlay));
        }
        finally
        {
            _cleanBusy = false;
            Status.Text = "";
        }
        _vaultTicks.Clear();
        await ReloadVaultAsync();
        _ = LoadCleanAsync(); // a restored app is back in the list
    }

    private void VaultDelete()
    {
        if (_vaultOpen is not { } session || _cleanBusy) return;
        var chosen = session.Items.Where(_vaultTicks.Contains).ToList();
        if (chosen.Count == 0) return;
        Confirm("Delete permanently?",
            Words.Count(chosen.Count, "item", "items") + " of " + session.Program + " will be deleted. They cannot be recovered afterwards.",
            "Delete", () => _ = VaultDeleteAsync(session, chosen));
    }

    private async Task VaultDeleteAsync(QuarantineSession session, List<QuarantineItem> chosen)
    {
        _cleanBusy = true;
        Status.Text = "Deleting…";
        var error = "";
        try { await Task.Run(() => Quarantine.Delete(session, chosen)); }
        catch (Exception e) { error = e.Message; }
        _cleanBusy = false;
        Status.Text = "";
        _vaultTicks.Clear();
        if (error.Length > 0) ShowError("Could not delete everything", error);
        await ReloadVaultAsync();
    }

    // =====================================================================
    //  CW3 - Temp files
    // =====================================================================

    private List<TempCategory> _temp = [];
    private bool _tempBusy;
    private string _tempNote = "";

    private async Task ScanTempAsync()
    {
        if (_tempBusy) return;
        _tempBusy = true;
        _tempNote = "Measuring…";
        var chosen = _temp.ToDictionary(i => i.Name, i => i.Selected);
        _temp = TempCleaner.Categories();
        foreach (var item in _temp)
            if (chosen.TryGetValue(item.Name, out var value)) item.Selected = value;
        PaintClean();
        try
        {
            var list = _temp;
            await Task.Run(() => Parallel.ForEach(list, new ParallelOptions { MaxDegreeOfParallelism = 4 }, item => TempCleaner.Measure(item)));
            _tempNote = "";
        }
        catch (Exception e)
        {
            _tempNote = "Could not measure: " + e.Message;
        }
        _tempBusy = false;
        if (_page == CleanPage && _cleanArea == AreaTemp) PaintClean();
    }

    private string TempTotal()
    {
        var chosen = _temp.Where(i => i.Selected).ToList();
        var size = TempCleaner.Format(chosen.Sum(i => i.Size));
        var head = _tempNote.Length > 0 ? _tempNote + " " : "";
        return head + "Temporary files, caches, logs and crash dumps. "
            + (chosen.Count == 0 ? "Nothing selected." : Words.Count(chosen.Count, "kind", "kinds") + " selected · " + size + ". They are removed permanently.");
    }

    private List<CLine> TempLines()
    {
        var lines = new List<CLine>();
        var chosen = _temp.Where(i => i.Selected).ToList();
        var size = TempCleaner.Format(chosen.Sum(i => i.Size));
        lines.Add(Plain(chosen.Count == 0 ? "Clean" : "Clean " + size, "Removes the ticked kinds for good", "", chosen.Count == 0 || _tempBusy,
            chosen.Count == 0 || _tempBusy ? null : CleanTemp));
        lines.Add(Plain(_temp.Count > 0 && _temp.All(i => i.Selected) ? "Clear selection" : "Select all", "", "", false, TempToggleAll));
        lines.Add(Plain("Measure again", "", "", _tempBusy, _tempBusy ? null : () => _ = ScanTempAsync()));
        foreach (var item in _temp)
        {
            var t = item;
            lines.Add(Info(new InfoRow(t.Name, t.Description, t.SizeText, null, t.Selected, RiskColor(t.Risk)),
                () => { t.Selected = !t.Selected; PaintClean(); }));
        }
        return lines;
    }

    private void TempToggleAll()
    {
        var all = _temp.All(i => i.Selected);
        foreach (var item in _temp) item.Selected = !all;
        PaintClean();
    }

    private void CleanTemp()
    {
        if (_tempBusy || _cleanBusy) return;
        if (RepairEngine.Busy || _maintBusy)
        {
            CleanInfo("Please wait", "A check or an update is running. Cleaning now could remove files it is using.");
            return;
        }
        if (!CleanFree)
        {
            CleanInfo("Please wait", "An uninstall is still running, and its uninstaller may be using temporary files. Try again when it has finished.");
            return;
        }
        var chosen = _temp.Where(i => i.Selected).ToList();
        if (chosen.Count == 0)
        {
            CleanInfo("Nothing selected", "Tick what you want to clean.");
            return;
        }
        var message = string.Join("\n", chosen.Take(9).Select(i => "· " + i.Name + " (" + i.SizeText + ")"))
            + (chosen.Count > 9 ? "\n… and " + (chosen.Count - 9) + " more" : "")
            + (chosen.Any(i => i.IsRecycleBin) ? "\n\nThe Recycle Bin will be emptied for good." : "")
            + "\n\nThese files are removed permanently.";
        Confirm("Clean " + TempCleaner.Format(chosen.Sum(i => i.Size)) + "?", message, "Clean", () => _ = CleanTempAsync(chosen));
    }

    private async Task CleanTempAsync(List<TempCategory> chosen)
    {
        _tempBusy = true;
        _cleanBusy = true;
        _tempNote = "Cleaning…";
        Status.Text = "Cleaning…";
        PaintClean();
        long freed = 0;
        var skipped = 0;
        var error = "";
        try
        {
            await Task.Run(() =>
            {
                foreach (var item in chosen)
                {
                    freed += TempCleaner.Clean(item, out var left);
                    skipped += left;
                }
            });
        }
        catch (Exception e)
        {
            error = e.Message;
        }
        _cleanBusy = false;
        _tempBusy = false;
        Status.Text = "";
        _ = ScanTempAsync();

        var text = TempCleaner.Format(freed) + " freed.";
        if (skipped > 0)
            text += "\n\n" + Words.Count(skipped, "item was", "items were") + " left because " + (skipped == 1 ? "it is" : "they are")
                    + " in use or protected. Close the apps and clean again if you want.";
        if (error.Length > 0) ShowError("Cleaning stopped", error);
        else ShowOverlay("Cleanup finished", text, ("OK", CloseOverlay));
    }

    // =====================================================================
    //  CW3 - Startup
    // =====================================================================

    private List<StartupRow> _stApps = [], _stServices = [];
    private bool _stServicesView, _stLoading, _stBusy;

    private async Task ReloadStartupAsync()
    {
        if (_stLoading || _stBusy) return;
        _stLoading = true;
        PaintClean();
        try
        {
            var expert = CleanExpert;
            var apps = Task.Run(() => StartupApps.Read(expert));
            var services = Task.Run(() => StartupServices.Read(expert));
            _stApps = await apps;
            _stServices = await services;
            if (!expert) _stServicesView = false;
        }
        catch (Exception e)
        {
            ShowError("The startup items could not be read", e.Message);
        }
        finally
        {
            _stLoading = false;
            if (_page == CleanPage && _cleanArea == AreaStartup) PaintClean();
        }
    }

    private List<CLine> StartupLines()
    {
        var lines = new List<CLine>();
        if (_stLoading && _stApps.Count == 0)
        {
            lines.Add(Plain("Reading the startup items…", "", "", false, null, null, true));
            return lines;
        }
        lines.Add(Plain("Showing", "Left / Right to switch", _stServicesView ? "Services (" + _stServices.Count + ")" : "Apps (" + _stApps.Count + ")",
            false, () => StartupSwitchView(), _ => StartupSwitchView()));
        var rows = _stServicesView ? _stServices : _stApps;
        if (_stServicesView && CleanExpert)
            lines.Add(Plain("Switch off all Safe services", "Every green service that starts with Windows goes to Manual", "", false, StartupSafePreset));
        foreach (var row in rows)
        {
            var r = row;
            var chip = (r.IsService ? r.StartText : r.SourceText) + (r.IsLocked ? " · Locked" : "");
            lines.Add(Info(new InfoRow(r.Name, r.Summary, chip, r.IsLocked ? Amber : null, r.Enabled, RiskColor(r.Risk), r.Icon, r.IsLocked),
                () => StartupToggle(r)));
        }
        if (rows.Count == 0) lines.Add(Plain("Nothing found", "", "", false, null));
        return lines;
    }

    private void StartupSwitchView()
    {
        if (!_stServicesView && !CleanExpert)
        {
            CleanInfo("Services are locked", "Services can be changed only in Expert mode. Switch to Expert in the Uninstall area (first line of the list).");
            return;
        }
        _stServicesView = !_stServicesView;
        _cleanRow = -1;
        PaintClean();
    }

    private void StartupToggle(StartupRow row)
    {
        if (_stBusy) return;
        if (row.IsLocked)
        {
            CleanInfo(row.Name + " is locked", row.IsService && StartupCatalog.NeverTouch.Contains(row.ServiceName)
                ? "Windows needs this service to start: it cannot be changed here."
                : "Locked in Guided mode. Switch to Expert in the Uninstall area (first line of the list) to change it.");
            return;
        }
        var want = !row.Enabled;
        // Something that matters asks first.
        if (row.IsService ? row.Risk >= 2 : row.Risk >= 3)
        {
            var message = row.Summary + "\n\n" + row.Reason + "\n\n"
                + (want ? "It will start with Windows again."
                    : row.IsService ? "It will be set to Manual: it will not start with Windows, but can start when needed."
                    : "It will no longer start with Windows.");
            Confirm((want ? "Switch on " : "Switch off ") + row.Name + "?", message, want ? "Switch on" : "Switch off",
                () => _ = StartupApplyAsync([row], want));
            return;
        }
        _ = StartupApplyAsync([row], want);
    }

    private void StartupSafePreset()
    {
        var rows = _stServices.Where(r => r.Risk == 1 && !r.IsLocked && r.Enabled).ToList();
        if (rows.Count == 0)
        {
            CleanInfo("Nothing to switch off", "Every Safe service is already off.");
            return;
        }
        var names = string.Join("\n", rows.Take(8).Select(r => "· " + r.Name)) + (rows.Count > 8 ? "\n… and " + (rows.Count - 8) + " more" : "");
        Confirm("Switch off all Safe services?",
            "These services will be set to Manual: they will not start with Windows, but can start when needed.\n\n" + names,
            "Switch off", () => _ = StartupApplyAsync(rows, false));
    }

    private async Task StartupApplyAsync(List<StartupRow> rows, bool enable)
    {
        if (_stBusy) return;
        _stBusy = true;
        Status.Text = "Working…";
        var failed = new List<string>();
        try
        {
            await Task.Run(() =>
            {
                foreach (var row in rows)
                {
                    var error = row.IsService ? StartupServices.Set(row, enable) : StartupApps.Set(row, enable);
                    if (error.Length > 0) lock (failed) failed.Add(row.Name + ": " + error);
                    else row.Enabled = enable;
                }
            });
        }
        finally
        {
            _stBusy = false;
            Status.Text = "";
        }
        if (_page == CleanPage && _cleanArea == AreaStartup) PaintClean();
        if (failed.Count > 0)
            ShowError("Some changes were not made", Words.Count(failed.Count, "item was", "items were") + " not changed:\n\n" + string.Join("\n", failed.Take(6)));
    }

    // =====================================================================
    //  CW3 - System Repair
    // =====================================================================

    private readonly List<RepairStep> _repairSteps = RepairEngine.CreateSteps();
    private readonly System.Text.StringBuilder _repairLog = new();
    private CancellationTokenSource? _repairCts;
    private bool _repairRunning, _repairResetting, _repairClockHooked;
    private int _repairPasses = 2, _repairDone;
    private readonly DispatcherTimer _repairClock = new() { Interval = TimeSpan.FromSeconds(1) };

    private bool RepairBusy => _repairRunning || _repairResetting;

    private string RepairTotal()
    {
        if (_repairRunning) return "Check " + Math.Min(_repairDone + 1, _repairSteps.Count(s => s.State != RepairState.Skipped)) + " of "
            + _repairSteps.Count(s => s.State != RepairState.Skipped) + ". It can take several minutes: keep the PC on.";
        if (_repairResetting) return "Resetting Windows Update…";
        var chosen = _repairSteps.Count(s => s.Selected);
        return "Windows' own health tools, one after the other. Your files are not touched. "
            + (chosen == 0 ? "Nothing selected." : Words.Count(chosen, "check", "checks") + " selected.");
    }

    private List<CLine> RepairLines()
    {
        var lines = new List<CLine>();
        var chosen = _repairSteps.Count(s => s.Selected);
        if (_repairRunning) lines.Add(Plain("Stop", "Ends the check that is running", "", false, RepairStartOrStop));
        else lines.Add(Plain(chosen == 0 ? "Start check" : "Start check (" + chosen + ")", "Runs the ticked checks", "", chosen == 0 || _repairResetting,
            chosen == 0 || _repairResetting ? null : RepairStartOrStop));
        if (!RepairBusy)
        {
            lines.Add(Plain("Passes of SFC", "How many times SFC may repeat while it keeps repairing", _repairPasses.ToString(), false,
                () => RepairPasses(1, true), by => RepairPasses(by, false)));
            lines.Add(Plain(_repairSteps.All(s => s.Selected) ? "Clear selection" : "Select all", "", "", false, RepairToggleAll));
            lines.Add(Plain("Reset Windows Update", "Use it when updates fail again and again", "", false, RepairReset));
        }
        if (_repairLog.Length > 0) lines.Add(Plain("Copy log", "Puts the full details in the clipboard", "", false, RepairCopyLog));
        foreach (var step in _repairSteps)
        {
            var s = step;
            var detail = s.Info.Length > 0 ? s.Info : s.Description;
            var time = s.TimeText;
            var chip = s.StateText + (time.Length > 0 && s.State != RepairState.Waiting ? " · " + time : "");
            var color = Palette.Brush(s.StateColor).Color;
            lines.Add(Info(new InfoRow(s.Name, detail, s.State == RepairState.Waiting && !_repairRunning ? "" : chip, color, s.Selected, color),
                () => { if (!RepairBusy) { s.Selected = !s.Selected; PaintClean(); } }));
        }
        return lines;
    }

    // A goes round (wrap); Left / Right stop at the ends.
    private void RepairPasses(int by, bool wrap)
    {
        var next = _repairPasses + (by > 0 ? 1 : -1);
        _repairPasses = wrap ? (next - 1 + 3) % 3 + 1 : Math.Clamp(next, 1, 3);
        PaintClean();
    }

    private void RepairToggleAll()
    {
        if (RepairBusy) return;
        var all = _repairSteps.All(s => s.Selected);
        foreach (var s in _repairSteps) s.Selected = !all;
        PaintClean();
    }

    private void RepairCopyLog()
    {
        try
        {
            Clipboard.SetText(_repairLog.ToString());
            ShowOverlay("Log copied", "The log is in the clipboard.", ("OK", CloseOverlay));
        }
        catch (Exception e)
        {
            ShowError("Could not copy", e.Message);
        }
    }

    private void RepairStartOrStop()
    {
        if (_repairRunning)
        {
            Confirm("Stop the check?", "The check that is running will be stopped. Windows' own tools can be stopped safely.", "Stop",
                () => _repairCts?.Cancel());
            return;
        }
        if (_repairResetting) return;
        if (!CleanFree || _tempBusy)
        {
            CleanInfo("Another job is running", "Wait until the uninstall or the cleaning in progress is finished, then start the check.");
            return;
        }
        var chosen = _repairSteps.Where(s => s.Selected).ToList();
        if (chosen.Count == 0)
        {
            CleanInfo("Nothing selected", "Tick the checks you want to run.");
            return;
        }
        var heavy = chosen.Any(s => s.Id is "dism-scan" or "dism-restore" or "sfc" or "chkdsk");
        if (heavy)
            Confirm("Start the check?",
                "The selected checks can take a while (several minutes) and use the disk heavily. Your files are not touched. Keep the PC on and close heavy apps or games.",
                "Start", () => _ = RunRepairAsync(chosen));
        else _ = RunRepairAsync(chosen);
    }

    private void RepairRepaint()
    {
        if (_page == CleanPage && _cleanArea == AreaRepair && Overlay.Visibility != Visibility.Visible) PaintClean();
    }

    private async Task RunRepairAsync(List<RepairStep> chosen)
    {
        if (!_repairClockHooked)
        {
            _repairClockHooked = true;
            _repairClock.Tick += (_, _) =>
            {
                foreach (var step in _repairSteps) step.Tick();
                RepairRepaint();
            };
        }
        _repairRunning = true;
        RepairEngine.Busy = true;
        _repairCts = new CancellationTokenSource();
        var ct = _repairCts.Token;
        foreach (var step in _repairSteps) step.Reset(step.Selected);
        _repairLog.Clear();
        _repairDone = 0;
        var ctx = new RepairContext { SfcPasses = _repairPasses, LogText = _repairLog };
        ctx.Log("Repair started: " + Words.Count(chosen.Count, "check", "checks") + ", up to " + Words.Count(_repairPasses, "SFC pass", "SFC passes"));
        _repairClock.Start();
        PaintClean();

        var stopped = false;
        try
        {
            foreach (var step in chosen)
            {
                ct.ThrowIfCancellationRequested();
                Status.Text = step.Name + "…";
                step.Start();
                var current = step;
                var progress = new Progress<double>(p => current.Percent = p);
                var result = await Task.Run(() => RepairEngine.RunAsync(current, ctx, progress, ct), ct);
                step.Finish(result.State, result.Detail);
                ctx.Log("Result: " + step.StateText + " - " + result.Detail);
                _repairDone++;
                RepairRepaint();
            }
        }
        catch (OperationCanceledException)
        {
            stopped = true;
            ctx.Log("Stopped by the user.");
            foreach (var step in _repairSteps)
            {
                if (step.State == RepairState.Running) step.Finish(RepairState.Stopped, "Stopped");
                else if (step.State == RepairState.Waiting) step.Finish(RepairState.Stopped, "Not run");
            }
        }
        catch (Exception e)
        {
            ctx.Log("Unexpected error: " + e.Message);
            foreach (var step in _repairSteps.Where(s => s.State is RepairState.Running or RepairState.Waiting))
                step.Finish(RepairState.Failed, e.Message);
        }

        _repairClock.Stop();
        _repairCts?.Dispose();
        _repairCts = null;
        _repairRunning = false;
        RepairEngine.Busy = false;
        Status.Text = "";
        ctx.Log("Repair ended.");
        if (_page == CleanPage && _cleanArea == AreaRepair) PaintClean();

        var ok = chosen.Count(s => s.State == RepairState.Passed);
        var fixedCount = chosen.Count(s => s.State == RepairState.Fixed);
        var attention = chosen.Count(s => s.State == RepairState.Attention);
        var problems = chosen.Count(s => s.State is RepairState.Problem or RepairState.Failed);
        var lines = new List<string>();
        if (ok > 0) lines.Add("· " + ok + " OK");
        if (fixedCount > 0) lines.Add("· " + fixedCount + " repaired");
        if (attention > 0) lines.Add("· " + attention + " to check");
        if (problems > 0) lines.Add("· " + problems + " with problems");
        var text = string.Join("\n", lines);
        if (problems + attention > 0) text += "\n\nRead the line under each check for what to do. \"Copy log\" copies the full details.";
        ShowOverlay(stopped ? "Check stopped" : "Check finished", text.Length == 0 ? "Nothing was run." : text, ("OK", CloseOverlay));
    }

    private void RepairReset()
    {
        if (RepairBusy) return;
        if (!CleanFree || _tempBusy)
        {
            CleanInfo("Another job is running", "Wait until the uninstall or the cleaning in progress is finished.");
            return;
        }
        Confirm("Reset Windows Update?",
            "Use this when updates fail again and again.\n\n"
            + "· The update services are stopped for a moment.\n"
            + "· The folders SoftwareDistribution and catroot2 are renamed (\".bak\" and the time), not deleted.\n"
            + "· The services start again.\n\n"
            + "The update history stays. Windows rebuilds the renamed folders on its own.",
            "Reset", () => _ = RepairResetAsync());
    }

    private async Task RepairResetAsync()
    {
        _repairResetting = true;
        RepairEngine.Busy = true;
        Status.Text = "Resetting Windows Update…";
        PaintClean();
        (bool Ok, string Text) result;
        try { result = await Task.Run(() => RepairEngine.ResetWindowsUpdateAsync()); }
        catch (Exception e) { result = (false, e.Message); }
        _repairResetting = false;
        RepairEngine.Busy = false;
        Status.Text = "";
        _repairLog.AppendLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] Reset Windows Update: " + result.Text);
        if (_page == CleanPage && _cleanArea == AreaRepair) PaintClean();
        ShowOverlay(result.Ok ? "Windows Update reset" : "Reset not complete", result.Text, ("OK", CloseOverlay));
    }
}
