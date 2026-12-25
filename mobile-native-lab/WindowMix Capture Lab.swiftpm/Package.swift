// swift-tools-version: 5.9
// Source-only Swift Playgrounds App Project. Local Run; no developer team or remote dependencies.
import PackageDescription
import AppleProductTypes

let package = Package(
    name: "WindowMix Capture Lab",
    platforms: [.iOS("18.0")],
    products: [
        .iOSApplication(
            name: "WindowMix Capture Lab",
            targets: ["AppModule"],
            bundleIdentifier: "com.windowmix.capturelab.preview",
            displayVersion: "0.1.0",
            bundleVersion: "1",
            appIcon: .placeholder(icon: .mic),
            accentColor: .presetColor(.orange),
            supportedDeviceFamilies: [.pad, .phone],
            supportedInterfaceOrientations: [
                .portrait, .landscapeRight, .landscapeLeft,
                .portraitUpsideDown(.when(deviceFamilies: [.pad]))
            ],
            capabilities: [
                .microphone(purposeString: "WindowMix Capture Lab uses the microphone only when you tap Record, to create a local audio take for you to audition or save.")
            ],
            appCategory: .music
        )
    ],
    targets: [.executableTarget(name: "AppModule", path: "Sources")],
    swiftLanguageVersions: [.v5]
)
