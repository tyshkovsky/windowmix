# Install WindowMix

For the **0.2.25 source preview**, follow the [build instructions](../README.md#build-from-source). The steps below apply only to the [older 0.1.0 Windows beta](https://github.com/tyshkovsky/windowmix/releases/tag/v0.1.0).

## Portable Windows app

1. Download the Windows x64 ZIP and matching `.sha256` file from the project's release.
2. Extract **all** files into a folder you want to keep. Do not run the app from inside the ZIP.
3. If missing, install Microsoft's [.NET 10 Desktop Runtime, Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and [WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/). Choose Desktop Runtime, not just the base .NET Runtime or SDK.
4. Open **WindowMix.exe**, review the bundled third-party terms and choose whether to accept them.
5. Press **Test tone** in both decks to try mixing without a music account.

The recommended beta system is Windows 11 x64. No administrator account is required for portable WindowMix itself; Microsoft installers may ask for elevation. The app writes settings and browser profiles under `%LOCALAPPDATA%\WindowMix`, so “portable” describes the executable folder, not fully portable personal data.

## Optional Start menu setup

The ZIP includes `Install-WindowMix.ps1` for per-user setup. Run it with PowerShell from the extracted folder if your policy allows scripts. It checks .NET Desktop Runtime 10 and WebView2 and offers missing Microsoft packages through `winget`. Review the Windows SDK agreement and choose **Agree and continue** before setup copies the app to `%LOCALAPPDATA%\Programs\WindowMix\0.1.0` and creates a Start menu shortcut. Use `-CheckOnly` to inspect prerequisites. Where scripts are restricted, use the portable instructions.

The installer path still needs a clean-PC test before public release. Offline users should obtain the two official runtime installers on a connected computer and transfer them with the ZIP. A browser named Edge is not proof that the WebView2 Runtime is installed.

## Verify a download

In PowerShell, run `Get-FileHash .\WindowMix-0.1.0-win-x64.zip -Algorithm SHA256` and compare every character with the matching `.sha256` file. An unsigned build may show SmartScreen's “Windows protected your PC.” Only proceed if you trust the source and have verified the file; do not disable Defender or SmartScreen globally.

## Updates and removal

Close WindowMix before extracting a new version into a new folder. Keep the old folder until the new version works. To remove the app, delete its extracted/installed version folder and any shortcut. Your settings and signed-in browser profiles remain under `%LOCALAPPDATA%\WindowMix`; deleting that folder removes them, so back up anything you want first.

## Chrome / Edge extension

Extract `WindowMix-Tab-Crossfader-0.1.1.zip`. Open `chrome://extensions` or `edge://extensions`, enable Developer mode, select **Load unpacked**, and choose the folder containing `manifest.json`. Keep that folder. No desktop app or Microsoft runtime is required. See the [extension guide](../extension/README.md) and [privacy policy](../extension/PRIVACY.md).
