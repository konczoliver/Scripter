import AppKit
import PDFKit
import SwiftUI
import UniformTypeIdentifiers

public struct ScripterApp: App {
    @NSApplicationDelegateAdaptor(ScripterAppDelegate.self) private var appDelegate

    public init() {
        AppStyle.installAccentColors()
        #if DEBUG
        SelfTest.startIfRequested()
        #endif
    }

    public var body: some Scene {
        DocumentGroup(newDocument: { ScreenplayDocument() }) { file in
            ContentView(document: file.document, fileURL: file.fileURL)
                .tint(Color.primary)
        }
        .defaultSize(width: 1120, height: 800)
        // No automatic new document or Open panel at launch: the app shows its welcome window instead.
        .defaultLaunchBehavior(.suppressed)
        .commands {
            SidebarCommands()
            ToolbarCommands()
            ScriptCommands()
        }
    }
}

// MARK: - Commands

struct ScriptActions {
    var setElement: (ElementKind) -> Void
    var editTitlePage: () -> Void
    var togglePreview: () -> Void
    var exportPDF: () -> Void
    var print: () -> Void
    var zoom: (CGFloat) -> Void
    var zoomToFit: () -> Void
    var findNext: (Bool) -> Void
    var focusSearch: () -> Void
    var findAndReplace: () -> Void
    var format: (Markup) -> Void
    var lockSceneNumbers: () -> Void
    var unlockSceneNumbers: () -> Void
    var exportFinalDraft: () -> Void
    var newSnapshot: () -> Void
    var restoreViewedSnapshot: () -> Void
    var toggleDualDialogue: () -> Void
    var makePDF: () -> Data
    var refreshPreview: () -> Void
}

/// What the menus show of the frontmost script, kept up to date as the caret moves and as windows take turns in front.
@MainActor
final class FrontmostScript: ObservableObject {
    static let shared = FrontmostScript()
    @Published private(set) var dualDialogue = ScriptTools.DualDialogue(isOn: false, isAvailable: false)
    private var observer: NSObjectProtocol?

    private init() {
        observer = NotificationCenter.default.addObserver(forName: NSWindow.didBecomeKeyNotification, object: nil, queue: .main) { _ in
            MainActor.assumeIsolated { FrontmostScript.shared.refresh() }
        }
    }

    func refresh() {
        let state = ScriptWindows.frontmostController?.dualDialogue ?? ScriptTools.DualDialogue(isOn: false, isAvailable: false)
        if state != dualDialogue { dualDialogue = state }
    }
}

/// Finds the commands of the frontmost document window. Menu items act on this directly
/// rather than through SwiftUI's focused values, which go nil whenever focus leaves the scene.
@MainActor
enum ScriptWindows {
    private struct Entry {
        weak var controller: EditorController?
        let actions: ScriptActions
        weak var library: SnapshotLibrary?
        let id: String
    }
    private static var entries = [Entry]()
    private static var lastID = 0

    static func register(_ controller: EditorController, actions: ScriptActions, library: SnapshotLibrary) {
        let known = entries.first { $0.controller === controller }?.id
        if known == nil { lastID += 1 }
        entries.removeAll { $0.controller == nil || $0.controller === controller }
        entries.append(Entry(controller: controller, actions: actions, library: library, id: known ?? "script\(lastID)"))
    }

    struct OpenScript {
        let id: String
        let name: String
        let controller: EditorController
        let actions: ScriptActions
        let library: SnapshotLibrary
        var window: NSWindow? { controller.textView.window }
    }

    /// Every open screenplay, the frontmost first, those in the background tabs included.
    static var open: [OpenScript] {
        let front = NSApp.orderedWindows
        return entries.compactMap { entry -> (Int, OpenScript)? in
            guard let controller = entry.controller, let library = entry.library, let window = controller.textView.window,
                  let document = NSDocumentController.shared.document(for: window) else { return nil }
            let name = document.fileURL?.deletingPathExtension().lastPathComponent ?? document.displayName ?? ""
            return (front.firstIndex(of: window) ?? .max, OpenScript(id: entry.id, name: name, controller: controller, actions: entry.actions, library: library))
        }.sorted { $0.0 < $1.0 }.map(\.1)
    }

    static var frontmostController: EditorController? {
        NSApp.orderedWindows.lazy.filter(\.isVisible).compactMap { window in
            entries.first { $0.controller?.textView.window === window }?.controller
        }.first
    }

    static var frontmostLibrary: SnapshotLibrary? {
        NSApp.orderedWindows.lazy.filter(\.isVisible).compactMap { window in
            entries.first { $0.controller?.textView.window === window }?.library
        }.first
    }

    static var frontmost: ScriptActions? {
        for window in NSApp.orderedWindows where window.isVisible {
            if let entry = entries.first(where: { $0.controller?.textView.window === window }) {
                return window.attachedSheet == nil ? entry.actions : nil
            }
        }
        return nil
    }
}

let elementChoices: [ElementKind] = [.action, .sceneHeading, .character, .parenthetical, .dialogue, .transition]

struct ScriptCommands: Commands {
    @AppStorage("pageFormat") private var pageFormat = PageFormat.a4.name
    @AppStorage(PrintOptions.numberingKey) private var pageNumbering = PrintOptions.Numbering.fromSecond.rawValue
    @AppStorage(PrintOptions.headerKey) private var printHeader = false
    @AppStorage("editorTheme") private var themeID = EditorTheme.classic.id
    @AppStorage("focusMode") private var focusMode = false

    private var actions: ScriptActions? { ScriptWindows.frontmost }
    @ObservedObject private var frontmost = FrontmostScript.shared

    /// The Format submenu's shortcuts: the usual ones for emphasis, ⌥⌘ and a letter for the rest.
    private static func shortcut(for markup: Markup) -> KeyboardShortcut {
        switch markup {
        case .bold: return KeyboardShortcut("b")
        case .italic: return KeyboardShortcut("i")
        case .underline: return KeyboardShortcut("u")
        case .note: return KeyboardShortcut("n", modifiers: [.command, .option])
        case .boneyard: return KeyboardShortcut("k", modifiers: [.command, .option])
        case .centered: return KeyboardShortcut("c", modifiers: [.command, .option])
        }
    }

    var body: some Commands {
        CommandGroup(replacing: .appInfo) {
            Button("A Scripter névjegye") { AboutPanel.show() }
            Button("Frissítések keresése…") {
                SettingsWindow.show(.updates)
                Updater.shared.check(byUser: true)
            }
        }
        CommandGroup(replacing: .appSettings) {
            Button("Beállítások…") { SettingsWindow.show() }
                .keyboardShortcut(",")
        }
        CommandGroup(replacing: .printItem) {
            Button("Nyomtatás…") { actions?.print() }
                .keyboardShortcut("p")
        }
        CommandGroup(after: .importExport) {
            Button("Exportálás PDF-be…") { actions?.exportPDF() }
                .keyboardShortcut("e", modifiers: [.command, .shift])
            Button("Exportálás Final Draft formátumba…") { actions?.exportFinalDraft() }
        }
        CommandGroup(after: .pasteboard) {
            Divider()
            Menu("Formázás") {
                ForEach(Markup.allCases, id: \.self) { markup in
                    Button(markup.displayName) { actions?.format(markup) }
                        .keyboardShortcut(Self.shortcut(for: markup))
                    if markup == .underline { Divider() }
                }
            }
        }
        CommandGroup(after: .sidebar) {
            Toggle("Fókusz mód", isOn: $focusMode)
                .keyboardShortcut("f", modifiers: [.command, .shift])
            Divider()
            Button("Nagyítás") { actions?.zoom(1) }
                .keyboardShortcut("+")
            Button("Kicsinyítés") { actions?.zoom(-1) }
                .keyboardShortcut("-")
            Button("Alapméret") { actions?.zoomToFit() }
                .keyboardShortcut("0")
            Divider()
            Picker("Megjelenés", selection: $themeID) {
                ForEach(EditorTheme.all) { theme in
                    Text(theme.displayName).tag(theme.id)
                }
            }
        }
        CommandMenu("Forgatókönyv") {
            ForEach(Array(elementChoices.enumerated()), id: \.offset) { index, kind in
                Button(kind.displayName) { actions?.setElement(kind) }
                    .keyboardShortcut(KeyEquivalent(Character(String(index + 1))), modifiers: .command)
            }
            Divider()
            Toggle("Kettős párbeszéd", isOn: Binding(get: { frontmost.dualDialogue.isOn }, set: { _ in actions?.toggleDualDialogue() }))
                .keyboardShortcut("d", modifiers: [.command, .shift])
                .disabled(!frontmost.dualDialogue.isAvailable)
            Divider()
            Button("Címlap…") { actions?.editTitlePage() }
                .keyboardShortcut("t", modifiers: [.command, .shift])
            Button("Előnézet be/ki") { actions?.togglePreview() }
                .keyboardShortcut("r", modifiers: [.command, .shift])
            Picker("Oldalméret", selection: $pageFormat) {
                Text(PageFormat.a4.name).tag(PageFormat.a4.name)
                Text(PageFormat.letter.name).tag(PageFormat.letter.name)
            }
            Picker("Oldalszámok", selection: $pageNumbering) {
                Text("Nincs").tag(PrintOptions.Numbering.none.rawValue)
                Text("A második oldaltól").tag(PrintOptions.Numbering.fromSecond.rawValue)
                Text("Minden oldalon").tag(PrintOptions.Numbering.all.rawValue)
            }
            Toggle("Dokumentumnév a lapok tetején", isOn: $printHeader)
            Divider()
            Button("Jelenetszámok rögzítése") { actions?.lockSceneNumbers() }
            Button("Rögzített jelenetszámok törlése") { actions?.unlockSceneNumbers() }
            Divider()
            Button("Új pillanatkép…") { actions?.newSnapshot() }
                .keyboardShortcut("s", modifiers: [.command, .option])
            Button("Visszaállítás a megnyitott pillanatképből…") { actions?.restoreViewedSnapshot() }
            Divider()
            Button("Keresés…") { actions?.focusSearch() }
                .keyboardShortcut("f")
            Button("Keresés és csere…") { actions?.findAndReplace() }
                .keyboardShortcut("f", modifiers: [.command, .option])
            Button("Következő találat") { actions?.findNext(true) }
                .keyboardShortcut("g")
            Button("Előző találat") { actions?.findNext(false) }
                .keyboardShortcut("g", modifiers: [.command, .shift])
        }
        CommandGroup(replacing: .help) {
            Button("Scripter súgó") { HelpWindow.show() }
                .keyboardShortcut("?")
            Button("Mintaforgatókönyv megnyitása") { SampleScript.open() }
        }
    }
}

enum SampleScript {
    static let hungarianText = """
    Title: Határidő
    Credit: írta
    Author: Minta Szerző
    Draft date: 2026. november

    # Első felvonás

    = Anna forgatókönyvet írna. Bence ehelyett forgatókönyvíró programot.

    /*
    Az eredeti nyitány: helikopteres felvétel a város fölött.
    Kihúzva, mert nincs rá pénz. És helikopter sincs.
    */

    KÜLSŐ. PANELHÁZ ERKÉLYE - HAJNAL

    Szürke hajnal. **ANNA** (34) egy bögre kihűlt kávé fölött mered a laptopjára. A képernyőn egyetlen szó: *Cím.*

    Bentről billentyűzetkopogás hallatszik. Gyors, lelkes, kitartó.

    ANNA
    (befelé kiabál)
    Bence! Hány óra van?

    BENCE (O.S.)
    Mindjárt kész vagyok!

    ANNA
    Nem azt kérdeztem.

    BELSŐ. NAPPALI - FOLYTATÓLAG

    **BENCE** (38) három monitor előtt ül, mindegyiken kód. Az asztalon pizzásdoboz, rajta egy cetli: _ANNA FORGATÓKÖNYVE – SEGÍTENI!!!_

    BENCE
    Nézd! Ha beírod, hogy BELSŐ, magától tudja, hogy jelenet.

    ANNA
    És azt is magától tudja, mi történik benne?

    BENCE
    (sértődötten)
    Az a te részed.

    Anna leül mellé. Nézi a képernyőt. Aztán Bencét. Aztán megint a képernyőt.

    ANNA
    Holnap reggel nyolcig le kell adnom. Megígérted, hogy segítesz.

    BENCE
    Segítek! Írok neked egy programot, amiben tíz perc alatt megírod.

    ANNA
    Tavaly is írtál egy programot. A bevásárlólistához.

    BENCE
    És működik.

    ANNA
    Kenyér helyett háromszáz csavart rendelt.

    BENCE
    Az egy *funkció* volt.

    [[Itt hosszabb csend. Ha kell, a jelenet ketté is vágható.]]

    ANNA
    Nem programot kérek! Egy embert, aki leül mellém, és velem gondolkodik!

    BENCE ^
    Nem kell gondolkodni! A program gondolkodik helyetted, neked csak gépelni kell!

    Csend. Mindketten hallották, mit mondott a másik.

    ANNA
    Ezt most nem mondtad.

    BENCE
    (halkan)
    De. Sajnos mondtam.

    > VÁGÁS:

    .EMLÉKKÉP - EGYETEMI KOLLÉGIUM - ÉJSZAKA

    A fiatal Anna és a fiatal Bence egy emeletes ágy alsó szintjén. Bence gitározik. Rosszul.

    ~Ha te megírod a filmet,
    ~én megírom hozzá a gépet,
    ~és ha egyszer kész leszünk,
    ~Cannes-ba is elmegyünk.

    ANNA
    Ez nem rímel.

    BENCE
    Majd a gép kijavítja.

    ÁTTŰNÉS:

    ===

    # Második felvonás

    = Éjfél után a program elkészül. A forgatókönyv nem.

    BELSŐ. NAPPALI - ÉJFÉL

    Anna egyedül gépel. Bence a kanapén alszik, az ölében billentyűzet.

    !CSEND.

    Anna beír egy jelenetcímet. A program magától nagybetűsít, magától behúz, magától a helyére tesz mindent.

    ANNA
    (suttogva)
    Jó. Ez tényleg ügyes.

    Rezeg a telefon. Anna kihangosítja.

    @Fesztiválos Kati (V.O.)
    Anna, drágám, csak emlékeztetlek: reggel nyolc. Nem nyolc óra öt. És PDF-ben, ne abban a furcsa formátumban, amit tavaly küldtél.

    Anna leteszi. Bence felül.

    BENCE
    PDF-be is exportál! Meg Final Draftba. Oldalszámot is tesz rá.

    ANNA
    Bence. Nincs mit exportálni. Egy oldalam van.

    BENCE
    Egy *szép* oldalad van.

    Anna lecsukja a laptopot. Nem dühösen, csak fáradtan. Az rosszabb.

    BELSŐ. NAPPALI - HAJNALI NÉGY

    Anna a kanapén alszik. Bence a laptop előtt ül. Nem kódol: *ír*. Lassan, sokat töröl.

    BENCE
    (magának)
    Belső. Nappali. Hajnali négy.

    Megáll. Ránéz Annára. Aztán gépel tovább.

    BELSŐ. NAPPALI - REGGEL 7:52

    Napfény. Anna felriad. A laptop nyitva, rajta egy kész forgatókönyv. A címlapon: **HATÁRIDŐ**, írta Anna és Bence.

    ANNA
    Te... megírtad?

    BENCE
    Ketten írtuk. Te egész éjjel kiabáltál, én leírtam.

    Anna görget. Jelenetek, párbeszédek, még egy dal is. Aztán az utolsó oldal.

    Megdermed.

    ANNA
    Bence. Mi ez az utolsó jelenet?

    BENCE
    Milyen utolsó jelenet? Én csak a hatodikig jutottam.

    Anna lassan felé fordítja a képernyőt. Az utolsó sor, amit egyikük sem írt:

    > ANNA MEGNYOMJA AZ EXPORTÁLÁST. <

    A kurzor villog. Aztán magától lép egy sort lejjebb, és gépelni kezd.

    Az óra: 7:59. Anna ujja a billentyű fölött.

    > FOLYTATÁSA KÖVETKEZIK <

    """

    static let englishText = """
    Title: Deadline
    Credit: written by
    Author: Sample Author
    Draft date: November 2026

    # Act One

    = Anna wants to write a screenplay. Ben writes a screenwriting app instead.

    /*
    The original opening: a helicopter shot over the city.
    Cut, because there is no money for it. Or a helicopter.
    */

    EXT. APARTMENT BALCONY - DAWN

    Grey dawn. **ANNA** (34) stares at her laptop over a mug of cold coffee. On the screen, a single word: *Title.*

    From inside, the sound of typing. Fast, eager, relentless.

    ANNA
    (calling inside)
    Ben! What time is it?

    BEN (O.S.)
    Almost done!

    ANNA
    That's not what I asked.

    INT. LIVING ROOM - CONTINUOUS

    **BEN** (38) sits in front of three monitors, code on every one. On the desk, a pizza box with a sticky note: _ANNA'S SCREENPLAY – HELP!!!_

    BEN
    Look! Type INT and it knows it's a scene.

    ANNA
    Does it also know what happens in it?

    BEN
    (offended)
    That's your part.

    Anna sits down beside him. Looks at the screen. Then at Ben. Then at the screen again.

    ANNA
    It's due tomorrow at eight. You promised you'd help.

    BEN
    I am helping! I'm writing you an app you can write it in, in ten minutes.

    ANNA
    You wrote me an app last year. For the shopping list.

    BEN
    And it works.

    ANNA
    It ordered three hundred screws instead of bread.

    BEN
    That was a *feature*.

    [[A longer silence here. The scene can be split if needed.]]

    ANNA
    I don't want an app! I want someone to sit next to me and think with me!

    BEN ^
    You don't need to think! The app thinks for you, all you have to do is type!

    Silence. They both heard what the other one said.

    ANNA
    You did not just say that.

    BEN
    (quietly)
    I did. Sorry.

    > CUT TO:

    .FLASHBACK - COLLEGE DORM - NIGHT

    Young Anna and young Ben on the bottom bunk. Ben plays the guitar. Badly.

    ~If you will write the movie,
    ~I'll build the thing to write it,
    ~and when we both are done,
    ~to Cannes we'll take a ride.

    ANNA
    That doesn't rhyme.

    BEN
    The app will fix it.

    DISSOLVE TO:

    ===

    # Act Two

    = After midnight the app is finished. The screenplay is not.

    INT. LIVING ROOM - MIDNIGHT

    Anna types alone. Ben sleeps on the couch, a keyboard in his lap.

    !SILENCE.

    Anna types a scene heading. The app capitalizes it, indents it, puts everything in its place by itself.

    ANNA
    (whispering)
    Okay. That is actually clever.

    The phone buzzes. Anna puts it on speaker.

    @Festival Kate (V.O.)
    Anna, darling, just a reminder: eight in the morning. Not five past. And as a PDF, not in that strange format you sent last year.

    Anna hangs up. Ben sits up.

    BEN
    It exports to PDF! And Final Draft. It even adds page numbers.

    ANNA
    Ben. There's nothing to export. I have one page.

    BEN
    One *beautiful* page.

    Anna closes the laptop. Not angrily, just tired. Which is worse.

    INT. LIVING ROOM - 4 A.M.

    Anna sleeps on the couch. Ben sits at the laptop. He is not coding: he is *writing*. Slowly, deleting a lot.

    BEN
    (to himself)
    Interior. Living room. Four a.m.

    He stops. Looks at Anna. Then keeps typing.

    INT. LIVING ROOM - MORNING, 7:52

    Sunlight. Anna wakes with a start. The laptop is open on a finished screenplay. On the title page: **DEADLINE**, written by Anna and Ben.

    ANNA
    You... wrote it?

    BEN
    We wrote it. You shouted all night, I wrote it down.

    Anna scrolls. Scenes, dialogue, even a song. Then the last page.

    She freezes.

    ANNA
    Ben. What is this last scene?

    BEN
    What last scene? I only got as far as the sixth.

    Anna slowly turns the screen toward him. The last line, which neither of them wrote:

    > ANNA PRESSES EXPORT. <

    The cursor blinks. Then it moves down a line by itself, and starts typing.

    The clock: 7:59. Anna's finger above the key.

    > TO BE CONTINUED <

    """

    /// Hungarian for a Hungarian system, English for everyone else.
    static var text: String {
        Bundle.main.preferredLocalizations.first == "hu" ? hungarianText : englishText
    }

    static var url: URL { FileManager.default.temporaryDirectory.appendingPathComponent(L("Minta") + ".fountain") }

    @MainActor private static var closeObserver: NSObjectProtocol?

    /// The sample can be edited and saved like any script, but only until it is closed: it is put back at
    /// launch and after every closed window, so the recent files and the last session find it as new, too.
    @MainActor
    static func keepRestored() {
        guard closeObserver == nil else { return }
        restoreIfChanged()
        closeObserver = NotificationCenter.default.addObserver(forName: NSWindow.willCloseNotification, object: nil, queue: .main) { _ in
            // The document is still open at this point, and leaves the list soon after.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.5) { MainActor.assumeIsolated { restoreIfChanged() } }
        }
    }

    /// Never under an open window, whose document would find its file changed by someone else.
    @MainActor
    private static var isOpen: Bool {
        let path = url.resolvingSymlinksInPath().path
        return NSDocumentController.shared.documents.contains { $0.fileURL?.resolvingSymlinksInPath().path == path }
    }

    @MainActor
    private static func restoreIfChanged() {
        guard let saved = try? Data(contentsOf: url), !isOpen, saved != Data(text.utf8) else { return }
        try? text.write(to: url, atomically: true, encoding: .utf8)
    }

    @MainActor
    static func open() {
        let url = url
        do {
            if !isOpen { try text.write(to: url, atomically: true, encoding: .utf8) }
        } catch {
            NSAlert(error: error).runModal()
            return
        }
        NSDocumentController.shared.openDocument(withContentsOf: url, display: true) { _, _, error in
            if let error { NSAlert(error: error).runModal() }
        }
    }
}

// MARK: - Main view

/// Plain ObservableObject state: the Command Line Tools ship without the plugin behind SwiftUI's `@State` macro.
enum SnapshotSheetRequest: Identifiable {
    case create
    case rename(ScriptSnapshot)
    case restore(ScriptSnapshot)
    case delete(ScriptSnapshot)

    var id: String {
        switch self {
        case .create: return "create"
        case let .rename(snapshot): return "rename-\(snapshot.id)"
        case let .restore(snapshot): return "restore-\(snapshot.id)"
        case let .delete(snapshot): return "delete-\(snapshot.id)"
        }
    }
}

final class ContentViewState: ObservableObject {
    @Published var previewData: Data?
    @Published var editingTitlePage: TitlePage?
    @Published var sidebarTab = 0
    @Published var searchText = ""
    weak var searchField: NSTextField?
    var didLoadDocument = false
    /// The user opened the field, or is typing in it.
    @Published var searchOpen = false
    @Published var searchWantsFocus = false
    @Published var searchExpanded = true
    @Published var searchHasRoom = true
    /// The three zoom buttons as one, opening into a bubble, when the toolbar is short of room.
    @Published var zoomCompact = false
    @Published var zoomBubble = false
    @Published var hiddenToolbarItems = Set<String>()
    @Published var detailWidth: CGFloat = 1000
    @Published var columnVisibility = NavigationSplitViewVisibility.automatic
    /// See ToolbarLayout for why each window has its own.
    let toolbarID = "scripter.main." + UUID().uuidString
    @Published var viewedSnapshot: ScriptSnapshot?
    /// The snapshot the PDF's revision marks compare with, for this session.
    @Published var revisionBaseID: UUID?
    @Published var snapshotSheet: SnapshotSheetRequest?
}

struct ContentView: View {
    let document: ScreenplayDocument
    let fileURL: URL?

    @ObservedObject private var library: SnapshotLibrary
    @StateObject private var viewer = SnapshotViewer()
    @StateObject private var controller = EditorController()
    @AppStorage("pageFormat") private var pageFormat = PageFormat.a4.name
    @AppStorage(PrintOptions.numberingKey) private var pageNumbering = PrintOptions.Numbering.fromSecond.rawValue
    @AppStorage(PrintOptions.headerKey) private var printHeader = false
    @AppStorage("editorTheme") private var themeID = EditorTheme.classic.id
    static let defaultFontSize = 14.0
    static let fontSizes = 10.0...28.0
    private static let smartZoomTextFactor = 1.5
    static let minimumDetailHeight: CGFloat = 460
    @AppStorage("editorFontSize") private var fontSize = ContentView.defaultFontSize
    @StateObject private var ui = ContentViewState()
    @StateObject private var pdf = PDFPreviewController()
    @StateObject private var fullScreen = FullScreenHeader()
    @AppStorage("focusMode") private var focusMode = false

    init(document: ScreenplayDocument, fileURL: URL?) {
        self.document = document
        self.fileURL = fileURL
        library = document.library
    }

    private var actions: ScriptActions {
        ScriptActions(
            setElement: { kind in controller.setCurrentElement(kind) },
            editTitlePage: { ui.editingTitlePage = TitlePage.parse(controller.text) },
            togglePreview: togglePreview,
            exportPDF: exportPDF,
            print: printScript,
            zoom: zoom,
            zoomToFit: resetZoom,
            findNext: { forward in controller.findNext(forward: forward) },
            focusSearch: focusSearch,
            findAndReplace: findAndReplace,
            format: { controller.format($0) },
            lockSceneNumbers: { controller.setSceneNumbersLocked(true) },
            unlockSceneNumbers: { controller.setSceneNumbersLocked(false) },
            exportFinalDraft: exportFinalDraft,
            newSnapshot: { ui.snapshotSheet = .create },
            restoreViewedSnapshot: { ui.viewedSnapshot.map { ui.snapshotSheet = .restore($0) } },
            toggleDualDialogue: { controller.toggleDualDialogue() },
            makePDF: makePDF,
            refreshPreview: { if ui.previewData != nil { ui.previewData = makePDF() } }
        )
    }

    var body: some View {
        // Animated here: the menu command and its shortcut open the sidebar without it, unlike the toolbar button.
        NavigationSplitView(columnVisibility: $ui.columnVisibility.animation()) {
            sidebar
                // Down with the toolbar when the menu bar comes down in full screen, clear of the sidebar button.
                .offset(y: fullScreen.drop)
                .navigationSplitViewColumnWidth(min: 200, ideal: 270, max: 400)
        } detail: {
            VStack(spacing: 0) {
                ZStack {
                    EditorView(controller: controller, document: document)
                    if controller.isEmpty && !isCoveringEditor { emptyHint }
                    if let previewData = ui.previewData {
                        PDFPreview(controller: pdf, data: previewData)
                    }
                    snapshotView
                    if controller.hasOccurrenceMode && !isCoveringEditor { occurrenceBar }
                    statusBubbles
                }
            }
            .background(Color(nsColor: EditorTheme.named(themeID).desk).ignoresSafeArea())
            .overlay(alignment: .top) {
                if fullScreen.isFullScreen {
                    // Behind the toolbar, and lower with it when the menu bar comes down.
                    FullScreenHeaderHost(band: fullScreen.band)
                        .frame(height: (fullScreen.restingBottom ?? 52) + FullScreenHeaderBand.maxDrop)
                        .ignoresSafeArea(edges: .top)
                        .allowsHitTesting(false)
                }
            }
            .frame(minWidth: ToolbarFit.minimumDetailWidth(sidebarShown: ui.columnVisibility != .detailOnly),
                   minHeight: ContentView.minimumDetailHeight)
            .onGeometryChange(for: CGFloat.self, of: { $0.size.width }) { ui.detailWidth = $0 }
        }
        .toolbar(id: ui.toolbarID) { toolbar }
        // The paper color reaches up behind the toolbar of the editor column only, so the sidebar runs to the top.
        .toolbarBackgroundVisibility(.hidden, for: .windowToolbar)
        .onChange(of: ui.detailWidth) { updateToolbarFit() }
        .onChange(of: ui.columnVisibility) { updateToolbarFit() }
        .onChange(of: ui.searchOpen) { updateToolbarFit() }
        .onChange(of: ui.searchText.isEmpty) { updateToolbarFit() }
        .onChange(of: ui.searchText) { _, text in
            guard text != (controller.searchQuery ?? "") else { return }
            if !text.isEmpty, ui.previewData != nil { togglePreview() }
            if !text.isEmpty { ui.viewedSnapshot = nil }
            controller.search(text)
        }
        .onChange(of: controller.searchQuery) { _, query in
            // A character selection or Esc in the text ended the search.
            if query == nil, !ui.searchText.isEmpty { ui.searchText = "" }
        }
        .sheet(isPresented: Binding(get: { ui.editingTitlePage != nil }, set: { if !$0 { ui.editingTitlePage = nil } })) {
            TitlePageSheet(page: ui.editingTitlePage ?? TitlePage()) { page in
                controller.replaceAll(with: page.applied(to: controller.text))
                if ui.previewData != nil { ui.previewData = makePDF() }
            }
            .tint(Color.primary)
        }
        .sheet(item: $ui.snapshotSheet) { request in
            snapshotSheet(for: request).tint(Color.primary)
        }
        .onChange(of: pageFormat) { _, name in
            controller.pageFormat = .named(name)
            if ui.previewData != nil { ui.previewData = makePDF() }
        }
        .onChange(of: pageNumbering) { if ui.previewData != nil { ui.previewData = makePDF() } }
        .onChange(of: printHeader) { if ui.previewData != nil { ui.previewData = makePDF() } }
        .onChange(of: themeID) { _, id in applyTheme(id) }
        .onChange(of: focusMode) { _, on in controller.setFocusMode(on) }
        .onChange(of: ui.revisionBaseID) {
            if ui.previewData != nil { ui.previewData = makePDF() }
        }
        .onChange(of: fontSize) { _, size in
            controller.setFontSize(size)
            viewer.setFontSize(size)
        }
        .onChange(of: ui.sidebarTab) { _, tab in
            if tab != 1, controller.selectedCharacter != nil { controller.selectCharacter(nil) }
            if tab != 2 { ui.viewedSnapshot = nil }
        }
        .onAppear {
            // Here rather than where the editor view is made: loading publishes the outline and the
            // statistics, which SwiftUI does not allow during a view update.
            if !ui.didLoadDocument {
                ui.didLoadDocument = true
                controller.load(document.text)
            }
            controller.pageFormat = .named(pageFormat)
            controller.setFontSize(fontSize)
            viewer.setFontSize(fontSize)
            applyTheme(themeID)
            ToolbarLayout.adopt(in: controller.textView)
            updateToolbarFit()
            DispatchQueue.main.async { controller.textView.window.map(fullScreen.attach) }
            WelcomeWindow.close()
            Session.record()
            ScriptWindows.register(controller, actions: actions, library: library)
            controller.onFindRequest = focusSearch
            controller.textView.onPinch = zoom
            viewer.textView.onPinch = zoom
            controller.textView.onSmartZoom = smartZoomText
            controller.textView.onFormat = { controller.format($0) }
            controller.textView.onDualDialogue = { controller.toggleDualDialogue() }
            controller.textView.dualDialogueState = { controller.dualDialogue }
            controller.setFocusMode(focusMode)
            viewer.textView.onSmartZoom = smartZoomText
            if fileURL != nil { closeUntouchedUntitledDocuments() }
        }
    }

    private var isCoveringEditor: Bool { ui.previewData != nil || ui.viewedSnapshot != nil }

    private var sidebar: some View {
        Group {
            switch ui.sidebarTab {
            case 0: sceneList
            case 1: characterList
            default: snapshotList
            }
        }
        .safeAreaInset(edge: .top, spacing: 0) {
            GlassTabs(titles: ["Jelenetek", "Szereplők", "Változatok"], selection: $ui.sidebarTab)
                .padding(.horizontal, 10)
                .padding(.bottom, 8)
        }
    }

    @ViewBuilder
    private var sceneList: some View {
        if controller.scenes.isEmpty {
            placeholder("Még nincs jelenet", "Írj egy sort így: BELSŐ. LAKÁS - NAPPAL")
        } else {
            List {
                // Notes before the first scene, as on a title page.
                ForEach(notes(before: controller.scenes.first?.location ?? .max)) { noteRow($0) }
                ForEach(controller.scenes) { scene in
                    VStack(alignment: .leading, spacing: 4) {
                        sceneRow(scene)
                            .selectableRow(controller.currentSceneID == scene.id)
                            .onTapGesture { goToScene(scene) }
                        ForEach(notes(in: scene)) { noteRow($0) }
                    }
                }
                .onMove { offsets, destination in controller.moveScenes(from: offsets, to: destination) }
            }
            .listStyle(.sidebar)
        }
    }

    private func notes(before location: Int) -> [NoteInfo] {
        controller.notes.filter { $0.location < location }
    }

    /// The notes from a scene's heading up to the next scene.
    private func notes(in scene: SceneInfo) -> [NoteInfo] {
        let next = controller.scenes.first { $0.location > scene.location }?.location ?? .max
        return controller.notes.filter { $0.location >= scene.location && $0.location < next }
    }

    private func noteRow(_ note: NoteInfo) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 6) {
            Image(systemName: "note.text").font(.caption2).foregroundStyle(.secondary)
            Text(note.text).font(.caption).foregroundStyle(.secondary).lineLimit(2)
            Spacer(minLength: 0)
        }
        .padding(.leading, 26)
        .contentShape(Rectangle())
        .onTapGesture {
            if ui.previewData != nil { togglePreview() }
            controller.reveal(location: note.location)
        }
    }

    private func goToScene(_ scene: SceneInfo) {
        controller.reveal(scene: scene)
        if ui.previewData != nil, let position = controller.pdfPosition(of: scene) {
            pdf.go(toPage: position.page, y: position.y)
        }
    }

    @ViewBuilder
    private var characterList: some View {
        if controller.characters.isEmpty {
            placeholder("Még nincs szereplő", "Egy csupa nagybetűs név új sorban, alatta a szövege")
        } else {
            ScrollViewReader { proxy in
                List {
                    ForEach(controller.characters) { character in
                        characterRow(character)
                        if controller.selectedCharacter == character.name {
                            ForEach(Array(controller.occurrences.enumerated()), id: \.element.id) { index, occurrence in
                                occurrenceRow(occurrence, index: index)
                                    .id(occurrence.id)
                            }
                        }
                    }
                }
                .listStyle(.sidebar)
                .onChange(of: controller.currentOccurrence) { _, index in
                    guard let index, controller.occurrences.indices.contains(index) else { return }
                    proxy.scrollTo(controller.occurrences[index].id)
                }
            }
        }
    }

    // MARK: Snapshots

    @ViewBuilder
    private var snapshotList: some View {
        VStack(spacing: 0) {
            Button { ui.snapshotSheet = .create } label: {
                Label("Új pillanatkép", systemImage: "camera")
                    .frame(maxWidth: .infinity)
            }
            .buttonStyle(.glass)
            .help("A jelenlegi szöveg mentése (⌥⌘S)")
            .padding(.horizontal, 10)
            .padding(.bottom, 6)

            if library.items.isEmpty {
                placeholder("Még nincs pillanatkép", "A pillanatképek a forgatókönyv fájljában tárolódnak")
            } else {
                List(library.items) { snapshot in
                    snapshotRow(snapshot)
                        .selectableRow(ui.viewedSnapshot?.id == snapshot.id)
                        .onTapGesture { toggleViewing(snapshot) }
                        .contextMenu {
                            Button("Visszaállítás…") { ui.snapshotSheet = .restore(snapshot) }
                            Button("Átnevezés…") { ui.snapshotSheet = .rename(snapshot) }
                            Toggle("Változások jelölése ehhez képest", isOn: Binding(
                                get: { ui.revisionBaseID == snapshot.id },
                                set: { ui.revisionBaseID = $0 ? snapshot.id : nil }))
                            Divider()
                            Button("Törlés…", role: .destructive) { ui.snapshotSheet = .delete(snapshot) }
                        }
                }
                .listStyle(.sidebar)
            }
        }
    }

    private func snapshotRow(_ snapshot: ScriptSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 4) {
                Text(snapshot.name).font(.callout.weight(.medium)).lineLimit(2)
                if ui.revisionBaseID == snapshot.id {
                    Image(systemName: "asterisk")
                        .font(.caption.weight(.bold))
                        .help("A PDF csillaggal jelöli az ehhez képest változott sorokat")
                }
            }
            Text(Self.dateText(snapshot.date) + " · " + countText(snapshot.wordCount, "szó"))
                .font(.caption)
                .foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    private static func dateText(_ date: Date) -> String {
        date.formatted(Date.FormatStyle(date: .abbreviated, time: .shortened).locale(.current))
    }

    private func toggleViewing(_ snapshot: ScriptSnapshot) {
        if ui.viewedSnapshot?.id == snapshot.id {
            closeSnapshot()
            return
        }
        if ui.previewData != nil { togglePreview() }
        viewer.show(snapshot.text)
        ui.viewedSnapshot = snapshot
    }

    private func closeSnapshot() {
        ui.viewedSnapshot = nil
        controller.textView.window?.makeFirstResponder(controller.textView)
    }

    /// Stays in the hierarchy while hidden, so the text view is sized like the editor from the start.
    /// Added on demand it came up shifted, with the top of the text cut off.
    private var snapshotView: some View {
        VStack(spacing: 0) {
            if let snapshot = ui.viewedSnapshot { snapshotHeader(snapshot) }
            SnapshotTextView(viewer: viewer, isActive: ui.viewedSnapshot != nil)
        }
        .opacity(ui.viewedSnapshot == nil ? 0 : 1)
        .allowsHitTesting(ui.viewedSnapshot != nil)
    }

    private func snapshotHeader(_ snapshot: ScriptSnapshot) -> some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 1) {
                Text(snapshot.name).fontWeight(.semibold).lineLimit(1)
                Text(L("Csak olvasható") + " · " + Self.dateText(snapshot.date)).font(.caption).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 8)
            Button(L(viewer.hasSelection ? "Kijelölés másolása" : "Teljes szöveg másolása")) { viewer.copyToPasteboard() }
                .buttonStyle(SecondaryButtonStyle())
            Button("Beszúrás a kurzorhoz") { controller.insertAtCaret(viewer.selectedText) }
                .buttonStyle(SecondaryButtonStyle())
                .disabled(!viewer.hasSelection)
                .help("A kijelölt rész beillesztése a forgatókönyvbe, a kurzor helyére")
            Button("Visszaállítás…") { ui.snapshotSheet = .restore(snapshot) }
                .buttonStyle(ActiveButtonStyle())
            Button { closeSnapshot() } label: { Image(systemName: "xmark").frame(width: 22, height: 22) }
                .buttonStyle(.borderless)
                .help("Vissza a szerkesztéshez")
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 8)
        .background(Color(nsColor: .windowBackgroundColor))
    }

    @ViewBuilder
    private func snapshotSheet(for request: SnapshotSheetRequest) -> some View {
        switch request {
        case .create:
            SnapshotNameSheet(title: L("Új pillanatkép"), name: library.nextDefaultName, action: L("Mentés")) { name in
                library.add(name: name, text: controller.text)
                markEdited()
                ui.sidebarTab = 2
            }
        case let .rename(snapshot):
            SnapshotNameSheet(title: L("Pillanatkép átnevezése"), name: snapshot.name, action: L("Átnevezés")) { name in
                library.rename(snapshot.id, to: name)
                if ui.viewedSnapshot?.id == snapshot.id { ui.viewedSnapshot?.name = name }
                markEdited()
            }
        case let .restore(snapshot):
            SnapshotConfirmSheet(
                title: L("Visszaállítás") + ": " + snapshot.name,
                message: L("A forgatókönyv teljes szövege erre a változatra cserélődik. Ha a mostani szöveg még nincs meg egyik pillanatképben sem, előtte automatikusan újba kerül. A művelet vissza is vonható."),
                action: L("Visszaállítás")
            ) { restore(snapshot) }
        case let .delete(snapshot):
            SnapshotConfirmSheet(
                title: L("Törlés") + ": " + snapshot.name,
                message: L("A pillanatkép végleg törlődik a fájlból. Ez nem vonható vissza."),
                action: L("Törlés")
            ) {
                library.delete(snapshot.id)
                if ui.viewedSnapshot?.id == snapshot.id { closeSnapshot() }
                markEdited()
            }
        }
    }

    private func restore(_ snapshot: ScriptSnapshot) {
        guard SnapshotRestore.run(snapshot, in: controller, library: library) != .notSaved else {
            let alert = NSAlert()
            alert.messageText = L("A visszaállítás nem sikerült")
            alert.informativeText = L("A mostani szöveget nem sikerült pillanatképbe menteni, ezért a forgatókönyv nem változott.")
            // Once the question's sheet is gone.
            DispatchQueue.main.async { alert.runModal() }
            return
        }
        ui.viewedSnapshot = nil
        controller.textView.window?.makeFirstResponder(controller.textView)
        markEdited()
    }

    private func markEdited() {
        if let window = controller.textView.window {
            NSDocumentController.shared.document(for: window)?.updateChangeCount(.changeDone)
        }
    }

    private func characterRow(_ character: CharacterInfo) -> some View {
        HStack {
            Image(systemName: controller.selectedCharacter == character.name ? "chevron.down" : "chevron.right")
                .font(.caption2.weight(.semibold))
                .foregroundStyle(.secondary)
                .frame(width: 12)
            VStack(alignment: .leading, spacing: 2) {
                Text(character.name).fontWeight(.medium).lineLimit(1)
                Text([countText(character.scenes, "jelenet"), countText(character.speeches, "replika"), countText(character.words, "szó")]
                        .joined(separator: " · "))
                    .font(.caption)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
            Spacer(minLength: 0)
        }
        .selectableRow(false)
        .onTapGesture {
            if ui.previewData != nil { togglePreview() }
            controller.selectCharacter(controller.selectedCharacter == character.name ? nil : character.name)
        }
    }

    private func occurrenceRow(_ occurrence: CharacterOccurrence, index: Int) -> some View {
        var name = AttributedString(occurrence.match)
        name.inlinePresentationIntent = .stronglyEmphasized
        return HStack(alignment: .firstTextBaseline, spacing: 6) {
            Text(occurrence.sceneLabel ?? "–")
                .font(.caption2.monospacedDigit())
                .foregroundStyle(.tertiary)
                .frame(minWidth: 16, alignment: .trailing)
            Text(AttributedString(occurrence.before) + name + AttributedString(occurrence.after))
                .font(.caption)
                .foregroundStyle(.secondary)
                .lineLimit(2)
            Spacer(minLength: 0)
        }
        .padding(.leading, 14)
        .selectableRow(controller.currentOccurrence == index)
        .onTapGesture { controller.showOccurrence(at: index) }
    }

    private var occurrenceBar: some View {
        HStack(spacing: 12) {
            Text(controller.selectedCharacter ?? "“\(controller.searchQuery ?? "")”").fontWeight(.semibold).lineLimit(1)
            Group {
                if let current = controller.currentOccurrence {
                    Text("\(current + 1) / \(controller.occurrences.count)")
                } else {
                    Text("nincs találat")
                }
            }
            .monospacedDigit()
            .foregroundStyle(.secondary)
            HStack(spacing: 4) {
                Button { controller.stepOccurrence(by: -1) } label: { Image(systemName: "chevron.up").frame(width: 22, height: 22) }
                    .help("Előző találat (⇧⌘G)")
                Button { controller.stepOccurrence(by: 1) } label: { Image(systemName: "chevron.down").frame(width: 22, height: 22) }
                    .help("Következő találat (⌘G)")
            }
            .disabled(controller.occurrences.isEmpty)
            Button {
                ui.searchText = ""
                controller.selectCharacter(nil)
            } label: { Image(systemName: "xmark").frame(width: 22, height: 22) }
                .help("Kiemelés kikapcsolása (Esc)")
        }
        .buttonStyle(.borderless)
        .padding(.horizontal, 16)
        .padding(.vertical, 8)
        .glassEffect(.regular, in: .capsule)
        .padding(14)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topTrailing)
    }

    private func sceneRow(_ scene: SceneInfo) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 8) {
            Text(scene.label).font(.caption.monospacedDigit()).foregroundStyle(.secondary).frame(minWidth: 18, alignment: .trailing)
            VStack(alignment: .leading, spacing: 2) {
                Text(scene.heading).font(.callout.weight(.medium)).lineLimit(2)
                if let synopsis = scene.synopsis {
                    Text(synopsis).font(.caption).foregroundStyle(.secondary).lineLimit(2)
                }
            }
            Spacer(minLength: 0)
        }
        .contentShape(Rectangle())
    }

    private func placeholder(_ title: String, _ detail: String) -> some View {
        VStack(spacing: 4) {
            Spacer()
            Text(L(title)).font(.callout.weight(.medium)).foregroundStyle(.secondary)
            Text(L(detail)).font(.caption).foregroundStyle(.tertiary).multilineTextAlignment(.center)
            Spacer()
        }
        .padding()
        .frame(maxWidth: .infinity)
    }

    private var emptyHint: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Kezdd el írni a forgatókönyvet").font(.title3.weight(.medium))
            Group {
                Text("**BELSŐ. LAKÁS - NAPPAL**: így indul egy jelenet")
                Text("**Enter**: a következő elem, a formázás magától jön")
                Text("**Tab**: váltás cselekmény, szereplő, jelenetcím és átmenet között")
                Text("**Csupa nagybetűs név + Enter**: utána jöhet a párbeszéd")
            }
            .font(.callout)
        }
        .foregroundStyle(.secondary)
        .padding(.top, 120)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        .allowsHitTesting(false)
    }

    private var statusBubbles: some View {
        HStack {
            Text(controller.currentKind.displayName)
                .fontWeight(.medium)
                .statusBubble()
            Spacer(minLength: 12)
            HStack(spacing: 14) {
                Text(countText(controller.stats.pages, "oldal"))
                Text(countText(controller.stats.scenes, "jelenet"))
                Text(countText(controller.stats.words, "szó"))
                Text(countText(controller.stats.characters, "karakter")).help("Szóközök nélkül")
                Text(String(format: L("kb. %d perc"), controller.stats.pages)).help("Egy oldal körülbelül egy perc a vásznon")
            }
            .statusBubble()
        }
        .font(.caption)
        .padding(10)
        .frame(maxHeight: .infinity, alignment: .bottom)
    }

    private func focusSearch() {
        ui.searchOpen = true
        ui.searchWantsFocus = true
    }

    private func updateToolbarFit() {
        let all = controller.textView.window?.toolbar?.items.map(\.itemIdentifier.rawValue) ?? ToolbarFit.defaultItems
        // Whatever stands before the separator is in the sidebar's column.
        let present = Array(all.drop { !$0.contains("splitViewSeparator") }.dropFirst())
        let sidebarShown = ui.columnVisibility != .detailOnly
        // A sidebar on its way out is already reported as closed while the column has yet to grow:
        // what counts then is the width the column is about to have.
        let detailWidth = sidebarShown ? ui.detailWidth : max(ui.detailWidth, controller.textView.window?.frame.width ?? 0)
        let fit = ToolbarFit(items: present + ui.hiddenToolbarItems.filter { !present.contains($0) },
                             detailWidth: detailWidth, sidebarShown: sidebarShown,
                             searchInUse: ui.searchOpen || !ui.searchText.isEmpty)
        if ui.searchHasRoom != fit.searchHasRoom { ui.searchHasRoom = fit.searchHasRoom }
        if ui.zoomCompact != fit.zoomCompact {
            ui.zoomCompact = fit.zoomCompact
            if let toolbar = controller.textView.window?.toolbar { ToolbarLayout.refitZoom(in: toolbar) }
        }
        if ui.searchExpanded != fit.searchExpanded { ui.searchExpanded = fit.searchExpanded }
        if ui.hiddenToolbarItems != fit.hiddenItems { ui.hiddenToolbarItems = fit.hiddenItems }
    }

    private func applyTheme(_ id: String) {
        let theme = EditorTheme.named(id)
        controller.setTheme(theme)
        viewer.setTheme(theme)
        fullScreen.band.color = theme.desk
    }

    private func resetZoom() {
        if ui.previewData != nil {
            pdf.zoomToFit()
        } else {
            fontSize = Self.defaultFontSize
        }
    }

    /// As in Safari: the default size zooms in, anything else returns to the default.
    private func smartZoomText() {
        let size = fontSize == Self.defaultFontSize ? Self.defaultFontSize * ContentView.smartZoomTextFactor : Self.defaultFontSize
        fontSize = size
        // At once rather than through onChange: the caller keeps the line in place right after this.
        controller.setFontSize(size)
        viewer.setFontSize(size)
    }

    private func zoom(_ direction: CGFloat) {
        if ui.previewData != nil {
            pdf.zoom(in: direction > 0)
        } else {
            fontSize = min(Self.fontSizes.upperBound, max(Self.fontSizes.lowerBound, fontSize + direction))
        }
    }

    @ToolbarContentBuilder
    private var toolbar: some CustomizableToolbarContent {
        ToolbarItem(id: "element", placement: .automatic) {
            NamedToolbarItem("Sortípus") {
                Menu {
                    ForEach(elementChoices, id: \.self) { kind in
                        Button(kind.displayName) { controller.setCurrentElement(kind) }
                    }
                } label: {
                    // Fixed, wide enough for the longest type, so the toolbar does not shift while typing.
                    Text(controller.currentKind.displayName).lineLimit(1).minimumScaleFactor(0.7).frame(width: 110)
                }
            }
            .help("Az aktuális sor típusa")
            .disabled(isCoveringEditor)
        }
        // The paper and focus mode: two items, which the system puts in one bubble while they stand side by side.
        ToolbarItem(id: "theme", placement: .automatic) {
            Menu {
                Picker("Megjelenés", selection: $themeID) {
                    ForEach(EditorTheme.all) { theme in
                        Label { Text(theme.displayName) } icon: { Image(nsImage: theme.swatch) }.tag(theme.id)
                    }
                }
                .pickerStyle(.inline)
                .labelsHidden()
            } label: {
                // Drawn in full here: a menu with the system's own button never shares a bubble.
                Label {
                    Text("Megjelenés")
                } icon: {
                    HStack(spacing: 5) {
                        Image(systemName: "paintpalette").imageScale(.large)
                        Image(systemName: "chevron.down").font(.system(size: 9, weight: .bold))
                    }
                    .foregroundStyle(Color.primary)
                    .frame(width: 52, height: 36)
                    .contentShape(Capsule())
                }
            }
            .menuStyle(.button)
            .buttonStyle(.plain)
            .menuIndicator(.hidden)
            .help("A szerkesztő megjelenése")
        }
        .hidden(ui.hiddenToolbarItems.contains("theme"))
        ToolbarItem(id: "focus", placement: .automatic) {
            Button { focusMode.toggle() } label: {
                Label {
                    Text("Fókusz mód")
                } icon: {
                    // On as the print preview's button is on: the colors turned over in a circle.
                    Image(systemName: "text.aligncenter")
                        .foregroundStyle(focusMode ? Color(nsColor: AppStyle.inverseText) : Color.primary)
                        .frame(width: 36, height: 36)
                        .background { if focusMode { Circle().fill(Color(nsColor: AppStyle.inverseBackground)) } }
                        .contentShape(Circle())
                }
            }
            .buttonStyle(.plain)
            .help("Fókusz mód (⇧⌘F)")
        }
        .hidden(ui.hiddenToolbarItems.contains("focus"))
        // Between the two groups, which it keeps apart: buttons side by side share one bubble, and this item draws a
        // bubble of its own, whether it has room for the three buttons or only for one that opens them.
        ToolbarItem(id: "zoom", placement: .automatic) {
            NamedToolbarItem("Nagyítógombok") {
                Group {
                    if ui.zoomCompact {
                        Button { ui.zoomBubble.toggle() } label: {
                            // Not a magnifying glass: in a small window the search is one too.
                            Image(systemName: "arrow.up.left.and.arrow.down.right")
                                .font(.system(size: 15, weight: .medium))
                                .frame(width: 36, height: 36)
                                .contentShape(Circle())
                        }
                        .accessibilityLabel(Text("Nagyítógombok"))
                        .help("Nagyítógombok")
                        .popover(isPresented: $ui.zoomBubble, arrowEdge: .bottom) {
                            // Toolbar-sized buttons; none takes the keyboard focus, or the first would stay lit.
                            HStack(spacing: 6) {
                                zoomButtons
                                    .labelStyle(.iconOnly)
                                    .font(.system(size: 19, weight: .regular))
                                    .frame(width: 44, height: 44)
                                    .contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .focusable(false)
                            .focusEffectDisabled()
                            .padding(.horizontal, 10)
                            .padding(.vertical, 6)
                        }
                    } else {
                        HStack(spacing: 0) {
                            zoomButtons
                                .labelStyle(ToolbarIconStyle())
                        }
                        // Otherwise, in a window opened as a tab, every button would be read out by the group's name.
                        .accessibilityElement(children: .contain)
                    }
                }
                .buttonStyle(.plain)
                // As bright as the icons in the system's bubbles.
                .foregroundStyle(Color.primary.opacity(0.88))
                .glassEffect(.regular, in: .capsule)
            }
            // Items without a shared background get less room than the others have between them.
            .padding(.horizontal, 4)
            // Folds and unfolds at once, like the search field.
            .transaction(value: ui.zoomCompact) { $0.animation = nil }
        }
        .sharedBackgroundVisibility(.hidden)
        .hidden(ui.hiddenToolbarItems.contains("zoom"))
        ToolbarItem(id: "titlePage", placement: .automatic) {
            Button { actions.editTitlePage() } label: { Label("Címlap", systemImage: "doc.text") }
                .help("Címlap szerkesztése")
        }
        .hidden(ui.hiddenToolbarItems.contains("titlePage"))
        ToolbarItem(id: "preview", placement: .automatic) {
            Button { togglePreview() } label: {
                Label {
                    Text("Előnézet")
                } icon: {
                    Image(systemName: "eye")
                        .foregroundStyle(ui.previewData != nil ? Color(nsColor: AppStyle.inverseText) : Color.primary)
                        .frame(width: 36, height: 36)
                        .background { if ui.previewData != nil { Circle().fill(Color(nsColor: AppStyle.inverseBackground)) } }
                        .contentShape(Circle())
                }
            }
            .buttonStyle(.plain)
            .help("Nyomdakész előnézet")
        }
        .hidden(ui.hiddenToolbarItems.contains("preview"))
        ToolbarItem(id: "export", placement: .automatic) {
            // The label is for the customization sheet, which has nothing else to name an AppKit button by.
            NamedToolbarItem("Megosztás") {
                ShareMenuButton(exportPDF: exportPDF, exportFinalDraft: exportFinalDraft, print: printScript, pdfFile: temporaryPDF)
                    .frame(width: 36, height: 36)
            }
            .help("Exportálás és megosztás")
        }
        .hidden(ui.hiddenToolbarItems.contains("export"))
        // The one plain space offered in the customization sheet; a flexible one comes from the system.
        ToolbarSpacer(.fixed)
        // Its own bubble, wherever it is placed: without this the system would merge it with neighboring buttons.
        ToolbarItem(id: "search", placement: .automatic) {
            NamedToolbarItem("Keresés") {
                ToolbarSearch(state: ui, open: focusSearch, findAndReplace: findAndReplace,
                              onSubmit: { controller.stepOccurrence(by: 1, takeFocus: false) },
                              onLeave: { controller.textView.window?.makeFirstResponder(controller.textView) })
            }
                // Items without a shared background get less room than the others have between them.
                .padding(.leading, 4)
        }
        .sharedBackgroundVisibility(.hidden)
    }

    @ViewBuilder
    private var zoomButtons: some View {
        Button { zoom(-1) } label: { Label("Kicsinyítés", systemImage: "minus.magnifyingglass") }
            .accessibilityLabel(Text("Kicsinyítés"))
            .help("Kicsinyítés (⌘-)")
        Button { resetZoom() } label: { Label("Alapméret", systemImage: "1.magnifyingglass") }
            .accessibilityLabel(Text("Alapméret"))
            .help(L(ui.previewData != nil ? "Illesztés az ablak szélességéhez (⌘0)" : "Alapértelmezett betűméret (⌘0)"))
        Button { zoom(1) } label: { Label("Nagyítás", systemImage: "plus.magnifyingglass") }
            .accessibilityLabel(Text("Nagyítás"))
            .help("Nagyítás (⌘+)")
    }

    /// The PDF the share menu hands to the system's sharing services, named after the script.
    private func temporaryPDF() -> URL? {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("Scripter", isDirectory: true)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let name = scriptTitle.replacingOccurrences(of: "/", with: "-").replacingOccurrences(of: ":", with: "-")
        let url = folder.appendingPathComponent((name.isEmpty ? "Scripter" : name) + ".pdf")
        do {
            try makePDF().write(to: url, options: .atomic)
            return url
        } catch {
            return nil
        }
    }

    /// Opening a file replaces the blank document the app may have started with, as in TextEdit.
    private func closeUntouchedUntitledDocuments() {
        DispatchQueue.main.async {
            for document in NSDocumentController.shared.documents
            where document.fileURL == nil && !document.isDocumentEdited && !document.hasUnautosavedChanges {
                document.close()
            }
        }
    }

    // MARK: Output

    private var scriptTitle: String {
        let title = TitlePage.parse(controller.text).title.replacingOccurrences(of: "\n", with: " ")
        if !title.isEmpty { return title }
        return fileURL?.deletingPathExtension().lastPathComponent ?? L("Forgatókönyv")
    }

    private func makePDF() -> Data {
        controller.pdfData(title: scriptTitle, name: fileURL?.deletingPathExtension().lastPathComponent, revisedSince: library.items.first { $0.id == ui.revisionBaseID }?.text)
    }

    private func togglePreview() {
        if ui.previewData == nil {
            ui.viewedSnapshot = nil
            ui.previewData = makePDF()
        } else {
            ui.previewData = nil
            controller.textView.window?.makeFirstResponder(controller.textView)
        }
    }

    private func exportPDF() {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [.pdf]
        panel.nameFieldStringValue = scriptTitle + ".pdf"
        let data = makePDF()
        let finish: (NSApplication.ModalResponse) -> Void = { response in
            guard response == .OK, let url = panel.url else { return }
            do {
                try data.write(to: url, options: .atomic)
            } catch {
                NSAlert(error: error).runModal()
            }
        }
        if let window = controller.textView.window {
            panel.beginSheetModal(for: window, completionHandler: finish)
        } else {
            finish(panel.runModal())
        }
    }

    /// The system's find bar over the text, with its replace row: it handles the whole of it, undo included.
    private func findAndReplace() {
        if ui.previewData != nil { togglePreview() }
        ui.viewedSnapshot = nil
        // The find bar takes over the search: what was typed in the toolbar goes into its field, and the
        // bubble of matches goes away, as it would cover the bar's replace row.
        if !ui.searchText.isEmpty {
            let pasteboard = NSPasteboard(name: .find)
            pasteboard.clearContents()
            pasteboard.setString(ui.searchText, forType: .string)
            ui.searchText = ""
        }
        if controller.selectedCharacter != nil { controller.selectCharacter(nil) }
        let textView = controller.textView
        textView.window?.makeFirstResponder(textView)
        let item = NSMenuItem()
        item.tag = NSTextFinder.Action.showReplaceInterface.rawValue
        textView.performTextFinderAction(item)
    }

    private func exportFinalDraft() {
        let panel = NSSavePanel()
        panel.allowedContentTypes = [UTType(filenameExtension: "fdx", conformingTo: .xml) ?? .xml]
        panel.nameFieldStringValue = scriptTitle + ".fdx"
        let data = Data(FinalDraftExporter.fdx(from: controller.text).utf8)
        let finish: (NSApplication.ModalResponse) -> Void = { response in
            guard response == .OK, let url = panel.url else { return }
            do {
                try data.write(to: url, options: .atomic)
            } catch {
                NSAlert(error: error).runModal()
            }
        }
        if let window = controller.textView.window {
            panel.beginSheetModal(for: window, completionHandler: finish)
        } else {
            finish(panel.runModal())
        }
    }

    private func printScript() {
        guard let pdf = PDFDocument(data: makePDF()) else { return }
        let info = NSPrintInfo.shared.copy() as! NSPrintInfo
        let format = controller.pageFormat
        info.paperSize = NSSize(width: format.width, height: format.height)
        info.topMargin = 0
        info.bottomMargin = 0
        info.leftMargin = 0
        info.rightMargin = 0
        guard let operation = pdf.printOperation(for: info, scalingMode: .pageScaleNone, autoRotate: false) else { return }
        if let window = controller.textView.window {
            operation.runModal(for: window, delegate: nil, didRun: nil, contextInfo: nil)
        } else {
            operation.run()
        }
    }
}

// MARK: - AppKit bridges

struct EditorView: NSViewRepresentable {
    let controller: EditorController
    let document: ScreenplayDocument

    func makeNSView(context: Context) -> NSScrollView {
        controller.textView.onFirstWindow = DocumentTabs.place
        controller.onTextChange = { [weak document, weak controller] text in
            document?.text = text
            // Undo registration alone does not reliably mark a reference document as edited, and
            // an unmarked document is neither autosaved nor asked about when it is closed.
            if let window = controller?.textView.window {
                NSDocumentController.shared.document(for: window)?.updateChangeCount(.changeDone)
            }
        }
        DispatchQueue.main.async {
            controller.textView.window?.makeFirstResponder(controller.textView)
        }
        return controller.scrollView
    }

    func updateNSView(_ view: NSScrollView, context: Context) {
        let undoManager = context.environment.undoManager
        controller.undoManagerProvider = { undoManager }
    }
}

/// PDFView whose fit-to-width is its own. With autoScales the view snaps back to fitting on the
/// next layout, whatever zoom the user pinched to. Any scale this class did not set ends fitting.
/// PDFKit only darkens what is under a selection, so black text would vanish in a black highlight.
/// This view lies over the PDF and draws the selected lines again, inverted. It takes no clicks.
private final class PDFSelectionInverter: NSView {
    weak var pdfView: PDFView?

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func draw(_ dirtyRect: NSRect) {
        guard let pdfView, let selection = pdfView.currentSelection,
              let context = NSGraphicsContext.current?.cgContext else { return }
        for page in selection.pages {
            let lines = selection.selectionsByLine().compactMap { line -> NSRect? in
                let rect = line.bounds(for: page)
                return rect.isEmpty ? nil : convert(pdfView.convert(rect, from: page), from: pdfView)
            }.filter { $0.intersects(dirtyRect) }
            guard !lines.isEmpty else { continue }
            let origin = convert(pdfView.convert(NSPoint.zero, from: page), from: pdfView)
            context.saveGState()
            context.clip(to: lines)
            // Black text on the white sheet, as printed, then the whole of it turned over.
            context.setFillColor(.white)
            context.fill(lines)
            context.saveGState()
            context.translateBy(x: origin.x, y: origin.y)
            context.scaleBy(x: pdfView.scaleFactor, y: pdfView.scaleFactor)
            page.draw(with: .mediaBox, to: context)
            context.restoreGState()
            context.setBlendMode(.difference)
            context.fill(lines)
            context.restoreGState()
        }
    }
}

public final class ScriptPDFView: PDFView {
    public private(set) var fitsWidth = true
    private var fitScale: CGFloat?
    private var observer: NSObjectProtocol?

    public override init(frame: NSRect) {
        super.init(frame: frame)
        displayMode = .singlePageContinuous
        displaysPageBreaks = true
        minScaleFactor = 0.25
        maxScaleFactor = 6
        observer = NotificationCenter.default.addObserver(forName: .PDFViewScaleChanged, object: self, queue: nil) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, let fit = self.fitScale else { return }
                if abs(self.scaleFactor - fit) > 0.001 { self.fitsWidth = false }
            }
        }
        selectionInverter.pdfView = self
        selectionInverter.frame = bounds
        selectionInverter.autoresizingMask = [.width, .height]
        addSubview(selectionInverter)
        for name in [Notification.Name.PDFViewSelectionChanged, .PDFViewScaleChanged, .PDFViewDocumentChanged, .PDFViewPageChanged, .PDFViewVisiblePagesChanged] {
            inverterObservers.append(NotificationCenter.default.addObserver(forName: name, object: self, queue: nil) { [weak self] note in
                MainActor.assumeIsolated {
                    // On a white sheet in dark mode too, where the system's selection color is white.
                    if note.name == .PDFViewSelectionChanged { self?.currentSelection?.color = .black }
                    self?.selectionInverter.needsDisplay = true
                }
            })
        }
        inverterObservers.append(NotificationCenter.default.addObserver(forName: NSView.boundsDidChangeNotification, object: nil, queue: nil) { [weak self] note in
            MainActor.assumeIsolated {
                guard let self, self.currentSelection != nil, (note.object as? NSView)?.isDescendant(of: self) == true else { return }
                self.selectionInverter.needsDisplay = true
            }
        })
    }

    required init?(coder: NSCoder) { fatalError("not used from a nib") }

    private let selectionInverter = PDFSelectionInverter()
    private var inverterObservers = [NSObjectProtocol]()

    public override func layout() {
        super.layout()
        documentView?.enclosingScrollView?.contentView.postsBoundsChangedNotifications = true
        // The scroll view may have been added after it, on top.
        if subviews.last !== selectionInverter { addSubview(selectionInverter) }
    }

    public override func setFrameSize(_ newSize: NSSize) {
        super.setFrameSize(newSize)
        applyFit()
    }

    private var pinchMonitor: Any?

    /// A pinch is taken before it reaches PDFView's inner scroll view, which would not keep it.
    public override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        if let pinchMonitor { NSEvent.removeMonitor(pinchMonitor) }
        pinchMonitor = nil
        guard window != nil else { return }
        pinchMonitor = NSEvent.addLocalMonitorForEvents(matching: [.magnify, .smartMagnify]) { [weak self] event in
            MainActor.assumeIsolated {
                guard let self, event.window === self.window, !self.isHiddenOrHasHiddenAncestor else { return event }
                let point = self.convert(event.locationInWindow, from: nil)
                guard self.bounds.contains(point) else { return event }
                if event.type == .smartMagnify {
                    self.smartZoom(at: point)
                } else {
                    self.pinch(by: event.magnification, at: point)
                }
                return nil
            }
        }
    }

    private var smartZoomTimer: Timer?
    /// A fitted page zooms in by this much on a smart zoom.
    static let smartZoomFactor: CGFloat = 2

    /// As in Safari: a fitted page zooms in around the point, anything else returns to the fit.
    func smartZoom(at point: NSPoint, animated: Bool = true) {
        smartZoomTimer?.invalidate()
        let start = scaleFactor
        let zoomingIn = fitsWidth
        let end = zoomingIn ? start * Self.smartZoomFactor : fittingScale ?? start
        // Fixed once: taken again at each step, the page's position would drift while it cannot scroll yet.
        let target = page(for: point, nearest: true)
        let anchor = target.map { convert(point, to: $0) }
        guard animated else {
            scale(to: end, keeping: anchor, on: target, at: point)
            if !zoomingIn { fitToWidth() }
            return
        }
        let began = Date()
        let duration = 0.22
        smartZoomTimer = Timer.scheduledTimer(withTimeInterval: 1.0 / 60, repeats: true) { [weak self] timer in
            MainActor.assumeIsolated {
                guard let self else { return timer.invalidate() }
                let progress = min(1, Date().timeIntervalSince(began) / duration)
                let eased = 1 - pow(1 - progress, 3)
                self.scale(to: start + (end - start) * eased, keeping: anchor, on: target, at: point)
                if progress >= 1 {
                    timer.invalidate()
                    if !zoomingIn { self.fitToWidth() }
                }
            }
        }
    }

    private var fittingScale: CGFloat? {
        guard bounds.width > 0, let page = document?.page(at: 0) else { return nil }
        return min(maxScaleFactor, max(minScaleFactor, (bounds.width - 40) / page.bounds(for: .mediaBox).width))
    }

    /// Scales around the given point, so what is under the fingers stays there.
    func pinch(by magnification: CGFloat, at point: NSPoint) {
        scale(to: scaleFactor * (1 + magnification), around: point)
    }

    private func scale(to newScale: CGFloat, around point: NSPoint) {
        let target = page(for: point, nearest: true)
        scale(to: newScale, keeping: target.map { convert(point, to: $0) }, on: target, at: point)
    }

    private func scale(to newScale: CGFloat, keeping anchor: NSPoint?, on target: PDFPage?, at point: NSPoint) {
        setScale(newScale)
        layoutDocumentView()
        guard let target, let anchor, let clip = documentView?.enclosingScrollView?.contentView else { return }
        let moved = clip.convert(convert(anchor, from: target), from: self)
        let wanted = clip.convert(point, from: self)
        var bounds = clip.bounds
        bounds.origin.x += moved.x - wanted.x
        bounds.origin.y += moved.y - wanted.y
        clip.scroll(to: clip.constrainBoundsRect(bounds).origin)
        documentView?.enclosingScrollView?.reflectScrolledClipView(clip)
    }

    func applyFit() {
        guard fitsWidth, bounds.width > 0, let page = document?.page(at: 0) else { return }
        let width = page.bounds(for: .mediaBox).width
        let scale = min(maxScaleFactor, max(minScaleFactor, (bounds.width - 40) / width))
        fitScale = scale
        scaleFactor = scale
    }

    func fitToWidth() {
        fitsWidth = true
        applyFit()
    }

    func setScale(_ scale: CGFloat) {
        fitsWidth = false
        scaleFactor = min(maxScaleFactor, max(minScaleFactor, scale))
    }
}

@MainActor
public final class PDFPreviewController: ObservableObject {
    public let view = ScriptPDFView()
    private var shownData: Data?

    public init() {}

    /// Keeps the zoom, and the page where possible, when the content changes.
    func show(_ data: Data) {
        guard data != shownData else { return }
        shownData = data
        let scale = view.scaleFactor
        let pageIndex = view.currentPage.flatMap { page in view.document?.index(for: page) }
        let isReload = view.document != nil
        view.document = PDFDocument(data: data)
        if isReload && !view.fitsWidth {
            view.setScale(scale)
        } else {
            view.applyFit()
        }
        if !isReload {
            // Once it is laid out under the toolbar and the tabs: before that, the top of the page would end up behind them.
            DispatchQueue.main.async { [weak self] in
                MainActor.assumeIsolated {
                    guard let self, let page = self.view.document?.page(at: 0) else { return }
                    self.go(toPage: 0, y: page.bounds(for: .mediaBox).maxY)
                }
            }
        }
        if let pageIndex, let page = view.document?.page(at: min(pageIndex, (view.document?.pageCount ?? 1) - 1)) {
            view.go(to: page)
        }
    }

    public func zoom(in zoomIn: Bool) {
        view.setScale(view.scaleFactor * (zoomIn ? 1.25 : 0.8))
    }

    public func zoomToFit() {
        view.fitToWidth()
    }

    public func go(toPage index: Int, y: Double) {
        guard let page = view.document?.page(at: index) else { return }
        view.go(to: PDFDestination(page: page, at: CGPoint(x: 0, y: y)))
    }
}

/// How the toolbar shares the width of the editor column. With the default items and the search
/// collapsed, everything fits at the minimum window size, so the system's overflow button, which
/// would take the place at the right edge, does not appear.
struct ToolbarFit {
    static let defaultItems = ["element", "theme", "focus", "zoom", "titlePage", "preview", "export", "search"]
    private static let itemWidths: [String: CGFloat] = ["element": 143, "zoom": 134, "theme": 60, "focus": 45, "titlePage": 45, "preview": 37, "export": 37, "NSToolbarSpaceItem": 20]
    /// The zoom buttons folded into one round button, with the gap after it.
    private static let compactZoom: CGFloat = 52
    /// The order in which items make way for an opened search field, when the window is too narrow for both.
    private static let makingWay = ["export", "preview", "titlePage", "focus", "theme", "zoom"]
    private static let collapsedSearch: CGFloat = 44
    private static let expandedSearch: CGFloat = 210
    /// The title with its margins, shortened as far as it is still of use.
    private static let title: CGFloat = 168
    /// The window controls and the sidebar button move into this column when the sidebar is closed.
    private static let windowControls: CGFloat = 140

    static func minimumDetailWidth(sidebarShown: Bool) -> CGFloat {
        title + width(of: defaultItems) - (itemWidths["zoom"]! - compactZoom) + collapsedSearch + (sidebarShown ? 0 : windowControls)
    }

    private static func width(of items: [String]) -> CGFloat {
        items.reduce(0) { $0 + (itemWidths[$1] ?? 0) }
    }

    let searchHasRoom: Bool
    let searchExpanded: Bool
    let hiddenItems: Set<String>
    let zoomCompact: Bool

    /// What gives way first: the search field folds to a button, then the zoom buttons fold into one.
    init(items: [String], detailWidth: CGFloat, sidebarShown: Bool, searchInUse: Bool) {
        let available = detailWidth - Self.title - (sidebarShown ? 0 : Self.windowControls)
        var others = Self.width(of: items)
        zoomCompact = items.contains("zoom") && others + (items.contains("search") ? Self.collapsedSearch : 0) > available
        if zoomCompact { others -= Self.itemWidths["zoom"]! - Self.compactZoom }
        searchHasRoom = others + Self.expandedSearch <= available
        searchExpanded = searchHasRoom || searchInUse
        var hidden = Set<String>()
        if searchExpanded && items.contains("search") {
            var excess = others + Self.expandedSearch - available
            for item in Self.makingWay where excess > 0 && items.contains(item) {
                hidden.insert(item)
                excess -= item == "zoom" && zoomCompact ? Self.compactZoom : Self.itemWidths[item] ?? 0
            }
        }
        hiddenItems = hidden
    }
}

/// Content of a toolbar item with a name for the customization sheet, which takes it from the first label it finds.
/// That label stands beside the content, of no size: around it, VoiceOver would read it instead of the buttons.
private struct NamedToolbarItem<Content: View>: View {
    let name: LocalizedStringKey
    @ViewBuilder let content: Content

    init(_ name: LocalizedStringKey, @ViewBuilder content: () -> Content) {
        self.name = name
        self.content = content()
    }

    var body: some View {
        HStack(spacing: 0) {
            Label(name, systemImage: "circle")
                .labelStyle(.iconOnly)
                .opacity(0)
                .frame(width: 0, height: 0)
                .clipped()
                .accessibilityHidden(true)
            content
        }
    }
}

/// An icon as large as the system's toolbar buttons have it, clickable over the whole button.
private struct ToolbarIconStyle: LabelStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.icon
            .font(.system(size: 17))
            .frame(width: 42, height: 36)
            .contentShape(Rectangle())
    }
}

/// A regular toolbar item rather than the system's search item, which crashes AppKit when the
/// customization sheet opens after the toolbar has changed. It behaves the same way: a round
/// button when the window is narrow, opening to the full field on a click.
struct ToolbarSearch: View {
    @ObservedObject var state: ContentViewState
    let open: () -> Void
    let findAndReplace: () -> Void
    let onSubmit: () -> Void
    let onLeave: () -> Void

    private static let height: CGFloat = 36

    var body: some View {
        HStack(spacing: 0) {
            if state.searchExpanded {
                // As in the system's search fields: the magnifier with a small arrow holds the field's menu.
                Menu {
                    Button("Keresés") { open() }
                    Button("Keresés és csere…") { findAndReplace() }
                } label: {
                    HStack(spacing: 1) {
                        Image(systemName: "magnifyingglass").font(.system(size: 15, weight: .medium))
                        Image(systemName: "chevron.down").font(.system(size: 7, weight: .bold))
                    }
                    .foregroundStyle(.secondary)
                }
                .menuStyle(.button)
                .buttonStyle(.plain)
                .menuIndicator(.hidden)
                .frame(width: 42, height: Self.height)
                .contentShape(Rectangle())
                .help("Keresés és csere…")
            } else {
                Button(action: open) {
                    Image(systemName: "magnifyingglass")
                        .font(.system(size: 15, weight: .medium))
                        .foregroundStyle(Color.primary)
                        .frame(width: Self.height, height: Self.height)
                        .contentShape(Circle())
                }
                .buttonStyle(.plain)
                .help("Keresés")
            }
            ToolbarSearchField(state: state, onSubmit: onSubmit, onLeave: onLeave)
                .frame(maxWidth: .infinity)
            if state.searchExpanded && !state.searchText.isEmpty {
                Button {
                    state.searchText = ""
                    open()
                } label: {
                    Image(systemName: "xmark.circle.fill")
                        .foregroundStyle(.secondary)
                        .frame(width: 28, height: Self.height)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.trailing, state.searchExpanded ? 6 : 0)
        .frame(width: state.searchExpanded ? 202 : Self.height, height: Self.height)
        .clipShape(.capsule)
        .glassEffect(.regular, in: .capsule)
        // At once, as in the Finder: while the window or the sidebar is moving, a field that is still on its way to its new size
        // would push the other buttons apart. Not even with someone else's animation, such as the sidebar's.
        .transaction { $0.animation = nil }
    }
}

/// The share button: exporting in either format, printing, and the system's sharing services for the PDF.
/// An AppKit button, as only AppKit's menu can hold the system's Share submenu.
struct ShareMenuButton: NSViewRepresentable {
    let exportPDF: () -> Void
    let exportFinalDraft: () -> Void
    let print: () -> Void
    let pdfFile: () -> URL?

    final class Coordinator: NSObject {
        var parent: ShareMenuButton
        init(parent: ShareMenuButton) { self.parent = parent }

        private final class Item: NSMenuItem {
            var handler: () -> Void = {}
            @objc func run() { handler() }
        }

        func menu() -> NSMenu {
            let menu = NSMenu()
            for (title, handler) in [("Exportálás PDF-be…", parent.exportPDF), ("Exportálás Final Draft formátumba…", parent.exportFinalDraft),
                                     ("Nyomtatás…", parent.print)] {
                let item = Item(title: L(title), action: #selector(Item.run), keyEquivalent: "")
                item.target = item
                item.handler = handler
                menu.addItem(item)
            }
            // The system's own share menu, but opened from this button: the standard share menu item
            // has nothing to place its picker by, and opens it at the top of the window.
            menu.addItem(.separator())
            let share = Item(title: L("Megosztás…"), action: #selector(Item.run), keyEquivalent: "")
            share.target = share
            share.image = NSImage(systemSymbolName: "square.and.arrow.up", accessibilityDescription: nil)
            share.handler = { [weak self] in
                // After the menu has closed, or the picker would open under it.
                DispatchQueue.main.async { MainActor.assumeIsolated { self?.showPicker() } }
            }
            menu.addItem(share)
            return menu
        }

        weak var button: NSButton?

        @MainActor func showPicker() {
            guard let button, let url = parent.pdfFile() else { return }
            NSSharingServicePicker(items: [url]).show(relativeTo: button.bounds, of: button, preferredEdge: .minY)
        }

        @MainActor @objc func open(_ sender: NSButton) {
            button = sender
            menu().popUp(positioning: nil, at: NSPoint(x: 0, y: sender.bounds.height + 6), in: sender)
        }
    }

    func makeCoordinator() -> Coordinator { Coordinator(parent: self) }

    func makeNSView(context: Context) -> NSButton {
        let image = NSImage(systemSymbolName: "square.and.arrow.up", accessibilityDescription: L("Exportálás és megosztás"))!
            .withSymbolConfiguration(NSImage.SymbolConfiguration(pointSize: 15, weight: .medium))
        let button = NSButton(image: image!, target: context.coordinator, action: #selector(Coordinator.open(_:)))
        button.isBordered = false
        // As bright as the SwiftUI buttons beside it: a borderless button draws its symbol in a fainter gray.
        button.contentTintColor = .labelColor
        button.setAccessibilityLabel(L("Exportálás és megosztás"))
        context.coordinator.button = button
        return button
    }

    func updateNSView(_ button: NSButton, context: Context) {
        context.coordinator.parent = self
    }
}

final class SearchTextField: NSTextField {
    var onFocusChange: (Bool) -> Void = { _ in }

    override func becomeFirstResponder() -> Bool {
        let became = super.becomeFirstResponder()
        if became {
            (currentEditor() as? NSTextView)?.insertionPointColor = .labelColor
            onFocusChange(true)
        }
        return became
    }

    override func textDidEndEditing(_ notification: Notification) {
        super.textDidEndEditing(notification)
        onFocusChange(false)
    }
}

/// Only the text: the magnifying glass stands beside it, so the two can never overlap.
struct ToolbarSearchField: NSViewRepresentable {
    @ObservedObject var state: ContentViewState
    let onSubmit: () -> Void
    let onLeave: () -> Void

    final class Coordinator: NSObject, NSTextFieldDelegate {
        var parent: ToolbarSearchField
        init(parent: ToolbarSearchField) { self.parent = parent }

        func controlTextDidChange(_ notification: Notification) {
            guard let field = notification.object as? NSTextField else { return }
            parent.state.searchText = field.stringValue
        }

        func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
            switch selector {
            case #selector(NSResponder.insertNewline(_:)):
                parent.onSubmit()
                return true
            case #selector(NSResponder.cancelOperation(_:)):
                parent.state.searchText = ""
                (control as? NSTextField)?.stringValue = ""
                if !parent.state.searchHasRoom { parent.onLeave() }
                return true
            default:
                return false
            }
        }
    }

    func makeCoordinator() -> Coordinator { Coordinator(parent: self) }

    func makeNSView(context: Context) -> SearchTextField {
        let field = SearchTextField()
        field.placeholderString = L("Keresés")
        field.delegate = context.coordinator
        field.focusRingType = .none
        field.controlSize = .large
        field.font = .systemFont(ofSize: NSFont.systemFontSize(for: .large))
        field.isBordered = false
        field.drawsBackground = false
        field.usesSingleLineMode = true
        field.lineBreakMode = .byClipping
        field.cell?.isScrollable = true
        field.setContentHuggingPriority(.defaultLow, for: .horizontal)
        field.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        field.onFocusChange = { [state] focused in
            DispatchQueue.main.async { if state.searchOpen != focused { state.searchOpen = focused } }
        }
        state.searchField = field
        return field
    }

    func updateNSView(_ field: SearchTextField, context: Context) {
        context.coordinator.parent = self
        field.isHidden = !state.searchExpanded
        if field.stringValue != state.searchText { field.stringValue = state.searchText }
        if state.searchWantsFocus, state.searchExpanded {
            DispatchQueue.main.async {
                state.searchWantsFocus = false
                field.window?.makeFirstResponder(field)
            }
        }
    }
}

struct SnapshotTextView: NSViewRepresentable {
    let viewer: SnapshotViewer
    let isActive: Bool

    func makeNSView(context: Context) -> NSScrollView { viewer.scrollView }

    /// Hidden in AppKit too: a view that is merely transparent would still take gestures from what is under it.
    func updateNSView(_ view: NSScrollView, context: Context) {
        view.isHidden = !isActive
    }
}

struct PDFPreview: NSViewRepresentable {
    let controller: PDFPreviewController
    let data: Data

    func makeNSView(context: Context) -> ScriptPDFView {
        controller.show(data)
        return controller.view
    }

    func updateNSView(_ view: ScriptPDFView, context: Context) {
        controller.show(data)
    }
}

// MARK: - Title page sheet

struct TitlePageSheet: View {
    final class Model: ObservableObject {
        @Published var page: TitlePage
        init(page: TitlePage) { self.page = page }
    }

    @StateObject private var model: Model
    let onSave: (TitlePage) -> Void
    @Environment(\.dismiss) private var dismiss

    init(page: TitlePage, onSave: @escaping (TitlePage) -> Void) {
        _model = StateObject(wrappedValue: Model(page: page))
        self.onSave = onSave
    }

    var body: some View {
        VStack(spacing: 16) {
            Text("Címlap").font(.headline)
            Form {
                // These grow with what is in them: a title or the authors can stand in several lines.
                TextField("Cím", text: $model.page.title, axis: .vertical).lineLimit(1...4)
                TextField("Szerzőség", text: $model.page.credit, prompt: Text("írta"), axis: .vertical).lineLimit(1...4)
                TextField("Szerző", text: $model.page.author, axis: .vertical).lineLimit(1...4)
                TextField("Forrásmű", text: $model.page.source, prompt: Text("Pl. azonos című regény alapján"), axis: .vertical).lineLimit(1...4)
                TextField("Változat dátuma", text: $model.page.draftDate)
                TextField("Elérhetőség", text: $model.page.contact, axis: .vertical).lineLimit(2...4)
                TextField("Szerzői jog", text: $model.page.copyright, axis: .vertical).lineLimit(1...4)
            }
            HStack {
                Spacer()
                Button("Mégse", role: .cancel) { dismiss() }
                    .buttonStyle(SecondaryButtonStyle())
                    .keyboardShortcut(.cancelAction)
                Button("Mentés") {
                    onSave(model.page)
                    dismiss()
                }
                .buttonStyle(ActiveButtonStyle())
                .keyboardShortcut(.defaultAction)
            }
        }
        .padding(20)
        .frame(width: 440)
    }
}

// MARK: - Snapshot sheets

struct SnapshotNameSheet: View {
    final class Model: ObservableObject {
        @Published var name: String
        init(name: String) { self.name = name }
    }

    let title: String
    let action: String
    let onSave: (String) -> Void
    @StateObject private var model: Model
    @Environment(\.dismiss) private var dismiss

    init(title: String, name: String, action: String, onSave: @escaping (String) -> Void) {
        self.title = title
        self.action = action
        self.onSave = onSave
        _model = StateObject(wrappedValue: Model(name: name))
    }

    private var trimmedName: String { model.name.trimmingCharacters(in: .whitespacesAndNewlines) }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            Text(title).font(.headline)
            TextField("Név", text: $model.name)
                .textFieldStyle(.roundedBorder)
                .onSubmit(save)
            HStack {
                Spacer()
                Button("Mégse", role: .cancel) { dismiss() }
                    .buttonStyle(SecondaryButtonStyle())
                    .keyboardShortcut(.cancelAction)
                Button(action, action: save)
                    .buttonStyle(ActiveButtonStyle())
                    .keyboardShortcut(.defaultAction)
                    .disabled(trimmedName.isEmpty)
            }
        }
        .padding(20)
        .frame(width: 380)
    }

    private func save() {
        guard !trimmedName.isEmpty else { return }
        onSave(trimmedName)
        dismiss()
    }
}

struct SnapshotConfirmSheet: View {
    let title: String
    let message: String
    let action: String
    let onConfirm: () -> Void
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text(title).font(.headline)
            Text(message).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            HStack {
                Spacer()
                Button("Mégse", role: .cancel) { dismiss() }
                    .buttonStyle(SecondaryButtonStyle())
                    .keyboardShortcut(.cancelAction)
                Button(action) {
                    onConfirm()
                    dismiss()
                }
                .buttonStyle(ActiveButtonStyle())
                .keyboardShortcut(.defaultAction)
            }
            .padding(.top, 4)
        }
        .padding(20)
        .frame(width: 400)
    }
}

// MARK: - Tabs

/// SwiftUI's document windows do not join a tab group by themselves, whatever the system's setting,
/// and the new tab button and the tab overview get a separate window as well. So a new window is placed
/// here, before it has appeared on screen, which saves it from showing up separately for a moment.
@MainActor
enum DocumentTabs {
    /// The system's "Prefer tabs when opening documents" decides, except for an explicit request for a tab.
    static func opensAsTab(preference: NSWindow.UserTabbingPreference, askedForTab: Bool, frontIsFullScreen: Bool) -> Bool {
        if askedForTab { return true }
        switch preference {
        case .always: return true
        case .inFullScreen: return frontIsFullScreen
        default: return false
        }
    }

    private static var newTabRequested = false
    private static var watchedControllers = Set<ObjectIdentifier>()

    static func place(_ window: NSWindow) {
        watchNewTabButton(of: window)
        let asked = newTabRequested
        newTabRequested = false
        guard let front = NSApp.orderedWindows.first(where: {
            $0 !== window && $0.isVisible && $0.toolbar?.identifier.hasPrefix("scripter.main.") == true
        }), let group = front.tabGroup else { return }
        let inOverview = group.isOverviewVisible
        guard opensAsTab(preference: NSWindow.userTabbingPreference, askedForTab: asked || inOverview,
                         frontIsFullScreen: front.styleMask.contains(.fullScreen)) else { return }
        guard inOverview else {
            front.addTabbedWindow(window, ordered: .above)
            // The new tab is the one to work in, and the system brings it up when it shows the window.
            group.selectedWindow = window
            return
        }
        // Adding a tab selects it, which closes the overview with an animation of the new window's tile.
        // It has no picture yet, and AppKit throws. So the overview goes first, with the window unseen.
        window.alphaValue = 0
        group.isOverviewVisible = false
        DispatchQueue.main.asyncAfter(deadline: .now() + overviewClosing) {
            front.addTabbedWindow(window, ordered: .above)
            group.selectedWindow = window
            window.alphaValue = 1
            window.makeKeyAndOrderFront(nil)
        }
    }

    /// Long enough for the tab overview's closing animation.
    private static let overviewClosing = 0.35

    /// The new tab button goes to the window controller, which only makes a document of it, so this is
    /// the one place where such a request can still be told from a plain new document.
    private static func watchNewTabButton(of window: NSWindow) {
        guard let controller = window.windowController else { return }
        let controllerClass: AnyClass = type(of: controller)
        guard watchedControllers.insert(ObjectIdentifier(controllerClass)).inserted else { return }
        let action = #selector(NSResponder.newWindowForTab(_:))
        guard let method = class_getInstanceMethod(controllerClass, action) else { return }
        typealias NewTab = @convention(c) (AnyObject, Selector, AnyObject?) -> Void
        let original = unsafeBitCast(class_getMethodImplementation(controllerClass, action), to: NewTab.self)
        let replacement: @convention(block) @MainActor (AnyObject, AnyObject?) -> Void = { controller, sender in
            newTabRequested = true
            original(controller, action, sender)
        }
        class_replaceMethod(controllerClass, action, imp_implementationWithBlock(replacement), method_getTypeEncoding(method))
    }
}

// MARK: - Toolbar customization

/// Two windows sharing a toolbar identifier make AppKit sync them as a family, and SwiftUI's
/// customizable toolbar then throws when a second document opens. So every window has its own
/// identifier, and the customized order of items is stored here and handed to all of them.
@MainActor
enum ToolbarLayout {
    private static let key = "toolbarLayout.v3"
    private static var observers = [NSObjectProtocol]()
    private static let searchGuards = NSMapTable<NSToolbarItem, NSKeyValueObservation>.weakToStrongObjects()

    private static var toolbars: [NSToolbar] {
        // A closed window can linger in this list for a while, with a toolbar nothing serves any more,
        // and AppKit throws when an item is added to that. A tab in the background is not visible either.
        NSApp.windows.filter { $0.isVisible || $0.isMiniaturized || ($0.tabGroup?.windows.count ?? 0) > 1 }
            .compactMap(\.toolbar).filter { $0.identifier.hasPrefix("scripter.main.") }
    }

    static func save(from toolbar: NSToolbar) {
        let layout = toolbar.items.map(\.itemIdentifier.rawValue)
        UserDefaults.standard.set(layout, forKey: key)
        for other in toolbars where other !== toolbar { arrange(other, as: layout) }
    }

    /// An item put in its place by `arrange` keeps the width it came with, so when the zoom buttons fold or unfold,
    /// theirs is put in anew. In the default order nothing has been rearranged, and the item follows by itself.
    static func refitZoom(in toolbar: NSToolbar) {
        guard UserDefaults.standard.object(forKey: key) != nil else { return }
        // Once SwiftUI has the new content.
        DispatchQueue.main.async {
            MainActor.assumeIsolated {
                guard toolbars.contains(toolbar), !toolbar.customizationPaletteIsRunning,
                      let index = toolbar.items.firstIndex(where: { $0.itemIdentifier.rawValue == "zoom" }) else { return }
                isArranging = true
                toolbar.removeItem(at: index)
                toolbar.insertItem(withItemIdentifier: NSToolbarItem.Identifier("zoom"), at: index)
                keepSearchVisible(in: toolbar)
                DispatchQueue.main.async { MainActor.assumeIsolated { isArranging = false } }
            }
        }
    }

    private static var isArranging = false

    /// SwiftUI builds the toolbar anew when its content changes, as on resizing the window, and then in the
    /// default order: the user's own is put back. Items that are only making way for the search are left out.
    private static func restore(_ toolbar: NSToolbar) {
        guard !isArranging, toolbars.contains(toolbar), let layout = UserDefaults.standard.stringArray(forKey: key) else { return }
        let present = Set(toolbar.items.map(\.itemIdentifier.rawValue))
        let wanted = layout.filter(present.contains)
        let ours = toolbar.items.map(\.itemIdentifier.rawValue).filter { ToolbarFit.defaultItems.contains($0) }
        guard ours != wanted.filter(ToolbarFit.defaultItems.contains) else { return }
        arrange(toolbar, as: wanted)
    }

    private static func arrange(_ toolbar: NSToolbar, as layout: [String]) {
        isArranging = true
        // Its own changes are announced too, after they have landed.
        defer { DispatchQueue.main.async { MainActor.assumeIsolated { isArranging = false } } }
        for index in toolbar.items.indices.reversed() where !layout.contains(toolbar.items[index].itemIdentifier.rawValue) {
            toolbar.removeItem(at: index)
        }
        for (index, id) in layout.enumerated() {
            if index < toolbar.items.count, toolbar.items[index].itemIdentifier.rawValue == id { continue }
            // Most items may exist only once, so a misplaced one has to leave before it comes back.
            if let current = toolbar.items.indices.dropFirst(index).first(where: { toolbar.items[$0].itemIdentifier.rawValue == id }) {
                toolbar.removeItem(at: current)
            }
            toolbar.insertItem(withItemIdentifier: NSToolbarItem.Identifier(id), at: min(index, toolbar.items.count))
        }
        while toolbar.items.count > layout.count { toolbar.removeItem(at: toolbar.items.count - 1) }
        keepSearchVisible(in: toolbar)
    }

    /// In a narrow window the other items go to the overflow menu first. SwiftUI resets the priority
    /// whenever it refreshes the toolbar, so it is put back each time.
    private static func keepSearchVisible(in toolbar: NSToolbar) {
        guard let item = toolbar.items.first(where: { $0.itemIdentifier.rawValue == "search" }) else { return }
        item.visibilityPriority = .user
        guard searchGuards.object(forKey: item) == nil else { return }
        searchGuards.setObject(item.observe(\.visibilityPriority) { item, _ in
            MainActor.assumeIsolated {
                if item.visibilityPriority != .user { item.visibilityPriority = .user }
            }
        }, forKey: item)
    }

    /// In full screen the toolbar lives in a window of its own, whose background hides what the
    /// document window has under it: the sidebar running to the top, and the paper of the theme.
    /// AppKit brings that background back on every rearrangement, as on opening the sidebar, and says
    /// nothing about it, so it is refused at the source. The class is private: if AppKit renames
    /// it, nothing here applies and the header simply has the system's look.
    private static let keepTitlebarBackgroundHidden: Void = {
        guard let backgroundClass = NSClassFromString("NSTitlebarBackgroundView") else { return }
        let belongsToDocument: @MainActor (NSView) -> Bool = { view in
            guard let window = view.window else { return false }
            return "\(type(of: window))" == "NSToolbarFullScreenWindow" || window.toolbar?.identifier.hasPrefix("scripter.main.") == true
        }

        let setHidden = #selector(setter: NSView.isHidden)
        typealias SetHidden = @convention(c) (NSView, Selector, Bool) -> Void
        let originalSetHidden = unsafeBitCast(class_getMethodImplementation(backgroundClass, setHidden), to: SetHidden.self)
        let newSetHidden: @convention(block) @MainActor (NSView, Bool) -> Void = { view, hidden in
            originalSetHidden(view, setHidden, hidden || belongsToDocument(view))
        }
        class_replaceMethod(backgroundClass, setHidden, imp_implementationWithBlock(newSetHidden),
                            method_getTypeEncoding(class_getInstanceMethod(backgroundClass, setHidden)!))

        let didMove = #selector(NSView.viewDidMoveToWindow)
        typealias DidMove = @convention(c) (NSView, Selector) -> Void
        let originalDidMove = unsafeBitCast(class_getMethodImplementation(backgroundClass, didMove), to: DidMove.self)
        let newDidMove: @convention(block) @MainActor (NSView) -> Void = { view in
            originalDidMove(view, didMove)
            if belongsToDocument(view) { view.isHidden = true }
        }
        class_replaceMethod(backgroundClass, didMove, imp_implementationWithBlock(newDidMove),
                            method_getTypeEncoding(class_getInstanceMethod(backgroundClass, didMove)!))
    }()

    /// The empty spaces of the toolbar, such as the flexible one that keeps the sidebar button at the
    /// sidebar's edge, take a click like any item, so a double click there never reaches the title bar
    /// and does nothing. Such a double click does here what the system's setting says, as it does over
    /// the title. Not while the toolbar is being customized: then the spaces are dragged. The item viewer
    /// is a private class: if it changes, the spaces keep their clicks.
    private static var spaceClickMonitor: Any?

    /// What System Settings › Desktop & Dock says a double click on a title bar does.
    private static func performTitleBarDoubleClick(in window: NSWindow) {
        switch UserDefaults.standard.string(forKey: "AppleActionOnDoubleClick") {
        case "None":
            break
        case "Minimize":
            window.performMiniaturize(nil)
        case "Maximize":
            window.performZoom(nil)
        default:
            // Fill, the default. The system does it with a method of its own, which also undoes it.
            let fill = NSSelectorFromString("_zoomFill:")
            if window.responds(to: fill) { window.perform(fill, with: nil) } else { window.performZoom(nil) }
        }
    }

    private static func letSpacesPassDoubleClicks() {
        guard spaceClickMonitor == nil else { return }
        let spaces: Set<String> = [NSToolbarItem.Identifier.flexibleSpace.rawValue, NSToolbarItem.Identifier.space.rawValue]
        spaceClickMonitor = NSEvent.addLocalMonitorForEvents(matching: .leftMouseDown) { event in
            MainActor.assumeIsolated {
                guard event.clickCount == 2, let window = event.window,
                      var view = window.contentView?.superview?.hitTest(event.locationInWindow) else { return event }
                while "\(type(of: view))" != "NSToolbarItemViewer" {
                    guard let parent = view.superview else { return event }
                    view = parent
                }
                guard view.responds(to: NSSelectorFromString("item")),
                      let item = view.value(forKey: "item") as? NSToolbarItem, spaces.contains(item.itemIdentifier.rawValue),
                      let toolbar = item.toolbar ?? window.toolbar, toolbar.identifier.hasPrefix("scripter.main."),
                      !toolbar.customizationPaletteIsRunning else { return event }
                performTitleBarDoubleClick(in: window)
                return nil
            }
        }
    }

    /// Takes a new window's toolbar under this scheme, once SwiftUI has built it.
    static func adopt(in view: NSView) {
        _ = keepTitlebarBackgroundHidden
        letSpacesPassDoubleClicks()
        // A layout from before the search field became a regular item names one that no longer exists.
        UserDefaults.standard.removeObject(forKey: "toolbarLayout")
        // One from before focus mode became an item of its own gets it beside the paper style, where it was.
        if var layout = UserDefaults.standard.stringArray(forKey: "toolbarLayout.v2") {
            if let theme = layout.firstIndex(of: "theme"), !layout.contains("focus") { layout.insert("focus", at: theme + 1) }
            // The order that was the default then is not a choice of the user's: it gives way to today's.
            let formerDefault = layout.filter(ToolbarFit.defaultItems.contains) == ["element", "zoom", "theme", "focus", "titlePage", "preview", "export", "search"]
            if !formerDefault, UserDefaults.standard.object(forKey: key) == nil { UserDefaults.standard.set(layout, forKey: key) }
            UserDefaults.standard.removeObject(forKey: "toolbarLayout.v2")
        }
        if observers.isEmpty {
            for name in [NSToolbar.didRemoveItemNotification, NSToolbar.willAddItemNotification] {
                observers.append(NotificationCenter.default.addObserver(forName: name, object: nil, queue: .main) { note in
                    guard let toolbar = note.object as? NSToolbar, toolbar.identifier.hasPrefix("scripter.main.") else { return }
                    // The change itself lands after this notification.
                    DispatchQueue.main.async {
                        MainActor.assumeIsolated {
                            keepSearchVisible(in: toolbar)
                            if toolbar.customizationPaletteIsRunning { save(from: toolbar) } else { restore(toolbar) }
                        }
                    }
                })
            }
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) {
            MainActor.assumeIsolated {
                guard let toolbar = view.window?.toolbar else { return }
                toolbar.autosavesConfiguration = false
                if let layout = UserDefaults.standard.stringArray(forKey: key) { arrange(toolbar, as: layout) }
                keepSearchVisible(in: toolbar)
            }
        }
    }
}
