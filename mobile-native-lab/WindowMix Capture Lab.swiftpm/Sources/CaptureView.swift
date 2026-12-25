import SwiftUI
import AVFoundation
import UniformTypeIdentifiers
import UIKit
import Combine

@MainActor
struct CaptureView: View {
    @StateObject private var model = CaptureModel()
    @Environment(\.scenePhase) private var scenePhase
    @State private var importPicker = false
    @State private var saveTake: LocalTake?
    @State private var discardTake: LocalTake?
    private let ticker = Timer.publish(every: 0.12, on: .main, in: .common).autoconnect()
    private let orange = Color(red: 0.95, green: 0.59, blue: 0.25)

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    header
                    statusPanel
                    microphonePanel
                    importPanel
                    resultPanel
                    if model.takes.count > 1 { previousPanel }
                    sourceLimitPanel
                }
                .frame(maxWidth: 700)
                .padding(.horizontal, 20)
                .padding(.vertical, 16)
                .frame(maxWidth: .infinity)
            }
            .background(Color(uiColor: .systemGroupedBackground))
            .navigationTitle("Capture Lab")
            .navigationBarTitleDisplayMode(.inline)
        }
        .tint(orange)
        .fileImporter(isPresented: $importPicker, allowedContentTypes: [.audio, .movie, .video]) { result in
            switch result {
            case .success(let url): model.beginImport(url)
            case .failure(let error): model.note("File selection failed: \(error.localizedDescription)", error: true)
            }
        }
        .sheet(item: $saveTake) { take in
            SaveToFilesPicker(url: take.url) { saved in
                saveTake = nil
                model.exportFinished(saved: saved)
            }
        }
        .alert("Discard temporary take?", isPresented: Binding(
            get: { discardTake != nil },
            set: { value in if !value { discardTake = nil } }
        ), presenting: discardTake) { take in
            Button("Discard", role: .destructive) { model.discard(take); discardTake = nil }
            Button("Cancel", role: .cancel) { discardTake = nil }
        } message: { _ in
            Text("This removes only the lab’s temporary copy. Files you previously saved elsewhere are unchanged.")
        }
        .onReceive(ticker) { _ in model.tick() }
        .onReceive(NotificationCenter.default.publisher(for: AVAudioSession.interruptionNotification).receive(on: RunLoop.main)) { model.interruption($0) }
        .onReceive(NotificationCenter.default.publisher(for: AVAudioSession.routeChangeNotification).receive(on: RunLoop.main)) { model.routeChanged($0) }
        .onReceive(NotificationCenter.default.publisher(for: AVAudioSession.mediaServicesWereResetNotification).receive(on: RunLoop.main)) { _ in model.mediaServicesReset() }
        .onChange(of: scenePhase) { phase in
            if phase != .active { model.leaveForeground(background: phase == .background) }
        }
    }

    private var header: some View {
        VStack(alignment: .leading, spacing: 7) {
            Text("WINDOWMIX · NATIVE STAGE A")
                .font(.caption.weight(.semibold))
                .tracking(1.7)
                .foregroundStyle(orange)
            Text("Capture a sound.")
                .font(.system(.largeTitle, design: .rounded).weight(.heavy))
            Text("Record the microphone or extract sound from a local file, then save it into your WindowMix workflow. This trial does not capture audio from other apps.")
                .font(.callout)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private var statusPanel: some View {
        HStack(alignment: .top, spacing: 11) {
            Image(systemName: model.isError ? "exclamationmark.triangle.fill" : model.isRecording ? "record.circle.fill" : "info.circle")
                .foregroundStyle(model.isError || model.isRecording ? .red : orange)
                .font(.title3)
                .accessibilityHidden(true)
            Text(model.message)
                .font(.subheadline)
                .fixedSize(horizontal: false, vertical: true)
                .accessibilityLabel("Status: \(model.message)")
            Spacer(minLength: 0)
        }
        .padding(14)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background((model.isError ? Color.red : orange).opacity(0.10), in: RoundedRectangle(cornerRadius: 16))
    }

    private var microphonePanel: some View {
        panel {
            HStack {
                Label("Microphone", systemImage: "mic.fill").font(.title2.weight(.bold))
                Spacer()
                Text(model.isRecording ? "RECORDING" : "READY")
                    .foregroundStyle(model.isRecording ? Color.red : Color.secondary)
                    .font(.caption.monospaced().weight(.semibold))
            }
            Text("Hardware input only · 48 kHz requested · mono · 16-bit WAV")
                .font(.caption).foregroundStyle(.secondary)
            Text(clockText(model.elapsed))
                .font(.system(size: 50, weight: .semibold, design: .monospaced))
                .monospacedDigit()
                .accessibilityLabel("Recording duration \(clockText(model.elapsed))")
            ProgressView(value: min(model.elapsed, CaptureModel.recordLimit), total: CaptureModel.recordLimit)
                .tint(model.isRecording ? .red : orange)
                .accessibilityLabel("Recording time limit")
            VStack(alignment: .leading, spacing: 5) {
                HStack {
                    Text("Input level").font(.caption.weight(.semibold))
                    Spacer()
                    Text(model.isRecording ? String(format: "%.0f dBFS", model.peakDB) : "—")
                        .font(.caption.monospaced())
                }
                ProgressView(value: model.isRecording ? Double(max(0, (model.peakDB + 80) / 80)) : 0)
                    .tint(.green)
                    .accessibilityLabel("Microphone peak meter")
            }
            if model.isRecording {
                Text("Input: \(model.route) · monitoring off").font(.caption).foregroundStyle(.secondary)
            }
            HStack(spacing: 10) {
                Button {
                    Task { await model.startMicrophone() }
                } label: {
                    Label(model.isRequestingPermission ? "Permission…" : "Record mic", systemImage: "record.circle")
                        .frame(maxWidth: .infinity, minHeight: 44)
                }
                .buttonStyle(.borderedProminent)
                .tint(.red)
                .disabled(model.busy || model.takes.count >= CaptureModel.maxTakes)
                Button {
                    model.stopMicrophone()
                } label: {
                    Label("Stop", systemImage: "stop.fill").frame(maxWidth: .infinity, minHeight: 44)
                }
                .buttonStyle(.bordered)
                .disabled(!model.isRecording)
            }
            Text("Recordings stop after two minutes or when the app leaves the foreground. Microphone recording may pause audio from another app; it does not capture that app.")
                .font(.caption)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    private var importPanel: some View {
        panel {
            Label("Import local audio / video", systemImage: "folder").font(.title2.weight(.bold))
            Text("Choose a file you own or have permission to use from Files. This trial creates an audio-only M4A from a supported, single-audio-track file; it never edits the original.")
                .font(.callout).foregroundStyle(.secondary)
            if model.isImporting {
                HStack {
                    ProgressView().accessibilityLabel("Extracting local audio")
                    Text("Extracting audio…").font(.subheadline)
                    Spacer()
                    Button("Cancel", role: .cancel) { model.cancelImport() }.buttonStyle(.bordered)
                }
            } else {
                Button { importPicker = true } label: {
                    Label("Choose audio / video", systemImage: "folder.badge.plus")
                        .frame(maxWidth: .infinity, minHeight: 44)
                }
                .buttonStyle(.borderedProminent)
                .disabled(model.busy || model.takes.count >= CaptureModel.maxTakes)
            }
            Text("Maximum source: 250 MiB / ten minutes. No URL fetching; protected files, file references and videos without audio are rejected.")
                .font(.caption).foregroundStyle(.secondary)
        }
    }

    private var resultPanel: some View {
        panel {
            Label("Your current take", systemImage: "waveform").font(.title2.weight(.bold))
            if let take = model.selected {
                Text(take.title).font(.headline).fixedSize(horizontal: false, vertical: true)
                Text("\(take.source) · \(take.format)")
                    .font(.subheadline).foregroundStyle(.secondary)
                ViewThatFits(in: .horizontal) {
                    HStack { metrics(take) }
                    VStack(alignment: .leading, spacing: 5) { metrics(take) }
                }
                ProgressView(value: min(model.playbackPosition, take.seconds), total: take.seconds)
                    .accessibilityLabel("Selected take playback position")
                HStack(spacing: 10) {
                    Button { model.isPlaying ? model.stopPreview() : model.playSelected() } label: {
                        Label(model.isPlaying ? "Stop preview" : "Play preview", systemImage: model.isPlaying ? "stop.fill" : "play.fill")
                            .frame(maxWidth: .infinity, minHeight: 44)
                    }
                    .buttonStyle(.bordered)
                    .disabled(model.busy)
                    Button { saveTake = take; model.stopPreview() } label: {
                        Label("Save to Files", systemImage: "square.and.arrow.down")
                            .frame(maxWidth: .infinity, minHeight: 44)
                    }
                    .buttonStyle(.borderedProminent)
                    .disabled(model.busy)
                }
                HStack {
                    ShareLink(item: take.url) { Label("Share audio", systemImage: "square.and.arrow.up") }
                        .buttonStyle(.bordered)
                        .disabled(model.busy)
                    Spacer()
                    Button(role: .destructive) { discardTake = take } label: {
                        Label("Discard", systemImage: "trash")
                    }
                    .buttonStyle(.bordered)
                    .disabled(model.busy)
                }
                Text("After saving, open the existing WindowMix and select this file in Deck A, Deck B or Sampler. This trial does not automatically transfer or upload audio.")
                    .font(.caption).foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            } else {
                Text("No completed take yet. Record or import one to hear and save the actual audio.")
                    .font(.callout).foregroundStyle(.secondary)
            }
            Text("\(model.takes.count) / \(CaptureModel.maxTakes) temporary takes · \(ByteCountFormatter.string(fromByteCount: Int64(model.stagedBytes), countStyle: .file))").font(.caption.monospaced()).foregroundStyle(.secondary)
            Text("Files in this lab are temporary. Save important takes to Files before closing it. No audio is automatically recorded, saved to the cloud or played.")
                .font(.caption).foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
        }
    }

    @ViewBuilder private func metrics(_ take: LocalTake) -> some View {
        Text(clockText(take.seconds)).font(.subheadline.monospacedDigit().weight(.medium))
        Text("\(Int(take.sampleRate.rounded())) Hz · \(take.channels == 1 ? "Mono" : "\(take.channels) channels")")
            .font(.caption.monospaced()).foregroundStyle(.secondary)
        Text(ByteCountFormatter.string(fromByteCount: Int64(take.bytes), countStyle: .file))
            .font(.caption.monospaced()).foregroundStyle(.secondary)
    }

    private var previousPanel: some View {
        panel {
            Label("Previous local takes", systemImage: "clock.arrow.circlepath").font(.headline)
            ForEach(model.takes) { take in
                Button { model.select(take) } label: {
                    HStack(alignment: .center) {
                        Image(systemName: take.id == model.selectedID ? "checkmark.circle.fill" : "waveform")
                            .foregroundStyle(take.id == model.selectedID ? orange : Color.secondary)
                        Text(take.title).lineLimit(2).font(.subheadline)
                        Spacer()
                        Text(clockText(take.seconds)).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                    }
                    .frame(minHeight: 44)
                }
                .buttonStyle(.plain)
                .disabled(model.busy)
                if take.id != model.takes.last?.id { Divider() }
            }
        }
    }

    private var sourceLimitPanel: some View {
        panel {
            Label("Phone / iPad audio from other apps", systemImage: "lock.shield").font(.headline)
            Text("Not available in Capture Lab. This trial is designed for the iOS 26 SDK and handles mic and local files only. Other-app audio needs the newer public iOS/iPadOS 27 ScreenCaptureKit SDK, the system consent picker and a separate verified native build.")
                .font(.callout).foregroundStyle(.secondary)
            Divider()
            Text("DEVICE CHECK").font(.caption.weight(.semibold)).tracking(1)
            Text("\(UIDevice.current.systemName) \(UIDevice.current.systemVersion)")
                .font(.subheadline.monospaced())
            Text("Mic purpose in running app: \(model.microphonePurposePresent ? "Present" : "Missing") · Permission: \(model.microphonePermissionLabel)")
                .font(.caption).foregroundStyle(model.microphonePurposePresent ? Color.secondary : Color.red)
            Text("No screen recording, background capture, external network source or protected-media bypass is implemented.")
                .font(.caption).foregroundStyle(.secondary)
        }
    }

    private func panel<Content: View>(@ViewBuilder content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 13, content: content)
            .padding(17)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Color(uiColor: .secondarySystemGroupedBackground), in: RoundedRectangle(cornerRadius: 20))
    }

    private func clockText(_ value: Double) -> String {
        let safe = max(0, value.isFinite ? value : 0)
        let minutes = Int(safe / 60)
        return String(format: "%02d:%04.1f", minutes, safe - Double(minutes * 60))
    }
}

@MainActor
struct SaveToFilesPicker: UIViewControllerRepresentable {
    let url: URL
    let result: (Bool) -> Void

    func makeCoordinator() -> Coordinator { Coordinator(result: result) }
    func makeUIViewController(context: Context) -> UIDocumentPickerViewController {
        let picker = UIDocumentPickerViewController(forExporting: [url], asCopy: true)
        picker.delegate = context.coordinator
        return picker
    }
    func updateUIViewController(_ uiViewController: UIDocumentPickerViewController, context: Context) {}

    final class Coordinator: NSObject, UIDocumentPickerDelegate {
        let result: (Bool) -> Void
        init(result: @escaping (Bool) -> Void) { self.result = result }
        func documentPicker(_ controller: UIDocumentPickerViewController, didPickDocumentsAt urls: [URL]) { result(!urls.isEmpty) }
        func documentPickerWasCancelled(_ controller: UIDocumentPickerViewController) { result(false) }
    }
}
