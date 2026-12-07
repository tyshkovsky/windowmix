# Store submission preparation — not submitted

Version: 0.1.1. Name: WindowMix — Tab Crossfader.

Short description: Mix the audio of two tabs with a crossfader and independent deck levels.

## Full description

Blend two playing browser tabs with a simple crossfader. Assign the current tab to deck A or B, then adjust deck levels, mute, master volume and the fade curve. Audio continues while the popup is closed. Release both decks to restore normal browser playback.

Tab Crossfader works independently of the WindowMix desktop app. It is completely free and open-source, with no advertising, subscriptions, required account or paid features. Any support for development is voluntary.

Audio is processed locally, never recorded or uploaded. You choose which tabs to capture. Protected media and some websites may restrict capture. Browser capture adds latency; this extension does not provide beat sync, headphone cueing or MIDI control.

## Privacy form / permission explanations

Single purpose: mix live audio from two user-selected browser tabs locally.

| Permission | Reason |
| --- | --- |
| activeTab | Identify the tab the user explicitly selects through the toolbar action; display its title and validate its web URL. |
| tabCapture | Obtain the selected tab's live audio stream after the user's assignment action. |
| offscreen | Maintain the local Web Audio graph while the popup is closed. |

No host permissions, content scripts, remote code, microphone capture, analytics or server-side processing. Audio and tab metadata are transient local data. Disclose local processing accurately; do not describe the extension as accessing no data at all. The privacy policy is `PRIVACY.md`; publish it at a stable HTTPS URL before submission. Review final store data-category questions against the actual code and current definitions.

## Reviewer instructions

No login or paid account is required. Open two ordinary HTTPS tabs playing audio you have permission to use. On each, open the extension and assign A/B. Verify crossfader endpoints and centre, mute and master level. Close/reopen the popup, close one source, then release both. Releasing a source restores its normal website volume. Browser restarts require reassignment. Automated browser simulations pass; real Chrome and Edge capture testing must be recorded before submission.

## Artwork and submission checklist

- Include a 128×128 PNG icon in the extension ZIP and declare smaller toolbar sizes. Use original artwork.
- Capture the actual installed extension with two local/generated demo tracks; avoid personal titles and copyrighted album art. Supply at least one Chrome screenshot, 1280×800 or 640×400. Prepare the separate Edge listing images against its current portal requirements.
- Verify public repository, support and privacy URLs after GitHub publication. Do not submit draft or placeholder links.
- Confirm publisher identity and any store registration fee with the owner before spending money.
- Submit neither store as part of this preparation.

Official references: [Chrome images](https://developer.chrome.com/docs/webstore/images), [Edge publication](https://learn.microsoft.com/en-us/microsoft-edge/extensions/publish/publish-extension).
