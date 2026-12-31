import Foundation

public struct PageFormat: Equatable, Sendable {
    public let name: String
    public let width: Double
    public let height: Double
    public let marginTop = 72.0
    public let marginBottom = 72.0
    public let marginLeft = 108.0
    public let marginRight = 72.0
    /// 12 pt Courier: ten characters and six lines per inch.
    public let charWidth = 7.2
    public let lineHeight = 12.0

    public static let a4 = PageFormat(name: "A4", width: 595.28, height: 841.89)
    public static let letter = PageFormat(name: "US Letter", width: 612, height: 792)
    public static func named(_ name: String) -> PageFormat { name == letter.name ? letter : a4 }

    public var linesPerPage: Int { Int((height - marginTop - marginBottom) / lineHeight) }
    public var columns: Int { Int((width - marginLeft - marginRight) / charWidth) }
}

public struct LaidOutLine: Equatable, Sendable {
    public var text: StyledText
    public var column: Int
    public var sceneNumber: String?
    /// For a scene heading: where it starts in the source text.
    public var sourceLocation: Int? = nil
    /// Printed on the same line: the right column of a dual dialogue.
    public var beside: [LaidOutLine] = []
    /// Changed since the revision the marks compare with: an asterisk in the right margin.
    public var isRevised = false
}

public struct Page: Equatable, Sendable {
    /// One slot per printed line; nil is an empty line.
    public var slots: [LaidOutLine?] = []
    public var number: Int?
    public var isTitlePage = false
}

public enum Paginator {
    static var moreLabel: String { L("(TOVÁBB)") }
    static var continuedLabel: String { L(" (FOLYT.)") }

    private enum Layout {
        static let dialogueColumn = 10, dialogueWidth = 35
        static let parentheticalColumn = 16, parentheticalWidth = 25
        static let characterColumn = 22
    }

    private enum Block {
        case paragraph(lines: [LaidOutLine], spaceBefore: Int, keepWithNext: Bool)
        case dialogue(cue: StyledText, body: [DialogueLine], parts: [DialoguePart], cueRevised: Bool)
        /// Two speeches side by side; the rows are printed as they are.
        case dual(rows: [LaidOutLine])
        case pageBreak
    }
    /// A line of a speech before it is wrapped: dual dialogue wraps it narrower.
    private struct DialoguePart {
        let text: StyledText
        let isParenthetical: Bool
        var isRevised = false
    }
    private struct DialogueLine {
        let line: LaidOutLine
        let isParenthetical: Bool
    }

    /// `revised`: the source lines to mark as changed, by index.
    public static func paginate(_ play: Screenplay, format: PageFormat, revised: Set<Int> = []) -> [Page] {
        var pages = [Page]()
        var current = Page()

        func flush() {
            pages.append(current)
            current = Page(slots: [], number: nil)
        }
        func room() -> Int { format.linesPerPage - current.slots.count }

        func placeParagraph(_ lines: [LaidOutLine], spaceBefore: Int, reserve: Int, keepWhole: Bool) {
            var remaining = lines
            var space = current.slots.isEmpty ? 0 : spaceBefore
            if remaining.count + space + reserve > room() {
                let cut = min(room() - space, remaining.count - 2)
                if keepWhole || cut < 2 {
                    if !current.slots.isEmpty { flush() }
                    space = 0
                } else {
                    current.slots += Array(repeating: nil, count: space)
                    current.slots += remaining.prefix(cut).map { $0 }
                    remaining.removeFirst(cut)
                    flush()
                    space = 0
                }
            }
            current.slots += Array(repeating: nil, count: space)
            while !remaining.isEmpty {
                if room() == 0 { flush() }
                let take = min(room(), remaining.count)
                current.slots += remaining.prefix(take).map { $0 }
                remaining.removeFirst(take)
            }
        }

        func placeDialogue(cue: StyledText, body: [DialogueLine], cueRevised: Bool) {
            var body = body
            var first = true
            while true {
                let space = current.slots.isEmpty ? 0 : 1
                let label = first ? cue : StyledText(cue.string + continuedLabel)
                let cueLine = LaidOutLine(text: label, column: Layout.characterColumn, isRevised: cueRevised)
                if space + 1 + body.count <= room() {
                    current.slots += Array(repeating: nil, count: space)
                    current.slots.append(cueLine)
                    current.slots += body.map { $0.line }
                    return
                }
                var cut = min(room() - space - 2, body.count - 2)
                while cut > 0, body[cut - 1].isParenthetical { cut -= 1 }
                if cut < 2 {
                    if !current.slots.isEmpty {
                        flush()
                        continue
                    }
                    cut = max(1, min(room() - 2, body.count - 1))
                }
                current.slots += Array(repeating: nil, count: space)
                current.slots.append(cueLine)
                current.slots += body.prefix(cut).map { $0.line }
                current.slots.append(LaidOutLine(text: StyledText(moreLabel), column: Layout.characterColumn))
                body.removeFirst(cut)
                flush()
                first = false
            }
        }

        let blocks = buildBlocks(play, format: format, revised: revised)
        for (i, block) in blocks.enumerated() {
            switch block {
            case .pageBreak:
                if !current.slots.isEmpty { flush() }
            case let .paragraph(lines, spaceBefore, keepWithNext):
                let reserve = keepWithNext && i + 1 < blocks.count ? minimumLines(of: blocks[i + 1]) : 0
                placeParagraph(lines, spaceBefore: spaceBefore, reserve: reserve, keepWhole: keepWithNext)
            case let .dialogue(cue, body, _, cueRevised):
                placeDialogue(cue: cue, body: body, cueRevised: cueRevised)
            case let .dual(rows):
                placeParagraph(rows, spaceBefore: 1, reserve: 0, keepWhole: rows.count < format.linesPerPage)
            }
        }
        if !current.slots.isEmpty || pages.isEmpty { flush() }

        for i in pages.indices where i > 0 { pages[i].number = i + 1 }
        if let titlePage = titlePage(from: play, format: format) { pages.insert(titlePage, at: 0) }
        return pages
    }

    /// The page index and the distance from the page's bottom edge of a scene heading.
    public static func position(ofSceneAt location: Int, in pages: [Page], format: PageFormat) -> (page: Int, y: Double)? {
        for (index, page) in pages.enumerated() {
            if let row = page.slots.firstIndex(where: { $0?.sourceLocation == location }) {
                return (index, format.height - format.marginTop - Double(row) * format.lineHeight + 8)
            }
        }
        return nil
    }

    private static func minimumLines(of block: Block) -> Int {
        switch block {
        case .pageBreak: return 0
        case let .paragraph(lines, spaceBefore, _): return spaceBefore + min(2, lines.count)
        case let .dialogue(_, body, _, _): return 2 + min(2, body.count)
        case let .dual(rows): return 1 + rows.count
        }
    }

    private static func buildBlocks(_ play: Screenplay, format: PageFormat, revised: Set<Int>) -> [Block] {
        var blocks = [Block]()
        let lines = play.lines
        let columns = format.columns
        var i = 0

        func wrapped(_ text: StyledText, column: Int = 0, width: Int? = nil, source: Int? = nil) -> [LaidOutLine] {
            let mark = source.map(revised.contains) ?? false
            return wrap(text, width: width ?? columns).map { LaidOutLine(text: $0, column: column, isRevised: mark) }
        }
        func aligned(_ text: StyledText, center: Bool, source: Int) -> [LaidOutLine] {
            wrap(text, width: columns).map {
                LaidOutLine(text: $0, column: center ? max(0, (columns - $0.count) / 2) : max(0, columns - $0.count),
                            isRevised: revised.contains(source))
            }
        }

        /// A tab is four columns, as Fountain has it: the font has nothing to draw for one.
        func printed(_ text: String) -> StyledText {
            Emphasis.styled(text.replacingOccurrences(of: "\t", with: "    "))
        }

        while i < lines.count {
            let line = lines[i]
            switch line.kind {
            case .sceneHeading:
                var laid = wrapped(StyledText(printed(line.body.uppercased()).string, style: .bold), source: i)
                if !laid.isEmpty {
                    laid[0].sceneNumber = line.sceneNumber
                    laid[0].sourceLocation = line.range.location
                }
                if !laid.isEmpty { blocks.append(.paragraph(lines: laid, spaceBefore: 2, keepWithNext: true)) }
                i += 1
            case .action, .lyrics:
                let kind = line.kind
                var laid = [LaidOutLine]()
                while i < lines.count, lines[i].kind == kind || lines[i].kind == .comment {
                    if lines[i].kind != .comment {
                        let styled = printed(lines[i].body)
                        let text = kind == .lyrics ? styled.adding(.italic) : styled
                        laid += text.count == 0 ? [LaidOutLine(text: StyledText(), column: 0)] : wrapped(text, source: i)
                    }
                    i += 1
                }
                if !laid.isEmpty { blocks.append(.paragraph(lines: laid, spaceBefore: 1, keepWithNext: false)) }
            case .character:
                let cue = StyledText(cueText(line.body))
                let cueRevised = revised.contains(i)
                let isSecondOfDual = line.body.trimmingCharacters(in: .whitespaces).hasSuffix("^")
                var parts = [DialoguePart]()
                i += 1
                scan: while i < lines.count {
                    let next = lines[i]
                    switch next.kind {
                    case .parenthetical:
                        parts.append(DialoguePart(text: printed(next.body), isParenthetical: true, isRevised: revised.contains(i)))
                    case .dialogue:
                        parts.append(DialoguePart(text: printed(next.body), isParenthetical: false, isRevised: revised.contains(i)))
                    case .comment:
                        break
                    default:
                        break scan
                    }
                    i += 1
                }
                while parts.last.map({ !$0.isParenthetical && $0.text.count == 0 }) == true { parts.removeLast() }
                // `^` after a cue puts this speech beside the one before it.
                if isSecondOfDual, case let .dialogue(leftCue, _, leftParts, leftRevised) = blocks.last {
                    blocks.removeLast()
                    blocks.append(.dual(rows: dualRows(left: (leftCue, leftParts, leftRevised), right: (cue, parts, cueRevised), columns: columns)))
                } else {
                    let body = speech(parts, dialogue: (Layout.dialogueColumn, Layout.dialogueWidth),
                                      parenthetical: (Layout.parentheticalColumn, Layout.parentheticalWidth))
                    blocks.append(.dialogue(cue: cue, body: body, parts: parts, cueRevised: cueRevised))
                }
            case .transition:
                let laid = aligned(printed(line.body.uppercased()), center: false, source: i)
                if !laid.isEmpty { blocks.append(.paragraph(lines: laid, spaceBefore: 1, keepWithNext: false)) }
                i += 1
            case .centered:
                let laid = aligned(printed(line.body), center: true, source: i)
                if !laid.isEmpty { blocks.append(.paragraph(lines: laid, spaceBefore: 1, keepWithNext: false)) }
                i += 1
            case .pageBreak:
                blocks.append(.pageBreak)
                i += 1
            default:
                i += 1
            }
        }
        return blocks
    }

    /// A speech wrapped into its columns: (column, width) for its dialogue and its parentheticals.
    private static func speech(_ parts: [DialoguePart], dialogue: (Int, Int), parenthetical: (Int, Int)) -> [DialogueLine] {
        parts.flatMap { part -> [DialogueLine] in
            let (column, width) = part.isParenthetical ? parenthetical : dialogue
            let laid = part.text.count == 0 ? [StyledText()] : wrap(part.text, width: width)
            return laid.map {
                DialogueLine(line: LaidOutLine(text: $0, column: column, isRevised: part.isRevised), isParenthetical: part.isParenthetical)
            }
        }
    }

    /// Two speeches side by side, each in half the page, its cue centered over it.
    private static func dualRows(left: (StyledText, [DialoguePart], Bool), right: (StyledText, [DialoguePart], Bool), columns: Int) -> [LaidOutLine] {
        let half = columns / 2
        func side(_ speaker: (StyledText, [DialoguePart], Bool), start: Int, width: Int) -> [LaidOutLine] {
            let (cue, parts, cueRevised) = speaker
            let cueLine = LaidOutLine(text: cue, column: start + max(0, (width - cue.count) / 2), isRevised: cueRevised)
            let body = speech(parts, dialogue: (start, width), parenthetical: (start + 3, max(8, width - 6)))
            return [cueLine] + body.map(\.line)
        }
        let leftRows = side(left, start: 0, width: half - 2)
        let rightRows = side(right, start: half + 1, width: columns - half - 1)
        return (0..<max(leftRows.count, rightRows.count)).map { row in
            var line = row < leftRows.count ? leftRows[row] : LaidOutLine(text: StyledText(), column: 0)
            if row < rightRows.count { line.beside = [rightRows[row]] }
            return line
        }
    }

    private static func cueText(_ body: String) -> String {
        var cue = body.trimmingCharacters(in: .whitespaces)
        if cue.hasSuffix("^") { cue = String(cue.dropLast()).trimmingCharacters(in: .whitespaces) }
        return cue.uppercased()
    }

    private static func titlePage(from play: Screenplay, format: PageFormat) -> Page? {
        let source = play.lines.prefix { $0.kind == .titlePage }.map(\.text).joined(separator: "\n")
        let info = TitlePage.parse(source)
        guard !info.isEmpty else { return nil }

        var slots = [LaidOutLine?](repeating: nil, count: format.linesPerPage)
        func center(_ text: String, style: InlineStyle = [], from start: Int) -> Int {
            var row = start
            for part in text.components(separatedBy: "\n") {
                for wrappedLine in wrap(StyledText(part, style: style), width: format.columns) where row < slots.count {
                    slots[row] = LaidOutLine(text: wrappedLine, column: max(0, (format.columns - wrappedLine.count) / 2))
                    row += 1
                }
            }
            return row
        }
        var row = format.linesPerPage / 3
        if !info.title.isEmpty { row = center(info.title.uppercased(), style: .bold, from: row) + 2 }
        if !info.credit.isEmpty { row = center(info.credit, from: row) + 1 }
        if !info.author.isEmpty { row = center(info.author, from: row) + 2 }
        if !info.source.isEmpty { row = center(info.source, from: row) + 1 }

        let footer = [info.draftDate, info.contact, info.copyright].filter { !$0.isEmpty }
            .flatMap { $0.components(separatedBy: "\n") }
            .flatMap { wrap(StyledText($0), width: format.columns) }
        var footerRow = max(row, format.linesPerPage - footer.count)
        for text in footer where footerRow < slots.count {
            slots[footerRow] = LaidOutLine(text: text, column: 0)
            footerRow += 1
        }
        return Page(slots: slots, number: nil, isTitlePage: true)
    }

    static func wrap(_ text: StyledText, width: Int) -> [StyledText] {
        guard width > 0 else { return [text] }
        var result = [StyledText]()
        var start = 0
        let count = text.count
        while start < count {
            if count - start <= width {
                result.append(text.slice(start..<count))
                break
            }
            var end = start + width
            var breakAt: Int?
            var i = end
            while i > start {
                if text.characters[i] == " " { breakAt = i; break }
                i -= 1
            }
            if let breakAt { end = breakAt }
            result.append(text.slice(start..<end))
            start = end
            while start < count, text.characters[start] == " " { start += 1 }
        }
        return result
    }
}
