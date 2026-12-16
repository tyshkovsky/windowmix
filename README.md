# WindowMix

**The producer’s toolbox that sits next to your DAW.** Mix two decks, capture a phrase, chop it into loops and drag a WAV or editable MIDI into your project.

## Latest Windows preview · 0.2.25

**[Download 0.2.25 source ZIP](https://github.com/tyshkovsky/windowmix/archive/refs/tags/windows-0.2.25.zip)** · [Build and run](#build-from-source) · [Release notes](https://github.com/tyshkovsky/windowmix/releases/tag/windows-0.2.25) · [Changelog](CHANGELOG.md)

0.2.25 requires a local build. Its ZIP contains the desktop source code. The latest preview gives the two analog meters a smoother swing and a slower return while keeping their stereo readings independent.

**Need a ready-to-run app?** The [older 0.1.0 Windows x64 beta ZIP](https://github.com/tyshkovsky/windowmix/releases/download/v0.1.0/WindowMix-0.1.0-win-x64.zip) predates the sampler, Library, In the Groove and Map Notes. [SHA-256](https://github.com/tyshkovsky/windowmix/releases/download/v0.1.0/WindowMix-0.1.0-win-x64.zip.sha256) · [Installation guide](docs/INSTALLATION.md)

![WindowMix 0.2.25 in In the Groove with two local decks, three-band EQ, crossfader and four sampler lanes](docs/images/windowmix-0.2.25.png)

*In the Groove with generated test audio. The sampler shows vocals, drums, bass and other, each with its own gain, mute and solo.*

## Build from source

1. On Windows x64, install the [64-bit .NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) and ensure the [WebView2 Evergreen Runtime](https://developer.microsoft.com/en-us/microsoft-edge/webview2/) is installed.
2. Extract the entire 0.2.25 source ZIP. Open PowerShell in the folder containing `src` and `global.json`. The first build downloads packages from NuGet.
3. Close older WindowMix instances so the deck profiles are available. Run these commands.

```powershell
dotnet build src/WindowMix.csproj -c Release
dotnet run --project src/WindowMix.csproj -c Release --no-build
```

For later launches, open `src\bin\Release\net10.0-windows10.0.19041.0\WindowMix.exe`. Keep its neighboring files together.

## From a track to your DAW

1. **Load and cue.** Drop a local audio file on Deck A or B. It loads paused. Open **Library** for folders and playlists. Choose **View → In the Groove** to cue, loop or scrub a local track with the platter.
2. **Blend.** Use the crossfader, tempo and three-band EQ. Double-click one EQ control to return it to 0 dB. Hide either browser independently. Use MIDI Learn to assign controls.
3. **Capture.** In **Sampler**, choose a source and **Record New**. Use **Continue** to append to the take. For recent local audio, arm the 30-second buffer before playing. Windows Output is an optional system mix input and may miss audio routed through a separate driver.
4. **Edit and export.** Highlight a phrase, audition it with Space, loop it, then drag the selection into your DAW as a WAV. **Map Notes** estimates a melody or chords from a selection or melodic stem. Review pitches and timing, then drag or save MIDI. **Pitch Edit** shifts whole time blocks for single-note material.

### Optional local stem separation

Split a selection into vocals, drums, bass and other. Cut and move clips, gate quiet passages or export one lane. Separation is approximate.

The [stem setup guide](docs/STEMS.md) uses the [setup script on main](scripts/Set-Up-Stems.ps1). The tagged desktop archive omits this helper. Setup needs 64-bit Python 3.10–3.12 with the Windows launcher and downloads CPU PyTorch, torchaudio, Open-Unmix and UMX-HQ weights. Splitting runs locally. The base mixer and sampler work without these downloads.

### Browsers and MIDI

Web playback depends on each service. Browser-only players may lack waveform, scratching, EQ or capture support. Web metering requires separate Windows session peaks. Use audio you have permission to record and export.

[Tab Crossfader 0.1.1](https://github.com/tyshkovsky/windowmix/releases/tag/tab-crossfader-v0.1.1) is a separate Chrome and Edge extension for two regular tabs. See the [extension guide](extension/README.md) and [desktop guide](docs/USER-GUIDE.md) for tab assignment, MIDI Learn, beatmatching and layout editing.

## Scope and privacy

- The Windows app mixes its own browser decks. The extension mixes two assigned browser tabs. Native macOS/Linux desktop builds, system-wide mixing, and headphone cue output are outside this release.
- Playback, artwork, rate changes, account sharing, and tab capture depend on what the website and browser permit. BPM and beat alignment are estimates. Browser and device latency vary.
- WindowMix adds no analytics or audio uploads. Desktop profiles and settings stay under `%LOCALAPPDATA%\WindowMix`. The app opens the selected websites and may fetch their cover art over HTTPS without deck cookies. Websites and the browser runtime have their own data practices.
- The desktop app uses Microsoft Defender SmartScreen through WebView2. SmartScreen collects and sends information to Microsoft, and WebView2 also sends required diagnostics. Optional diagnostics follow Windows settings. [WebView2 privacy documentation](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/data-privacy) · [Microsoft Privacy Statement](https://privacy.microsoft.com/en-us/privacystatement)

## Support development

WindowMix is free and open-source. If you find it useful, consider supporting its development with a voluntary donation. Your support helps maintain and improve the project. All features remain free for everyone.

[Support development on Ko-fi](https://ko-fi.com/vovatyshkovsky). The same optional link is available in GitHub's **Sponsor** button and **Settings → Support development**. Donation links are configurable in `funding.json`; unused providers remain disabled.

There are no ads, paywalls, subscriptions, required WindowMix accounts or recurring donation prompts. Third-party music services may impose their own account requirements.

## Report bugs or suggest features

Use [Issues](../../issues/new/choose) for reproducible bugs and feature requests. See [SECURITY.md](SECURITY.md) for private reporting and [CONTRIBUTING.md](CONTRIBUTING.md) for patches. Include the app or extension version, steps to reproduce, and the platform or browser version. Redact personal URLs, cookies, account information, and logs before attaching anything.

## License

WindowMix source is available under the [MIT license](LICENSE). See [third-party notices](THIRD-PARTY-NOTICES.md) for component licenses and Windows binary redistribution terms.
