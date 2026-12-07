# WindowMix — Tab Crossfader

An unpacked Chrome/Edge extension that mixes two tabs using browser tab-audio capture and Web Audio. It works independently of the WindowMix desktop app.

## Install locally

1. Extract the ZIP to a permanent folder.
2. Open `chrome://extensions` in Chrome, or `edge://extensions` in Edge.
3. Enable **Developer mode**, choose **Load unpacked**, and select the folder containing `manifest.json`.
4. Pin **WindowMix — Tab Crossfader** to the toolbar.

To update an existing copy, extract the new files into the folder you originally loaded and click **Reload** on the extension card. Assign your two tabs again after reloading.

The extension is not published to an extension store. It targets Chrome 116+ and compatible Chromium versions of Edge. Firefox and Safari are not supported.

## Mix two tabs

1. Open a music website in the first tab. Click the extension icon on that tab and choose **Use as deck A**.
2. Open a different music tab. Click the icon there and choose **Use as deck B**.
3. Start playback in both tabs. Leave each website's volume up and its tab unmuted.
4. Open the extension popup and move the crossfader: left = A, right = B, center = both.
5. Deck level, deck mute, master level and linear/equal-power controls work independently.

Audio continues through the mixer when its popup closes. The default master level is 80%, with A audible and B at zero. Browser restarts, extension reloads/updates, or capture interruptions require assigning tabs again. If a tab navigates, its displayed title can remain the title from assignment.

**Releasing or replacing a deck restores that tab's normal browser sound at the website's volume. Pause it first if you don't want it to become audible.** Release both tabs stops all capture and resets the mixer. Closing a captured tab automatically removes that source.

## Permissions and privacy

- `activeTab`: identify the tab where you open the popup.
- `tabCapture`: route that tab's audio into the mixer after you assign it.
- `offscreen`: keep the audio graph alive when the popup closes.

No broad website permissions, content scripts, microphone access, analytics, recordings, uploads, or external services. Audio is processed locally and played through the browser's output device. Chromium may show its standard capture/sharing indicator because tab audio is being captured for playback; it is not saved.

## Limits

Capture permissions are granted per tab by clicking the extension icon. Browser settings pages, extension pages, file URLs, protected playback and some streaming services may not be capturable. Ads and any other audio in an assigned tab are mixed too. This extension adds capture latency and does not provide beat sync, scratching, headphone cueing, MIDI, or a connection to the desktop app. Two loud sources can still clip; reduce master level.

This is a local development build. Automated tests cover rapid fader movement, gain smoothing, and capture lifecycle using simulated browser and audio objects. Actual Chrome/Edge audio routing and streaming-service playback need a real-browser check after installation.

## Development

No dependencies or build step. Run:

```powershell
node --test extension/tests/*.test.mjs
```

Manual checks: assign two different sound-playing tabs; confirm A/center/B and mute; close/reopen the popup; leave silent/paused tabs assigned for a minute; restart the service worker; close one source; release both and confirm ordinary playback returns. Test failed assignment while the other deck continues.

Official API references:
- [Tab audio capture](https://developer.chrome.com/docs/extensions/reference/api/tabCapture)
- [Offscreen audio pattern](https://developer.chrome.com/docs/extensions/how-to/web-platform/screen-capture)
- [Load an unpacked extension](https://developer.chrome.com/docs/extensions/get-started/tutorial/hello-world)
