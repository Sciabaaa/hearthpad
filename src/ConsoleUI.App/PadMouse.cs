using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.Gaming.Input;

namespace ConsoleUI.Shell;

/// <summary>
/// The controller as a mouse. It works only while another program is in front: on by itself, except in
/// full-screen programs (games); holding View for 1.5 seconds turns it on or off.
/// It starts by itself (module initializer), so no other file has to call it.
/// </summary>
internal static class PadMouse
{
    private const double PointerSpeed = 1100;   // pixels per second at full tilt, on a 1080p screen, at level 3
    private const double WheelSpeed = 1400;     // wheel units per second (120 = one notch)
    private const int HoldToToggleMs = 1500;

    private const ushort Up = 0x0001, Down = 0x0002, Left = 0x0004, Right = 0x0008, View = 0x0020,
        LB = 0x0100, RB = 0x0200, A = 0x1000, B = 0x2000, X = 0x4000, Y = 0x8000;

    // Programs that already read the controller themselves.
    private static readonly HashSet<string> OwnPadSupport = new(StringComparer.OrdinalIgnoreCase)
        { "XboxPcApp", "Battle.net", "upc", "UbisoftConnect", "Minecraft", "MinecraftLauncher" };

    // Rockstar's launcher is smooth with a real mouse but not with positions: it gets movements, like a mouse sends.
    private static readonly HashSet<string> RelativeMoves = new(StringComparer.OrdinalIgnoreCase)
        { "Launcher", "SocialClubHelper" };

    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static readonly bool[] Connected = new bool[4];
    private static readonly double[] Levels = [0.55, 0.75, 1.0, 1.35, 1.8];
    private static readonly string LevelFile = Path.Combine(Log.Folder, "padmouse.txt");
    // Programs where the user switched the mouse off with View: remembered.
    private static readonly string OffFile = Path.Combine(Log.Folder, "padmouse-off.txt");
    private static readonly HashSet<string> SwitchedOff = new(StringComparer.OrdinalIgnoreCase);
    private static string _program = "?";
    private static Dispatcher? _ui;
    private static int _level = 2;
    private static double _fullTilt;
    private static double _lastTick, _gap;
    private static long _nextSlowLog;
    private static long _nextSearch, _viewSince = -1, _nextRepeat;
    private static bool _levelHeld, _viewUsed, _waitForRelease = true, _leftDown, _rightDown;
    private static uint _process;
    private static bool _excluded;
    private static bool? _forced;
    private static ushort _previous;
    private static double _x, _y, _wheel;
    private static bool _announce;

    [ModuleInitializer]
    internal static void Start()
    {
        // Runs before the app: the thread starts when the window loop is running.
        _ui = Dispatcher.CurrentDispatcher;
        _ui.InvokeAsync(() => new Thread(Loop) { IsBackground = true, Name = "Pad mouse" }.Start(),
            DispatcherPriority.ApplicationIdle);
    }

    /// <summary>
    /// Its own thread and a high-resolution timer: a window timer is irregular, above all while the window is
    /// behind another one, and the pointer jumps.
    /// </summary>
    private static void Loop()
    {
        try
        {
            LoadLevel();
            LoadSwitchedOff();
            var timer = CreateWaitableTimerEx(0, 0, 0x00000002, 0x1F0003);
            while (true)
            {
                Tick();
                if (_process == 0) { Thread.Sleep(30); continue; }
                long due = -70_000; // 7 ms, in units of 100 ns
                if (timer != 0 && SetWaitableTimer(timer, in due, 0, 0, 0, false)) WaitForSingleObject(timer, 100);
                else Thread.Sleep(7);
            }
        }
        catch (Exception ex)
        {
            Release();
            Log.Write("Pad mouse stopped: " + ex);
        }
    }

    private static void Tick()
    {
        var now = Clock.ElapsedMilliseconds;
        var time = Clock.Elapsed.TotalSeconds;
        _gap = time - _lastTick;
        var seconds = Math.Min(_gap, 0.1);
        _lastTick = time;

        var window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out var process);
        if (window == 0 || process == Environment.ProcessId || QuietStart.Running)
        {
            // Hearthpad is in front: it reads the controller itself.
            Release();
            _process = 0;
            _viewSince = -1;
            _waitForRelease = true;
            return;
        }

        if (process != _process)
        {
            Release();
            _process = process;
            _forced = null;
            _program = Name(process);
            _excluded = OwnPadSupport.Contains(_program) || SwitchedOff.Contains(_program);
            _waitForRelease = true;
            _announce = true;
        }

        var pad = Read(now);
        // View + D-pad up or down: pointer speed, remembered.
        var turn = pad.Buttons & (Up | Down);
        if ((pad.Buttons & View) != 0 && turn != 0 && Active(window))
        {
            if (!_levelHeld) ChangeLevel((turn & Up) != 0 ? 1 : -1);
            _levelHeld = true;
            _viewUsed = true;
        }
        else _levelHeld = false;

        // Hold View: turns the mouse on or off for the program in front.
        if ((pad.Buttons & View) == 0) { _viewSince = -1; _viewUsed = false; }
        else if (_viewSince < 0) _viewSince = now;
        else if (!_viewUsed && now - _viewSince >= HoldToToggleMs)
        {
            _viewUsed = true;
            var on = !Active(window);
            _forced = on;
            Release();
            _announce = false;
            // A full-screen program is off anyway, so only a choice made in a window is kept.
            var keep = !IsFullScreen(window) && _program != "?";
            if (keep) Remember(on);
            Show(on ? "Pad mouse ON" : keep ? "Pad mouse OFF (remembered for this program)" : "Pad mouse OFF");
        }

        if (!Active(window))
        {
            Release();
            _waitForRelease = true;
            return;
        }

        if (_announce)
        {
            _announce = false;
            Show("Pad mouse ON");
        }

        // Buttons already held when the window appeared (the A that started it) do nothing.
        if (_waitForRelease)
        {
            if ((pad.Buttons & ~View) != 0) return;
            _waitForRelease = false;
            _previous = 0;
        }

        MovePointer(pad, seconds);
        Scroll(pad, seconds);
        // While View is held the D-pad sets the speed, so it sends no arrows.
        Buttons((pad.Buttons & View) != 0 ? (ushort)(pad.Buttons & ~(Up | Down)) : pad.Buttons, now);
    }

    private static bool Active(nint window) => _forced ?? (!_excluded && !IsFullScreen(window));

    /// <summary>Games, Big Picture and full-screen videos. The desktop covers the screen too, but does not count.</summary>
    private static bool IsFullScreen(nint window)
    {
        if (IsZoomed(window) || !GetWindowRect(window, out var w)) return false;
        var name = new char[64];
        var kind = new string(name, 0, GetClassName(window, name, name.Length));
        if (kind is "Progman" or "WorkerW") return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref info)) return false;
        var m = info.Monitor;
        return w.Left <= m.Left && w.Top <= m.Top && w.Right >= m.Right && w.Bottom >= m.Bottom;
    }

    private static string Name(uint id)
    {
        try
        {
            using var p = Process.GetProcessById((int)id);
            return p.ProcessName;
        }
        catch { return "?"; }
    }

    private static void MovePointer(in PadState pad, double seconds)
    {
        var (dx, dy, tilt) = Stick(pad.LeftX, pad.LeftY, 0.18);
        if (tilt == 0) { _fullTilt = 0; _x = _y = 0; return; }
        // Mostly cubic-like for precision, a little linear so that small tilts still move.
        var response = 0.12 * tilt + 0.88 * Math.Pow(tilt, 2.6);
        // Kept at the edge, it speeds up to cross the screen; letting go a little starts again.
        _fullTilt = tilt > 0.95 ? _fullTilt + seconds : 0;
        var boost = 1 + Math.Clamp((_fullTilt - 0.2) / 0.5, 0, 1);
        var speed = response * boost * PointerSpeed * Levels[_level] * GetSystemMetrics(1) / 1080.0
            * (pad.Slow ? 0.35 : pad.Fast ? 2.0 : 1.0);
        _x += dx * speed * seconds;
        _y -= dy * speed * seconds;
        int stepX = (int)_x, stepY = (int)_y;
        if (stepX == 0 && stepY == 0) return;
        _x -= stepX;
        _y -= stepY;
        if (RelativeMoves.Contains(_program))
        {
            Mouse(0x0001, 0, stepX, stepY);
            return;
        }
        // A slow round means something is holding the input back: noted, at most every 5 seconds.
        if (_gap > 0.03 && Clock.ElapsedMilliseconds >= _nextSlowLog)
        {
            _nextSlowLog = Clock.ElapsedMilliseconds + 5000;
            Log.Write($"Pad mouse: slow, {_gap * 1000:0} ms between moves in '{_program}'");
        }
        if (!GetCursorPos(out var point)) return;
        // A real input event (SetCursorPos only moves the arrow and can leave it hidden).
        int left = GetSystemMetrics(76), top = GetSystemMetrics(77);
        int width = Math.Max(GetSystemMetrics(78) - 1, 1), height = Math.Max(GetSystemMetrics(79) - 1, 1);
        var x = Math.Clamp(point.X + stepX - left, 0, width);
        var y = Math.Clamp(point.Y + stepY - top, 0, height);
        Mouse(0x0001 | 0x8000 | 0x4000, 0, (int)Math.Ceiling(x * 65535.0 / width), (int)Math.Ceiling(y * 65535.0 / height));
    }

    private static void Scroll(in PadState pad, double seconds)
    {
        var wheel = Stick(0, pad.RightY, 0.24);
        var amount = wheel.Y * wheel.Tilt * wheel.Tilt;
        if ((pad.Buttons & LB) != 0) amount = 0.6;
        if ((pad.Buttons & RB) != 0) amount = -0.6;
        if (amount == 0) { _wheel = 0; return; }
        _wheel += amount * WheelSpeed * seconds;
        var step = (int)_wheel / 40 * 40;
        if (step == 0) return;
        _wheel -= step;
        Mouse(0x0800, step);
    }

    /// <summary>Direction of the stick and how far it is tilted (0 to 1) beyond the dead zone.</summary>
    private static (double X, double Y, double Tilt) Stick(double x, double y, double dead)
    {
        var length = Math.Sqrt(x * x + y * y);
        if (length <= dead) return (0, 0, 0);
        return (x / length, y / length, Math.Min((length - dead) / (0.97 - dead), 1));
    }

    private static void ChangeLevel(int step)
    {
        _level = Math.Clamp(_level + step, 0, Levels.Length - 1);
        Show($"Pointer speed {_level + 1} of {Levels.Length}");
        try { File.WriteAllText(LevelFile, _level.ToString()); }
        catch (Exception ex) { Log.Write("Pad mouse speed: " + ex.Message); }
    }

    private static void LoadLevel()
    {
        try
        {
            if (File.Exists(LevelFile) && int.TryParse(File.ReadAllText(LevelFile), out var level))
                _level = Math.Clamp(level, 0, Levels.Length - 1);
        }
        catch (Exception ex) { Log.Write("Pad mouse speed: " + ex.Message); }
    }

    private static void Remember(bool on)
    {
        if (on) SwitchedOff.Remove(_program);
        else SwitchedOff.Add(_program);
        _excluded = !on || OwnPadSupport.Contains(_program);
        try
        {
            Directory.CreateDirectory(Log.Folder);
            File.WriteAllLines(OffFile, SwitchedOff);
        }
        catch (Exception ex) { Log.Write("Pad mouse list: " + ex.Message); }
    }

    private static void LoadSwitchedOff()
    {
        try
        {
            if (File.Exists(OffFile)) SwitchedOff.UnionWith(File.ReadAllLines(OffFile));
        }
        catch (Exception ex) { Log.Write("Pad mouse list: " + ex.Message); }
    }

    /// <summary>Messages are windows, so they belong to the window thread.</summary>
    private static void Show(string text) => _ui?.BeginInvoke(new Action(() => Toast(text)));

    private static void Buttons(ushort held, long now)
    {
        var pressed = (ushort)(held & ~_previous);
        var released = (ushort)(_previous & ~held);
        _previous = held;

        // A and X stay down while held, so dragging works.
        if ((pressed & A) != 0) { Mouse(0x0002); _leftDown = true; }
        if ((released & A) != 0 && _leftDown) { Mouse(0x0004); _leftDown = false; }
        if ((pressed & X) != 0) { Mouse(0x0008); _rightDown = true; }
        if ((released & X) != 0 && _rightDown) { Mouse(0x0010); _rightDown = false; }

        if ((pressed & B) != 0) Tap(0x1B, false);
        if ((pressed & Y) != 0) ToggleKeyboard();

        const ushort arrows = Up | Down | Left | Right;
        if ((pressed & arrows) != 0) _nextRepeat = now + 400;
        else if ((held & arrows) != 0 && now >= _nextRepeat) { pressed |= (ushort)(held & arrows); _nextRepeat = now + 120; }
        if ((pressed & Up) != 0) Tap(0x26, true);
        if ((pressed & Down) != 0) Tap(0x28, true);
        if ((pressed & Left) != 0) Tap(0x25, true);
        if ((pressed & Right) != 0) Tap(0x27, true);
    }

    private static void Release()
    {
        if (_leftDown) { Mouse(0x0004); _leftDown = false; }
        if (_rightDown) { Mouse(0x0010); _rightDown = false; }
        _previous = 0;
    }

    /// <summary>Windows' own on-screen keyboard, clicked with the pad pointer.</summary>
    private static void ToggleKeyboard()
    {
        try
        {
            var open = Process.GetProcessesByName("osk");
            if (open.Length == 0) Process.Start(new ProcessStartInfo("osk.exe") { UseShellExecute = true })?.Dispose();
            foreach (var p in open)
            {
                p.Kill();
                p.Dispose();
            }
        }
        catch (Exception ex) { Log.Write("On-screen keyboard: " + ex.Message); }
    }

    private static void Toast(string text)
    {
        var box = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(235, 20, 22, 28)),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(28, 16, 28, 16),
            Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 22 }
        };
        var toast = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ShowActivated = false, ShowInTaskbar = false, Topmost = true, Focusable = false,
            SizeToContent = SizeToContent.WidthAndHeight, Content = box
        };
        toast.SourceInitialized += (_, _) =>
        {
            // Never takes the focus and lets clicks pass through.
            var handle = new WindowInteropHelper(toast).Handle;
            SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x08000000 | 0x00000020);
        };
        toast.Loaded += (_, _) =>
        {
            toast.Left = (SystemParameters.PrimaryScreenWidth - toast.ActualWidth) / 2;
            toast.Top = 60;
        };
        toast.Show();
        // Closed, not hidden: a hidden window would keep Hearthpad running after it is closed.
        var end = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.6) };
        end.Tick += (_, _) => { end.Stop(); toast.Close(); };
        end.Start();
    }

    // ----- Controller -----

    private record struct PadState(ushort Buttons, double LeftX, double LeftY, double RightY, bool Slow, bool Fast);

    private static PadState Read(long now)
    {
        var search = now >= _nextSearch;
        if (search) _nextSearch = now + 2000;

        var state = new PadState();
        for (uint i = 0; i < 4; i++)
        {
            if (!Connected[i] && !search) continue;
            Connected[i] = XInputGetState(i, out var s) == 0;
            if (!Connected[i]) continue;
            var g = s.Gamepad;
            state.Buttons |= g.Buttons;
            state.LeftX = Larger(state.LeftX, g.LeftX / 32768.0);
            state.LeftY = Larger(state.LeftY, g.LeftY / 32768.0);
            state.RightY = Larger(state.RightY, g.RightY / 32768.0);
            state.Slow |= g.LeftTrigger > 100;
            state.Fast |= g.RightTrigger > 100;
        }
        ReadRaw(ref state);
        return state;
    }

    private static double Larger(double a, double b) => Math.Abs(b) > Math.Abs(a) ? b : a;

    /// <summary>PlayStation and other non-Xbox pads: left stick, D-pad and buttons (right stick not read).</summary>
    private static void ReadRaw(ref PadState state)
    {
        try
        {
            foreach (var c in RawGameController.RawGameControllers)
            {
                if (c.HardwareVendorId == 0x045E) continue;
                var buttons = new bool[c.ButtonCount];
                var switches = new GameControllerSwitchPosition[c.SwitchCount];
                var axes = new double[c.AxisCount];
                c.GetCurrentReading(buttons, switches, axes);
                bool Held(int i) => i < buttons.Length && buttons[i];

                var sony = c.HardwareVendorId == 0x054C;
                // Same order as RawPads. Sony: Square, Cross, Circle, Triangle, L1, R1, L2, R2, Share.
                if (Held(sony ? 1 : 0)) state.Buttons |= A;
                if (Held(sony ? 2 : 1)) state.Buttons |= B;
                if (Held(sony ? 0 : 2)) state.Buttons |= X;
                if (Held(3)) state.Buttons |= Y;
                if (Held(4)) state.Buttons |= LB;
                if (Held(5)) state.Buttons |= RB;
                if (Held(8)) state.Buttons |= View;
                state.Slow |= Held(6);
                state.Fast |= Held(7);

                if (switches.Length > 0)
                {
                    var s = switches[0];
                    if (s is GameControllerSwitchPosition.Up or GameControllerSwitchPosition.UpLeft or GameControllerSwitchPosition.UpRight) state.Buttons |= Up;
                    if (s is GameControllerSwitchPosition.Down or GameControllerSwitchPosition.DownLeft or GameControllerSwitchPosition.DownRight) state.Buttons |= Down;
                    if (s is GameControllerSwitchPosition.Left or GameControllerSwitchPosition.UpLeft or GameControllerSwitchPosition.DownLeft) state.Buttons |= Left;
                    if (s is GameControllerSwitchPosition.Right or GameControllerSwitchPosition.UpRight or GameControllerSwitchPosition.DownRight) state.Buttons |= Right;
                }
                if (axes.Length > 1)
                {
                    state.LeftX = Larger(state.LeftX, axes[0] * 2 - 1);
                    state.LeftY = Larger(state.LeftY, 1 - axes[1] * 2);
                }
            }
        }
        catch { }
    }

    // ----- Windows -----

    private static void Mouse(uint flags, int data = 0, int x = 0, int y = 0)
    {
        var input = new Input { Type = 0, Data = new InputData { Mouse = new MouseInput { X = x, Y = y, Flags = flags, MouseData = data } } };
        SendInput(1, [input], Marshal.SizeOf<Input>());
    }

    private static void Tap(ushort key, bool extended)
    {
        var flags = extended ? 1u : 0u;
        var down = new Input { Type = 1, Data = new InputData { Keyboard = new KeyboardInput { Key = key, Flags = flags } } };
        var up = new Input { Type = 1, Data = new InputData { Keyboard = new KeyboardInput { Key = key, Flags = flags | 2 } } };
        SendInput(2, [down, up], Marshal.SizeOf<Input>());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Gamepad
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XState
    {
        public uint Packet;
        public Gamepad Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y, MouseData;
        public uint Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Key, Scan;
        public uint Flags, Time;
        public nint Extra;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")] private static extern int GetClassName(nint window, [Out] char[] name, int length);
    [DllImport("kernel32.dll", EntryPoint = "CreateWaitableTimerExW")] private static extern nint CreateWaitableTimerEx(nint attributes, nint name, uint flags, uint access);
    [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(nint timer, in long due, int period, nint routine, nint argument, bool resume);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(nint handle, uint milliseconds);
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out XState state);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint window, int index, int value);
}
