using System.Runtime.InteropServices;
using ConsoleUI.Core;

namespace ConsoleUI.Shell;

/// <summary>Reads Xbox-compatible (XInput) controllers.</summary>
internal sealed class XInput
{
    private const short StickThreshold = 16000;
    private readonly bool[] _connected = new bool[4];
    private readonly RawPads _raw = new();

    public RawPads Raw => _raw;
    private long _nextSearch;

    [StructLayout(LayoutKind.Sequential)]
    private struct Gamepad
    {
        public ushort Buttons;
        public byte LeftTrigger, RightTrigger;
        public short LeftX, LeftY, RightX, RightY;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct State
    {
        public uint Packet;
        public Gamepad Gamepad;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BatteryInformation
    {
        public byte Type;
        public byte Level;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetState(uint index, out State state);

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetBatteryInformation(uint index, byte deviceType, out BatteryInformation battery);

    /// <summary>
    /// For the top bar: is a controller connected, and its battery as "wired", "Empty", "Low", "Medium" or "Full"
    /// ("" if unknown). Windows only reports four levels, never a percentage.
    /// </summary>
    public (bool Connected, string Battery) Status()
    {
        for (uint i = 0; i < 4; i++)
        {
            if (!_connected[i]) continue;
            if (XInputGetBatteryInformation(i, 0, out var battery) != 0) return (true, "");
            if (battery.Type == 1) return (true, "wired");
            if (battery.Type is 2 or 3)
                return (true, battery.Level switch { 0 => "Empty", 1 => "Low", 2 => "Medium", 3 => "Full", _ => "" });
            return (true, "");
        }
        return (_raw.Any(), "");
    }

    public PadButton Held(long nowMs)
    {
        // Asking empty slots is slow, so look for new controllers only every two seconds.
        var search = nowMs >= _nextSearch;
        if (search) _nextSearch = nowMs + 2000;

        var held = PadButton.None;
        for (uint i = 0; i < 4; i++)
        {
            if (!_connected[i] && !search) continue;
            _connected[i] = XInputGetState(i, out var state) == 0;
            if (_connected[i]) held |= Map(state.Gamepad);
        }
        return held | _raw.Held();
    }

    private static PadButton Map(Gamepad pad)
    {
        var b = pad.Buttons;
        var result = PadButton.None;
        if ((b & 0x0001) != 0 || pad.LeftY > StickThreshold) result |= PadButton.Up;
        if ((b & 0x0002) != 0 || pad.LeftY < -StickThreshold) result |= PadButton.Down;
        if ((b & 0x0004) != 0 || pad.LeftX < -StickThreshold) result |= PadButton.Left;
        if ((b & 0x0008) != 0 || pad.LeftX > StickThreshold) result |= PadButton.Right;
        if ((b & 0x1000) != 0) result |= PadButton.Accept;
        if ((b & 0x2000) != 0) result |= PadButton.Back;
        if ((b & 0x8000) != 0) result |= PadButton.Refresh;
        if ((b & 0x0010) != 0) result |= PadButton.Menu;
        if ((b & 0x4000) != 0) result |= PadButton.Options;
        if ((b & 0x0100) != 0) result |= PadButton.PreviousTab;
        if ((b & 0x0200) != 0) result |= PadButton.NextTab;
        if (pad.LeftTrigger > 100) result |= PadButton.PreviousCategory;
        if (pad.RightTrigger > 100) result |= PadButton.NextCategory;
        return result;
    }
}
