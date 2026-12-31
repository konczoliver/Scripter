// Draws the pictures of the disk image: swift make_dmg_art.swift <out folder>
//
// background.png and background@2x.png: the window of the disk image in the Classic style, white paper and Courier.
// Where other installers have an arrow from the app to the Applications folder, a short scene says what to do.
// VolumeIcon.iconset: the system's external drive, its whole front made the app icon's paper: punched holes, the scribbled
// screenplay and the binder clip, as make_icon.swift draws them, set out for the taller sheet.
import AppKit

let output = URL(fileURLWithPath: CommandLine.arguments[1])
let driveIcon = NSImage(contentsOfFile: "/System/Library/Extensions/IOStorageFamily.kext/Contents/Resources/External.icns")!
try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)

/// make_dmg.sh places the icons and sizes the window by these.
enum Window {
    static let width: CGFloat = 720
    static let height: CGFloat = 440
    /// Centers of the app and of the Applications folder, from the top left.
    static let appCenter = CGPoint(x: 140, y: 200)
    static let applicationsCenter = CGPoint(x: 580, y: 200)
}

/// The scene, in screenplay columns of a narrow page: where each element starts and how wide it may run.
enum Scene {
    static let columns = 34
    static let elements: [(text: String, start: Int, width: Int, bold: Bool, right: Bool)] = [
        ("EXT. INSTALLER WINDOW - DAY", 0, 34, true, false),
        ("The Scripter icon slides across the page and lands on the Applications folder.", 0, 34, false, false),
        ("NARRATOR (V.O.)", 11, 23, false, false),
        ("And with a single drag, they installed Scripter in the Applications folder.", 4, 27, false, false),
        ("FADE OUT.", 0, 34, false, true),
    ]
}

func save(_ size: NSSize, scale: CGFloat, to name: String, draw: @escaping (NSRect) -> Void) throws {
    let pixels = NSSize(width: size.width * scale, height: size.height * scale)
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(pixels.width), pixelsHigh: Int(pixels.height),
                               bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                               colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    rep.size = size
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    NSGraphicsContext.current?.imageInterpolation = .high
    draw(NSRect(origin: .zero, size: size))
    NSGraphicsContext.restoreGraphicsState()
    try rep.representation(using: .png, properties: [:])!.write(to: output.appendingPathComponent(name))
}

/// Words onto lines no longer than the width, in characters.
func wrapped(_ text: String, width: Int) -> [String] {
    var lines = [String](), line = ""
    for word in text.split(separator: " ") {
        if !line.isEmpty, line.count + 1 + word.count > width {
            lines.append(line)
            line = ""
        }
        line += (line.isEmpty ? "" : " ") + word
    }
    return lines + [line]
}

func drawBackground(_ rect: NSRect) {
    NSColor.white.setFill()
    rect.fill()
    let size: CGFloat = 12.5
    let regular = NSFont(name: "Courier New", size: size) ?? .monospacedSystemFont(ofSize: size, weight: .regular)
    let bold = NSFont(name: "Courier New Bold", size: size) ?? .monospacedSystemFont(ofSize: size, weight: .bold)
    let column = ("M" as NSString).size(withAttributes: [.font: regular]).width
    let lineHeight = (size * 1.25).rounded()
    let ink = NSColor(red: 0x1C / 255, green: 0x1C / 255, blue: 0x1E / 255, alpha: 1)

    var rows = [(text: String, x: CGFloat, font: NSFont)]()
    let left = (rect.width - CGFloat(Scene.columns) * column) / 2
    for (index, element) in Scene.elements.enumerated() {
        // A blank line between elements, as in Fountain; the character's name has its speech right under it.
        if index > 0, Scene.elements[index - 1].text != "NARRATOR (V.O.)" { rows.append(("", 0, regular)) }
        for line in wrapped(element.text, width: element.width) {
            let start = element.right ? Scene.columns - line.count : element.start
            rows.append((line, left + CGFloat(start) * column, element.bold ? bold : regular))
        }
    }
    // Centered on the row of the two icons.
    var y = rect.height - Window.appCenter.y + CGFloat(rows.count) * lineHeight / 2 - lineHeight
    for row in rows {
        (row.text as NSString).draw(at: NSPoint(x: row.x, y: y), withAttributes: [.font: row.font, .foregroundColor: ink])
        y -= lineHeight
    }
}

for scale in [1, 2] as [CGFloat] {
    try save(NSSize(width: Window.width, height: Window.height), scale: scale,
             to: scale == 1 ? "background.png" : "background@2x.png", draw: drawBackground)
}

/// The paper, in the drive's 1024 grid with the origin at the bottom left. Its front runs from 152 to 872 across and from
/// the silver base at 174 up to 949.
enum Paper {
    static let holeX: CGFloat = 252
    static let holeRadius: CGFloat = 44
    static let holeRows: [CGFloat] = [770, 585, 400]
    static let ink: CGFloat = 0.62
    static let inkWidth: CGFloat = 22
    /// Scene heading, character, two lines of dialogue and a line of action.
    static let scribbles: [(left: CGFloat, right: CGFloat, y: CGFloat, height: CGFloat, phase: CGFloat)] = [
        (350, 790, 690, 24, 0.4),
        (520, 660, 575, 18, 2.1),
        (440, 770, 495, 18, 4.0),
        (440, 700, 415, 18, 1.3),
        (350, 760, 300, 22, 3.1),
    ]
    static let clip = (left: CGFloat(600), right: CGFloat(820), top: CGFloat(985), bottom: CGFloat(862))

    static func scribble(_ line: (left: CGFloat, right: CGFloat, y: CGFloat, height: CGFloat, phase: CGFloat)) -> [CGPoint] {
        stride(from: line.left, through: line.right, by: 2).map { x in
            let t = x - line.left
            let ease = min(1, t / 30, (line.right - x) / 30)
            let swell = 0.55 + 0.45 * sin(2 * .pi * t / 160 + line.phase)
            let wave = sin(2 * .pi * t / 64 + line.phase + 0.6 * sin(2 * .pi * t / 110))
            return CGPoint(x: x, y: line.y + line.height * ease * swell * wave)
        }
    }
}

/// What is printed on the paper, without the paper itself.
func drawPaper() {
    // Plain white: the drive's own light and shade go over it later.
    NSColor.white.setFill()
    NSRect(x: 0, y: 0, width: 1024, height: 1024).fill()

    NSColor(white: Paper.ink, alpha: 1).setStroke()
    for line in Paper.scribbles {
        let points = Paper.scribble(line)
        let path = NSBezierPath()
        path.move(to: points[0])
        for point in points.dropFirst() { path.line(to: point) }
        path.lineWidth = Paper.inkWidth
        path.lineCapStyle = .round
        path.lineJoinStyle = .round
        path.stroke()
    }

    for row in Paper.holeRows {
        let r = Paper.holeRadius
        NSColor(white: 0.84, alpha: 1).setFill()
        NSBezierPath(ovalIn: NSRect(x: Paper.holeX - r, y: row - r - 6, width: r * 2, height: r * 2)).fill()
        let hole = NSBezierPath(ovalIn: NSRect(x: Paper.holeX - r, y: row - r, width: r * 2, height: r * 2))
        NSColor(white: 0.13, alpha: 1).setFill()
        hole.fill()
        NSGraphicsContext.saveGraphicsState()
        hole.addClip()
        for edge in 0...5 {
            let white = edge == 5 ? 0.13 : 0.62 - 0.40 * CGFloat(edge) / 5 - (edge % 2 == 0 ? 0 : 0.05)
            NSColor(white: white, alpha: 1).setFill()
            NSBezierPath(ovalIn: NSRect(x: Paper.holeX - r, y: row - r - CGFloat(edge) * 3.5, width: r * 2, height: r * 2)).fill()
        }
        NSGraphicsContext.restoreGraphicsState()
    }
}

/// On the top edge of the drive, on the right, with its wire handle folded down over the page.
func drawBinderClip() {
    let (left, right, top, bottom) = Paper.clip
    let middle = (left + right) / 2
    let shadow = NSShadow()
    shadow.shadowColor = NSColor(white: 0, alpha: 0.28)
    shadow.shadowBlurRadius = 14
    shadow.shadowOffset = NSSize(width: 0, height: -6)

    NSGraphicsContext.saveGraphicsState()
    shadow.set()
    let wire = NSBezierPath()
    wire.move(to: NSPoint(x: left + 45, y: bottom + 10))
    wire.line(to: NSPoint(x: middle - 32, y: bottom - 50))
    wire.appendArc(withCenter: NSPoint(x: middle, y: bottom - 50), radius: 32, startAngle: 180, endAngle: 0, clockwise: false)
    wire.line(to: NSPoint(x: right - 45, y: bottom + 10))
    wire.lineWidth = 18
    wire.lineCapStyle = .round
    NSColor(white: 0.5, alpha: 1).setStroke()
    wire.stroke()
    NSGraphicsContext.restoreGraphicsState()

    let body = NSBezierPath()
    body.move(to: NSPoint(x: left + 10, y: top))
    body.line(to: NSPoint(x: right - 10, y: top))
    body.line(to: NSPoint(x: right, y: bottom + 16))
    body.curve(to: NSPoint(x: right - 16, y: bottom), controlPoint1: NSPoint(x: right, y: bottom + 6), controlPoint2: NSPoint(x: right - 6, y: bottom))
    body.line(to: NSPoint(x: left + 16, y: bottom))
    body.curve(to: NSPoint(x: left, y: bottom + 16), controlPoint1: NSPoint(x: left + 6, y: bottom), controlPoint2: NSPoint(x: left, y: bottom + 6))
    body.close()
    NSGraphicsContext.saveGraphicsState()
    shadow.set()
    NSColor(white: 0.06, alpha: 1).setFill()
    body.fill()
    NSGraphicsContext.restoreGraphicsState()
    NSColor(white: 1, alpha: 0.13).setFill()
    NSBezierPath(rect: NSRect(x: left + 36, y: bottom + 40, width: 28, height: top - bottom - 50)).fill()
    NSColor(white: 0.28, alpha: 1).setFill()
    NSBezierPath(roundedRect: NSRect(x: left + 4, y: bottom, width: right - left - 8, height: 20), xRadius: 10, yRadius: 10).fill()
}

func bitmap(_ pixels: Int, draw: () -> Void) -> NSBitmapImageRep {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pixels, pixelsHigh: pixels, bitsPerSample: 8, samplesPerPixel: 4,
                               hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    NSGraphicsContext.current?.imageInterpolation = .high
    NSGraphicsContext.current?.cgContext.scaleBy(x: CGFloat(pixels) / 1024, y: CGFloat(pixels) / 1024)
    draw()
    NSGraphicsContext.restoreGraphicsState()
    return rep
}

/// The paper goes wherever the drive is orange, in as far as it is: so it follows the drive's own edges, and the
/// silver base stays in front of it. It takes the drive's light with it, the gleam along both sides and the rounding at
/// the top, as if the sheet were wrapped around the drive. That light is read off the orange along one row and one
/// column clear of the plug drawn in the middle, so the plug does not show through. The clip goes on top of all.
func volumeIcon(pixels: Int) -> NSBitmapImageRep {
    let drive = bitmap(pixels) { driveIcon.draw(in: NSRect(x: 0, y: 0, width: 1024, height: 1024)) }
    let paper = bitmap(pixels, draw: drawPaper)
    let result = bitmap(pixels) {}

    /// The color without the alpha it is premultiplied with, and how orange it is, from 0 to 1.
    func sample(_ x: Int, _ y: Int) -> (r: Double, g: Double, b: Double, alpha: Double, orange: Double) {
        var d = [Int](repeating: 0, count: 4)
        drive.getPixel(&d, atX: x, y: y)
        let alpha = Double(d[3])
        guard alpha > 0 else { return (0, 0, 0, 0, 0) }
        let r = Double(d[0]) / alpha, g = Double(d[1]) / alpha, b = Double(d[2]) / alpha
        let saturation = max(r, g, b) == 0 ? 0 : (max(r, g, b) - min(r, g, b)) / max(r, g, b)
        return (r, g, b, alpha, min(1, max(0, (saturation - 0.25) / 0.35)) * (r > b ? 1 : 0))
    }
    func light(_ x: Int, _ y: Int) -> Double? {
        let s = sample(x, y)
        return s.orange > 0.9 ? 0.3 * s.r + 0.59 * s.g + 0.11 * s.b : nil
    }
    // Rows count from the top here, as in the drive's picture: one under the plug, one column left of it.
    let row = pixels * 760 / 1024, column = pixels * 300 / 1024
    let middle = light(column, row) ?? 1
    var across = (0..<pixels).map { x in light(x, row).map { $0 / middle } }
    // Only the rounding at the top: lower down, the face's soft sheen and the shadow of the base would come through.
    let topEnd = pixels * 140 / 1024
    let belowTop = light(column, topEnd) ?? middle
    var down = (0..<pixels).map { y in y < topEnd ? light(column, y).map { $0 / belowTop } : 1 }
    // Past the orange, the nearest light it has.
    for i in 1..<pixels { across[i] = across[i] ?? across[i - 1]; down[i] = down[i] ?? down[i - 1] }
    for i in (0..<pixels - 1).reversed() { across[i] = across[i] ?? across[i + 1]; down[i] = down[i] ?? down[i + 1] }
    // Evened out a little, so the grain of the orange does not show as stripes, and made a little stronger, since
    // light and shade show less on white than on orange.
    func smoothed(_ values: [Double?]) -> [Double] {
        let reach = max(1, pixels / 128)
        return values.indices.map { i in
            let window = values[max(0, i - reach)...min(values.count - 1, i + reach)].map { $0 ?? 1 }
            return 1 + 1.3 * (window.reduce(0, +) / Double(window.count) - 1)
        }
    }
    let lightAcross = smoothed(across), lightDown = smoothed(down)
    /// How far each point is from the drive's outline, across or down, whichever is nearer: the paper's edge darkens
    /// over the last few points, as the orange does, so the white sheet keeps its outline on a white background.
    var edge = [Double](repeating: .infinity, count: pixels * pixels)
    for y in 0..<pixels {
        var last = -Double.infinity
        for x in 0..<pixels {
            if sample(x, y).alpha < 128 { last = Double(x) }
            edge[y * pixels + x] = Double(x) - last
        }
        last = .infinity
        for x in (0..<pixels).reversed() {
            if sample(x, y).alpha < 128 { last = Double(x) }
            edge[y * pixels + x] = min(edge[y * pixels + x], last - Double(x))
        }
    }
    for x in 0..<pixels {
        var last = -Double.infinity
        for y in 0..<pixels {
            if sample(x, y).alpha < 128 { last = Double(y) }
            edge[y * pixels + x] = min(edge[y * pixels + x], Double(y) - last)
        }
    }
    let rim = Double(pixels) * 14 / 1024
    /// The paper's own tone where the drive is lit as in the middle: below white, so the gleams have room to be lighter.
    let tone = 0.95

    for y in 0..<pixels {
        for x in 0..<pixels {
            let s = sample(x, y)
            guard s.alpha > 0 else { continue }
            var d = [Int](repeating: 0, count: 4), p = [Int](repeating: 0, count: 4)
            drive.getPixel(&d, atX: x, y: y)
            paper.getPixel(&p, atX: x, y: y)
            let shade = tone * lightAcross[x] * lightDown[y] * (1 - 0.14 * max(0, 1 - edge[y * pixels + x] / rim))
            var out = [Int](repeating: 0, count: 4)
            for c in 0..<3 {
                let lit = min(250, Double(p[c]) * shade) * s.alpha / 255
                out[c] = Int((lit * s.orange + Double(d[c]) * (1 - s.orange)).rounded())
            }
            out[3] = d[3]
            result.setPixel(&out, atX: x, y: y)
        }
    }
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: result)
    NSGraphicsContext.current?.cgContext.scaleBy(x: CGFloat(pixels) / 1024, y: CGFloat(pixels) / 1024)
    drawBinderClip()
    NSGraphicsContext.restoreGraphicsState()
    return result
}

let iconset = output.appendingPathComponent("VolumeIcon.iconset")
try FileManager.default.createDirectory(at: iconset, withIntermediateDirectories: true)
for points in [16, 32, 128, 256, 512] {
    for scale in [1, 2] {
        let name = "VolumeIcon.iconset/icon_\(points)x\(points)\(scale == 2 ? "@2x" : "").png"
        try volumeIcon(pixels: points * scale).representation(using: .png, properties: [:])!.write(to: output.appendingPathComponent(name))
    }
}
