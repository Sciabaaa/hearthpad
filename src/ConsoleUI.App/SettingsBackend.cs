using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ConsoleUI.Shell;

internal sealed record DisplayMode(int Width, int Height, int Hz, int Bits)
{
    public string Label => $"{Width} × {Height}, {Hz} Hz";
}

internal sealed record PowerPlan(string Guid, string Name, bool Active);

/// <summary>Resolution and refresh rate of the main screen (Windows "ChangeDisplaySettings").</summary>
internal static class DisplayControl
{
    private const uint DmBitsPerPel = 0x40000, DmPelsWidth = 0x80000, DmPelsHeight = 0x100000, DmDisplayFrequency = 0x400000;
    private const uint CdsUpdateRegistry = 1, CdsTest = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra;
        public uint dmFields;
        public int dmPositionX, dmPositionY;
        public uint dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public uint dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNumber, ref DevMode mode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettings(ref DevMode mode, uint flags);

    private static DevMode Blank() => new() { dmSize = (ushort)Marshal.SizeOf<DevMode>() };

    public static DisplayMode? Current()
    {
        try
        {
            var dm = Blank();
            if (!EnumDisplaySettings(null, -1, ref dm)) return null;
            return new DisplayMode((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency, (int)dm.dmBitsPerPel);
        }
        catch { return null; }
    }

    /// <summary>The modes of the main screen with the same color depth, from 1280 wide and 50 Hz up, best first.</summary>
    public static List<DisplayMode> Modes()
    {
        var result = new List<DisplayMode>();
        try
        {
            var current = Current();
            if (current is null) return result;
            var seen = new HashSet<(int, int, int)>();
            for (var i = 0; i < 5000; i++)
            {
                var dm = Blank();
                if (!EnumDisplaySettings(null, i, ref dm)) break;
                if (dm.dmBitsPerPel != current.Bits || dm.dmPelsWidth < 1280 || dm.dmDisplayFrequency < 50) continue;
                if (seen.Add(((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency)))
                    result.Add(new DisplayMode((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency, current.Bits));
            }
            if (seen.Add((current.Width, current.Height, current.Hz))) result.Add(current);
        }
        catch { }
        return result.OrderByDescending(m => m.Width).ThenByDescending(m => m.Height).ThenByDescending(m => m.Hz).ToList();
    }

    /// <summary>Tests the mode, then sets it and remembers it.</summary>
    public static (bool Ok, string Message) Apply(DisplayMode mode)
    {
        try
        {
            var dm = Blank();
            if (!EnumDisplaySettings(null, -1, ref dm)) return (false, "The current display mode could not be read.");
            dm.dmPelsWidth = (uint)mode.Width;
            dm.dmPelsHeight = (uint)mode.Height;
            dm.dmDisplayFrequency = (uint)mode.Hz;
            dm.dmFields |= DmPelsWidth | DmPelsHeight | DmDisplayFrequency | DmBitsPerPel;
            var test = ChangeDisplaySettings(ref dm, CdsTest);
            if (test != 0) return (false, $"Windows does not accept this mode (code {test}).");
            var done = ChangeDisplaySettings(ref dm, CdsUpdateRegistry);
            return done == 0 ? (true, "") : (false, $"Windows could not set this mode (code {done}).");
        }
        catch (Exception e) { return (false, e.Message); }
    }
}

/// <summary>Windows power plans, through "powercfg".</summary>
internal static class PowerPlans
{
    private static (int Code, string Text) Run(string arguments)
    {
        var info = new ProcessStartInfo("powercfg.exe", arguments)
        {
            CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        try
        {
            // powercfg writes in the console code page of the PC (names can have accents).
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            info.StandardOutputEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch { }
        using var process = Process.Start(info);
        if (process is null) return (-1, "powercfg could not start.");
        var text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(15000);
        return (process.HasExited ? process.ExitCode : -1, text);
    }

    public static List<PowerPlan> Read()
    {
        var plans = new List<PowerPlan>();
        try
        {
            var (_, text) = Run("/list");
            foreach (Match m in Regex.Matches(text, @"([0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12})\s+\((.+?)\)(\s*\*)?"))
                plans.Add(new PowerPlan(m.Groups[1].Value, m.Groups[2].Value.Trim(), m.Groups[3].Success));
        }
        catch { }
        return plans;
    }

    public static (bool Ok, string Message) Activate(string guid)
    {
        // Only a real GUID goes to the command line.
        if (!Guid.TryParse(guid, out var parsed)) return (false, "This power plan is not valid.");
        var (code, text) = Run($"/setactive {parsed}");
        return code == 0 ? (true, "") : (false, text.Trim());
    }
}
