# Launch verification — 2026-12-08

## Confirmed identity and funding

- Public author and MIT copyright holder: Volodymyr Tyshkivskyi, explicitly confirmed by the maintainer.
- Authenticated GitHub account: tyshkovsky (numeric ID 366245730).
- Commit email: 366245730+tyshkovsky@users.noreply.github.com, derived from GitHub's documented format rather than fetched from private email settings.
- Ko-fi: https://ko-fi.com/vovatyshkovsky. GitHub Sponsors remains unconfigured.

## Prepared and verified

- Original 91-file reviewed staging preserved in artifacts/reviewed-staging.patch; original tree 51b213046069fc22f4869ff7dfab954b8e2328ba.
- Portable Windows x64 and extension ZIPs rebuilt with confirmed attribution, donation configuration and extension icons. Their SHA-256 files match. Archive checks found no browser profiles, self-test diagnostics or PDBs.
- .NET suites and all 36 JavaScript tests passed during preparation.
- Self-contained Windows/WebView2 self-test passed with actual local audio sessions. This is not a clean-machine test or a third-party-terms acceptance test.
- Optional per-user setup script parses successfully; it detects prerequisites and offers Microsoft winget installation with an explicit user choice.
- README, actual desktop preview, installation guide, licence review, release announcement, extension privacy policy and store-listing copy prepared.

## Must complete before public desktop release

- Publisher review/acceptance of the obligations identified in LICENSING-REVIEW.md; review downstream agreement mechanism. Keep WINDOWMIX_DESKTOP_REDISTRIBUTION_APPROVED unset.
- Online vulnerability audit: current NuGet access failed with NU1900. Offline compilation succeeded but does not establish a current clean audit.
- Exercise first-launch agreement accept/decline and persistence, plus missing-prerequisite installation on a clean Windows x64 machine.
- Real Chrome and Edge two-tab capture testing and store screenshots are outstanding. No store submission has occurred.
- Physical MIDI testing is outstanding.

## Publication state

GitHub publication is not complete. Repository metadata is prepared in GITHUB-LAUNCH.json. The connected GitHub tool supports repository content operations but not creating a repository or changing its metadata; gh is unavailable locally. Do not claim a public repository or release exists until verified.

Use v0.1.0 for the desktop beta and tab-crossfader-v0.1.1 for the independent extension. Create final tags only against the verified release commit. The current workflow creates a draft for the desktop version tag; it does not publish to either browser store.
