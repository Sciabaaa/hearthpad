using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

public partial class MainWindow : Window
{
    private const double TileMargin = 14;
    private const int HomePage = 0;
    private const int GamesPage = 1;
    private const int AppsPage = 2;
    private const int ConnPage = 3;
    private const int UpdPage = 4;
    private const int SetPage = 5;
    private const int RecentShown = 4;
    private const int GamesShown = 7;
    private const int FavoritesShown = 4;

    private static readonly string PreferencesFile = FindPreferences();

    /// <summary>The choices file lives in %LOCALAPPDATA%\Hearthpad; the old ConsoleUI folder is copied once.</summary>
    private static string FindPreferences()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var file = Path.Combine(root, "Hearthpad", "preferences.json");
        var old = Path.Combine(root, "ConsoleUI", "preferences.json");
        try
        {
            if (!File.Exists(file) && File.Exists(old))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.Copy(old, file);
            }
        }
        catch { }
        return file;
    }

    private readonly XInput _xinput = new();
    private readonly PadReader _pad = new();
    private readonly Stopwatch _time = Stopwatch.StartNew();
    private readonly DispatcherTimer _padTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DispatcherTimer _clockTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _launchTimer = new() { Interval = TimeSpan.FromSeconds(8) };
    private readonly DispatcherTimer _countTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _countLeft;
    private Item? _countItem;
    private readonly List<(Item Item, Border Frame, Rgb? Color)> _tiles = [];
    private readonly List<(Border Pill, string Title)> _bar = [];
    private readonly Dictionary<BitmapSource, Rgb?> _colors = [];
    private readonly GradientStop _glow = new(default, 0);
    // Home background: a three-color diagonal gradient plus a soft aura, both taken from the selected item.
    private readonly GradientStop _bgA = new(Colors.Black, 0), _bgB = new(Colors.Black, 0.55), _bgC = new(Colors.Black, 1);
    private readonly GradientStop _auraCenter = new(Colors.Transparent, 0), _auraEdge = new(Colors.Transparent, 1);
    private readonly List<(Border Row, Action Run)> _options = [];
    private readonly string?[] _remembered = new string?[8];

    private Found? _found;
    private Library _library = new([], []);
    private Preferences _preferences = new();
    private string _category = "";
    private bool _onBar;
    private int _page;
    private int _selected = -1;
    private int _option;
    private bool _scanning;
    private string _hintsKey = "";
    private HashSet<string> _recentKeys = [];
    private readonly Dictionary<string, BitmapSource?> _heroes = [];
    private readonly Dictionary<BitmapSource, BitmapSource?> _soft = [];
    private Point _mouse;

    public MainWindow()
    {
        InitializeComponent();
        // Pictures are drawn with the best scaling Windows offers (icons and covers look smoother).
        RenderOptions.SetBitmapScalingMode(Root, BitmapScalingMode.HighQuality);
        var background = (SolidColorBrush)FindResource("Background");
        _glow.Color = background.Color;
        Backdrop.Background = new LinearGradientBrush(
            new GradientStopCollection { _glow, new GradientStop(background.Color, 0.75) }, new Point(0, 0), new Point(0.35, 1));
        // Home only: a rich gradient in the colors of the selected item.
        _bgA.Color = _bgB.Color = _bgC.Color = background.Color;
        HomeBg.Background = new LinearGradientBrush(new GradientStopCollection { _bgA, _bgB, _bgC }, new Point(0, 0), new Point(1, 1));
        HomeAura.Background = new RadialGradientBrush(new GradientStopCollection { _auraCenter, _auraEdge })
        {
            Center = new Point(0.30, 0.30), GradientOrigin = new Point(0.30, 0.30), RadiusX = 0.80, RadiusY = 0.95
        };
        // The layout is drawn for a 1920x1080 screen and grows or shrinks with the real one.
        SizeChanged += (_, e) =>
        {
            var scale = Math.Min(e.NewSize.Width / 1920, e.NewSize.Height / 1080);
            if (scale > 0) Root.LayoutTransform = new ScaleTransform(scale, scale);
        };
        _padTimer.Tick += (_, _) => ReadPad();
        _clockTimer.Tick += (_, _) => UpdateStatusBar();
        _launchTimer.Tick += (_, _) => CloseOverlay();
        _countTimer.Tick += (_, _) => CountdownTick();
        _revertTimer.Tick += (_, _) => RevertTick();
        PreviewTextInput += OnTextTyped;
        Deactivated += (_, _) => _pad.Reset();
        PreviewKeyDown += OnKey;
        PreviewMouseMove += OnMouseMoved;
        HomeLine.MouseLeftButtonUp += (_, _) => ShowPage(HomePage);
        GamesLine.MouseLeftButtonUp += (_, _) => ShowPage(GamesPage);
        AppsLine.MouseLeftButtonUp += (_, _) => ShowPage(AppsPage);
        SetLine.MouseLeftButtonUp += (_, _) => ShowPage(_settingsSub);
        PlayButton.MouseLeftButtonUp += (_, _) => Launch();
        OptionsButton.MouseLeftButtonUp += (_, _) => ShowItemOptions();
        Loaded += async (_, _) =>
        {
            UpdateStatusBar();
            _clockTimer.Start();
            _padTimer.Start();
            ShowPage(HomePage);
            await ScanAsync();
        };
    }

    // ---------- Top bar (clock, network, controller) ----------

    private int _statusTick;
    private bool _checkingNetwork;
    private string _padKey = "?";

    // Pictograms of the top bar, drawn on a 24x24 grid.
    private const string WifiShape = "M2 8.8a15 15 0 0 1 20 0 M5 12.5a10 10 0 0 1 14 0 M8.5 16a5 5 0 0 1 7 0 M12 19.5 L12.01 19.5";
    private const string EthernetShape = "M5,4 h14 a2,2 0 0 1 2,2 v6 a2,2 0 0 1 -2,2 h-14 a2,2 0 0 1 -2,-2 v-6 a2,2 0 0 1 2,-2 z M7,14 v4 M12,14 v4 M17,14 v4 M5,18 h14";
    private const string OfflineShape = WifiShape + " M3 3 L21 21";
    private const string ControllerShape = "M6 8h12a4 4 0 0 1 4 4v1a3 3 0 0 1-5 2l-1-1H8l-1 1a3 3 0 0 1-5-2v-1a4 4 0 0 1 4-4z M7 11v3 M5.5 12.5h3";

    private void UpdateStatusBar()
    {
        Clock.Text = DateTime.Now.ToShortTimeString();
        PaintPad(_xinput.Status());
        // Asking Windows about network adapters can be slow: do it away from the interface, every 15 seconds.
        if (_statusTick++ % 15 != 0 || _checkingNetwork) return;
        _checkingNetwork = true;
        Task.Run(ReadConnectionsAsync).ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) PaintTopConnections(t.Result);
            _checkingNetwork = false;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>What the top bar shows: each kind of connection that exists on this PC, and whether it is on.</summary>
    private sealed record TopConnState(bool Ok, bool EthPresent, bool EthUp, bool WifiPresent, bool WifiUp, bool BtPresent, bool BtOn);

    private static async Task<TopConnState> ReadConnectionsAsync()
    {
        bool ethPresent = false, ethUp = false, wifiPresent = false, wifiUp = false, btPresent = false, btOn = false, ok = true;
        try
        {
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
              try
              {
                if (n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var text = n.Description + " " + n.Name;
                if (text.Contains("Virtual", StringComparison.OrdinalIgnoreCase) || text.Contains("VMware", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) || text.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase)
                    || text.Contains("vEthernet", StringComparison.OrdinalIgnoreCase)) continue;
                var up = n.OperationalStatus == OperationalStatus.Up && n.GetIPProperties().GatewayAddresses.Any(g =>
                    !g.Address.Equals(IPAddress.Any) && !g.Address.Equals(IPAddress.IPv6Any));
                if (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) { wifiPresent = true; wifiUp |= up; }
                else if (n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet) { ethPresent = true; ethUp |= up; }
              }
              catch (Exception e) when (e is NetworkInformationException or InvalidOperationException)
              {
                  // One adapter that does not answer must not hide the others.
              }
            }
        }
        catch (Exception e) when (e is NetworkInformationException or InvalidOperationException)
        {
            ok = false;
        }
        try
        {
            await Windows.Devices.Radios.Radio.RequestAccessAsync();
            var radios = await Windows.Devices.Radios.Radio.GetRadiosAsync();
            foreach (var r in radios)
                if (r.Kind == Windows.Devices.Radios.RadioKind.Bluetooth)
                {
                    btPresent = true;
                    btOn |= r.State == Windows.Devices.Radios.RadioState.On;
                }
        }
        catch (Exception)
        {
            // No answer from Windows: the Bluetooth symbol is simply left out.
        }
        return new TopConnState(ok, ethPresent, ethUp, wifiPresent, wifiUp, btPresent, btOn);
    }

    /// <summary>Only pictograms: no words. Names are kept for screen readers. Off = dim.</summary>
    private TopConnState? _topConn;
    private Rgb _homeTint = new(128, 136, 150);

    private void PaintTopConnections(TopConnState c)
    {
        if (!c.Ok) return;
        _topConn = c;
        if (_page == HomePage) PaintHomeCards();
        EthIcon.Data = Geometry.Parse(EthernetShape);
        WifiIcon.Data = Geometry.Parse(WifiShape);
        BtIcon.Data = Geometry.Parse(BluetoothShape);
        EthBox.Visibility = c.EthPresent ? Visibility.Visible : Visibility.Collapsed;
        WifiBox.Visibility = c.WifiPresent ? Visibility.Visible : Visibility.Collapsed;
        BtBox.Visibility = c.BtPresent ? Visibility.Visible : Visibility.Collapsed;
        EthIcon.Opacity = c.EthUp ? 1 : 0.35;
        WifiIcon.Opacity = c.WifiUp ? 1 : 0.35;
        BtIcon.Opacity = c.BtOn ? 1 : 0.35;
        System.Windows.Automation.AutomationProperties.SetName(EthIcon, c.EthUp ? "Ethernet connected" : "Ethernet not connected");
        System.Windows.Automation.AutomationProperties.SetName(WifiIcon, c.WifiUp ? "Wi-Fi connected" : "Wi-Fi not connected");
        System.Windows.Automation.AutomationProperties.SetName(BtIcon, c.BtOn ? "Bluetooth on" : "Bluetooth off");
    }

    private void PaintPad((bool Connected, string Battery) pad)
    {
        var key = pad.Connected + pad.Battery;
        if (key == _padKey) return;
        _padKey = key;
        PadIcon.Data = Geometry.Parse(ControllerShape);
        PadIcon.Opacity = pad.Connected ? 1 : 0.35;
        PadIcon.Stroke = pad.Battery switch
        {
            "Low" => new SolidColorBrush(Color.FromRgb(0xF2, 0xB3, 0x6B)),
            "Empty" => new SolidColorBrush(Color.FromRgb(0xE5, 0x57, 0x4B)),
            _ => Theme("Soft")
        };
        System.Windows.Automation.AutomationProperties.SetName(PadIcon, !pad.Connected ? "No controller"
            : pad.Battery == "wired" ? "Controller, wired"
            : pad.Battery.Length > 0 ? $"Controller, battery {pad.Battery.ToLowerInvariant()}" : "Controller");
    }

    // ---------- Library ----------

    private async Task ScanAsync()
    {
        if (_scanning) return;
        _scanning = true;
        Status.Text = "Looking for your games and apps…";
        Empty.Visibility = Visibility.Collapsed;
        try
        {
            var found = await Libraries.LoadAsync();
            var (preferences, preferenceProblem) = Preferences.Load(PreferencesFile);
            _found = found;
            _preferences = preferences;
            Rebuild();

            var problems = found.Problems.ToList();
            if (preferenceProblem is not null) problems.Insert(0, preferenceProblem);
            if (problems.Count > 0)
                ShowError("Something may be missing", string.Join("\n", problems.Take(5))
                    + (problems.Count > 5 ? $"\nAnd {problems.Count - 5} more." : ""));
        }
        catch (Exception e)
        {
            Status.Text = "";
            ShowError("Your library could not be loaded", e.Message + "\nPress Y or F5 to try again.");
        }
        finally
        {
            _scanning = false;
        }
    }

    private void Rebuild()
    {
        if (_found is null) return;
        _library = Catalog.Build(_found.Games, _found.Apps, _preferences);
        _colors.Clear();
        _soft.Clear();
        ShowPage(_page);
    }

    private void ShowPage(int page)
    {
        if (page == CleanPage)
        {
            ShowClean();
            return;
        }
        CleanView.Visibility = Visibility.Collapsed;
        StatusStrip.Visibility = Visibility.Collapsed;
        Remember();
        _page = page;
        _onBar = false;
        var tabs = new[] { (HomeTab, HomeLine), (GamesTab, GamesLine), (AppsTab, AppsLine), (SetTab, SetLine) };
        for (var i = 0; i < tabs.Length; i++)
        {
            // Connections, Updates and System are all inside the Settings tab.
            var here = Math.Min(page, tabs.Length - 1) == i;
            tabs[i].Item1.Foreground = Theme(here ? "Text" : "Muted");
            tabs[i].Item2.BorderBrush = here ? Theme("Text") : Brushes.Transparent;
        }
        var home = page == HomePage;
        var connections = page == ConnPage;
        var updates = page == UpdPage;
        var settings = page == SetPage;
        var inSettings = page >= ConnPage;
        var maint = page == MaintPage;
        if (inSettings)
        {
            _settingsSub = page;
            // The glow behind the tiles keeps the color of the last selected game: settings pages start from the plain background.
            _glow.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(ToColor(ThemeRgb("Background")), TimeSpan.FromMilliseconds(250)));
            BuildSubBar();
            PaintSubBar();
        }
        SubBar.Visibility = inSettings ? Visibility.Visible : Visibility.Collapsed;
        HomeView.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        HomeBg.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        HomeAura.Visibility = home ? Visibility.Visible : Visibility.Collapsed;
        ConnView.Visibility = connections ? Visibility.Visible : Visibility.Collapsed;
        UpdView.Visibility = updates ? Visibility.Visible : Visibility.Collapsed;
        SetView.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        MaintView.Visibility = maint ? Visibility.Visible : Visibility.Collapsed;
        Hero.Visibility = home || connections || updates || settings || maint ? Visibility.Collapsed : Visibility.Visible;
        Scroller.Visibility = home || connections || updates || settings || maint ? Visibility.Collapsed : Visibility.Visible;
        Bar.Visibility = page == AppsPage && _found is not null ? Visibility.Visible : Visibility.Collapsed;
        if (connections)
        {
            Empty.Visibility = Visibility.Collapsed;
            _tiles.Clear();
            _selected = -1;
            ShowConnections();
            return;
        }
        if (updates)
        {
            Empty.Visibility = Visibility.Collapsed;
            _tiles.Clear();
            _selected = -1;
            ShowUpdates();
            return;
        }
        if (maint)
        {
            Empty.Visibility = Visibility.Collapsed;
            _tiles.Clear();
            _selected = -1;
            ShowMaintenance();
            return;
        }
        if (settings)
        {
            Empty.Visibility = Visibility.Collapsed;
            _tiles.Clear();
            _selected = -1;
            ShowSettings();
            return;
        }
        BuildBar();
        ShowTiles();
    }

    private void Remember()
    {
        if (_selected >= 0 && _selected < _tiles.Count) _remembered[_page] = _tiles[_selected].Item.Key;
    }

    // ---------- Category bar (Apps tab) ----------

    private void BuildBar()
    {
        Bar.Children.Clear();
        _bar.Clear();
        if (_library.Apps.Count == 0) return;
        // A category can disappear after the user moves its last app: fall back to the first one.
        if (_library.Apps.All(s => s.Title != _category))
            _category = _library.Apps.FirstOrDefault(s => s.Items.Count > 0)?.Title ?? _library.Apps[0].Title;

        foreach (var section in _library.Apps)
        {
            var title = section.Title;
            var pill = new Border
            {
                CornerRadius = new CornerRadius(24), Padding = new Thickness(22, 9, 22, 11), Margin = new Thickness(0, 0, 10, 8),
                BorderThickness = new Thickness(2), Cursor = Cursors.Hand,
                Child = new TextBlock { Text = title, FontSize = 19 }
            };
            pill.MouseLeftButtonUp += (_, _) => { _onBar = false; ShowCategory(title); };
            Bar.Children.Add(pill);
            _bar.Add((pill, title));
        }
        PaintBar();
    }

    private void PaintBar()
    {
        foreach (var (pill, title) in _bar)
        {
            var current = title == _category;
            pill.Background = current ? Theme("Text") : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            pill.BorderBrush = current && _onBar ? Theme("Selection") : Brushes.Transparent;
            pill.RenderTransformOrigin = new Point(0.5, 0.5);
            pill.RenderTransform = current && _onBar ? new ScaleTransform(1.08, 1.08) : Transform.Identity;
            ((TextBlock)pill.Child).Foreground = Theme(current ? "Background" : "Text");
        }
    }

    private void ShowCategory(string title)
    {
        if (title != _category) _remembered[AppsPage] = null;
        else Remember();
        _category = title;
        PaintBar();
        ShowTiles();
    }

    private void StepCategory(int by)
    {
        var index = _bar.FindIndex(r => r.Title == _category) + by;
        if (index >= 0 && index < _bar.Count) ShowCategory(_bar[index].Title);
    }

    private void FocusBar(bool on)
    {
        if (on) Remember();
        _onBar = on;
        PaintBar();
        Select(on ? -1 : Math.Max(0, _tiles.FindIndex(t => t.Item.Key == _remembered[_page])));
    }

    // ---------- Tiles ----------

    private void ShowTiles()
    {
        Tiles.Children.Clear();
        _tiles.Clear();
        RecentRow.Children.Clear();
        GamesRow.Children.Clear();
        FavRow.Children.Clear();
        _selected = -1;
        Scroller.ScrollToTop();
        ShelfScroller.ScrollToTop();
        if (_found is null)
        {
            ShowDetails();
            return;
        }

        if (_page == HomePage)
        {
            ShowHome();
            return;
        }

        var section = _page == GamesPage
            ? _library.Games.FirstOrDefault()
            : _library.Apps.FirstOrDefault(s => s.Title == _category);
        foreach (var item in section?.Items ?? []) AddTile(item, Tiles);

        var count = _tiles.Count;
        var noun = _page == GamesPage ? "game" : "app";
        Status.Text = count == 1 ? $"1 {noun}" : $"{count} {noun}s";
        Empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var favorites = _page == AppsPage && _category == Catalog.Favorites;
        EmptyTitle.Text = favorites ? "No favorites yet" : $"No {noun}s found";
        EmptyText.Text = _page == GamesPage
            ? "Games from Steam, Epic Games, GOG, Ubisoft, Xbox, EA, Battle.net, Rockstar and Riot appear here. For any other game, open the Apps tab, select it and press X or O, then choose Add to Games."
            : favorites ? "Select an app, press X or O, then choose Add to Favorites."
            : "Press Y or F5 to look again.";

        // With nothing to select, the controller stays on the category bar.
        if (count == 0 && _page == AppsPage) { _onBar = true; PaintBar(); }
        UpdateLayout();
        if (_onBar) ShowDetails();
        else Select(Math.Max(0, _tiles.FindIndex(t => t.Item.Key == _remembered[_page])));
    }

    private void ShowHome()
    {
        Empty.Visibility = Visibility.Collapsed;
        Status.Text = "";
        var games = _library.Games.FirstOrDefault()?.Items ?? [];
        var apps = _library.Apps.FirstOrDefault(s => s.Title == Catalog.Everything)?.Items ?? [];
        var favorites = _library.Apps.FirstOrDefault(s => s.Title == Catalog.Favorites)?.Items ?? [];

        // Entries that have since been uninstalled are simply skipped.
        var known = games.Concat(apps).GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.First());
        var recent = _preferences.Recent.Where(known.ContainsKey).Select(k => known[k]).Take(RecentShown).ToList();
        _recentKeys = recent.Select(i => i.Key).ToHashSet();
        // Games already in Recent are not repeated on the next shelf.
        // With something Recent the Home keeps two shelves (Recent, Favorite apps); the games shelf only fills an empty Recent.
        var shelfGames = recent.Count > 0 ? new List<Item>() : games.Where(g => !_recentKeys.Contains(g.Key)).Take(GamesShown).ToList();
        var shelfFavorites = favorites.Take(FavoritesShown).ToList();

        foreach (var item in recent) AddTile(item, RecentRow);
        foreach (var item in shelfGames) AddTile(item, GamesRow);
        foreach (var item in shelfFavorites) AddTile(item, FavRow);
        RecentGroup.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        GamesGroup.Visibility = shelfGames.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FavGroup.Visibility = shelfFavorites.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        UpdateLayout();
        Select(Math.Max(0, _tiles.FindIndex(t => t.Item.Key == _remembered[HomePage])));
    }

    private double TileWidth => _page == GamesPage ? 220 : _page == HomePage ? 160 : 232;

    private BitmapSource? IconOf(Item item) => _found!.Icons.GetValueOrDefault(item.AppId ?? item.LaunchUri);

    private BitmapSource? CoverOf(Item item) =>
        item.CoverPath is not null ? _found!.Covers.GetValueOrDefault(item.CoverPath) : null;

    private Rgb? ColorOf(BitmapSource? picture)
    {
        if (picture is null) return null;
        if (_colors.TryGetValue(picture, out var known)) return known;
        var converted = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
        converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);
        return _colors[picture] = Tint.Dominant(pixels);
    }

    private static Color ToColor(Rgb c) => Color.FromRgb(c.R, c.G, c.B);

    private Rgb ThemeRgb(string key)
    {
        var color = ((SolidColorBrush)FindResource(key)).Color;
        return new(color.R, color.G, color.B);
    }

    private void AddTile(Item item, Panel panel)
    {
        var cover = _page == AppsPage ? null : CoverOf(item);
        var icon = IconOf(item);
        var color = ColorOf(cover ?? icon);

        if (_page == HomePage)
        {
            // Home: wide cards for recent items and favorites, tall covers for the games.
            var tall = panel == GamesRow;
            var width = tall ? 180.0 : 390.0;
            var card = new Border { Width = width, Height = tall ? 270 : 150, CornerRadius = new CornerRadius(tall ? 16 : 18) };
            if (tall) FillArt(card, item.Name, cover, icon, color, 76, icon is null, 19);
            else FillWide(card, item.Name, HeroOf(item), cover, icon, color);
            Place(item, card, width, tall ? item.Name : null, panel, color);
            return;
        }

        var height = _page == GamesPage ? 330 : 156;
        var art = new Border { Width = TileWidth, Height = height, CornerRadius = new CornerRadius(10) };
        FillArt(art, item.Name, cover, icon, color, 76, _page == GamesPage || icon is null, 19);
        Place(item, art, TileWidth, item.Name, panel, color);
    }

    /// <summary>A wide card: a band of the cover or the icon on a tinted shade, with the name at the bottom left.</summary>
    private void FillWide(Border art, string name, BitmapSource? hero, BitmapSource? cover, BitmapSource? icon, Rgb? color)
    {
        var grid = new Grid();
        double nameWidth = 340;
        if (hero is not null)
        {
            // Steam's wide picture fits the card as it is: no crop of a tall cover, no logo printed twice.
            art.Background = new ImageBrush(hero) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center };
            grid.Children.Add(new Border
            {
                Background = new LinearGradientBrush(Color.FromArgb(0x10, 0, 0, 0), Color.FromArgb(0xD0, 0, 0, 0), 90)
            });
        }
        else
        {
            art.Background = TileGradient(color ?? new Rgb(128, 136, 150));
            if (cover is not null)
            {
                // No wide picture: the cover stands on the right of the card, like in the big panel.
                nameWidth = 230;
                grid.Children.Add(new Border
                {
                    Width = 92, Height = 138, CornerRadius = new CornerRadius(10), HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 20, 0),
                    Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill },
                    Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 20, ShadowDepth = 4, Opacity = 0.45 }
                });
            }
            else if (icon is not null)
                grid.Children.Add(new Image
                {
                    Source = icon, Width = 70, Height = 70, HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 22, 26, 0)
                });
        }
        grid.Children.Add(new TextBlock
        {
            Text = name, FontSize = 26, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 26, 20), MaxWidth = nameWidth,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        art.Child = grid;
    }

    /// <summary>The picture of a tile: the cover if there is one, otherwise the icon on a shade taken from it.</summary>
    private void FillArt(Border art, string name, BitmapSource? cover, BitmapSource? icon, Rgb? color,
        double iconSize, bool nameInside, double nameSize)
    {
        art.Child = null;
        if (cover is not null)
        {
            art.Background = new ImageBrush(cover) { Stretch = Stretch.UniformToFill };
            return;
        }
        // Each tile takes its shade from its own icon.
        art.Background = TileGradient(color ?? new Rgb(128, 136, 150));
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (icon is not null)
            stack.Children.Add(new Image { Source = icon, Width = iconSize, Height = iconSize });
        if (nameInside)
            stack.Children.Add(new TextBlock
            {
                Text = name, FontSize = nameSize, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, icon is null ? 0 : 16, 12, 0),
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center
            });
        art.Child = stack;
    }

    /// <summary>Puts the selection frame and the mouse actions around a tile or card.</summary>
    private void Place(Item item, FrameworkElement art, double width, string? caption, Panel panel, Rgb? color)
    {
        var frame = new Border
        {
            BorderThickness = new Thickness(3), Padding = new Thickness(2), CornerRadius = new CornerRadius(_page == HomePage ? 21 : 15),
            BorderBrush = Brushes.Transparent, Child = art
        };
        var tile = new StackPanel
        {
            Width = width + 10, Margin = _page == HomePage ? new Thickness(14, 10, 14, 12) : new Thickness(7, 0, 7, 20), Cursor = Cursors.Hand,
            RenderTransformOrigin = new Point(0.5, 0.5)
        };
        tile.Children.Add(frame);
        if (caption is not null) tile.Children.Add(new TextBlock
        {
            Text = caption, FontSize = _page == HomePage ? 19 : 16, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(5, 8, 5, 0),
            Foreground = Theme("Muted")
        });

        var index = _tiles.Count;
        tile.MouseLeftButtonUp += (_, _) => { LeaveBar(); Select(index); Launch(); };
        tile.MouseRightButtonUp += (_, _) => { LeaveBar(); Select(index); ShowItemOptions(); };
        panel.Children.Add(tile);
        _tiles.Add((item, frame, color));
    }

    private void Select(int index)
    {
        if (_selected >= 0 && _selected < _tiles.Count) Highlight(_tiles[_selected].Frame, false, null);
        _selected = index >= 0 && index < _tiles.Count ? index : -1;
        ShowDetails();
        if (_selected < 0) return;
        var (_, frame, color) = _tiles[_selected];
        Highlight(frame, true, color);
        var tile = (FrameworkElement)frame.Parent;
        if (_page != HomePage) { tile.BringIntoView(); return; }
        // Home: the first shelf shows everything from the top; lower shelves scroll into view with their caption.
        var first = new[] { RecentRow, GamesRow, FavRow }.FirstOrDefault(r => r.Children.Count > 0);
        if (first is not null && first.Children.Contains(tile)) ShelfScroller.ScrollToTop();
        else tile.BringIntoView(new Rect(-20, -60, tile.ActualWidth + 40, tile.ActualHeight + 90));
    }

    /// <summary>The large header and the background glow for the selected item.</summary>
    private void ShowDetails()
    {
        UpdateHints();
        if (_page == HomePage)
        {
            ShowBanner();
            PaintHomeCards();
            return;
        }
        Rgb? color = null;
        BitmapSource? icon = null;
        var name = "";
        var info = "";
        if (_selected >= 0)
        {
            var (item, _, tint) = _tiles[_selected];
            color = tint;
            icon = IconOf(item);
            name = item.Name;
            info = _page != AppsPage && (item.DetectedGame || _preferences.Games.Contains(item.Key))
                ? (item.DetectedGame ? item.Store : "Added by you")
                : Catalog.CategoryOf(item, _preferences)
                    + (_preferences.Favorites.Contains(item.Key) ? "  •  Favorite" : "");
        }
        else if (_page == AppsPage && _found is not null)
        {
            name = _category;
            info = _tiles.Count == 1 ? "1 app" : $"{_tiles.Count} apps";
        }

        HeroName.Text = name;
        HeroInfo.Text = info;
        PaintHeroCard(Hero, color);
        HeroIcon.Source = icon;
        HeroIcon.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;

        var background = ThemeRgb("Background");
        var glow = color is { } c ? background.Mix(c, 0.38) : background.Mix(new Rgb(128, 136, 150), 0.10);
        _glow.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(ToColor(glow), TimeSpan.FromMilliseconds(250)));
    }

    private static Rgb Scale(Rgb c, double f) => new(
        (byte)Math.Clamp(Math.Round(c.R * f), 0, 255), (byte)Math.Clamp(Math.Round(c.G * f), 0, 255), (byte)Math.Clamp(Math.Round(c.B * f), 0, 255));

    /// <summary>The bright colors of a panel (top left, bottom right) taken from a tint, and whether dark text suits them.</summary>
    private static (Color Top, Color Bottom, bool Dark) PanelColors(Rgb tint)
    {
        // A rich but calm tone of the item's color (a gray pulled toward it), never so bright that light text is lost.
        var top = new Rgb(96, 98, 110).Mix(tint, 0.74);
        var luminance = (0.2126 * top.R + 0.7152 * top.G + 0.0722 * top.B) / 255;
        if (luminance > 0.40) top = Scale(top, 0.40 / luminance);
        var bottom = Scale(top, 0.72);
        return (ToColor(top), ToColor(bottom), false);
    }

    private static (double H, double S, double V) ToHsv(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = ((g - b) / d) % 6;
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h *= 60;
            if (h < 0) h += 360;
        }
        return (h, max == 0 ? 0 : d / max, max);
    }

    private static Color FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        double r, g, b;
        if (h < 60) { r = c; g = x; b = 0; }
        else if (h < 120) { r = x; g = c; b = 0; }
        else if (h < 180) { r = 0; g = c; b = x; }
        else if (h < 240) { r = 0; g = x; b = c; }
        else if (h < 300) { r = x; g = 0; b = c; }
        else { r = c; g = 0; b = x; }
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    /// <summary>A rich version of a tint: same hue (turned by some degrees), stronger color, chosen brightness.
    /// Greyish tints stay calm; yellows turn towards orange so that they do not go muddy.</summary>
    private static Color Vivid(Rgb tint, double hueShift, double saturation, double value)
    {
        var (h, s, _) = ToHsv(tint);
        var sat = Math.Clamp(s * 1.2, 0, 1);
        if (s > 0.2) sat = Math.Max(sat, 0.4);
        var direction = h > 40 && h < 110 ? -1 : 1;
        return FromHsv(h + hueShift * direction, sat * saturation, value);
    }

    /// <summary>The fill of a card without a picture: from a bright shade of its color to a deeper, turned one.</summary>
    private static LinearGradientBrush TileGradient(Rgb tint) =>
        new(Vivid(tint, -8, 0.65, 0.46), Vivid(tint, 26, 0.58, 0.25), new Point(0, 0), new Point(1, 1));

    private static readonly Color DarkText = Color.FromRgb(0x14, 0x16, 0x1A);
    private static readonly Color LightText = Color.FromRgb(0xF2, 0xF3, 0xF5);

    /// <summary>The big panel of the Home tab and the flat color behind the page, for the selected item.</summary>
    private void ShowBanner()
    {
        Rgb? color = null;
        BitmapSource? cover = null, icon = null;
        Item? item = null;
        string label, name, info, play;

        if (_found is null)
        {
            label = "STARTING";
            name = "One moment…";
            info = "Looking for your games and apps.";
            play = "";
        }
        else if (_selected >= 0)
        {
            (item, _, color) = _tiles[_selected];
            cover = CoverOf(item);
            icon = IconOf(item);
            label = _recentKeys.Contains(item.Key) ? "CONTINUE" : IsGame(item) ? "YOUR LIBRARY" : "FAVORITE";
            name = item.Name;
            info = DescribeForBanner(item);
            play = IsGame(item) ? "Play" : "Open";
        }
        else
        {
            label = "GET STARTED";
            name = "Pick a game";
            info = "Open the Games tab to start playing. Whatever you open from Hearthpad shows up here.";
            play = "Open Games";
        }

        // Art: Steam's wide picture if there is one, otherwise a soft blur of the cover.
        BitmapSource? art = null;
        if (item is not null)
        {
            art = HeroOf(item);
            if (art is null && cover is not null) art = SoftOf(cover);
        }

        var tint = color ?? new Rgb(128, 136, 150);
        _homeTint = tint;
        var panelTop = ToColor(ThemeRgb("Surface"));
        var panelBottom = panelTop;
        var dark = false;
        if (item is not null) (panelTop, panelBottom, dark) = PanelColors(tint);
        var textDark = dark && art is null;
        var fore = textDark ? DarkText : LightText;
        var foreBrush = new SolidColorBrush(fore);

        HeroPanel.Background = new LinearGradientBrush(panelTop, panelBottom, new Point(0, 0), new Point(1, 1));
        HeroGlow.Background = new SolidColorBrush(panelTop);
        HeroGlow.Effect = new DropShadowEffect
        {
            Color = item is null ? Color.FromRgb(0x30, 0x34, 0x3C) : ToColor(tint), BlurRadius = 140, ShadowDepth = 0, Opacity = 0.42
        };

        PanelArt.Source = art;
        PanelArt.Visibility = art is null ? Visibility.Collapsed : Visibility.Visible;
        PanelShade.Visibility = art is null ? Visibility.Collapsed : Visibility.Visible;
        if (art is not null)
            PanelArt.BeginAnimation(OpacityProperty, new DoubleAnimation(0, cover is not null && HeroOf(item!) is null ? 0.85 : 1, TimeSpan.FromMilliseconds(350)));

        if (cover is not null)
        {
            PanelCover.Visibility = Visibility.Visible;
            FillArt(PanelCover, name, cover, null, color, 0, false, 0);
            PanelCover.Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 50, ShadowDepth = 8, Opacity = 0.4 };
        }
        else
        {
            PanelCover.Visibility = Visibility.Collapsed;
        }
        PanelIcon.Source = cover is null ? icon : null;
        PanelIcon.Visibility = cover is null && icon is not null ? Visibility.Visible : Visibility.Collapsed;

        BannerLabel.Text = label;
        BannerLabel.Foreground = foreBrush;
        BannerLabel.Opacity = 0.75;
        BannerName.Text = name;
        BannerName.Foreground = foreBrush;
        // Long names get a smaller size so that they stay on one or two lines.
        var size = name.Length <= 9 ? 100 : name.Length <= 14 ? 76 : name.Length <= 24 ? 58 : 46;
        BannerName.FontSize = size;
        BannerName.MaxHeight = size * 1.3 * 2;
        BannerInfo.Text = info;
        BannerInfo.Foreground = foreBrush;
        BannerInfo.Opacity = 0.85;
        PlayText.Text = play;
        PlayText.Foreground = new SolidColorBrush(textDark ? LightText : DarkText);
        PlayGlyph.Fill = PlayText.Foreground;
        PlayButton.Background = new SolidColorBrush(textDark ? DarkText : Colors.White);
        PlayButton.Visibility = play.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        OptionsButton.Background = new SolidColorBrush(Color.FromArgb(0x33, fore.R, fore.G, fore.B));
        OptionsText.Foreground = foreBrush;
        OptionsButton.Visibility = item is not null ? Visibility.Visible : Visibility.Collapsed;

        BannerChips.Children.Clear();
        if (item is not null)
            foreach (var chip in ChipsFor(item)) BannerChips.Children.Add(MakeChip(chip, fore));
        BannerChips.Visibility = BannerChips.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // Rich background: three shades of the item's color, the last two turned a little in hue.
        static void Fade(GradientStop stop, Color to) =>
            stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(400)));
        var a = Vivid(tint, -10, 0.78, 0.31);
        Fade(_bgA, a);
        Fade(_bgB, Vivid(tint, 28, 0.70, 0.20));
        Fade(_bgC, Vivid(tint, 58, 0.62, 0.13));
        Fade(_auraCenter, Color.FromArgb((byte)(color is null ? 0x1C : 0x44), a.R, a.G, a.B));
        Fade(_auraEdge, Color.FromArgb(0, a.R, a.G, a.B));
    }

    private bool IsGame(Item item) => item.DetectedGame || _preferences.Games.Contains(item.Key);

    /// <summary>"Played 2 hours ago", or a plain note when Hearthpad never opened it.</summary>
    private string DescribeForBanner(Item item)
    {
        var game = IsGame(item);
        if (!_preferences.RecentTimes.TryGetValue(item.Key, out var when))
            return game ? "Not played from Hearthpad yet" : "Not opened from Hearthpad yet";
        return RelativeTime.Ago(when, DateTime.UtcNow, game ? "Played" : "Opened");
    }

    private List<string> ChipsFor(Item item)
    {
        var chips = new List<string>();
        if (item.DetectedGame) chips.Add(item.Store);
        else if (IsGame(item)) chips.Add("Added by you");
        else chips.Add(Catalog.CategoryOf(item, _preferences));
        if (_preferences.Favorites.Contains(item.Key)) chips.Add("★ Favorite");
        return chips;
    }

    private Border MakeChip(string text, Color fore) => new()
    {
        CornerRadius = new CornerRadius(16), Padding = new Thickness(16, 5, 16, 7), Margin = new Thickness(0, 0, 10, 0),
        BorderThickness = new Thickness(1.5), BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, fore.R, fore.G, fore.B)),
        Background = new SolidColorBrush(Color.FromArgb(0x1A, fore.R, fore.G, fore.B)),
        Child = new TextBlock { Text = text, FontSize = 17, Foreground = new SolidColorBrush(fore) }
    };

    // ---------- Pictures of the Home panel ----------

    /// <summary>Steam's wide picture of a game, if it has one on this PC. Loaded when first needed.</summary>
    private BitmapSource? HeroOf(Item item)
    {
        if (item.HeroPath is null) return null;
        if (_heroes.TryGetValue(item.HeroPath, out var known)) return known;
        BitmapSource? picture = null;
        try
        {
            using var stream = File.OpenRead(item.HeroPath);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 1600;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            picture = image;
        }
        catch (Exception)
        {
            // Damaged or missing picture: the game simply has no wide art.
        }
        return _heroes[item.HeroPath] = picture;
    }

    /// <summary>A tiny copy of a picture: stretched over the screen it looks like a soft blur of its colors.</summary>
    private BitmapSource? SoftOf(BitmapSource picture)
    {
        if (_soft.TryGetValue(picture, out var known)) return known;
        BitmapSource? result = null;
        try
        {
            if (picture.PixelWidth > 0)
            {
                var scale = 40.0 / picture.PixelWidth;
                var tiny = new TransformedBitmap(picture, new ScaleTransform(scale, scale));
                tiny.Freeze();
                result = tiny;
            }
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or InvalidOperationException) { }
        return _soft[picture] = result;
    }

    /// <summary>The key hints at the bottom right, rebuilt only when they change.</summary>
    private void UpdateHints()
    {
        PaintStrip();
        var hints = new List<(string Key, string Label)>();
        if (_page == HomePage)
        {
            if (_found is not null && _tiles.Count == 0) hints.Add(("A", "Open Games"));
            else if (_found is not null) hints.AddRange([("A", "Play"), ("X", "Options")]);
        }
        else if (_page == ConnPage)
        {
            hints.AddRange([("LB RB", "Sections"), ("LT RT", "Category"), ("A", "Select"), ("B", "Back"), ("Y", "Refresh")]);
        }
        else if (_page == UpdPage)
        {
            hints.AddRange([("LB RB", "Sections"), ("LT RT", "Category"), ("A", "Select"), ("B", "Back"), ("Y", "Check")]);
        }
        else if (_page is SetPage or MaintPage)
        {
            hints.AddRange([("LB RB", "Sections"), ("LT RT", "Category"), ("A", "Select"), ("B", "Back"), ("Y", "Refresh")]);
        }
        else if (_page == CleanPage)
        {
            hints.AddRange(CleanHints());
        }
        else
        {
            hints.Add(("LB RB", "Sections"));
            if (_page == AppsPage) hints.Add(("LT RT", "Category"));
            hints.AddRange([("A", "Open"), ("X", "Options"), ("Y", "Rescan")]);
        }
        var key = string.Join("|", hints.Select(h => h.Key + h.Label));
        if (key == _hintsKey) return;
        _hintsKey = key;
        Hints.Children.Clear();
        for (var i = 0; i < hints.Count; i++)
        {
            var (button, label) = hints[i];
            Hints.Children.Add(new Border
            {
                MinWidth = 34, Height = 34, Padding = new Thickness(9, 0, 9, 0), CornerRadius = new CornerRadius(17),
                Background = new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
                Child = new TextBlock
                {
                    Text = button, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Theme("Text"),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
                }
            });
            Hints.Children.Add(new TextBlock
            {
                Text = label, FontSize = 20, Foreground = Theme("Muted"), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, i == hints.Count - 1 ? 0 : 36, 0)
            });
        }
    }

    private void LeaveBar()
    {
        _onBar = false;
        PaintBar();
    }

    private void Highlight(Border frame, bool on, Rgb? color)
    {
        frame.BorderBrush = on ? Theme("Selection") : Brushes.Transparent;
        // The selected tile glows in its own color and its name lights up.
        frame.Effect = on
            ? new DropShadowEffect { Color = ToColor(color ?? new Rgb(200, 205, 215)), BlurRadius = 40, ShadowDepth = 0, Opacity = 0.55 }
            : null;
        var tile = (StackPanel)frame.Parent;
        tile.RenderTransform = on ? new ScaleTransform(1.06, 1.06) : Transform.Identity;
        if (tile.Children.Count > 1 && tile.Children[1] is TextBlock caption)
            caption.Foreground = Theme(on ? "Text" : "Muted");
    }

    private void Launch()
    {
        if (Overlay.Visibility == Visibility.Visible) return;
        // Nothing opened yet: the Play button of the banner leads to the games.
        if (_page == HomePage && _tiles.Count == 0 && _found is not null)
        {
            ShowPage(GamesPage);
            return;
        }
        if (_selected < 0) return;
        StartCountdown(_tiles[_selected].Item);
    }

    private const int CountdownSeconds = 3;

    /// <summary>Starting anything first shows a short countdown that can be cancelled (B, Menu or Cancel).</summary>
    private void StartCountdown(Item item)
    {
        _countLeft = CountdownSeconds;
        ShowOverlay(CountdownTitle(item), "Press B to cancel.",
            ("Cancel", CloseOverlay),
            ("Start now", () => { CloseOverlay(); LaunchNow(item); }));
        // After ShowOverlay: it clears any countdown that was running before.
        _countItem = item;
        _countTimer.Start();
    }

    private string CountdownTitle(Item item) => $"Starting {item.Name} in {_countLeft}…";

    private void CountdownTick()
    {
        var item = _countItem;
        if (item is null) { _countTimer.Stop(); return; }
        _countLeft--;
        if (_countLeft > 0)
        {
            OverlayTitle.Text = CountdownTitle(item);
            return;
        }
        CloseOverlay(); // also stops the timer and forgets the item
        LaunchNow(item);
    }

    private void LaunchNow(Item item)
    {
        try
        {
            // Everything goes through explorer.exe: Hearthpad runs as administrator, but games and
            // programs must start with normal rights (explorer hands them its own).
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{item.LaunchUri}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception e)
        {
            var hint = item.Store == "App" ? "Check that it is still installed." : $"Check that {item.Store} is installed and signed in.";
            ShowError($"{item.Name} did not start", $"{hint}\n{e.Message}");
            return;
        }
        _preferences.AddRecent(item.Key);
        // The list of recent items is a convenience: failing to save it must not get in the way.
        try { _preferences.Save(PreferencesFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        ShowOverlay($"Starting {item.Name}…", "", ("Back", () => { CloseOverlay(); if (_page == HomePage) ShowTiles(); }));
        _launchTimer.Start();
    }

    // ---------- The user's choices ----------

    private void ShowItemOptions()
    {
        if (_selected < 0) return;
        var item = _tiles[_selected].Item;
        var options = new List<(string, Action)> { ("Open", () => { CloseOverlay(); Launch(); }) };
        if (_page == HomePage)
        {
            if (_recentKeys.Contains(item.Key))
                options.Add(("Remove from Recent", () => Change(p => p.RemoveRecent(item.Key))));
        }
        else if (_page == GamesPage)
        {
            options.Add(("Move to Apps", () => Change(p => p.SetGame(item.Key, item.DetectedGame, false))));
        }
        else
        {
            if (_preferences.Favorites.Contains(item.Key))
                options.Add(("Remove from Favorites", () => Change(p => p.Favorites.Remove(item.Key))));
            else
                options.Add(("Add to Favorites", () => Change(p => p.Favorites.Add(item.Key))));
            options.Add(("Add to Games", () => Change(p => p.SetGame(item.Key, item.DetectedGame, true))));
            options.Add(("Change category", () => ShowCategories(item)));
            if (Catalog.IsHidden(item, _preferences))
                options.Add(("Show in categories", () => Change(p => p.SetHidden(item.Key, false))));
            else
                options.Add(("Hide", () => Change(p => p.SetHidden(item.Key, true))));
        }
        options.Add(("Cancel", CloseOverlay));
        ShowOverlay(item.Name, "", [.. options]);
    }

    private void ShowCategories(Item item) => ShowOverlay("Change category", item.Name,
        [.. Categories.All.Select(c => (c, (Action)(() => Change(p => p.Categories[item.Key] = c)))), ("Cancel", CloseOverlay)]);

    private void Change(Action<Preferences> change)
    {
        CloseOverlay();
        change(_preferences);
        try
        {
            _preferences.Save(PreferencesFile);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowError("Your choice was not saved", "It will be lost when Hearthpad closes.\n" + e.Message);
        }
        var position = _selected;
        _remembered[_page] = null;
        _selected = -1;
        _onBar = false;
        Rebuild();
        Select(Math.Min(position, _tiles.Count - 1));
    }

    // ---------- Overlay (menu and messages) ----------

    public void ShowError(string title, string text)
    {
        Log.Write($"{title}: {text}");
        ShowOverlay(title, text, ("OK", CloseOverlay));
    }

    /// <summary>Asks first; "Cancel" is the row that is selected.</summary>
    private void Confirm(string title, string text, string label, Action run) =>
        ShowOverlay(title, text, ("Cancel", CloseOverlay), (label, () => { CloseOverlay(); run(); }));

    private void ShowOverlay(string title, string text, params (string Label, Action Run)[] options)
    {
        _launchTimer.Stop();
        _countTimer.Stop();
        _countItem = null;
        OverlayTitle.Text = title;
        OverlayText.Text = text;
        OverlayText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        Options.Children.Clear();
        _options.Clear();
        foreach (var (label, run) in options)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(8), Padding = new Thickness(18, 12, 18, 12), Margin = new Thickness(0, 4, 0, 0),
                BorderThickness = new Thickness(2), Background = Brushes.Transparent, Cursor = Cursors.Hand,
                Child = new TextBlock { Text = label, FontSize = 19 }
            };
            row.MouseLeftButtonUp += (_, _) => run();
            Options.Children.Add(row);
            _options.Add((row, run));
        }
        Overlay.Visibility = Visibility.Visible;
        SelectOption(0);
    }

    private void CloseOverlay()
    {
        _launchTimer.Stop();
        _countTimer.Stop();
        _countItem = null;
        Overlay.Visibility = Visibility.Collapsed;
    }

    private void SelectOption(int index)
    {
        _option = Math.Clamp(index, 0, Math.Max(0, _options.Count - 1));
        for (var i = 0; i < _options.Count; i++)
            _options[i].Row.BorderBrush = i == _option ? Theme("Selection") : Brushes.Transparent;
        if (_options.Count > 0) _options[_option].Row.BringIntoView();
    }

    // ---------- Input ----------

    private void ReadPad()
    {
        // While a game or another program is in front, the controller belongs to it.
        if (!IsActive) return;
        var now = _time.ElapsedMilliseconds;
        var pressed = _pad.Read(_xinput.Held(now), now);
        if (pressed == PadButton.None) return;

        Mouse.OverrideCursor = Cursors.None;
        foreach (var button in Enum.GetValues<PadButton>())
            if (button != PadButton.None && pressed.HasFlag(button)) Act(button);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (KbOpen)
        {
            KbPhysicalKey(e);
            return;
        }
        var button = e.Key switch
        {
            Key.Up => PadButton.Up,
            Key.Down => PadButton.Down,
            Key.Left => PadButton.Left,
            Key.Right => PadButton.Right,
            Key.Enter => PadButton.Accept,
            Key.Escape => PadButton.Menu,
            Key.Back => PadButton.Back,
            Key.F5 => PadButton.Refresh,
            Key.O or Key.Apps => PadButton.Options,
            Key.Q => PadButton.PreviousCategory,
            Key.E => PadButton.NextCategory,
            Key.PageUp => PadButton.PreviousTab,
            Key.PageDown => PadButton.NextTab,
            Key.Tab => PadButton.NextTab,
            _ => PadButton.None
        };
        if (button == PadButton.None) return;
        e.Handled = true;
        if (e.Key == Key.Tab && (_page is AppsPage or ConnPage or UpdPage or SetPage or MaintPage) && Overlay.Visibility != Visibility.Visible)
        {
            ShowPage(HomePage);
            return;
        }
        // Holding Enter must not start a game twice; holding an arrow keeps moving.
        if (!e.IsRepeat || button is PadButton.Up or PadButton.Down or PadButton.Left or PadButton.Right) Act(button);
    }

    private void Act(PadButton button)
    {
        if (KbOpen)
        {
            ActKeyboard(button);
            return;
        }

        if (Overlay.Visibility == Visibility.Visible)
        {
            if (button == PadButton.Up) SelectOption(_option - 1);
            else if (button == PadButton.Down) SelectOption(_option + 1);
            else if (button == PadButton.Accept && _options.Count > 0) _options[_option].Run();
            else if (button is PadButton.Back or PadButton.Menu) CloseOverlay();
            return;
        }

        if (_page == CleanPage)
        {
            ActClean(button);
            return;
        }
        // The Menu button opens Clean Uninstall.
        if (button == PadButton.Menu)
        {
            OpenClean();
            return;
        }

        if (button == PadButton.Refresh) { if (_page == ConnPage) _ = RefreshConnectionsAsync(); else if (_page == UpdPage) RefreshUpdates(); else if (_page == SetPage) { _setAt = DateTime.MinValue; _ = RefreshSettingsAsync(); } else if (_page == MaintPage) ShowMaintenance(); else _ = ScanAsync(); }
        else if (button == PadButton.PreviousTab) { if (_page >= ConnPage) ShowPage(AppsPage); else if (_page > HomePage) ShowPage(_page - 1); }
        else if (button == PadButton.NextTab) { if (_page == AppsPage) ShowPage(_settingsSub); else if (_page < AppsPage) ShowPage(_page + 1); }
        else if (button is PadButton.PreviousCategory or PadButton.NextCategory)
        {
            if (_page == AppsPage) StepCategory(button == PadButton.NextCategory ? 1 : -1);
            else if (_page >= ConnPage) StepSub(button == PadButton.NextCategory ? 1 : -1);
        }
        else if (_page == ConnPage) ActConnections(button);
        else if (_page == UpdPage) ActUpdates(button);
        else if (_page == SetPage) ActSettings(button);
        else if (_page == MaintPage) ActMaintenance(button);
        else if (_onBar)
        {
            if (button == PadButton.Left) StepCategory(-1);
            else if (button == PadButton.Right) StepCategory(1);
            else if (button is PadButton.Down or PadButton.Accept && _tiles.Count > 0) FocusBar(false);
        }
        else switch (button)
        {
            case PadButton.Up:
                if (_page == AppsPage && _selected < Columns) FocusBar(true);
                else Step(Move.Up);
                break;
            case PadButton.Down: Step(Move.Down); break;
            case PadButton.Left: Step(Move.Left); break;
            case PadButton.Right: Step(Move.Right); break;
            case PadButton.Back: if (_page == AppsPage) FocusBar(true); break;
            case PadButton.Accept: Launch(); break;
            case PadButton.Options: ShowItemOptions(); break;
        }
    }

    // Outer width of a tile: art + frame and margins.
    private int Columns => Math.Max(1, (int)(Tiles.ActualWidth / (TileWidth + 24)));

    private void Step(Move move) => Select(_page == HomePage
        ? GridNavigation.NextInSections(_selected, [RecentRow.Children.Count, GamesRow.Children.Count, FavRow.Children.Count], 100, move)
        : GridNavigation.Next(_selected, _tiles.Count, Columns, move));

    private void OnMouseMoved(object sender, MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        if (position == _mouse) return;
        _mouse = position;
        Mouse.OverrideCursor = null;
    }

    private Brush Theme(string key) => (Brush)FindResource(key);
}
