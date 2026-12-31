import CoreGraphics
import CoreText
import Foundation

/// What goes on a printed page besides the script: page numbers and the document's name at the top.
public struct PrintOptions: Equatable, Sendable {
    public enum Numbering: String, CaseIterable, Sendable {
        case none
        /// As is the custom: the first page goes without a number.
        case fromSecond
        case all
    }

    public var numbering: Numbering
    public var header: Bool

    public init(numbering: Numbering = .fromSecond, header: Bool = false) {
        self.numbering = numbering
        self.header = header
    }

    public static let numberingKey = "pageNumbering"
    public static let headerKey = "printHeader"

    /// As chosen in the Script menu.
    public static var current: PrintOptions {
        let defaults = UserDefaults.standard
        return PrintOptions(numbering: defaults.string(forKey: numberingKey).flatMap(Numbering.init(rawValue:)) ?? .fromSecond,
                            header: defaults.bool(forKey: headerKey))
    }
}

public enum PDFRenderer {
    private static func font(_ style: InlineStyle) -> CTFont {
        let name: String
        switch (style.contains(.bold), style.contains(.italic)) {
        case (true, true): name = "CourierNewPS-BoldItalicMT"
        case (true, false): name = "CourierNewPS-BoldMT"
        case (false, true): name = "CourierNewPS-ItalicMT"
        case (false, false): name = "CourierNewPSMT"
        }
        return CTFontCreateWithName(name as CFString, 12, nil)
    }

    public static func render(_ play: Screenplay, format: PageFormat, title: String? = nil, name: String? = nil, revised: Set<Int> = [],
                              options: PrintOptions = PrintOptions()) -> Data {
        render(pages: Paginator.paginate(play, format: format, revised: revised), format: format, title: title, name: name, options: options)
    }

    /// `name` is what the top of the pages shows when the options ask for it; without one, the title.
    public static func render(pages: [Page], format: PageFormat, title: String?, name: String? = nil, options: PrintOptions = PrintOptions()) -> Data {
        let data = NSMutableData()
        var box = CGRect(x: 0, y: 0, width: format.width, height: format.height)
        var info: [CFString: Any] = [kCGPDFContextCreator: "Scripter"]
        if let title, !title.isEmpty { info[kCGPDFContextTitle] = title }
        guard let consumer = CGDataConsumer(data: data as CFMutableData),
              let context = CGContext(consumer: consumer, mediaBox: &box, info as CFDictionary) else { return Data() }

        var bodyPage = 0
        for page in pages {
            context.beginPDFPage(nil)
            context.setFillColor(CGColor(gray: 0, alpha: 1))
            if !page.isTitlePage {
                bodyPage += 1
                let headerBaseline = format.height - 36 - format.lineHeight
                let number: Int? = switch options.numbering {
                case .none: nil
                case .fromSecond: bodyPage > 1 ? bodyPage : nil
                case .all: bodyPage
                }
                var labelWidth = 0
                if let number {
                    let label = "\(number)."
                    labelWidth = label.count
                    draw(StyledText(label), x: format.width - format.marginRight - Double(label.count) * format.charWidth,
                         baseline: headerBaseline, format: format, in: context)
                }
                if options.header, let name = name ?? title, !name.isEmpty {
                    // Left, on the number's line; cut short where it would reach the number.
                    let room = max(format.columns - labelWidth - 4, 8)
                    let shown = name.count > room ? String(name.prefix(room - 1)) + "…" : name
                    draw(StyledText(shown), x: format.marginLeft, baseline: headerBaseline, format: format, in: context)
                }
            }
            for (row, slot) in page.slots.enumerated() {
                guard let slot else { continue }
                let baseline = format.height - format.marginTop - Double(row + 1) * format.lineHeight + 2.5
                draw(slot.text, x: format.marginLeft + Double(slot.column) * format.charWidth,
                     baseline: baseline, format: format, in: context)
                for beside in slot.beside {
                    draw(beside.text, x: format.marginLeft + Double(beside.column) * format.charWidth,
                         baseline: baseline, format: format, in: context)
                }
                // A revision mark, in the right margin as is the custom.
                if slot.isRevised || slot.beside.contains(where: \.isRevised) {
                    draw(StyledText("*"), x: format.width - format.marginRight + 2 * format.charWidth,
                         baseline: baseline, format: format, in: context)
                }
                if let number = slot.sceneNumber {
                    draw(StyledText(number), x: format.marginLeft - 36 - Double(number.count) * format.charWidth,
                         baseline: baseline, format: format, in: context)
                }
            }
            context.endPDFPage()
        }
        context.closePDF()
        return data as Data
    }

    /// Runs are positioned on the 7.2 pt character grid, so a fallback glyph cannot shift the text after it.
    private static func draw(_ text: StyledText, x: Double, baseline: Double, format: PageFormat, in context: CGContext) {
        var start = 0
        while start < text.count {
            let style = text.styles[start]
            var end = start + 1
            while end < text.count, text.styles[end] == style { end += 1 }
            let run = String(text.characters[start..<end])
            let attributes = [kCTFontAttributeName: font(style), kCTForegroundColorFromContextAttributeName: true] as CFDictionary
            let line = CTLineCreateWithAttributedString(CFAttributedStringCreate(nil, run as CFString, attributes))
            let runX = x + Double(start) * format.charWidth
            context.textPosition = CGPoint(x: runX, y: baseline)
            CTLineDraw(line, context)
            // CTLineDraw ignores underline attributes.
            if style.contains(.underline) {
                context.fill(CGRect(x: runX, y: baseline - 1.5, width: Double(end - start) * format.charWidth, height: 0.6))
            }
            start = end
        }
    }
}
