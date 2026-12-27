namespace ConsoleUI.Core;

public sealed record Game(string Name, string Store, string LaunchUri, string? CoverPath, string? WorkingDirectory = null, string? HeroPath = null, string? IconPath = null);

/// <summary>Result of a library scan: the games found plus readable problems.</summary>
public sealed record ScanResult(IReadOnlyList<Game> Games, IReadOnlyList<string> Problems);

/// <summary>One entry of the Windows Start menu (shell:AppsFolder).</summary>
public sealed record StartApp(string Id, string Name);

/// <summary>A program listed in Windows "Installed apps".</summary>
public sealed record Installed(string Name, string Publisher);
