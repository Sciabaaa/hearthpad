using ConsoleUI.Core;
using Windows.Gaming.Input;

namespace ConsoleUI.Shell;

/// <summary>
/// Controllers that XInput cannot see (PlayStation, Switch Pro, generic): read as raw game controllers.
/// Xbox pads (Microsoft vendor id) are left to XInput so nothing is read twice.
/// </summary>
internal sealed class RawPads
{
    private const ushort Microsoft = 0x045E, Sony = 0x054C;
    private readonly Dictionary<RawGameController, (bool[] Buttons, GameControllerSwitchPosition[] Switches, double[] Axes)> _buffers = [];

    public PadButton Held()
    {
        var result = PadButton.None;
        try
        {
            foreach (var c in RawGameController.RawGameControllers)
            {
                if (c.HardwareVendorId == Microsoft) continue;
                if (!_buffers.TryGetValue(c, out var buffer))
                {
                    buffer = (new bool[c.ButtonCount], new GameControllerSwitchPosition[c.SwitchCount], new double[c.AxisCount]);
                    _buffers[c] = buffer;
                }
                c.GetCurrentReading(buffer.Buttons, buffer.Switches, buffer.Axes);
                result |= Map(c.HardwareVendorId, buffer.Buttons, buffer.Switches, buffer.Axes);
            }
        }
        catch { }
        return result;
    }

    public bool Any()
    {
        try { return RawGameController.RawGameControllers.Any(c => c.HardwareVendorId != Microsoft); }
        catch { return false; }
    }

    public List<(string Name, string Detail)> Describe()
    {
        var list = new List<(string, string)>();
        try
        {
            foreach (var c in RawGameController.RawGameControllers)
            {
                var kind = c.HardwareVendorId == Microsoft ? "handled as an Xbox controller"
                    : c.HardwareVendorId == Sony ? "PlayStation layout"
                    : "generic layout (not tested)";
                list.Add((string.IsNullOrWhiteSpace(c.DisplayName) ? "Game controller" : c.DisplayName,
                    $"{c.HardwareVendorId:X4}:{c.HardwareProductId:X4} · {c.ButtonCount} buttons · {kind}"));
            }
        }
        catch { }
        return list;
    }

    private static PadButton Map(ushort vendor, bool[] b, GameControllerSwitchPosition[] s, double[] a)
    {
        bool Down(int i) => i < b.Length && b[i];
        var sony = vendor == Sony;
        // Sony (Windows order): Square, Cross, Circle, Triangle, L1, R1, L2, R2. Others: A, B, X, Y, LB, RB, LT, RT.
        int accept = sony ? 1 : 0, back = sony ? 2 : 1, options = sony ? 0 : 2;
        var r = PadButton.None;
        if (Down(accept)) r |= PadButton.Accept;
        if (Down(back)) r |= PadButton.Back;
        if (Down(options)) r |= PadButton.Options;
        if (Down(3)) r |= PadButton.Refresh;
        if (Down(4)) r |= PadButton.PreviousTab;
        if (Down(5)) r |= PadButton.NextTab;
        if (Down(6)) r |= PadButton.PreviousCategory;
        if (Down(7)) r |= PadButton.NextCategory;
        if (s.Length > 0)
        {
            switch (s[0])
            {
                case GameControllerSwitchPosition.Up: r |= PadButton.Up; break;
                case GameControllerSwitchPosition.UpRight: r |= PadButton.Up | PadButton.Right; break;
                case GameControllerSwitchPosition.Right: r |= PadButton.Right; break;
                case GameControllerSwitchPosition.DownRight: r |= PadButton.Down | PadButton.Right; break;
                case GameControllerSwitchPosition.Down: r |= PadButton.Down; break;
                case GameControllerSwitchPosition.DownLeft: r |= PadButton.Down | PadButton.Left; break;
                case GameControllerSwitchPosition.Left: r |= PadButton.Left; break;
                case GameControllerSwitchPosition.UpLeft: r |= PadButton.Up | PadButton.Left; break;
            }
        }
        if (a.Length > 1)
        {
            if (a[0] < 0.3) r |= PadButton.Left; else if (a[0] > 0.7) r |= PadButton.Right;
            if (a[1] < 0.3) r |= PadButton.Up; else if (a[1] > 0.7) r |= PadButton.Down;
        }
        return r;
    }
}
