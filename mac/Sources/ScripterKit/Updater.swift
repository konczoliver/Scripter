import AppKit
import CryptoKit
import Security

// The app's own updater: it asks GitHub for the latest release, downloads the disk image in it, checks it, puts the new
// version in the place of the running one and starts it. What it is doing shows on the Updates tab of the settings.
// Checking by itself, it asks before installing: see UpdateWindow.

// MARK: - What there is to install

/// A version number such as 1.0.1. Missing parts count as zero: 1.1 is the same as 1.1.0.
struct AppVersion: Comparable, CustomStringConvertible {
    let description: String
    private let parts: [Int]

    init?(_ text: String) {
        let parts = text.split(separator: ".", omittingEmptySubsequences: false).map { Int($0) }
        guard (1...4).contains(parts.count), !text.contains("-"), !text.contains("+"), !parts.contains(nil) else { return nil }
        description = text
        self.parts = parts.compactMap { $0 } + Array(repeating: 0, count: 4 - parts.count)
    }

    static func == (a: AppVersion, b: AppVersion) -> Bool { a.parts == b.parts }
    static func < (a: AppVersion, b: AppVersion) -> Bool { a.parts.lexicographicallyPrecedes(b.parts) }

    static var current: AppVersion {
        (Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String).flatMap(AppVersion.init) ?? AppVersion("0")!
    }
}

enum UpdateError: Error, Equatable {
    case unreachable, damaged, cannotReplace, needsNewerSystem

    var message: String {
        switch self {
        case .unreachable: return L("Nem sikerült elérni a GitHubot. Próbáld újra később.")
        case .damaged: return L("A letöltött fájl hibás, ezért nem lett telepítve.")
        case .cannotReplace: return L("A Scripter innen nem tudja frissíteni magát. Tedd az Alkalmazások mappába, és indítsd onnan.")
        case .needsNewerSystem: return L("Az új verzióhoz újabb macOS kell.")
        }
    }
}

struct UpdateOffer: Equatable {
    let version: AppVersion
    let url: URL
    let sha256: String

    static let feed = URL(string: "https://api.github.com/repos/konczoliver/Scripter/releases/latest")!
    static let downloads = "https://github.com/konczoliver/Scripter/releases/download/"

    private struct Release: Decodable {
        struct Asset: Decodable {
            let name: String
            let browser_download_url: String
            let digest: String?
        }
        let assets: [Asset]
    }

    /// The disk image of the latest release, if it is newer. Its version is in its own name, not in the release's: a release
    /// may be about the Windows app only, and then it has the Mac app of an earlier one.
    static func find(in answer: Data, newerThan current: AppVersion) throws -> UpdateOffer? {
        guard let release = try? JSONDecoder().decode(Release.self, from: answer) else { throw UpdateError.unreachable }
        for asset in release.assets where asset.name.hasPrefix("Scripter-") && asset.name.hasSuffix(".dmg") {
            guard let version = AppVersion(String(asset.name.dropFirst("Scripter-".count).dropLast(".dmg".count))), version > current else { continue }
            guard asset.browser_download_url.hasPrefix(downloads), let url = URL(string: asset.browser_download_url),
                  let digest = asset.digest, digest.hasPrefix("sha256:") else { throw UpdateError.damaged }
            return UpdateOffer(version: version, url: url, sha256: String(digest.dropFirst("sha256:".count)).lowercased())
        }
        return nil
    }
}

// MARK: - Download

/// A download that says how far it is. The file is moved to `destination`, as the system deletes its own.
private final class UpdateDownload: NSObject, URLSessionDownloadDelegate, @unchecked Sendable {
    private let destination: URL
    private let onProgress: @Sendable (Double) -> Void
    private var continuation: CheckedContinuation<Void, Error>?
    private var failure: Error?

    private init(destination: URL, onProgress: @escaping @Sendable (Double) -> Void) {
        self.destination = destination
        self.onProgress = onProgress
    }

    static func run(_ url: URL, to destination: URL, onProgress: @escaping @Sendable (Double) -> Void) async throws {
        let download = UpdateDownload(destination: destination, onProgress: onProgress)
        let session = URLSession(configuration: .ephemeral, delegate: download, delegateQueue: nil)
        defer { session.finishTasksAndInvalidate() }
        let task = session.downloadTask(with: url)
        try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                download.continuation = continuation
                task.resume()
            }
        } onCancel: { task.cancel() }
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didWriteData: Int64, totalBytesWritten: Int64, totalBytesExpectedToWrite: Int64) {
        if totalBytesExpectedToWrite > 0 { onProgress(Double(totalBytesWritten) / Double(totalBytesExpectedToWrite)) }
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {
        guard (downloadTask.response as? HTTPURLResponse)?.statusCode == 200 else { return failure = UpdateError.unreachable }
        do { try FileManager.default.moveItem(at: location, to: destination) } catch { failure = error }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        if let error = error ?? failure { continuation?.resume(throwing: error) } else { continuation?.resume() }
        continuation = nil
    }
}

// MARK: - Installing

enum UpdateInstaller {
    /// Checks the disk image, and copies the app out of it to a folder on the disk of the app it will replace, so that
    /// the exchange is a mere renaming.
    static func unpack(_ image: URL, offer: UpdateOffer, for target: URL, identifier: String) throws -> URL {
        guard let data = try? Data(contentsOf: image, options: .mappedIfSafe),
              SHA256.hash(data: data).map({ String(format: "%02x", $0) }).joined() == offer.sha256 else { throw UpdateError.damaged }
        let mount = image.deletingLastPathComponent().appendingPathComponent("disk", isDirectory: true)
        try FileManager.default.createDirectory(at: mount, withIntermediateDirectories: true)
        guard run("/usr/bin/hdiutil", ["attach", image.path, "-nobrowse", "-readonly", "-noautoopen", "-quiet", "-mountpoint", mount.path]) else { throw UpdateError.damaged }
        defer { _ = run("/usr/bin/hdiutil", ["detach", mount.path, "-force", "-quiet"]) }

        let app = mount.appendingPathComponent("Scripter.app", isDirectory: true)
        try check(app, version: offer.version, identifier: identifier)
        guard let folder = try? FileManager.default.url(for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: target, create: true) else { throw UpdateError.cannotReplace }
        let copy = folder.appendingPathComponent("Scripter.app", isDirectory: true)
        try FileManager.default.copyItem(at: app, to: copy)
        try check(copy, version: offer.version, identifier: identifier)
        return copy
    }

    /// The app that was promised, whole, and able to run on this system.
    private static func check(_ app: URL, version: AppVersion, identifier: String) throws {
        guard let data = try? Data(contentsOf: app.appendingPathComponent("Contents/Info.plist")),
              let info = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any],
              info["CFBundleIdentifier"] as? String == identifier,
              (info["CFBundleShortVersionString"] as? String).flatMap(AppVersion.init) == version else { throw UpdateError.damaged }
        let system = ProcessInfo.processInfo.operatingSystemVersion
        if let needed = (info["LSMinimumSystemVersion"] as? String).flatMap(AppVersion.init),
           let own = AppVersion("\(system.majorVersion).\(system.minorVersion).\(system.patchVersion)"), own < needed { throw UpdateError.needsNewerSystem }
        var code: SecStaticCode?
        let flags = SecCSFlags(rawValue: kSecCSCheckAllArchitectures | kSecCSCheckNestedCode)
        guard SecStaticCodeCreateWithPath(app as CFURL, [], &code) == errSecSuccess, let code,
              SecStaticCodeCheckValidity(code, flags, nil) == errSecSuccess else { throw UpdateError.damaged }
    }

    /// An app started from a disk image, or by macOS from a hidden copy because it was never moved, is not where it seems.
    static func canReplace(_ app: URL) -> Bool {
        app.pathExtension == "app" && !app.path.contains("/AppTranslocation/")
            && FileManager.default.isWritableFile(atPath: app.path)
            && FileManager.default.isWritableFile(atPath: app.deletingLastPathComponent().path)
    }

    static func exchange(_ target: URL, with copy: URL) throws {
        _ = try FileManager.default.replaceItemAt(target, withItemAt: copy, options: .usingNewMetadataOnly)
        try? FileManager.default.removeItem(at: copy.deletingLastPathComponent())
        LSRegisterURL(target as CFURL, true)
    }

    /// Starts the app once this one has quit. A new instance, as an AI assistant may have the old one running for itself.
    static func startAfterQuitting(_ app: URL) {
        let shell = Process()
        shell.executableURL = URL(fileURLWithPath: "/bin/sh")
        shell.arguments = ["-c", "while kill -0 \"$1\" 2>/dev/null; do sleep 0.1; done; exec /usr/bin/open -n \"$2\"", "sh", String(getpid()), app.path]
        try? shell.run()
    }

    private static func run(_ program: String, _ arguments: [String]) -> Bool {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: program)
        process.arguments = arguments
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        guard (try? process.run()) != nil else { return false }
        process.waitUntilExit()
        return process.terminationStatus == 0
    }
}

// MARK: - Updater

@MainActor
final class Updater: ObservableObject {
    static let shared = Updater()

    enum Frequency: String, CaseIterable, Identifiable {
        case daily, weekly, monthly, manual
        static let key = "updateFrequency"

        var id: String { rawValue }

        var title: String {
            switch self {
            case .daily: return L("Naponta")
            case .weekly: return L("Hetente")
            case .monthly: return L("Havonta")
            case .manual: return L("Csak kézzel")
            }
        }

        private var days: Double? {
            switch self {
            case .daily: return 1
            case .weekly: return 7
            case .monthly: return 30
            case .manual: return nil
            }
        }

        /// A last check in the future, left by a clock that was wrong, does not count.
        func isDue(last: Date?, now: Date = Date()) -> Bool {
            guard let days else { return false }
            guard let last, last <= now else { return true }
            return now.timeIntervalSince(last) >= days * 86400
        }

        static var current: Frequency { UserDefaults.standard.string(forKey: key).flatMap(Frequency.init) ?? .daily }
    }

    enum Phase: Equatable {
        case idle, checking, upToDate
        case downloading(AppVersion, Double)
        case installing(AppVersion)
        /// The system is asking about a script that has not been saved.
        case waitingForSave(AppVersion)
        /// Downloaded, and waiting for the user's word: found by the app itself, or the user kept a script open.
        case ready(AppVersion)
        case failed(UpdateError)
    }

    private static let lastCheckKey = "updateLastCheck", resumeKey = "updateResumesSession", failedKey = "updateFailed"

    @Published private(set) var phase = Phase.idle
    @Published private(set) var lastCheck = UserDefaults.standard.object(forKey: Updater.lastCheckKey) as? Date
    private var work: Task<Void, Never>?
    private var timer: Timer?
    private var copy: (app: URL, version: AppVersion)?
    private var restarts = false
    private var openAtRestart = [NSDocument]()

    var isBusy: Bool {
        switch phase {
        case .checking, .downloading, .installing, .waitingForSave: return true
        case .idle, .upToDate, .ready, .failed: return false
        }
    }

    // MARK: Checking

    /// Called once, at launch.
    func start() {
        if UserDefaults.standard.bool(forKey: Self.failedKey) {
            UserDefaults.standard.removeObject(forKey: Self.failedKey)
            phase = .failed(.cannotReplace)
            SettingsWindow.show(.updates)
        }
        timer = Timer.scheduledTimer(withTimeInterval: 3600, repeats: true) { _ in
            MainActor.assumeIsolated { Updater.shared.checkIfDue() }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 3) { MainActor.assumeIsolated { self.checkIfDue() } }
    }

    func checkIfDue() {
        guard !isBusy, copy == nil, Frequency.current.isDue(last: lastCheck) else { return }
        check(byUser: false)
    }

    /// By itself, the app only speaks up if there is a new version, and only installs it when told to.
    /// Asked by the user, it always answers, and goes all the way.
    func check(byUser: Bool) {
        guard !isBusy, copy == nil else { return }
        if byUser { phase = .checking }
        work = Task {
            do {
                guard let offer = try await latest() else {
                    if byUser || phase != .idle { phase = .upToDate }
                    return
                }
                try await install(offer, byUser: byUser)
            } catch {
                if Task.isCancelled {
                    phase = .idle
                } else if byUser || phase != .idle {
                    phase = .failed(error as? UpdateError ?? .unreachable)
                }
            }
        }
    }

    func cancel() {
        guard case .downloading = phase else { return }
        work?.cancel()
    }

    private func latest() async throws -> UpdateOffer? {
        var request = URLRequest(url: UpdateOffer.feed, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 20)
        request.setValue("application/vnd.github+json", forHTTPHeaderField: "Accept")
        guard let (data, response) = try? await URLSession(configuration: .ephemeral).data(for: request),
              (response as? HTTPURLResponse)?.statusCode == 200 else { throw UpdateError.unreachable }
        let offer = try UpdateOffer.find(in: data, newerThan: .current)
        lastCheck = Date()
        UserDefaults.standard.set(lastCheck, forKey: Self.lastCheckKey)
        return offer
    }

    // MARK: Installing

    private func install(_ offer: UpdateOffer, byUser: Bool) async throws {
        let target = Bundle.main.bundleURL
        phase = .downloading(offer.version, 0)
        guard UpdateInstaller.canReplace(target) else {
            // There is a new version, but the user has to do something for it.
            if !byUser { UpdateWindow.ask(offer.version, problem: .cannotReplace) }
            throw UpdateError.cannotReplace
        }

        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("ScripterUpdate-" + UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let image = folder.appendingPathComponent("Scripter.dmg")
        try await UpdateDownload.run(offer.url, to: image) { done in
            Task { @MainActor in
                if case .downloading(let version, let before) = self.phase, done > before { self.phase = .downloading(version, done) }
            }
        }
        try Task.checkCancellation()
        if byUser { phase = .installing(offer.version) }
        let identifier = Bundle.main.bundleIdentifier ?? ""
        let app = try await Task.detached { try UpdateInstaller.unpack(image, offer: offer, for: target, identifier: identifier) }.value
        copy = (app, offer.version)
        if byUser {
            restart()
        } else {
            phase = .ready(offer.version)
            UpdateWindow.ask(offer.version)
        }
    }

    /// Quits, which asks about every unsaved script. By a timer rather than from the task: the system's questions run
    /// their own event loop, in which nothing else of the main actor would get its turn.
    func restart() {
        guard !restarts, let version = copy?.version else { return }
        restarts = true
        UpdateWindow.close()
        phase = .installing(version)
        Timer.scheduledTimer(withTimeInterval: 0.6, repeats: true) { timer in
            MainActor.assumeIsolated {
                // An open sheet holds what has not been stored yet.
                guard NSApp.modalWindow == nil, !NSApp.windows.contains(where: { $0.attachedSheet != nil }) else { return }
                timer.invalidate()
                self.quit(version)
            }
        }
    }

    private func quit(_ version: AppVersion) {
        if NSDocumentController.shared.documents.contains(where: { $0.fileURL == nil && $0.isDocumentEdited }) { phase = .waitingForSave(version) }
        openAtRestart = NSDocumentController.shared.documents
        NSApp.terminate(nil)
        // Still here: the user chose Cancel at one of the scripts.
        restarts = false
        openAtRestart = []
        phase = .ready(version)
    }

    /// The last thing before the app is gone. An update the user has not agreed to is thrown away.
    func finish() {
        guard let copy else { return }
        guard restarts else { return Self.discard(copy.app) }
        let target = Bundle.main.bundleURL
        do { try UpdateInstaller.exchange(target, with: copy.app) } catch { UserDefaults.standard.set(true, forKey: Self.failedKey) }
        // The system closes a new script once it is saved, so by now it is not among the open ones.
        Session.record(openAtRestart)
        UserDefaults.standard.set(true, forKey: Self.resumeKey)
        UpdateInstaller.startAfterQuitting(target)
    }

    private static func discard(_ app: URL) {
        try? FileManager.default.removeItem(at: app.deletingLastPathComponent())
    }

    /// Whether this launch follows an update, and so the scripts that were open should come back.
    static func takeResume() -> Bool {
        defer { UserDefaults.standard.removeObject(forKey: resumeKey) }
        return UserDefaults.standard.bool(forKey: resumeKey)
    }
}
