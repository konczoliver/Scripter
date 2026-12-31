import Foundation

public struct TextEdit: Equatable, Sendable {
    public var range: NSRange
    public var replacement: String
    public var caret: Int
    /// What stays selected from the caret on, for an edit that keeps a selection.
    public var selectionLength = 0
}

/// The screenplay-aware behaviour of Enter and Tab, as pure text transformations.
public enum FountainEditing {
    /// What older versions put on an empty line made a scene heading. Enter still clears a heading with nothing else in it.
    static var defaultScenePrefix: String { L("BELSŐ. ") }

    public static func enter(in source: String, caret: Int) -> TextEdit? {
        let play = FountainParser.parse(source, caretLocation: caret)
        guard !play.lines.isEmpty else { return nil }
        let index = play.lineIndex(at: caret)
        let line = play.lines[index]
        if line.kind == .parenthetical { return leaveParenthetical(line, at: index, in: play) }
        guard caret == NSMaxRange(line.range) else { return nil }
        let nextHasText = index + 1 < play.lines.count && play.lines[index + 1].kind != .blank
        let paragraph = "\n\n"

        func clearLine() -> TextEdit {
            TextEdit(range: line.range, replacement: "", caret: line.range.location)
        }
        func finish(_ text: String, separator: String) -> TextEdit {
            let caretOffset = (text as NSString).length + (separator as NSString).length
            // Text right below stays one blank line away from the new line.
            let replacement = text + separator + (separator == paragraph && nextHasText ? "\n" : "")
            return TextEdit(range: line.range, replacement: replacement, caret: line.range.location + caretOffset)
        }

        if play.looksLikeCharacter(at: index) || line.kind == .character {
            if line.body.isEmpty { return clearLine() }
            let isForced = line.markerLength > 0
            // Without its `@`, a name such as BELSŐ HANG would be a scene heading.
            let keepMarker = isForced && FountainParser.parse(line.body + "\nx").lines[0].kind != .character
            return finish(keepMarker ? line.text : line.body, separator: "\n")
        }
        switch line.kind {
        case .blank, .comment, .titlePage:
            return nil
        case .dialogue:
            return line.body.isEmpty ? nil : finish(line.text, separator: paragraph)
        case .sceneHeading:
            if line.body.isEmpty || isBarePrefix(line.body) { return clearLine() }
            // A heading begun with a dot needs it no more once it starts as headings do. Only the dot goes: a number or a
            // note at the end of the line stays.
            let text = line.markerLength > 0 && FountainParser.isScenePrefix(line.body)
                ? String((line.text as NSString).substring(from: line.markerLength).drop { $0 == " " || $0 == "\t" })
                : line.text
            return finish(text.uppercased(), separator: paragraph)
        case .action:
            if line.markerLength > 0, line.body.isEmpty { return clearLine() }
            return line.text.isEmpty ? nil : finish(line.text, separator: paragraph)
        case .transition:
            if line.body.isEmpty { return clearLine() }
            return finish(line.text, separator: paragraph)
        default:
            return finish(line.text, separator: paragraph)
        }
    }

    /// Enter anywhere in a parenthetical keeps the line whole and moves on to the dialogue under it.
    /// A new line is only added when there is no dialogue to move to: an empty line left
    /// inside the block would cut the dialogue below off from its character.
    private static func leaveParenthetical(_ line: Line, at index: Int, in play: Screenplay) -> TextEdit {
        let next = index + 1 < play.lines.count ? play.lines[index + 1] : nil
        let nextIsSpeech = next.map { ($0.kind == .dialogue || $0.kind == .parenthetical) && !$0.body.isEmpty } ?? false

        var inner = line.body
        if inner.hasPrefix("(") { inner.removeFirst() }
        if inner.hasSuffix(")") { inner.removeLast() }
        if inner.trimmingCharacters(in: .whitespaces).isEmpty {
            // Nothing was written: the empty parentheses go away and the line becomes dialogue.
            guard nextIsSpeech else {
                return TextEdit(range: line.range, replacement: "", caret: line.range.location)
            }
            return TextEdit(range: NSRange(location: line.range.location, length: line.range.length + 1),
                            replacement: "", caret: line.range.location)
        }

        let closing = line.text.trimmingCharacters(in: .whitespaces).hasSuffix(")") ? "" : ")"
        let end = NSRange(location: NSMaxRange(line.range), length: 0)
        let afterLine = NSMaxRange(line.range) + (closing as NSString).length + 1
        return TextEdit(range: end, replacement: closing + (nextIsSpeech ? "" : "\n"), caret: afterLine)
    }

    /// Tab: step the current line to the next element type.
    public static func cycle(in source: String, caret: Int) -> TextEdit? {
        let play = FountainParser.parse(source, caretLocation: caret)
        guard !play.lines.isEmpty else { return convert(in: source, caret: caret, to: .character) }
        let target: ElementKind?
        switch play.lines[play.lineIndex(at: caret)].kind {
        case .blank, .action: target = .character
        case .character: target = .sceneHeading
        case .sceneHeading: target = .transition
        case .transition: target = .action
        case .dialogue: target = .parenthetical
        case .parenthetical: target = .dialogue
        default: target = nil
        }
        return target.flatMap { convert(in: source, caret: caret, to: $0) }
    }

    public static func convert(in source: String, caret: Int, to kind: ElementKind) -> TextEdit? {
        let play = FountainParser.parse(source, caretLocation: caret)
        guard !play.lines.isEmpty else { return nil }
        let index = play.lineIndex(at: caret)
        let line = play.lines[index]
        let previous = index > 0 ? play.lines[index - 1] : nil

        var body: String
        switch line.kind {
        case .parenthetical:
            body = line.body
            if body.hasPrefix("(") { body.removeFirst() }
            if body.hasSuffix(")") { body.removeLast() }
        case .sceneHeading where isBarePrefix(line.body):
            body = ""
        case .sceneHeading where FountainParser.isScenePrefix(line.body) && kind != .sceneHeading:
            body = line.body
        case .titlePage, .pageBreak, .section, .synopsis, .comment:
            return nil
        default:
            body = line.body
        }
        body = body.trimmingCharacters(in: .whitespaces)
        // What is not printed stays: the notes of the line go to its end. One that runs on over other lines cannot be moved.
        var notes = ""
        for hidden in line.hidden {
            let note = (line.text as NSString).substring(with: hidden)
            guard note.hasPrefix("[[") && note.hasSuffix("]]") || note.hasPrefix("/*") && note.hasSuffix("*/") else { return nil }
            notes += " " + note
        }

        var newText: String
        var caretFromEnd = 0
        switch kind {
        case .action:
            newText = body
            if !body.isEmpty, wouldNotStayAction(body, source: source, line: line) { newText = "!" + body }
        case .sceneHeading:
            if body.isEmpty {
                // Only the mark of a heading: whether it is inside or outside, and in which language, is the writer's to say.
                newText = "."
            } else {
                newText = FountainParser.isScenePrefix(body) ? body.uppercased() : "." + body.uppercased()
            }
            if line.kind == .sceneHeading, let number = line.sceneNumber { newText += " #\(number)#" }
        case .character:
            newText = "@" + body.uppercased()
        case .transition:
            newText = ">" + body.uppercased()
        case .parenthetical, .dialogue:
            guard let previous, [.character, .parenthetical, .dialogue].contains(previous.kind) else { return nil }
            newText = kind == .parenthetical ? "(\(body))" : body
            caretFromEnd = kind == .parenthetical ? 1 : 0
        default:
            return nil
        }

        let needsBlankBefore = (kind == .sceneHeading || kind == .character)
            && previous.map { $0.kind != .blank && $0.kind != .comment } ?? false
        if needsBlankBefore { newText = "\n" + newText }
        return TextEdit(range: line.range, replacement: newText + notes,
                        caret: line.range.location + (newText as NSString).length - caretFromEnd)
    }

    private static func isBarePrefix(_ body: String) -> Bool {
        let trimmed = body.trimmingCharacters(in: .whitespaces)
        return trimmed + " " == defaultScenePrefix
    }

    private static func wouldNotStayAction(_ body: String, source: String, line: Line) -> Bool {
        let ns = source as NSString
        let candidate = ns.replacingCharacters(in: line.range, with: body)
        let play = FountainParser.parse(candidate)
        return play.lines[play.lineIndex(at: line.range.location)].kind != .action
    }
}
