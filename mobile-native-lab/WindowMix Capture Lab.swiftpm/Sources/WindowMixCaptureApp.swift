import SwiftUI

@main
@MainActor
struct WindowMixCaptureApp: App {
    var body: some Scene {
        WindowGroup {
            CaptureView()
        }
    }
}
