# Contributing to WindowMix

Use the [issue tracker](../../issues) to discuss a bug or feature. Include a small reproduction, the affected version, and whether it concerns the Windows app or extension. Keep browser profiles, cookies, account names, device identifiers, and private URLs out of issues and patches. Report security issues through [the private reporting policy](SECURITY.md).

## Work locally

1. Fork the repository, clone your fork, and open a branch for your change.
2. Set up the SDK, runtime and tools described in [the README](README.md#build-from-source).
3. Keep the patch focused. Describe any layout, sound, MIDI, or permission changes in the pull request.
4. Run `./scripts/Test.ps1` from the repository root. Exercise the affected feature in the app or as an unpacked extension. Include synthetic test material where possible.
5. In your pull request, summarize the behavior change and list what you tested. For UI changes, use screenshots with local demo decks and no signed-in data.

The `src/` directory holds the WPF desktop app. Shared logic and regression checks live in `tests/`. The dependency-free tab extension and its tests live in `extension/`. Release scripts live in `scripts/`.

By submitting a contribution, you agree to license it under the [project MIT license](LICENSE). For third-party code or assets, discuss redistribution and attribution before adding them.

## Community

Give actionable feedback, respect other contributors, and keep discussions focused on the project. Harassment and sharing private information without consent are grounds for moderation.
