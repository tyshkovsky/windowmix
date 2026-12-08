# WindowMix user guide

## Settings

Open **Settings** at the top right. **Sound** controls master volume, the crossfade curve, and how long Auto fade takes. Its Windows Sound settings shortcut opens output selection for your speakers or interface. **MIDI controllers** opens MIDI Learn. **Accounts** opens shared sign-in. **Layout** contains edit, save, and reset.

## Browsing in a deck

Wheel over a page to scroll that deck. Wheel outside the page or use the right scrollbar to move the mixer layout. Deck pages start at 75% zoom to fit more into a narrow tile. Use **Settings > Deck page zoom** to adjust each deck independently. YouTube Music opens at its regular web address, music.youtube.com.

## Signed-in YouTube

Google can reject sign-in from embedded browsers. Open **Settings > Mix signed-in tabs** for Chrome/Edge shortcuts and setup. Use the **TabCrossfader** folder in the desktop ZIP or get the separate extension from [Downloads](../README.md#download-and-install). Load it in Chrome or Edge, sign in once in that browser profile, open two music tabs, and assign them to A and B. These tabs mix in the extension. Your Google sign-in stays in the normal browser profile. The desktop BPM scan measures the app's embedded decks. See the [extension guide](../extension/README.md) for details.

## Shared sign-in for compatible platforms

**Accounts** opens Deezer in Deck A's profile so you can sign in on the website. Choose **Other HTTPS platform** for another compatible service. The YouTube option provides setup for Chrome or Edge, where the Google sign-in stays. Applying copies its scoped cookies to Deck B, opens the selected platform in both decks, and stops their current tracks. The separate profiles keep the audio controls independent. Enabled services refresh once at startup. Open Accounts and apply again after changing accounts or if a session expires. Disabling sharing stops startup refreshes while keeping existing sessions.

Deezer shares deezer.com. For **Other HTTPS platform**, enter its address. That option shares the exact hostname only. The settings file keeps the platform choices. Cookies remain in the local WebView2 profiles.

Sites using storage beyond cookies or restricting simultaneous playback may still need a separate login or account. Real provider sign-in remains unverified.

## Tempo and beat matching

1. Open **Beatmatch** and start a track on each deck. Leave the website volume up. You can fade a deck out while checking it.
2. Click **Check BPM** on each deck. Keep the tracks playing. A clear rhythm usually returns in a few seconds. The scan stops after about six seconds. The estimated BPM appears over its record. Turn off **Show BPM on record** to hide an individual badge.
3. On the deck you want to adjust, click **Match BPM**. This changes its playback speed to the other deck's current BPM.
4. Click **Align beats** to move it to the nearest estimated beat when both scans found a clear rhythm and the player supports seeking. Use **Nudge -** or **Nudge +** to fine-tune by ear. Alignment estimates the beat and may need a nudge. Listen for the first beat of the bar yourself.
5. Move the crossfader when the tracks sound lined up.

**Tap BPM** works after three taps. You can also enter the original track BPM and press Enter. The status distinguishes a missing Windows audio session, silent audio, and audio with no reliable tempo estimate. A scan can miss complex rhythms or estimate half or double tempo. Scans only run when you ask for them and check the deck's audio level without recording it.

The speed slider changes playback between 50 and 200 percent on compatible players. **Keep pitch** asks the player to preserve pitch. **100%** resets speed. **Follow other tempo** keeps the deck's speed matched while you change the other deck's speed. Moving the slider or loading a different track stops follow. Speed and beat seeking depend on each website's player. For an offline test, click **Test tone** and **Play beat loop** in each deck.

The Beatmatch controls can be moved and resized in **Edit layout**. MIDI Learn includes each deck's speed, reset, tap, sync and nudges.

## MIDI controllers

1. Connect your controller over USB, or connect its 5-pin MIDI output through a MIDI-to-USB interface. Install the manufacturer's Windows MIDI driver if needed, and enable the device's MIDI mode if it has one.
2. Open **MIDI controllers** in WindowMix. Select the input and click **Connect**. You can connect multiple inputs; repeat for each one.
3. Keep **Absolute fader / knob** selected for normal faders and knobs. For endless encoders, choose the encoding documented by your controller: two's complement or binary offset. Enable **Reverse direction** if needed.
4. Click **Learn** beside the crossfader, deck level, master level, mute, switch-to-deck, or auto-fade action, then move or press the corresponding hardware control. Only that control is learned; the learn message itself does not move the mixer. An already-assigned hardware control is reassigned to the new target.
5. Move or press it again to operate the app. **Cancel learning** exits learning without changing a mapping; **Clear** removes that row. Closing the setup window also cancels learning but keeps connected inputs running.

Mappings save automatically to `%LOCALAPPDATA%\WindowMix\midi-mappings.json`. Reconnect the input with **Connect** each time you open WindowMix. Use **Refresh** after plugging in equipment. After unplugging/reconnecting, use **Disconnect**, **Refresh**, then **Connect** if a stale connection is still listed. Port identity uses the device's reported manufacturer/product/name and duplicate ordinal, not its temporary device index. Identical controllers may need relearning if their order changes.

Supported: standard MIDI 1.0 CC (7-bit), Note On/Off buttons, and 14-bit pitch bend for levels or speed. Relative two's-complement and binary-offset CC encoders adjust by roughly 0.8% per step. Channel and input port are part of each assignment. Button actions toggle on a press and ignore its release; configure hardware buttons to send a nonzero press and zero release. Absolute controls immediately adopt the hardware value (there is no soft takeover).

This is generic MIDI input support, not a guarantee for every DJ controller. HID-only/proprietary controls, MIDI 2.0 UMP, SysEx, NRPN, paired high-resolution CC, LED/motor feedback, full browser transport, jog-wheel scratching, EQ and continuous beat lock are not implemented. A controller's audio interface is separate: MIDI changes WindowMix controls, while Windows selects the audio output. Close other DJ software if it has exclusive use of the MIDI input. Physical controller compatibility has not yet been verified.


## Customize the desktop layout

1. Click **Edit layout** at the top of the desktop app.
2. Drag a tile by its title to move it.
3. Drag its green bottom-right corner to resize it.
4. Click **Save layout** in the top bar to save and keep editing, or **Save and lock** to save and return to mixing. The saved layout loads when you reopen WindowMix.

For exact placement, pick a tile from the list, enter X, Y, Width and Height, then click **Apply**. Turn off **Snap to grid** to position controls freely. Use **Bring to front** if a tile is hidden behind another.

**Settings > Layout > Save layout** is also available. **Settings > Layout > Reset layout** restores the default layout. WindowMix stores the layout at `%LOCALAPPDATA%\WindowMix\layout.json`. When you close the app while editing, it keeps the last saved arrangement. Large layouts remain reachable through scrollbars.

Browser previews are temporarily hidden while editing; their live browser instances remain running. Mixer tiles are locked during editing. MIDI remains active. All app-owned mixing/navigation controls and record widgets are independent tiles. The editor toolbar stays fixed so it remains accessible. Website-internal controls are controlled by the website.

### Share a layout

1. Arrange your mixer and click **Export layout** in the top bar. You can also find it under **Settings > Layout**. Choose where to save the JSON file, then attach it to your post or send it directly.
2. To use a shared file, open **Settings > Layout > Import layout** and select it. WindowMix opens the imported arrangement in the editor. Click **Save layout** or **Save and lock** to keep it for the next launch.

The exported file contains control positions, sizes, stacking order, and grid snapping. It captures the layout currently on screen. When importing a file from another version, controls absent from the file use their default positions.

## Spinning record covers

Each deck reads now-playing Media Session metadata once per second, with a scoped YouTube Music player fallback. A circular album cover spins at a visual 33 1/3 RPM while playback runs, pauses at its current angle, and resumes without restarting. Muting a deck or fading it out does not stop the record while its track is still playing.

Missing metadata or artwork produces a neutral record. Supported raster covers are fetched over HTTPS without browser cookies, with bounded downloads; unsupported image formats, protected URLs, or unavailable metadata can fall back. The app does not search arbitrary page thumbnails. Deezer and other platforms depend on the metadata they expose. Real-track YouTube Music/Deezer compatibility still needs verification. **Test tone** provides local demo artwork and playback for an offline check.

The record speeds up or slows down visually with playback. The optional BPM badge stays upright while the cover spins. Album art decoding and Windows audio-session work run off the main UI thread.
