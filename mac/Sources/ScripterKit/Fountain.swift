import Foundation

public enum ElementKind: String, CaseIterable, Sendable {
    case blank, action, sceneHeading, character, parenthetical, dialogue, transition
    case centered, lyrics, section, synopsis, pageBreak, titlePage, comment

    public var displayName: String {
        switch self {
        case .blank, .action: return L("Cselekmény")
        case .sceneHeading: return L("Jelenetcím")
        case .character: return L("Szereplő")
        case .parenthetical: return L("Instrukció")
        case .dialogue: return L("Párbeszéd")
        case .transition: return L("Átmenet")
        case .centered: return L("Középre zárt")
        case .lyrics: return L("Dalszöveg")
        case .section: return L("Szakasz")
        case .synopsis: return L("Összefoglaló")
        case .pageBreak: return L("Oldaltörés")
        case .titlePage: return L("Címlap")
        case .comment: return L("Megjegyzés")
        }
    }
}

public struct Line: Equatable, Sendable {
    /// UTF-16 range in the source, without the line terminator.
    public var range: NSRange
    public var text: String
    public var kind: ElementKind
    /// Length of the forcing prefix (`@`, `.`, `>`, `!` ...), including leading whitespace.
    public var markerLength: Int
    /// The printable content: no marker, notes, boneyard or scene number.
    public var body: String
    public var sceneNumber: String?
    /// Note and boneyard ranges, relative to the start of the line.
    public var hidden: [NSRange]

    func sameContent(as other: Line) -> Bool {
        kind == other.kind && markerLength == other.markerLength && text == other.text
    }
}

public struct Screenplay: Sendable {
    public var lines: [Line]

    public static let empty = Screenplay(lines: [])

    public func lineIndex(at location: Int) -> Int {
        var low = 0, high = lines.count - 1
        while low < high {
            let mid = (low + high + 1) / 2
            if lines[mid].range.location <= location { low = mid } else { high = mid - 1 }
        }
        return low
    }

    /// An all-caps line after a blank one: a character cue as soon as a line follows it.
    public func looksLikeCharacter(at index: Int) -> Bool {
        let line = lines[index]
        guard line.kind == .action || line.kind == .character else { return false }
        // A `!` says it is action, whatever it looks like.
        if line.kind == .action, line.markerLength > 0 { return false }
        let previousIsBlank = index == 0 || lines[index - 1].kind == .blank || lines[index - 1].kind == .comment
        return previousIsBlank && FountainParser.isUppercaseCue(line.body)
    }
}

public enum FountainParser {
    private static let hiddenRegex = try! NSRegularExpression(
        pattern: #"/\*[\s\S]*?\*/|\[\[(?:(?!\n[ \t]*\n)[\s\S])*?\]\]"#)
    private static let sceneNumberRegex = try! NSRegularExpression(pattern: #"\s*#([\w.\-]+)#\s*$"#)

    private static let titleKeys: Set<String> = [
        "title", "credit", "author", "authors", "source", "draft date", "date", "contact", "copyright", "notes", "revision",
    ]
    private static let scenePrefixes = [
        "BELSŐ/KÜLSŐ", "KÜLSŐ/BELSŐ", "BEL/KÜL", "KÜL/BEL", "INT/EXT", "EXT/INT", "INT./EXT", "BELSŐ", "KÜLSŐ",
        "BEL", "KÜL", "INT", "EXT", "EST", "I/E",
    ]
    private static let hungarianTransitions = ["ÁTTŰNÉS", "VÁGÁS", "ELSÖTÉTEDÉS", "KIÚSZÁS", "BEÚSZÁS"]

    /// `caretLocation` lets an empty line under a character cue count as dialogue while it is being typed.
    public static func parse(_ source: String, caretLocation: Int? = nil) -> Screenplay {
        let ns = source as NSString
        let pieces = source.components(separatedBy: "\n")
        var ranges = [NSRange]()
        ranges.reserveCapacity(pieces.count)
        var offset = 0
        var caretLine = -1
        for piece in pieces {
            let length = (piece as NSString).length
            ranges.append(NSRange(location: offset, length: length))
            if let caret = caretLocation, caret >= offset, caret <= offset + length { caretLine = ranges.count - 1 }
            offset += length + 1
        }

        var hidden = [[NSRange]](repeating: [], count: pieces.count)
        if source.contains("/*") || source.contains("[[") {
            var lineCursor = 0
            hiddenRegex.enumerateMatches(in: source, range: NSRange(location: 0, length: ns.length)) { match, _, _ in
                guard let match else { return }
                let r = match.range
                while lineCursor < ranges.count, NSMaxRange(ranges[lineCursor]) < r.location { lineCursor += 1 }
                var i = lineCursor
                while i < ranges.count, ranges[i].location <= NSMaxRange(r) {
                    let lineRange = ranges[i]
                    let start = max(r.location, lineRange.location)
                    let end = min(NSMaxRange(r), NSMaxRange(lineRange))
                    if end >= start, end > start || lineRange.length == 0 {
                        hidden[i].append(NSRange(location: start - lineRange.location, length: end - start))
                    }
                    i += 1
                }
            }
        }

        let visible: [String] = pieces.indices.map { i in
            guard !hidden[i].isEmpty else { return pieces[i] }
            let mutable = NSMutableString(string: pieces[i])
            for r in hidden[i].reversed() { mutable.deleteCharacters(in: r) }
            return mutable as String
        }

        let titleCount = titlePageLineCount(visible)
        var lines = [Line]()
        lines.reserveCapacity(pieces.count)
        var previousBlank = true
        var inDialogue = false

        func nextIsContent(after index: Int) -> Bool {
            var i = index + 1
            while i < pieces.count {
                let trimmed = visible[i].trimmingCharacters(in: .whitespaces)
                if !trimmed.isEmpty { return true }
                if hidden[i].isEmpty { return i == caretLine || visible[i].count >= 2 }
                i += 1
            }
            return false
        }
        func nextIsBlank(after index: Int) -> Bool {
            index + 1 >= pieces.count || visible[index + 1].trimmingCharacters(in: .whitespaces).isEmpty
        }

        for i in pieces.indices {
            var line = Line(range: ranges[i], text: pieces[i], kind: .action, markerLength: 0, body: "",
                            sceneNumber: nil, hidden: hidden[i])
            let vis = visible[i]
            let trimmed = vis.trimmingCharacters(in: .whitespaces)
            let leading = (vis as NSString).length - (vis.drop(while: { $0 == " " || $0 == "\t" }) as Substring).utf16.count

            if i < titleCount {
                line.kind = .titlePage
                line.body = trimmed
                lines.append(line)
                previousBlank = false
                continue
            }
            if trimmed.isEmpty {
                if !hidden[i].isEmpty {
                    line.kind = .comment
                } else if inDialogue && (i == caretLine || vis.count >= 2) {
                    line.kind = .dialogue
                    // The caret makes only its own line dialogue: what stands below an empty line is not.
                    if vis.count < 2 {
                        inDialogue = false
                        previousBlank = true
                    }
                } else {
                    line.kind = .blank
                    inDialogue = false
                    previousBlank = true
                }
                lines.append(line)
                continue
            }

            if inDialogue {
                if trimmed.hasPrefix("(") {
                    line.kind = .parenthetical
                } else {
                    line.kind = .dialogue
                }
                line.body = trimmed
            } else if trimmed.count >= 3, trimmed.allSatisfy({ $0 == "=" }) {
                line.kind = .pageBreak
            } else {
                classify(&line, trimmed: trimmed, leading: leading, previousBlank: previousBlank,
                         nextIsContent: nextIsContent(after: i), nextIsBlank: nextIsBlank(after: i))
                if line.kind == .character { inDialogue = true }
            }
            previousBlank = false
            lines.append(line)
        }
        return Screenplay(lines: lines)
    }

    private static func classify(_ line: inout Line, trimmed: String, leading: Int, previousBlank: Bool,
                                 nextIsContent: Bool, nextIsBlank: Bool) {
        func forced(_ kind: ElementKind, markerCount: Int = 1) {
            line.kind = kind
            line.markerLength = leading + markerCount
            line.body = String(trimmed.dropFirst(markerCount)).trimmingCharacters(in: .whitespaces)
        }
        let first = trimmed.first!
        switch first {
        case "!": forced(.action); return
        case "#": forced(.section, markerCount: trimmed.prefix(while: { $0 == "#" }).count); return
        case "=": forced(.synopsis); return
        case "~": forced(.lyrics); return
        case ">":
            if trimmed.hasSuffix("<"), trimmed.count >= 2 {
                forced(.centered)
                line.body = String(line.body.dropLast()).trimmingCharacters(in: .whitespaces)
            } else {
                forced(.transition)
            }
            return
        case "@" where previousBlank: forced(.character); return
        case "." where previousBlank && !trimmed.hasPrefix(".."):
            forced(.sceneHeading)
            extractSceneNumber(&line)
            return
        default: break
        }

        if previousBlank, isScenePrefix(trimmed) {
            line.kind = .sceneHeading
            line.body = trimmed
            extractSceneNumber(&line)
            return
        }
        if previousBlank, nextIsBlank, isTransition(trimmed) {
            line.kind = .transition
            line.body = trimmed
            return
        }
        if previousBlank, nextIsContent, isUppercaseCue(trimmed) {
            line.kind = .character
            line.body = trimmed
            return
        }
        line.kind = .action
        line.body = line.text.trimmingCharacters(in: .newlines)
        if !line.hidden.isEmpty { line.body = trimmed }
    }

    private static func extractSceneNumber(_ line: inout Line) {
        let ns = line.body as NSString
        guard let match = sceneNumberRegex.firstMatch(in: line.body, range: NSRange(location: 0, length: ns.length)) else { return }
        line.sceneNumber = ns.substring(with: match.range(at: 1))
        line.body = ns.substring(to: match.range.location)
    }

    /// Unlike the Fountain spec, a lowercase prefix needs a dot. "Int a kezével." is a Hungarian sentence
    /// ("waves his hand"), and "Belső ajtó" must not become a heading either.
    public static func isScenePrefix(_ text: String) -> Bool {
        let upper = text.uppercased()
        for prefix in scenePrefixes where upper.hasPrefix(prefix) {
            let rest = upper.dropFirst(prefix.count)
            guard let next = rest.first else { continue }
            if next == "." { return true }
            if next == " " || next == "-" || next == "–", text.hasPrefix(prefix) { return true }
        }
        return false
    }

    private static func isTransition(_ text: String) -> Bool {
        guard isUppercaseCue(text) else { return false }
        if text.hasSuffix("TO:") { return true }
        return text.hasSuffix(":") && hungarianTransitions.contains { text.hasPrefix($0) }
    }

    /// True when the text has letters and none of them is lowercase. A parenthetical extension
    /// such as `(o.s.)` is ignored.
    public static func isUppercaseCue(_ text: String) -> Bool {
        var depth = 0
        var hasLetter = false
        for ch in text {
            if ch == "(" { depth += 1; continue }
            if ch == ")" { depth = max(0, depth - 1); continue }
            if depth > 0 { continue }
            if ch.isLowercase { return false }
            if ch.isLetter { hasLetter = true }
        }
        return hasLetter
    }

    private static func titlePageLineCount(_ lines: [String]) -> Int {
        guard let first = lines.first, titleKey(of: first) != nil else { return 0 }
        var count = 0
        for line in lines {
            if line.trimmingCharacters(in: .whitespaces).isEmpty { break }
            count += 1
        }
        return count
    }

    static func titleKey(of line: String) -> String? {
        guard let colon = line.firstIndex(of: ":"), line.first != " ", line.first != "\t" else { return nil }
        let key = line[..<colon].lowercased()
        return titleKeys.contains(key) ? key : nil
    }
}

// MARK: - Outline

public struct SceneInfo: Identifiable, Equatable, Sendable {
    public var id: Int { lineIndex }
    public let lineIndex: Int
    public let location: Int
    public let number: Int
    public let label: String
    public let heading: String
    public let synopsis: String?
}

public struct CharacterInfo: Identifiable, Equatable, Sendable {
    public var id: String { name }
    public let name: String
    public let speeches: Int
    public let words: Int
    /// In how many scenes the character speaks.
    public var scenes = 0
}

public extension Screenplay {
    var scenes: [SceneInfo] {
        var result = [SceneInfo]()
        for (i, line) in lines.enumerated() where line.kind == .sceneHeading {
            var synopsis: String?
            var j = i + 1
            while j < lines.count, lines[j].kind == .blank { j += 1 }
            if j < lines.count, lines[j].kind == .synopsis { synopsis = lines[j].body }
            result.append(SceneInfo(lineIndex: i, location: line.range.location, number: result.count + 1,
                                    label: line.sceneNumber ?? String(result.count + 1),
                                    heading: line.body.uppercased(), synopsis: synopsis))
        }
        return result
    }

    var characters: [CharacterInfo] {
        var speeches = [String: Int]()
        var words = [String: Int]()
        var scenes = [String: Set<Int>]()
        var scene = 0
        var current: String?
        for line in lines {
            switch line.kind {
            case .character:
                let name = Self.characterName(line.body)
                current = name.isEmpty ? nil : name
                if let current {
                    speeches[current, default: 0] += 1
                    scenes[current, default: []].insert(scene)
                }
            case .dialogue:
                if let current { words[current, default: 0] += Self.wordCount(Emphasis.styled(line.body).string) }
            case .parenthetical, .comment: break
            case .sceneHeading:
                scene += 1
                current = nil
            default: current = nil
            }
        }
        return speeches.map { CharacterInfo(name: $0.key, speeches: $0.value, words: words[$0.key] ?? 0, scenes: scenes[$0.key]?.count ?? 0) }
            .sorted { ($0.speeches, $1.name) > ($1.speeches, $0.name) }
    }

    var wordCount: Int {
        printedLines.reduce(0) { $0 + Self.wordCount($1) }
    }

    /// Without any white space.
    var characterCount: Int {
        printedLines.reduce(0) { total, text in total + text.count(where: { !$0.isWhitespace }) }
    }

    /// The text that ends up on the page, without markup, notes or structure lines.
    private var printedLines: [String] {
        lines.compactMap { line in
            switch line.kind {
            case .action, .sceneHeading, .character, .dialogue, .parenthetical, .transition, .centered, .lyrics:
                return Emphasis.styled(line.body).string
            default:
                return nil
            }
        }
    }

    /// `ANNA (O.S.) ^` -> `ANNA`
    static func characterName(_ cue: String) -> String {
        var name = cue
        if name.hasSuffix("^") { name.removeLast() }
        if let paren = name.firstIndex(of: "(") { name = String(name[..<paren]) }
        return name.trimmingCharacters(in: .whitespaces).uppercased()
    }

    private static func wordCount(_ text: String) -> Int {
        text.split(whereSeparator: { $0.isWhitespace }).count
    }
}

// MARK: - Character occurrences

public struct CharacterOccurrence: Identifiable, Equatable, Sendable {
    public var id: Int { range.location }
    public let range: NSRange
    public let sceneLabel: String?
    public let before: String
    public let match: String
    public let after: String
}

public extension Screenplay {
    /// Every place a character is named: cues, and mentions with Hungarian suffixes
    /// ("Annát", "Bencének"), but not the longer name of another character ("ANNAMÁRIA").
    func occurrences(of name: String) -> [CharacterOccurrence] {
        guard let regex = Self.occurrenceRegex(for: name) else { return [] }
        let longerNames = characters.map(\.name).filter { $0 != name && $0.hasPrefix(name) }
        var result = [CharacterOccurrence]()
        var sceneNumber = 0
        var sceneLabel: String?
        for (index, line) in lines.enumerated() {
            if line.kind == .sceneHeading {
                sceneNumber += 1
                sceneLabel = line.sceneNumber ?? String(sceneNumber)
            }
            guard ![.titlePage, .pageBreak, .blank].contains(line.kind), !line.text.isEmpty else { continue }
            let text = line.text as NSString
            for match in regex.matches(in: line.text, range: NSRange(location: 0, length: text.length)) {
                let rest = text.substring(from: match.range.location).uppercased()
                if longerNames.contains(where: { rest.hasPrefix($0) }) { continue }
                let found = text.substring(with: match.range)
                var before = text.substring(to: match.range.location)
                if line.markerLength <= (before as NSString).length {
                    before = (before as NSString).substring(from: line.markerLength)
                }
                let after: String
                if line.kind == .character {
                    after = spokenLine(afterCueAt: index).map { ": " + $0 } ?? ""
                    before = ""
                } else {
                    after = text.substring(from: NSMaxRange(match.range))
                }
                result.append(CharacterOccurrence(
                    range: NSRange(location: line.range.location + match.range.location, length: match.range.length),
                    sceneLabel: sceneLabel, before: Self.contextBefore(before), match: found, after: Self.contextAfter(after)))
            }
        }
        return result
    }

    /// Every case-insensitive match of a search text. Accents count: "kar" does not find "kár".
    func occurrences(matching query: String) -> [CharacterOccurrence] {
        guard !query.isEmpty else { return [] }
        var result = [CharacterOccurrence]()
        var sceneNumber = 0
        var sceneLabel: String?
        for line in lines {
            if line.kind == .sceneHeading {
                sceneNumber += 1
                sceneLabel = line.sceneNumber ?? String(sceneNumber)
            }
            let text = line.text as NSString
            var search = NSRange(location: 0, length: text.length)
            while search.length > 0 {
                let found = text.range(of: query, options: .caseInsensitive, range: search)
                if found.location == NSNotFound { break }
                result.append(CharacterOccurrence(
                    range: NSRange(location: line.range.location + found.location, length: found.length),
                    sceneLabel: sceneLabel, before: Self.contextBefore(text.substring(to: found.location)),
                    match: text.substring(with: found), after: Self.contextAfter(text.substring(from: NSMaxRange(found)))))
                let next = NSMaxRange(found)
                search = NSRange(location: next, length: text.length - next)
            }
        }
        return result
    }

    private func spokenLine(afterCueAt index: Int) -> String? {
        var i = index + 1
        while i < lines.count, lines[i].kind == .parenthetical || lines[i].kind == .comment { i += 1 }
        return i < lines.count && lines[i].kind == .dialogue ? lines[i].body : nil
    }

    private static func occurrenceRegex(for name: String) -> NSRegularExpression? {
        var letters = Array(name.lowercased())
        guard !letters.isEmpty else { return nil }
        // A name-final a/e lengthens before a suffix: Anna -> Annát, Bence -> Bencének.
        let last = letters.removeLast()
        func escaped(_ ch: Character) -> String {
            ch == " " ? "[ \\t]+" : NSRegularExpression.escapedPattern(for: String(ch))
        }
        let ending = last == "a" ? "[aá]" : last == "e" ? "[eé]" : escaped(last)
        let pattern = "(?<![\\p{L}\\p{N}])" + letters.map(escaped).joined() + ending + "\\p{L}{0,6}(?![\\p{L}\\p{N}])"
        return try? NSRegularExpression(pattern: pattern, options: .caseInsensitive)
    }

    private static func plainContext(_ text: String) -> String {
        text.filter { $0 != "*" && $0 != "_" }
    }

    private static func contextBefore(_ text: String, limit: Int = 28) -> String {
        let plain = plainContext(text)
        guard plain.count > limit else { return plain }
        let tail = plain.suffix(limit)
        return "…" + (tail.firstIndex(of: " ").map { String(tail[tail.index(after: $0)...]) } ?? String(tail))
    }

    private static func contextAfter(_ text: String, limit: Int = 48) -> String {
        let plain = plainContext(text)
        guard plain.count > limit else { return plain }
        let head = plain.prefix(limit)
        return (head.lastIndex(of: " ").map { String(head[..<$0]) } ?? String(head)) + "…"
    }
}

// MARK: - Inline emphasis

public struct InlineStyle: OptionSet, Hashable, Sendable {
    public let rawValue: Int
    public init(rawValue: Int) { self.rawValue = rawValue }
    public static let bold = InlineStyle(rawValue: 1)
    public static let italic = InlineStyle(rawValue: 2)
    public static let underline = InlineStyle(rawValue: 4)
}

public struct StyledText: Equatable, Sendable {
    public var characters: [Character]
    public var styles: [InlineStyle]

    public init(characters: [Character] = [], styles: [InlineStyle] = []) {
        self.characters = characters
        self.styles = styles
    }
    public init(_ string: String, style: InlineStyle = []) {
        characters = Array(string)
        styles = Array(repeating: style, count: characters.count)
    }
    public var string: String { String(characters) }
    public var count: Int { characters.count }

    func slice(_ range: Range<Int>) -> StyledText {
        StyledText(characters: Array(characters[range]), styles: Array(styles[range]))
    }
    func adding(_ style: InlineStyle) -> StyledText {
        StyledText(characters: characters, styles: styles.map { $0.union(style) })
    }
}

public enum Emphasis {
    private static let rules: [(NSRegularExpression, InlineStyle, Int)] = [
        (try! NSRegularExpression(pattern: #"(?<![\\*])\*\*\*(?=[^\s*])(.+?)(?<=[^\s*])\*\*\*(?!\*)"#), [.bold, .italic], 3),
        (try! NSRegularExpression(pattern: #"(?<![\\*])\*\*(?=[^\s*])(.+?)(?<=[^\s*])\*\*(?!\*)"#), [.bold], 2),
        (try! NSRegularExpression(pattern: #"(?<![\\*])\*(?=[^\s*])(.+?)(?<=[^\s*])\*(?!\*)"#), [.italic], 1),
        (try! NSRegularExpression(pattern: #"(?<![\\_])_(?=[^\s_])(.+?)(?<=[^\s_])_(?!_)"#), [.underline], 1),
    ]
    private static let escapeRegex = try! NSRegularExpression(pattern: #"\\[*_]"#)

    /// Per-UTF-16-unit styles, and which units are markup rather than text.
    public static func scan(_ string: String) -> (styles: [InlineStyle], markup: [Bool]) {
        let length = (string as NSString).length
        var styles = [InlineStyle](repeating: [], count: length)
        var markup = [Bool](repeating: false, count: length)
        guard string.contains("*") || string.contains("_") else { return (styles, markup) }
        let whole = NSRange(location: 0, length: length)
        for (regex, style, width) in rules {
            regex.enumerateMatches(in: string, range: whole) { match, _, _ in
                guard let r = match?.range else { return }
                if markup[r.location] && width == 1 { return }
                for i in r.location..<NSMaxRange(r) { styles[i].formUnion(style) }
                for i in 0..<width {
                    markup[r.location + i] = true
                    markup[NSMaxRange(r) - 1 - i] = true
                }
            }
        }
        escapeRegex.enumerateMatches(in: string, range: whole) { match, _, _ in
            if let r = match?.range { markup[r.location] = true }
        }
        return (styles, markup)
    }

    public static func styled(_ string: String) -> StyledText {
        let (styles, markup) = scan(string)
        var result = StyledText()
        var offset = 0
        for ch in string {
            let width = ch.utf16.count
            if !markup[offset] {
                result.characters.append(ch)
                result.styles.append(styles[offset])
            }
            offset += width
        }
        return result
    }
}

// MARK: - Title page

public struct TitlePage: Equatable, Sendable {
    public var title = ""
    public var credit = ""
    public var author = ""
    public var source = ""
    public var draftDate = ""
    public var contact = ""
    public var copyright = ""

    public init() {}

    public var isEmpty: Bool { self == TitlePage() }

    /// Number of source lines the title page occupies, not counting the blank line after it.
    static func lineCount(in text: String) -> Int {
        parseableLines(text).count
    }

    private static func parseableLines(_ text: String) -> [String] {
        let lines = text.components(separatedBy: "\n")
        guard let first = lines.first, FountainParser.titleKey(of: first) != nil else { return [] }
        return Array(lines.prefix { !$0.trimmingCharacters(in: .whitespaces).isEmpty })
    }

    public static func parse(_ text: String) -> TitlePage {
        var values = [String: [String]]()
        var key = ""
        for line in parseableLines(text) {
            if let found = FountainParser.titleKey(of: line) {
                key = found
                let value = line[line.index(after: line.firstIndex(of: ":")!)...].trimmingCharacters(in: .whitespaces)
                values[key, default: []] += value.isEmpty ? [] : [value]
            } else {
                values[key, default: []].append(line.trimmingCharacters(in: .whitespaces))
            }
        }
        func value(_ keys: String...) -> String {
            keys.compactMap { values[$0] }.first?.joined(separator: "\n") ?? ""
        }
        var page = TitlePage()
        page.title = value("title")
        page.credit = value("credit")
        page.author = value("author", "authors")
        page.source = value("source")
        page.draftDate = value("draft date", "date")
        page.contact = value("contact")
        page.copyright = value("copyright")
        return page
    }

    public var fountain: String {
        let fields = [("Title", title), ("Credit", credit), ("Author", author), ("Source", source),
                      ("Draft date", draftDate), ("Contact", contact), ("Copyright", copyright)]
        return fields.compactMap { key, value -> String? in
            let parts = value.components(separatedBy: "\n").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
            guard let first = parts.first else { return nil }
            if parts.count == 1 { return "\(key): \(first)" }
            return ([key + ":"] + parts.map { "    " + $0 }).joined(separator: "\n")
        }.joined(separator: "\n")
    }

    /// The source text with its title page replaced by this one. Keys it has no field for stay as they were.
    public func applied(to text: String) -> String {
        var lines = text.components(separatedBy: "\n")
        let count = Self.lineCount(in: text)
        var others = [String]()
        var isOther = false
        for line in lines.prefix(count) {
            if let key = FountainParser.titleKey(of: line) { isOther = key == "notes" || key == "revision" }
            if isOther { others.append(line) }
        }
        lines.removeFirst(count)
        while let first = lines.first, first.trimmingCharacters(in: .whitespaces).isEmpty, lines.count > 1 { lines.removeFirst() }
        let bodyText = lines.joined(separator: "\n")
        let page = ((isEmpty ? [] : [fountain]) + others).joined(separator: "\n")
        return page.isEmpty ? bodyText : page + "\n\n" + bodyText
    }
}
