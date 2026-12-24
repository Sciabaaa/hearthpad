# Publishes Hearthpad 0.18.0: updates the GitHub pages, builds the Setup, commits, pushes, creates the release.
# It only ADDS text to the existing files, and asks before anything leaves this PC.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$utf8 = New-Object System.Text.UTF8Encoding $false

function Read-Text($file) { [IO.File]::ReadAllText((Join-Path $PSScriptRoot $file)) }
function Save-Text($file, $text) { [IO.File]::WriteAllText((Join-Path $PSScriptRoot $file), $text, $utf8) }

# Inserts $block just before the line that starts with $anchor, unless $marker is already in the file.
function Add-Before($file, $anchor, $marker, [string[]]$block) {
    $text = Read-Text $file
    if ($text.Contains($marker)) { return }
    $nl = "`n"
    if ($text.Contains("`r`n")) { $nl = "`r`n" }
    $match = [regex]::Match($text, '(?m)^' + [regex]::Escape($anchor))
    if (-not $match.Success) { throw "$file has no line starting with '$anchor': send me this message." }
    Save-Text $file $text.Insert($match.Index, ($block -join $nl) + $nl)
}

Add-Before 'README.md' '- **Controller first**' '**Pad as a mouse**' @(
    '- **Pad as a mouse**: when another program is in front (desktop, browser, launchers) the controller moves',
    '  the pointer. It is off in full-screen programs and in the launchers that read the controller themselves.'
)

Add-Before 'README.md' '## Install' '## Pad as a mouse' @(
    '## Pad as a mouse',
    '| Controller | Does |',
    '|---|---|',
    '| Left stick | Move the pointer (LT slower, RT faster) |',
    '| Right stick, LB / RB | Scroll |',
    '| A / X | Left / right click |',
    '| B | Esc |',
    '| D-pad | Arrow keys |',
    '| Y | Windows on-screen keyboard |',
    '| Hold View | On / off for the program in front (remembered) |',
    '| View + D-pad up / down | Pointer speed, 5 levels |',
    '',
    'It is off by default in the Xbox app, Battle.net, Ubisoft Connect and the Minecraft Launcher.',
    'With PlayStation and other non-Xbox pads it is untested and may not work at all.',
    ''
)

Add-Before 'README.md' '- There is no in-game overlay' 'Rockstar Games Launcher: the pad pointer' @(
    '- Rockstar Games Launcher: the pad pointer is not smooth there (a real mouse is). Hold View to switch it off.',
    '- Steam''s own desktop controller layout can move the pointer twice: turn it off in Steam if that happens.'
)

# The two console-mode notes are written only if the script is really in this folder.
$console = Get-ChildItem $PSScriptRoot -Recurse -Filter console-hidden.ps1 | Select-Object -First 1
if ($console) {
    $path = $console.FullName.Substring($PSScriptRoot.Length + 1).Replace('\', '/')
    Add-Before 'README.md' '## Install' '## Console mode' @(
        '## Console mode (experimental)',
        "``$path`` hides the taskbar and the desktop while Hearthpad is open, so the PC starts like a console.",
        'It changes Windows settings and has only been tried in a virtual machine: use it at your own risk.',
        'Run it with `-Undo` to restore them.',
        ''
    )
}

if (-not (Read-Text 'CHANGELOG.md').Contains('## 0.17.0')) {
    Add-Before 'CHANGELOG.md' '## 0.' '## 0.17.0' @(
        '## 0.17.0',
        '- Console mode (experimental): games, apps and pages can be started when the Windows desktop is not there,',
        '  and "Go to Windows desktop" opens it.',
        ''
    )
}
Add-Before 'CHANGELOG.md' '## 0.' '## 0.18.0' @(
    '## 0.18.0',
    '- Pad as a mouse: the controller moves the pointer outside Hearthpad, with clicks, scrolling, arrow keys and',
    '  the on-screen keyboard. Hold View to switch it on or off per program; View + D-pad sets the speed.',
    '- Off by default in full-screen programs, the Xbox app, Battle.net, Ubisoft Connect and Minecraft Launcher.',
    ''
)

$guide = Read-Text 'docs\PUBLISHING.md'
if (-not $guide.Contains('## New versions')) {
    Save-Text 'docs\PUBLISHING.md' ($guide.TrimEnd() + "`n`n## New versions`n" +
        "Set the version in ``src/ConsoleUI.App/ConsoleUI.App.csproj``, update README and CHANGELOG, then:`n`n" +
        "    powershell -ExecutionPolicy Bypass -File build.ps1 -Setup -NoStart`n" +
        "    git add . ; git commit -m `"Hearthpad X.Y.Z`" ; git push`n" +
        "    gh release create vX.Y.Z C:\Dev\ConsoleUI-Test\Hearthpad-Setup.exe --title `"Hearthpad X.Y.Z`"`n")
}

$project = 'src\ConsoleUI.App\ConsoleUI.App.csproj'
Save-Text $project ([regex]::Replace((Read-Text $project), '<Version>[^<]*</Version>', '<Version>0.18.0</Version>'))

Write-Host 'Building the Setup...'
powershell -ExecutionPolicy Bypass -File "$PSScriptRoot\build.ps1" -Setup -NoStart
if ($LASTEXITCODE -ne 0) { throw 'Build failed: nothing has been published. Send me the red lines.' }

git add -A -- . ':(exclude)publish-018.ps1'
Write-Host "`nThese files are about to become PUBLIC:" -ForegroundColor Yellow
git status --short
$secrets = Get-ChildItem $PSScriptRoot -Recurse -Filter *.ps1 |
    Where-Object { $_.Name -ne 'publish-018.ps1' } | Select-String -Pattern 'password'
if ($secrets) {
    Write-Host "`nThese lines mention a password. Check that no real one is written there:" -ForegroundColor Red
    $secrets | ForEach-Object { Write-Host "$($_.Filename):$($_.LineNumber)  $($_.Line.Trim())" }
}
if ((Read-Host "`nType YES to publish") -ne 'YES') {
    git reset -q
    Write-Host 'Stopped. Nothing has been published.'
    return
}

git commit -m 'Hearthpad 0.18.0: pad as a mouse, console mode' -m "Co-Authored-By: Claude Sonnet 5.6 <noreply@anthropic.com>`nClaude-Session: https://claude.ai/code/session_01CZJ5N3iJahWZi9N9kKEvqV"
if ($LASTEXITCODE -ne 0) { throw 'Commit failed.' }
git push
if ($LASTEXITCODE -ne 0) { throw 'Push failed: the release has not been created. Send me the message above.' }
gh release create v0.18.0 'C:\Dev\ConsoleUI-Test\Hearthpad-Setup.exe' --title 'Hearthpad 0.18.0' --notes 'Pad as a mouse (see the README) and experimental console mode. Full list in CHANGELOG.md.'
if ($LASTEXITCODE -ne 0) { throw 'The code is online but the release failed. Send me the message above.' }
Write-Host 'Published: https://github.com/Sciabaaa/hearthpad' -ForegroundColor Green
