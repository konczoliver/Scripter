// Turns Resources/translations.txt into <language>.lproj folders:
//   swift make_strings.swift <translations.txt> <Resources folder>
// The Hungarian text is the key in the code. A ␠ stands for a space at the edge of a text,
// which the " | " column separator would otherwise swallow.
import Foundation

let arguments = CommandLine.arguments
let table = try String(contentsOfFile: arguments[1], encoding: .utf8)
let output = URL(fileURLWithPath: arguments[2])
let rows = table.split(separator: "\n").map { $0.components(separatedBy: " | ").map { $0.replacingOccurrences(of: "␠", with: " ") } }
let languages = rows[0]

func quoted(_ text: String) -> String {
    "\"" + text.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\""
}

/// Hungarian text with no-break spaces where a line should not end: after articles and short conjunctions,
/// before "is", between a number and its unit, inside product names. Only the displayed text gets them, never
/// the key. Keys, code (`…`) and menu items (⟦…⟧, themselves keys) stay as they are, and so do menu titles and
/// other short labels, which never wrap, and which system-wide shortcuts find by their exact title.
func withNoBreakSpaces(_ text: String) -> String {
    let nbsp = "\u{00A0}"
    func replacing(_ pattern: String, with template: String, in text: String) -> String {
        text.replacingOccurrences(of: pattern, with: template, options: .regularExpression)
    }
    let wraps = text.count >= 30 && !text.hasSuffix("…")
    let protected = try! NSRegularExpression(pattern: "`[^`]*`|⟦[^⟧]*⟧")
    let source = text as NSString
    var result = "", position = 0
    func addProse(to end: Int) {
        var prose = source.substring(with: NSRange(location: position, length: end - position))
        prose = replacing("(?<![\\p{L}\\p{N}])(%d|[0-9]+) (?=\\p{L})", with: "$1" + nbsp, in: prose)
        prose = replacing("(?<!\\p{L})(kb\\.) ", with: "$1" + nbsp, in: prose)
        if wraps {
            prose = replacing("(?i)(?<![\\p{L}\\p{N}-])(a|az|egy|s|és|de|ha|ne|nem|sem) ", with: "$1" + nbsp, in: prose)
            prose = replacing(" (?=is(?!\\p{L}))", with: nbsp, in: prose)
            prose = replacing("(Final) (Draft)|(US) (Letter)", with: "$1$3" + nbsp + "$2$4", in: prose)
        }
        result += prose
    }
    for match in protected.matches(in: text, range: NSRange(location: 0, length: source.length)) {
        addProse(to: match.range.location)
        result += source.substring(with: match.range)
        position = NSMaxRange(match.range)
    }
    addProse(to: source.length)
    return result
}

var failed = false
for (number, row) in rows.enumerated() where row.count != languages.count {
    print("line \(number + 1): \(row.count) columns instead of \(languages.count): \(row[0])")
    failed = true
}
if failed { exit(1) }

let english = languages.firstIndex(of: "en")!
for (column, language) in languages.enumerated() {
    let folder = output.appendingPathComponent(language + ".lproj")
    try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    let lines = rows.dropFirst().map { quoted($0[0]) + " = " + quoted(language == "hu" ? withNoBreakSpaces($0[column]) : $0[column]) + ";" }
    try lines.joined(separator: "\n").write(to: folder.appendingPathComponent("Localizable.strings"), atomically: true, encoding: .utf8)

    // Finder's name for the file kind, under the English one Info.plist holds, and the About panel's copyright line.
    var infoPlist = [String]()
    if let kind = rows.first(where: { $0[0] == "Fountain forgatókönyv" }) {
        infoPlist.append(quoted(kind[english]) + " = " + quoted(kind[column]) + ";")
    }
    if let copyright = rows.first(where: { $0[0].hasPrefix("© ") }) {
        infoPlist.append(quoted("NSHumanReadableCopyright") + " = " + quoted(copyright[column]) + ";")
    }
    try infoPlist.joined(separator: "\n").write(to: folder.appendingPathComponent("InfoPlist.strings"), atomically: true, encoding: .utf8)
}
