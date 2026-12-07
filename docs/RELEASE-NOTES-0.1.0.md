# WindowMix 0.1.0 — public beta

A free, open-source two-deck Windows mixer with MIDI Learn, adjustable controls and a companion browser extension.

## Try it

Extract `WindowMix-0.1.0-win-x64.zip`, install the Microsoft prerequisites if prompted, then open `WindowMix.exe`. Use the built-in test tones to try both decks without signing in to a music service. Windows 11 x64 is the recommended beta platform.

Tab Crossfader 0.1.1 is included and is also packaged separately. Extract its ZIP, enable Developer mode at `chrome://extensions` or `edge://extensions`, and choose **Load unpacked**. Select the folder containing `manifest.json`.

## Included

- Two browser decks, equal-power/linear crossfading, independent levels and mute, master level and automatic fades.
- Saved movable/resizable controls, artwork records and MIDI Learn.
- BPM estimation and compatible-player tempo tools.
- A separate local-only two-tab audio mixer for Chrome and Edge.

## Beta limits

Streaming-site sign-in, DRM, metadata and speed support vary. Use the regular-browser extension when embedded sign-in is restricted. No system-wide mixer, headphone cue output or native macOS/Linux desktop application is included. Physical MIDI hardware and clean-PC coverage remain limited; report your tested devices and browser versions.

The binaries are unsigned. Windows may show **Windows protected your PC** or an unknown-publisher warning. Download only from the project's GitHub release and compare the SHA-256 file before deciding whether to run it. Do not disable Defender or SmartScreen globally. A checksum detects differences; it is not a digital signature or a guarantee of safety.

All features are free. Donations are voluntary and unlock nothing. No ads, subscriptions or mandatory registration are added by WindowMix.

Desktop assets must remain unpublished until the distribution review in `docs/LICENSING-REVIEW.md` is cleared. This note is a draft until the maintainer identity and release assets are final.
