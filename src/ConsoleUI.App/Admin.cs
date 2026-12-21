using System.Security.Principal;

namespace ConsoleUI.Shell;

/// <summary>Whether Hearthpad runs with administrator rights (it asks for them when it starts).</summary>
internal static class Admin
{
    public static bool IsElevated { get; } = Check();

    private static bool Check()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
