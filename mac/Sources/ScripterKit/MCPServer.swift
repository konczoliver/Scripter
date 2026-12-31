import AppKit
import Foundation
import PDFKit

// AI assistants reach Scripter through the Model Context Protocol. The assistant starts this same program with `--mcp`,
// and that copy, which shows no window, speaks the protocol with it over standard input and output. What the assistant asks
// for is passed on to the running app through a local socket that only this user can open, and that exists only while the
// setting is on. The texts are in English: assistants read them, not the user.

/// What a tool gives back to the assistant.
public struct MCPReply: Equatable, Sendable {
    public var text: String
    public var isError = false
    public var png: Data?

    public init(_ text: String, isError: Bool = false, png: Data? = nil) {
        self.text = text
        self.isError = isError
        self.png = png
    }

    public static func failure(_ text: String) -> MCPReply { MCPReply(text, isError: true) }

    /// In the protocol's form, which also travels through the socket.
    var json: [String: Any] {
        var content: [[String: Any]] = [["type": "text", "text": text]]
        if let png { content.append(["type": "image", "mimeType": "image/png", "data": png.base64EncodedString()]) }
        return ["content": content, "isError": isError]
    }
}

// MARK: - Protocol

/// The protocol's messages, one JSON object to a line. Knows nothing of the app: tool calls go to the given function.
public enum MCPProtocol {
    static let versions = ["2025-06-18", "2025-03-26", "2024-11-05"]

    static let instructions = """
        Scripter is a screenwriting app. Its screenplays are plain text in the Fountain format: scene headings such as INT. HOUSE - \
        DAY, character names in capitals with their dialogue on the next line, a blank line between elements. These tools work on \
        the screenplays the user has open. Every change shows up in the user's window at once and can be undone there. An edit \
        may renumber the scenes: its answer says how. Before larger changes, save a snapshot with create_snapshot. Write in the language of the screenplay.
        """

    private static func tool(_ name: String, _ title: String, _ description: String, _ properties: [String: [String: Any]] = [:],
                             required: [String] = [], changes: Bool = false, replacesAll: Bool = false) -> [String: Any] {
        var properties = properties
        if name != "list_screenplays" {
            properties["screenplay"] = ["type": "string", "description": "Which one: its id or name from list_screenplays. Without it, the frontmost one."]
        }
        return ["name": name, "title": title, "description": description,
                "inputSchema": ["type": "object", "properties": properties, "required": required, "additionalProperties": false],
                "annotations": ["readOnlyHint": !changes, "destructiveHint": replacesAll, "openWorldHint": false]]
    }

    private static let sceneProperty: [String: Any] = ["type": "string", "description": "The scene's number as in get_outline, such as 3 or 12A."]

    static let tools: [[String: Any]] = [
        tool("list_screenplays", "List open screenplays", "The screenplays open in Scripter, the frontmost one first, with their length."),
        tool("get_outline", "Get the outline", "The scenes with their numbers, headings and synopses, the characters with how much they speak, and the notes."),
        tool("read_screenplay", "Read a screenplay", "The text in Fountain format: all of it, or one scene.", ["scene": sceneProperty]),
        tool("edit_screenplay", "Edit a screenplay", "Replaces a passage. old_text has to be in the text exactly once, line breaks included: "
             + "take in more of what is around it if it is not unique. An empty new_text deletes the passage.",
             ["old_text": ["type": "string", "description": "The passage as it stands now."],
              "new_text": ["type": "string", "description": "What goes in its place, in Fountain format."]],
             required: ["old_text", "new_text"], changes: true),
        tool("insert_text", "Insert text", "Adds text as paragraphs of its own, at the end of the screenplay or after a scene.",
             ["text": ["type": "string", "description": "The new text in Fountain format."], "after_scene": sceneProperty],
             required: ["text"], changes: true),
        tool("undo_last_edit", "Undo your last edit", "Takes back the last edit made through these tools, and called again, the one before it. "
             + "Only edits by edit_screenplay, insert_text and restore_snapshot, never the user's own: if the user has changed the text since, nothing is undone.",
             changes: true),
        tool("create_snapshot", "Save a snapshot", "Keeps the screenplay as it is now among its versions, where the user can restore it from.",
             ["name": ["type": "string", "description": "A short name for this version."]], changes: true),
        tool("list_snapshots", "List the versions", "The saved versions of the screenplay, the newest first: id, name, when it was saved, and its length."),
        tool("restore_snapshot", "Restore a version", "Replaces the whole text of the screenplay with a saved version, and with it everything the user has "
             + "written since. Use it only when the user asks for it. If no version has the present text yet, it is saved as one first.",
             ["snapshot": ["type": "string", "description": "Which version: its id or name from list_snapshots."]],
             required: ["snapshot"], changes: true, replacesAll: true),
        tool("preview_page", "Preview a page", "A picture of a page as it will be printed.",
             ["page": ["type": "integer", "minimum": 1, "description": "Counted from the first sheet, the title page included. Without it, the first one."]]),
    ]

    /// The answer to a message, or nil for one that needs none.
    public static func answer(_ line: String, version: String, call: (String, [String: Any]) -> [String: Any]) -> String? {
        guard let object = try? JSONSerialization.jsonObject(with: Data(line.utf8)) else { return failure(nil, -32700, "Parse error") }
        guard let message = object as? [String: Any], let method = message["method"] as? String else {
            // An answer to something asked of the client: nothing is ever asked, so nothing waits for it.
            if let message = object as? [String: Any], message["result"] != nil || message["error"] != nil { return nil }
            return failure(nil, -32600, "Invalid request")
        }
        // Without an id it is a notification.
        guard let id = message["id"], !(id is NSNull) else { return nil }
        let parameters = message["params"] as? [String: Any] ?? [:]
        switch method {
        case "initialize":
            let asked = parameters["protocolVersion"] as? String ?? ""
            return success(id, ["protocolVersion": versions.contains(asked) ? asked : versions[0], "capabilities": ["tools": [String: Any]()],
                                "serverInfo": ["name": "scripter", "title": "Scripter", "version": version], "instructions": instructions])
        case "ping":
            return success(id, [:])
        case "tools/list":
            return success(id, ["tools": tools])
        case "tools/call":
            guard let name = parameters["name"] as? String, tools.contains(where: { $0["name"] as? String == name }) else {
                return failure(id, -32602, "Unknown tool")
            }
            return success(id, call(name, parameters["arguments"] as? [String: Any] ?? [:]))
        default:
            return failure(id, -32601, "Method not found")
        }
    }

    private static func success(_ id: Any, _ result: [String: Any]) -> String? { encoded(["jsonrpc": "2.0", "id": id, "result": result]) }

    private static func failure(_ id: Any?, _ code: Int, _ message: String) -> String? {
        encoded(["jsonrpc": "2.0", "id": id ?? NSNull(), "error": ["code": code, "message": message]])
    }

    /// On one line: JSONSerialization writes line breaks only inside strings, as \n.
    static func encoded(_ object: [String: Any]) -> String? {
        (try? JSONSerialization.data(withJSONObject: object, options: [.withoutEscapingSlashes, .sortedKeys])).map { String(decoding: $0, as: UTF8.self) }
    }
}

// MARK: - Text

/// The tools' work on the text itself.
public enum MCPText {
    public struct Failure: Error, Equatable {
        public let message: String
    }

    /// A new text, and where it differs: `old` in the text before it was replaced by `new` in this one.
    public struct Edit: Equatable, Sendable {
        public let text: String
        let old: NSRange
        let new: NSRange
    }

    /// "1 scene", but "0 scenes" and "2 scenes".
    static func counted(_ count: Int, _ one: String, _ several: String? = nil) -> String {
        "\(count) \(count == 1 ? one : several ?? one + "s")"
    }

    /// How long a screenplay is, as the lists of screenplays and of versions tell it.
    static func length(of source: String) -> String {
        let play = FountainParser.parse(source)
        return "\(counted(play.scenes.count, "scene")), \(counted(play.wordCount, "word"))"
    }

    /// Which of the open screenplays is meant, the frontmost one being the first: by its id, or else by its name, if only one has it.
    static func choose<T>(_ wanted: String?, from open: [T], id: (T) -> String, name: (T) -> String) throws -> T {
        guard let front = open.first else { throw Failure(message: "No screenplay is open in Scripter. Ask the user to open one.") }
        guard let wanted else { return front }
        if let match = open.first(where: { id($0) == wanted }) { return match }
        let matches = open.filter { name($0).caseInsensitiveCompare(wanted) == .orderedSame }
        guard let match = matches.first else { throw Failure(message: "No open screenplay is called \(wanted). list_screenplays lists them.") }
        guard matches.count == 1 else { throw Failure(message: "Several open screenplays have this name. Use the id from list_screenplays.") }
        return match
    }

    /// By its label, as shown in the scene list, or else by its place in the order.
    static func scene(_ name: String, in play: Screenplay) throws -> (info: SceneInfo, range: NSRange) {
        let scenes = play.scenes
        let wanted = name.trimmingCharacters(in: .whitespaces)
        guard let index = scenes.firstIndex(where: { $0.label.caseInsensitiveCompare(wanted) == .orderedSame }) ?? scenes.firstIndex(where: { String($0.number) == wanted })
        else { throw Failure(message: "There is no scene \(wanted). get_outline lists the scenes.") }
        let end = index + 1 < scenes.count ? scenes[index + 1].location : play.lines.last.map { NSMaxRange($0.range) } ?? 0
        return (scenes[index], NSRange(location: scenes[index].location, length: end - scenes[index].location))
    }

    public static func outline(of play: Screenplay, source: String) -> String {
        var parts = [String]()
        let scenes = play.scenes
        parts.append(scenes.isEmpty ? "No scenes yet." : "Scenes:\n" + scenes.map { "\($0.label). \($0.heading)" + ($0.synopsis.map { " = \($0)" } ?? "") }.joined(separator: "\n"))
        let characters = play.characters
        if !characters.isEmpty {
            parts.append("Characters:\n" + characters.map { "\($0.name): \(counted($0.scenes, "scene")), \(counted($0.speeches, "speech", "speeches")), \(counted($0.words, "word"))" }.joined(separator: "\n"))
        }
        let notes = ScriptTools.notes(in: source)
        if !notes.isEmpty { parts.append("Notes:\n" + notes.map { "- " + $0.text }.joined(separator: "\n")) }
        return parts.joined(separator: "\n\n")
    }

    public static func passage(of source: String, scene name: String?) throws -> String {
        guard let name else { return source }
        let range = try scene(name, in: FountainParser.parse(source)).range
        return (source as NSString).substring(with: range).trimmingCharacters(in: .newlines)
    }

    public static func replacing(_ old: String, with new: String, in source: String) throws -> Edit {
        let old = ScreenplayDocument.clean(old), new = ScreenplayDocument.clean(new)
        guard !old.isEmpty else { throw Failure(message: "old_text is empty. To add text, use insert_text.") }
        let text = source as NSString
        // Literal, so that accents and capitals count and the lengths are those of the text itself.
        let first = text.range(of: old, options: .literal)
        guard first.location != NSNotFound else {
            throw Failure(message: "old_text is not in the screenplay. Read it again: the user may have changed it.")
        }
        let rest = NSRange(location: first.location + 1, length: text.length - first.location - 1)
        guard text.range(of: old, options: .literal, range: rest).location == NSNotFound else {
            throw Failure(message: "old_text is in the screenplay more than once. Take in more of the text around it.")
        }
        return Edit(text: text.replacingCharacters(in: first, with: new), old: first,
                    new: NSRange(location: first.location, length: (new as NSString).length))
    }

    /// One blank line before and after what is put in, as between any two elements.
    public static func inserting(_ added: String, into source: String, afterScene name: String?) throws -> Edit {
        let added = ScreenplayDocument.clean(added).trimmingCharacters(in: .newlines)
        guard !added.trimmingCharacters(in: .whitespaces).isEmpty else { throw Failure(message: "text is empty.") }
        let text = source as NSString
        let place = try name.map { NSMaxRange(try scene($0, in: FountainParser.parse(source)).range) } ?? text.length
        func trimmed(_ part: String, atEnd: Bool) -> String {
            var lines = part.components(separatedBy: "\n")
            while let line = atEnd ? lines.last : lines.first, line.trimmingCharacters(in: .whitespaces).isEmpty {
                if atEnd { lines.removeLast() } else { lines.removeFirst() }
            }
            return lines.joined(separator: "\n")
        }
        let before = trimmed(text.substring(to: place), atEnd: true), after = trimmed(text.substring(from: place), atEnd: false)
        let result = [before, added, after].filter { !$0.isEmpty }.joined(separator: "\n\n") + (source.hasSuffix("\n") && after.isEmpty ? "\n" : "")
        let start = (before as NSString).length, rest = (after as NSString).length
        return Edit(text: result, old: NSRange(location: start, length: text.length - rest - start),
                    new: NSRange(location: start, length: (result as NSString).length - rest - start))
    }

    /// The newest first, with the time as the user's clock shows it.
    static func list(of snapshots: [ScriptSnapshot]) -> String {
        guard !snapshots.isEmpty else { return "This screenplay has no saved versions. create_snapshot saves one." }
        let time = DateFormatter()
        time.locale = Locale(identifier: "en_US_POSIX")
        time.dateFormat = "yyyy-MM-dd HH:mm"
        // Those of the same moment stay in the order of the app's own list, which is also the newest first.
        let sorted = snapshots.enumerated().sorted { ($1.element.date, $0.offset) < ($0.element.date, $1.offset) }.map(\.element)
        return sorted.map { "\($0.id.uuidString): \($0.name) (\(time.string(from: $0.date)), \(length(of: $0.text)))" }.joined(separator: "\n")
    }

    /// By its id, or else by its name, if only one has it.
    static func snapshot(_ name: String, in snapshots: [ScriptSnapshot]) throws -> ScriptSnapshot {
        let wanted = name.trimmingCharacters(in: .whitespacesAndNewlines)
        if let match = snapshots.first(where: { $0.id.uuidString.caseInsensitiveCompare(wanted) == .orderedSame }) { return match }
        let matches = snapshots.filter { $0.name.trimmingCharacters(in: .whitespacesAndNewlines).caseInsensitiveCompare(wanted) == .orderedSame }
        guard let match = matches.first else { throw Failure(message: "This screenplay has no saved version called \(wanted). list_snapshots lists them.") }
        guard matches.count == 1 else { throw Failure(message: "Several saved versions have this name. Use the id from list_snapshots.") }
        return match
    }

    /// What an edit did to the scenes, with the numbers of get_outline.
    struct Changes: Equatable {
        /// Which scenes it added, removed or changed.
        var what: String
        /// Which other scenes have a new number, or nil if none.
        var renumbered: String?
        var text: String { [what, renumbered].compactMap { $0 }.joined(separator: " ") }
    }

    /// `old` and `new` are the ranges that differ. Outside them a heading is known by its place, as there may be several alike.
    /// With `undoing` it tells what came back, `result` being the text from before an edit.
    static func changes(from source: String, to result: String, old: NSRange, new: NSRange, undoing: Bool = false) -> Changes {
        struct Part { let info: SceneInfo; let headingEnd: Int; let body: String }
        func parts(_ source: String) -> (front: String, scenes: [Part]) {
            let play = FountainParser.parse(source), text = source as NSString, scenes = play.scenes
            func trimmed(_ from: Int, _ to: Int) -> String {
                text.substring(with: NSRange(location: from, length: max(0, to - from))).trimmingCharacters(in: .whitespacesAndNewlines)
            }
            return (trimmed(0, scenes.first?.location ?? text.length), scenes.indices.map { index in
                let headingEnd = min(NSMaxRange(play.lines[scenes[index].lineIndex].range), text.length)
                return Part(info: scenes[index], headingEnd: headingEnd,
                            body: trimmed(headingEnd, index + 1 < scenes.count ? scenes[index + 1].location : text.length))
            })
        }
        let before = parts(source), after = parts(result)
        let places = Dictionary(uniqueKeysWithValues: after.scenes.indices.map { (after.scenes[$0].info.location, $0) })
        var pairs = [(old: Int, new: Int)](), gone = [Int]()
        for (index, scene) in before.scenes.enumerated() {
            let place = scene.headingEnd <= old.location ? scene.info.location
                : scene.info.location >= NSMaxRange(old) ? scene.info.location - NSMaxRange(old) + NSMaxRange(new) : nil
            if let match = place.flatMap({ places[$0] }) { pairs.append((index, match)) } else { gone.append(index) }
        }
        let placed = Set(pairs.map(\.new))
        var added = after.scenes.indices.filter { !placed.contains($0) }
        // Within the edit, a scene is the same if its heading is.
        var goneThere = Set<Int>(), newThere = Set<Int>()
        for change in added.map({ after.scenes[$0].info.heading }).difference(from: gone.map { before.scenes[$0].info.heading }) {
            switch change {
            case .remove(let offset, _, _): goneThere.insert(offset)
            case .insert(let offset, _, _): newThere.insert(offset)
            }
        }
        pairs += zip(gone.indices.filter { !goneThere.contains($0) }.map { gone[$0] }, added.indices.filter { !newThere.contains($0) }.map { added[$0] }).map { ($0, $1) }
        gone = goneThere.sorted().map { gone[$0] }
        added = newThere.sorted().map { added[$0] }
        // As many new headings as old ones: rewritten ones.
        if gone.count == added.count {
            pairs += zip(gone, added).map { ($0, $1) }
            (gone, added) = ([], [])
        }
        pairs.sort { $0.new < $1.new }

        /// "one name end." or "several name; name severalEnd."
        func list(_ one: String, _ several: String, _ names: [String], _ end: String = "", _ severalEnd: String = "") -> String? {
            guard names.count > 1 else { return names.first.map { "\(one) \($0)\(end)." } }
            let shown = names.count > 8 ? names.prefix(6) + ["and \(names.count - 6) more"] : names[...]
            return "\(several) " + shown.joined(separator: "; ") + "\(severalEnd)."
        }
        func name(_ scene: Part) -> String { "\(scene.info.label), \(scene.info.heading)" }
        let renamed = pairs.filter { before.scenes[$0.old].info.heading != after.scenes[$0.new].info.heading }
        let edited = pairs.filter { before.scenes[$0.old].info.heading == after.scenes[$0.new].info.heading && before.scenes[$0.old].body != after.scenes[$0.new].body }
        var what = (undoing ? [
            list("Scene", "Scenes", added.map { name(after.scenes[$0]) }, " is back", " are back"),
            list("The added scene", "The added scenes", gone.map { name(before.scenes[$0]) }, " was removed", " were removed"),
            list("The heading of scene", "The headings of scenes", renamed.map { "\(name(after.scenes[$0.new])) (it was \(before.scenes[$0.old].info.heading))" },
                 " was restored", " were restored"),
            list("The text of scene", "The text of scenes", edited.map { name(after.scenes[$0.new]) }, " was restored", " was restored"),
        ] : [
            list("Added scene", "Added scenes", added.map { name(after.scenes[$0]) }),
            list("Removed old scene", "Removed old scenes", gone.map { name(before.scenes[$0]) }),
            list("Changed the heading of scene", "Changed the headings of scenes", renamed.map { "\(name(after.scenes[$0.new])) (it was \(before.scenes[$0.old].info.heading))" }),
            list("Edited scene", "Edited scenes", edited.map { name(after.scenes[$0.new]) }),
        ]).compactMap { $0 }
        if before.front != after.front, before.scenes.isEmpty == after.scenes.isEmpty {
            let place = after.scenes.isEmpty ? "the text, which has no scenes" : "the text before the first scene"
            what.append(undoing ? "Restored \(place)." : "Edited \(place).")
        }

        // Runs of numbers that moved together, as ranges.
        var runs = [(old: ClosedRange<Int>?, new: ClosedRange<Int>?, names: (String, String))]()
        for pair in pairs {
            let from = before.scenes[pair.old].info.label, to = after.scenes[pair.new].info.label
            guard from != to else { continue }
            let numbers = Int(from).flatMap { from in Int(to).map { (from, $0) } }
            if let numbers, let last = runs.last, let lastOld = last.old, let lastNew = last.new,
               lastOld.upperBound + 1 == numbers.0, lastNew.upperBound + 1 == numbers.1 {
                runs[runs.count - 1].old = lastOld.lowerBound...numbers.0
                runs[runs.count - 1].new = lastNew.lowerBound...numbers.1
            } else {
                runs.append((numbers.map { $0.0...$0.0 }, numbers.map { $0.1...$0.1 }, (from, to)))
            }
        }
        var moved = runs.prefix(5).map { run in
            guard let old = run.old, let new = run.new, old.count > 1 else { return "old \(run.names.0) is now \(run.names.1)" }
            return "old \(old.lowerBound)–\(old.upperBound) are now \(new.lowerBound)–\(new.upperBound)"
        }
        if runs.count > moved.count { moved.append("and others, see get_outline") }
        return Changes(what: what.isEmpty ? "Only blank lines changed." : what.joined(separator: " "),
                       renumbered: moved.isEmpty ? nil : "Later scenes were renumbered: " + moved.joined(separator: ", ") + ".")
    }
}

// MARK: - Tools

/// The tools in the running app, on the open screenplays.
@MainActor
enum MCPTools {
    static func call(_ name: String, _ arguments: [String: Any]) -> MCPReply {
        func string(_ key: String) -> String? {
            // A scene number may come as a number.
            (arguments[key] as? String) ?? (arguments[key] as? NSNumber)?.stringValue
        }
        let open = ScriptWindows.open
        if name == "list_screenplays" {
            guard !open.isEmpty else { return MCPReply("No screenplay is open in Scripter.") }
            return MCPReply(open.map { "\($0.id): \($0.name) (\(MCPText.length(of: $0.controller.text)))" }.joined(separator: "\n"))
        }
        do {
            let script = try MCPText.choose(string("screenplay"), from: open, id: \.id, name: \.name)
            switch name {
            case "get_outline":
                return MCPReply(MCPText.outline(of: FountainParser.parse(script.controller.text), source: script.controller.text))
            case "read_screenplay":
                let text = try MCPText.passage(of: script.controller.text, scene: string("scene"))
                return MCPReply(text.isEmpty ? "The screenplay is empty." : text)
            case "edit_screenplay":
                guard let old = string("old_text"), let new = string("new_text") else { return .failure("old_text and new_text are needed.") }
                return change(script, try MCPText.replacing(old, with: new, in: script.controller.text))
            case "insert_text":
                guard let text = string("text") else { return .failure("text is needed.") }
                return change(script, try MCPText.inserting(text, into: script.controller.text, afterScene: string("after_scene")))
            case "undo_last_edit":
                return finish(script, AssistantEdits.undoLast(in: script.controller))
            case "create_snapshot":
                let given = string("name")?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                let snapshot = script.library.add(name: given.isEmpty ? script.library.nextDefaultName : given, text: script.controller.text)
                markEdited(script)
                return MCPReply("Saved as \(snapshot.name).")
            case "list_snapshots":
                return MCPReply(MCPText.list(of: script.library.items))
            case "restore_snapshot":
                guard let wanted = string("snapshot") else { return .failure("snapshot is needed.") }
                let kept = script.library.items.count
                let reply = finish(script, AssistantEdits.restore(try MCPText.snapshot(wanted, in: script.library.items), in: script.controller, library: script.library))
                if script.library.items.count != kept { markEdited(script) }
                return reply
            case "preview_page":
                return preview(script, page: (arguments["page"] as? NSNumber)?.intValue ?? 1)
            default:
                return .failure("Unknown tool.")
            }
        } catch let failure as MCPText.Failure {
            return .failure(failure.message)
        } catch {
            return .failure(error.localizedDescription)
        }
    }

    private static func change(_ script: ScriptWindows.OpenScript, _ edit: MCPText.Edit) -> MCPReply {
        finish(script, AssistantEdits.apply(edit, to: script.controller))
    }

    /// The versions are in the document's file too, but not in its undo manager, which tells of the other changes.
    private static func markEdited(_ script: ScriptWindows.OpenScript) {
        script.window.flatMap { NSDocumentController.shared.document(for: $0) }?.updateChangeCount(.changeDone)
    }

    private static func finish(_ script: ScriptWindows.OpenScript, _ reply: MCPReply) -> MCPReply {
        guard !reply.isError else { return reply }
        script.controller.updateOutline()
        script.actions.refreshPreview()
        return reply
    }

    /// Whether every undo step so far is closed: what is done before that would become part of the last one. A step ends with
    /// an event, and an app in the background gets none, so this also sends one.
    static func stepsAreClosed() -> Bool {
        guard ScriptWindows.open.contains(where: { ($0.controller.textView.undoManager?.groupingLevel ?? 0) > 0 }) else { return true }
        if let event = NSEvent.otherEvent(with: .applicationDefined, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0,
                                          context: nil, subtype: 0, data1: 0, data2: 0) { NSApp.postEvent(event, atStart: false) }
        return false
    }

    private static func preview(_ script: ScriptWindows.OpenScript, page number: Int) -> MCPReply {
        guard let pdf = PDFDocument(data: script.actions.makePDF()), pdf.pageCount > 0 else { return .failure("There is nothing to print yet.") }
        guard let page = pdf.page(at: number - 1), number >= 1 else { return .failure("There is no page \(number): the screenplay has \(pdf.pageCount).") }
        let size = page.bounds(for: .mediaBox).size, scale = 1.5
        let width = Int(size.width * scale), height = Int(size.height * scale)
        guard let context = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                                      space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue) else { return .failure("The page could not be drawn.") }
        context.setFillColor(gray: 1, alpha: 1)
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        context.scaleBy(x: scale, y: scale)
        page.draw(with: .mediaBox, to: context)
        guard let image = context.makeImage(), let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:]) else {
            return .failure("The page could not be drawn.")
        }
        return MCPReply("Page \(number) of \(pdf.pageCount).", png: png)
    }
}

/// The assistant's edits in the document's own undo manager, where each is a step marked as the assistant's. The mark stays
/// with the step through undo and redo, so the step on top tells whose the last change was.
@MainActor
enum AssistantEdits {
    private static let key = UndoManager.UserInfoKey("ScripterAssistantEdit")
    private static let busy = MCPReply.failure("The user is just typing. Try again in a moment.")

    private final class Step {
        let edit: MCPText.Edit
        init(_ edit: MCPText.Edit) { self.edit = edit }
    }

    /// As a single step that the user can undo, with the view left where it is.
    static func apply(_ edit: MCPText.Edit, to controller: EditorController) -> MCPReply {
        guard isReady(controller) else { return busy }
        let source = controller.text
        guard edit.text != source else { return MCPReply("Nothing changed: the text is the same.") }
        let changes = MCPText.changes(from: source, to: edit.text, old: edit.old, new: edit.new)
        replace(edit, in: controller)
        return MCPReply(changes.text + " The user can undo it in Scripter.")
    }

    static func restore(_ snapshot: ScriptSnapshot, in controller: EditorController, library: SnapshotLibrary,
                        canKeep: (ScriptSnapshot) -> Bool = SnapshotArchive.canKeep) -> MCPReply {
        guard isReady(controller) else { return busy }
        let outcome = SnapshotRestore.run(snapshot, in: controller, library: library, canKeep: canKeep) { text in
            replace(MCPText.Edit(text: text, old: NSRange(location: 0, length: (controller.text as NSString).length),
                                 new: NSRange(location: 0, length: (text as NSString).length)), in: controller)
        }
        switch outcome {
        case .unchanged:
            return MCPReply("Nothing changed: the text is already the same as \(snapshot.name).")
        case .notSaved:
            return .failure("Nothing was restored: the present text could not be saved as a version first.")
        case let .restored(before, isNew):
            let scenes = FountainParser.parse(controller.text).scenes.count
            return MCPReply("Restored \(snapshot.name). The screenplay now has \(scenes == 0 ? "no scenes" : scenes == 1 ? "1 scene" : "\(scenes) scenes"). "
                            + (isNew ? "The text from before was saved as" : "No new version was needed, as the text from before is already saved as")
                            + " \(before.name), id \(before.id.uuidString). "
                            + "Scene numbers may have changed: read the outline again with get_outline. The user can undo it in Scripter.")
        }
    }

    /// Not in the middle of composing a character, nor before the last undo step is closed.
    private static func isReady(_ controller: EditorController) -> Bool {
        !controller.textView.hasMarkedText() && controller.textView.undoManager?.groupingLevel ?? 0 == 0
    }

    private static func replace(_ edit: MCPText.Edit, in controller: EditorController) {
        count(1, in: controller)
        controller.replaceAll(with: edit.text, keepingView: true)
        controller.textView.undoManager?.setActionUserInfoValue(Step(edit), forKey: key)
    }

    static func undoLast(in controller: EditorController) -> MCPReply {
        guard let undoManager = controller.textView.undoManager else { return .failure("There is no edit of yours to undo in this screenplay.") }
        guard isReady(controller) else { return busy }
        guard controller.assistantEditCount > 0 else { return .failure("There is no edit of yours to undo in this screenplay.") }
        let source = controller.text
        guard undoManager.canUndo, let step = undoManager.undoActionUserInfoValue(forKey: key) as? Step, step.edit.text == source else {
            return .failure("Nothing was undone: the user has changed the screenplay since your last edit. Read it again, and use edit_screenplay if something still has to change.")
        }
        undoManager.undo()
        let changes = MCPText.changes(from: source, to: controller.text, old: step.edit.new, new: step.edit.old, undoing: true)
        return MCPReply("Undid your last edit. \(changes.text) The user can redo it in Scripter.")
    }

    /// How many of the edits are in the text now: undo and redo, whoever asks for them, count along.
    private static func count(_ difference: Int, in controller: EditorController) {
        controller.assistantEditCount += difference
        controller.textView.undoManager?.registerUndo(withTarget: controller.textView) { [weak controller] _ in
            MainActor.assumeIsolated {
                if let controller { count(-difference, in: controller) }
            }
        }
    }
}

// MARK: - Connection

/// The local socket between the app and its `--mcp` copies. One call goes through a connection: a line of JSON each way.
enum MCPSocket {
    static let enabledKey = "mcpEnabled"
    private static let longestMessage = 64 * 1024 * 1024

    /// In the user's own folder under /var/folders, which no other user can look into, and whose path is short enough for a socket.
    static let path: String = {
        var buffer = [CChar](repeating: 0, count: Int(PATH_MAX))
        let length = confstr(_CS_DARWIN_USER_DIR, &buffer, buffer.count)
        let folder = length > 0 ? String(cString: buffer) : NSTemporaryDirectory()
        return folder + (Bundle.main.bundleIdentifier ?? "local.scripter.Scripter") + ".mcp"
    }()

    /// Calls `body` with the address, if the path fits into one.
    private static func withAddress(_ path: String, _ body: (UnsafePointer<sockaddr>, socklen_t) -> Int32) -> Int32 {
        var address = sockaddr_un()
        address.sun_family = sa_family_t(AF_UNIX)
        let bytes = Array(path.utf8)
        guard bytes.count < MemoryLayout.size(ofValue: address.sun_path) else { return -1 }
        withUnsafeMutableBytes(of: &address.sun_path) { $0.copyBytes(from: bytes) }
        return withUnsafePointer(to: &address) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) { body($0, socklen_t(MemoryLayout<sockaddr_un>.size)) }
        }
    }

    private static func prepare(_ socket: Int32, timeout: Int) {
        var on: Int32 = 1
        setsockopt(socket, SOL_SOCKET, SO_NOSIGPIPE, &on, socklen_t(MemoryLayout<Int32>.size))
        var time = timeval(tv_sec: timeout, tv_usec: 0)
        setsockopt(socket, SOL_SOCKET, SO_RCVTIMEO, &time, socklen_t(MemoryLayout<timeval>.size))
        setsockopt(socket, SOL_SOCKET, SO_SNDTIMEO, &time, socklen_t(MemoryLayout<timeval>.size))
    }

    static func listen(at path: String) -> Int32? {
        let socket = Darwin.socket(AF_UNIX, SOCK_STREAM, 0)
        guard socket >= 0 else { return nil }
        // Left behind by a copy that was not quit properly.
        unlink(path)
        guard withAddress(path, { bind(socket, $0, $1) }) == 0, chmod(path, 0o600) == 0, Darwin.listen(socket, 8) == 0 else {
            close(socket)
            return nil
        }
        return socket
    }

    /// Whoever is at the other end has to be the same user.
    static func isOwn(_ socket: Int32) -> Bool {
        var user = uid_t(), group = gid_t()
        return getpeereid(socket, &user, &group) == 0 && user == getuid()
    }

    static func connect(to path: String) -> Int32? {
        let socket = Darwin.socket(AF_UNIX, SOCK_STREAM, 0)
        guard socket >= 0 else { return nil }
        guard withAddress(path, { Darwin.connect(socket, $0, $1) }) == 0, isOwn(socket) else {
            close(socket)
            return nil
        }
        return socket
    }

    static func readLine(from socket: Int32, timeout: Int) -> String? {
        prepare(socket, timeout: timeout)
        var data = Data(), buffer = [UInt8](repeating: 0, count: 65536)
        while data.count < longestMessage {
            let count = recv(socket, &buffer, buffer.count, 0)
            guard count > 0 else { return nil }
            data.append(contentsOf: buffer[..<count])
            if buffer[count - 1] == 10 { return String(decoding: data.dropLast(), as: UTF8.self) }
        }
        return nil
    }

    @discardableResult
    static func write(_ line: String, to socket: Int32) -> Bool {
        prepare(socket, timeout: 10)
        let bytes = Array((line + "\n").utf8)
        var sent = 0
        while sent < bytes.count {
            let count = bytes[sent...].withUnsafeBytes { send(socket, $0.baseAddress, $0.count, 0) }
            guard count > 0 else { return false }
            sent += count
        }
        return true
    }
}

/// The app's end of the socket, open only while the setting is on.
@MainActor
enum MCPServer {
    private static var source: DispatchSourceRead?

    static func applySetting() {
        if UserDefaults.standard.bool(forKey: MCPSocket.enabledKey) { start() } else { stop() }
    }

    private static func start() {
        guard source == nil, let socket = MCPSocket.listen(at: MCPSocket.path) else { return }
        let source = DispatchSource.makeReadSource(fileDescriptor: socket, queue: .global(qos: .userInitiated))
        source.setEventHandler {
            let connection = accept(socket, nil, nil)
            guard connection >= 0 else { return }
            DispatchQueue.global(qos: .userInitiated).async { serve(connection) }
        }
        source.setCancelHandler { close(socket) }
        source.resume()
        self.source = source
    }

    static func stop() {
        guard let source else { return }
        source.cancel()
        self.source = nil
        unlink(MCPSocket.path)
    }

    private nonisolated static func serve(_ connection: Int32) {
        defer { close(connection) }
        guard MCPSocket.isOwn(connection), let line = MCPSocket.readLine(from: connection, timeout: 10) else { return }
        // For a moment only: while the user is dragging something, a step may stay open for long.
        for _ in 0..<100 {
            if DispatchQueue.main.sync(execute: { MainActor.assumeIsolated { MCPTools.stepsAreClosed() } }) { break }
            usleep(10_000)
        }
        let answer = DispatchQueue.main.sync {
            MainActor.assumeIsolated { () -> String? in
                // It may have been turned off since the connection was made.
                guard UserDefaults.standard.bool(forKey: MCPSocket.enabledKey),
                      let request = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any],
                      let tool = request["tool"] as? String else { return nil }
                return MCPProtocol.encoded(MCPTools.call(tool, request["arguments"] as? [String: Any] ?? [:]).json)
            }
        }
        if let answer { MCPSocket.write(answer, to: connection) }
    }
}

/// The program started by the assistant, with `--mcp`: from standard input to the app and back, until the input ends.
public enum MCPBridge {
    public static let argument = "--mcp"

    public static func run() {
        setvbuf(stdout, nil, _IOLBF, 0)
        let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "1.0"
        while let line = readLine() {
            guard !line.isEmpty, let answer = MCPProtocol.answer(line, version: version, call: forward) else { continue }
            print(answer)
        }
    }

    static func forward(_ tool: String, _ arguments: [String: Any]) -> [String: Any] {
        // Read anew each time: the user may just have turned it on.
        UserDefaults.standard.synchronize()
        guard UserDefaults.standard.bool(forKey: MCPSocket.enabledKey) else {
            return MCPReply.failure("Assistants are not allowed to use Scripter. The user can allow it in Scripter > Settings > AI Assistant.").json
        }
        guard let socket = MCPSocket.connect(to: MCPSocket.path) else {
            return MCPReply.failure("Scripter is not running. Ask the user to open it.").json
        }
        defer { close(socket) }
        guard let request = MCPProtocol.encoded(["tool": tool, "arguments": arguments]), MCPSocket.write(request, to: socket),
              let line = MCPSocket.readLine(from: socket, timeout: 60),
              let answer = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any] else {
            return MCPReply.failure("Scripter did not answer.").json
        }
        return answer
    }
}
