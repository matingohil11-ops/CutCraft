# CutCraft installer

`CutCraft.iss` is an [Inno Setup](https://jrsoftware.org/isinfo.php) script. CI builds it
in `.github/workflows/installer.yml` and attaches `CutCraft-<version>-Setup.exe` to every release.

## Why a per-user install

CutCraft replaces its own exe when it auto-updates (`UpdateManager.ApplyUpdate`). That only
works if the install folder is writable without an admin prompt, so the installer puts it in
`%LOCALAPPDATA%\Programs\CutCraft` instead of `Program Files`.

Settings live in `%APPDATA%\CutCraft`, logs and the pre-update backup in `%LOCALAPPDATA%\CutCraft`.
Uninstalling leaves both alone.

## Building it by hand

```powershell
choco install innosetup -y
$exe = (Resolve-Path .\publish\win-x64\CutCraft.exe).Path
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" /DAppVersion=1.2.1 /DSourceExe=$exe .\installer\CutCraft.iss
```

The setup file lands in `installer\dist\`.

## Silent install

```
CutCraft-1.2.1-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```

Useful for scripted installs and for testing.
