# Launch verification — 2026-12-08

## Confirmed identity and funding

- Public author and MIT copyright holder: Volodymyr Tyshkivskyi, explicitly confirmed by the maintainer.
- Authenticated GitHub account: tyshkovsky (numeric ID 366245730).
- Commit email: 366245730+tyshkovsky@users.noreply.github.com, derived from GitHub's documented format rather than fetched from private email settings.
- Ko-fi: https://ko-fi.com/vovatyshkovsky. GitHub Sponsors remains unconfigured.

## Prepared and verified

- Original 91-file reviewed staging preserved in artifacts/reviewed-staging.patch; original tree 51b213046069fc22f4869ff7dfab954b8e2328ba.
- The extension ZIP and its checksum were verified for public release. The portable Windows x64 ZIP remains an internal test asset.
- .NET suites and all 36 JavaScript tests passed. The Windows/WebView2 self-test passed with local audio sessions and a layout-sharing round trip.
- Optional per-user setup script parses successfully; it detects prerequisites and offers Microsoft winget installation with an explicit user choice.
- README, actual desktop preview, installation guide, licence review, release announcement, extension privacy policy and store-listing copy prepared.

## Must complete before public desktop release

- Publisher review/acceptance of the obligations identified in LICENSING-REVIEW.md; review downstream agreement mechanism. Keep WINDOWMIX_DESKTOP_REDISTRIBUTION_APPROVED unset.
- Keep the NuGet audit current and exercise first-launch acceptance and persistence, plus installation on a clean Windows x64 machine. Closing the terms dialog was verified to exit before mixer startup.
- Real Chrome and Edge two-tab capture testing and store screenshots are outstanding. No store submission has occurred.
- Physical MIDI testing is outstanding.

## Publication state

Use `tab-crossfader-v0.1.1` for the independent extension. Reserve `v0.1.0` for the desktop beta. Publish the extension ZIP and checksum from a reviewed commit. When the publisher approves redistribution, the desktop tag workflow can prepare a draft. GitHub Releases and browser store submissions are separate.
