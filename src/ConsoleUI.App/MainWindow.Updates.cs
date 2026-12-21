using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

// The Updates tab: Windows updates, driver updates and the history. This step only reads; installing comes next.
public partial class MainWindow
{
    private const string WindowsShape = "M3 3 h8 v8 h-8 z M13 3 h8 v8 h-8 z M3 13 h8 v8 h-8 z M13 13 h8 v8 h-8 z";
    private const string ChipShape = "M7 7 h10 v10 h-10 z M10 3 v4 M14 3 v4 M10 17 v4 M14 17 v4 M3 10 h4 M3 14 h4 M17 10 h4 M17 14 h4";
    private const string ClockShape = "M3 12 a9 9 0 1 0 18 0 a9 9 0 1 0 -18 0 M12 7 v5 l3 2";

    private static readonly Rgb[] UpdTints = [new(62, 142, 240), new(40, 184, 166), new(168, 110, 228)];
    private static readonly string[] UpdNames = ["Windows", "Drivers", "History"];

    private LocalInfo? _updLocal;
    private SearchInfo? _updSearch;
    private string? _updError;
    private bool _updSearching;
    private bool _updLoadingLocal;
    private int _updPanel;
    private int _updRow = -1;
    private List<UpdRow> _updRows = [];
    private bool _updInstalling;
    private int _updInstallKind;
    private InstallProgress? _updProgress;

    /// <summary>One line of the list under the panels. Header lines are only titles; Locked lines cannot be used yet.</summary>
    private sealed record UpdRow(string Title, string Detail, string Chip, bool Locked, bool Header, Action? Run);

    private void ShowUpdates()
    {
        UpdateUpdatesStatus();
        UpdateHints();
        PaintUpdates();
        if (_updLocal is null) _ = LoadLocalUpdatesAsync();
        // Asked once when the tab is first opened; after that only on request (Y or A on a panel).
        if (_updSearch is null && !_updSearching && _updError is null) _ = SearchUpdatesAsync();
    }

    private void UpdateUpdatesStatus() =>
        Status.Text = _updInstalling ? (_updProgress is { } p ? StageText(p) : "Preparing…") : _updSearching ? "Checking for updates…" : "";

    private static string StageText(InstallProgress p) => p.Stage switch
    {
        "restore" => "Creating a restore point…",
        "download" => $"Downloading {p.Index} of {p.Total}…",
        "install" => $"Installing {p.Index} of {p.Total}…",
        _ => "Preparing…"
    };

    private void RefreshUpdates()
    {
        if (_updInstalling) return;
        _ = LoadLocalUpdatesAsync();
        _ = SearchUpdatesAsync();
    }

    private async Task LoadLocalUpdatesAsync()
    {
        if (_updLoadingLocal) return;
        _updLoadingLocal = true;
        try { _updLocal = await Updates.ReadLocalAsync(); }
        catch (Exception e) { _updLocal = new LocalInfo([], [], false, ["Windows did not answer: " + e.Message]); }
        finally { _updLoadingLocal = false; }
        if (_page == UpdPage) PaintUpdates();
    }

    private async Task SearchUpdatesAsync()
    {
        if (_updSearching) return;
        _updSearching = true;
        _updError = null;
        if (_page == UpdPage) { UpdateUpdatesStatus(); PaintUpdates(); }
        try
        {
            var found = await Updates.SearchAsync();
            if (found.Problems.Count > 0 && found.Updates.Count == 0) { _updError = found.Problems[0]; _updSearch = null; }
            else _updSearch = found;
        }
        catch (Exception e)
        {
            _updError = e.Message;
            _updSearch = null;
        }
        finally
        {
            _updSearching = false;
        }
        if (_page == UpdPage) { UpdateUpdatesStatus(); PaintUpdates(); }
        if (_page == HomePage) PaintHomeCards();
    }

    // ---------- What each panel says ----------

    private (bool Active, string Status, string? Button) UpdPanelInfo(int kind)
    {
        if (_updInstalling && kind == _updInstallKind)
            return (true, _updProgress is { } progress ? StageText(progress) : "Preparing…", null);
        if (kind == 2)
        {
            if (_updLocal is null) return (false, "Reading…", null);
            var last = _updLocal.History.FirstOrDefault(h => h.Result is 2 or 3);
            return (true, last is null ? "Nothing installed yet" : "Last: " + UpdateText.Day(last.When), null);
        }
        if (_updSearching) return (false, "Checking…", null);
        if (_updError is not null) return (false, "Could not check", "Try again");
        if (_updSearch is null) return (false, "Not checked yet", "Check now");
        var want = kind == 0 ? "Windows" : "Driver";
        var count = _updSearch.Updates.Count(u => u.Kind == want);
        if (kind == 0 && count == 0 && _updLocal is { Reboot: true }) return (true, "Restart needed", "Check again");
        if (count == 0) return (false, kind == 0 ? "Up to date" : "No driver updates", "Check again");
        var plural = count == 1 ? "" : "s";
        return (true, kind == 0 ? $"{count} update{plural} available" : $"{count} driver update{plural}", "Check again");
    }

    // ---------- Drawing ----------

    private void PaintUpdates()
    {
        UpdPanels.Children.Clear();
        string[] shapes = [WindowsShape, ChipShape, ClockShape];
        for (var kind = 0; kind < 3; kind++)
        {
            var (active, status, button) = UpdPanelInfo(kind);
            var selected = _updRow < 0 && _updPanel == kind;
            Brush fill;
            Color fore;
            if (active)
            {
                var (top, bottom, dark) = PanelColors(UpdTints[kind]);
                fill = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(1, 1));
                fore = dark ? DarkText : LightText;
            }
            else
            {
                fill = new SolidColorBrush(ToColor(ThemeRgb("Surface")));
                fore = LightText;
            }
            var foreBrush = new SolidColorBrush(fore);

            var inner = new Grid();
            var head = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(36, 32, 36, 0) };
            head.Children.Add(Pictogram(shapes[kind], 64, foreBrush, 1.8));
            head.Children.Add(new TextBlock { Text = UpdNames[kind], FontSize = 38, FontWeight = FontWeights.Bold, Foreground = foreBrush, Margin = new Thickness(0, 16, 0, 0) });
            head.Children.Add(new TextBlock
            {
                Text = status, FontSize = 22, Foreground = foreBrush, Opacity = 0.85, Margin = new Thickness(0, 4, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            inner.Children.Add(head);
            if (button is not null)
            {
                inner.Children.Add(new Border
                {
                    Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(36, 0, 36, 30), VerticalAlignment = VerticalAlignment.Bottom,
                    Background = new SolidColorBrush(Color.FromArgb(0x33, fore.R, fore.G, fore.B)),
                    Child = new TextBlock
                    {
                        Text = button, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = foreBrush,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                    }
                });
            }

            var frame = new Border
            {
                Width = 536, Height = 300, CornerRadius = new CornerRadius(35), BorderThickness = new Thickness(3), Padding = new Thickness(2),
                BorderBrush = selected ? Theme("Selection") : Brushes.Transparent,
                Child = new Border { CornerRadius = new CornerRadius(32), Background = fill, Child = inner },
                Margin = new Thickness(0, 0, kind < 2 ? 36 : 0, 0), Cursor = Cursors.Hand, RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = selected ? new ScaleTransform(1.03, 1.03) : Transform.Identity,
                Effect = selected
                    ? new DropShadowEffect { Color = ToColor(active ? UpdTints[kind] : new Rgb(200, 205, 215)), BlurRadius = 50, ShadowDepth = 0, Opacity = 0.5 }
                    : null
            };
            var index = kind;
            frame.MouseLeftButtonUp += (_, _) => { _updPanel = index; _updRow = -1; PaintUpdates(); ActUpdPanel(); };
            Panel.SetZIndex(frame, selected ? 1 : 0);
            UpdPanels.Children.Add(frame);
        }

        _updRows = UpdRowsFor(_updPanel);
        if (_updRow >= _updRows.Count) _updRow = _updRows.Count - 1;
        if (_updRow >= 0 && _updRows[_updRow].Header) _updRow = -1;
        UpdListTitle.Text = _updPanel switch { 0 => "Windows updates", 1 => "Driver updates", _ => "Recently installed" };
        UpdList.Children.Clear();
        for (var i = 0; i < _updRows.Count; i++) UpdList.Children.Add(MakeUpdRow(_updRows[i], i));
    }

    private Border MakeUpdRow(UpdRow row, int index)
    {
        if (row.Header)
            return new Border
            {
                Width = 1680, Margin = new Thickness(0, 16, 0, 10), HorizontalAlignment = HorizontalAlignment.Left,
                Child = new TextBlock { Text = row.Title, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Theme("Muted"), TextWrapping = TextWrapping.Wrap }
            };

        var selected = _updRow == index;
        var grid = new Grid { Margin = new Thickness(28, 0, 28, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (row.Locked) left.Children.Add(new Border { Margin = new Thickness(0, 0, 14, 0), Child = Pictogram(LockShape, 26, Theme("Muted")) });
        left.Children.Add(new TextBlock
        {
            Text = row.Title, FontSize = 25, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 800,
            TextTrimming = TextTrimming.CharacterEllipsis, Foreground = row.Locked ? Theme("Muted") : Theme("Text")
        });
        if (row.Detail.Length > 0)
            left.Children.Add(new TextBlock
            {
                Text = row.Detail, FontSize = 20, Foreground = Theme("Muted"), Margin = new Thickness(18, 2, 0, 0), MaxWidth = 520,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
            });
        grid.Children.Add(left);
        if (row.Chip.Length > 0)
        {
            var chip = MakeChip(row.Chip, row.Locked ? Color.FromRgb(0x8B, 0x91, 0x9C) : LightText);
            chip.Margin = new Thickness(0);
            chip.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(chip, 1);
            grid.Children.Add(chip);
        }
        var border = new Border
        {
            Width = 1680, Height = 76, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(3), Margin = new Thickness(0, 0, 0, 12),
            HorizontalAlignment = HorizontalAlignment.Left, Child = grid,
            Background = new SolidColorBrush(selected ? Color.FromRgb(0x26, 0x2A, 0x32) : ToColor(ThemeRgb("Surface"))),
            BorderBrush = selected ? Theme("Selection") : Brushes.Transparent,
            Cursor = row.Run is null ? Cursors.Arrow : Cursors.Hand
        };
        border.MouseLeftButtonUp += (_, _) => { _updRow = index; PaintUpdates(); ActUpdRow(); };
        return border;
    }

    private static string Join(params string[] parts) => string.Join(" · ", parts.Where(p => p.Length > 0));

    private List<UpdRow> UpdRowsFor(int kind)
    {
        var rows = new List<UpdRow>();
        if (_updInstalling && kind == _updInstallKind)
        {
            var now = _updProgress;
            rows.Add(new(now is { Title.Length: > 0 } ? UpdateText.OneLine(now.Title, 110) : "Getting ready…",
                now is null ? "" : StageText(now), "Working", false, false, null));
            rows.Add(new("Keep Hearthpad open and the PC on until this is done. It cannot be paused.", "", "", false, true, null));
            return rows;
        }
        if (kind == 2)
        {
            if (_updLocal is null) rows.Add(new("Reading the update history…", "", "", false, false, null));
            else if (_updLocal.History.Count == 0) rows.Add(new("Nothing installed yet", "", "", false, false, null));
            else
                foreach (var h in _updLocal.History.Take(30))
                    rows.Add(new(UpdateText.OneLine(h.Title, 110), UpdateText.Day(h.When),
                        h.Result switch { 2 => "Installed", 3 => "Installed with warnings", 4 => "Failed", 5 => "Stopped", _ => "" }, false, false, null));
        }
        else
        {
            var want = kind == 0 ? "Windows" : "Driver";
            if (_updSearching) rows.Add(new("Asking Windows Update…", "This can take a minute", "", false, false, null));
            else if (_updError is not null)
            {
                rows.Add(new("Windows Update did not answer", UpdateText.OneLine(_updError, 120), "", false, false, null));
                rows.Add(new("Try again", "", "", false, false, RefreshUpdates));
            }
            else if (_updSearch is null) rows.Add(new("Not checked yet", "Press Y to check", "", false, false, null));
            else
            {
                if (kind == 0 && _updLocal is { Reboot: true })
                    rows.Add(new("Restart needed", "Windows is waiting for a restart to finish installing updates. Press A to restart", "Restart", false, false, ShowRestartPrompt));
                var mine = _updSearch.Updates.Where(u => u.Kind == want)
                    .OrderBy(u => u.Severity == "Critical" ? 0 : u.Severity == "Important" ? 1 : 2).ThenBy(u => u.Title).ToList();
                foreach (var u in mine)
                {
                    var update = u;
                    var chip = u.Severity is "Critical" or "Important" ? u.Severity : u.Reboot ? "Restart" : "";
                    var detail = kind == 0
                        ? Join(UpdateText.Size(u.Size), u.Kb.Length > 0 ? "KB" + u.Kb.Replace(", ", ", KB") : "")
                        : Join(u.Maker, u.Date.Length > 0 ? u.Date : "", UpdateText.Size(u.Size));
                    rows.Add(new(UpdateText.OneLine(u.Title, 110), detail, chip, false, false, () => ShowUpdateDetails(update)));
                }
                if (mine.Count == 0)
                    rows.Add(new(kind == 0 ? "Windows is up to date" : "No driver updates from Windows Update", "Checked at " + _updSearch.At.ToString("t"), "", false, false, null));
                else if (Admin.IsElevated)
                    rows.Add(new($"Install all ({mine.Count})", UpdateText.Size(mine.Sum(x => (double)x.Size)), "", false, false, () => ConfirmInstall(kind, mine)));
                else
                    rows.Add(new($"Install all ({mine.Count})", "Needs administrator rights: start Hearthpad with build.ps1", "Locked", true, false, null));
            }
            if (kind == 1 && _updLocal is { } local && local.Drivers.Count > 0)
            {
                rows.Add(new("Installed drivers", "", "", false, true, null));
                string[] order = ["DISPLAY", "MEDIA", "NET", "BLUETOOTH"];
                var sorted = local.Drivers
                    .OrderBy(x => Array.IndexOf(order, x.Class) >= 0 ? Array.IndexOf(order, x.Class) : 9).ThenBy(x => x.Name).ToList();
                foreach (var driver in sorted)
                {
                    var versionText = driver.Version.Length > 0 ? "v" + driver.Version : "";
                    var dateText = driver.Date is { } day ? UpdateText.Day(day) : "";
                    var age = driver.Class == "DISPLAY" ? UpdateText.Age(driver.Date, DateTime.Now) : "";
                    rows.Add(new(UpdateText.OneLine(driver.Name, 80), Join(driver.Maker, versionText, dateText), age, false, false, () => ShowDriverDetails(driver)));
                }
                if (sorted.Any(x => x.Class == "DISPLAY"))
                    rows.Add(new("Graphics drivers: Windows Update is often behind. NVIDIA, AMD and Intel publish the newest versions first.", "", "", false, true, null));
            }
        }
        if (_updLocal is { Problems.Count: > 0 } info)
            foreach (var p in info.Problems.Take(3)) rows.Add(new("Could not read: " + UpdateText.OneLine(p, 140), "", "", false, false, null));
        return rows;
    }

    // ---------- Details ----------

    private void ShowUpdateDetails(UpdateEntry u)
    {
        var parts = new List<string>();
        if (u.Description.Length > 0) parts.Add(UpdateText.OneLine(u.Description, 600));
        var facts = new List<string>();
        if (u.Size > 0) facts.Add("Download: " + UpdateText.Size(u.Size));
        if (u.Kb.Length > 0) facts.Add("Article: KB" + u.Kb.Replace(", ", ", KB"));
        if (u.Maker.Length > 0) facts.Add("Maker: " + u.Maker);
        if (u.Date.Length > 0) facts.Add("Driver date: " + u.Date);
        if (u.Severity.Length > 0) facts.Add("Importance: " + u.Severity);
        facts.Add(u.Reboot ? "Windows may ask for a restart afterwards." : "No restart needed.");
        parts.Add(string.Join("\n", facts));
        var kind = u.Kind == "Driver" ? 1 : 0;
        if (Admin.IsElevated)
            ShowOverlay(UpdateText.OneLine(u.Title, 90), string.Join("\n\n", parts), ("Close", CloseOverlay),
                (kind == 1 ? "Install this driver" : "Install this update", () => { CloseOverlay(); ConfirmInstall(kind, [u]); }));
        else
            ShowOverlay(UpdateText.OneLine(u.Title, 90), string.Join("\n\n", parts) + "\n\nInstalling needs administrator rights.", ("Close", CloseOverlay));
    }

    private void ShowDriverDetails(DriverEntry d)
    {
        var lines = new List<string>();
        if (d.Maker.Length > 0) lines.Add("Maker: " + d.Maker);
        if (d.Version.Length > 0) lines.Add("Version: " + d.Version);
        if (d.Date is { } day) lines.Add("Driver date: " + UpdateText.Day(day));
        ShowOverlay(UpdateText.OneLine(d.Name, 90), string.Join("\n", lines), ("Close", CloseOverlay));
    }

    // ---------- Input ----------

    private int NextUpdRow(int from)
    {
        for (var i = from + 1; i < _updRows.Count; i++)
            if (!_updRows[i].Header) return i;
        return -1;
    }

    private int PrevUpdRow(int from)
    {
        for (var i = from - 1; i >= 0; i--)
            if (!_updRows[i].Header) return i;
        return -1;
    }

    private void ActUpdates(PadButton button)
    {
        if (_updInstalling) return;
        switch (button)
        {
            case PadButton.Left when _updRow < 0 && _updPanel > 0: _updPanel--; PaintUpdates(); break;
            case PadButton.Right when _updRow < 0 && _updPanel < 2: _updPanel++; PaintUpdates(); break;
            case PadButton.Down:
            {
                var next = NextUpdRow(_updRow);
                if (next >= 0) { _updRow = next; PaintUpdates(); ScrollToUpdRow(); }
                break;
            }
            case PadButton.Up when _updRow >= 0: _updRow = PrevUpdRow(_updRow); PaintUpdates(); ScrollToUpdRow(); break;
            case PadButton.Back when _updRow >= 0: _updRow = -1; PaintUpdates(); ScrollToUpdRow(); break;
            case PadButton.Accept: if (_updRow < 0) ActUpdPanel(); else ActUpdRow(); break;
        }
    }

    private void ScrollToUpdRow()
    {
        UpdateLayout();
        if (_updRow < 0) UpdScroller.ScrollToTop();
        else if (_updRow < UpdList.Children.Count)
            ((FrameworkElement)UpdList.Children[_updRow]).BringIntoView(new Rect(0, -50, 1680, 160));
    }

    private void ActUpdRow()
    {
        if (_updRow >= 0 && _updRow < _updRows.Count) _updRows[_updRow].Run?.Invoke();
    }

    private void ActUpdPanel()
    {
        if (_updSearching || _updInstalling) return;
        if (_updPanel is 0 or 1) RefreshUpdates();
    }

    // ---------- Installing ----------

    private void ConfirmInstall(int kind, List<UpdateEntry> items)
    {
        if (_updInstalling || items.Count == 0 || !Admin.IsElevated) return;
        var drivers = kind == 1;
        var noun = drivers ? "driver" : "update";
        var size = UpdateText.Size(items.Sum(x => (double)x.Size));
        var text = $"{items.Count} {noun}{(items.Count == 1 ? "" : "s")}" + (size.Length > 0 ? $" · {size} to download" : "")
            + "\n\nKeep the PC on and Hearthpad open until it is done. It cannot be paused.";
        if (drivers)
        {
            text += "\n\nThe screen may flicker or go black for a moment. Hearthpad first tries to make a restore point; "
                + "if System Protection is off in Windows, it goes on without one.";
            if (items.Any(x => x.Class.Equals("Display", StringComparison.OrdinalIgnoreCase)))
                text += "\n\nThis includes a graphics driver. Windows Update's version can be older than the one from NVIDIA, AMD or Intel.";
        }
        text += "\n\nThe license terms that Windows Update shows for these apply.";
        ShowOverlay($"Install {items.Count} {noun}{(items.Count == 1 ? "" : "s")}?", text,
            ("Cancel", CloseOverlay),
            ("Install", () => { CloseOverlay(); _ = InstallAsync(kind, items); }));
    }

    private async Task InstallAsync(int kind, List<UpdateEntry> items)
    {
        if (_updInstalling) return;
        _updInstalling = true;
        _updInstallKind = kind;
        _updProgress = null;
        _updPanel = kind;
        _updRow = -1;
        if (_page == UpdPage) { UpdateUpdatesStatus(); PaintUpdates(); }
        InstallReport report;
        try
        {
            report = await Updates.InstallAsync(items, kind == 1, progress => Dispatcher.InvokeAsync(() =>
            {
                _updProgress = progress;
                if (_page == UpdPage) { UpdateUpdatesStatus(); PaintUpdates(); }
            }));
        }
        catch (Exception e)
        {
            report = new InstallReport([], false, "", [e.Message]);
        }
        _updInstalling = false;
        _updProgress = null;
        _updError = null;
        // Look again: what was installed is no longer on the list, and the history has new lines.
        _updSearch = null;
        _updLocal = null;
        if (_page == UpdPage) { UpdateUpdatesStatus(); PaintUpdates(); ShowUpdates(); }
        ShowInstallReport(report);
    }

    private void ShowInstallReport(InstallReport report)
    {
        var good = report.Results.Count(r => r.Result is 2 or 3);
        var bad = report.Results.Where(r => r.Result is not (2 or 3)).ToList();
        var lines = new List<string> { good == 0 && bad.Count == 0 ? "Nothing was installed." : $"{good} installed" + (bad.Count > 0 ? $", {bad.Count} failed" : "") + "." };
        foreach (var r in bad.Take(4)) lines.Add($"• {UpdateText.OneLine(r.Title, 70)}: {UpdateText.OneLine(r.Message, 100)}");
        if (report.Restore.Length > 0 && report.Restore != "ok") lines.Add("No restore point was made: " + UpdateText.OneLine(report.Restore, 120));
        foreach (var p in report.Problems.Take(2)) lines.Add("Problem: " + UpdateText.OneLine(p, 140));
        if (report.Reboot) lines.Add("Windows needs a restart to finish.");
        var text = string.Join("\n", lines);
        if (report.Reboot)
            ShowOverlay("Updates installed", text, ("Restart later", CloseOverlay), ("Restart now", () => { CloseOverlay(); RestartNow(); }));
        else
            ShowOverlay(bad.Count == 0 && good > 0 ? "Done" : "Finished with problems", text, ("OK", CloseOverlay));
    }

    private void ShowRestartPrompt() =>
        ShowOverlay("Restart now?", "Save what you are doing first: the PC restarts a few seconds after you confirm.",
            ("Cancel", CloseOverlay), ("Restart now", () => { CloseOverlay(); RestartNow(); }));

    private void RestartNow()
    {
        try
        {
            Updates.Restart();
            ShowOverlay("Restarting…", "The PC restarts in a few seconds.", ("OK", CloseOverlay));
        }
        catch (Exception e)
        {
            ShowError("The restart did not start", e.Message + "\nRestart from the Windows Start menu.");
        }
    }
}
