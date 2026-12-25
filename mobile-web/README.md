# WindowMix Mobile — browser preview V3

This standalone browser application is developed alongside WindowMix for Windows. Serve `dist/` at localhost or HTTPS. It uses Web Audio and browser-local IndexedDB. No external audio fetch, telemetry, recordings, hosting credentials, or user data are included. The source is not a signed native iOS release and does not capture arbitrary other-app audio.

## Features

- Two locally imported audio decks, transport, speed, cue, loop, waveform, stereo meters, crossfade, volume and three-band EQ.
- Microphone or in-app audio sampling, preview, trim, loop and WAV export, plus device-local original files and completed raw PCM takes. Export important takes; browser storage is not a backup.
- Current chord estimates from explicitly selected Mic, Deck A, Deck B or Mix. For an isolated pitched instrument, the listener can suggest a current major/minor chord and selected extensions. Silence, single pitches, noise and ambiguous evidence are distinct outcomes. This is not a calibrated or guaranteed transcription of complete polyphonic mixes. A stable estimate can be explicitly used as a suggested editable chord; no timed chord sequence, audio history, or automatic export is created by the listener.
- Editable chord wheel, exact MIDI export, compact suggested guitar/bass/ukulele voicings. Guitar presets include Drop D, C# standard and distinct Drop C#, DADGAD, open tunings and all-fourths, with custom six-string pitches. Tuning alters the suggested fingerings but does not change the selected chord or exported MIDI. Custom tuning persists for the current editing session.
- A plain link opener; not a streaming or system capture integration.

## Run the regression suites

From `mobile-web/`, using Node.js 22 or later:

```sh
node --test tests/audio-engine.test.mjs tests/chords.test.mjs tests/storage.test.mjs tests/v2-unload.test.mjs tests/v2-persistence-qa.test.mjs tests/tabs.test.mjs tests/chord-listener.test.mjs tests/v3-chord-listening-qa.test.mjs
```

All 62 tests passed on the frozen V3 candidate. Tests use synthetic isolated chord/engineering fixtures, deterministic Web Audio and DOM adapters, and storage adapters. These do not replace physical iPhone/iPad microphone and Safari testing. There is no bundled recording or copyrighted media. Use authorized local audio only.

The independent native Stage A Swift Playground source is in `../mobile-native-lab/`. It is a source-only proof for local microphone capture and authorized local file extraction, not a compiled or signed app. The existing Windows application remains intact.
