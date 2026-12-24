using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace ConsoleUI.Shell;

/// <summary>
/// Signs in without asking for the password, at start and after sleep. The password is checked first and kept
/// where Windows keeps its own secrets (LSA), not as plain text in the registry. It never leaves the PC.
/// </summary>
internal static class AutoLogon
{
    private sealed class Saved
    {
        public int? WakeAc { get; set; }
        public int? WakeDc { get; set; }
        public int? PasswordLess { get; set; }
    }

    private const string Winlogon = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon";
    private const string Wake = @"SOFTWARE\Policies\Microsoft\Power\PowerSettings\0e796bdb-100d-47d6-a2d5-f7d2daa51f51";
    private const string PasswordLessKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\PasswordLess\Device";
    private static readonly string SavedFile = Path.Combine(Log.Folder, "auto-sign-in.json");

    public static bool Enabled
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(Winlogon);
            return key?.GetValue("AutoAdminLogon") as string == "1";
        }
    }

    public static (bool Ok, string Message) Enable(string password)
    {
        var parts = WindowsIdentity.GetCurrent().Name.Split('\\', 2);
        var (domain, user) = parts.Length == 2 ? (parts[0], parts[1]) : (Environment.MachineName, parts[0]);

        // A Microsoft account signs in with its email address; a local account with its own name.
        var tries = new List<(string User, string Domain)>();
        using (var accounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\IdentityCRL\UserExtendedProperties"))
            foreach (var email in accounts?.GetSubKeyNames().Where(n => n.Contains('@')) ?? [])
                tries.Add((email, "MicrosoftAccount"));
        tries.Add((user, domain));

        foreach (var account in tries)
        {
            if (!LogonUser(account.User, account.Domain, password, 2, 0, out var token)) continue;
            CloseHandle(token);
            if (!StoreSecret(password)) return (false, "Windows did not accept the password store.");
            Remember();
            using (var key = Registry.LocalMachine.CreateSubKey(Winlogon))
            {
                key.SetValue("DefaultUserName", account.User);
                key.SetValue("DefaultDomainName", account.Domain);
                key.DeleteValue("DefaultPassword", false);
                key.DeleteValue("AutoLogonCount", false);
                key.SetValue("AutoAdminLogon", "1");
            }
            Write(Wake, "ACSettingIndex", 0);
            Write(Wake, "DCSettingIndex", 0);
            Write(PasswordLessKey, "DevicePasswordLessBuildVersion", 0);
            return (true, "");
        }
        return (false, "Wrong password. Use the password of your Windows or Microsoft account, not the PIN.");
    }

    public static (bool Ok, string Message) Disable()
    {
        using (var key = Registry.LocalMachine.CreateSubKey(Winlogon))
        {
            key.SetValue("AutoAdminLogon", "0");
            key.DeleteValue("DefaultPassword", false);
        }
        StoreSecret(null);
        if (File.Exists(SavedFile))
        {
            var old = JsonSerializer.Deserialize<Saved>(File.ReadAllText(SavedFile)) ?? new Saved();
            Write(Wake, "ACSettingIndex", old.WakeAc);
            Write(Wake, "DCSettingIndex", old.WakeDc);
            Write(PasswordLessKey, "DevicePasswordLessBuildVersion", old.PasswordLess);
            File.Delete(SavedFile);
        }
        return (true, "");
    }

    /// <summary>For the uninstaller: undo only what Hearthpad switched on.</summary>
    public static void Undo()
    {
        if (File.Exists(SavedFile)) Disable();
    }

    private static void Remember()
    {
        if (File.Exists(SavedFile)) return;
        Directory.CreateDirectory(Log.Folder);
        File.WriteAllText(SavedFile, JsonSerializer.Serialize(new Saved
        {
            WakeAc = Read(Wake, "ACSettingIndex"),
            WakeDc = Read(Wake, "DCSettingIndex"),
            PasswordLess = Read(PasswordLessKey, "DevicePasswordLessBuildVersion")
        }));
    }

    private static int? Read(string path, string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(path);
        return key?.GetValue(name) as int?;
    }

    private static void Write(string path, string name, int? value)
    {
        using var key = Registry.LocalMachine.CreateSubKey(path);
        if (value is { } number) key.SetValue(name, number, RegistryValueKind.DWord);
        else key.DeleteValue(name, false);
    }

    // ---------- LSA secret ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaString
    {
        public ushort Length, MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LsaAttributes
    {
        public int Length;
        public IntPtr Root, Name;
        public int Attributes;
        public IntPtr Security, Quality;
    }

    private static LsaString Text(string value) => new()
    {
        Buffer = Marshal.StringToHGlobalUni(value),
        Length = (ushort)(value.Length * 2),
        MaximumLength = (ushort)(value.Length * 2 + 2)
    };

    /// <summary>Saves the password under the name Winlogon reads; null removes it.</summary>
    private static bool StoreSecret(string? password)
    {
        var attributes = new LsaAttributes { Length = Marshal.SizeOf<LsaAttributes>() };
        if (LsaOpenPolicy(IntPtr.Zero, ref attributes, 0x20, out var policy) != 0) return false;
        var name = Text("DefaultPassword");
        var data = password is null ? default : Text(password);
        var pointer = IntPtr.Zero;
        try
        {
            if (password is null) return LsaStorePrivateData(policy, ref name, IntPtr.Zero) == 0;
            pointer = Marshal.AllocHGlobal(Marshal.SizeOf<LsaString>());
            Marshal.StructureToPtr(data, pointer, false);
            return LsaStorePrivateData(policy, ref name, pointer) == 0;
        }
        finally
        {
            if (pointer != IntPtr.Zero) Marshal.FreeHGlobal(pointer);
            if (data.Buffer != IntPtr.Zero) Marshal.ZeroFreeGlobalAllocUnicode(data.Buffer);
            Marshal.FreeHGlobal(name.Buffer);
            LsaClose(policy);
        }
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool LogonUser(string user, string domain, string password, int type, int provider, out IntPtr token);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll")] private static extern int LsaOpenPolicy(IntPtr system, ref LsaAttributes attributes, int access, out IntPtr policy);
    [DllImport("advapi32.dll")] private static extern int LsaStorePrivateData(IntPtr policy, ref LsaString key, IntPtr data);
    [DllImport("advapi32.dll")] private static extern int LsaClose(IntPtr policy);
}
