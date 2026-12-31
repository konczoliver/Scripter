import Foundation
import QuickLookUI
import ScripterKit
import UniformTypeIdentifiers

/// Finder's Quick Look preview of .fountain files: the same paginated PDF as the app's print preview.
@objc(ScripterPreviewProvider)
final class PreviewProvider: QLPreviewProvider, QLPreviewingController {
    func providePreview(for request: QLFilePreviewRequest) async throws -> QLPreviewReply {
        let data = try Data(contentsOf: request.fileURL)
        let format = PageFormat.a4
        let pdf = ScreenplayDocument.previewPDF(fileData: data, format: format)
        return QLPreviewReply(dataOfContentType: .pdf, contentSize: CGSize(width: format.width, height: format.height)) { _ in pdf }
    }
}

// An app extension's process is run by this Foundation entry point, which has no public declaration.
@_silgen_name("NSExtensionMain")
func NSExtensionMain(_ argc: Int32, _ argv: UnsafeMutablePointer<UnsafeMutablePointer<CChar>?>) -> Int32

exit(NSExtensionMain(CommandLine.argc, CommandLine.unsafeArgv))
