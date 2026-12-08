# WindowMix 0.1.0 · Windows x64 beta

WindowMix is a free two-deck Windows mixer with MIDI Learn, tempo tools, and shareable layouts. Donations are voluntary.

## Download and setup

1. Download `WindowMix-0.1.0-win-x64.zip` and its matching SHA-256 file. Verify the checksum and extract the complete ZIP.
2. Install Microsoft's [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and [WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) if needed.
3. Run **WindowMix.exe** for portable use, or use **Install-WindowMix.ps1** for per-user setup with a Start menu shortcut. Review the included distribution terms and Windows SDK agreement. Setup asks for agreement before copying the app, and portable use asks before opening the mixer.

The package is unsigned. Use the official GitHub download and verify its checksum. See `INSTALL.txt` in the ZIP for full instructions.

The approved ZIP was built from the reviewed working tree before it was committed for this release. Its .NET informational version retains the preparation commit ID `21f2c168`. The `v0.1.0` tag records the reviewed source and packaging changes.

## Licence and sharing

WindowMix’s original source is under MIT. This binary package contains the two Windows SDK runtime components listed in the [Microsoft redistribution list](https://learn.microsoft.com/en-us/legal/windows-sdk/redist#microsoftwindowssdknetref), along with their terms and notices. Review `DISTRIBUTION-TERMS.txt`, `licenses/Windows-SDK-LICENSE.rtf`, and `docs/REDISTRIBUTION-COMPLIANCE.md` in the ZIP.

Share this official release link if you want to pass WindowMix on. Anyone authorized to redistribute a package containing the Microsoft components must agree to the accompanying terms before redistribution and obtain the required agreements from their distributors and users. [Microsoft Windows SDK terms](https://learn.microsoft.com/en-us/legal/windows-sdk/license)
