import AppKit
import Combine

public final class ScriptTextView: NSTextView {
    var paperWidth: CGFloat = 0 { didSet { updateInsets() } }
    var theme = EditorTheme.classic { didSet { needsDisplay = true } }
    var paperLineHeight: CGFloat = 18 { didSet { needsDisplay = true } }

    public override func drawBackground(in rect: NSRect) {
        let isDark = effectiveAppearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua
        theme.drawPaper(in: rect, bounds: bounds, origin: textContainerOrigin, textWidth: paperWidth,
                        lineHeight: paperLineHeight, isDark: isDark)
    }

    /// Gets the first say on Find Next/Previous, so they can step through a character's occurrences.
    var findActionHandler: ((NSTextFinder.Action) -> Bool)?

    public override func performTextFinderAction(_ sender: Any?) {
        if let tag = (sender as? NSValidatedUserInterfaceItem)?.tag, let action = NSTextFinder.Action(rawValue: tag),
           findActionHandler?(action) == true { return }
        super.performTextFinderAction(sender)
    }

    /// Has a say in what the find bar puts in the place of a match.
    var replacementFilter: ((NSRange, String) -> String)?
    /// The find bar's replacements, by place, between asking and doing.
    private(set) var replacements = [Int: String]()

    /// NSTextView is the find bar's client, but says so only to Objective-C: `super` has to be called by hand.
    /// Undo is told the changed text as well, since its length can differ.
    @objc(shouldReplaceCharactersInRanges:withStrings:)
    func shouldReplaceCharacters(inRanges ranges: [NSValue], with strings: [String]) -> Bool {
        typealias Method = @convention(c) (AnyObject, Selector, NSArray, NSArray) -> Bool
        let selector = #selector(shouldReplaceCharacters(inRanges:with:))
        guard let method = class_getMethodImplementation(NSTextView.self, selector) else { return false }
        let filtered = zip(ranges, strings).map { replacementFilter?($0.rangeValue, $1) ?? $1 }
        replacements = Dictionary(zip(ranges.map(\.rangeValue.location), filtered), uniquingKeysWith: { first, _ in first })
        let isAllowed = unsafeBitCast(method, to: Method.self)(self, selector, ranges as NSArray, filtered as NSArray)
        if !isAllowed { replacements = [:] }
        return isAllowed
    }

    public override func replaceCharacters(in range: NSRange, with string: String) {
        super.replaceCharacters(in: range, with: replacements.removeValue(forKey: range.location) ?? string)
    }

    private static let topMargin: CGFloat = 48
    private static let statusBubbleRoom: CGFloat = 52
    /// AppKit applies this inset at both ends. The top is put back by textContainerOrigin, which
    /// leaves extra room at the bottom, so the end of the script clears the status bubbles.
    private static let verticalInset: CGFloat = 72

    private static let minimumSideMargin: CGFloat = 24
    private var centeredOriginX = minimumSideMargin

    public override var textContainerOrigin: NSPoint {
        NSPoint(x: centeredOriginX, y: Self.topMargin)
    }

    /// Keeps a caret on the line being typed clear of the status bubbles.
    public override func scrollToVisible(_ rect: NSRect) -> Bool {
        var padded = rect
        padded.size.height += Self.statusBubbleRoom
        return super.scrollToVisible(padded)
    }

    /// When everything fits, nothing should be scrolled; a leftover offset shows as a gap under the sheet.
    private func alignShortTextWithClipView() {
        guard let scrollView = enclosingScrollView else { return }
        let clip = scrollView.contentView
        if frame.height <= clip.bounds.height + 0.5, clip.bounds.minY != frame.minY {
            clip.scroll(to: NSPoint(x: clip.bounds.minX, y: frame.minY))
            scrollView.reflectScrolledClipView(clip)
        }
    }

    /// A pinch on the text changes the text size, one step at a time.
    var onPinch: ((CGFloat) -> Void)?
    private var pinchAmount: CGFloat = 0

    public override func magnify(with event: NSEvent) {
        guard let onPinch else { return super.magnify(with: event) }
        pinchAmount += event.magnification
        if abs(pinchAmount) >= 0.08 {
            onPinch(pinchAmount > 0 ? 1 : -1)
            pinchAmount = 0
        }
    }

    var onSmartZoom: (() -> Void)?

    public override func smartMagnify(with event: NSEvent) {
        smartZoom(at: convert(event.locationInWindow, from: nil))
    }

    /// Changes the size, leaving the line under the point where it is.
    func smartZoom(at point: NSPoint) {
        guard let onSmartZoom else { return }
        let character = characterIndexForInsertion(at: point)
        let offset = point.y - visibleRect.minY
        onSmartZoom()
        guard let layoutManager, let container = textContainer, let clip = enclosingScrollView?.contentView else { return }
        let range = NSRange(location: min(character, (string as NSString).length), length: 0)
        layoutManager.ensureLayout(forCharacterRange: NSRange(location: 0, length: range.location))
        let glyphs = layoutManager.glyphRange(forCharacterRange: range, actualCharacterRange: nil)
        let lineY = layoutManager.boundingRect(forGlyphRange: glyphs, in: container).minY + textContainerOrigin.y
        var target = clip.bounds
        target.origin.y = frame.minY + lineY - offset
        clip.scroll(to: clip.constrainBoundsRect(target).origin)
        enclosingScrollView?.reflectScrolledClipView(clip)
    }


    /// Called once, when the view first gets a window, before that window has appeared on screen.
    var onFirstWindow: ((NSWindow) -> Void)?

    public override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        guard let window, let onFirstWindow else { return }
        self.onFirstWindow = nil
        onFirstWindow(window)
    }

    private var scrollFrameObserver: NSObjectProtocol?

    /// The scroll view can change height without the document view hearing of it, which would
    /// leave the sheet ending above the bottom of the window.
    public override func viewDidMoveToSuperview() {
        super.viewDidMoveToSuperview()
        guard scrollFrameObserver == nil, let scrollView = enclosingScrollView else { return }
        scrollView.postsFrameChangedNotifications = true
        scrollFrameObserver = NotificationCenter.default.addObserver(
            forName: NSView.frameDidChangeNotification, object: scrollView, queue: .main
        ) { [weak self] _ in
            MainActor.assumeIsolated {
                self?.sizeToFit()
                self?.alignShortTextWithClipView()
            }
        }
    }

    public override func setFrameSize(_ newSize: NSSize) {
        // The sheet runs to the bottom of the window even when the script is shorter than that.
        var size = newSize
        if let scrollView = enclosingScrollView { size.height = max(size.height, scrollView.frame.height) }
        super.setFrameSize(size)
        alignShortTextWithClipView()
        updateInsets()
    }

    /// The column has a fixed width and is centered through textContainerOrigin alone. A wide
    /// textContainerInset is no good for this: past some 150 points AppKit places clicks and drags too far
    /// to the right. And a width that follows the view by way of a rounded inset differs by a point from
    /// one window width to the next, making lines close to the full width wrap back and forth.
    /// Focus mode keeps the line being typed in the middle of the view, so the text needs room under its end.
    var typewriterRoom = false { didSet { updateInsets(); sizeToFit() } }

    /// The format items on top of the text's own context menu.
    var onFormat: ((Markup) -> Void)?

    /// A screenplay is set in Courier, left to right and top to bottom: the system's Font submenu, with the font panel, the
    /// colors and the vertical layout, has nothing to offer here.
    static let lockedLayoutActions: Set<Selector> = [
        #selector(NSFontManager.orderFrontFontPanel(_:)), #selector(NSApplication.orderFrontColorPanel(_:)),
        #selector(NSTextView.changeLayoutOrientation(_:)),
    ]

    private static func withoutLayoutItems(_ menu: NSMenu) -> NSMenu {
        for item in menu.items.reversed() {
            if let action = item.action, lockedLayoutActions.contains(action) {
                menu.removeItem(item)
            } else if let submenu = item.submenu,
                      submenu.items.contains(where: { $0.action.map(lockedLayoutActions.contains) ?? false || $0.submenu?.items.contains { $0.action.map(lockedLayoutActions.contains) ?? false } == true }) {
                menu.removeItem(item)
            }
        }
        // No separator left at either end, nor two in a row.
        while let first = menu.items.first, first.isSeparatorItem { menu.removeItem(first) }
        for (index, item) in menu.items.enumerated().reversed() where item.isSeparatorItem && (index == menu.items.count - 1 || menu.items[index + 1].isSeparatorItem) {
            menu.removeItem(item)
        }
        return menu
    }

    public override func changeFont(_ sender: Any?) {}
    public override func changeAttributes(_ sender: Any?) {}
    public override func changeColor(_ sender: Any?) {}
    public override func changeLayoutOrientation(_ sender: Any?) {}
    public override func setLayoutOrientation(_ orientation: NSLayoutManager.TextLayoutOrientation) {
        super.setLayoutOrientation(.horizontal)
    }

    public override func menu(for event: NSEvent) -> NSMenu? {
        let menu = Self.withoutLayoutItems(super.menu(for: event) ?? NSMenu())
        guard onFormat != nil, isEditable else { return menu }
        for (index, markup) in Markup.allCases.enumerated() {
            let item = NSMenuItem(title: markup.displayName, action: #selector(formatFromMenu(_:)), keyEquivalent: "")
            item.representedObject = index
            item.target = self
            menu.insertItem(item, at: index)
        }
        var after = Markup.allCases.count
        if let state = dualDialogueState?() {
            let item = NSMenuItem(title: L("Kettős párbeszéd"), action: #selector(dualDialogueFromMenu(_:)), keyEquivalent: "d")
            item.keyEquivalentModifierMask = [.command, .shift]
            item.target = self
            item.state = state.isOn ? .on : .off
            menu.insertItem(.separator(), at: after)
            menu.insertItem(item, at: after + 1)
            after += 2
        }
        menu.insertItem(.separator(), at: after)
        return menu
    }

    var onDualDialogue: (() -> Void)?
    var dualDialogueState: (() -> ScriptTools.DualDialogue)?

    @objc private func dualDialogueFromMenu(_ item: NSMenuItem) {
        onDualDialogue?()
    }

    public override func validateMenuItem(_ item: NSMenuItem) -> Bool {
        if item.action == #selector(dualDialogueFromMenu(_:)) { return dualDialogueState?().isAvailable ?? false }
        return super.validateMenuItem(item)
    }

    @objc private func formatFromMenu(_ item: NSMenuItem) {
        guard let index = item.representedObject as? Int else { return }
        onFormat?(Markup.allCases[index])
    }

    /// The inverted colors are for a selection that is in use. While the window or the text is not active, AppKit
    /// puts its gray behind the selection, and on that the text keeps its own colors.
    public override var selectedTextAttributes: [NSAttributedString.Key: Any] {
        get {
            var attributes = super.selectedTextAttributes
            if let window, !window.isKeyWindow || window.firstResponder !== self { attributes[.foregroundColor] = nil }
            return attributes
        }
        set { super.selectedTextAttributes = newValue }
    }

    private func updateInsets() {
        // AppKit puts the inset at both ends; the top is fixed by textContainerOrigin, so this is room at the bottom.
        let bottom = typewriterRoom ? max(Self.verticalInset, (enclosingScrollView?.contentView.bounds.height ?? 0) / 2 + Self.topMargin) : Self.verticalInset
        if textContainerInset != NSSize(width: 0, height: bottom) {
            textContainerInset = NSSize(width: 0, height: bottom)
        }
        if let textContainer {
            let width = max(0, min(paperWidth + 1, bounds.width - 2 * Self.minimumSideMargin))
            if textContainer.size.width != width { textContainer.size.width = width }
        }
        let originX = max(Self.minimumSideMargin, ((bounds.width - paperWidth) / 2).rounded())
        if centeredOriginX != originX {
            centeredOriginX = originX
            invalidateTextContainerOrigin()
            needsDisplay = true
            // The caret follows only a change of layout, and moving the text is none.
            updateInsertionPointStateAndRestartTimer(true)
        }
    }
}

/// Turns parsed lines into text attributes. Everything is sized in screenplay character columns.
@MainActor
struct ScreenplayStyler {
    var fontSize: CGFloat = 14 { didSet { rebuildFonts() } }
    var theme = EditorTheme.classic
    private(set) var charWidth: CGFloat = 8.4
    private var fonts = [InlineStyle: NSFont]()

    init() { rebuildFonts() }

    var paperWidth: CGFloat { charWidth * 60 }
    var lineHeight: CGFloat { (fontSize * 1.25).rounded() }

    private mutating func rebuildFonts() {
        let regular = NSFont(name: "Courier New", size: fontSize) ?? .monospacedSystemFont(ofSize: fontSize, weight: .regular)
        let manager = NSFontManager.shared
        let bold = manager.convert(regular, toHaveTrait: .boldFontMask)
        fonts = [
            []: regular,
            .bold: bold,
            .italic: manager.convert(regular, toHaveTrait: .italicFontMask),
            [.bold, .italic]: manager.convert(bold, toHaveTrait: .italicFontMask),
        ]
        charWidth = ("M" as NSString).size(withAttributes: [.font: regular]).width
    }

    func font(_ style: InlineStyle) -> NSFont {
        fonts[style.subtracting(.underline)] ?? fonts[[]]!
    }

    func attributes(for kind: ElementKind) -> [NSAttributedString.Key: Any] {
        let paragraph = NSMutableParagraphStyle()
        paragraph.minimumLineHeight = lineHeight
        paragraph.maximumLineHeight = lineHeight
        func indent(_ start: CGFloat, width: CGFloat? = nil) {
            paragraph.firstLineHeadIndent = start * charWidth
            paragraph.headIndent = start * charWidth
            if let width { paragraph.tailIndent = (start + width) * charWidth }
        }
        var font = self.font([])
        var color = theme.text
        switch kind {
        case .sceneHeading:
            font = self.font(.bold)
            color = theme.heading
        case .character:
            indent(22)
            color = theme.character
        case .parenthetical:
            indent(16, width: 25)
            color = theme.parenthetical
        case .dialogue:
            indent(10, width: 35)
            color = theme.dialogue
        case .transition:
            paragraph.alignment = .right
            color = theme.transition
        case .centered: paragraph.alignment = .center
        case .lyrics: font = self.font(.italic)
        case .section:
            font = self.font(.bold)
            color = theme.section
        case .synopsis:
            font = self.font(.italic)
            color = theme.synopsis
        case .pageBreak, .comment, .titlePage:
            color = theme.synopsis
        case .blank, .action:
            break
        }
        return [.font: font, .foregroundColor: color, .paragraphStyle: paragraph]
    }

    func style(_ line: Line, in storage: NSTextStorage) {
        let ns = storage.string as NSString
        let full = ns.lineRange(for: line.range)
        var attributes = attributes(for: line.kind)
        attributes[.underlineStyle] = nil
        storage.setAttributes(attributes, range: full)
        guard line.range.length > 0 else { return }

        if line.kind != .titlePage && line.kind != .pageBreak && line.text.contains(where: { $0 == "*" || $0 == "_" }) {
            let base = attributes[.font] as? NSFont == font(.bold) ? InlineStyle.bold : []
            let (styles, markup) = Emphasis.scan(line.text)
            var i = 0
            while i < styles.count {
                var end = i + 1
                while end < styles.count, styles[end] == styles[i], markup[end] == markup[i] { end += 1 }
                let range = NSRange(location: line.range.location + i, length: end - i)
                if markup[i] {
                    storage.addAttribute(.foregroundColor, value: theme.marker, range: range)
                } else if !styles[i].isEmpty {
                    storage.addAttribute(.font, value: font(styles[i].union(base)), range: range)
                    if styles[i].contains(.underline) {
                        storage.addAttribute(.underlineStyle, value: NSUnderlineStyle.single.rawValue, range: range)
                    }
                }
                i = end
            }
        }
        if line.markerLength > 0 {
            let length = min(line.markerLength, line.range.length)
            storage.addAttribute(.foregroundColor, value: theme.marker,
                                 range: NSRange(location: line.range.location, length: length))
        }
        for hidden in line.hidden {
            storage.addAttribute(.foregroundColor, value: theme.note,
                                 range: NSRange(location: line.range.location + hidden.location, length: hidden.length))
        }
    }
}

public struct ScriptStats: Equatable, Sendable {
    public var pages = 1
    public var scenes = 0
    public var words = 0
    public var characters = 0
}

@MainActor
public final class EditorController: NSObject, ObservableObject, NSTextViewDelegate, NSTextStorageDelegate {
    public let textView: ScriptTextView
    public let scrollView: NSScrollView

    @Published public private(set) var scenes = [SceneInfo]()
    @Published public private(set) var characters = [CharacterInfo]()
    @Published public private(set) var stats = ScriptStats()
    @Published public private(set) var currentKind = ElementKind.action
    /// Whether the speech the caret is in stands beside the one before it, and whether it could.
    @Published public private(set) var dualDialogue = ScriptTools.DualDialogue(isOn: false, isAvailable: false)
    @Published public private(set) var currentSceneID: Int?
    @Published public private(set) var isEmpty = true
    @Published public private(set) var selectedCharacter: String?
    @Published public private(set) var occurrences = [CharacterOccurrence]()
    @Published public private(set) var currentOccurrence: Int?
    @Published public private(set) var searchQuery: String?
    @Published public private(set) var notes = [NoteInfo]()
    public var onFindRequest: (() -> Void)?

    public var onTextChange: ((String) -> Void)?
    public var undoManagerProvider: (() -> UndoManager?)?
    /// See AssistantEdits.
    var assistantEditCount = 0
    public var pageFormat = PageFormat.a4 {
        didSet { if pageFormat != oldValue { updateOutline() } }
    }

    private var styler = ScreenplayStyler()
    public private(set) var parsed = Screenplay.empty
    private var isApplyingEdit = false
    private var typedOneCharacter = false
    private var ghostRange: NSRange?
    private var caretLine = -1
    private var outlineWork: DispatchWorkItem?
    /// Characters replaced since the last restyle. New text has no styling of its own, even
    /// when its lines read the same as before, as after replacing or undoing the whole text.
    private var editedRange: NSRange?

    public override init() {
        let textView = ScriptTextView(usingTextLayoutManager: false)
        self.textView = textView
        scrollView = NSScrollView()
        super.init()

        textView.minSize = .zero
        textView.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: .greatestFiniteMagnitude)
        textView.isVerticallyResizable = true
        textView.isHorizontallyResizable = false
        textView.autoresizingMask = .width
        textView.textContainer?.widthTracksTextView = false
        textView.textContainer?.lineFragmentPadding = 0
        textView.layoutManager?.allowsNonContiguousLayout = true
        textView.isRichText = false
        textView.usesFontPanel = false
        textView.allowsUndo = true
        textView.usesFindBar = true
        textView.replacementFilter = { [weak self] match, replacement in
            self.map { ScriptTools.replacement(for: match, in: $0.parsed, with: replacement) } ?? replacement
        }
        textView.isIncrementalSearchingEnabled = true
        textView.isAutomaticQuoteSubstitutionEnabled = false
        textView.isAutomaticDashSubstitutionEnabled = false
        textView.isAutomaticTextReplacementEnabled = false
        textView.isAutomaticSpellingCorrectionEnabled = false
        // Marked, never corrected: a screenplay is full of names and slang that no dictionary knows.
        textView.isContinuousSpellCheckingEnabled = true
        textView.isGrammarCheckingEnabled = false
        textView.drawsBackground = true
        textView.backgroundColor = .textBackgroundColor
        textView.insertionPointColor = .labelColor
        textView.delegate = self
        textView.textStorage?.delegate = self
        AppStyle.applySelectionColors(to: textView, theme: .classic)

        scrollView.documentView = textView
        scrollView.hasVerticalScroller = true
        scrollView.drawsBackground = true
        scrollView.backgroundColor = .textBackgroundColor
        scrollView.automaticallyAdjustsContentInsets = false

        textView.paperWidth = styler.paperWidth
        textView.paperLineHeight = styler.lineHeight
        textView.typingAttributes = styler.attributes(for: .action)
        textView.findActionHandler = { [weak self] action in
            guard let self else { return false }
            if action == .showFindInterface, let request = self.onFindRequest {
                request()
                return true
            }
            guard self.hasOccurrenceMode else { return false }
            switch action {
            case .nextMatch: self.stepOccurrence(by: 1)
            case .previousMatch: self.stepOccurrence(by: -1)
            default: return false
            }
            return true
        }
    }

    public var text: String { textView.string }

    // MARK: Commands

    /// Replaces the whole text without touching undo: for loading a document.
    public func load(_ text: String) {
        textView.string = text
        parsed = FountainParser.parse(text, caretLocation: 0)
        styleAll()
        textView.setSelectedRange(NSRange(location: 0, length: 0))
        textView.undoManager?.removeAllActions(withTarget: textView)
        afterTextChange()
        updateOutline()
    }

    /// Replaces the whole text as a single undoable edit. Only what differs is changed, the caret stays at the text
    /// it was in unless told otherwise, and undo brings back the caret and the view as they were.
    public func replaceAll(with text: String, caret: Int? = nil, keepingView: Bool = false) {
        let old = textView.string as NSString, new = text as NSString
        guard old as String != text else { return }
        let shared = min(old.length, new.length)
        var prefix = 0, suffix = 0
        while prefix < shared, old.character(at: prefix) == new.character(at: prefix) { prefix += 1 }
        while suffix < shared - prefix, old.character(at: old.length - 1 - suffix) == new.character(at: new.length - 1 - suffix) { suffix += 1 }
        // Never through the middle of a character written as two units, such as an emoji.
        if prefix > 0, UTF16.isLeadSurrogate(old.character(at: prefix - 1)) { prefix -= 1 }
        if suffix > 0, UTF16.isTrailSurrogate(old.character(at: old.length - suffix)) { suffix -= 1 }

        let selection = textView.selectedRange()
        var target = caret ?? selection.location
        if caret == nil, target >= old.length - suffix { target += new.length - old.length }
        let origin = scrollView.contentView.bounds.origin
        // Registered before the text's own undo, so it runs after that.
        textView.undoManager?.registerUndo(withTarget: textView) { [weak self] textView in
            MainActor.assumeIsolated {
                guard NSMaxRange(selection) <= (textView.string as NSString).length else { return }
                textView.setSelectedRange(selection)
                self?.scroll(to: origin)
            }
        }
        apply(TextEdit(range: NSRange(location: prefix, length: old.length - prefix - suffix),
                       replacement: new.substring(with: NSRange(location: prefix, length: new.length - prefix - suffix)),
                       caret: min(max(0, target), new.length)), exactly: true)
        if keepingView { scroll(to: origin) }
    }

    private func scroll(to origin: NSPoint) {
        if let layoutManager = textView.layoutManager, let container = textView.textContainer { layoutManager.ensureLayout(for: container) }
        let clip = scrollView.contentView
        clip.scroll(to: clip.constrainBoundsRect(NSRect(origin: origin, size: clip.bounds.size)).origin)
        scrollView.reflectScrolledClipView(clip)
    }

    /// Writes the scene numbers into the headings, or takes them out. The caret stays on its line, the view where it is.
    public func setSceneNumbersLocked(_ locked: Bool) {
        let changed = locked ? ScriptTools.lockSceneNumbers(in: text) : ScriptTools.unlockSceneNumbers(in: text)
        let caret = textView.selectedRange().location
        let before = FountainParser.parse(text), after = FountainParser.parse(changed)
        let line = before.lineIndex(at: caret)
        guard before.lines.indices.contains(line), after.lines.indices.contains(line) else { return replaceAll(with: changed) }
        let range = after.lines[line].range
        replaceAll(with: changed, caret: range.location + min(caret - before.lines[line].range.location, range.length), keepingView: true)
        updateOutline()
    }

    /// Inserts text at the caret as one undoable edit.
    public func insertAtCaret(_ inserted: String) {
        let range = textView.selectedRange()
        apply(TextEdit(range: range, replacement: inserted, caret: range.location + (inserted as NSString).length))
    }

    public func setFontSize(_ size: CGFloat) {
        guard size != styler.fontSize else { return }
        styler.fontSize = size
        textView.paperWidth = styler.paperWidth
        textView.paperLineHeight = styler.lineHeight
        styleAll()
        updateTypingAttributes()
    }

    public func setTheme(_ theme: EditorTheme) {
        styler.theme = theme
        textView.theme = theme
        textView.insertionPointColor = theme.heading
        scrollView.backgroundColor = theme.desk
        AppStyle.applySelectionColors(to: textView, theme: theme)
        styleAll()
        updateTypingAttributes()
        highlightOccurrences()
    }

    /// The Format menu: markup on the selection, or off it.
    public func format(_ markup: Markup) {
        guard let edit = ScriptTools.toggle(markup, in: text, selection: textView.selectedRange()) else { return }
        textView.window?.makeFirstResponder(textView)
        apply(edit)
    }

    /// Puts the speech the caret is in beside the one before it, or back under it.
    public func toggleDualDialogue() {
        guard let edit = ScriptTools.toggleDualDialogue(in: text, caret: textView.selectedRange().location) else { return }
        textView.window?.makeFirstResponder(textView)
        apply(edit)
    }

    // MARK: Focus mode

    /// Everything but the paragraph being written is dimmed, and the line being typed stays in the middle.
    public private(set) var focusMode = false
    private var focusedParagraph: NSRange?

    public func setFocusMode(_ on: Bool) {
        guard on != focusMode else { return }
        focusMode = on
        focusedParagraph = nil
        textView.typewriterRoom = on
        highlightOccurrences()
        if on { centerCaret() }
    }

    /// The lines between the blank lines around the caret.
    private func currentParagraph() -> NSRange {
        let string = textView.string as NSString
        let caret = min(textView.selectedRange().location, string.length)
        let before = string.range(of: "\n\n", options: .backwards, range: NSRange(location: 0, length: caret))
        let after = string.range(of: "\n\n", options: [], range: NSRange(location: caret, length: string.length - caret))
        let start = before.location == NSNotFound ? 0 : NSMaxRange(before)
        let end = after.location == NSNotFound ? string.length : after.location
        return NSRange(location: start, length: max(0, end - start))
    }

    private func updateFocus() {
        guard focusMode, currentParagraph() != focusedParagraph else { return }
        highlightOccurrences()
    }

    /// Scrolls the caret's line to the middle of the view.
    private func centerCaret() {
        guard focusMode, let layoutManager = textView.layoutManager, let container = textView.textContainer,
              let clip = textView.enclosingScrollView?.contentView else { return }
        let length = (textView.string as NSString).length
        let caret = min(textView.selectedRange().location, length)
        layoutManager.ensureLayout(forCharacterRange: NSRange(location: 0, length: caret))
        var line = layoutManager.extraLineFragmentRect
        if caret < length || line.isEmpty, length > 0 {
            line = layoutManager.lineFragmentRect(forGlyphAt: layoutManager.glyphIndexForCharacter(at: min(caret, length - 1)), effectiveRange: nil)
        }
        _ = container
        var bounds = clip.bounds
        bounds.origin.y = max(0, line.midY + textView.textContainerOrigin.y - bounds.height / 2)
        clip.scroll(to: clip.constrainBoundsRect(bounds).origin)
        textView.enclosingScrollView?.reflectScrolledClipView(clip)
    }

    public func setCurrentElement(_ kind: ElementKind) {
        guard let edit = FountainEditing.convert(in: text, caret: textView.selectedRange().location, to: kind) else { return }
        apply(edit)
    }

    public func reveal(scene: SceneInfo) {
        let location = min(scene.location, (text as NSString).length)
        textView.window?.makeFirstResponder(textView)
        textView.setSelectedRange(NSRange(location: location, length: 0))
        scrollToTop(location)
    }

    /// Puts the line at the top of the view; plain scrollRangeToVisible would leave a scene at the bottom edge.
    private func scrollToTop(_ location: Int) {
        guard let layoutManager = textView.layoutManager, let container = textView.textContainer else { return }
        let range = NSRange(location: location, length: 0)
        layoutManager.ensureLayout(forCharacterRange: NSRange(location: 0, length: location))
        let glyphs = layoutManager.glyphRange(forCharacterRange: range, actualCharacterRange: nil)
        let rect = layoutManager.boundingRect(forGlyphRange: glyphs, in: container)
        let clip = scrollView.contentView
        var target = clip.bounds
        // In the clip view's coordinates: the document view does not necessarily start at its origin.
        target.origin.y = textView.frame.minY + max(0, rect.minY + textView.textContainerOrigin.y - 16)
        clip.scroll(to: clip.constrainBoundsRect(target).origin)
        scrollView.reflectScrolledClipView(clip)
    }

    public func findNext(forward: Bool) {
        let item = NSMenuItem()
        item.tag = (forward ? NSTextFinder.Action.nextMatch : .previousMatch).rawValue
        textView.performTextFinderAction(item)
    }

    public func pdfPosition(of scene: SceneInfo) -> (page: Int, y: Double)? {
        let pages = Paginator.paginate(FountainParser.parse(text), format: pageFormat)
        return Paginator.position(ofSceneAt: scene.location, in: pages, format: pageFormat)
    }

    // MARK: Character occurrences

    /// Marks every occurrence of the name in the text and goes to the first. Nil clears it all.
    public func selectCharacter(_ name: String?) {
        searchQuery = nil
        selectedCharacter = name
        occurrences = name.map { FountainParser.parse(text).occurrences(of: $0) } ?? []
        currentOccurrence = nil
        if occurrences.isEmpty {
            highlightOccurrences()
        } else {
            showOccurrence(at: 0)
        }
    }

    public var hasOccurrenceMode: Bool { selectedCharacter != nil || searchQuery != nil }

    /// Marks every match of the text while it is being typed. The search field keeps the focus.
    public func search(_ query: String) {
        selectedCharacter = nil
        searchQuery = query.isEmpty ? nil : query
        occurrences = FountainParser.parse(text).occurrences(matching: query)
        currentOccurrence = nil
        if occurrences.isEmpty {
            highlightOccurrences()
        } else {
            let caret = textView.selectedRange().location
            showOccurrence(at: occurrences.firstIndex { $0.range.location >= caret } ?? 0, takeFocus: false)
        }
    }

    public func showOccurrence(at index: Int, takeFocus: Bool = true) {
        guard occurrences.indices.contains(index) else { return }
        currentOccurrence = index
        highlightOccurrences()
        let range = occurrences[index].range
        // The current match is marked by color alone, not selected: a click in the sidebar or the
        // search field keeps the focus away from the text, and an inactive selection is gray.
        if takeFocus {
            textView.setSelectedRange(NSRange(location: NSMaxRange(range), length: 0))
            // After the click that got us here has finished, or the list would take the focus back.
            DispatchQueue.main.async { [weak self] in
                guard let self else { return }
                self.textView.window?.makeFirstResponder(self.textView)
            }
        }
        textView.scrollRangeToVisible(range)
        if textView.window != nil { textView.showFindIndicator(for: range) }
    }

    public func stepOccurrence(by step: Int, takeFocus: Bool = true) {
        guard !occurrences.isEmpty else { return }
        let count = occurrences.count
        showOccurrence(at: ((currentOccurrence ?? -step.signum()) + step + count) % count, takeFocus: takeFocus)
    }

    private func highlightOccurrences() {
        guard let layoutManager = textView.layoutManager else { return }
        let length = (textView.string as NSString).length
        layoutManager.removeTemporaryAttribute(.backgroundColor, forCharacterRange: NSRange(location: 0, length: length))
        layoutManager.removeTemporaryAttribute(.foregroundColor, forCharacterRange: NSRange(location: 0, length: length))
        if focusMode {
            let paragraph = currentParagraph()
            focusedParagraph = paragraph
            let dimmed = [NSAttributedString.Key.foregroundColor: styler.theme.text.withAlphaComponent(0.28)]
            layoutManager.addTemporaryAttributes(dimmed, forCharacterRange: NSRange(location: 0, length: paragraph.location))
            layoutManager.addTemporaryAttributes(dimmed, forCharacterRange: NSRange(location: NSMaxRange(paragraph), length: length - NSMaxRange(paragraph)))
        }
        for (index, occurrence) in occurrences.enumerated() where NSMaxRange(occurrence.range) <= length {
            let attributes: [NSAttributedString.Key: Any] = index == currentOccurrence
                ? [.backgroundColor: styler.theme.text, .foregroundColor: styler.theme.paper]
                : [.backgroundColor: styler.theme.highlight]
            layoutManager.addTemporaryAttributes(attributes, forCharacterRange: occurrence.range)
        }
    }

    private func refreshOccurrences(in play: Screenplay) {
        guard hasOccurrenceMode else { return }
        let oldLocation = currentOccurrence.flatMap { occurrences.indices.contains($0) ? occurrences[$0].range.location : nil } ?? 0
        let fresh = selectedCharacter.map { play.occurrences(of: $0) } ?? play.occurrences(matching: searchQuery ?? "")
        if fresh != occurrences {
            occurrences = fresh
            currentOccurrence = fresh.isEmpty ? nil : fresh.firstIndex { $0.range.location >= oldLocation } ?? fresh.count - 1
        }
        highlightOccurrences()
    }

    /// `name`: the document's, for the top of the pages; `title` is for the PDF's own data.
    /// `revisedSince`: the text the revision marks compare with, if any.
    public func pdfData(title: String?, name: String? = nil, revisedSince base: String? = nil) -> Data {
        let revised = base.map { ScriptTools.revisedLines(from: $0, to: text) } ?? []
        return PDFRenderer.render(FountainParser.parse(text), format: pageFormat, title: title, name: name, revised: revised, options: .current)
    }

    /// Puts the caret at a place in the text and brings it into view, as for a note in the scene list.
    public func reveal(location: Int) {
        let location = min(location, (text as NSString).length)
        textView.window?.makeFirstResponder(textView)
        textView.setSelectedRange(NSRange(location: location, length: 0))
        scrollToTop(location)
    }

    /// The scene list's drag, as one undoable edit.
    public func moveScenes(from offsets: IndexSet, to destination: Int) {
        guard let moved = ScriptTools.moveScenes(in: text, from: offsets, to: destination), moved != text else { return }
        // The caret goes with the scene.
        let scenes = FountainParser.parse(moved).scenes
        let target = min(max(0, destination - offsets.filter { $0 < destination }.count), scenes.count - 1)
        replaceAll(with: moved, caret: scenes[target].location)
        updateOutline()
    }

    /// `exactly`: without the capitals that text typed into a heading or a name gets.
    private func apply(_ edit: TextEdit, exactly: Bool = false) {
        if edit.range.length == 0, edit.replacement.isEmpty {
            // Only the caret moves, so the document must not count as edited.
            textView.setSelectedRange(NSRange(location: edit.caret, length: 0))
            textView.scrollRangeToVisible(textView.selectedRange())
            return
        }
        isApplyingEdit = exactly
        guard textView.shouldChangeText(in: edit.range, replacementString: edit.replacement) else {
            isApplyingEdit = false
            return
        }
        isApplyingEdit = true
        textView.textStorage?.replaceCharacters(in: edit.range, with: edit.replacement)
        textView.setSelectedRange(NSRange(location: edit.caret, length: edit.selectionLength))
        textView.didChangeText()
        isApplyingEdit = false
        textView.breakUndoCoalescing()
        textView.scrollRangeToVisible(textView.selectedRange())
    }

    // MARK: NSTextViewDelegate

    public func undoManager(for view: NSTextView) -> UndoManager? {
        undoManagerProvider?()
    }

    public func textView(_ textView: NSTextView, shouldChangeTextIn range: NSRange, replacementString: String?) -> Bool {
        typedOneCharacter = false
        guard !isApplyingEdit, self.textView.replacements.isEmpty, let replacement = replacementString, !textView.hasMarkedText()
        else { return true }
        // What undo and redo bring back is as it was, not as it would be typed.
        if let undoManager = textView.undoManager, undoManager.isUndoing || undoManager.isRedoing { return true }

        var normalized = replacement
        if normalized.contains(where: { $0 == "\r" || $0 == "\u{2028}" || $0 == "\r\n" }) {
            normalized = normalized.replacingOccurrences(of: "\r\n", with: "\n")
                .replacingOccurrences(of: "\r", with: "\n")
                .replacingOccurrences(of: "\u{2028}", with: "\n")
        }
        if !normalized.contains("\n"), !parsed.lines.isEmpty {
            let kind = parsed.lines[parsed.lineIndex(at: range.location)].kind
            if kind == .character || kind == .sceneHeading { normalized = normalized.uppercased() }
        }
        if normalized != replacement {
            textView.insertText(normalized, replacementRange: range)
            return false
        }
        typedOneCharacter = replacement.count == 1 && replacement != "\n"
        return true
    }

    public func textView(_ textView: NSTextView, doCommandBy selector: Selector) -> Bool {
        switch selector {
        case #selector(NSResponder.insertNewline(_:)):
            acceptGhost()
            let selection = textView.selectedRange()
            if selection.length == 0, let edit = FountainEditing.enter(in: text, caret: selection.location) {
                apply(edit)
            } else {
                textView.insertText("\n", replacementRange: selection)
            }
            return true
        case #selector(NSResponder.cancelOperation(_:)):
            guard hasOccurrenceMode else { return false }
            let caret = NSMaxRange(textView.selectedRange())
            selectCharacter(nil)
            textView.setSelectedRange(NSRange(location: caret, length: 0))
            return true
        case #selector(NSResponder.insertLineBreak(_:)):
            textView.insertText("\n", replacementRange: textView.selectedRange())
            return true
        case #selector(NSResponder.insertTab(_:)):
            if acceptGhost() { return true }
            if let edit = FountainEditing.cycle(in: text, caret: textView.selectedRange().location) { apply(edit) }
            return true
        default:
            return false
        }
    }

    public func textDidChange(_ notification: Notification) {
        afterTextChange()
        if focusMode {
            updateFocus()
            centerCaret()
        }
        onTextChange?(textView.string)
        scheduleOutlineUpdate()
        if !isApplyingEdit { completeCharacterName() }
    }

    public func textViewDidChangeSelection(_ notification: Notification) {
        if let ghost = ghostRange, textView.selectedRange() != ghost { ghostRange = nil }
        // Typing also lands here, just before textDidChange parses the new text. Only moving
        // to another line can change how the text is classified.
        guard !parsed.lines.isEmpty else { return }
        if parsed.lineIndex(at: textView.selectedRange().location) != caretLine {
            afterTextChange()
        } else {
            updateTypingAttributes()
        }
        updateFocus()
    }

    // MARK: Styling

    public func textStorage(_ textStorage: NSTextStorage, didProcessEditing editedMask: NSTextStorageEditActions,
                            range: NSRange, changeInLength: Int) {
        guard editedMask.contains(.editedCharacters) else { return }
        editedRange = editedRange.map { NSUnionRange($0, range) } ?? range
    }

    private func afterTextChange() {
        let source = textView.string
        let caret = textView.selectedRange().location
        let fresh = FountainParser.parse(source, caretLocation: caret)
        restyleDifferences(from: parsed, to: fresh)
        parsed = fresh
        caretLine = fresh.lineIndex(at: caret)
        isEmpty = source.isEmpty
        updateTypingAttributes()
        let dual = ScriptTools.dualDialogue(in: fresh, caret: caret)
        if dual != dualDialogue {
            dualDialogue = dual
            FrontmostScript.shared.refresh()
        }
    }

    private func restyleDifferences(from old: Screenplay, to new: Screenplay) {
        guard let storage = textView.textStorage, !new.lines.isEmpty else { return }
        let edited = editedRange
        editedRange = nil
        var prefix = 0
        let shared = min(old.lines.count, new.lines.count)
        while prefix < shared, old.lines[prefix].sameContent(as: new.lines[prefix]) { prefix += 1 }
        var suffix = 0
        while suffix < shared - prefix,
              old.lines[old.lines.count - 1 - suffix].sameContent(as: new.lines[new.lines.count - 1 - suffix]) { suffix += 1 }
        var first = prefix
        var end = new.lines.count - suffix
        if let edited {
            first = min(first, new.lineIndex(at: edited.location))
            end = max(end, new.lineIndex(at: min(NSMaxRange(edited), (textView.string as NSString).length)) + 1)
        }
        guard first < end else { return }
        storage.beginEditing()
        // The newline of the line before an edit can carry stale attributes after a join.
        for i in max(0, first - 1)..<end { styler.style(new.lines[i], in: storage) }
        storage.endEditing()
    }

    private func styleAll() {
        guard let storage = textView.textStorage else { return }
        storage.beginEditing()
        for line in parsed.lines { styler.style(line, in: storage) }
        storage.endEditing()
    }

    private func updateTypingAttributes() {
        guard !parsed.lines.isEmpty else { return }
        let index = parsed.lineIndex(at: textView.selectedRange().location)
        let kind = parsed.lines[index].kind
        textView.typingAttributes = styler.attributes(for: kind)
        let shown = (kind == .action || kind == .blank) && parsed.looksLikeCharacter(at: index) ? ElementKind.character : kind
        if currentKind != shown { currentKind = shown }
        let sceneID = scenes.last { $0.lineIndex <= index }?.id
        if currentSceneID != sceneID { currentSceneID = sceneID }
    }

    // MARK: Character name completion

    /// Offers the rest of a known name as selected text; typing over it replaces it, Enter or Tab keeps it.
    private func completeCharacterName() {
        guard typedOneCharacter, !parsed.lines.isEmpty else { return }
        typedOneCharacter = false
        let selection = textView.selectedRange()
        let index = parsed.lineIndex(at: selection.location)
        let line = parsed.lines[index]
        guard selection.length == 0, selection.location == NSMaxRange(line.range),
              parsed.looksLikeCharacter(at: index) else { return }
        let typed = line.body
        guard typed.count >= (line.markerLength > 0 ? 1 : 2) else { return }

        var known = Set<String>()
        for (i, other) in parsed.lines.enumerated() where i != index && other.kind == .character {
            known.insert(Screenplay.characterName(other.body))
        }
        guard let match = known.filter({ $0.hasPrefix(typed) && $0 != typed }).sorted().first else { return }
        let suffix = String(match.dropFirst(typed.count))
        let range = NSRange(location: selection.location, length: 0)
        guard textView.shouldChangeText(in: range, replacementString: suffix) else { return }
        isApplyingEdit = true
        textView.textStorage?.replaceCharacters(in: range, with: suffix)
        let ghost = NSRange(location: selection.location, length: (suffix as NSString).length)
        ghostRange = ghost
        textView.setSelectedRange(ghost)
        textView.didChangeText()
        isApplyingEdit = false
    }

    @discardableResult
    private func acceptGhost() -> Bool {
        guard let ghost = ghostRange, textView.selectedRange() == ghost else { return false }
        ghostRange = nil
        textView.setSelectedRange(NSRange(location: NSMaxRange(ghost), length: 0))
        return true
    }

    // MARK: Outline

    private func scheduleOutlineUpdate() {
        outlineWork?.cancel()
        let work = DispatchWorkItem { [weak self] in
            MainActor.assumeIsolated { self?.updateOutline() }
        }
        outlineWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.25, execute: work)
    }

    /// The title page's English keys.
    private static let titlePageWords = ["Title", "Credit", "Author", "Authors", "Source", "Draft", "date", "Date",
                                         "Contact", "Copyright", "Notes", "Revision"]

    /// The spelling checker leaves alone the characters' names, as written in cues and in the text, and the
    /// title page's keys. The words of a name go one by one: ANNA MARIA is Anna and Maria in the action too.
    func ignoreNamesInSpelling() {
        var words = Set(Self.titlePageWords)
        for character in characters {
            for word in character.name.split(whereSeparator: { !$0.isLetter && $0 != "'" && $0 != "-" }).map(String.init) {
                words.formUnion([word, word.lowercased().capitalized])
            }
        }
        NSSpellChecker.shared.setIgnoredWords(words.sorted(), inSpellDocumentWithTag: textView.spellCheckerDocumentTag)
    }

    public func updateOutline() {
        outlineWork?.cancel()
        let play = FountainParser.parse(textView.string)
        let newScenes = play.scenes
        let newCharacters = play.characters
        let pages = Paginator.paginate(play, format: pageFormat).filter { $0.number != nil || !$0.slots.allSatisfy { $0 == nil } }
        let bodyPages = play.lines.first?.kind == .titlePage ? pages.count - 1 : pages.count
        let newStats = ScriptStats(pages: max(1, bodyPages), scenes: newScenes.count, words: play.wordCount, characters: play.characterCount)
        if scenes != newScenes { scenes = newScenes }
        if characters != newCharacters {
            characters = newCharacters
            ignoreNamesInSpelling()
        }
        if stats != newStats { stats = newStats }
        let newNotes = ScriptTools.notes(in: textView.string)
        if notes != newNotes { notes = newNotes }
        refreshOccurrences(in: play)
        updateTypingAttributes()
    }
}
