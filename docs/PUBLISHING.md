# Publishing a new version

Set the version in `src/ConsoleUI.App/ConsoleUI.App.csproj`, update README and CHANGELOG, then from `C:\Dev\ConsoleUI`:

    powershell -ExecutionPolicy Bypass -File build.ps1 -Setup -NoStart
    git add . ; git commit -m "Hearthpad X.Y.Z" ; git push
    gh release create vX.Y.Z C:\Dev\ConsoleUI-Test\Hearthpad-Setup.exe --title "Hearthpad X.Y.Z"

## Page look (on github.com)
- Settings > General > Social preview > upload `docs/social-preview.png` (1280x640).
- `docs/banner.png` is the README header; screenshots are in `docs/screenshots`.
