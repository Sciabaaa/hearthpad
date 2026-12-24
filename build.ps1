# Builds Hearthpad as ONE stand-alone .exe (no installer) and starts it.
# Run it as often as you like: it closes the old copy, cleans, builds again and replaces the .exe.
#   powershell -ExecutionPolicy Bypass -File C:\Dev\ConsoleUI\build.ps1
# Options: -Out <folder>   where the .exe goes (default C:\Dev\ConsoleUI-Test)
#          -Small          small .exe that needs the .NET 10 Desktop Runtime (default: includes .NET, about 140 MB)
#          -NoStart        build only
#          -Setup          also build Hearthpad-Setup.exe (needs Inno Setup: winget install JRSoftware.InnoSetup)
param(
    [string]$Out = 'C:\Dev\ConsoleUI-Test',
    [switch]$Small,
    [switch]$NoStart,
    [switch]$Setup
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

Write-Host 'Closing Hearthpad if it is open...'
Get-Process Hearthpad, ConsoleUI -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 400

# Console mode hides the taskbar: bring the desktop back while building, and switch it on again at the end.
$old = Join-Path $Out 'Hearthpad.exe'
$mode = "$env:LOCALAPPDATA\Hearthpad\console-mode.json"
$wasConsole = (Test-Path $mode) -and (Test-Path $old)
$wasInstant = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows NT\CurrentVersion\Winlogon' -ErrorAction SilentlyContinue).Shell -like '*HearthpadStart.exe*'
if ($wasConsole) {
    Start-Process $old -ArgumentList '--restore-desktop' -Wait
    Write-Host 'Console mode is off while building (if the build fails, turn it on again in Settings).'
}

Remove-Item "$root\src\*\bin", "$root\src\*\obj" -Recurse -Force -ErrorAction SilentlyContinue

$self = if ($Small) { 'false' } else { 'true' }
Write-Host "Building (self-contained: $self)..."
dotnet publish "$root\src\ConsoleUI.App" -c Release -r win-x64 --self-contained $self -o $Out `
    -p:PublishReadyToRun=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'The build failed: send me the red lines above.' }

Remove-Item (Join-Path $Out 'ConsoleUI.exe') -Force -ErrorAction SilentlyContinue   # the exe of the old working name
$exe = Join-Path $Out 'Hearthpad.exe'

# The small starter used by "Instant start": built with the compiler that is part of Windows.
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ "/out:$(Join-Path $Out 'HearthpadStart.exe')" "/win32icon:$root\src\ConsoleUI.App\app.ico" `
    /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "$root\src\Starter\*.cs"
if ($LASTEXITCODE -ne 0) { throw 'HearthpadStart.exe could not be built: send me the red lines above.' }
Write-Host "Done: $exe ($([math]::Round((Get-Item $exe).Length / 1MB)) MB)"
if ($wasConsole) {
    $on = @('--console-on')
    if ($wasInstant) { $on += '--instant' }
    Start-Process $exe -ArgumentList $on -Wait
    Write-Host 'Console mode is on again.'
}
if ($Setup) {
    # winget may install Inno Setup for the current user only, so look in all the usual places.
    $iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -First 1).Source }
    if (-not $iscc) {
        $iscc = @("$env:LOCALAPPDATA\Programs", $env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { $_ -and (Test-Path $_) } |
            ForEach-Object { Get-ChildItem $_ -Filter ISCC.exe -Recurse -Depth 2 -ErrorAction SilentlyContinue } | Select-Object -First 1 -ExpandProperty FullName
    }
    if (-not $iscc) { throw 'Inno Setup is not installed. Install it once with: winget install JRSoftware.InnoSetup' }
    $version = ([xml](Get-Content "$root\src\ConsoleUI.App\ConsoleUI.App.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    & $iscc "/DAppVersion=$version" "/DSourceExe=$exe" "/DSetupOut=$Out" "$root\installer\Hearthpad.iss"
    if ($LASTEXITCODE -ne 0) { throw 'The Setup could not be built: send me the red lines above.' }
    Write-Host "Setup: $(Join-Path $Out 'Hearthpad-Setup.exe')"
}
# Hearthpad needs administrator rights (updates, drivers, Ethernet). This window is already an administrator,
# so it starts without asking again; started any other way, Windows asks once.
if (-not $NoStart) { Start-Process $exe }
