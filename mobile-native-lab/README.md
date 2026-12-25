# WindowMix Capture Lab — native Stage A (source-only)

**Try this on your existing iPad before deciding whether to buy a Mac.** This is a small, native SwiftUI app project for Swift Playground, separate from the current Windows and browser WindowMix projects. It is not a precompiled app, an IPA, an App Store release, or a full native WindowMix port.

## Open on your iPad

1. Install or update Apple’s [Swift Playground](https://apps.apple.com/fr/app/swift-playground/id908519492) if needed. The listed release used for this design is 4.7 with the iOS 26 SDK; it runs on iPadOS 18 or later. No Mac or paid developer membership is needed just to try the local App Playground runner.
2. Save `WindowMix-Capture-Lab-Stage-A.zip` to **Files** on the iPad, preferably On My iPad. Tap the ZIP to expand it. It contains an app project named `WindowMix Capture Lab.swiftpm` and this README.
3. Open **Swift Playground**, use Browse/Locations to select the expanded `WindowMix Capture Lab.swiftpm` app project, and tap **Run**. If Files shows the project as an app package, opening it there may also work.
4. Check the **Device check** in the running lab. The microphone purpose should say Present. If missing, stop the app, open **App Settings → Capabilities → Microphone**, and add this purpose: “WindowMix Capture Lab uses the microphone only when you tap Record, to create a local audio take for you to audition or save.” Run again. The code will not try to open the microphone without an actual purpose string in the running app bundle.

### If the hand-authored package is not recognized

Swift Playground's generated App Project format is the real runtime gate. If this source package does not open on your installed version, create a blank **New App** in Swift Playground and add the three Swift source files from the package’s `Sources` folder (`WindowMixCaptureApp.swift`, `CaptureModel.swift`, `CaptureView.swift`), removing the blank template’s original `@main` app and content view. There must be exactly one `@main` entry. Choose iPad/iPhone and iOS/iPadOS 18+ if the template offers deployment settings, add the Microphone capability through App Settings (purpose above), and Run. Do not copy secret signing credentials, add arbitrary Info.plist keys, or enroll in a paid account for this local test. Send the actual build error if one appears; this source has not yet been compiled in an Apple SDK.

## Five-minute real-device test

1. **Record mic:** tap Record mic and authorize the microphone when asked. Say a few words or make a short clap, see the actual input-level meter/time, and tap Stop. A completed WAV should show its real duration, sample rate, channel count, size and format. The requested recording is 48 kHz, mono, 16-bit linear PCM; the completed result displays the actual file metadata. If the permission dialog ends before the app is active, tap Record once more after returning; the lab will never start recording while away.
2. **Listen and save:** tap Play preview, Stop preview, then Save to Files. Choose a destination yourself (the app only copies the temporary file when you explicitly choose it). Alternatively tap Share audio and use a supported share action. Check the saved WAV in Files.
3. **WindowMix bridge:** open your existing WindowMix browser preview, import the saved WAV through Deck A, Deck B or Sampler’s local file picker, and play it. No automatic transfer or upload occurs.
4. **Extract local video audio:** choose a short, personally owned or authorized audio/video file from Files. A supported video with one readable audio track should produce an audio-only M4A. Play and save it, then import that file in WindowMix. A video with no audio, protected/DRM material, multi-audio-track input, external media references or unsupported formats should fail explicitly, leaving previous takes untouched.
5. **Safety checks:** while recording, leave the foreground or stop the app; the lab should stop the microphone instead of continuing recording. On denied permission, it should explain how to re-enable it without starting. Save important takes before closing this trial.

## What the source implements

- Native SwiftUI, explicit microphone consent through AVAudioApplication, AVAudioRecorder PCM WAV, record-only audio session (no live microphone-to-speaker monitoring), hardware-route label, measured input peak, 120-second limit, interruption/route/foreground cleanup, and a validated PCM file before adding a completed take.
- Authorized Files picker with security-scoped access only while processing, local AVURLAsset with external references forbidden and protected-content checks, a single actual audio track, AVAssetExportSession AppleM4A audio-only export, output validation, and no URL/network fetching by this app.
- Preview only after tapping Play; explicit Files copy picker and system ShareLink. Up to eight temporary completed takes and 128 MiB staging budget; local source maximum 250 MiB/10 minutes. No automatic eviction or replacement of prior completed takes. Failed/unfinished new files are removed from the lab’s own temporary folder; a successful old take can be discarded only by explicit confirmation. Temporary files can be purged by iPadOS; export anything important.
- Imported M4A is encoded by AVFoundation, not a guaranteed bit-exact copy of the input. The original source is not edited. For an original local WAV you can also import that original file directly into WindowMix.

## What this lab deliberately does not implement

**No phone/iPad system output or audio from other apps.** No ScreenCaptureKit import or hidden recording, screen capture, background mode, provider integration, DRM bypass, automatic upload, app installation or private signing. Microphone recording may temporarily pause other playback; microphone sound is not that app’s internal audio.

The current App Playground designed for the iOS 26 SDK is intentionally limited to mic and local files. Apple’s [native iOS ScreenCaptureKit sample](https://developer.apple.com/documentation/screencapturekit/capturing-screen-content-on-ios) requires iOS 27 and Xcode 27 or later. A newer OS version alone does not give a compiler an unavailable SDK. Other-app audio needs the newer public SDK, documented target configuration, explicit system consent picker, authorized eligible source, and a physically verified build. No Mac purchase is a prerequisite for this Stage A trial.

## Verification and official technical references

This package was authored as source, and all four Swift files were parsed by a Swift syntax grammar on the development computer. The AppleProductTypes manifest signature and `.microphone(purposeString:)` capability were checked against the official Swift Package Manager source, pinned to commit `899df27cf122f654fb6114632d8b48500afcb72c`. There is no Swift compiler or Apple iOS SDK on that Linux development computer; **the App Playground has not been built, signed, installed or tested on a physical iPad/iPhone**. The first actual verdict is the Run and audio tests above. The source uses Swift 5 language mode, Swift tools 5.9 manifest syntax, and the iOS 18+ public API floor for the trial designed for the iOS 26 SDK.

Official references (checked 25 December 2026):

- [Swift Playground app capabilities](https://developer.apple.com/documentation/swift-playgrounds/project-capabilities) and [run an app playground on iPad](https://support.apple.com/guide/playgrounds-ipad/itc650868b1f/ipados).
- [Official SwiftPM AppleProductTypes product declaration](https://github.com/swiftlang/swift-package-manager/blob/899df27cf122f654fb6114632d8b48500afcb72c/Sources/AppleProductTypes/Product.swift) and [capability/orientation/icon declarations](https://github.com/swiftlang/swift-package-manager/blob/899df27cf122f654fb6114632d8b48500afcb72c/Sources/Runtimes/PackageDescription/Product.swift).
- [AVAudioApplication record permission](https://developer.apple.com/documentation/avfaudio/avaudioapplication/requestrecordpermission(completionhandler:)), [AVAudioRecorder](https://developer.apple.com/documentation/avfaudio/avaudiorecorder), [bounded record](https://developer.apple.com/documentation/avfaudio/avaudiorecorder/record(forduration:)), and [record-only audio session](https://developer.apple.com/documentation/avfaudio/avaudiosession/category-swift.struct/record).
- [SwiftUI Files picker](https://developer.apple.com/documentation/swiftui/view/fileimporter(ispresented:allowedcontenttypes:oncompletion:)), [asset suitability and protected-content checks](https://developer.apple.com/documentation/avfoundation/avasset), [external reference restrictions](https://developer.apple.com/documentation/avfoundation/avassetreferencerestrictions/forbidall), [audio-only AppleM4A preset](https://developer.apple.com/documentation/avfoundation/avassetexportpresetapplem4a), [async export](https://developer.apple.com/documentation/avfoundation/avassetexportsession/export(to:as:isolation:)), and [Files copy picker](https://developer.apple.com/documentation/uikit/uidocumentpickerviewcontroller/init(forexporting:ascopy:)).
