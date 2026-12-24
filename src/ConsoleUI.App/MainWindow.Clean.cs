using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using ConsoleUI.Clean;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

// Clean Uninstall (CleanWin step CW1), opened with the Menu button.
// List of programs -> the app's OWN uninstaller -> search for leftovers -> remove only the ticked ones
// (they go to the Safe Vault). The engine is in the Clean folder, copied from CleanWin with its safety rules.
public partial class MainWindow
{
    private const int CleanPage = 7;

    private enum CleanScreen { List, Working, Results }

    /// <summary>A started uninstaller whose result is still awaited.</summary>
    private sealed class CleanWatch
    {
        public required InstalledProgram Program { get; init; }
        public Process? Process { get; init; }
        public ProcessTree? Tree { get; init; }
        public required string Launcher { get; init; }
        public required bool Silent { get; init; }
        public required HashSet<string> IdsAtStart { get; init; }
        public required RemovalCheck Check { get; init; }
        public required TraceProfile Traces { get; init; }
        public DateTime Started { get; } = DateTime.UtcNow;
        public DateTime? ClosedSince { get; set; }
    }

    /// <summary>One leftover on the results screen.</summary>
    private sealed class CleanRes
    {
        public required Residue Item { get; init; }
        public bool CanRemove { get; init; }
        public string Note { get; set; } = "";
        public bool Selected { get; set; }
    }

    /// <summary>One line of the section. Program and Res are set for program and leftover lines.</summary>
    private sealed record CLine(SetRow Row, InstalledProgram? Program = null, CleanRes? Res = null, InfoRow? Info = null);

    private static readonly TimeSpan CleanMaxWait = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan CleanMaxSilent = TimeSpan.FromMinutes(15);
    private static readonly Color Amber = Color.FromRgb(0xF2, 0xB3, 0x6B);

    private readonly DispatcherTimer _cleanTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private CleanScreen _cleanScreen = CleanScreen.List;
    private int _cleanReturn = HomePage;
    private List<InstalledProgram> _cleanAll = [];
    private bool _cleanLoaded, _cleanLoading, _cleanBusy, _cleanFinishing, _cleanTimerHooked;
    private string _cleanFilter = "";
    private int _cleanRow = -1;
    private List<CLine> _cleanLines = [];
    private readonly List<Border> _cleanBorders = [];
    private readonly Dictionary<string, Border> _cleanIcons = [];
    private int _cleanIconRun;
    private CleanWatch? _cleanWatch;

    // Results
    private InstalledProgram? _resProgram, _resBroken;
    private List<CleanRes> _resRows = [];
    private bool _resExpert, _resRemoved;
    private (InstalledProgram Program, List<CleanRes> Rows, bool Expert, bool Broken)? _cleanPending;

    private bool CleanExpert => AppSettings.Current.ExpertMode;

    // ---------- Opening and leaving ----------

    private void OpenClean()
    {
        if (_page == CleanPage) return;
        _cleanReturn = _page;
        ShowPage(CleanPage);
    }

    private void ShowClean()
    {
        Remember();
        _page = CleanPage;
        _onBar = false;
        foreach (var (text, line) in new[] { (HomeTab, HomeLine), (GamesTab, GamesLine), (AppsTab, AppsLine), (SetTab, SetLine) })
        {
            text.Foreground = Theme("Muted");
            line.BorderBrush = Brushes.Transparent;
        }
        _glow.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(ToColor(ThemeRgb("Background")), TimeSpan.FromMilliseconds(250)));
        SubBar.Visibility = HomeView.Visibility = HomeBg.Visibility = HomeAura.Visibility = Visibility.Collapsed;
        ConnView.Visibility = UpdView.Visibility = SetView.Visibility = MaintView.Visibility = Visibility.Collapsed;
        Hero.Visibility = Scroller.Visibility = Bar.Visibility = Empty.Visibility = Visibility.Collapsed;
        CleanView.Visibility = Visibility.Visible;
        _tiles.Clear();
        _selected = -1;
        Status.Text = "";

        if (!_cleanTimerHooked)
        {
            _cleanTimerHooked = true;
            _cleanTimer.Tick += async (_, _) => await CleanTickAsync();
        }
        BuildCleanBar();
        if (_cleanPending is { } pending)
        {
            _cleanPending = null;
            ApplyResults(pending.Program, pending.Rows, pending.Expert, pending.Broken);
            return;
        }
        if (_cleanArea != AreaPrograms)
        {
            EnterArea();
            return;
        }
        if (!_cleanLoaded && !_cleanLoading) _ = LoadCleanAsync();
        else PaintClean();
    }

    private void BackClean()
    {
        if (_cleanArea != AreaPrograms)
        {
            if (!BackArea()) ShowPage(_cleanReturn == CleanPage ? HomePage : _cleanReturn);
            return;
        }
        switch (_cleanScreen)
        {
            case CleanScreen.Working:
                _cleanScreen = CleanScreen.List;
                _cleanRow = -1;
                PaintClean();
                break;
            case CleanScreen.Results:
                var open = _resRows.Count(r => r.CanRemove);
                if (open == 0) LeaveResults();
                else Confirm("Leave without removing?",
                    Words.Count(open, "leftover is", "leftovers are") + " still there. After this, the app cannot be searched again.",
                    "Leave", LeaveResults);
                break;
            default:
                ShowPage(_cleanReturn == CleanPage ? HomePage : _cleanReturn);
                break;
        }
    }

    private void LeaveResults()
    {
        _resRows = [];
        _resProgram = _resBroken = null;
        _cleanScreen = CleanScreen.List;
        _cleanRow = -1;
        Status.Text = "";
        _ = LoadCleanAsync();
    }

    // ---------- Reading the programs ----------

    private async Task LoadCleanAsync()
    {
        if (_cleanLoading) return;
        _cleanLoading = true;
        Status.Text = "Reading programs…";
        if (_page == CleanPage) PaintClean();
        try
        {
            var list = await Task.Run(ProgramScanner.Scan);
            var old = _cleanAll.ToDictionary(p => p.Id, p => p);
            foreach (var p in list)
            {
                if (old.TryGetValue(p.Id, out var before)) p.Icon = before.Icon;
                p.ExpertView = CleanExpert;
            }
            _cleanAll = list;
            _cleanLoaded = true;
            _ = LoadCleanIconsAsync(++_cleanIconRun);
        }
        catch (Exception e)
        {
            ShowError("The programs could not be read", e.Message);
        }
        finally
        {
            _cleanLoading = false;
            if (_page == CleanPage)
            {
                if (_cleanWatch is null) Status.Text = "";
                PaintClean();
            }
        }
    }

    private async Task LoadCleanIconsAsync(int run)
    {
        var all = _cleanAll;
        foreach (var p in all.Where(p => p.Icon is null).ToList())
        {
            if (run != _cleanIconRun) return;
            var icon = await Task.Run(() =>
            {
                try { return IconLoader.Load(p, ProgramFolders.Resolve(p, all)); }
                catch { return null; }
            });
            if (icon is null || run != _cleanIconRun) continue;
            p.Icon = icon;
            if (_cleanIcons.TryGetValue(p.Id, out var holder))
                holder.Child = new Image { Source = icon, Width = 44, Height = 44 };
        }
    }

    // ---------- Building the lines ----------

    private bool CleanShown(InstalledProgram p)
    {
        if (!CleanExpert && p.IsBroken) return false;
        return _cleanFilter.Length == 0
               || p.Name.Contains(_cleanFilter, StringComparison.OrdinalIgnoreCase)
               || p.Publisher.Contains(_cleanFilter, StringComparison.OrdinalIgnoreCase);
    }

    private List<CLine> ListLines()
    {
        var lines = new List<CLine>();
        if (_cleanWatch is { } w)
            lines.Add(new(new($"Still waiting for {w.Program.Name}", "Press A to see it", "", false,
                () => { _cleanScreen = CleanScreen.Working; _cleanRow = -1; PaintClean(); })));
        lines.Add(new(new("Mode",
            CleanExpert ? "Expert: drivers, runtimes and broken apps are unlocked" : "Guided: drivers and runtimes are locked",
            CleanExpert ? "Expert" : "Guided", false, ToggleCleanMode, _ => ToggleCleanMode())));
        lines.Add(new(new("Search", _cleanFilter.Length > 0 ? "“" + _cleanFilter + "”" : "Type part of a name", "", false, AskCleanSearch)));
        var shown = _cleanAll.Where(CleanShown).ToList();
        lines.Add(new(new(_cleanLoaded ? Words.Count(shown.Count, "program", "programs") : "Reading programs…", "", "", false, null, null, true)));
        foreach (var p in shown)
        {
            var program = p;
            lines.Add(new(new(p.Name, "", "", false, () => ActCleanProgram(program)), program));
        }
        if (_cleanLoaded && shown.Count == 0) lines.Add(new(new("No program matches", "", "", false, null)));
        return lines;
    }

    private List<CleanRes> ResVisible() =>
        _resExpert ? _resRows : _resRows.Where(r => r.Item.Kind is ResidueKind.Folder or ResidueKind.File).ToList();

    private List<CLine> ResultLines()
    {
        var lines = new List<CLine>();
        var visible = ResVisible();
        var removable = visible.Where(r => r.CanRemove).ToList();
        var chosen = removable.Count(r => r.Selected);
        var hidden = _resRows.Count - _resRows.Count(r => r.Item.Kind is ResidueKind.Folder or ResidueKind.File);

        lines.Add(new(new(chosen == 0 ? "Remove selected" : "Remove " + chosen + " selected", "Goes to the Safe Vault", "", chosen == 0,
            chosen == 0 ? null : RemoveSelected)));
        if (removable.Count > 0)
            lines.Add(new(new(removable.All(r => r.Selected) ? "Clear selection" : "Select all", "", "", false, ToggleAllResults)));
        if (!_resExpert && hidden > 0)
            lines.Add(new(new("Show " + hidden + (hidden == 1 ? " technical item" : " technical items"), "Registry, services and tasks", "", false,
                () => { _resExpert = true; PaintClean(); })));
        foreach (var r in visible)
        {
            var res = r;
            lines.Add(new(new(res.Item.Location, "", "", !res.CanRemove, res.CanRemove ? () => ToggleRes(res) : null), null, res));
        }
        if (visible.Count == 0)
            lines.Add(new(new(_resRows.Count == 0 ? (_resRemoved ? "Nothing left to remove" : "Nothing left behind") : "No files or folders left behind",
                "", "", false, null)));
        if (visible.Count == 0 || _resRows.Count == 0)
            lines.Add(new(new("Done", "", "", false, LeaveResults)));
        return lines;
    }

    private List<CLine> WorkingLines()
    {
        var lines = new List<CLine>();
        if (_cleanWatch is not null) lines.Add(new(new("Stop waiting", "The app is still watched: its leftovers appear when it is gone", "", false, StopWaitingClean)));
        else lines.Add(new(new("Done", "", "", false, () => { _cleanScreen = CleanScreen.List; _cleanRow = -1; PaintClean(); })));
        return lines;
    }

    private (string Title, string Sub) CleanHeading()
    {
        if (_cleanArea != AreaPrograms) return AreaHeading();
        switch (_cleanScreen)
        {
            case CleanScreen.Working when _cleanWatch is { } w:
                return ("Uninstalling " + w.Program.Name,
                    (w.Launcher.Length > 0 ? "Waiting for " + w.Launcher + " to remove it. Confirm in its window."
                        : w.Silent ? "Running the app's own uninstaller without questions…"
                        : "The app's own uninstaller is open: finish it with the mouse, then come back.")
                    + " Hearthpad looks for leftovers as soon as it is gone.");
            case CleanScreen.Results when _resProgram is { } p:
                var title = _resBroken is null ? p.Name + " was uninstalled" : "Leftovers of " + p.Name;
                if (_resRows.Count == 0)
                    return (title, _resRemoved ? "All leftovers were removed." : "No leftovers were found.");
                var kept = _resRows.Count(r => !r.CanRemove);
                return (title, Words.Count(_resRows.Count, "leftover", "leftovers")
                    + ". Tick what to remove: it goes to the Safe Vault for " + AppSettings.Current.VaultDays + " days."
                    + (kept > 0 ? " " + kept + " protected: the line says why." : ""));
            default:
                return ("Clean Uninstall",
                    "Uninstall an app with its own uninstaller, then remove what it left behind. Nothing is deleted without your choice.");
        }
    }

    private List<(string, string)> CleanHints() => _cleanArea != AreaPrograms ? AreaHints() : _cleanScreen switch
    {
        CleanScreen.Results => [("A", "Tick"), ("X", "All / none"), ("Y", "Remove selected"), ("B", "Done")],
        CleanScreen.Working => [("A", "Select"), ("LB RB", "Sections"), ("B", "Back")],
        _ => [("A", "Select"), ("LB RB", "Sections"), ("LT RT", "Page"), ("Y", "Rescan"), ("B", "Back")],
    };

    // ---------- Painting ----------

    private void PaintClean()
    {
        if (_page != CleanPage) return;
        var (title, sub) = CleanHeading();
        CleanTitle.Text = title;
        CleanSub.Text = sub;
        PaintCleanBar();
        _cleanLines = _cleanArea != AreaPrograms ? AreaLines() : _cleanScreen switch
        {
            CleanScreen.Results => ResultLines(),
            CleanScreen.Working => WorkingLines(),
            _ => ListLines(),
        };
        if (_cleanRow < 0 || _cleanRow >= _cleanLines.Count || _cleanLines[_cleanRow].Row.Run is null)
            _cleanRow = _cleanLines.FindIndex(l => l.Row.Run is not null);

        PaintCleanHero();
        CleanList.Children.Clear();
        _cleanBorders.Clear();
        _cleanIcons.Clear();
        for (var i = 0; i < _cleanLines.Count; i++)
        {
            var index = i;
            var line = _cleanLines[i];
            var border = line.Info is not null ? MakeInfoRow(line.Info)
                : line.Program is not null ? MakeProgramRow(line.Program)
                : line.Res is not null ? MakeResultRow(line.Res)
                : MakeSetRow(line.Row, _cleanRow == i, () => { });
            if (line.Row.Run is not null || line.Row.Header is false)
                border.MouseLeftButtonUp += (_, _) =>
                {
                    if (_cleanBusy || _cleanLines[index].Row.Run is null) return;
                    SelectCleanRow(index, false);
                    _cleanLines[index].Row.Run!();
                };
            _cleanBorders.Add(border);
            CleanList.Children.Add(border);
            StyleCleanRow(i);
        }
        UpdateHints();
        if (_cleanRow >= 0) ScrollToCleanRow();
        else CleanScroller.ScrollToTop();
    }

    private void StyleCleanRow(int i)
    {
        if (i < 0 || i >= _cleanBorders.Count) return;
        var line = _cleanLines[i];
        if (line.Row.Header) return;
        var selected = i == _cleanRow;
        var border = _cleanBorders[i];
        border.Background = new SolidColorBrush(selected ? Color.FromRgb(0x26, 0x2A, 0x32) : ToColor(ThemeRgb("Surface")));
        border.BorderBrush = selected ? Theme("Selection") : Brushes.Transparent;
    }

    private void SelectCleanRow(int index, bool scroll)
    {
        var old = _cleanRow;
        _cleanRow = index;
        StyleCleanRow(old);
        StyleCleanRow(index);
        PaintCleanHero();
        if (scroll) ScrollToCleanRow();
    }

    private void ScrollToCleanRow()
    {
        UpdateLayout();
        if (_cleanRow >= 0 && _cleanRow < _cleanBorders.Count)
            _cleanBorders[_cleanRow].BringIntoView(new Rect(0, -50, 1680, 180));
    }

    private Border MakeProgramRow(InstalledProgram p)
    {
        var holder = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 20, 0), VerticalAlignment = VerticalAlignment.Center };
        if (p.Icon is { } icon) holder.Child = new Image { Source = icon, Width = 44, Height = 44 };
        else
        {
            holder.Background = Palette.Brush(p.BadgeColor);
            holder.Child = new TextBlock { Text = p.Initial, FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        }
        _cleanIcons[p.Id] = holder;

        var detail = string.Join("  ·  ", new[] { p.Version, p.Publisher, p.InstallDate }.Where(t => t.Length > 0));
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = p.Name, FontSize = 25, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme(p.IsLocked ? "Muted" : "Text") });
        if (detail.Length > 0)
            texts.Children.Add(new TextBlock { Text = detail, FontSize = 17, Foreground = Theme("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });

        var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (p.SizeText.Length > 0) chips.Children.Add(MakeChip(p.SizeText, LightText));
        var status = p.IsLocked ? "Locked · " + p.ProtectionKind : p.IsProtected ? p.ProtectionKind : p.IsBroken ? p.Health.ToString() : "";
        if (status.Length > 0) chips.Children.Add(MakeChip(status, Amber));

        var grid = new Grid { Margin = new Thickness(28, 0, 28, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(holder);
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        Grid.SetColumn(chips, 2);
        grid.Children.Add(chips);
        return CleanFrame(grid);
    }

    private Border MakeResultRow(CleanRes r)
    {
        var box = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2.5), Margin = new Thickness(0, 0, 18, 0),
            VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = Theme(r.CanRemove ? "Soft" : "Muted"),
            Background = r.Selected ? Theme("Text") : Brushes.Transparent,
            Opacity = r.CanRemove ? 1 : 0.4,
            Child = r.Selected
                ? new TextBlock { Text = "✓", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Theme("Background"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                : null
        };
        var dotColor = r.Item.Risk switch { 1 => Color.FromRgb(0x4C, 0xC3, 0x8A), 2 => Amber, _ => Color.FromRgb(0xE5, 0x57, 0x4B) };
        var dot = new Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(dotColor), Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };

        var reason = _resExpert ? r.Item.Summary : r.Item.Risk switch
        {
            1 => "Left behind by this app",
            2 => "Has a similar name: check before removing",
            _ => "May contain your settings or personal files"
        };
        if (r.Note.Length > 0) reason = r.Note + " · " + reason;
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = r.Item.Location, FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = Theme(r.CanRemove ? "Text" : "Muted") });
        texts.Children.Add(new TextBlock { Text = reason, FontSize = 17, Foreground = Theme("Muted"), TextTrimming = TextTrimming.CharacterEllipsis });

        var chip = MakeChip(r.Item.RiskLabel, dotColor);
        chip.Margin = new Thickness(0);
        chip.VerticalAlignment = VerticalAlignment.Center;

        var grid = new Grid { Margin = new Thickness(28, 0, 28, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(box);
        Grid.SetColumn(dot, 1);
        grid.Children.Add(dot);
        Grid.SetColumn(texts, 2);
        grid.Children.Add(texts);
        Grid.SetColumn(chip, 3);
        grid.Children.Add(chip);
        return CleanFrame(grid);
    }

    private static Border CleanFrame(UIElement content) => new()
    {
        Width = 1680, Height = 84, CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(3), Margin = new Thickness(0, 0, 0, 12),
        HorizontalAlignment = HorizontalAlignment.Left, Child = content, Cursor = Cursors.Hand
    };

    // ---------- Input ----------

    private void ActClean(PadButton button)
    {
        if (_cleanBusy) return;
        if (button is PadButton.PreviousTab or PadButton.NextTab)
        {
            StepArea(button == PadButton.NextTab ? 1 : -1);
            return;
        }
        if (_cleanArea != AreaPrograms && ActArea(button)) return;
        switch (button)
        {
            case PadButton.Down: MoveClean(1); break;
            case PadButton.Up: MoveClean(-1); break;
            case PadButton.NextCategory: MoveClean(8); break;
            case PadButton.PreviousCategory: MoveClean(-8); break;
            case PadButton.Left or PadButton.Right
                when _cleanRow >= 0 && _cleanRow < _cleanLines.Count && _cleanLines[_cleanRow].Row.Adjust is { } adjust:
                adjust(button == PadButton.Right ? 1 : -1);
                break;
            case PadButton.Accept:
                if (_cleanRow >= 0 && _cleanRow < _cleanLines.Count) _cleanLines[_cleanRow].Row.Run?.Invoke();
                break;
            case PadButton.Back or PadButton.Menu: BackClean(); break;
            case PadButton.Options when _cleanScreen == CleanScreen.Results: ToggleAllResults(); break;
            case PadButton.Refresh:
                if (_cleanScreen == CleanScreen.Results) { if (_resRows.Any(r => r.CanRemove && r.Selected)) RemoveSelected(); }
                else if (_cleanScreen == CleanScreen.List) _ = LoadCleanAsync();
                break;
        }
    }

    private void MoveClean(int by)
    {
        if (_cleanLines.Count == 0) return;
        var step = Math.Sign(by);
        var target = _cleanRow;
        // Move |by| selectable lines, stopping at the ends.
        for (var moved = 0; moved < Math.Abs(by); moved++)
        {
            var next = target + step;
            while (next >= 0 && next < _cleanLines.Count && _cleanLines[next].Row.Run is null) next += step;
            if (next < 0 || next >= _cleanLines.Count) break;
            target = next;
        }
        if (target != _cleanRow && target >= 0) SelectCleanRow(target, true);
    }

    // ---------- List actions ----------

    private void CleanInfo(string title, string text) => ShowOverlay(title, text, ("OK", CloseOverlay));

    private void ToggleCleanMode()
    {
        if (CleanExpert) { SetCleanMode(false); return; }
        Confirm("Switch to Expert mode?",
            "Expert unlocks drivers, runtimes and broken apps, and shows technical items such as registry keys and services. Removing the wrong one can break Windows or other apps.",
            "Switch to Expert", () => SetCleanMode(true));
    }

    private void SetCleanMode(bool expert)
    {
        AppSettings.Current.ExpertMode = expert;
        AppSettings.Current.Save();
        foreach (var p in _cleanAll) p.ExpertView = expert;
        PaintClean();
    }

    private void AskCleanSearch() => AskText("Search programs", false, true, text =>
    {
        _cleanFilter = text.Trim();
        _cleanRow = -1;
        PaintClean();
    });

    private void ActCleanProgram(InstalledProgram p)
    {
        if (RepairEngine.Busy || _tempBusy)
        {
            CleanInfo("Another job is running", "Wait until the check or the cleaning in progress is finished, then uninstall.");
            return;
        }
        if (_cleanWatch is not null)
        {
            CleanInfo("Another uninstall is running", "Wait until " + _cleanWatch.Program.Name + " is finished, or stop waiting for it first.");
            return;
        }
        if (p.IsLocked)
        {
            CleanInfo(p.Name + " is locked", p.ProtectionReason + "\n\nSwitch to Expert mode (first line of the list) to remove it.");
            return;
        }
        if (p.IsBroken)
        {
            if (!p.CanCleanUp)
                CleanInfo(p.Name + " is offline", "It is on a drive that is not connected, so nothing is known about it and nothing is removed.");
            else if (!CleanExpert)
                CleanInfo(p.Name + " has no working uninstaller", "Switch to Expert mode (first line of the list) to search for its leftovers.");
            else
                Confirm("Remove leftovers of " + p.Name + "?",
                    (p.Health == ProgramHealth.Orphaned
                        ? "The app's files are gone. Hearthpad will search for what is left."
                        : "There is no uninstaller to run, and the app may still work. Hearthpad will search for its files.")
                    + "\n\nNothing is removed until you choose it on the next screen.",
                    "Search", () => _ = CleanUpAsync(p));
            return;
        }

        var launcher = ProgramFolders.LauncherName(p);
        var silent = SilentUninstall.Plan(p) is not null;
        var message = launcher.Length > 0
            ? "This app is removed through " + launcher + ". Confirm the removal in its window."
            : silent
                ? "It is uninstalled here, without other windows. If the app is running, it is closed first."
                : "This app's uninstaller has no silent way, so its own window opens (use the mouse there). If the app is running, it is closed first.";
        if (p.IsProtected) message = p.ProtectionKind + ": " + p.ProtectionReason + "\n\n" + message;
        Confirm("Uninstall " + p.Name + "?", message, "Uninstall", () => _ = StartCleanUninstallAsync(p, silent));
    }

    // ---------- Uninstalling ----------

    private async Task StartCleanUninstallAsync(InstalledProgram p, bool silent)
    {
        if (_cleanBusy || _cleanWatch is not null) return;
        _cleanBusy = true;
        Status.Text = "Starting…";
        try
        {
            var all = _cleanAll;
            var expert = CleanExpert;
            var started = await Task.Run(() =>
            {
                var check = new RemovalCheck(p, all); // before starting: remembers what exists now
                var traces = TraceProfile.Capture(p, all);
                var ids = all.Select(x => x.Id).ToHashSet();
                ForceClose.For(p, all); // forced: a running app must not block its own removal
                QuietStart.Stop();
                var process = UninstallRunner.Start(p, expert, silent, out var error);
                return (check, traces, ids, process, error);
            });
            if (started.process is null && started.error.Length > 0)
            {
                Status.Text = "";
                CleanInfo("The uninstaller could not start", p.Name + "\n\n" + started.error);
                return;
            }

            var launcher = ProgramFolders.LauncherName(p);
            ProcessTree? tree = null;
            try { if (started.process is not null && launcher.Length == 0) tree = new ProcessTree(started.process.Id); }
            catch (InvalidOperationException) { /* no process to follow */ }

            _cleanWatch = new CleanWatch
            {
                Program = p, Process = started.process, Tree = tree, Launcher = launcher, Silent = silent,
                IdsAtStart = started.ids, Check = started.check, Traces = started.traces
            };
            _cleanScreen = CleanScreen.Working;
            _cleanRow = -1;
            Status.Text = "Waiting…";
            _cleanTimer.Start();
        }
        catch (Exception e)
        {
            Status.Text = "";
            ShowError("The uninstall could not start", e.Message);
        }
        finally
        {
            _cleanBusy = false;
            PaintClean();
        }
    }

    private void StopWaitingClean()
    {
        // The app stays watched: if it is removed later, its leftovers are shown.
        _cleanScreen = CleanScreen.List;
        _cleanRow = -1;
        PaintClean();
    }

    private async Task CleanTickAsync()
    {
        var w = _cleanWatch;
        if (w is null) { _cleanTimer.Stop(); return; }
        if (_cleanFinishing) return;
        var running = w.Tree?.IsRunning();

        if (w.Check.IsRemoved())
        {
            _cleanFinishing = true;
            try { await CleanFinishAsync(w); }
            catch (Exception e)
            {
                _cleanWatch = null;
                Status.Text = "";
                ShowError("The leftover search failed", e.Message);
                if (_page == CleanPage) { _cleanScreen = CleanScreen.List; PaintClean(); }
            }
            finally
            {
                w.Process?.Dispose();
                _cleanFinishing = false;
            }
            return;
        }

        // A silent uninstaller that ends and leaves the app there has failed without saying it.
        if (w.Silent && running == false && UninstallRunner.EntryExists(w.Program))
        {
            w.ClosedSince ??= DateTime.UtcNow;
            if (DateTime.UtcNow - w.ClosedSince > TimeSpan.FromSeconds(30))
            {
                var p = w.Program;
                _cleanWatch = null;
                _cleanTimer.Stop();
                Status.Text = "";
                _cleanScreen = CleanScreen.List;
                if (_page == CleanPage) PaintClean();
                Confirm(p.Name + " was not removed",
                    "Its silent uninstaller ended without removing it. Open the app's own uninstaller, with its windows?",
                    "Open it", () => _ = StartCleanUninstallAsync(p, false));
            }
        }
        else w.ClosedSince = null;

        // Too long: free the screen. The app is still watched.
        if (_cleanScreen == CleanScreen.Working && DateTime.UtcNow - w.Started > (w.Silent ? CleanMaxSilent : CleanMaxWait))
            StopWaitingClean();
    }

    private async Task CleanFinishAsync(CleanWatch w)
    {
        var p = w.Program;
        Status.Text = p.Name + " was uninstalled. Searching for leftovers…";

        // A short moment for the uninstaller to close: at most 3 seconds.
        for (var i = 0; i < 60 && w.Tree?.IsRunning() == true; i++) await Task.Delay(50);
        await Task.Delay(150);

        var now = await Task.Run(ProgramScanner.Scan);
        if (CleanWasUpdated(w, now)) { CleanEndWatch(p.Name + " was updated, not uninstalled."); return; }

        var rows = await Task.Run(() =>
        {
            var residues = ResidueScanner.Scan(p, now, w.Traces)
                .Where(r => r.Kind is not (ResidueKind.Folder or ResidueKind.File) || Directory.Exists(r.Location) || File.Exists(r.Location))
                .ToList();
            return BuildResultRows(p, null, residues);
        });

        var after = await Task.Run(ProgramScanner.Scan);
        if (CleanWasUpdated(w, after)) { CleanEndWatch(p.Name + " was updated, not uninstalled."); return; }

        _cleanAll = after;
        foreach (var x in _cleanAll) x.ExpertView = CleanExpert;
        _cleanWatch = null;
        _cleanTimer.Stop();
        Status.Text = "";
        if (_page == CleanPage) ApplyResults(p, rows, CleanExpert, false);
        else
        {
            _cleanPending = (p, rows, CleanExpert, false);
            Status.Text = p.Name + " was uninstalled: press ☰ to see what is left";
        }
    }

    private void CleanEndWatch(string message)
    {
        _cleanWatch = null;
        _cleanTimer.Stop();
        Status.Text = message;
        _cleanScreen = CleanScreen.List;
        _cleanRow = -1;
        _ = LoadCleanAsync();
    }

    private static bool CleanWasUpdated(CleanWatch w, List<InstalledProgram> now) =>
        now.Any(x => x.Name == w.Program.Name && x.Version != w.Program.Version && !w.IdsAtStart.Contains(x.Id));

    // A broken program has no uninstaller: only its leftovers are searched.
    private async Task CleanUpAsync(InstalledProgram chosen)
    {
        if (_cleanBusy) return;
        _cleanBusy = true;
        Status.Text = "Searching the whole PC. This can take a minute…";
        try
        {
            var list = await Task.Run(ProgramScanner.Scan);
            var p = list.FirstOrDefault(x => x.Id == chosen.Id);
            if (p is null || !p.CanCleanUp)
            {
                CleanInfo("The list has changed", chosen.Name + " is no longer in the same state. Check the list and try again.");
                _cleanAll = list;
                return;
            }
            _cleanAll = list;
            foreach (var x in _cleanAll) x.ExpertView = CleanExpert;
            var rows = await Task.Run(() =>
                BuildResultRows(p, p, ResidueScanner.Scan(p, list, TraceProfile.Capture(p, list))));
            Status.Text = "";
            ApplyResults(p, rows, true, true);
        }
        catch (Exception e)
        {
            Status.Text = "";
            ShowError("The leftover search failed", e.Message);
        }
        finally
        {
            _cleanBusy = false;
            if (_page == CleanPage && _cleanScreen == CleanScreen.List) PaintClean();
        }
    }

    // ---------- Leftovers ----------

    // Runs away from the interface (the guard reads the installed programs).
    private static List<CleanRes> BuildResultRows(InstalledProgram p, InstalledProgram? broken, List<Residue> residues)
    {
        var guard = new SafetyGuard(broken?.Id ?? "");
        var rows = new List<CleanRes>();
        foreach (var r in residues)
        {
            var refusal = guard.Check(r);
            rows.Add(new CleanRes
            {
                Item = r, CanRemove = refusal.Length == 0, Note = refusal,
                // Only what certainly belongs to the program is ticked in advance.
                Selected = refusal.Length == 0 && r.Risk == 1 && !r.PersonalData && !p.IsProtected
            });
        }
        return rows;
    }

    private void ApplyResults(InstalledProgram p, List<CleanRes> rows, bool expert, bool broken)
    {
        _resProgram = p;
        _resBroken = broken ? p : null;
        _resRows = rows;
        _resExpert = expert;
        _resRemoved = false;
        _cleanArea = AreaPrograms;
        _cleanScreen = CleanScreen.Results;
        _cleanRow = -1;
        PaintClean();
    }

    private void ToggleRes(CleanRes r)
    {
        r.Selected = !r.Selected;
        PaintClean();
    }

    private void ToggleAllResults()
    {
        var rows = ResVisible().Where(r => r.CanRemove).ToList();
        var tick = rows.Any(r => !r.Selected);
        foreach (var r in rows) r.Selected = tick;
        PaintClean();
    }

    private void RemoveSelected()
    {
        var chosen = ResVisible().Where(r => r.CanRemove && r.Selected).ToList();
        if (chosen.Count == 0 || _cleanBusy || _resProgram is null) return;
        var broken = _resBroken;
        var program = _resProgram.Name;
        var personal = chosen.Count(r => r.Item.PersonalData);
        var doubtful = chosen.Count(r => r.Item.Risk > 1);
        // Once its entry is gone, a broken program can no longer be searched again.
        var leavesBehind = broken is not null
            && chosen.Any(r => r.Item.Location == broken.RegistryPath)
            && _resRows.Any(r => r.CanRemove && !chosen.Contains(r));

        var message = Words.Count(chosen.Count, "item", "items") + " will be moved to the Safe Vault."
            + (doubtful == 1 ? "\n\n1 of them is marked Check or Careful: make sure it really is a leftover."
                : doubtful > 1 ? "\n\n" + doubtful + " of them are marked Check or Careful: make sure they really are leftovers." : "")
            + (personal > 0 ? "\n\n" + personal + " may contain your personal files. They are kept in the Vault, not deleted." : "")
            + (leavesBehind ? "\n\nThe app will leave the list: what you did not tick cannot be searched again." : "");
        Confirm("Remove leftovers?", message, "Remove", () => _ = DoRemoveAsync(chosen, broken, program));
    }

    private async Task DoRemoveAsync(List<CleanRes> chosen, InstalledProgram? broken, string program)
    {
        _cleanBusy = true;
        Status.Text = "Removing…";
        PaintClean();
        try
        {
            // Services and tasks first (they may keep files in use), then the deepest items.
            // The entry of a broken program goes last, and only if everything else worked.
            var entry = broken?.RegistryPath;
            var ordered = chosen
                .OrderBy(r => r.Item.Location == entry)
                .ThenBy(r => r.Item.Kind switch { ResidueKind.Service => 0, ResidueKind.ScheduledTask => 1, _ => 2 })
                .ThenByDescending(r => r.Item.Location.Length)
                .ToList();

            var results = await Task.Run(() =>
            {
                if (broken is not null)
                {
                    // The drive may have been unplugged, or the program reinstalled, meanwhile.
                    var now = ProgramScanner.Scan().FirstOrDefault(x => x.Id == broken.Id);
                    if (now is not null && !now.CanCleanUp)
                        throw new InvalidOperationException("The state of this app has changed, so nothing was removed. Go back and rescan the list.");
                }
                var guard = new SafetyGuard(broken?.Id ?? "");
                var session = Quarantine.NewSession(program);
                var done = new List<(CleanRes Row, string Error)>();
                foreach (var row in ordered)
                {
                    var error = row.Item.Location == entry && done.Any(d => d.Error.Length > 0)
                        ? "Kept in the list so that you can try again"
                        : guard.Check(row.Item); // checked again at the moment of removal
                    if (error.Length == 0) error = Quarantine.Remove(row.Item, session, permanent: false);
                    done.Add((row, error));
                }
                return done;
            });

            foreach (var (row, error) in results)
            {
                if (error.Length == 0) { _resRows.Remove(row); _resRemoved = true; }
                else { row.Note = "Not removed: " + error; row.Selected = false; }
            }
            var failed = results.Count(r => r.Error.Length > 0);
            var restart = results.Any(r => r.Error.Length == 0 && r.Row.Item.Kind is ResidueKind.Service or ResidueKind.PathEntry);
            var allDone = failed == 0 && _resRows.Count == 0;
            ShowOverlay(failed == 0 ? "Leftovers removed" : "Some items were not removed",
                (results.Count - failed) + " removed" + (failed > 0 ? ", " + failed + " not removed (see the list)." : ".")
                + (restart ? "\n\nRestart Windows to complete the change." : ""),
                ("OK", () => { CloseOverlay(); if (allDone) LeaveResults(); }));
        }
        catch (Exception e)
        {
            ShowError("Removal stopped", e.Message);
        }
        finally
        {
            _cleanBusy = false;
            Status.Text = "";
            if (_page == CleanPage && _cleanScreen == CleanScreen.Results) PaintClean();
        }
    }
}
