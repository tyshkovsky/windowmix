# WindowMix changelog

Oldest first. Dates use Paris time and refer to development or the original Windows build. GitHub release dates show when each release was posted publicly. The browser extension has its own version numbers.

The first two entries use the dates of the tagged source commits. Dates through beta 13 are approximate, based on archived build timestamps. Later dates are backed by build and development records. Betas 1–7 and 9 have notes only because their exact source snapshots could not be verified.

See [GitHub Releases](https://github.com/tyshkovsky/windowmix/releases) for available files. The historical Windows previews from beta 8 onward are source-only where available.

## 2026-12-08 · [Tab Crossfader 0.1.1](https://github.com/tyshkovsky/windowmix/releases/tag/tab-crossfader-v0.1.1)

The [separate Chrome and Edge extension](https://github.com/tyshkovsky/windowmix/releases/tag/tab-crossfader-v0.1.1) sends the latest fader position directly to its audio engine and smooths rapid moves with short gain ramps.

## 2026-12-08 · [0.1.0](https://github.com/tyshkovsky/windowmix/releases/tag/v0.1.0)

- Windows desktop mixer with two browser decks, MIDI Learn, movable and resizable controls, sound settings, and timed fades.
- Save layouts locally or export and import shareable layout files.
- Local test tones and beat loops, animated record covers, BPM estimation, tempo match and beat alignment on supported players.
- Account sharing for compatible embedded platforms and a separate Tab Crossfader 0.1.1 package for regular Chrome/Edge tabs.
- The extension applies the latest fader position directly to the audio engine and uses short gain ramps to keep quick moves responsive.
- Public build targets .NET 10 LTS. The desktop app validates cover-art destinations when connecting, bounds download time and size, and disables unused web-to-host interfaces.
- Public extension ZIP and checksum, desktop source build instructions, security reporting and optional donations.

## 2026-12-11 (approx.) · 0.2.0-beta.1

- Record Deck A, Deck B, or the crossfaded mix, trim and audition the take, then drag the selected WAV into a DAW or save it to disk.
- Loop up to 32 bars on either deck, or set loop in and out points by hand.

## 2026-12-11 (approx.) · 0.2.0-beta.2

- See the waveform grow as the Sampler records. Drag to select and trim audio, then grab the highlighted range to drop a WAV into a DAW.

## 2026-12-12 (approx.) · 0.2.0-beta.3

- Dock the Sampler or pop it out. Closing its pop-out keeps the recording and trim available from the mixer toolbar.
- Follow the preview playhead and change sample speed for preview, Save WAV, and drag-and-drop.
- See frequency colors while recording and grab up to 30 seconds from either deck or the mix without recording first.

## 2026-12-12 (approx.) · 0.2.0-beta.4

- Use the dedicated vertical tempo faders for Deck A and Deck B. Both follow Beatmatch and stay visible with the Sampler docked.
- Use each deck's Search field for songs or web links, or drop a local audio file directly onto its player.

## 2026-12-12 (approx.) · 0.2.0-beta.5

- Place each tempo fader, BPM and speed readout, and reset inside the right edge of its own deck.
- Keep the Sampler playhead synchronized with the audio device and draw it independently of the waveform.

## 2026-12-12 (approx.) · 0.2.0-beta.6

- Switch live between Classic, Studio Rack, Portable Tape, and Modern Mixer with the Appearance picker. The desktop app remembers the selected style.
- The three new styles show a cassette in the Sampler with transport-driven reels and a recording indicator.

## 2026-12-12 (approx.) · 0.2.0-beta.7

- Adjust Low, Mid, and High independently on each deck with a three-band EQ for local audio and the built-in sound check.
- EQ changes follow the latest control position and ramp in the player to avoid abrupt gain jumps.

## 2026-12-12 (approx.) · 0.2.0-beta.8

- Split a selected Sampler range into vocals, drums, bass, and other audio with an optional local Open-Unmix backend.
- Preview, trim, save, or drag individual stems while keeping the original take.
- Cancel an in-progress split without replacing the take. The original Windows package included setup instructions for the optional backend.

## 2026-12-13 (approx.) · 0.2.0-beta.9

- Use the charcoal-and-gold cassette icon for the Windows executable, mixer, and Sampler pop-out.
- Press Space to start or stop selection preview in the active Sampler. Text fields and focused controls keep their normal keyboard behavior.
- Preview stems together with aligned waveforms and a common playhead. Solo or mute each stem and save or drag individual stem WAVs.
- Use an optional gate per stem to attenuate quiet passages in both preview and exported audio.
- Recover a previous take with Ctrl+Z or **Take history**, including its trim and speed, during the current WindowMix session.

## 2026-12-13 (approx.) · 0.2.0-beta.10

Expanded sampler take and stem lane controls, including fixed-length selection sliding, loop preview and recording workflow updates.

## 2026-12-13 (approx.) · 0.2.0-beta.11

Added stem clip editing so parts of individual lanes can be cut and repositioned independently.

## 2026-12-13 (approx.) · 0.2.0-beta.12

Added session edit history and undo and redo for mixer and sampler changes.

## 2026-12-13 (approx.) · 0.2.0-beta.13

Refined the Studio Rack appearance and mixer layout, including switching appearances while retaining the current deck and sampler state.

## 2026-12-13 · 0.2.0-beta.14

Added local waveform navigation, cueing, platter scrubbing, jog mapping, a shared track library and playlists. Fold either browser while retaining access to EQ and tempo. Normal local playback still uses WebView2.

## 2026-12-13 · 0.2.14

Adopted the shorter Windows version number for the beta 14 feature set. No feature changes in the renumbering.

## 2026-12-13 · 0.2.15

Added a startup guard against two mixers controlling the same browser profiles and audio sessions. Close the other instance before trying again.

## 2026-12-13 · 0.2.16

Added File, Edit, View, Settings and Help menus. Choose and save knob or fader views for EQ, deck levels and master independently.

## 2026-12-13 · 0.2.17

In the Groove brought both platters, browser controls, mixer and cassette sampler into one performance view. Switch back to the editable mixer without losing the previous layout.

## 2026-12-13 · 0.2.18

- Drop a supported file from Explorer onto either deck, including folded decks. Tracks load paused.
- Opt in to a 30-second memory buffer for local decks or their mix. This replaces automatic rolling capture. Browser streams and scratch fragments are excluded.
- Added Morse lettering to both Groove platters.

## 2026-12-15 · 0.2.19

Map Notes turns a sampler selection or a melodic stem into editable MIDI notes. Start with a single melody, correct the notes and save or drag a MIDI file.

## 2026-12-15 · 0.2.20

Map Notes added automatic Chords mode for overlapping pitches, including strums. Review the result before exporting MIDI. Quiet octave notes can be missed.

## 2026-12-15 · 0.2.21

Windows Output became an optional sampler input for manual recording and rolling capture. Monitoring is disabled during capture. Audio routed around the Windows mix may be unavailable.

## 2026-12-16 · 0.2.22

- Fixed horizontal crossfader dragging in In the Groove. Show or hide either browser independently while retaining its session.
- Map Notes gained a moving audition cursor. Pitch Edit can render single-note corrections to a new take. It shifts the whole time block and cannot isolate one voice in a chord.

## 2026-12-16 · 0.2.23

- Waveform color blends low, mid and high energy on local decks, raw takes and stems. Height still shows peak amplitude.
- Adjust raw and stem gain independently by up to 18 dB in either direction. Preview and WAV export follow those levels.
- Keep Map Notes open while mixing. A changed source prevents an outdated pitch edit from replacing the current work.

## 2026-12-16 · 0.2.24

- The left and right meters now work with the sampler disarmed. Local playback uses post-EQ levels. Web playback depends on Windows exposing two separate session peaks. Unavailable sources are excluded.
- Double-click an EQ knob or fader to reset just that band to 0 dB.

## 2026-12-16 · 0.2.25

The analog meters in In the Groove now ease into a reading and return more slowly. Both needles retain their own motion between updates. The stereo signal paths and level scale are unchanged.
