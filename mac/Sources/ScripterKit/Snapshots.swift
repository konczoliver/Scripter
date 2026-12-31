import AppKit
import Foundation

public struct ScriptSnapshot: Identifiable, Codable, Equatable, Sendable {
    public var id = UUID()
    public var name: String
    public var date = Date()
    public var text: String

    public init(name: String, text: String, date: Date = Date()) {
        self.name = name
        self.text = text
        self.date = date
    }

    public var wordCount: Int { FountainParser.parse(text).wordCount }
}

/// Keeps snapshots inside the .fountain file as boneyard blocks after the script, which other
/// Fountain programs skip as comments. The payload is base64, so it can never contain the `*/`
/// that would end the block, whatever the script has in it.
public enum SnapshotArchive {
    private static let marker = "scripter:snapshot"
    private static let blockRegex = try! NSRegularExpression(pattern: #"\n{0,2}/\* scripter:snapshot\s+([A-Za-z0-9+/=\s]+?)\s*\*/"#)

    /// A block that fails to decode stays in the text, where it is visible instead of lost.
    public static func split(_ file: String) -> (body: String, snapshots: [ScriptSnapshot]) {
        guard file.contains(marker) else { return (file, []) }
        var body = file as NSString
        var snapshots = [ScriptSnapshot]()
        let matches = blockRegex.matches(in: file, range: NSRange(location: 0, length: body.length))
        for match in matches.reversed() {
            guard let snapshot = decode(body.substring(with: match.range(at: 1))) else { continue }
            let tail = body.substring(from: NSMaxRange(match.range))
            // Other editors may add a final newline after the last block.
            let end = snapshots.isEmpty && tail.allSatisfy(\.isWhitespace) ? body.length : NSMaxRange(match.range)
            body = body.replacingCharacters(in: NSRange(location: match.range.location, length: end - match.range.location), with: "") as NSString
            snapshots.insert(snapshot, at: 0)
        }
        return (body as String, snapshots)
    }

    public static func join(body: String, snapshots: [ScriptSnapshot]) -> String {
        let blocks = snapshots.compactMap(encode)
        return blocks.isEmpty ? body : body + "\n\n" + blocks.joined(separator: "\n\n")
    }

    /// Whether the file can hold it: one that cannot be encoded is left out when the file is written.
    static func canKeep(_ snapshot: ScriptSnapshot) -> Bool {
        guard let kept = split(join(body: "", snapshots: [snapshot])).snapshots.first else { return false }
        return kept.id == snapshot.id && kept.name == snapshot.name && kept.text == snapshot.text
    }

    private static func encode(_ snapshot: ScriptSnapshot) -> String? {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        guard let json = try? encoder.encode(snapshot),
              let packed = try? (json as NSData).compressed(using: .zlib) else { return nil }
        let base64 = (packed as Data).base64EncodedString(options: [.lineLength76Characters, .endLineWithLineFeed])
        return "/* \(marker)\n\(base64)\n*/"
    }

    private static func decode(_ base64: String) -> ScriptSnapshot? {
        guard let packed = Data(base64Encoded: base64, options: .ignoreUnknownCharacters),
              let json = try? (packed as NSData).decompressed(using: .zlib) else { return nil }
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .iso8601
        return try? decoder.decode(ScriptSnapshot.self, from: json as Data)
    }
}

public final class SnapshotLibrary: ObservableObject {
    @Published public private(set) var items: [ScriptSnapshot]

    public init(items: [ScriptSnapshot] = []) {
        self.items = items
    }

    /// Newest first in the list; the file keeps them in the same order.
    @discardableResult
    public func add(name: String, text: String) -> ScriptSnapshot {
        let snapshot = ScriptSnapshot(name: name, text: text)
        items.insert(snapshot, at: 0)
        return snapshot
    }

    /// The version that has the text before `snapshot` takes its place: one that is there already, or else a new one.
    /// Nil, with nothing added, if the file could not hold it.
    func backUp(_ text: String, before snapshot: ScriptSnapshot, canKeep: (ScriptSnapshot) -> Bool) -> (version: ScriptSnapshot, isNew: Bool)? {
        if let version = version(withText: text) { return (version, false) }
        let backup = ScriptSnapshot(name: L("Visszaállítás előtt") + " (" + snapshot.name + ")", text: text)
        guard canKeep(backup) else { return nil }
        items.insert(backup, at: 0)
        return (backup, true)
    }

    public func rename(_ id: UUID, to name: String) {
        if let index = items.firstIndex(where: { $0.id == id }) { items[index].name = name }
    }

    public func delete(_ id: UUID) {
        items.removeAll { $0.id == id }
    }

    /// Exactly the same text: for `==`, an accented letter written as two characters is the same as one.
    func version(withText text: String) -> ScriptSnapshot? {
        items.first { $0.text.utf8.elementsEqual(text.utf8) }
    }

    /// Not one that is there already, as after deleting an earlier one.
    public var nextDefaultName: String {
        var number = items.count + 1
        while items.contains(where: { $0.name == String(format: L("%d. változat"), number) }) { number += 1 }
        return String(format: L("%d. változat"), number)
    }
}

/// Puts a version in place of the text, for the user and the assistant alike.
@MainActor
enum SnapshotRestore {
    enum Outcome: Equatable {
        /// The text is the same as the version already.
        case unchanged
        /// The present text is in no version and could not be saved as one, so it was left as it is.
        case notSaved
        case restored(before: ScriptSnapshot, isNew: Bool)
    }

    static func run(_ snapshot: ScriptSnapshot, in controller: EditorController, library: SnapshotLibrary,
                    canKeep: (ScriptSnapshot) -> Bool = SnapshotArchive.canKeep, replace: ((String) -> Void)? = nil) -> Outcome {
        let current = controller.text, text = ScreenplayDocument.clean(snapshot.text)
        guard text != current else { return .unchanged }
        guard let backup = library.backUp(current, before: snapshot, canKeep: canKeep) else { return .notSaved }
        if let replace { replace(text) } else { controller.replaceAll(with: text) }
        return .restored(before: backup.version, isNew: backup.isNew)
    }
}

/// Read-only, formatted view of a snapshot. Text can be selected and copied from it, not changed.
@MainActor
public final class SnapshotViewer: NSObject, ObservableObject, NSTextViewDelegate {
    public let textView = ScriptTextView(usingTextLayoutManager: false)
    public let scrollView = NSScrollView()
    @Published public private(set) var hasSelection = false
    private var styler = ScreenplayStyler()

    public override init() {
        super.init()
        textView.minSize = .zero
        textView.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: .greatestFiniteMagnitude)
        textView.isVerticallyResizable = true
        textView.isHorizontallyResizable = false
        textView.autoresizingMask = .width
        textView.textContainer?.widthTracksTextView = false
        textView.textContainer?.lineFragmentPadding = 0
        textView.isRichText = false
        textView.isEditable = false
        textView.isSelectable = true
        textView.usesFindBar = true
        textView.drawsBackground = true
        textView.backgroundColor = .textBackgroundColor
        textView.delegate = self
        AppStyle.applySelectionColors(to: textView, theme: .classic)
        scrollView.documentView = textView
        scrollView.hasVerticalScroller = true
        scrollView.drawsBackground = true
        scrollView.backgroundColor = .textBackgroundColor
        scrollView.automaticallyAdjustsContentInsets = false
        textView.paperWidth = styler.paperWidth
        textView.paperLineHeight = styler.lineHeight
    }

    public func setTheme(_ theme: EditorTheme) {
        styler.theme = theme
        textView.theme = theme
        scrollView.backgroundColor = theme.desk
        AppStyle.applySelectionColors(to: textView, theme: theme)
        restyle()
    }

    public func show(_ text: String) {
        textView.string = text
        restyle()
        textView.setSelectedRange(NSRange(location: 0, length: 0))
        scrollToTop()
        // Once more after the new text has been laid out, which can move the position.
        DispatchQueue.main.async { [weak self] in
            MainActor.assumeIsolated { self?.scrollToTop() }
        }
    }

    private func scrollToTop() {
        // The document view does not necessarily start at the clip view's origin.
        scrollView.contentView.scroll(to: NSPoint(x: 0, y: textView.frame.minY))
        scrollView.reflectScrolledClipView(scrollView.contentView)
    }

    public func setFontSize(_ size: CGFloat) {
        guard size != styler.fontSize else { return }
        styler.fontSize = size
        textView.paperWidth = styler.paperWidth
        textView.paperLineHeight = styler.lineHeight
        restyle()
    }

    private func restyle() {
        guard let storage = textView.textStorage else { return }
        storage.beginEditing()
        for line in FountainParser.parse(textView.string).lines { styler.style(line, in: storage) }
        storage.endEditing()
    }

    public var selectedText: String {
        (textView.string as NSString).substring(with: textView.selectedRange())
    }

    /// The selection, or the whole snapshot when nothing is selected.
    public func copyToPasteboard() {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(hasSelection ? selectedText : textView.string, forType: .string)
    }

    public func textViewDidChangeSelection(_ notification: Notification) {
        let selected = textView.selectedRange().length > 0
        if selected != hasSelection { hasSelection = selected }
    }
}
