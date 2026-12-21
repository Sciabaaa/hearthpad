using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ConsoleUI.Clean;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

// The shared look of the sections: a calm colored panel for what is selected, and a status strip at the bottom.
public partial class MainWindow
{
    private readonly record struct Seg(double Weight, Color Color, string Label);

    private static readonly Color[] StripColors =
    [
        Color.FromRgb(0x7B, 0x6D, 0xF0), Color.FromRgb(0xF0, 0xA0, 0x3C), Color.FromRgb(0xE8, 0x58, 0x8C),
        Color.FromRgb(0x4A, 0xA3, 0xFF), Color.FromRgb(0x3F, 0xBF, 0x8F), Color.FromRgb(0x8A, 0x8A, 0x94)
    ];

    private static readonly Color StripGray = Color.FromRgb(0x5A, 0x5E, 0x6A);

    // The color of the panel in each Clean area when no program gives its own.
    private static readonly Rgb[] AreaTints =
    [
        new Rgb(120, 100, 170), new Rgb(86, 120, 185), new Rgb(70, 140, 115), new Rgb(176, 112, 72), new Rgb(100, 108, 180)
    ];

    // ---------- Panel ----------

    private void PaintHeroCard(Border card, Rgb? tint)
    {
        var (top, bottom, _) = PanelColors(tint ?? new Rgb(110, 114, 126));
        card.Background = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(1, 1));
    }

    /// <summary>The panel at the top of Clean: the selected program, or the area itself.</summary>
    private void PaintCleanHero()
    {
        var (title, sub) = CleanHeading();
        ImageSource? icon = null;
        Rgb? tint = null;
        if (_cleanArea == AreaPrograms && _cleanScreen == CleanScreen.List && _cleanRow >= 0 && _cleanRow < _cleanLines.Count
            && _cleanLines[_cleanRow].Program is { } p)
        {
            title = p.Name;
            sub = string.Join("  ·  ", new[] { p.Version, p.Publisher, p.SizeText }.Where(t => t.Length > 0));
            icon = p.Icon;
            tint = ColorOf(icon as BitmapSource);
        }
        CleanTitle.Text = title;
        CleanSub.Text = sub;
        CleanHeroIcon.Source = icon;
        CleanHeroIcon.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
        PaintHeroCard(CleanHero, tint ?? AreaTints[Math.Clamp(_cleanArea, 0, AreaTints.Length - 1)]);
    }

    // ---------- Status strip ----------

    private void HideStrip() => StatusStrip.Visibility = Visibility.Collapsed;

    private void ShowStrip(string left, string right, IReadOnlyList<Seg> segments)
    {
        StatusStrip.Children.Clear();
        var line = new Grid { Margin = new Thickness(0, 0, 0, 6) };
        line.Children.Add(new TextBlock { Text = left, FontSize = 17, Foreground = Theme("Muted"), HorizontalAlignment = HorizontalAlignment.Left });
        line.Children.Add(new TextBlock { Text = right, FontSize = 17, Foreground = Theme("Muted"), HorizontalAlignment = HorizontalAlignment.Right });
        StatusStrip.Children.Add(line);

        var shown = segments.Where(s => s.Weight > 0).ToList();
        if (shown.Count > 0)
        {
            var track = new Grid { Height = 10 };
            track.Children.Add(new Border { CornerRadius = new CornerRadius(6), Background = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)) });
            var bar = new Grid();
            for (var i = 0; i < shown.Count; i++)
            {
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(shown[i].Weight, GridUnitType.Star) });
                var first = i == 0 ? 6 : 0;
                var last = i == shown.Count - 1 ? 6 : 0;
                var piece = new Border
                {
                    CornerRadius = new CornerRadius(first, last, last, first),
                    Background = shown[i].Color.A == 0 ? Brushes.Transparent : new SolidColorBrush(shown[i].Color)
                };
                Grid.SetColumn(piece, i);
                bar.Children.Add(piece);
            }
            track.Children.Add(bar);
            StatusStrip.Children.Add(track);

            var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            foreach (var s in shown.Where(x => x.Label.Length > 0 && x.Color.A > 0).Take(5))
            {
                var label = s.Label.Length > 18 ? s.Label.Substring(0, 17) + "…" : s.Label;
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 22, 0) };
                item.Children.Add(new Border
                {
                    Width = 10, Height = 10, CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(s.Color),
                    Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center
                });
                item.Children.Add(new TextBlock { Text = label, FontSize = 15, Foreground = Theme("Muted") });
                legend.Children.Add(item);
            }
            if (legend.Children.Count > 0) StatusStrip.Children.Add(legend);
        }
        StatusStrip.Visibility = Visibility.Visible;
    }

    /// <summary>The biggest few items as colored parts, and the rest as "Others".</summary>
    private static List<Seg> TopSegs(IEnumerable<(string Label, double Weight)> items, int top = 4)
    {
        var ordered = items.Where(i => i.Weight > 0).OrderByDescending(i => i.Weight).ToList();
        var segs = new List<Seg>();
        for (var i = 0; i < Math.Min(top, ordered.Count); i++) segs.Add(new Seg(ordered[i].Weight, StripColors[i], ordered[i].Label));
        var rest = ordered.Skip(top).Sum(i => i.Weight);
        if (rest > 0) segs.Add(new Seg(rest, StripColors[5], "Others"));
        return segs;
    }

    /// <summary>Called whenever the hints are painted: one strip for the section on screen.</summary>
    private void PaintStrip()
    {
        if (_page == CleanPage) { PaintCleanStrip(); return; }
        if (_page == GamesPage || _page == AppsPage)
        {
            var sections = _page == GamesPage ? _library.Games : _library.Apps;
            var total = sections.Sum(s => s.Items.Count);
            if (total == 0) { HideStrip(); return; }
            var noun = _page == GamesPage ? "games" : "apps";
            ShowStrip($"Library · {total} {noun}", _page == GamesPage ? "by launcher" : "by category",
                TopSegs(sections.Select(s => (s.Title, (double)s.Items.Count)), 5));
            return;
        }
        HideStrip();
    }

    private void PaintCleanStrip()
    {
        switch (_cleanArea)
        {
            case AreaPrograms when _cleanScreen == CleanScreen.List && _cleanAll.Count > 0:
            {
                var sized = _cleanAll.Select(p => (Label: p.Name, Weight: (double)Math.Max(0L, p.SizeKb))).ToList();
                ShowStrip($"Space used by {_cleanAll.Count} programs", ProgramScanner.FormatSize((long)sized.Sum(s => s.Weight)), TopSegs(sized));
                break;
            }
            case AreaVault:
            {
                var parts = TopSegs(_vault.Select(s => (Label: s.Program, Weight: (double)Math.Max(1, s.Count))), 3);
                ShowStrip($"Safe Vault  ·  kept for {AppSettings.Current.VaultDays} days",
                    _vaultLoading ? "Measuring…" : ProgramScanner.FormatSize(_vaultKb), parts);
                break;
            }
            case AreaTemp:
            {
                long total = 0, free = 0;
                var drive = "C:";
                try
                {
                    var root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                    var info = new DriveInfo(root);
                    total = info.TotalSize;
                    free = info.AvailableFreeSpace;
                    drive = root.TrimEnd('\\');
                }
                catch (Exception)
                {
                    total = 0;
                }
                if (total <= 0) { HideStrip(); break; }
                var freeable = Math.Min(_temp.Where(c => c.Selected).Sum(c => c.Size), total - free);
                var used = total - free;
                ShowStrip($"Drive {drive}  ·  {TempCleaner.Format(free)} free of {TempCleaner.Format(total)}",
                    $"{(int)Math.Round(used * 100.0 / total)}% used",
                    [new Seg(used - freeable, StripColors[4], "Used"), new Seg(freeable, StripColors[1], "Can be freed"), new Seg(free, Colors.Transparent, "")]);
                break;
            }
            case AreaStartup:
            {
                var rows = _stServicesView ? _stServices : _stApps;
                if (rows.Count == 0) { HideStrip(); break; }
                var on = rows.Where(r => r.Enabled).ToList();
                ShowStrip($"{on.Count} of {rows.Count} {(_stServicesView ? "services" : "apps")} start with Windows", "switched on, by risk",
                [
                    new Seg(on.Count(r => r.Risk <= 1), StripColors[4], "Safe"),
                    new Seg(on.Count(r => r.Risk == 2), StripColors[1], "Check"),
                    new Seg(on.Count(r => r.Risk >= 3), Color.FromRgb(0xE5, 0x57, 0x4B), "Careful")
                ]);
                break;
            }
            case AreaRepair:
            {
                var chosen = _repairSteps.Where(s => s.Selected).ToList();
                var segs = chosen.Select(s => new Seg(1, s.State switch
                {
                    RepairState.Passed or RepairState.Fixed => StripColors[4],
                    RepairState.Attention or RepairState.Skipped or RepairState.Stopped => StripColors[1],
                    RepairState.Problem or RepairState.Failed => Color.FromRgb(0xE5, 0x57, 0x4B),
                    RepairState.Running => StripColors[3],
                    _ => StripGray
                }, s.Name)).ToList();
                ShowStrip($"{chosen.Count} of {_repairSteps.Count} steps selected", RepairBusy ? "Running…" : "Ready", segs);
                break;
            }
            default:
                HideStrip();
                break;
        }
    }

    // ---------- Home: information cards next to the panel ----------

    private Border HomeCard(string title, string main, string sub, string glyph, Color accent, Action click, bool last = false)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = 19, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 0xF2, 0xF3, 0xF5)) });
        text.Children.Add(new TextBlock { Text = main, FontSize = 32, FontWeight = FontWeights.SemiBold, Foreground = Theme("Text"), TextTrimming = TextTrimming.CharacterEllipsis });
        if (sub.Length > 0)
            text.Children.Add(new TextBlock { Text = sub, FontSize = 18, Foreground = new SolidColorBrush(Color.FromArgb(0xB3, 0xF2, 0xF3, 0xF5)), TextTrimming = TextTrimming.CharacterEllipsis });

        var icon = new Viewbox
        {
            Width = 30, Height = 30,
            Child = new Canvas
            {
                Width = 24, Height = 24,
                Children =
                {
                    new System.Windows.Shapes.Path
                    {
                        Data = Geometry.Parse(glyph), Stroke = new SolidColorBrush(accent), StrokeThickness = 2,
                        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
                    }
                }
            }
        };
        var badge = new Border
        {
            Width = 60, Height = 60, CornerRadius = new CornerRadius(30), Margin = new Thickness(0, 0, 22, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B)), Child = icon
        };
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(badge);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);

        // The card takes a deep shade of the selected item's color, like the panel.
        var shade = ToColor(new Rgb(26, 28, 34).Mix(_homeTint, 0.30));
        var card = new Border
        {
            Height = 134, CornerRadius = new CornerRadius(24), Padding = new Thickness(26, 10, 26, 10), Cursor = Cursors.Hand,
            Background = new SolidColorBrush(shade),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, accent.R, accent.G, accent.B)), BorderThickness = new Thickness(1.5),
            Margin = new Thickness(0, 0, 0, last ? 0 : 19), Child = row
        };
        card.MouseLeftButtonUp += (_, _) => click();
        return card;
    }

    private void PaintHomeCards()
    {
        // Windows Update is asked once, in the background, the first time the Home is shown.
        if (_updSearch is null && !_updSearching && _updError is null) _ = SearchUpdatesAsync();

        string uMain, uSub;
        if (_updSearch is { } found)
        {
            var drivers = found.Updates.Count(u => u.Kind.Contains("river", StringComparison.OrdinalIgnoreCase));
            uMain = found.Updates.Count == 0 ? "Up to date" : found.Updates.Count + " ready";
            uSub = found.Updates.Count == 0 ? "Windows and drivers" : (found.Updates.Count - drivers) + " Windows  ·  " + drivers + " drivers";
        }
        else if (_updSearching) { uMain = "Checking…"; uSub = "Asking Windows Update"; }
        else { uMain = "Not checked"; uSub = "Open Settings, Updates"; }

        string cMain, cSub;
        var c = _topConn;
        if (c is null) { cMain = "Checking…"; cSub = ""; }
        else
        {
            cMain = c.EthUp ? "Ethernet connected" : c.WifiUp ? "Wi-Fi connected" : "Offline";
            var pad = _xinput.Status();
            var padText = !pad.Connected ? "no controller" : pad.Battery == "wired" ? "controller wired"
                : pad.Battery.Length > 0 ? "controller " + pad.Battery.ToLowerInvariant() : "controller connected";
            cSub = (c.BtPresent ? (c.BtOn ? "Bluetooth on" : "Bluetooth off") + "  ·  " : "") + padText;
        }

        string sMain = "", sSub = "";
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var info = new DriveInfo(root);
            sMain = TempCleaner.Format(info.AvailableFreeSpace) + " free";
            sSub = "Drive " + root.TrimEnd('\\') + "  ·  " + (int)Math.Round((info.TotalSize - info.AvailableFreeSpace) * 100.0 / info.TotalSize) + "% used";
        }
        catch (Exception)
        {
            sMain = "Storage";
        }

        HomeCards.Children.Clear();
        HomeCards.Children.Add(HomeCard("Updates", uMain, uSub, "M12 4 L12 15 M7.5 10.5 L12 15 L16.5 10.5 M5 19 L19 19", Color.FromRgb(0x4A, 0xA3, 0xFF), () => ShowPage(UpdPage)));
        HomeCards.Children.Add(HomeCard("Connections", cMain, cSub, WifiShape, Color.FromRgb(0x3F, 0xBF, 0x8F), () => ShowPage(ConnPage)));
        HomeCards.Children.Add(HomeCard("Storage", sMain, sSub, "M4 7 C4 5.3 7.6 4 12 4 C16.4 4 20 5.3 20 7 C20 8.7 16.4 10 12 10 C7.6 10 4 8.7 4 7 Z M4 7 L4 17 C4 18.7 7.6 20 12 20 C16.4 20 20 18.7 20 17 L20 7", Color.FromRgb(0xF0, 0xA0, 0x3C), () => { OpenClean(); SetArea(AreaTemp); }, true));
    }
}
