// Draws the app icon into an .iconset folder: swift make_icon.swift <out.iconset>
// A hole-punched sheet of faintly grained paper that fills the whole macOS icon shape, a screenplay page
// on it scribbled in gray in the screenplay's own layout (scene heading, character, dialogue), and a
// binder clip at the top right. Few and large shapes, as in Reminders or Stickies, so it reads at 16 pixels.
// windows/scripts/make_icon.py draws the same design.
//
// The icon is deliberately a fully opaque square. The system rounds that off itself; anything
// with transparency in it can end up shrunk onto a gray plate.
import AppKit

let output = URL(fileURLWithPath: CommandLine.arguments[1])
try FileManager.default.createDirectory(at: output, withIntermediateDirectories: true)

/// The design, in the 824-wide area from 100 to 924 that fills the canvas, with the origin at the bottom left.
enum Design {
    static let holeX: CGFloat = 232
    static let holeRadius: CGFloat = 46
    static let holeRows: [CGFloat] = [716, 512, 308]
    /// The edges of the sheets underneath, as seen in each hole.
    static let holeEdges = 5
    static let holeEdgeStep: CGFloat = 3.5
    /// The finished script under the top sheet, seen at the bottom.
    static let stackSheets = 7
    static let stackSheetHeight: CGFloat = 5
    static let inkWidth: CGFloat = 20
    static let ink: CGFloat = 0.62
    /// Scene heading, a character's name and two lines of dialogue, as wavy handwriting:
    /// where each line runs, how tall its waves are, and where they start.
    static let scribbles: [(left: CGFloat, right: CGFloat, y: CGFloat, height: CGFloat, phase: CGFloat)] = [
        (330, 830, 622, 24, 0.4),
        (520, 680, 500, 18, 2.1),
        (430, 790, 418, 18, 4.0),
        (430, 720, 336, 18, 1.3),
    ]

    /// The handwriting: loose humps whose height swells and fades along the line, settling onto it at both ends.
    static func scribble(_ line: (left: CGFloat, right: CGFloat, y: CGFloat, height: CGFloat, phase: CGFloat)) -> [CGPoint] {
        stride(from: line.left, through: line.right, by: 2).map { x in
            let t = x - line.left
            let ease = min(1, t / 30, (line.right - x) / 30)
            let swell = 0.55 + 0.45 * sin(2 * .pi * t / 160 + line.phase)
            let wave = sin(2 * .pi * t / 64 + line.phase + 0.6 * sin(2 * .pi * t / 110))
            return CGPoint(x: x, y: line.y + line.height * ease * swell * wave)
        }
    }
    static let clip = (left: CGFloat(580), right: CGFloat(830), top: CGFloat(924), bottom: CGFloat(786))
}

func drawIcon() {
    NSColor.white.setFill()
    NSRect(x: 0, y: 0, width: 1024, height: 1024).fill()
    let context = NSGraphicsContext.current!.cgContext
    let scale = 1024.0 / 824.0
    context.scaleBy(x: scale, y: scale)
    context.translateBy(x: -100, y: -100)

    // Faint paper on the top sheet: a little lighter at the top, and a fine grain.
    let topSheet = drawStack()
    NSGraphicsContext.saveGraphicsState()
    topSheet.addClip()
    NSGradient(starting: NSColor(white: 1, alpha: 1), ending: NSColor(white: 0.955, alpha: 1))!
        .draw(in: NSRect(x: 100, y: 100, width: 824, height: 824), angle: -90)
    grain().draw(in: NSRect(x: 100, y: 100, width: 824, height: 824))
    NSGraphicsContext.restoreGraphicsState()

    NSColor(white: Design.ink, alpha: 1).setStroke()
    for line in Design.scribbles {
        let points = Design.scribble(line)
        let path = NSBezierPath()
        path.move(to: points[0])
        for point in points.dropFirst() { path.line(to: point) }
        path.lineWidth = Design.inkWidth
        path.lineCapStyle = .round
        path.lineJoinStyle = .round
        path.stroke()
    }

    // The punched holes are dark rather than see-through, so the sheet stays a solid shape for the mask.
    // Looking in from a little above, the far wall of each shows the edges of the sheets underneath.
    for row in Design.holeRows {
        let r = Design.holeRadius
        let lip = NSBezierPath(ovalIn: NSRect(x: Design.holeX - r, y: row - r - 6, width: r * 2, height: r * 2))
        NSColor(white: 0.84, alpha: 1).setFill()
        lip.fill()
        let hole = NSBezierPath(ovalIn: NSRect(x: Design.holeX - r, y: row - r, width: r * 2, height: r * 2))
        NSColor(white: 0.13, alpha: 1).setFill()
        hole.fill()
        NSGraphicsContext.saveGraphicsState()
        hole.addClip()
        // Each sheet further down shows as a band under the one above it, darker the deeper it is.
        for edge in 0...Design.holeEdges {
            let depth = CGFloat(edge) * Design.holeEdgeStep
            let fade = CGFloat(edge) / CGFloat(Design.holeEdges)
            let white = edge == Design.holeEdges ? 0.13 : 0.62 - 0.40 * fade - (edge % 2 == 0 ? 0 : 0.05)
            NSColor(white: white, alpha: 1).setFill()
            NSBezierPath(ovalIn: NSRect(x: Design.holeX - r, y: row - r - depth, width: r * 2, height: r * 2)).fill()
        }
        NSGraphicsContext.restoreGraphicsState()
    }

    drawBinderClip()
}

/// The icon's outline: close to the continuous corners the system masks app icons with.
func iconShape(raisedBy lift: CGFloat = 0) -> NSBezierPath {
    let path = NSBezierPath()
    let center = NSPoint(x: 512, y: 512 + lift), half: CGFloat = 412, power: CGFloat = 5
    for step in 0..<360 {
        let angle = CGFloat(step) * .pi / 180
        let c = cos(angle), s = sin(angle)
        let point = NSPoint(x: center.x + half * copysign(pow(abs(c), 2 / power), c),
                            y: center.y + half * copysign(pow(abs(s), 2 / power), s))
        step == 0 ? path.move(to: point) : path.line(to: point)
    }
    path.close()
    return path
}

/// A thick, finished script under the top sheet: the sheets under it, edge on, along the icon's own rounding.
/// Returns the top sheet's outline, raised above them.
func drawStack() -> NSBezierPath {
    for sheet in 0..<Design.stackSheets {
        // Lighter toward the top of the stack, every other edge a shade darker.
        let white = 0.80 + 0.12 * CGFloat(sheet) / CGFloat(Design.stackSheets) + (sheet % 2 == 0 ? 0 : 0.035)
        NSColor(white: white, alpha: 1).setFill()
        iconShape(raisedBy: CGFloat(sheet) * Design.stackSheetHeight).fill()
    }
    let top = iconShape(raisedBy: CGFloat(Design.stackSheets) * Design.stackSheetHeight)
    // The top sheet's soft shadow on the stack.
    NSGraphicsContext.saveGraphicsState()
    let shadow = NSShadow()
    shadow.shadowColor = NSColor(white: 0, alpha: 0.16)
    shadow.shadowBlurRadius = 6
    shadow.shadowOffset = NSSize(width: 0, height: -2)
    shadow.set()
    NSColor.white.setFill()
    top.fill()
    NSGraphicsContext.restoreGraphicsState()
    return top
}

/// Noise in the gray of paper fibers, the same every time.
func grain() -> NSImage {
    let size = 512
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8, samplesPerPixel: 4,
                               hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    var state: UInt64 = 0x5C21_9A7E
    for y in 0..<size {
        for x in 0..<size {
            state = state &* 6364136223846793005 &+ 1442695040888963407
            rep.setColor(NSColor(deviceRed: 0.35, green: 0.35, blue: 0.35, alpha: Double(state >> 56) / 255 * 0.08), atX: x, y: y)
        }
    }
    let image = NSImage(size: NSSize(width: size, height: size))
    image.addRepresentation(rep)
    return image
}

/// Sits on the top edge of the sheet, on the right, with its wire handle folded down over the page.
func drawBinderClip() {
    let (left, right, top, bottom) = Design.clip
    let middle = (left + right) / 2
    let shadow = NSShadow()
    shadow.shadowColor = NSColor(white: 0, alpha: 0.28)
    shadow.shadowBlurRadius = 14
    shadow.shadowOffset = NSSize(width: 0, height: -6)

    NSGraphicsContext.saveGraphicsState()
    shadow.set()
    let wire = NSBezierPath()
    wire.move(to: NSPoint(x: left + 50, y: bottom + 10))
    wire.line(to: NSPoint(x: middle - 36, y: bottom - 56))
    wire.appendArc(withCenter: NSPoint(x: middle, y: bottom - 56), radius: 36, startAngle: 180, endAngle: 0, clockwise: false)
    wire.line(to: NSPoint(x: right - 50, y: bottom + 10))
    wire.lineWidth = 20
    wire.lineCapStyle = .round
    NSColor(white: 0.5, alpha: 1).setStroke()
    wire.stroke()
    NSGraphicsContext.restoreGraphicsState()

    // Black spring steel, narrower toward the paper.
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

    // Sheen, and the rolled lower lip holding the handle.
    NSColor(white: 1, alpha: 0.13).setFill()
    NSBezierPath(rect: NSRect(x: left + 40, y: bottom + 44, width: 32, height: top - bottom - 54)).fill()
    NSColor(white: 0.28, alpha: 1).setFill()
    NSBezierPath(roundedRect: NSRect(x: left + 4, y: bottom, width: right - left - 8, height: 22), xRadius: 11, yRadius: 11).fill()
}

func render(size: Int) -> Data {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: size, pixelsHigh: size, bitsPerSample: 8,
                               samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB,
                               bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    let context = NSGraphicsContext(bitmapImageRep: rep)!
    NSGraphicsContext.current = context
    context.imageInterpolation = .high
    context.cgContext.scaleBy(x: CGFloat(size) / 1024, y: CGFloat(size) / 1024)
    drawIcon()
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}

for base in [16, 32, 128, 256, 512] {
    try render(size: base).write(to: output.appendingPathComponent("icon_\(base)x\(base).png"))
    try render(size: base * 2).write(to: output.appendingPathComponent("icon_\(base)x\(base)@2x.png"))
}
