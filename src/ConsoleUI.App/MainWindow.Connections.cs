using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using ConsoleUI.Core;
using Shape = System.Windows.Shapes.Path;

namespace ConsoleUI.Shell;

// The Connections tab: Ethernet, Wi-Fi and Bluetooth.
public partial class MainWindow
{
    private const string BluetoothShape = "M7 7 L17 17 L12 22 V2 L17 7 L7 17";
    private const string LockShape = "M7,11 h10 a1,1 0 0 1 1,1 v8 a1,1 0 0 1 -1,1 h-10 a1,1 0 0 1 -1,-1 v-8 a1,1 0 0 1 1,-1 z M8.5,11 V8 a3.5,3.5 0 0 1 7,0 V11";

    private static readonly Rgb[] ConnTints = [new(63, 174, 120), new(58, 130, 230), new(98, 100, 230)];
    private static readonly string[] ConnNames = ["Ethernet", "Wi-Fi", "Bluetooth"];

    private ConnState? _conn;
    private DateTime _connAt = DateTime.MinValue;
    private int _connPanel;
    private int _connRow = -1;
    private bool _connBusy;
    private List<ConnRow> _connRows = [];

    /// <summary>One line of the list under the panels. Run is null for information; Locked lines cannot be used yet.</summary>
    private sealed record ConnRow(string Title, string Detail, string Chip, bool Locked, Action? Run);

    private void ShowConnections()
    {
        Status.Text = _connBusy ? "Working…" : "";
        UpdateHints();
        PaintConnections();
        // Look again when the tab is opened, unless we looked a moment ago.
        if (_conn is null || (DateTime.UtcNow - _connAt).TotalSeconds > 5) _ = RefreshConnectionsAsync();
    }

    private async Task RefreshConnectionsAsync()
    {
        if (_connBusy) return;
        _connBusy = true;
        Status.Text = "Checking connections…";
        try
        {
            _conn = await Connections.ReadAsync();
            _connAt = DateTime.UtcNow;
        }
        catch (Exception e)
        {
            ShowError("Connections could not be read", e.Message + "\nPress Y to try again.");
        }
        finally
        {
            _connBusy = false;
            if (_page == ConnPage)
            {
                Status.Text = "";
                PaintConnections();
            }
        }
        if (_conn is { Problems.Count: > 0 } && _page == ConnPage && Overlay.Visibility != Visibility.Visible)
            ShowError("Something may be missing", string.Join("\n", _conn.Problems.Take(4)));
    }

    // ---------- What each panel says ----------

    private (bool Active, string Status, string? Button, bool Locked) PanelInfo(int kind)
    {
        var c = _conn;
        if (c is null) return (false, "Checking…", null, true);
        switch (kind)
        {
            case 0:
                if (!c.HasEthernet) return (false, "No Ethernet adapter found", "Managed by Windows", true);
                var canSwitch = Admin.IsElevated && c.EthernetName.Length > 0;
                if (c.EthernetDisabled) return (false, "Off", canSwitch ? "Turn on" : "Needs administrator rights", !canSwitch);
                return (c.EthernetUp, c.EthernetUp ? (c.EthernetSpeed.Length > 0 ? $"Connected · {c.EthernetSpeed}" : "Connected") : "Cable unplugged",
                    canSwitch ? "Turn off" : "Managed by Windows", !canSwitch);
            case 1:
                return c.WifiRadio switch
                {
                    "On" => (true, c.WifiSsid is { Length: > 0 } ssid ? $"Connected to {ssid}" : "On · Not connected", "Turn off", false),
                    "Off" => (false, "Off", "Turn on", false),
                    "Disabled" => (false, "Disabled in Windows", "Not available", true),
                    "None" => (false, "No Wi-Fi adapter found", "Not available", true),
                    _ => (false, "State not known", "Not available", true)
                };
            default:
                var connected = c.Devices.Count(d => d.Connected);
                return c.BluetoothRadio switch
                {
                    "On" => (true, connected > 0 ? $"On · {connected} connected" : "On · Nothing connected", "Turn off", false),
                    "Off" => (false, "Off", "Turn on", false),
                    "Disabled" => (false, "Disabled in Windows", "Not available", true),
                    "None" => (false, "No Bluetooth adapter found", "Not available", true),
                    _ => (false, "State not known", "Not available", true)
                };
        }
    }

    private static FrameworkElement Pictogram(string shape, double size, Brush stroke, double thickness = 2) => new Viewbox
    {
        Width = size, Height = size,
        Child = new Canvas
        {
            Width = 24, Height = 24,
            Children =
            {
                new Shape
                {
                    Data = Geometry.Parse(shape), Stroke = stroke, StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round
                }
            }
        }
    };

    // ---------- Drawing ----------

    private void PaintConnections()
    {
        ConnPanels.Children.Clear();
        string[] shapes = [EthernetShape, WifiShape, BluetoothShape];
        for (var kind = 0; kind < 3; kind++)
        {
            var (active, status, button, locked) = PanelInfo(kind);
            var selected = _connRow < 0 && _connPanel == kind;
            var surface = ThemeRgb("Surface");
            Brush fill;
            Color fore;
            if (active)
            {
                var (top, bottom, dark) = PanelColors(ConnTints[kind]);
                fill = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(1, 1));
                fore = dark ? DarkText : LightText;
            }
            else
            {
                fill = new SolidColorBrush(ToColor(surface));
                fore = LightText;
            }
            var foreBrush = new SolidColorBrush(fore);

            var inner = new Grid();
            var top2 = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(36, 32, 36, 0) };
            top2.Children.Add(Pictogram(shapes[kind], 64, foreBrush, 1.8));
            top2.Children.Add(new TextBlock { Text = ConnNames[kind], FontSize = 38, FontWeight = FontWeights.Bold, Foreground = foreBrush, Margin = new Thickness(0, 16, 0, 0) });
            top2.Children.Add(new TextBlock
            {
                Text = status, FontSize = 22, Foreground = foreBrush, Opacity = 0.85, Margin = new Thickness(0, 4, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            inner.Children.Add(top2);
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
                    ? new DropShadowEffect { Color = ToColor(active ? ConnTints[kind] : new Rgb(200, 205, 215)), BlurRadius = 50, ShadowDepth = 0, Opacity = 0.5 }
                    : null
            };
            var index = kind;
            frame.MouseLeftButtonUp += (_, _) => { _connPanel = index; _connRow = -1; PaintConnections(); ActPanel(); };
            Panel.SetZIndex(frame, selected ? 1 : 0);
            ConnPanels.Children.Add(frame);
        }

        _connRows = RowsFor(_connPanel);
        _connRow = _connRow >= _connRows.Count ? _connRows.Count - 1 : _connRow;
        ConnListTitle.Text = _connPanel switch { 0 => "Ethernet", 1 => "Wi-Fi networks", _ => "Paired devices" };
        ConnList.Children.Clear();
        for (var i = 0; i < _connRows.Count; i++) ConnList.Children.Add(MakeRow(_connRows[i], i));
    }

    private Border MakeRow(ConnRow row, int index)
    {
        var selected = _connRow == index;
        var grid = new Grid { Margin = new Thickness(28, 0, 28, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (row.Locked) left.Children.Add(new Border { Margin = new Thickness(0, 0, 14, 0), Child = Pictogram(LockShape, 26, Theme("Muted")) });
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
        border.MouseLeftButtonUp += (_, _) => { _connRow = index; PaintConnections(); ActRow(); };
        return border;
    }

    private List<ConnRow> RowsFor(int kind)
    {
        var rows = new List<ConnRow>();
        var c = _conn;
        if (c is null) return [new("Checking connections…", "", "", false, null)];
        if (kind == 0)
        {
            if (!c.HasEthernet)
                rows.Add(new("No Ethernet adapter found", "", "", false, null));
            else
            {
                rows.Add(new("Cable", c.EthernetUp ? "Connected" : "Unplugged", "", false, null));
                if (c.EthernetUp && c.EthernetSpeed.Length > 0) rows.Add(new("Speed", c.EthernetSpeed, "", false, null));
            }
            if (Admin.IsElevated && c.EthernetName.Length > 0)
                rows.Add(new(c.EthernetDisabled ? "Turn Ethernet on" : "Turn Ethernet off", c.EthernetName, "", false, ActPanel));
            else
                rows.Add(new("Turn Ethernet on or off", "Needs administrator rights", "Locked", true, null));
        }
        else if (kind == 1)
        {
            if (c.WifiRadio != "On")
            {
                rows.Add(new(c.WifiRadio == "Off" ? "Turn Wi-Fi on to see networks" : "Wi-Fi is not available", "", "", false, null));
            }
            else
            {
                var networks = c.Networks.ToList();
                if (c.WifiSsid is { Length: > 0 } ssid && networks.All(n => n.Name != ssid))
                    networks.Add(new WifiNetwork(ssid, -1, true));
                foreach (var n in networks.OrderByDescending(n => n.Name == c.WifiSsid).ThenByDescending(n => n.Signal))
                {
                    var name = n.Name;
                    var signal = n.Signal > 0 ? $"{n.Signal}%" : "";
                    if (name == c.WifiSsid)
                        rows.Add(new(name, "Press A to disconnect", "Connected", false, () => _ = DoWifiAsync(() => Connections.DisconnectAsync(), "Wi-Fi could not disconnect")));
                    else if (n.Saved)
                        rows.Add(new(name, "Saved · press A to connect", signal, false, () => _ = DoWifiAsync(() => Connections.ConnectAsync(name), $"Could not connect to {name}")));
                    else
                        rows.Add(new(name, "Password needed · press A", signal, false, () => AskText($"Password for {name}", true, true,
                            password => _ = DoWifiAsync(() => WifiJoin.JoinAsync(name, password, false), $"Could not connect to {name}",
                                "Check the password and that the network is in range."))));
                }
                if (networks.Count == 0)
                {
                    rows.Add(new("No networks found", c.WifiNote.Length > 0 ? c.WifiNote : "Press Y to look again", "", false, null));
                    rows.Add(new("Windows may be hiding the networks", "Windows 11 24H2 needs Location turned on to list Wi-Fi · press A to open that setting", "", false,
                        () => OpenPage("ms-settings:privacy-location")));
                }
                rows.Add(new("Add a network", "Hidden or new: type its name and password", "", false, AddNetwork));
            }
        }
        else
        {
            if (c.BluetoothRadio != "On")
                rows.Add(new(c.BluetoothRadio == "Off" ? "Turn Bluetooth on to see your devices" : "Bluetooth is not available", "", "", false, null));
            else
            {
                foreach (var d in c.Devices.OrderByDescending(d => d.Connected).ThenBy(d => d.Name))
                    rows.Add(new(d.Name, "", d.Connected ? "Connected" : "Paired", false, null));
                if (c.Devices.Count == 0) rows.Add(new("No paired devices", "Pair them in Windows settings for now", "", false, null));
                rows.Add(new("Pair a new device", "Put it in pairing mode, then press A", "", false, () => _ = PairFlowAsync()));
            }
        }
        return rows;
    }

    // ---------- Input ----------

    private void ActConnections(PadButton button)
    {
        if (_connBusy) return;
        switch (button)
        {
            case PadButton.Left when _connRow < 0 && _connPanel > 0: _connPanel--; PaintConnections(); break;
            case PadButton.Right when _connRow < 0 && _connPanel < 2: _connPanel++; PaintConnections(); break;
            case PadButton.Down:
                if (_connRows.Count > 0 && _connRow < _connRows.Count - 1) { _connRow++; PaintConnections(); ScrollToRow(); }
                break;
            case PadButton.Up when _connRow >= 0: _connRow--; PaintConnections(); ScrollToRow(); break;
            case PadButton.Back when _connRow >= 0: _connRow = -1; PaintConnections(); ScrollToRow(); break;
            case PadButton.Accept: if (_connRow < 0) ActPanel(); else ActRow(); break;
        }
    }

    private void ScrollToRow()
    {
        UpdateLayout();
        if (_connRow < 0) ConnScroller.ScrollToTop();
        else if (_connRow < ConnList.Children.Count)
            ((FrameworkElement)ConnList.Children[_connRow]).BringIntoView(new Rect(0, -50, 1680, 160));
    }

    private void ActRow()
    {
        if (_connBusy) return;
        if (_connRow >= 0 && _connRow < _connRows.Count) _connRows[_connRow].Run?.Invoke();
    }

    private void ActPanel()
    {
        if (_connBusy || _conn is null) return;
        if (_connPanel == 0) { ActEthernet(); return; }
        var (_, _, button, locked) = PanelInfo(_connPanel);
        if (button is null || locked) return;
        var kind = _connPanel == 1 ? "WiFi" : "Bluetooth";
        var name = ConnNames[_connPanel];
        var turnOn = button == "Turn on";
        if (turnOn)
        {
            _ = SwitchRadioAsync(kind, name, true);
            return;
        }
        var warning = _connPanel == 1
            ? (_conn.EthernetUp ? "Your PC stays online through the Ethernet cable."
                : "No cable is connected, so your PC will be offline until you turn Wi-Fi on again.")
            : "Bluetooth controllers, headphones and other devices will disconnect, and they can't be used with Hearthpad until you turn Bluetooth on again.";
        ShowOverlay($"Turn off {name}?", warning,
            ("Cancel", CloseOverlay),
            ($"Turn off {name}", () => { CloseOverlay(); _ = SwitchRadioAsync(kind, name, false); }));
    }

    private const string EthernetHint = "You can also change it in the Windows network settings.";

    private void ActEthernet()
    {
        var c = _conn;
        if (c is null || !Admin.IsElevated || c.EthernetName.Length == 0) return;
        var name = c.EthernetName;
        if (c.EthernetDisabled)
        {
            _ = DoWifiAsync(() => Connections.SetEthernetAsync(name, true), "Ethernet could not be turned on", EthernetHint);
            return;
        }
        var online = c.WifiSsid is { Length: > 0 };
        ShowOverlay("Turn off Ethernet?",
            online ? "Your PC stays online through Wi-Fi." : "No Wi-Fi is connected, so your PC will be offline until you turn Ethernet on again.",
            ("Cancel", CloseOverlay),
            ("Turn off Ethernet", () => { CloseOverlay(); _ = DoWifiAsync(() => Connections.SetEthernetAsync(name, false), "Ethernet could not be turned off", EthernetHint); }));
    }

    // ---------- Actions ----------

    private void AddNetwork() => AskText("Network name (SSID)", false, false, ssid =>
        AskText($"Password for {ssid} (leave empty for an open network)", true, true,
            password => _ = DoWifiAsync(() => WifiJoin.JoinAsync(ssid, password, true), $"Could not connect to {ssid}",
                "Check the name and the password.")));

    private async Task PairFlowAsync()
    {
        if (_connBusy) return;
        _connBusy = true;
        Status.Text = "Looking for devices (10 seconds)…";
        PaintConnections();
        List<NearbyDevice> found;
        try { found = await BluetoothPairing.ScanAsync(10); }
        catch (Exception e) { found = []; ShowError("The Bluetooth search failed", e.Message); }
        _connBusy = false;
        Status.Text = "";
        PaintConnections();
        if (found.Count == 0)
        {
            ShowError("No new devices found", "Put the device in pairing mode (usually by holding its pairing button) and try again.");
            return;
        }
        var options = found.Select(d => (d.Name, (Action)(() => { CloseOverlay(); _ = PairOneAsync(d); }))).ToList();
        options.Add(("Search again", () => { CloseOverlay(); _ = PairFlowAsync(); }));
        options.Add(("Cancel", CloseOverlay));
        ShowOverlay("Pair a new device", "Choose the device to pair.", [.. options]);
    }

    private async Task PairOneAsync(NearbyDevice device)
    {
        _connBusy = true;
        Status.Text = $"Pairing {device.Name}…";
        PaintConnections();
        (bool Ok, string Message) result;
        try { result = await BluetoothPairing.PairAsync(device.Id); }
        catch (Exception e) { result = (false, e.Message); }
        _connBusy = false;
        if (!result.Ok) ShowError($"{device.Name} could not be paired", result.Message);
        await RefreshConnectionsAsync();
    }

    private async Task SwitchRadioAsync(string kind, string name, bool on)
    {
        _connBusy = true;
        Status.Text = "Working…";
        PaintConnections();
        (bool Ok, string Message) result;
        try { result = await Connections.SetRadioAsync(kind, on); }
        catch (Exception e) { result = (false, e.Message); }
        _connBusy = false;
        if (!result.Ok)
            ShowError($"{name} could not be turned {(on ? "on" : "off")}",
                result.Message + "\nYou can also change it in the Windows settings.");
        await RefreshConnectionsAsync();
    }

    private async Task DoWifiAsync(Func<Task<(bool Ok, string Message)>> action, string failure,
        string hint = "Check that the network is in range and the saved password is still right.")
    {
        _connBusy = true;
        Status.Text = "Working…";
        PaintConnections();
        (bool Ok, string Message) result;
        try { result = await action(); }
        catch (Exception e) { result = (false, e.Message); }
        _connBusy = false;
        if (!result.Ok) ShowError(failure, result.Message + "\n" + hint);
        // Windows needs a moment to finish connecting before it reports the new state.
        await Task.Delay(1500);
        await RefreshConnectionsAsync();
    }
}
