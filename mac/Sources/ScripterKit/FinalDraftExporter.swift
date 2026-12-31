import Foundation

/// A screenplay as Final Draft's `.fdx`: the paragraph types Final Draft has (scene heading, action,
/// character, parenthetical, dialogue, transition), bold, italic and underline, the title page, scene
/// numbers, forced page breaks and dual dialogue. Sections, synopses and notes are left out, as in print.
public enum FinalDraftExporter {
    private enum Node {
        case paragraph(String)
        /// A character's cue and what follows it, which dual dialogue takes as a whole.
        case speech([String])
    }

    public static func fdx(from source: String) -> String {
        let play = FountainParser.parse(source)
        var nodes = [Node]()
        var startsNewPage = false

        func paragraph(_ type: String, _ text: String, number: String? = nil, alignment: String? = nil, style: InlineStyle = []) -> String {
            var attributes = "Type=\"\(type)\""
            if let alignment { attributes += " Alignment=\"\(alignment)\"" }
            if let number { attributes += " Number=\"\(escaped(number))\"" }
            if startsNewPage {
                attributes += " StartsNewPage=\"Yes\""
                startsNewPage = false
            }
            return "<Paragraph \(attributes)>\(runs(Emphasis.styled(text).adding(style)))</Paragraph>"
        }

        var i = 0
        let lines = play.lines
        while i < lines.count {
            let line = lines[i]
            switch line.kind {
            case .sceneHeading:
                nodes.append(.paragraph(paragraph("Scene Heading", line.body, number: line.sceneNumber)))
            case .action:
                if !line.body.trimmingCharacters(in: .whitespaces).isEmpty {
                    nodes.append(.paragraph(paragraph("Action", line.body)))
                }
            case .lyrics:
                nodes.append(.paragraph(paragraph("Action", line.body, style: .italic)))
            case .centered:
                nodes.append(.paragraph(paragraph("Action", line.body, alignment: "Center")))
            case .transition:
                nodes.append(.paragraph(paragraph("Transition", line.body)))
            case .pageBreak:
                startsNewPage = true
            case .character:
                var cue = line.body.trimmingCharacters(in: .whitespaces)
                let isSecondOfDual = cue.hasSuffix("^")
                if isSecondOfDual { cue = String(cue.dropLast()).trimmingCharacters(in: .whitespaces) }
                var speech = [paragraph("Character", cue.uppercased())]
                while i + 1 < lines.count, [.parenthetical, .dialogue, .comment].contains(lines[i + 1].kind) {
                    i += 1
                    let part = lines[i]
                    if part.kind == .parenthetical {
                        speech.append(paragraph("Parenthetical", part.body))
                    } else if part.kind == .dialogue, !part.body.trimmingCharacters(in: .whitespaces).isEmpty {
                        speech.append(paragraph("Dialogue", part.body))
                    }
                }
                // `^` after a cue puts this speech beside the one before it.
                if isSecondOfDual, case let .speech(first) = nodes.last {
                    nodes.removeLast()
                    nodes.append(.paragraph("<Paragraph><DualDialogue>" + (first + speech).joined() + "</DualDialogue></Paragraph>"))
                } else {
                    nodes.append(.speech(speech))
                }
            default:
                break
            }
            i += 1
        }

        let content = nodes.flatMap { node -> [String] in
            switch node {
            case let .paragraph(text): return [text]
            case let .speech(paragraphs): return paragraphs
            }
        }
        return """
        <?xml version="1.0" encoding="UTF-8" standalone="no" ?>
        <FinalDraft DocumentType="Script" Template="No" Version="5">
        <Content>
        \(content.joined(separator: "\n"))
        </Content>
        \(titlePage(of: play))
        </FinalDraft>

        """
    }

    /// The title page, centered, with the details at the bottom, as Paginator prints it.
    private static func titlePage(of play: Screenplay) -> String {
        let info = TitlePage.parse(play.lines.prefix { $0.kind == .titlePage }.map(\.text).joined(separator: "\n"))
        guard !info.isEmpty else { return "" }
        var paragraphs = [String]()
        func add(_ value: String, alignment: String, style: InlineStyle = []) {
            for part in value.components(separatedBy: "\n") where !part.trimmingCharacters(in: .whitespaces).isEmpty {
                paragraphs.append("<Paragraph Type=\"Action\" Alignment=\"\(alignment)\">\(runs(StyledText(part, style: style)))</Paragraph>")
            }
        }
        func gap() { paragraphs.append("<Paragraph Type=\"Action\"><Text></Text></Paragraph>") }
        add(info.title.uppercased(), alignment: "Center", style: .bold)
        gap()
        add(info.credit, alignment: "Center")
        add(info.author, alignment: "Center")
        add(info.source, alignment: "Center")
        gap()
        for value in [info.draftDate, info.contact, info.copyright] { add(value, alignment: "Left") }
        return "<TitlePage>\n<Content>\n" + paragraphs.joined(separator: "\n") + "\n</Content>\n</TitlePage>"
    }

    /// Styled text as Final Draft's runs, one `Text` element per change of style.
    private static func runs(_ text: StyledText) -> String {
        guard text.count > 0 else { return "<Text></Text>" }
        var result = ""
        var start = 0
        while start < text.count {
            let style = text.styles[start]
            var end = start + 1
            while end < text.count, text.styles[end] == style { end += 1 }
            let names = [(InlineStyle.bold, "Bold"), (.italic, "Italic"), (.underline, "Underline")]
                .filter { style.contains($0.0) }.map(\.1)
            let attribute = names.isEmpty ? "" : " Style=\"\(names.joined(separator: "+"))\""
            result += "<Text\(attribute)>\(escaped(String(text.characters[start..<end])))</Text>"
            start = end
        }
        return result
    }

    private static func escaped(_ text: String) -> String {
        // Control characters, as in text pasted from a PDF, are not allowed in XML, not even escaped.
        String(String.UnicodeScalarView(text.unicodeScalars.filter { ($0.value >= 32 || $0 == "\t") && $0.value != 0xFFFE && $0.value != 0xFFFF }))
            .replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;")
            .replacingOccurrences(of: ">", with: "&gt;").replacingOccurrences(of: "\"", with: "&quot;")
    }
}

/// A Final Draft `.fdx` read back as Fountain: the paragraph types, bold, italic and underline, scene
/// numbers, page breaks, dual dialogue and the title page. What Fountain has no word for becomes action.
public enum FinalDraftImporter {
    public static func isFinalDraft(_ data: Data) -> Bool {
        String(decoding: data.prefix(512), as: UTF8.self).contains("<FinalDraft")
    }

    public static func fountain(from data: Data) throws -> String {
        let document = try XMLDocument(data: data)
        var blocks = [[String]]()
        var speech: [String]?

        func endSpeech() {
            // A name with nothing under it would be action; two spaces stand for an empty line of dialogue.
            if let speech { blocks.append(speech.count == 1 ? speech + ["  "] : speech) }
            speech = nil
        }
        func add(_ paragraph: XMLElement, dualSecond: Bool = false) {
            let type = paragraph.attribute(forName: "Type")?.stringValue ?? "Action"
            let text = runs(of: paragraph)
            if paragraph.attribute(forName: "StartsNewPage")?.stringValue == "Yes" {
                endSpeech()
                blocks.append(["==="])
            }
            switch type {
            case "Character":
                endSpeech()
                var cue = text.trimmingCharacters(in: .whitespaces)
                if kind(of: cue, next: "x") != .character { cue = "@" + cue }
                speech = [cue + (dualSecond ? " ^" : "")]
            // Without a character, it can only be action. An empty one would cut what follows off from the character.
            case "Parenthetical" where speech != nil, "Dialogue" where speech != nil:
                if !text.trimmingCharacters(in: .whitespaces).isEmpty { speech?.append(text) }
            default:
                endSpeech()
                guard !text.trimmingCharacters(in: .whitespaces).isEmpty else { return }
                switch type {
                case "Scene Heading":
                    var heading = text.uppercased()
                    if kind(of: heading) != .sceneHeading { heading = "." + heading }
                    if let number = paragraph.attribute(forName: "Number")?.stringValue, !number.isEmpty { heading += " #\(number)#" }
                    blocks.append([heading])
                case "Transition":
                    blocks.append(["> " + text.uppercased()])
                default:
                    if paragraph.attribute(forName: "Alignment")?.stringValue == "Center" {
                        blocks.append(["> " + text + " <"])
                    } else {
                        // Action that Fountain would take for something else gets its mark.
                        blocks.append([kind(of: text) == .action ? text : "!" + text])
                    }
                }
            }
        }

        for paragraph in try document.nodes(forXPath: "/FinalDraft/Content/Paragraph").compactMap({ $0 as? XMLElement }) {
            if let dual = paragraph.elements(forName: "DualDialogue").first {
                var characters = 0
                for inner in dual.elements(forName: "Paragraph") {
                    if inner.attribute(forName: "Type")?.stringValue == "Character" { characters += 1 }
                    add(inner, dualSecond: characters == 2 && inner.attribute(forName: "Type")?.stringValue == "Character")
                }
            } else {
                add(paragraph)
            }
        }
        endSpeech()

        var body = blocks.map { $0.joined(separator: "\n") }.joined(separator: "\n\n")
        let title = try titlePage(of: document)
        if title.isEmpty, let first = blocks.first?.first, FountainParser.titleKey(of: first) != nil { body = "!" + body }
        return (title.isEmpty ? "" : title.fountain + "\n\n") + body + "\n"
    }

    /// What a paragraph of its own would be in Fountain, with this line under it.
    private static func kind(of text: String, next: String = "") -> ElementKind {
        FountainParser.parse("\n" + text + "\n" + next).lines[1].kind
    }

    /// The words between the title and the author, in the languages of the interface.
    private static let byLines: Set<String> = [
        "by", "written by", "screenplay by", "írta", "geschrieben von", "écrit par", "escrito por", "scritto da", "scenariusz", "автор",
        "脚本", "각본", "编剧",
    ]

    /// Final Draft's title page is free-form text. The first group of centered lines is taken as the title, then come a
    /// "by" line, the author, and the rest as the source; the left-aligned lines are the contact details. Nothing is dropped.
    private static func titlePage(of document: XMLDocument) throws -> TitlePage {
        var groups = [[String]]()
        var contact = [String]()
        var newGroup = true
        for paragraph in try document.nodes(forXPath: "/FinalDraft/TitlePage/Content/Paragraph").compactMap({ $0 as? XMLElement }) {
            let text = runs(of: paragraph).replacingOccurrences(of: "*", with: "").trimmingCharacters(in: .whitespaces)
            if text.isEmpty {
                newGroup = true
            } else if paragraph.attribute(forName: "Alignment")?.stringValue != "Center" {
                contact.append(text)
            } else {
                if newGroup { groups.append([]) }
                newGroup = false
                groups[groups.count - 1].append(text)
            }
        }

        let lines = groups.flatMap { $0 }
        let by = lines.indices.dropFirst().first { byLines.contains(lines[$0].lowercased()) }
        var titleLines = groups.count > 1 ? groups[0].count : by ?? min(1, lines.count)
        if let by { titleLines = min(titleLines, by) }
        var rest = Array(lines.dropFirst(titleLines))
        var page = TitlePage()
        // An unknown first line of several is most likely a "by" line too.
        if by != nil || rest.count > 1 { page.credit = rest.remove(at: by.map { $0 - titleLines } ?? 0) }
        page.title = lines.prefix(titleLines).joined(separator: "\n")
        page.author = rest.first ?? ""
        page.source = rest.dropFirst().joined(separator: "\n")
        page.contact = contact.joined(separator: "\n")
        return page
    }

    /// A paragraph's text runs, with Fountain's markers for their styles.
    private static func runs(of paragraph: XMLElement) -> String {
        paragraph.elements(forName: "Text").map { run in
            let text = ScreenplayDocument.clean(run.stringValue ?? "").replacingOccurrences(of: "\n", with: " ")
            let style = run.attribute(forName: "Style")?.stringValue ?? ""
            let core = text.trimmingCharacters(in: .whitespaces)
            guard !core.isEmpty, !style.isEmpty else { return text }
            var marked = core
            if style.contains("Italic") { marked = "*" + marked + "*" }
            if style.contains("Bold") { marked = "**" + marked + "**" }
            if style.contains("Underline") { marked = "_" + marked + "_" }
            let leading = String(text.prefix(while: { $0 == " " })), trailing = String(text.reversed().prefix(while: { $0 == " " }))
            return leading + marked + trailing
        }.joined()
    }
}
