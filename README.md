# WindowMix

WindowMix is a free, open-source two-deck mixer for Windows. Open a music website in each deck, blend them with a crossfader, and map the controls to a MIDI controller. The companion **Tab Crossfader** extension mixes two tabs independently in Chrome or Edge.

**0.1.0 public beta preparation** · Windows x64 desktop · Tab Crossfader 0.1.1 · MIT source

Desktop downloads are release candidates until the [distribution review](docs/LICENSING-REVIEW.md) is cleared. Store submissions have not been made.

![WindowMix playing two built-in demo loops with BPM badges, deck controls, and the crossfader centered](docs/images/desktop-preview.png)

## Features

- Two embedded browser decks with a crossfader, equal-power or linear blending, deck levels, mute, master volume, and timed fades.
- Movable and resizable desktop controls, with a saved layout.
- Spinning record covers when a website supplies artwork, plus an optional BPM display.
- On-demand BPM estimation, tap tempo, playback speed, tempo matching, beat alignment, and nudges on compatible players.
- MIDI Learn for common MIDI 1.0 faders, knobs, buttons, and some endless encoders.
- A separate Chrome/Edge extension for regular browser tabs, including signed-in music tabs.

## Download and install

| Package | Where to get it | Requirements |
| --- | --- | --- |
| WindowMix desktop beta | [v0.1.0 release assets](../../releases/tag/v0.1.0) · `WindowMix-0.1.0-win-x64.zip` | Windows x64, [.NET 10 Desktop Runtime for Windows x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0), [WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) |
| Tab Crossfader | [v0.1.0 release assets](../../releases/tag/v0.1.0) · `WindowMix-Tab-Crossfader-0.1.1.zip` | A current Chrome or Edge release with Chromium 116+ extension APIs |

Use an up-to-date Windows 11 PC for the desktop beta. It targets the Windows 10 build 19041 API baseline, but the development build has limited coverage across Windows versions, audio devices and drivers. The ZIP is portable and unsigned. Extract it to a folder, keep its files together, and run **WindowMix.exe**. Install the two Microsoft runtimes above if they are missing.

For the extension, extract its ZIP to a permanent folder, or use **TabCrossfader** from the desktop ZIP. Open `edge://extensions` or `chrome://extensions`, enable **Developer mode**, and use **Load unpacked** to select the folder containing `manifest.json`. Read the [extension guide](extension/README.md) for tab assignment, updates, and permissions.

Optional per-user setup is included as `Install-WindowMix.ps1`. It checks prerequisites, offers Microsoft runtime installation through Windows Package Manager, and creates a Start menu shortcut. Portable use does not require this script. See the [installation guide](docs/INSTALLATION.md).

Unsigned beta builds may trigger SmartScreen or an unknown-publisher warning. Verify the download source and SHA-256 checksum first; do not turn off Windows security protections globally. A checksum is not a digital signature. No paid signing service is used.

## Start mixing

1. Open a track in each desktop deck and start playback. You can try **Test tone** on each deck without an account or streaming service.
2. Wait for **Audio connected** under both decks. Drag the crossfader left for A, right for B, or through the middle to blend them.
3. Open **Beatmatch** for BPM, speed, and alignment controls. Open **Settings** for sound and MIDI, or **Edit layout** to move and resize the controls.

For signed-in YouTube Music, sign in once in Chrome or Edge, open two music tabs in that profile, and assign them using the extension. Google sign-in in embedded desktop decks is restricted. Compatible desktop services can share scoped session cookies between the app's two local profiles through **Accounts**.

See the [user guide](docs/USER-GUIDE.md) for MIDI Learn, layout editing, beatmatching, signed-in playback, and troubleshooting.

## Scope and privacy

- The Windows app mixes its own browser decks. The extension mixes two assigned browser tabs. Native macOS/Linux desktop builds, system-wide mixing, and headphone cue output are outside this release.
- Playback, artwork, rate changes, account sharing, and tab capture depend on what the website and browser permit. BPM and beat alignment are estimates. Browser and device latency vary.
- WindowMix adds no analytics or audio uploads. Desktop profiles and settings stay under `%LOCALAPPDATA%\WindowMix`. The app opens the selected websites and may fetch their cover art over HTTPS without deck cookies. Websites and the browser runtime have their own data practices.
- The desktop app uses Microsoft Defender SmartScreen through WebView2. SmartScreen collects and sends information to Microsoft, and WebView2 also sends required diagnostics. Optional diagnostics follow Windows settings. [WebView2 privacy documentation](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/data-privacy) · [Microsoft Privacy Statement](https://privacy.microsoft.com/en-us/privacystatement)

## Build from source

Use Windows x64 with the .NET 10 SDK, PowerShell 7, and Node.js 24 LTS. Use the same WebView2 runtime required to run the app.

```powershell
dotnet build src/WindowMix.csproj -c Release
dotnet run --project src/WindowMix.csproj -c Release
./scripts/Test.ps1
./scripts/Build-Release.ps1
```

The packaging script writes ZIPs and SHA-256 checksums to `artifacts/release/`. The extension is plain HTML, CSS and JavaScript. You can load the `extension` folder directly for development. See [CONTRIBUTING.md](CONTRIBUTING.md) for the test and review process.

## Support development

WindowMix is free and open-source. If you find it useful, consider supporting its development with a voluntary donation. Your support helps maintain and improve the project. All features remain free for everyone.

[Support development on Ko-fi](https://ko-fi.com/vovatyshkovsky). The same optional link is available in GitHub's **Sponsor** button and **Settings → Support development**. Donation links are configurable in `funding.json`; unused providers remain disabled.

There are no ads, paywalls, subscriptions, required WindowMix accounts or recurring donation prompts. Third-party music services may impose their own account requirements.

## Report bugs or suggest features

Use [Issues](../../issues/new/choose) for reproducible bugs and feature requests. See [SECURITY.md](SECURITY.md) for private reporting and [CONTRIBUTING.md](CONTRIBUTING.md) for patches. Include the app or extension version, steps to reproduce, and the platform or browser version. Redact personal URLs, cookies, account information, and logs before attaching anything.

## License

WindowMix source is available under the [MIT license](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.md) for component licenses and Windows binary redistribution terms.
