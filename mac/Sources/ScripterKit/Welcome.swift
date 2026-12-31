import AppKit
import PDFKit
import SwiftUI

/// Remembers which files were open, for "Munkamenet folytatása". Closing the last window leaves
/// the list alone, so the session can be picked up again after that too.
@MainActor
enum Session {
    private static let key = "lastSessionFiles"

    static func record(_ documents: [NSDocument] = NSDocumentController.shared.documents) {
        let paths = documents.compactMap { $0.fileURL?.path }
        if !paths.isEmpty { UserDefaults.standard.set(paths, forKey: key) }
    }

    static var files: [URL] {
        (UserDefaults.standard.stringArray(forKey: key) ?? [])
            .filter { FileManager.default.fileExists(atPath: $0) }
            .map { URL(fileURLWithPath: $0) }
    }

    static func resume() {
        for url in files {
            NSDocumentController.shared.openDocument(withContentsOf: url, display: true) { _, _, _ in }
        }
    }
}

/// The app decides what appears at launch: the files it was asked to open, or the welcome window.
/// The session is offered there, so the system's window restoration stays out of it.
public final class ScripterAppDelegate: NSObject, NSApplicationDelegate {
    private var launchFinished = false

    public func applicationShouldOpenUntitledFile(_ sender: NSApplication) -> Bool {
        launchFinished
    }

    public func applicationDidFinishLaunching(_ notification: Notification) {
        MainActor.assumeIsolated {
            TabBarCommand.install()
            SampleScript.keepRestored()
            MCPServer.applySetting()
            Updater.shared.start()
        }
        // Files opened from Finder arrive shortly after launch.
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.4) { [self] in
            launchFinished = true
            MainActor.assumeIsolated {
                if Updater.takeResume(), !Session.files.isEmpty {
                    Session.resume()
                } else if NSDocumentController.shared.documents.isEmpty {
                    WelcomeWindow.show()
                }
            }
        }
    }

    public func applicationWillTerminate(_ notification: Notification) {
        MainActor.assumeIsolated {
            Session.record()
            MCPServer.stop()
            Updater.shared.finish()
        }
    }
}

/// A shortcut for showing the tab bar. AppKit puts the item into the View menu itself, without a
/// shortcut, but only when the menu first opens, replacing any item that is there already. So until then
/// the app has one of its own, for the shortcut to work from the start, and afterwards it completes AppKit's.
@MainActor
enum TabBarCommand {
    private static var observers = [NSObjectProtocol]()

    static func install() {
        guard observers.isEmpty else { return }
        for name in [NSApplication.didUpdateNotification, NSMenu.didAddItemNotification] {
            observers.append(NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { _ in
                MainActor.assumeIsolated { update() }
            })
        }
    }

    private static func update() {
        let toggleToolbar = #selector(NSWindow.toggleToolbarShown(_:)), toggleTabBar = #selector(NSWindow.toggleTabBar(_:))
        guard let menu = NSApp.mainMenu?.items.compactMap(\.submenu).first(where: { menu in
            menu.items.contains { $0.action == toggleToolbar }
        }) else { return }
        let title = L(NSApp.mainWindow?.tabGroup?.isTabBarVisible == true ? "Lapsor elrejtése" : "Lapsor megjelenítése")
        let item: NSMenuItem
        if let existing = menu.items.first(where: { $0.action == toggleTabBar }) {
            item = existing
        } else if let toolbarIndex = menu.items.firstIndex(where: { $0.action == toggleToolbar }) {
            item = NSMenuItem(title: title, action: toggleTabBar, keyEquivalent: "")
            menu.insertItem(item, at: toolbarIndex)
        } else {
            return
        }
        if item.title != title { item.title = title }
        if item.keyEquivalent != "t" { item.keyEquivalent = "t" }
        if item.keyEquivalentModifierMask != [.command, .control] { item.keyEquivalentModifierMask = [.command, .control] }
    }
}

struct RecentScript: Identifiable {
    var id: URL { url }
    let url: URL
    let name: String
    let folder: String
    let date: String
    var thumbnail: NSImage?
}

@MainActor
final class WelcomeModel: ObservableObject {
    @Published var recents: [RecentScript]

    init() {
        let locale = Locale.current
        recents = NSDocumentController.shared.recentDocumentURLs.compactMap { url in
            guard let attributes = try? FileManager.default.attributesOfItem(atPath: url.path) else { return nil }
            let date = (attributes[.modificationDate] as? Date)?
                .formatted(Date.FormatStyle(date: .abbreviated, time: .shortened).locale(locale)) ?? ""
            return RecentScript(url: url, name: url.deletingPathExtension().lastPathComponent,
                                folder: (url.deletingLastPathComponent().path as NSString).abbreviatingWithTildeInPath,
                                date: date, thumbnail: nil)
        }
        for recent in recents { loadThumbnail(for: recent.url) }
    }

    private func loadThumbnail(for url: URL) {
        Task.detached(priority: .utility) { [weak self] in
            guard let data = try? Data(contentsOf: url),
                  let pdf = PDFDocument(data: ScreenplayDocument.previewPDF(fileData: data, format: .a4)) else { return }
            // The first page of the actual script says more than a title page.
            guard let page = pdf.page(at: pdf.pageCount > 1 ? 1 : 0) else { return }
            let tiff = page.thumbnail(of: NSSize(width: 240, height: 340), for: .mediaBox).tiffRepresentation
            await MainActor.run {
                guard let self, let tiff, let index = self.recents.firstIndex(where: { $0.url == url }) else { return }
                self.recents[index].thumbnail = NSImage(data: tiff)
            }
        }
    }
}

struct WelcomeButtonStyle: ButtonStyle {
    let isPrimary: Bool

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.body.weight(.medium))
            .frame(maxWidth: .infinity)
            .padding(.vertical, 8)
            .foregroundStyle(isPrimary ? Color(nsColor: AppStyle.inverseText) : Color.primary)
            .background {
                Capsule().fill(isPrimary ? Color(nsColor: AppStyle.inverseBackground) : Color.primary.opacity(configuration.isPressed ? 0.16 : 0.08))
            }
            .overlay { if isPrimary { Capsule().inset(by: -3).stroke(Color.primary.opacity(0.25), lineWidth: 3) } }
            .opacity(configuration.isPressed && isPrimary ? 0.8 : 1)
            .contentShape(Capsule())
    }
}

struct WelcomeView: View {
    @StateObject private var model = WelcomeModel()
    private let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "1.0"

    var body: some View {
        HStack(spacing: 0) {
            leftPanel
                .frame(width: 280)
                .background(Color(nsColor: .underPageBackgroundColor).opacity(0.5))
            Divider()
                .ignoresSafeArea()
            recentList
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Color(nsColor: .textBackgroundColor))
        }
        .frame(width: 780, height: 500)
        .background(Color(nsColor: .windowBackgroundColor))
        .onReceive(NotificationCenter.default.publisher(for: .recentsCleared)) { _ in model.recents = [] }
    }

    private var leftPanel: some View {
        VStack(spacing: 0) {
            Spacer().frame(height: 66)
            Image(nsImage: NSApp.applicationIconImage)
                .resizable()
                .frame(width: 104, height: 104)
            Text("Scripter")
                .font(.system(size: 30, weight: .bold))
                .padding(.top, 12)
            Text(L("Verzió") + " " + version)
                .font(.caption)
                .foregroundStyle(.tertiary)
                .padding(.top, 4)

            VStack(spacing: 10) {
                Button { WelcomeWindow.newScript() } label: {
                    Label("Új forgatókönyv", systemImage: "plus")
                }
                .buttonStyle(WelcomeButtonStyle(isPrimary: true))
                .help("Enter")
                Button { NSDocumentController.shared.openDocument(nil) } label: {
                    Label("Megnyitás…", systemImage: "folder")
                }
                .buttonStyle(WelcomeButtonStyle(isPrimary: false))
                Button { Session.resume() } label: {
                    Label("Munkamenet folytatása", systemImage: "arrowshape.turn.up.forward")
                }
                .buttonStyle(WelcomeButtonStyle(isPrimary: false))
                .disabled(Session.files.isEmpty)
                .opacity(Session.files.isEmpty ? 0.45 : 1)
            }
            .padding(.top, 22)
            .padding(.horizontal, 28)

            Spacer()
            VStack(spacing: 3) {
                Text(L("Fejlesztők") + ": " + L("Koncz Olivér") + " & Claude")
                Link("konczoliver.com", destination: URL(string: "https://konczoliver.com")!)
                    .foregroundStyle(.secondary)
            }
            .font(.caption)
            .foregroundStyle(.secondary)
            .padding(.bottom, 20)
        }
    }

    private var recentList: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Legutóbbi forgatókönyvek")
                .font(.headline)
                .padding(.top, 40)
                .padding(.horizontal, 24)
            if model.recents.isEmpty {
                Spacer()
                Text("Még nincs legutóbbi forgatókönyv")
                    .font(.callout)
                    .foregroundStyle(.tertiary)
                    .frame(maxWidth: .infinity)
                Spacer()
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 2) {
                        ForEach(model.recents) { recent in RecentRow(recent: recent) }
                    }
                    .padding(.horizontal, 12)
                    .padding(.bottom, 16)
                }
            }
        }
    }
}

private struct RecentRow: View {
    final class Hover: ObservableObject {
        @Published var isInside = false
    }

    let recent: RecentScript
    @StateObject private var hover = Hover()

    var body: some View {
        Button {
            NSDocumentController.shared.openDocument(withContentsOf: recent.url, display: true) { _, _, _ in }
        } label: {
            HStack(spacing: 14) {
                Group {
                    if let thumbnail = recent.thumbnail {
                        Image(nsImage: thumbnail).resizable()
                    } else {
                        Color.white
                    }
                }
                .frame(width: 52, height: 72)
                .clipShape(RoundedRectangle(cornerRadius: 4))
                .shadow(color: .black.opacity(0.2), radius: 2, y: 1)
                VStack(alignment: .leading, spacing: 3) {
                    Text(recent.name).font(.body.weight(.medium)).lineLimit(1)
                    Text(recent.folder).font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                    Text(recent.date).font(.caption).foregroundStyle(.tertiary).lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            .padding(10)
            .background(RoundedRectangle(cornerRadius: 10).fill(Color.primary.opacity(hover.isInside ? 0.07 : 0)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover.isInside = $0 }
    }
}

/// Shown once, at launch, when no file was opened. An AppKit window rather than a SwiftUI scene,
/// so that nothing can bring it back through the Window menu or window restoration.
@MainActor
public enum WelcomeWindow {
    private(set) static var window: NSWindow?
    private static var keyMonitor: Any?

    static func show() {
        guard window == nil else { return }
        let panel = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 780, height: 500),
                             styleMask: [.titled, .closable, .miniaturizable, .fullSizeContentView],
                             backing: .buffered, defer: false)
        panel.title = L("Üdvözöljük")
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        panel.isMovableByWindowBackground = true
        panel.isReleasedWhenClosed = false
        panel.isRestorable = false
        panel.isExcludedFromWindowsMenu = true
        panel.tabbingMode = .disallowed
        panel.contentView = NSHostingView(rootView: WelcomeView())
        panel.center()
        panel.makeKeyAndOrderFront(nil)
        window = panel
        NSApp.activate(ignoringOtherApps: true)

        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            let isReturn = event.keyCode == 36 || event.keyCode == 76
            guard isReturn, NSApp.keyWindow === window else { return event }
            newScript()
            return nil
        }
    }

    static func newScript() {
        NSDocumentController.shared.newDocument(nil)
    }

    /// Any document window taking over ends the welcome window for good.
    static func close() {
        if let keyMonitor { NSEvent.removeMonitor(keyMonitor) }
        keyMonitor = nil
        window?.close()
        window = nil
    }
}
