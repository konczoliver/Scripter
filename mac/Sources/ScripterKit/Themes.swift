import AppKit
import SwiftUI

public enum PaperPattern: Sendable {
    case plain, grain, ruled, legal, grid, dots
}

/// One mode of a theme, in 0xRRGGBB colors.
public struct ThemePalette: Sendable {
    let paper, desk, text, heading, character, dialogue, parenthetical, transition: UInt32
    let section, synopsis, note, marker, highlight: UInt32
}

/// How the screenplay looks in the editor. It does not touch the PDF, which always prints black on white.
public struct EditorTheme: Identifiable, Sendable {
    public let id: String
    public let name: String
    public var displayName: String { L(name) }
    public let pattern: PaperPattern
    public let light: ThemePalette
    public let dark: ThemePalette

    private func color(_ path: KeyPath<ThemePalette, UInt32>) -> NSColor {
        let light = self.light[keyPath: path], dark = self.dark[keyPath: path]
        return NSColor(name: nil) { appearance in
            Self.nsColor(appearance.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? dark : light)
        }
    }

    private static func nsColor(_ hex: UInt32) -> NSColor {
        NSColor(srgbRed: CGFloat(hex >> 16 & 0xFF) / 255, green: CGFloat(hex >> 8 & 0xFF) / 255,
                blue: CGFloat(hex & 0xFF) / 255, alpha: 1)
    }

    var paper: NSColor { color(\.paper) }
    var desk: NSColor { color(\.desk) }
    var text: NSColor { color(\.text) }
    var heading: NSColor { color(\.heading) }
    var character: NSColor { color(\.character) }
    var dialogue: NSColor { color(\.dialogue) }
    var parenthetical: NSColor { color(\.parenthetical) }
    var transition: NSColor { color(\.transition) }
    var section: NSColor { color(\.section) }
    var synopsis: NSColor { color(\.synopsis) }
    var note: NSColor { color(\.note) }
    var marker: NSColor { color(\.marker) }
    var highlight: NSColor { color(\.highlight) }

    public static let classic = EditorTheme(
        id: "classic", name: "Klasszikus", pattern: .plain,
        light: .init(paper: 0xFFFFFF, desk: 0xFFFFFF, text: 0x1C1C1E, heading: 0x000000, character: 0x1C1C1E, dialogue: 0x1C1C1E,
                     parenthetical: 0x1C1C1E, transition: 0x1C1C1E, section: 0x0A6C7A, synopsis: 0x6E6E73, note: 0xA8560A, marker: 0xC7C7CC, highlight: 0xDCDCE0),
        dark: .init(paper: 0x1E1E1E, desk: 0x1E1E1E, text: 0xE5E5E7, heading: 0xFFFFFF, character: 0xE5E5E7, dialogue: 0xE5E5E7,
                    parenthetical: 0xE5E5E7, transition: 0xE5E5E7, section: 0x66C8D6, synopsis: 0x98989D, note: 0xE0A458, marker: 0x55555A, highlight: 0x45454A))

    public static let all: [EditorTheme] = [
        classic,
        EditorTheme(
            id: "sheet", name: "Fehér lap", pattern: .plain,
            light: .init(paper: 0xFFFFFF, desk: 0xECECEF, text: 0x1C1C1E, heading: 0x000000, character: 0x1C1C1E, dialogue: 0x1C1C1E,
                         parenthetical: 0x636366, transition: 0x636366, section: 0x0A6C7A, synopsis: 0x6E6E73, note: 0xA8560A, marker: 0xC7C7CC, highlight: 0xDCDCE0),
            dark: .init(paper: 0x242426, desk: 0x141416, text: 0xE5E5E7, heading: 0xFFFFFF, character: 0xE5E5E7, dialogue: 0xE5E5E7,
                        parenthetical: 0xA1A1A6, transition: 0xA1A1A6, section: 0x66C8D6, synopsis: 0x98989D, note: 0xE0A458, marker: 0x55555A, highlight: 0x45454A)),
        EditorTheme(
            id: "cream", name: "Krémpapír", pattern: .grain,
            light: .init(paper: 0xFBF5E6, desk: 0xEBE2CC, text: 0x3A2F23, heading: 0x1F160D, character: 0x6B4220, dialogue: 0x3A2F23,
                         parenthetical: 0x77654F, transition: 0x7E5126, section: 0x6B5D14, synopsis: 0x7A6B54, note: 0xA6461F, marker: 0xCDBFA3, highlight: 0xEEDDB0),
            dark: .init(paper: 0x26201A, desk: 0x1B1611, text: 0xE8DCC6, heading: 0xF7EDD8, character: 0xE0B878, dialogue: 0xE8DCC6,
                        parenthetical: 0xAD9C81, transition: 0xC99A5B, section: 0xC9B458, synopsis: 0x9C8D75, note: 0xE08A5B, marker: 0x5A4E3E, highlight: 0x4A3D28)),
        EditorTheme(
            id: "typewriter", name: "Írógép", pattern: .grain,
            light: .init(paper: 0xF3EDDD, desk: 0xDFD8C5, text: 0x23272E, heading: 0x8C1C13, character: 0x23272E, dialogue: 0x23272E,
                         parenthetical: 0x5C5F63, transition: 0x8C1C13, section: 0x8C1C13, synopsis: 0x66675F, note: 0x8C1C13, marker: 0xC9C2AE, highlight: 0xE3D9BC),
            dark: .init(paper: 0x1A1C20, desk: 0x111215, text: 0xD8D4C8, heading: 0xF0715C, character: 0xD8D4C8, dialogue: 0xD8D4C8,
                        parenthetical: 0x9D9A90, transition: 0xF0715C, section: 0xF0715C, synopsis: 0x8F8D84, note: 0xF0A25C, marker: 0x4A4C50, highlight: 0x3D3F44)),
        EditorTheme(
            id: "legal", name: "Sárga jegyzettömb", pattern: .legal,
            light: .init(paper: 0xFDF6B8, desk: 0xE6DD98, text: 0x1F2A44, heading: 0x14213D, character: 0x2B3A67, dialogue: 0x1F2A44,
                         parenthetical: 0x565C66, transition: 0x565C66, section: 0x8A2B20, synopsis: 0x5F6050, note: 0x9E2F22, marker: 0xBDB57A, highlight: 0xF2E27A),
            dark: .init(paper: 0x2A2718, desk: 0x1C1A10, text: 0xEADFA0, heading: 0xFFF4B8, character: 0xA9C1F5, dialogue: 0xEADFA0,
                        parenthetical: 0xB0A878, transition: 0xB0A878, section: 0xF09A8C, synopsis: 0x9E9672, note: 0xF09A8C, marker: 0x5A5535, highlight: 0x57502A)),
        EditorTheme(
            id: "blueprint", name: "Tervrajz", pattern: .grid,
            light: .init(paper: 0xEAF2FB, desk: 0xD5E2F2, text: 0x17375E, heading: 0x0B2545, character: 0x1B56A0, dialogue: 0x17375E,
                         parenthetical: 0x4A6688, transition: 0x1B56A0, section: 0x0B6E7A, synopsis: 0x54708F, note: 0xA6461F, marker: 0xB5C8DE, highlight: 0xC6DCF5),
            dark: .init(paper: 0x0E2240, desk: 0x091730, text: 0xCFE3FF, heading: 0xFFFFFF, character: 0x7FB7FF, dialogue: 0xCFE3FF,
                        parenthetical: 0x8FB0D8, transition: 0x7FB7FF, section: 0x6FE0E8, synopsis: 0x86A2C4, note: 0xFFB27A, marker: 0x2F4A70, highlight: 0x234673)),
        EditorTheme(
            id: "sage", name: "Zsálya", pattern: .dots,
            light: .init(paper: 0xEEF2E6, desk: 0xDCE3D0, text: 0x2C3A2A, heading: 0x1E2B1C, character: 0x3F6135, dialogue: 0x2C3A2A,
                         parenthetical: 0x5E6D59, transition: 0x3F6135, section: 0x7A5C14, synopsis: 0x64715E, note: 0x9C4F1E, marker: 0xC2CCB5, highlight: 0xD6E3BE),
            dark: .init(paper: 0x1B241B, desk: 0x131A13, text: 0xD6E2CF, heading: 0xEEF7E8, character: 0x9CC28A, dialogue: 0xD6E2CF,
                        parenthetical: 0x9FAF97, transition: 0x9CC28A, section: 0xD8BE6E, synopsis: 0x8D9C86, note: 0xE8A36E, marker: 0x3F4C3D, highlight: 0x34482F)),
        EditorTheme(
            id: "dusk", name: "Alkony", pattern: .plain,
            light: .init(paper: 0xFBEFEA, desk: 0xEFDCD4, text: 0x43283A, heading: 0x2C1426, character: 0x9C2F58, dialogue: 0x43283A,
                         parenthetical: 0x7A5C6C, transition: 0x9C2F58, section: 0x8A4A14, synopsis: 0x80636F, note: 0xA6461F, marker: 0xDCC4BC, highlight: 0xF6D5C9),
            dark: .init(paper: 0x251825, desk: 0x1A101A, text: 0xEBD7E2, heading: 0xFFE9F2, character: 0xF08FB0, dialogue: 0xEBD7E2,
                        parenthetical: 0xB89AAB, transition: 0xF08FB0, section: 0xF0B878, synopsis: 0xA68B9A, note: 0xF5A47A, marker: 0x55405A, highlight: 0x503050)),
        EditorTheme(
            id: "noir", name: "Noir", pattern: .ruled,
            light: .init(paper: 0xE9E7E2, desk: 0xD6D3CC, text: 0x111111, heading: 0x000000, character: 0x000000, dialogue: 0x2A2A2A,
                         parenthetical: 0x555555, transition: 0x555555, section: 0x333333, synopsis: 0x5E5E5E, note: 0x7A1F1F, marker: 0xBDBAB2, highlight: 0xCFCCC4),
            dark: .init(paper: 0x000000, desk: 0x0B0B0B, text: 0xC8C8C8, heading: 0xFFFFFF, character: 0xFFFFFF, dialogue: 0xB8B8B8,
                        parenthetical: 0x8E8E8E, transition: 0x8E8E8E, section: 0xE0E0E0, synopsis: 0x858585, note: 0xE06A6A, marker: 0x3A3A3A, highlight: 0x333333)),
    ]

    public static func named(_ id: String) -> EditorTheme {
        all.first { $0.id == id } ?? classic
    }

    /// A paper chip for menus, with the color of the theme's text as a dot. In dark mode the papers are
    /// all nearly black, so it is mostly the text that tells them apart.
    @MainActor
    var swatch: NSImage {
        NSImage(size: NSSize(width: 16, height: 16), flipped: false) { rect in
            let chip = NSBezierPath(roundedRect: rect.insetBy(dx: 1, dy: 1), xRadius: 4, yRadius: 4)
            paperColorForSwatch.setFill()
            chip.fill()
            NSColor.gray.withAlphaComponent(0.5).setStroke()
            chip.lineWidth = 0.5
            chip.stroke()
            textColorForSwatch.setFill()
            NSBezierPath(ovalIn: NSRect(x: 5, y: 5, width: 6, height: 6)).fill()
            return true
        }
    }
    private var paperColorForSwatch: NSColor { paper }
    private var textColorForSwatch: NSColor { text }

    // MARK: Paper

    private static func grain(light: Bool) -> NSColor {
        let size = 128
        let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8, samplesPerPixel: 4,
                                   hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
        var state: UInt64 = 0x5C21_9A7E
        for y in 0..<size {
            for x in 0..<size {
                state = state &* 6364136223846793005 &+ 1442695040888963407
                let alpha = Double((state >> 56) & 0xFF) / 255 * 0.05
                rep.setColor(NSColor(white: light ? 0 : 1, alpha: alpha), atX: x, y: y)
            }
        }
        let image = NSImage(size: NSSize(width: size, height: size))
        image.addRepresentation(rep)
        return NSColor(patternImage: image)
    }
    private nonisolated(unsafe) static let grainOnLight = grain(light: true)
    private nonisolated(unsafe) static let grainOnDark = grain(light: false)

    /// Paints the desk and the sheet behind the text. `origin` is the top left of the first text line.
    func drawPaper(in dirty: NSRect, bounds: NSRect, origin: NSPoint, textWidth: CGFloat, lineHeight: CGFloat, isDark: Bool) {
        desk.setFill()
        dirty.fill()
        // Without a desk around it there is no sheet to draw: the text simply sits on the background.
        guard light.desk != light.paper else { return }
        let margin = min(origin.x, lineHeight * 2.4)
        let sheet = NSRect(x: origin.x - margin, y: bounds.minY, width: textWidth + margin * 2, height: bounds.height)
        paper.setFill()
        sheet.intersection(dirty).fill()
        NSColor.black.withAlphaComponent(isDark ? 0.5 : 0.08).setFill()
        NSRect(x: sheet.minX - 1, y: dirty.minY, width: 1, height: dirty.height).fill()
        NSRect(x: sheet.maxX, y: dirty.minY, width: 1, height: dirty.height).fill()

        let visible = sheet.intersection(dirty)
        guard !visible.isEmpty, lineHeight > 0 else { return }
        let firstRow = Int(((visible.minY - origin.y) / lineHeight).rounded(.down))
        let lastRow = Int(((visible.maxY - origin.y) / lineHeight).rounded(.up))
        func rowY(_ row: Int) -> CGFloat { origin.y + CGFloat(row) * lineHeight }

        switch pattern {
        case .plain:
            break
        case .grain:
            (isDark ? Self.grainOnDark : Self.grainOnLight).setFill()
            visible.fill(using: .sourceOver)
        case .ruled, .legal:
            marker.withAlphaComponent(pattern == .legal ? 0.8 : 0.5).setFill()
            for row in firstRow...lastRow {
                NSRect(x: visible.minX, y: rowY(row) - 1, width: visible.width, height: 1).fill()
            }
            if pattern == .legal {
                NSColor.systemRed.withAlphaComponent(isDark ? 0.45 : 0.4).setFill()
                NSRect(x: sheet.minX + margin * 0.6, y: visible.minY, width: 1, height: visible.height).fill()
            }
        case .grid:
            marker.withAlphaComponent(0.55).setFill()
            for row in firstRow...lastRow {
                NSRect(x: visible.minX, y: rowY(row) - 1, width: visible.width, height: 0.5).fill()
            }
            var x = sheet.minX
            while x < visible.maxX {
                if x >= visible.minX { NSRect(x: x, y: visible.minY, width: 0.5, height: visible.height).fill() }
                x += lineHeight
            }
        case .dots:
            marker.setFill()
            for row in firstRow...lastRow {
                var x = sheet.minX + lineHeight / 2
                while x < visible.maxX {
                    NSBezierPath(ovalIn: NSRect(x: x - 0.75, y: rowY(row) - 2, width: 1.5, height: 1.5)).fill()
                    x += lineHeight
                }
            }
        }
    }
}

// MARK: - Checks used by the tests

extension EditorTheme {
    static func contrast(_ a: UInt32, _ b: UInt32) -> Double {
        func luminance(_ hex: UInt32) -> Double {
            func channel(_ shift: UInt32) -> Double {
                let value = Double(hex >> shift & 0xFF) / 255
                return value <= 0.03928 ? value / 12.92 : pow((value + 0.055) / 1.055, 2.4)
            }
            return 0.2126 * channel(16) + 0.7152 * channel(8) + 0.0722 * channel(0)
        }
        let (x, y) = (luminance(a), luminance(b))
        return (max(x, y) + 0.05) / (min(x, y) + 0.05)
    }
}
