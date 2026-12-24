using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ConsoleUI.Shell;

/// <summary>Volume of the default speakers (Windows Core Audio) and sleep / restart / shut down.</summary>
internal sealed record AudioDevice(string Id, string Name, bool IsDefault);

internal static class SystemControl
{
    // ---------- Volume ----------

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid id, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object endpoint);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Id; public uint Pid; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant { public ushort Vt, R1, R2, R3; public IntPtr Data1, Data2; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    // Undocumented but used by every audio switcher: only SetDefaultEndpoint is called, the others keep the order.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int Unused1();
        [PreserveSig] int Unused2();
        [PreserveSig] int Unused3();
        [PreserveSig] int Unused4();
        [PreserveSig] int Unused5();
        [PreserveSig] int Unused6();
        [PreserveSig] int Unused7();
        [PreserveSig] int Unused8();
        [PreserveSig] int Unused9();
        [PreserveSig] int Unused10();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalAs(UnmanagedType.Bool)] bool visible);
    }

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant value);

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid context);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid context);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid context);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid context);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid context);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    private static IAudioEndpointVolume? Endpoint()
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            if (type == null || Activator.CreateInstance(type) is not IMMDeviceEnumerator enumerator) return null;
            // 0 = render (speakers), 1 = multimedia
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0) return null;
            var id = typeof(IAudioEndpointVolume).GUID;
            if (device.Activate(ref id, 23, IntPtr.Zero, out var endpoint) != 0) return null;
            return endpoint as IAudioEndpointVolume;
        }
        catch { return null; }
    }

    /// <summary>Volume 0-100 and whether it is muted; null if there is no audio output.</summary>
    public static (int Percent, bool Muted)? GetVolume()
    {
        var ep = Endpoint();
        if (ep == null) return null;
        try
        {
            if (ep.GetMasterVolumeLevelScalar(out var level) != 0) return null;
            ep.GetMute(out var muted);
            return ((int)Math.Round(level * 100), muted);
        }
        catch { return null; }
    }

    /// <summary>Changes the volume by a number of points (negative = lower) and returns the new state.</summary>
    public static (int Percent, bool Muted)? ChangeVolume(int delta)
    {
        var ep = Endpoint();
        if (ep == null) return null;
        try
        {
            var none = Guid.Empty;
            if (ep.GetMasterVolumeLevelScalar(out var level) != 0) return null;
            var percent = Math.Clamp((int)Math.Round(level * 100) + delta, 0, 100);
            ep.SetMasterVolumeLevelScalar(percent / 100f, ref none);
            if (delta > 0) ep.SetMute(false, ref none); // turning it up wakes a muted sound
            ep.GetMute(out var muted);
            return (percent, muted);
        }
        catch { return null; }
    }

    public static (int Percent, bool Muted)? ToggleMute()
    {
        var ep = Endpoint();
        if (ep == null) return null;
        try
        {
            var none = Guid.Empty;
            ep.GetMute(out var muted);
            ep.SetMute(!muted, ref none);
            ep.GetMasterVolumeLevelScalar(out var level);
            return ((int)Math.Round(level * 100), !muted);
        }
        catch { return null; }
    }

    // ---------- Audio outputs ----------

    private static string? FriendlyName(IMMDevice device)
    {
        try
        {
            if (device.OpenPropertyStore(0, out var store) != 0) return null;
            var key = new PropertyKey { Id = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Pid = 14 };
            if (store.GetValue(ref key, out var value) != 0) return null;
            try { return value.Vt == 31 ? Marshal.PtrToStringUni(value.Data1) : null; }
            finally { PropVariantClear(ref value); }
        }
        catch { return null; }
    }

    /// <summary>The active audio outputs (speakers, headphones, TV...).</summary>
    public static List<AudioDevice> AudioOutputs()
    {
        var list = new List<AudioDevice>();
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            if (type == null || Activator.CreateInstance(type) is not IMMDeviceEnumerator enumerator) return list;
            string? defaultId = null;
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out var current) == 0) current.GetId(out defaultId);
            if (enumerator.EnumAudioEndpoints(0, 1, out var collection) != 0) return list; // 1 = active only
            collection.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) != 0) continue;
                if (device.GetId(out var id) != 0) continue;
                list.Add(new AudioDevice(id, FriendlyName(device) ?? "Audio output", id == defaultId));
            }
        }
        catch { }
        return list;
    }

    /// <summary>Makes an output the default one for games, media and calls.</summary>
    public static bool SetDefaultOutput(string id)
    {
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"));
            if (type == null || Activator.CreateInstance(type) is not IPolicyConfig config) return false;
            var ok = true;
            for (var role = 0; role < 3; role++) ok &= config.SetDefaultEndpoint(id, role) == 0;
            return ok;
        }
        catch { return false; }
    }

    // ---------- Start with Windows ----------

    private const string TaskName = "Hearthpad";

    private static (int Code, string Text) Schtasks(params string[] arguments)
    {
        var info = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var a in arguments) info.ArgumentList.Add(a);
        using var process = Process.Start(info);
        if (process is null) return (-1, "schtasks could not start.");
        var text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit(15000);
        return (process.HasExited ? process.ExitCode : -1, text.Trim());
    }

    public static bool StartupEnabled() => Schtasks("/query", "/tn", TaskName).Code == 0;

    /// <summary>A scheduled task that starts Hearthpad when this person signs in, with full rights (so Windows does not ask each time).</summary>
    public static (bool Ok, string Message) SetStartup(bool on)
    {
        var path = Environment.ProcessPath;
        if (on && string.IsNullOrEmpty(path)) return (false, "The program path is not known.");
        var result = on ? CreateTask(path!) : Schtasks("/delete", "/tn", TaskName, "/f");
        return result.Code == 0 ? (true, "") : (false, result.Text);
    }

    /// <summary>
    /// From a definition file, because the plain command starts late, at low priority, and Windows closes the
    /// program after three days.
    /// </summary>
    private static (int Code, string Text) CreateTask(string path)
    {
        var user = System.Security.SecurityElement.Escape(System.Security.Principal.WindowsIdentity.GetCurrent().Name);
        var xml = $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <Triggers><LogonTrigger><UserId>{user}</UserId></LogonTrigger></Triggers>
              <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>4</Priority>
              </Settings>
              <Actions Context="Author"><Exec><Command>{System.Security.SecurityElement.Escape(path)}</Command></Exec></Actions>
            </Task>
            """;
        var file = System.IO.Path.GetTempFileName();
        try
        {
            System.IO.File.WriteAllText(file, xml, System.Text.Encoding.Unicode);
            return Schtasks("/create", "/tn", TaskName, "/xml", file, "/f");
        }
        finally { System.IO.File.Delete(file); }
    }

    // ---------- Power ----------

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate,
        [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool wakeupEventsDisabled);

    /// <summary>Sleep (not hibernate).</summary>
    public static void Sleep() => SetSuspendState(false, false, false);

    /// <summary>Restart or shut down at once: with a delay Windows shows its "about to be signed out" message.</summary>
    public static void Power(bool restart)
    {
        Process.Start(new ProcessStartInfo("shutdown.exe", restart ? "/r /f /t 0" : "/s /f /t 0")
        {
            CreateNoWindow = true,
            UseShellExecute = false
        });
    }
}
