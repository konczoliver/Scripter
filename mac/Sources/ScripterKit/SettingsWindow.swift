import AppKit
import SwiftUI

extension Notification.Name {
    static let recentsCleared = Notification.Name("ScripterRecentsCleared")
}

enum SettingsTab: String, CaseIterable, Identifiable {
    case editor, pages, assistant, language, updates

    var id: String { rawValue }

    var title: String {
        switch self {
        case .editor: return L("Szerkesztő")
        case .pages: return L("Oldalak")
        case .assistant: return L("MI-asszisztens")
        case .language: return L("Nyelv")
        case .updates: return L("Frissítések")
        }
    }

    var symbol: String {
        switch self {
        case .editor: return "character.cursor.ibeam"
        case .pages: return "doc.on.doc"
        case .assistant: return "sparkles"
        case .language: return "globe"
        case .updates: return "arrow.down.circle"
        }
    }
}

// MARK: - Window

/// The settings window: the user cannot resize it, it takes the height of the tab that is shown.
@MainActor
enum SettingsWindow {
    static let width: CGFloat = 560
    static let duration = 0.3
    /// Taller than any tab in any language: see show().
    static let roomForContent: CGFloat = 1200
    private(set) static var window: NSWindow?

    static func show(_ tab: SettingsTab? = nil) {
        if let tab { UserDefaults.standard.set(tab.rawValue, forKey: SettingsView.tabKey) }
        if window == nil {
            let settings = NSWindow(contentRect: NSRect(x: 0, y: 0, width: width, height: 400),
                                    styleMask: [.titled, .closable, .fullSizeContentView], backing: .buffered, defer: false)
            settings.title = L("Beállítások")
            settings.isReleasedWhenClosed = false
            settings.tabbingMode = .disallowed
            settings.titlebarAppearsTransparent = true
            // Drawn in the content, in the middle, above the tabs.
            settings.titleVisibility = .hidden
            settings.collectionBehavior = [.moveToActiveSpace, .fullScreenNone]
            let host = NSHostingView(rootView: SettingsView().tint(Color.primary))
            // The window follows the content by its own animation, not by constraints.
            host.sizingOptions = []
            // The header takes the place of the title bar.
            host.safeAreaRegions = []
            // Inside a plain view, held by its top edge and always at the same size: the window only uncovers more or less of
            // it. If the content were laid out anew for each step of the window's animation, its parts would drift apart on
            // the way. And as the window's own content, SwiftUI would set the window's size limits in the middle of the
            // layout, and AppKit ends the app for that.
            let content = NSView(frame: NSRect(x: 0, y: 0, width: width, height: 400))
            content.clipsToBounds = true
            host.frame = NSRect(x: 0, y: content.bounds.height - roomForContent, width: width, height: roomForContent)
            host.autoresizingMask = [.width, .minYMargin]
            content.addSubview(host)
            settings.contentView = content
            window = settings
            // At its size before it is seen; from then on, the view reports what it needs.
            let first = UserDefaults.standard.string(forKey: SettingsView.tabKey).flatMap(SettingsTab.init(rawValue:)) ?? .editor
            fit(height: SettingsView.headerHeight + 1 + NSHostingView(rootView: SettingsPage(tab: first)).fittingSize.height)
            settings.center()
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
    }

    /// The top edge stays where it is.
    static func fit(height: CGFloat) {
        guard let window else { return }
        var frame = window.frame
        guard height > 0, abs(frame.height - height) > 0.5 else { return }
        frame.origin.y += frame.height - height
        frame.size.height = height
        guard window.isVisible, !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion else { return window.setFrame(frame, display: true) }
        NSAnimationContext.runAnimationGroup { context in
            context.duration = duration
            context.timingFunction = CAMediaTimingFunction(name: .easeInEaseOut)
            window.animator().setFrame(frame, display: true)
        }
    }
}

// MARK: - View

/// A value a view keeps for itself. The State macro needs Xcode; an observed object does not.
final class Kept<Value>: ObservableObject {
    @Published var value: Value
    init(_ value: Value) { self.value = value }
}

struct SettingsView: View {
    static let tabKey = "settingsTab"
    static let headerHeight: CGFloat = 86

    @AppStorage(SettingsView.tabKey) private var tab = SettingsTab.editor
    @StateObject private var heights = Kept([SettingsTab: CGFloat]())

    var body: some View {
        VStack(spacing: 0) {
            VStack(spacing: 2) {
                Text(L("Beállítások"))
                    .font(.system(size: 13, weight: .semibold))
                    .frame(height: 28)
                    .accessibilityAddTraits(.isHeader)
                SettingsTabs(selection: $tab)
            }
            .frame(height: Self.headerHeight, alignment: .top)
            .frame(maxWidth: .infinity)
            // Gray like the sidebar.
            .background(Color.primary.opacity(0.05))
            Divider()
            ZStack(alignment: .top) {
                SettingsPage(tab: tab)
                    .onGeometryChange(for: CGFloat.self, of: { $0.size.height }) { [tab] height in heights.value[tab] = height }
                    .id(tab)
                    .transition(.settingsPage)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        }
        .frame(width: SettingsWindow.width)
        .frame(maxHeight: .infinity, alignment: .top)
        .background(Color(nsColor: .windowBackgroundColor))
        .animation(.easeInOut(duration: SettingsWindow.duration), value: tab)
        .onChange(of: tab) { fit() }
        .onChange(of: heights.value) { fit() }
        .onAppear { fit() }
    }

    private func fit() {
        guard let height = heights.value[tab] else { return }
        // Not in the middle of the layout that brought the news: AppKit does not let a window change its size there.
        DispatchQueue.main.async { SettingsWindow.fit(height: Self.headerHeight + 1 + height) }
    }
}

/// The content of a tab, as tall as it needs to be.
struct SettingsPage: View {
    let tab: SettingsTab

    var body: some View {
        page
            .padding(20)
            .frame(width: SettingsWindow.width)
            .fixedSize(horizontal: false, vertical: true)
    }

    @ViewBuilder private var page: some View {
        switch tab {
        case .editor: EditorSettings()
        case .pages: PageSettings()
        case .assistant: AssistantSettings()
        case .language: LanguageSettings()
        case .updates: UpdateSettings()
        }
    }
}

private extension AnyTransition {
    /// One after the other: the page that goes is gone before the next one shows, so their texts are never on top of each other.
    static let settingsPage = asymmetric(insertion: .opacity.animation(.easeOut(duration: 0.18).delay(0.1)),
                                         removal: .opacity.animation(.easeIn(duration: 0.1)))
}

/// An icon over each name, and one bubble that slides to the selected tab: black with white in light mode, white with
/// black in dark mode, as everything that is switched on in the app.
struct SettingsTabs: View {
    @Binding var selection: SettingsTab
    @Namespace private var namespace

    var body: some View {
        HStack(spacing: 4) {
            ForEach(SettingsTab.allCases) { tab in
                Button { selection = tab } label: {
                    label(tab)
                        .foregroundStyle(.secondary)
                        .contentShape(Rectangle())
                        .matchedGeometryEffect(id: tab, in: namespace)
                }
                .buttonStyle(.plain)
                .focusEffectDisabled()
                .accessibilityLabel(tab.title)
                .accessibilityAddTraits(selection == tab ? .isSelected : [])
            }
        }
        .overlay {
            // The names once more in the inverse color, seen only where the bubble is: they turn as its edge passes over them.
            ZStack {
                bubble.fill(Color(nsColor: AppStyle.inverseBackground)).matchedGeometryEffect(id: selection, in: namespace, isSource: false)
                HStack(spacing: 4) {
                    ForEach(SettingsTab.allCases) { label($0) }
                }
                .foregroundStyle(Color(nsColor: AppStyle.inverseText))
                .mask { bubble.matchedGeometryEffect(id: selection, in: namespace, isSource: false) }
            }
            .allowsHitTesting(false)
            .accessibilityHidden(true)
        }
    }

    private var bubble: RoundedRectangle { RoundedRectangle(cornerRadius: 12, style: .continuous) }

    private func label(_ tab: SettingsTab) -> some View {
        VStack(spacing: 2) {
            Image(systemName: tab.symbol)
                .font(.system(size: 18))
                .frame(height: 22)
            Text(tab.title)
                .font(.system(size: 11, weight: .medium))
                .lineLimit(1)
        }
        .padding(.horizontal, 9)
        .frame(minWidth: 64)
        .frame(height: 48)
    }
}

// MARK: - Parts

/// A group of rows in a rounded box, with a title over it if it has one.
struct SettingsBox<Content: View>: View {
    var title: String?
    @ViewBuilder let content: Content

    init(_ title: String? = nil, @ViewBuilder content: () -> Content) {
        self.title = title
        self.content = content()
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            if let title {
                Text(title).font(.system(size: 13, weight: .semibold)).padding(.leading, 4)
            }
            VStack(alignment: .leading, spacing: 0) {
                Group(subviews: content) { rows in
                    ForEach(rows) { row in
                        if row.id != rows.first?.id { Divider() }
                        row.padding(.vertical, 10)
                    }
                }
            }
            .padding(.horizontal, 12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(0.035)))
            .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.09)))
        }
    }
}

/// A name, with an explanation under it if it needs one, and the control at the right edge.
struct SettingsRow<Control: View>: View {
    let title: String
    var detail: String?
    @ViewBuilder let control: Control

    init(_ title: String, detail: String? = nil, @ViewBuilder control: () -> Control) {
        self.title = title
        self.detail = detail
        self.control = control()
    }

    var body: some View {
        HStack(spacing: 16) {
            VStack(alignment: .leading, spacing: 3) {
                Text(title)
                if let detail { SettingsDetail(detail) }
            }
            .accessibilityElement(children: .combine)
            Spacer(minLength: 0)
            control.fixedSize()
        }
    }
}

struct SettingsDetail: View {
    let text: String
    init(_ text: String) { self.text = text }

    var body: some View {
        Text(text)
            .font(.system(size: 11))
            .foregroundStyle(.secondary)
            .fixedSize(horizontal: false, vertical: true)
    }
}

/// A checkbox in the app's black and white, as the system's would take the user's accent color.
struct SettingsToggleStyle: ToggleStyle {
    var detail: String?
    @Environment(\.isEnabled) private var isEnabled

    func makeBody(configuration: Configuration) -> some View {
        Button { configuration.isOn.toggle() } label: {
            HStack(alignment: .top, spacing: 10) {
                RoundedRectangle(cornerRadius: 4.5, style: .continuous)
                    .fill(configuration.isOn ? Color(nsColor: AppStyle.inverseBackground) : Color.primary.opacity(0.1))
                    .strokeBorder(Color.primary.opacity(configuration.isOn ? 0 : 0.2))
                    .overlay {
                        if configuration.isOn {
                            Image(systemName: "checkmark")
                                .font(.system(size: 9.5, weight: .bold))
                                .foregroundStyle(Color(nsColor: AppStyle.inverseText))
                        }
                    }
                    .frame(width: 16, height: 16)
                VStack(alignment: .leading, spacing: 3) {
                    configuration.label
                    if let detail { SettingsDetail(detail) }
                }
                Spacer(minLength: 0)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .opacity(isEnabled ? 1 : 0.4)
        .accessibilityRepresentation {
            Toggle(isOn: configuration.$isOn) { configuration.label }.accessibilityHint(detail ?? "")
        }
    }
}

// MARK: - Tabs

struct EditorSettings: View {
    @AppStorage("editorTheme") private var themeID = EditorTheme.classic.id
    @AppStorage("editorFontSize") private var fontSize = ContentView.defaultFontSize
    @AppStorage("focusMode") private var focusMode = false
    @StateObject private var hasRecents = Kept(!NSDocumentController.shared.recentDocumentURLs.isEmpty)

    /// Zooming in the text can leave a size between two whole ones.
    private var sizes: [Double] {
        let whole = Array(stride(from: ContentView.fontSizes.lowerBound, through: ContentView.fontSizes.upperBound, by: 1))
        return whole.contains(fontSize) ? whole : (whole + [fontSize]).sorted()
    }

    private var isDefault: Bool { themeID == EditorTheme.classic.id && fontSize == ContentView.defaultFontSize && !focusMode }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            SettingsBox {
                SettingsRow(L("Megjelenés")) {
                    Picker(L("Megjelenés"), selection: $themeID) {
                        ForEach(EditorTheme.all) { Text($0.displayName).tag($0.id) }
                    }
                    .labelsHidden()
                }
                SettingsRow(L("Betűméret")) {
                    Picker(L("Betűméret"), selection: $fontSize) {
                        ForEach(sizes, id: \.self) { Text($0.formatted() + " pt").tag($0) }
                    }
                    .labelsHidden()
                }
                Toggle(L("Fókusz mód"), isOn: $focusMode)
                    .toggleStyle(SettingsToggleStyle(detail: L("Csak az épp írt bekezdés éles, a gépelt sor a nézet közepén marad.")))
            }
            SettingsBox {
                SettingsRow(L("Legutóbbi forgatókönyvek"), detail: L("A fájlokat nem törli.")) {
                    Button(L("Lista törlése")) {
                        NSDocumentController.shared.clearRecentDocuments(nil)
                        NotificationCenter.default.post(name: .recentsCleared, object: nil)
                        hasRecents.value = false
                    }
                    .buttonStyle(SecondaryButtonStyle())
                    .disabled(!hasRecents.value)
                }
                SettingsRow(L("A szerkesztő beállításai")) {
                    Button(L("Alaphelyzet")) {
                        themeID = EditorTheme.classic.id
                        fontSize = ContentView.defaultFontSize
                        focusMode = false
                    }
                    .buttonStyle(SecondaryButtonStyle())
                    .disabled(isDefault)
                }
            }
        }
        // The window stays around while closed, and files may have been opened since.
        .onReceive(NotificationCenter.default.publisher(for: NSWindow.didBecomeKeyNotification)) { _ in
            hasRecents.value = !NSDocumentController.shared.recentDocumentURLs.isEmpty
        }
    }
}

struct PageSettings: View {
    @AppStorage("pageFormat") private var pageFormat = PageFormat.a4.name
    @AppStorage(PrintOptions.numberingKey) private var pageNumbering = PrintOptions.Numbering.fromSecond.rawValue
    @AppStorage(PrintOptions.headerKey) private var printHeader = false

    private var isDefault: Bool {
        pageFormat == PageFormat.a4.name && pageNumbering == PrintOptions.Numbering.fromSecond.rawValue && !printHeader
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            VStack(alignment: .leading, spacing: 8) {
                SettingsBox {
                    SettingsRow(L("Oldalméret")) {
                        Picker(L("Oldalméret"), selection: $pageFormat) {
                            Text(PageFormat.a4.name).tag(PageFormat.a4.name)
                            Text(PageFormat.letter.name).tag(PageFormat.letter.name)
                        }
                        .labelsHidden()
                    }
                    SettingsRow(L("Oldalszámok")) {
                        Picker(L("Oldalszámok"), selection: $pageNumbering) {
                            Text(L("Nincs")).tag(PrintOptions.Numbering.none.rawValue)
                            Text(L("A második oldaltól")).tag(PrintOptions.Numbering.fromSecond.rawValue)
                            Text(L("Minden oldalon")).tag(PrintOptions.Numbering.all.rawValue)
                        }
                        .labelsHidden()
                    }
                    Toggle(L("Dokumentumnév a lapok tetején"), isOn: $printHeader).toggleStyle(SettingsToggleStyle())
                }
                SettingsDetail(L("Az előnézetre, a PDF-re és a nyomtatásra érvényes.")).padding(.leading, 4)
            }
            SettingsBox {
                SettingsRow(L("Az oldalak beállításai")) {
                    Button(L("Alaphelyzet")) {
                        pageFormat = PageFormat.a4.name
                        pageNumbering = PrintOptions.Numbering.fromSecond.rawValue
                        printHeader = false
                    }
                    .buttonStyle(SecondaryButtonStyle())
                    .disabled(isDefault)
                }
            }
        }
    }
}

struct AssistantSettings: View {
    @AppStorage(MCPSocket.enabledKey) private var isEnabled = false
    @StateObject private var isCopied = Kept(false)

    /// What goes into the assistant's list of servers.
    static func configuration(program: String) -> String {
        let quoted = (try? JSONSerialization.data(withJSONObject: [program], options: .withoutEscapingSlashes)).map { String(decoding: $0.dropFirst().dropLast(), as: UTF8.self) } ?? ""
        return "\"scripter\": {\n  \"command\": \(quoted),\n  \"args\": [\"\(MCPBridge.argument)\"]\n}"
    }

    private var configuration: String { Self.configuration(program: Bundle.main.executablePath ?? "") }

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            SettingsBox {
                Toggle(L("MI-asszisztensek használhatják a Scriptert"), isOn: $isEnabled)
                    .toggleStyle(SettingsToggleStyle(detail: L("Az MCP-n (Model Context Protocol) kapcsolódó asszisztens, például a Claude, olvashatja és szerkesztheti a megnyitott forgatókönyveket, pillanatképeket menthet és állíthat vissza, valamint képet kérhet az oldalakról. A kapcsolat csak ezen a Macen fut, minden szerkesztés visszavonható. Az asszisztens alkalmazása a kéréseiddel együtt elküldheti ezeket a saját szolgáltatójának.")))
            }
            SettingsBox(L("Beállítás az asszisztensben")) {
                SettingsDetail(L("Add hozzá MCP-szerverként. A Claude Desktopban: Settings › Developer › Edit Config, az „mcpServers” részbe:"))
                HStack(alignment: .top, spacing: 12) {
                    Text(configuration)
                        .font(.system(size: 12, design: .monospaced))
                        .textSelection(.enabled)
                        .fixedSize(horizontal: false, vertical: true)
                    Spacer(minLength: 0)
                    Button(L(isCopied.value ? "Másolva" : "Másolás")) {
                        NSPasteboard.general.clearContents()
                        NSPasteboard.general.setString(configuration, forType: .string)
                        isCopied.value = true
                    }
                    .buttonStyle(SecondaryButtonStyle())
                    .fixedSize()
                    .task(id: isCopied.value) {
                        guard isCopied.value, (try? await Task.sleep(for: .seconds(2))) != nil else { return }
                        isCopied.value = false
                    }
                }
            }
            .opacity(isEnabled ? 1 : 0.4)
            .disabled(!isEnabled)
        }
        .onChange(of: isEnabled) { MCPServer.applySetting() }
    }
}

struct LanguageSettings: View {
    /// The language in use, by its own name.
    static func currentName(_ code: String = Bundle.main.preferredLocalizations.first ?? "en") -> String {
        let locale = Locale(identifier: code)
        let name = locale.localizedString(forIdentifier: code) ?? code
        return name.prefix(1).uppercased(with: locale) + name.dropFirst()
    }

    var body: some View {
        VStack(alignment: .trailing, spacing: 14) {
            SettingsBox {
                SettingsRow(L("A Scripter nyelve"), detail: L("A Scripter a rendszer nyelvét követi, ha az a 12 nyelve egyike. Ha más nyelven szeretnéd használni, a Rendszerbeállítások › Általános › Nyelv és régió › Alkalmazások részen a + gombbal külön nyelvet adhatsz neki. A Scripter a következő indításkor vált.")) {
                    Text(Self.currentName()).foregroundStyle(.secondary)
                }
            }
            Button(L("Nyelv és régió megnyitása…")) {
                NSWorkspace.shared.open(URL(string: "x-apple.systempreferences:com.apple.Localization-Settings.extension")!)
            }
            .buttonStyle(SecondaryButtonStyle())
        }
    }
}

/// How often to look for a new version, and what the updater is doing.
struct UpdateSettings: View {
    @AppStorage(Updater.Frequency.key) private var frequency = Updater.Frequency.daily
    @ObservedObject private var updater = Updater.shared

    private var detail: String {
        switch updater.phase {
        case .idle:
            guard let last = updater.lastCheck else { return L("Még nem keresett frissítést.") }
            return String(format: L("Utoljára ellenőrizve: %@"), last.formatted(date: .abbreviated, time: .shortened))
        case .checking: return L("Frissítés keresése…")
        case .upToDate: return L("Nincs új frissítés, ez a legújabb verzió.")
        case .downloading(let version, _): return String(format: L("Új verzió: %@. Letöltés…"), version.description)
        case .installing(let version): return String(format: L("Új verzió: %@. Telepítés, majd újraindítás…"), version.description)
        case .waitingForSave: return L("Mentetlen forgatókönyv van nyitva. A telepítés megvárja, hogy eldöntsd, mented-e.")
        case .ready(let version): return String(format: L("Új verzió: %@. Letöltve, telepíthető."), version.description)
        case .failed(let error): return error.message
        }
    }

    /// Nil without a bar. A mere check has none: it is over in a moment, and the window would only jump.
    private var progress: Double? {
        switch updater.phase {
        case .downloading(_, let done): return done
        case .installing, .waitingForSave: return 1
        default: return nil
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            SettingsBox {
                SettingsRow(L("Frissítések keresése"), detail: L("A háttérben letöltött új verzió csak a jóváhagyásod után települ.")) {
                    Picker(L("Frissítések keresése"), selection: $frequency) {
                        ForEach(Updater.Frequency.allCases) { Text($0.title).tag($0) }
                    }
                    .labelsHidden()
                }
                VStack(alignment: .leading, spacing: 10) {
                    SettingsRow("Scripter " + AppVersion.current.description, detail: detail) { button }
                    if let progress {
                        ProgressView(value: progress)
                            .progressViewStyle(.linear)
                            .tint(Color.primary)
                            .accessibilityLabel(detail)
                    }
                }
            }
            SettingsDetail(L("A Scripter ehhez a GitHubhoz kapcsolódik. A forgatókönyveidből semmit nem küld el.")).padding(.leading, 4)
        }
        .onChange(of: frequency) { updater.checkIfDue() }
    }

    @ViewBuilder private var button: some View {
        switch updater.phase {
        case .downloading:
            Button(L("Mégse")) { updater.cancel() }.buttonStyle(SecondaryButtonStyle())
        case .ready:
            Button(L("Telepítés")) { updater.restart() }.buttonStyle(ActiveButtonStyle())
        default:
            Button(L("Keresés most")) { updater.check(byUser: true) }.buttonStyle(SecondaryButtonStyle()).disabled(updater.isBusy)
        }
    }
}
