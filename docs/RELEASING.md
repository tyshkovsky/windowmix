# Releasing WindowMix

## GitHub setup

- Suggested repository name is `windowmix`. Suggested description is “Free two-deck DJ mixer for Windows with MIDI Learn, beatmatching, customizable controls, and a Chrome/Edge tab crossfader.”
- Suggested topics are `dj`, `audio-mixer`, `midi`, `crossfader`, `beatmatching`, `windows`, `wpf`, `webview2`, `chrome-extension`, and `edge-extension`.
- Enable Issues, Dependabot alerts and private vulnerability reporting after the maintainer approves publishing. Enable the Sponsor button once `.github/FUNDING.yml` has the maintainer's profiles.

## Set up donations

Use the exact URLs provided by the maintainer. In `funding.json`, set `KoFi` to the canonical HTTPS Ko-fi profile URL and `GitHubSponsors` to the optional canonical HTTPS GitHub Sponsors profile URL. Keep unused fields set to `null`. Add the corresponding usernames under `ko_fi` and optional `github` in `.github/FUNDING.yml`, using the confirmed profile. Update the README's donation section with the confirmed links. Rebuild and verify that the links appear only when opening **Settings → Support development**.

## Prepare the beta

1. The confirmed public author and MIT copyright holder is Volodymyr Tyshkivskyi. The authenticated GitHub login is tyshkovsky; use 366245730+tyshkovsky@users.noreply.github.com for commit email (derived from the documented GitHub format). Keep personal email addresses out of commits.
2. Run `./scripts/Test.ps1` and `./scripts/Build-Release.ps1`. Verify the SHA-256 checksums and test an extracted copy on a clean Windows x64 machine with current prerequisites. Assign two playing tabs in Chrome or Edge and test the extension end to end. Test a physical MIDI controller if available.
3. Use the [Windows distribution review](LICENSING-REVIEW.md) to review the publisher's SDK obligations and how distributors and external users will agree to the applicable terms. Packaged builds present the SDK agreement before starting the mixer. When the publisher authorizes this distribution, set the repository Actions variable `WINDOWMIX_DESKTOP_REDISTRIBUTION_APPROVED` to `true` to include the desktop ZIP and checksum in the draft. Until then, the tag workflow includes the extension and GitHub supplies the source archives.
4. Publish Tab Crossfader independently from the reviewed source commit under `tab-crossfader-v0.1.1`. Attach the extension ZIP and SHA-256 file. Reserve `v0.1.0` for the desktop tag workflow when the Windows distribution decision is resolved.
5. Check the README, release links, bug and feature forms, and private vulnerability reporting from a signed-out view. Confirm the Sponsor button if funding is configured.

GitHub Pages can host a future project site. The Windows app needs the local desktop runtime and the browser extension needs installation in Chromium. GitHub Releases is the download location for both packages.

## Announcement draft

> **WindowMix 0.1.0 is ready for public beta testing**
>
> WindowMix is a free, open-source two-deck mixer. On Windows, open a music site in each deck, blend them with a crossfader, and map the controls to a MIDI device. The layout is adjustable, and compatible players support BPM estimation and tempo matching. Tab Crossfader 0.1.1 is also available for Chrome and Edge if you want to mix two tabs in your regular browser.
>
> Visit GitHub Releases for the available downloads and setup instructions. Tell us what works with your browser, streaming sites, and audio or MIDI hardware, and report bugs through GitHub Issues. Every feature is free. Any donations are entirely voluntary.
