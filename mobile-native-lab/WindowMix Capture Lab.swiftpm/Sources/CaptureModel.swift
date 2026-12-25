import Foundation
import AVFoundation
import AudioToolbox
import Combine
import UIKit

struct LocalTake: Identifiable, Equatable {
    let id = UUID()
    let url: URL
    let title: String
    let source: String
    let format: String
    let seconds: Double
    let sampleRate: Double
    let channels: Int
    let bytes: Int
}

private enum CaptureFault: LocalizedError {
    case unavailable(String)
    case missingMicrophonePurpose
    case microphoneDenied
    case noAudio
    case protectedContent
    case multipleAudioTracks
    case tooLarge
    case badOutput
    case cancelled

    var errorDescription: String? {
        switch self {
        case .unavailable(let detail): return detail
        case .missingMicrophonePurpose:
            return "The running app has no microphone purpose string. In Swift Playgrounds, open App Settings → Capabilities → Microphone, add the purpose, then Run again."
        case .microphoneDenied:
            return "Microphone permission was denied. Allow it in Settings → Privacy & Security → Microphone, then tap Record again."
        case .noAudio: return "This file has no readable audio track. Choose an audio file or a video containing audio."
        case .protectedContent: return "This source is protected. Capture Lab cannot read or export protected media."
        case .multipleAudioTracks: return "This trial accepts one audio track per file. Choose or export a single-track audio/video file first."
        case .tooLarge: return "This trial accepts source files up to 250 MiB and ten minutes. Choose a shorter local file."
        case .badOutput: return "No valid audio frames were saved. The previous takes have not been changed."
        case .cancelled: return "Import cancelled. Previous takes are unchanged."
        }
    }
}

@MainActor
final class CaptureModel: NSObject, ObservableObject, AVAudioRecorderDelegate {
    static let recordLimit: TimeInterval = 120
    static let maxTakes = 8
    private static let stagingLimit = 128 * 1024 * 1024
    private static let sourceLimit = 250 * 1024 * 1024
    private static let sourceDurationLimit: TimeInterval = 600

    @Published private(set) var takes: [LocalTake] = []
    @Published private(set) var selectedID: UUID?
    @Published private(set) var message = "Choose Record microphone or Import local audio/video."
    @Published private(set) var isError = false
    @Published private(set) var isRecording = false
    @Published private(set) var isRequestingPermission = false
    @Published private(set) var isImporting = false
    @Published private(set) var isPlaying = false
    @Published private(set) var elapsed: TimeInterval = 0
    @Published private(set) var playbackPosition: TimeInterval = 0
    @Published private(set) var peakDB: Float = -80
    @Published private(set) var route = "Not recording"

    private var recorder: AVAudioRecorder?
    private var micURL: URL?
    private var permissionToken: UUID?
    private var stoppedTicks = 0
    private var player: AVAudioPlayer?
    private var importTask: Task<Void, Never>?
    private var activeExporter: AVAssetExportSession?
    private var sessionDirectory: URL?
    private let session = AVAudioSession.sharedInstance()

    var selected: LocalTake? { takes.first(where: { $0.id == selectedID }) }
    var busy: Bool { isRecording || isRequestingPermission || isImporting }
    var stagedBytes: Int { takes.reduce(0) { $0 + $1.bytes } }
    var microphonePurposePresent: Bool {
        guard let value = Bundle.main.object(forInfoDictionaryKey: "NSMicrophoneUsageDescription") as? String else { return false }
        return !value.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }
    var microphonePermissionLabel: String {
        switch AVAudioApplication.shared.recordPermission {
        case .granted: return "Allowed"
        case .denied: return "Denied"
        case .undetermined: return "Not requested"
        @unknown default: return "Unknown"
        }
    }

    func note(_ text: String, error: Bool = false) {
        message = text
        isError = error
    }

    private func describe(_ error: Error) -> String {
        error.localizedDescription
    }

    private func ensureCapacity(reserve: Int) throws {
        guard takes.count < Self.maxTakes else {
            throw CaptureFault.unavailable("This lab holds up to eight temporary takes. Save important files and explicitly discard an old take before creating another.")
        }
        guard reserve > 0, stagedBytes <= Self.stagingLimit - reserve else {
            throw CaptureFault.unavailable("Temporary audio space is nearly full. Save important files and discard an older take before recording or importing.")
        }
    }

    private func directory() throws -> URL {
        if let sessionDirectory { return sessionDirectory }
        let folder = FileManager.default.temporaryDirectory
            .appendingPathComponent("WindowMixCaptureLab-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        sessionDirectory = folder
        return folder
    }

    private func safeStem(_ value: String) -> String {
        let clean = String(value.map { character in
            character.isLetter || character.isNumber || character == " " || character == "-" || character == "_" ? character : "-"
        }.prefix(50)).trimmingCharacters(in: .whitespacesAndNewlines)
        return clean.isEmpty ? "WindowMix take" : clean
    }

    private func outputURL(stem: String, ext: String) throws -> URL {
        let suffix = String(UUID().uuidString.prefix(8))
        return try directory().appendingPathComponent("\(safeStem(stem))-\(suffix).\(ext)")
    }

    private func removeUnfinished(_ url: URL?) {
        // Only files created inside this lab's own unique temporary folder can be removed.
        guard let url, let sessionDirectory,
              url.deletingLastPathComponent().standardizedFileURL == sessionDirectory.standardizedFileURL else { return }
        try? FileManager.default.removeItem(at: url)
    }

    private func completedTake(url: URL, source: String, format: String, requirePCM: Bool) throws -> LocalTake {
        let values = try url.resourceValues(forKeys: [.fileSizeKey, .isRegularFileKey])
        guard values.isRegularFile == true, let size = values.fileSize, size > 44 else { throw CaptureFault.badOutput }
        let file = try AVAudioFile(forReading: url)
        let rate = file.fileFormat.sampleRate
        let channels = Int(file.fileFormat.channelCount)
        let frames = file.length
        guard rate.isFinite, rate > 0, channels > 0, frames > 0 else { throw CaptureFault.badOutput }
        if requirePCM {
            let description = file.fileFormat.streamDescription.pointee
            guard description.mFormatID == kAudioFormatLinearPCM, description.mBitsPerChannel == 16 else { throw CaptureFault.badOutput }
            let handle = try FileHandle(forReadingFrom: url)
            defer { try? handle.close() }
            let header = try handle.read(upToCount: 12) ?? Data()
            guard header.count == 12,
                  header.prefix(4).elementsEqual("RIFF".utf8),
                  header.suffix(4).elementsEqual("WAVE".utf8) else { throw CaptureFault.badOutput }
        }
        let seconds = Double(frames) / rate
        guard seconds.isFinite, seconds > 0 else { throw CaptureFault.badOutput }
        return LocalTake(url: url, title: url.lastPathComponent, source: source, format: format,
                         seconds: seconds, sampleRate: rate, channels: channels, bytes: size)
    }

    private func keep(_ take: LocalTake, status: String, error: Bool = false) throws {
        guard takes.count < Self.maxTakes, take.bytes <= Self.stagingLimit - stagedBytes else {
            throw CaptureFault.unavailable("This new output would exceed temporary storage. Save or discard an older take first. Older takes are unchanged.")
        }
        stopPreview()
        takes.insert(take, at: 0)
        selectedID = take.id
        playbackPosition = 0
        note(status, error: error)
    }

    func select(_ take: LocalTake) {
        guard !busy, takes.contains(where: { $0.id == take.id }) else { return }
        stopPreview()
        selectedID = take.id
        playbackPosition = 0
    }

    func discard(_ take: LocalTake) {
        guard !busy, takes.contains(where: { $0.id == take.id }), let sessionDirectory,
              take.url.deletingLastPathComponent().standardizedFileURL == sessionDirectory.standardizedFileURL else { return }
        if selectedID == take.id { stopPreview() }
        do {
            try FileManager.default.removeItem(at: take.url)
        } catch {
            // Do not remove the item from the visible list if deletion failed.
            note("Could not discard the temporary take: \(describe(error))", error: true)
            return
        }
        takes.removeAll(where: { $0.id == take.id })
        if selectedID == take.id { selectedID = takes.first?.id; playbackPosition = 0 }
        note("Temporary take discarded. Copies already saved through Files are unchanged.")
    }

    // MARK: - Microphone (hardware microphone only, never system/other-app audio)

    func startMicrophone() async {
        guard !busy else { return }
        stopPreview()
        do { try ensureCapacity(reserve: 16 * 1024 * 1024) }
        catch { note(describe(error), error: true); return }
        guard microphonePurposePresent else { note(describe(CaptureFault.missingMicrophonePurpose), error: true); return }
        let token = UUID()
        permissionToken = token
        isRequestingPermission = true
        note("Waiting for microphone permission…")
        let allowed: Bool = await withCheckedContinuation { continuation in
            AVAudioApplication.requestRecordPermission { granted in
                continuation.resume(returning: granted)
            }
        }
        guard permissionToken == token else { return }
        permissionToken = nil
        isRequestingPermission = false
        guard allowed else { note(describe(CaptureFault.microphoneDenied), error: true); return }
        // A permission dialog can momentarily make the app inactive; never begin hardware
        // capture if the user instead switched away while the decision was pending.
        guard UIApplication.shared.applicationState == .active else {
            note("Microphone permission granted. Return to this app and tap Record again.")
            return
        }
        var url: URL?
        do {
            // The record-only session has no playback/monitoring path, so this lab never
            // feeds the microphone to a speaker. It may pause other apps' playback.
            try session.setCategory(.record, mode: .measurement, options: [])
            try session.setActive(true)
            guard session.isInputAvailable else { throw CaptureFault.unavailable("No microphone input is currently available.") }
            let destination = try outputURL(stem: "Microphone", ext: "wav")
            url = destination
            let settings: [String: Any] = [
                AVFormatIDKey: Int(kAudioFormatLinearPCM),
                AVSampleRateKey: 48_000.0,
                AVNumberOfChannelsKey: 1,
                AVLinearPCMBitDepthKey: 16,
                AVLinearPCMIsFloatKey: false,
                AVLinearPCMIsBigEndianKey: false,
                AVLinearPCMIsNonInterleaved: false
            ]
            let newRecorder = try AVAudioRecorder(url: destination, settings: settings)
            newRecorder.delegate = self
            newRecorder.isMeteringEnabled = true
            guard newRecorder.prepareToRecord(), newRecorder.record(forDuration: Self.recordLimit) else {
                newRecorder.delegate = nil
                newRecorder.stop()
                throw CaptureFault.unavailable("The microphone could not start recording on this audio route.")
            }
            recorder = newRecorder
            micURL = destination
            isRecording = true
            stoppedTicks = 0
            elapsed = 0
            peakDB = -80
            route = session.currentRoute.inputs.map(\.portName).joined(separator: ", ")
            if route.isEmpty { route = "Microphone input" }
            note("Recording microphone only. Monitoring off.")
        } catch {
            recorder?.stop()
            recorder = nil
            micURL = nil
            isRecording = false
            deactivateSession()
            removeUnfinished(url)
            note("Microphone recording failed: \(describe(error))", error: true)
        }
    }

    func stopMicrophone(reason: String = "Microphone take saved locally.") {
        guard let micURL else { return }
        finishMicrophone(expectedPath: micURL.path, reason: reason, reportedFailure: false, stop: true)
    }

    private func finishMicrophone(expectedPath: String, reason: String, reportedFailure: Bool, stop: Bool) {
        guard let url = micURL, url.path == expectedPath else { return }
        let oldRecorder = recorder
        oldRecorder?.delegate = nil
        if stop { oldRecorder?.stop() }
        recorder = nil
        micURL = nil
        isRecording = false
        stoppedTicks = 0
        peakDB = -80
        route = "Not recording"
        deactivateSession()
        do {
            let take = try completedTake(url: url, source: "Microphone", format: "PCM WAV · 16-bit", requirePCM: true)
            elapsed = take.seconds
            try keep(take, status: reportedFailure ? "Recovered a playable partial microphone take. \(reason)" : reason, error: reportedFailure)
        } catch {
            removeUnfinished(url)
            note("Microphone take could not be kept: \(describe(error))", error: true)
        }
    }

    nonisolated func audioRecorderDidFinishRecording(_ recorder: AVAudioRecorder, successfully flag: Bool) {
        let path = recorder.url.path
        Task { @MainActor [weak self] in
            self?.finishMicrophone(expectedPath: path, reason: flag ? "Microphone recording finished; local WAV ready." : "Recording stopped before normal completion.", reportedFailure: !flag, stop: false)
        }
    }

    nonisolated func audioRecorderEncodeErrorDidOccur(_ recorder: AVAudioRecorder, error: Error?) {
        let path = recorder.url.path
        let detail = error?.localizedDescription ?? "The recorder reported an audio error."
        Task { @MainActor [weak self] in
            self?.finishMicrophone(expectedPath: path, reason: detail, reportedFailure: true, stop: true)
        }
    }

    private func deactivateSession() {
        do { try session.setActive(false, options: [.notifyOthersOnDeactivation]) }
        catch { /* The system may already have deactivated an interrupted session. */ }
    }

    // MARK: - User-selected local file extraction; no URL streaming or protected sources

    func beginImport(_ source: URL) {
        guard !busy else { return }
        stopPreview()
        do { try ensureCapacity(reserve: 64 * 1024 * 1024) }
        catch { note(describe(error), error: true); return }
        isImporting = true
        note("Reading the selected local file…")
        importTask = Task { [weak self] in
            guard let self else { return }
            await self.extractAudio(from: source)
        }
    }

    func cancelImport() {
        guard isImporting else { return }
        note("Cancelling local export…")
        importTask?.cancel()
        activeExporter?.cancelExport()
    }

    private func extractAudio(from source: URL) async {
        var output: URL?
        let securityScope = source.isFileURL && source.startAccessingSecurityScopedResource()
        defer {
            if securityScope { source.stopAccessingSecurityScopedResource() }
            activeExporter = nil
            importTask = nil
            isImporting = false
        }
        do {
            try Task.checkCancellation()
            guard source.isFileURL, FileManager.default.isReadableFile(atPath: source.path) else {
                throw CaptureFault.unavailable("Choose a readable local file from Files. This lab does not open links or streamed media.")
            }
            let values = try source.resourceValues(forKeys: [.isRegularFileKey, .isSymbolicLinkKey, .fileSizeKey])
            guard values.isRegularFile == true, values.isSymbolicLink != true else {
                throw CaptureFault.unavailable("Choose a regular local audio or video file, not a folder or file link.")
            }
            guard let size = values.fileSize, size > 0, size <= Self.sourceLimit else { throw CaptureFault.tooLarge }
            // A QuickTime file can reference media outside its container. Forbid ALL such
            // references, including remote media, rather than following them automatically.
            let asset = AVURLAsset(url: source, options: [
                AVURLAssetReferenceRestrictionsKey: NSNumber(value: AVAssetReferenceRestrictions.forbidAll.rawValue),
                AVURLAssetAllowsCellularAccessKey: false
            ])
            let protected = try await asset.load(.hasProtectedContent)
            guard !protected else { throw CaptureFault.protectedContent }
            let tracks = try await asset.loadTracks(withMediaType: .audio)
            try Task.checkCancellation()
            guard !tracks.isEmpty else { throw CaptureFault.noAudio }
            guard tracks.count == 1 else { throw CaptureFault.multipleAudioTracks }
            let time = try await asset.load(.duration)
            let seconds = CMTimeGetSeconds(time)
            guard seconds.isFinite, seconds > 0 else { throw CaptureFault.noAudio }
            guard seconds <= Self.sourceDurationLimit else { throw CaptureFault.tooLarge }
            let exportable = try await asset.load(.isExportable)
            guard exportable else { throw CaptureFault.unavailable("This file cannot be exported by AVFoundation. It may use an unsupported or restricted format.") }
            guard let exporter = AVAssetExportSession(asset: asset, presetName: AVAssetExportPresetAppleM4A), exporter.supportedFileTypes.contains(.m4a) else {
                throw CaptureFault.unavailable("This device cannot convert the file to an audio-only M4A. Try a local WAV or M4A instead.")
            }
            let destination = try outputURL(stem: source.deletingPathExtension().lastPathComponent + " audio", ext: "m4a")
            output = destination
            activeExporter = exporter
            exporter.shouldOptimizeForNetworkUse = false
            exporter.metadata = []
            note("Extracting the audio track to a local M4A…")
            // Modern public async export API is available in iOS 18 and later.
            try await exporter.export(to: destination, as: .m4a)
            try Task.checkCancellation()
            let take = try completedTake(url: destination, source: "Local file audio", format: "M4A · encoded", requirePCM: false)
            try keep(take, status: "Audio extracted. The original file is untouched; local M4A is ready.")
            output = nil
        } catch {
            removeUnfinished(output)
            if Task.isCancelled || error is CancellationError {
                note(CaptureFault.cancelled.localizedDescription)
            } else {
                note("Import failed: \(describe(error))", error: true)
            }
        }
    }

    // MARK: - Explicit local preview and lifecycle safety

    func playSelected() {
        guard !busy, let take = selected else { return }
        stopPreview()
        do {
            try session.setCategory(.playback, mode: .default, options: [.mixWithOthers])
            try session.setActive(true)
            let local = try AVAudioPlayer(contentsOf: take.url)
            local.volume = 0.8
            guard local.prepareToPlay(), local.play() else { throw CaptureFault.unavailable("The saved audio could not be previewed.") }
            player = local
            isPlaying = true
            playbackPosition = 0
            note("Playing the selected local take.")
        } catch {
            player = nil
            isPlaying = false
            deactivateSession()
            note("Playback failed: \(describe(error))", error: true)
        }
    }

    func stopPreview() {
        guard let player else { return }
        player.stop()
        self.player = nil
        isPlaying = false
        playbackPosition = 0
        deactivateSession()
    }

    func tick() {
        if let recorder, isRecording {
            if recorder.isRecording {
                stoppedTicks = 0
                let position = recorder.currentTime
                elapsed = position.isFinite ? max(0, min(Self.recordLimit, position)) : elapsed
                recorder.updateMeters()
                let power = recorder.peakPower(forChannel: 0)
                peakDB = power.isFinite ? max(-80, min(0, power)) : -80
            } else {
                stoppedTicks += 1
                // Let the recorder's completion delegate report normal/error termination.
                // A fallback keeps this prototype from appearing stuck if a callback is lost.
                if stoppedTicks >= 5, let micURL {
                    finishMicrophone(expectedPath: micURL.path, reason: "The recorder ended without a completion callback.", reportedFailure: true, stop: true)
                }
            }
        }
        if let player {
            if player.isPlaying { playbackPosition = player.currentTime }
            else { stopPreview(); note("Preview finished.") }
        }
    }

    func interruption(_ notification: Notification) {
        guard let raw = notification.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt,
              AVAudioSession.InterruptionType(rawValue: raw) == .began else { return }
        if isRecording { stopMicrophone(reason: "Recording stopped by an audio interruption; completed frames kept.") }
        if isPlaying { stopPreview(); note("Preview stopped by an audio interruption.") }
    }

    func routeChanged(_ notification: Notification) {
        guard let raw = notification.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt,
              let reason = AVAudioSession.RouteChangeReason(rawValue: raw) else { return }
        guard reason == .oldDeviceUnavailable || reason == .newDeviceAvailable else { return }
        if isRecording { stopMicrophone(reason: "Microphone route changed; recording stopped and completed frames kept.") }
        if isPlaying { stopPreview(); note("Preview stopped after the audio route changed.") }
    }

    func mediaServicesReset() {
        if isRecording { stopMicrophone(reason: "Audio services reset; any valid completed frames were kept.") }
        if isPlaying { stopPreview(); note("Audio services reset; preview stopped.") }
    }

    func leaveForeground(background: Bool) {
        if isRecording { stopMicrophone(reason: "Recording stopped when the app left the foreground; valid completed frames kept.") }
        if isPlaying { stopPreview() }
        if background && isRequestingPermission {
            permissionToken = nil
            isRequestingPermission = false
            note("Recording was not started. Return to Capture Lab and tap Record again.")
        }
    }

    func exportFinished(saved: Bool) {
        note(saved ? "A copy was saved through Files. Open WindowMix and import it into a deck or Sampler." : "Save cancelled. The temporary take is still here.")
    }
}
