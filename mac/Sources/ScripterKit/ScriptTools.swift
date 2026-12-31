import Foundation

/// The Fountain markup the Format menu puts on a selection, and takes off it again.
public enum Markup: CaseIterable, Sendable {
    case bold, italic, underline, note, boneyard, centered

    public var displayName: String {
        switch self {
        case .bold: return L("Félkövér")
        case .italic: return L("Dőlt")
        case .underline: return L("Aláhúzott")
        case .note: return L("Jegyzet")
        case .boneyard: return L("Kihagyott rész")
        case .centered: return L("Középre zárt")
        }
    }
}

/// A `[[note]]` in the text: where it is and what it says, on one line.
public struct NoteInfo: Identifiable, Equatable, Sendable {
    public var id: Int { location }
    public let location: Int
    public let text: String
}

/// Text transformations behind the Format menu, the scene list's dragging and the production
/// commands. Like FountainEditing, they work on the plain text only.
public enum ScriptTools {
    // MARK: Format

    /// Puts the markup on the selection, or takes it off when it is there already. An empty selection
    /// gets an empty pair with the caret in it. Over several lines, emphasis goes on each line on its own,
    /// since Fountain emphasis does not cross a line.
    public static func toggle(_ markup: Markup, in source: String, selection: NSRange) -> TextEdit? {
        let text = source as NSString
        switch markup {
        case .bold, .italic, .underline:
            return toggleEmphasis(markup, in: text, selection: selection)
        case .note:
            return toggleWrap(open: "[[", close: "]]", in: text, selection: selection)
        case .boneyard:
            return toggleWrap(open: "/*", close: "*/", in: text, selection: selection)
        case .centered:
            return toggleCentered(in: text, selection: selection)
        }
    }

    private static func toggleEmphasis(_ markup: Markup, in text: NSString, selection: NSRange) -> TextEdit? {
        if selection.length == 0 {
            let marker = markup == .bold ? "**" : markup == .italic ? "*" : "_"
            return TextEdit(range: selection, replacement: marker + marker, caret: selection.location + (marker as NSString).length)
        }
        // Each line of the selection, without the spaces at its ends: Fountain wants the markers on the words.
        var segments = [NSRange]()
        var start = selection.location
        let end = NSMaxRange(selection)
        while start < end {
            let lineEnd = text.range(of: "\n", options: [], range: NSRange(location: start, length: end - start)).location
            let stop = lineEnd == NSNotFound ? end : lineEnd
            var segment = NSRange(location: start, length: stop - start)
            while segment.length > 0, text.character(at: segment.location) == 32 { segment.location += 1; segment.length -= 1 }
            while segment.length > 0, text.character(at: NSMaxRange(segment) - 1) == 32 { segment.length -= 1 }
            if segment.length > 0 { segments.append(widened(segment, in: text)) }
            start = stop + 1
        }
        guard let first = segments.first else { return nil }
        // The first line decides: when it has the markup, it comes off everywhere.
        let turnOn = !Emphasis(text.substring(with: first)).has(markup)
        let result = NSMutableString(string: text)
        var delta = 0
        var core = NSRange(location: NSNotFound, length: 0)
        for segment in segments {
            var emphasis = Emphasis(text.substring(with: segment))
            emphasis.set(markup, turnOn)
            let replacement = emphasis.text
            let location = segment.location + delta
            result.replaceCharacters(in: NSRange(location: location, length: segment.length), with: replacement)
            if segments.count == 1 { core = NSRange(location: location + emphasis.prefixLength, length: (emphasis.core as NSString).length) }
            delta += (replacement as NSString).length - segment.length
        }
        let region = NSRange(location: segments[0].location, length: NSMaxRange(segments.last!) - segments[0].location)
        let replaced = result.substring(with: NSRange(location: region.location, length: region.length + delta))
        if segments.count > 1 { core = NSRange(location: region.location, length: region.length + delta) }
        return TextEdit(range: region, replacement: replaced, caret: core.location, selectionLength: core.length)
    }

    /// A selection inside its markers reaches out to take them in: selecting "word" in "**word**" counts as the whole.
    private static func widened(_ range: NSRange, in text: NSString) -> NSRange {
        var range = range
        let markers: Set<unichar> = [42, 95] // * _
        while range.location > 0, NSMaxRange(range) < text.length {
            let before = text.character(at: range.location - 1), after = text.character(at: NSMaxRange(range))
            guard before == after, markers.contains(before) else { break }
            range.location -= 1
            range.length += 2
        }
        return range
    }

    /// Text with its emphasis markers taken apart: underscores outermost, then up to three asterisks.
    private struct Emphasis {
        var underline: Bool
        var stars: Int
        var core: String

        init(_ text: String) {
            var rest = Substring(text)
            underline = rest.count >= 3 && rest.hasPrefix("_") && rest.hasSuffix("_")
            if underline { rest = rest.dropFirst().dropLast() }
            let leading = rest.prefix(while: { $0 == "*" }).count, trailing = rest.reversed().prefix(while: { $0 == "*" }).count
            stars = min(leading, trailing, 3, max(0, (rest.count - 1) / 2))
            core = String(rest.dropFirst(stars).dropLast(stars))
        }

        func has(_ markup: Markup) -> Bool {
            switch markup {
            case .bold: return stars >= 2
            case .italic: return stars == 1 || stars == 3
            default: return underline
            }
        }

        mutating func set(_ markup: Markup, _ on: Bool) {
            guard has(markup) != on else { return }
            switch markup {
            case .bold: stars += on ? 2 : -2
            case .italic: stars += on ? 1 : -1
            default: underline = on
            }
        }

        var prefixLength: Int { (underline ? 1 : 0) + stars }
        var text: String {
            let mark = underline ? "_" : "", star = String(repeating: "*", count: stars)
            return mark + star + core + star + mark
        }
    }

    private static func toggleWrap(open: String, close: String, in text: NSString, selection: NSRange) -> TextEdit? {
        let openLength = (open as NSString).length, closeLength = (close as NSString).length
        if selection.length == 0 {
            return TextEdit(range: selection, replacement: open + close, caret: selection.location + openLength)
        }
        let selected = text.substring(with: selection)
        // Already inside the pair, or the pair is part of the selection: off it comes.
        if selection.location >= openLength, NSMaxRange(selection) + closeLength <= text.length,
           text.substring(with: NSRange(location: selection.location - openLength, length: openLength)) == open,
           text.substring(with: NSRange(location: NSMaxRange(selection), length: closeLength)) == close {
            let whole = NSRange(location: selection.location - openLength, length: selection.length + openLength + closeLength)
            return TextEdit(range: whole, replacement: selected, caret: whole.location, selectionLength: selection.length)
        }
        if selected.hasPrefix(open), selected.hasSuffix(close), (selected as NSString).length >= openLength + closeLength {
            let inner = (selected as NSString).substring(with: NSRange(location: openLength, length: selection.length - openLength - closeLength))
            return TextEdit(range: selection, replacement: inner, caret: selection.location, selectionLength: (inner as NSString).length)
        }
        // The pair goes on the words, without the spaces selected after them, as emphasis does.
        let words = (selected as NSString).length - selected.reversed().prefix { $0 == " " }.count
        if words > 0, words < selection.length {
            return toggleWrap(open: open, close: close, in: text, selection: NSRange(location: selection.location, length: words))
        }
        return TextEdit(range: selection, replacement: open + selected + close, caret: selection.location + openLength, selectionLength: selection.length)
    }

    /// Centering is a whole-line affair: `> text <` on every line the selection touches.
    private static func toggleCentered(in text: NSString, selection: NSRange) -> TextEdit? {
        let lines = text.lineRange(for: selection)
        var block = text.substring(with: lines)
        let endsWithNewline = block.hasSuffix("\n")
        if endsWithNewline { block.removeLast() }
        var rows = block.components(separatedBy: "\n")
        func isCentered(_ row: String) -> Bool {
            let trimmed = row.trimmingCharacters(in: .whitespaces)
            return trimmed.count >= 2 && trimmed.hasPrefix(">") && trimmed.hasSuffix("<")
        }
        guard let first = rows.first(where: { !$0.trimmingCharacters(in: .whitespaces).isEmpty }) else { return nil }
        let turnOn = !isCentered(first)
        rows = rows.map { row in
            let trimmed = row.trimmingCharacters(in: .whitespaces)
            guard !trimmed.isEmpty else { return row }
            if turnOn { return isCentered(row) ? row : "> " + trimmed + " <" }
            guard isCentered(row) else { return row }
            return String(trimmed.dropFirst().dropLast()).trimmingCharacters(in: .whitespaces)
        }
        let replacement = rows.joined(separator: "\n") + (endsWithNewline ? "\n" : "")
        let length = (replacement as NSString).length - (endsWithNewline ? 1 : 0)
        return TextEdit(range: lines, replacement: replacement, caret: lines.location, selectionLength: length)
    }

    // MARK: Dual dialogue

    /// The `^` after a character's name, which sets the speech beside the one before it in print.
    public struct DualDialogue: Equatable, Sendable {
        /// The speech the caret is in has the `^`.
        public var isOn: Bool
        /// The command can do something here: take the `^` off, or put it on a speech that follows another one.
        public var isAvailable: Bool
    }

    private static let dualMarkRegex = try! NSRegularExpression(pattern: #"\s*\^(?=\s*((\[\[.*?\]\]|/\*.*?\*/)\s*)*$)"#)
    /// What may stand after a name: spaces and notes.
    private static let lineEndRegex = try! NSRegularExpression(pattern: #"\s*((\[\[.*?\]\]|/\*.*?\*/)\s*)*$"#)

    /// The character line of the speech the caret is in: on the name, or in a line of its dialogue.
    private static func cueIndex(in play: Screenplay, caret: Int) -> Int? {
        guard !play.lines.isEmpty else { return nil }
        var index = play.lineIndex(at: caret)
        while index >= 0, [.dialogue, .parenthetical, .comment].contains(play.lines[index].kind) { index -= 1 }
        return index >= 0 && play.lines[index].kind == .character ? index : nil
    }

    private static func isDual(_ line: Line) -> Bool {
        line.body.trimmingCharacters(in: .whitespaces).hasSuffix("^")
    }

    /// A speech can go beside the one right before it, with nothing but empty lines and notes between them, when that one is
    /// not the second of a pair already.
    private static func canPair(_ cue: Int, in play: Screenplay) -> Bool {
        var index = cue - 1
        while index >= 0, [.blank, .comment].contains(play.lines[index].kind) { index -= 1 }
        guard index >= 0, [.dialogue, .parenthetical, .character].contains(play.lines[index].kind) else { return false }
        while index >= 0, play.lines[index].kind != .character { index -= 1 }
        return index >= 0 && !isDual(play.lines[index])
    }

    public static func dualDialogue(in source: String, caret: Int) -> DualDialogue {
        dualDialogue(in: FountainParser.parse(source, caretLocation: caret), caret: caret)
    }

    public static func dualDialogue(in play: Screenplay, caret: Int) -> DualDialogue {
        guard let cue = cueIndex(in: play, caret: caret) else { return DualDialogue(isOn: false, isAvailable: false) }
        let on = isDual(play.lines[cue])
        return DualDialogue(isOn: on, isAvailable: on || canPair(cue, in: play))
    }

    /// Puts the `^` after the name of the speech the caret is in, or takes it off. Nil where it cannot go.
    public static func toggleDualDialogue(in source: String, caret: Int) -> TextEdit? {
        let play = FountainParser.parse(source, caretLocation: caret)
        guard let cue = cueIndex(in: play, caret: caret) else { return nil }
        let line = play.lines[cue]
        let text = line.text as NSString
        let whole = NSRange(location: 0, length: text.length)
        let edit: (range: NSRange, replacement: String)
        if isDual(line) {
            guard let mark = dualMarkRegex.firstMatch(in: line.text, range: whole) else { return nil }
            edit = (mark.range, "")
        } else {
            guard canPair(cue, in: play), let end = lineEndRegex.firstMatch(in: line.text, range: whole) else { return nil }
            edit = (NSRange(location: end.range.location, length: 0), " ^")
        }
        let range = NSRange(location: line.range.location + edit.range.location, length: edit.range.length)
        let shift = (edit.replacement as NSString).length - range.length
        let newCaret = caret >= NSMaxRange(range) ? caret + shift : min(caret, range.location)
        return TextEdit(range: range, replacement: edit.replacement, caret: newCaret)
    }

    // MARK: Replace

    /// What goes in the place of a match. Names and headings written in capitals stay so, whatever was typed: ANNA
    /// replaced by "Réka" would no longer be a character, and what is under it no longer dialogue.
    public static func replacement(for match: NSRange, in play: Screenplay, with replacement: String) -> String {
        guard !play.lines.isEmpty else { return replacement }
        let line = play.lines[play.lineIndex(at: match.location)]
        guard line.kind == .character || line.kind == .sceneHeading, NSMaxRange(match) <= NSMaxRange(line.range) else { return replacement }
        let found = (line.text as NSString).substring(with: NSRange(location: match.location - line.range.location, length: match.length))
        return found == found.uppercased() ? replacement.uppercased() : replacement
    }

    // MARK: Notes

    private static let noteRegex = try! NSRegularExpression(pattern: #"\[\[((?:(?!\n[ \t]*\n)[\s\S])*?)\]\]"#)

    /// Every note of the text, in order, for the list of notes under the scenes.
    public static func notes(in source: String) -> [NoteInfo] {
        noteRegex.matches(in: source, range: NSRange(location: 0, length: (source as NSString).length)).map { match in
            let body = (source as NSString).substring(with: match.range(at: 1))
            let text = body.components(separatedBy: .whitespacesAndNewlines).filter { !$0.isEmpty }.joined(separator: " ")
            return NoteInfo(location: match.range.location, text: text)
        }
    }

    // MARK: Scenes

    /// The scenes reordered as the list's drag says (offsets and destination as SwiftUI gives them).
    /// A scene runs from its heading to the next one; what stands before the first heading stays first.
    public static func moveScenes(in source: String, from offsets: IndexSet, to destination: Int) -> String? {
        let lines = source.components(separatedBy: "\n")
        let parsed = FountainParser.parse(source).lines
        let headings = parsed.indices.filter { parsed[$0].kind == .sceneHeading }
        guard !headings.isEmpty, offsets.allSatisfy({ $0 < headings.count }) else { return nil }
        func trimmed(_ part: ArraySlice<String>) -> [String] {
            var part = Array(part)
            while let last = part.last, last.trimmingCharacters(in: .whitespaces).isEmpty { part.removeLast() }
            return part
        }
        let prefix = trimmed(lines[..<headings[0]])
        var scenes = headings.indices.map { index -> [String] in
            let end = index + 1 < headings.count ? headings[index + 1] : lines.count
            return trimmed(lines[headings[index]..<end])
        }
        let moving = offsets.map { scenes[$0] }
        let target = destination - offsets.filter { $0 < destination }.count
        for offset in offsets.sorted(by: >) { scenes.remove(at: offset) }
        scenes.insert(contentsOf: moving, at: min(max(0, target), scenes.count))
        let blocks = (prefix.isEmpty ? [] : [prefix]) + scenes
        let text = blocks.map { $0.joined(separator: "\n") }.joined(separator: "\n\n")
        return source.hasSuffix("\n") ? text + "\n" : text
    }

    // MARK: Production

    /// At the end of a heading, or with only notes after it.
    private static let sceneNumberRegex = try! NSRegularExpression(
        pattern: #"\s*#[\w.\-]+#(?=\s*((\[\[.*?\]\]|/\*.*?\*/)\s*)*$)"#)

    /// Fixes the scene numbers in the text, as `#12#` after each heading, so they stay put when scenes come
    /// and go. Headings that have a number keep it; a new scene after a numbered one gets its letter: 12A, 12B.
    public static func lockSceneNumbers(in source: String) -> String {
        var lines = source.components(separatedBy: "\n")
        let parsed = FountainParser.parse(source).lines
        let headings = parsed.indices.filter { parsed[$0].kind == .sceneHeading }
        let anyLocked = headings.contains { parsed[$0].sceneNumber != nil }
        var used = Set(headings.compactMap { parsed[$0].sceneNumber })
        var base: String?
        var letter = 0
        for (count, index) in headings.enumerated() {
            if let number = parsed[index].sceneNumber {
                base = number
                letter = 0
                continue
            }
            var number = String(count + 1)
            // Between 12 and 12A comes 12B: a number never goes to two scenes.
            if anyLocked {
                repeat {
                    letter += 1
                    number = (base ?? "0") + letterSuffix(letter)
                } while !used.insert(number).inserted
            }
            lines[index] = lines[index].replacingOccurrences(of: "\\s+$", with: "", options: .regularExpression) + " #\(number)#"
        }
        return lines.joined(separator: "\n")
    }

    /// A, B … Z, then AA, AB …
    private static func letterSuffix(_ index: Int) -> String {
        let letters = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ")
        var index = index - 1, result = ""
        repeat {
            result = String(letters[index % 26]) + result
            index = index / 26 - 1
        } while index >= 0
        return result
    }

    /// Takes the fixed scene numbers off every heading.
    public static func unlockSceneNumbers(in source: String) -> String {
        var lines = source.components(separatedBy: "\n")
        let parsed = FountainParser.parse(source).lines
        for index in parsed.indices where parsed[index].kind == .sceneHeading && parsed[index].sceneNumber != nil {
            let line = lines[index] as NSString
            lines[index] = sceneNumberRegex.stringByReplacingMatches(in: lines[index], range: NSRange(location: 0, length: line.length), withTemplate: "")
        }
        return lines.joined(separator: "\n")
    }

    /// The lines of `current` that are new or changed since `base`, by index: the revision marks of the PDF.
    public static func revisedLines(from base: String, to current: String) -> Set<Int> {
        let old = base.components(separatedBy: "\n"), new = current.components(separatedBy: "\n")
        var result = Set<Int>()
        for change in new.difference(from: old) {
            if case let .insert(offset, element, _) = change, !element.trimmingCharacters(in: .whitespaces).isEmpty {
                result.insert(offset)
            }
        }
        return result
    }
}
