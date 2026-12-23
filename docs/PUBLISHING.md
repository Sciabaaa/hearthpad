# Publishing Hearthpad on GitHub

1. Set the copyright name in `LICENSE` (now "The Hearthpad authors").
2. Take 3-5 screenshots (Home, Games, Apps, Settings) and save them in `docs/screenshots`
   as `home.png`, `games.png`, `apps.png`, `settings.png` (the README uses `home.png`).
3. Build the installer: `powershell -ExecutionPolicy Bypass -File build.ps1 -Setup -NoStart`
   -> `C:\Dev\ConsoleUI-Test\Hearthpad-Setup.exe`
4. Create the repository (from `C:\Dev\ConsoleUI`; needs `winget install GitHub.cli` and `gh auth login`):

       git init -b main
       git add .
       git commit -m "Hearthpad 0.16.3"
       gh repo create hearthpad --public --source . --push --description "A console-style layer on top of Windows 11 for PC gaming, made for controllers"
       gh repo edit --add-topic windows --add-topic gaming --add-topic controller --add-topic wpf --add-topic dotnet --add-topic game-launcher

5. Publish the release with the installer:

       gh release create v0.16.3 C:\Dev\ConsoleUI-Test\Hearthpad-Setup.exe --title "Hearthpad 0.16.3" --notes-file CHANGELOG.md

Before step 4, search github.com for "hearthpad" once more; if the name is taken, pick the
repository name freely (the app name is independent of it).

## Page look (one-time, on github.com)
- Settings > General > Social preview > Upload `docs/social-preview.png` (1280x640): this is the card shown when the link is shared.
- Add more screenshots (`games.png`, `apps.png`, `clean.png`) in `docs/screenshots` and list them in the README.

## New versions
Set the version in `src/ConsoleUI.App/ConsoleUI.App.csproj`, update README and CHANGELOG, then:

    powershell -ExecutionPolicy Bypass -File build.ps1 -Setup -NoStart
    git add . ; git commit -m "Hearthpad X.Y.Z" ; git push
    gh release create vX.Y.Z C:\Dev\ConsoleUI-Test\Hearthpad-Setup.exe --title "Hearthpad X.Y.Z"
