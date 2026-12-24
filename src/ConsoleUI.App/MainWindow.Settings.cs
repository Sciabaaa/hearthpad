using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

// The Settings tab: audio output and volume, screen resolution and refresh rate, power plan.
public partial class MainWindow
{
    private const string SpeakerShape = "M4,9 h4 l5,-4 v14 l-5,-4 h-4 z M16,9 a4,4 0 0 1 0,6 M18.5,6.5 a8,8 0 0 1 0,11";
    private const string ScreenShape = "M3,5 h18 v11 h-18 z M8,20 h8 M12,16 v4";
    private const string BoltShape = "M13,2 L4,14 h7 l-1,8 l9,-12 h-7 z";
    private const string KeepTitle = "Keep this display setting?";

    private static readonly Rgb[] SetTints = [new(214, 120, 70), new(58, 130, 230), new(63, 174, 120)];
    private static readonly string[] SetNames = ["Audio", "Display", "Power"];

    /// <summary>One line under the panels. Adjust (Left / Right) is only used by the volume.</summary>
    private sealed record SetRow(string Title, string Detail, string Chip, bool Locked, Action? Run, Action<int>? Adjust = null, bool Header = false);

    private static readonly int[] SubPages = [SetPage, ConnPage, UpdPage, MaintPage];
    private static readonly string[] SubNames = ["System", "Connections", "Updates", "Maintenance"];
    private readonly List<Border> _subPills = [];
    private int _settingsSub = SetPage;

    private List<AudioDevice> _audio = [];
    private (int Percent, bool Muted)? _volume;
    private List<DisplayMode> _modes = [];
    private DisplayMode? _mode;
    private List<PowerPlan> _plans = [];
    private bool _setLoaded, _setBusy, _startup;
    private DateTime _setAt = DateTime.MinValue;
    private int _setPanel, _setRow = -1;
    private List<SetRow> _setRows = [];

    private readonly DispatcherTimer _revertTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DisplayMode? _revertTo;
    private int _revertLeft;

    // ---------- Section bar: System | Connections | Updates ----------

    private void BuildSubBar()
    {
        if (_subPills.Count > 0) return;
        for (var i = 0; i < SubPages.Length; i++)
        {
            var page = SubPages[i];
            var pill = new Border
            {
                CornerRadius = new CornerRadius(24), Padding = new Thickness(22, 9, 22, 11), Margin = new Thickness(0, 0, 10, 8),
                BorderThickness = new Thickness(2), Cursor = Cursors.Hand, RenderTransformOrigin = new Point(0.5, 0.5),
                Child = new TextBlock { Text = SubNames[i], FontSize = 19 }
            };
            pill.MouseLeftButtonUp += (_, _) => ShowPage(page);
            SubBar.Children.Add(pill);
            _subPills.Add(pill);
        }
    }

    private void PaintSubBar()
    {
        for (var i = 0; i < _subPills.Count; i++)
        {
            var current = SubPages[i] == _page;
            _subPills[i].Background = current ? Theme("Text") : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            ((TextBlock)_subPills[i].Child).Foreground = Theme(current ? "Background" : "Text");
        }
    }

    private void StepSub(int by)
    {
        var index = Array.IndexOf(SubPages, _page) + by;
        if (index >= 0 && index < SubPages.Length) ShowPage(SubPages[index]);
    }

    private void ShowSettings()
    {
        Status.Text = _setBusy ? "Working…" : "";
        UpdateHints();
        PaintSettings();
        if (!_setLoaded || (DateTime.UtcNow - _setAt).TotalSeconds > 5) _ = RefreshSettingsAsync();
    }

    private async Task RefreshSettingsAsync()
    {
        if (_setBusy) return;
        _setBusy = true;
        Status.Text = "Reading settings…";
        try
        {
            var data = await Task.Run(() => (SystemControl.AudioOutputs(), SystemControl.GetVolume(), DisplayControl.Modes(),
                DisplayControl.Current(), PowerPlans.Read()));
            (_audio, _volume, _modes, _mode, _plans) = data;
            _startup = await Task.Run(SystemControl.StartupEnabled);
            _setLoaded = true;
            _setAt = DateTime.UtcNow;
        }
        catch (Exception e)
        {
            ShowError("Settings could not be read", e.Message + "\nPress Y to try again.");
        }
        finally
        {
            _setBusy = false;
            if (_page == SetPage)
            {
                Status.Text = "";
                PaintSettings();
            }
        }
    }

    // ---------- What each panel says ----------

    private (bool Active, string Status, string? Button, bool Locked) SetPanelInfo(int kind)
    {
        if (!_setLoaded) return (false, "Reading…", null, true);
        switch (kind)
        {
            case 0:
                if (_volume is not { } volume) return (false, "No audio output found", "Not available", true);
                var name = _audio.FirstOrDefault(a => a.IsDefault)?.Name ?? "Speakers";
                return (!volume.Muted, volume.Muted ? "Muted" : $"{volume.Percent}% · {name}", "Choose output", false);
            case 1:
                return _mode is null
                    ? (false, "Screen not readable", "Not available", true)
                    : (true, $"{_mode.Width} × {_mode.Height} · {_mode.Hz} Hz", "Choose mode", false);
            default:
                if (_plans.Count == 0) return (false, "No power plans found", "Not available", true);
                return (true, _plans.FirstOrDefault(p => p.Active)?.Name ?? "Unknown plan", "Power options", false);
        }
    }

    private List<SetRow> SetRowsFor(int kind)
    {
        if (!_setLoaded) return [new("Reading settings…", "", "", false, null)];
        var rows = new List<SetRow>();
        if (kind == 0)
        {
            if (_volume is { } volume)
                rows.Add(new("Volume", "◀ ▶ to change · A to mute", volume.Muted ? "Muted" : $"{volume.Percent}%", false,
                    () => { _volume = SystemControl.ToggleMute() ?? _volume; PaintSettings(); },
                    direction => { _volume = SystemControl.ChangeVolume(direction * 5) ?? _volume; PaintSettings(); }));
            foreach (var device in _audio)
            {
                var d = device;
                rows.Add(new(d.Name, d.IsDefault ? "" : "Press A to use it", d.IsDefault ? "In use" : "", false,
                    d.IsDefault ? null : () => _ = DoSettingAsync(
                        () => SystemControl.SetDefaultOutput(d.Id) ? (true, "") : (false, "Windows did not accept the change."),
                        "The audio output could not be changed")));
            }
            if (_audio.Count == 0) rows.Add(new("No audio outputs found", "", "", false, null));
        }
        else if (kind == 1)
        {
            foreach (var mode in _modes)
            {
                var m = mode;
                var current = _mode is not null && m.Width == _mode.Width && m.Height == _mode.Height && m.Hz == _mode.Hz;
                rows.Add(new($"{m.Width} × {m.Height}", $"{m.Hz} Hz", current ? "In use" : "", false, current ? null : () => ApplyMode(m)));
            }
            if (_modes.Count == 0) rows.Add(new("No display modes found", "", "", false, null));
        }
        else
        {
            rows.Add(new("Sleep", "", "", false, () => Confirm("Sleep", "Put the PC to sleep?", "Sleep", SystemControl.Sleep)));
            rows.Add(new("Restart", "", "", false, () => Confirm("Restart", "Restart the PC? Save your games first.", "Restart", () => SystemControl.Power(true))));
            rows.Add(new("Shut down", "", "", false, () => Confirm("Shut down", "Shut the PC down? Save your games first.", "Shut down", () => SystemControl.Power(false))));
            var console = ConsoleMode.Enabled;
            var signIn = AutoLogon.Enabled;
            rows.Add(new("Console mode", "No taskbar, desktop, notifications or windows opening by themselves", console ? "On" : "Off", false,
                () => _ = DoSettingAsync(() => ConsoleMode.Set(!console), "Console mode could not be changed")));
            var instant = BootShell.Enabled;
            rows.Add(new("Instant start", console ? "Hearthpad appears before the Windows desktop" : "Turn on Console mode first",
                instant ? "On" : "Off", !console,
                console ? () => _ = DoSettingAsync(() => BootShell.Set(!instant), "Instant start could not be changed") : null));
            rows.Add(new("Sign in automatically", "No password at start and after sleep", signIn ? "On" : "Off", false,
                () => ToggleSignIn(signIn)));
            rows.Add(new("Start with Windows", console ? "Needed by console mode" : "Hearthpad opens by itself when you sign in",
                _startup ? "On" : "Off", console,
                console ? null : () => _ = DoSettingAsync(() => SystemControl.SetStartup(!_startup), "The start-up setting could not be changed")));
            rows.Add(new("Go to Windows desktop", "Minimizes Hearthpad", "", false, GoToDesktop));
            rows.Add(new("Close Hearthpad", "", "", false, Close));
            foreach (var plan in _plans)
            {
                var p = plan;
                rows.Add(new("Power plan: " + p.Name, p.Active ? "" : "Press A to use it", p.Active ? "In use" : "", false,
                    p.Active ? null : () => _ = DoSettingAsync(() => PowerPlans.Activate(p.Guid), "The power plan could not be changed")));
            }
        }
        return rows;
    }

    // ---------- Drawing ----------

    private void PaintSettings()
    {
        SetPanels.Children.Clear();
        string[] shapes = [SpeakerShape, ScreenShape, BoltShape];
        for (var kind = 0; kind < 3; kind++)
        {
            var (active, status, button, locked) = SetPanelInfo(kind);
            var selected = _setRow < 0 && _setPanel == kind;
            Brush fill;
            Color fore;
            if (active)
            {
                var (top, bottom, dark) = PanelColors(SetTints[kind]);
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
            head.Children.Add(new TextBlock { Text = SetNames[kind], FontSize = 38, FontWeight = FontWeights.Bold, Foreground = foreBrush, Margin = new Thickness(0, 16, 0, 0) });
            head.Children.Add(new TextBlock
            {
                Text = status, FontSize = 22, Foreground = foreBrush, Opacity = 0.85, Margin = new Thickness(0, 4, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            inner.Children.Add(head);
            if (button is not null)
            {
                var content = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                if (locked) content.Children.Add(new Border { Margin = new Thickness(0, 0, 10, 0), Child = Pictogram(LockShape, 24, foreBrush) });
                content.Children.Add(new TextBlock { Text = button, FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = foreBrush });
                inner.Children.Add(new Border
                {
                    Height = 56, CornerRadius = new CornerRadius(14), Margin = new Thickness(36, 0, 36, 30), VerticalAlignment = VerticalAlignment.Bottom,
                    Background = new SolidColorBrush(Color.FromArgb(locked ? (byte)0x1A : (byte)0x33, fore.R, fore.G, fore.B)),
                    Opacity = locked ? 0.75 : 1, Child = content
                });
            }

            var panel = new Border { CornerRadius = new CornerRadius(32), Background = fill, Child = inner };
            var frame = new Border
            {
                Width = 536, Height = 300, CornerRadius = new CornerRadius(35), BorderThickness = new Thickness(3), Padding = new Thickness(2),
                BorderBrush = selected ? Theme("Selection") : Brushes.Transparent, Child = panel,
                Margin = new Thickness(0, 0, kind < 2 ? 36 : 0, 0), Cursor = Cursors.Hand, RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = selected ? new ScaleTransform(1.03, 1.03) : Transform.Identity,
                Effect = selected
                    ? new DropShadowEffect { Color = ToColor(active ? SetTints[kind] : new Rgb(200, 205, 215)), BlurRadius = 50, ShadowDepth = 0, Opacity = 0.5 }
                    : null
            };
            var index = kind;
            frame.MouseLeftButtonUp += (_, _) => { _setPanel = index; _setRow = -1; PaintSettings(); EnterSettingsList(); };
            Panel.SetZIndex(frame, selected ? 1 : 0);
            SetPanels.Children.Add(frame);
        }

        _setRows = SetRowsFor(_setPanel);
        _setRow = _setRow >= _setRows.Count ? _setRows.Count - 1 : _setRow;
        SetListTitle.Text = _setPanel switch { 0 => "Audio outputs", 1 => "Display modes", _ => "Power" };
        SetList.Children.Clear();
        for (var i = 0; i < _setRows.Count; i++)
        {
            var index = i;
            SetList.Children.Add(MakeSetRow(_setRows[i], _setRow == i, () => { _setRow = index; PaintSettings(); ActSettingsRow(); }));
        }
    }

    private Border MakeSetRow(SetRow row, bool selected, Action click)
    {
        if (row.Header)
            return new Border
            {
                Margin = new Thickness(4, 22, 0, 12),
                Child = new TextBlock { Text = row.Title, FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Theme("Muted") }
            };
        var grid = new Grid { Margin = new Thickness(28, 0, 28, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = row.Title, FontSize = 25, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = row.Locked ? Theme("Muted") : Theme("Text")
        });
        if (row.Detail.Length > 0)
            left.Children.Add(new TextBlock { Text = row.Detail, FontSize = 20, Foreground = Theme("Muted"), Margin = new Thickness(18, 2, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        grid.Children.Add(left);
        if (row.Chip.Length > 0)
        {
            var chip = MakeChip(row.Chip, LightText);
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
        border.MouseLeftButtonUp += (_, _) => click();
        return border;
    }

    // ---------- Input ----------

    private void ActSettings(PadButton button)
    {
        if (_setBusy) return;
        switch (button)
        {
            case PadButton.Left when _setRow < 0 && _setPanel > 0: _setPanel--; PaintSettings(); break;
            case PadButton.Right when _setRow < 0 && _setPanel < 2: _setPanel++; PaintSettings(); break;
            case PadButton.Left or PadButton.Right when _setRow >= 0 && _setRow < _setRows.Count && _setRows[_setRow].Adjust is { } adjust:
                adjust(button == PadButton.Right ? 1 : -1);
                break;
            case PadButton.Down:
                if (_setRows.Count > 0 && _setRow < _setRows.Count - 1) { _setRow++; PaintSettings(); ScrollToSetRow(); }
                break;
            case PadButton.Up when _setRow >= 0: _setRow--; PaintSettings(); ScrollToSetRow(); break;
            case PadButton.Back when _setRow >= 0: _setRow = -1; PaintSettings(); ScrollToSetRow(); break;
            case PadButton.Accept: if (_setRow < 0) EnterSettingsList(); else ActSettingsRow(); break;
        }
    }

    private void EnterSettingsList()
    {
        if (_setBusy || !_setLoaded || _setRows.Count == 0) return;
        _setRow = 0;
        PaintSettings();
    }

    private void ActSettingsRow()
    {
        if (_setBusy) return;
        if (_setRow >= 0 && _setRow < _setRows.Count) _setRows[_setRow].Run?.Invoke();
    }

    private void ScrollToSetRow()
    {
        UpdateLayout();
        if (_setRow < 0) SetScroller.ScrollToTop();
        else if (_setRow < SetList.Children.Count)
            ((FrameworkElement)SetList.Children[_setRow]).BringIntoView(new Rect(0, -50, 1680, 160));
    }

    // ---------- Actions ----------

    private async Task DoSettingAsync(Func<(bool Ok, string Message)> action, string failure)
    {
        _setBusy = true;
        Status.Text = "Working…";
        PaintSettings();
        (bool Ok, string Message) result;
        try { result = await Task.Run(action); }
        catch (Exception e) { result = (false, e.Message); }
        _setBusy = false;
        if (!result.Ok) ShowError(failure, result.Message);
        await RefreshSettingsAsync();
    }

    /// <summary>Changes the screen, then asks to keep it. If nobody answers, the old mode comes back.</summary>
    private void ApplyMode(DisplayMode mode)
    {
        var old = _mode;
        if (old is null) return;
        var result = DisplayControl.Apply(mode);
        if (!result.Ok)
        {
            ShowError("This display mode could not be set", result.Message);
            return;
        }
        _revertTo = old;
        _revertLeft = 15;
        ShowOverlay(KeepTitle, RevertText(), ("Revert", RevertNow), ("Keep", KeepMode));
        _revertTimer.Start();
    }

    private string RevertText() =>
        $"If you do nothing, the old setting ({_revertTo?.Label}) comes back in {_revertLeft} seconds.";

    private void RevertTick()
    {
        if (_revertTo is null) { _revertTimer.Stop(); return; }
        _revertLeft--;
        if (_revertLeft <= 0) { RevertNow(); return; }
        if (Overlay.Visibility == Visibility.Visible && OverlayTitle.Text == KeepTitle) OverlayText.Text = RevertText();
    }

    private void RevertNow()
    {
        _revertTimer.Stop();
        var old = _revertTo;
        _revertTo = null;
        if (old is not null) DisplayControl.Apply(old);
        if (OverlayTitle.Text == KeepTitle) CloseOverlay();
        _setAt = DateTime.MinValue;
        _ = RefreshSettingsAsync();
    }

    private void KeepMode()
    {
        _revertTimer.Stop();
        _revertTo = null;
        CloseOverlay();
        _setAt = DateTime.MinValue;
        _ = RefreshSettingsAsync();
    }

    private void ToggleSignIn(bool on)
    {
        const string failure = "Automatic sign-in could not be changed";
        if (on)
        {
            _ = DoSettingAsync(AutoLogon.Disable, failure);
            return;
        }
        Confirm("Sign in automatically?",
            "Anyone who turns on or wakes this PC gets into your account. Your password is checked and stored on this PC only.",
            "Type password",
            () => AskText("Password of your Windows account (not the PIN)", true, false,
                password => _ = DoSettingAsync(() => AutoLogon.Enable(password), failure)));
    }

    private void GoToDesktop()
    {
        try
        {
            QuietStart.Stop();
            if (ConsoleShell.Active) ConsoleShell.OpenDesktop();
            WindowState = WindowState.Minimized;
        }
        catch (Exception e) { ShowError("The desktop did not open", e.Message); }
    }
}
