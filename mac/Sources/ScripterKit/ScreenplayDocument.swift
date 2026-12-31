import SwiftUI
import UniformTypeIdentifiers

extension UTType {
    static let fountain = UTType(exportedAs: "local.scripter.fountain", conformingTo: .plainText)
    /// Final Draft's documents, under whatever identifier the system knows them by: Final Draft's own if it
    /// is installed, otherwise the one the app declares.
    static let finalDraft = UTType(filenameExtension: "fdx", conformingTo: .xml) ?? UTType(importedAs: "com.finaldraft.fdx", conformingTo: .xml)
}

/// The text view owns editing and undo. NSTextView registers its changes on the document's
/// undo manager, which is also what marks this reference document as edited.
public final class ScreenplayDocument: ReferenceFileDocument {
    public typealias Snapshot = String

    public static let readableContentTypes: [UTType] = [.fountain, .plainText, .finalDraft]
    /// A Final Draft file opens converted and is saved back as Final Draft, without the notes, the sections
    /// and the snapshots, which that format has no place for. Saved as Fountain, it keeps them all.
    public static let writableContentTypes: [UTType] = [.fountain, .plainText, .finalDraft]

    @Published public var text: String
    public let library: SnapshotLibrary

    public init(text: String = "") {
        self.text = text
        library = SnapshotLibrary()
    }

    public required init(configuration: ReadConfiguration) throws {
        guard let data = configuration.file.regularFileContents else {
            throw CocoaError(.fileReadCorruptFile)
        }
        if configuration.contentType.conforms(to: .finalDraft) || FinalDraftImporter.isFinalDraft(data) {
            text = try FinalDraftImporter.fountain(from: data)
            library = SnapshotLibrary()
            return
        }
        let file = SnapshotArchive.split(Self.decode(data))
        text = file.body
        library = SnapshotLibrary(items: file.snapshots)
    }

    public func snapshot(contentType: UTType) throws -> String {
        SnapshotArchive.join(body: text, snapshots: library.items)
    }

    public func fileWrapper(snapshot: String, configuration: WriteConfiguration) throws -> FileWrapper {
        // Final Draft has no place for the snapshots, the notes or the sections: only the script goes in.
        if configuration.contentType.conforms(to: .finalDraft) {
            return FileWrapper(regularFileWithContents: Data(FinalDraftExporter.fdx(from: SnapshotArchive.split(snapshot).body).utf8))
        }
        return FileWrapper(regularFileWithContents: Data(snapshot.utf8))
    }

    /// What Quick Look shows for a file: the script without its stored snapshots, laid out for print.
    public static func previewPDF(fileData: Data, format: PageFormat) -> Data {
        let body = FinalDraftImporter.isFinalDraft(fileData)
            ? (try? FinalDraftImporter.fountain(from: fileData)) ?? ""
            : SnapshotArchive.split(decode(fileData)).body
        let title = TitlePage.parse(body).title.replacingOccurrences(of: "\n", with: " ")
        return PDFRenderer.render(FountainParser.parse(body), format: format, title: title, options: .current)
    }

    /// UTF-8 first, then the Central European encoding older Hungarian text files tend to use. UTF-16, which some
    /// Windows programs save text in, is known by the mark it starts with.
    static func decode(_ data: Data) -> String {
        let bytes = [UInt8](data)
        let decoded: String
        if bytes.starts(with: [0xFF, 0xFE]) || bytes.starts(with: [0xFE, 0xFF]) {
            let low = bytes[0] == 0xFF ? 0 : 1
            decoded = String(decoding: stride(from: 0, to: bytes.count - 1, by: 2).map { i in
                UInt16(bytes[i + low]) | UInt16(bytes[i + 1 - low]) << 8
            }, as: UTF16.self)
        } else {
            // Never nothing: an empty text would be saved over the file.
            decoded = String(data: data, encoding: .utf8) ?? String(data: data, encoding: .windowsCP1250) ?? String(decoding: bytes, as: UTF8.self)
        }
        return clean(decoded)
    }

    /// The text with one kind of line end, and without control characters, which print nothing.
    static func clean(_ text: String) -> String {
        var result = String.UnicodeScalarView()
        var previous: Unicode.Scalar?
        for scalar in text.unicodeScalars {
            defer { previous = scalar }
            switch scalar.value {
            case 0x0A where previous == "\r": continue
            case 0x0A, 0x0B, 0x0C, 0x0D, 0x85, 0x2028, 0x2029: result.append("\n")
            case 0x09: result.append(scalar)
            case 0..<0x20: continue
            case 0xFEFF where previous == nil: continue
            default: result.append(scalar)
            }
        }
        return String(result)
    }
}
