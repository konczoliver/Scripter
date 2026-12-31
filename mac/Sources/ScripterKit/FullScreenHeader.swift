import AppKit
import OSLog
import QuartzCore
import SwiftUI

/// In full screen the toolbar lives in a window of its own, whose background the app hides so that the
/// theme's color shows behind the toolbar (see ToolbarLayout). Where the menu bar does not fit beside a
/// camera notch, revealing it slides that window down by some 30 points, over the text, and nothing tells
/// the app. So the toolbar's place is measured, and a band of the theme's color follows it.
@MainActor
final class FullScreenHeader: ObservableObject {
    @Published private(set) var isFullScreen = false
    /// Where the toolbar ends, counted from the top of the window, while the menu bar is hidden.
    @Published private(set) var restingBottom: CGFloat?
    /// How far the toolbar is down, for what has to move with it, such as the sidebar's tabs under its button.
    @Published private(set) var drop: CGFloat = 0
    let band = FullScreenHeaderBand()

    #if DEBUG
    static let all = NSHashTable<FullScreenHeader>.weakObjects()
    #endif

    init() {
        #if DEBUG
        Self.all.add(self)
        #endif
        // The same timing as the band's, through SwiftUI's own animation.
        band.onMove = { [weak self] target, duration, delay in
            guard let self, self.drop != target else { return }
            withAnimation(duration > 0 ? .linear(duration: duration).delay(delay) : nil) { self.drop = target }
        }
    }

    private weak var window: NSWindow?
    private weak var toolbarView: NSView?
    private var timer: Timer?
    private var observers = [NSObjectProtocol]()
    /// The last measurement left out, so the log gets each one once.
    private var ignored: CGFloat?
    #if DEBUG
    /// Every distinct measurement, for the self test.
    var readings = [CGFloat]()
    var bandHeight: CGFloat { band.shownHeight }
    #endif

    func attach(to window: NSWindow) {
        guard self.window !== window else { return }
        self.window = window
        observers.forEach(NotificationCenter.default.removeObserver)
        observers = [
            NotificationCenter.default.addObserver(forName: NSWindow.willEnterFullScreenNotification, object: window, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.setFullScreen(true) }
            },
            NotificationCenter.default.addObserver(forName: NSWindow.didExitFullScreenNotification, object: window, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated { self?.setFullScreen(false) }
            },
        ]
        // A tab joining a window that is in full screen already.
        setFullScreen(window.styleMask.contains(.fullScreen))
    }

    private func setFullScreen(_ value: Bool) {
        guard value != isFullScreen else { return }
        isFullScreen = value
        timer?.invalidate()
        timer = nil
        restingBottom = nil
        toolbarView = nil
        band.reset()
        guard value else { return }
        // The toolbar moves in steps of the main thread's own, with no notice: a display link
        // would be held back by drawing, a timer in the common mode is not.
        let timer = Timer(timeInterval: 1.0 / 120, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.follow() }
        }
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    /// A toolbar resting lower than this is not where a toolbar rests.
    private static let highestRest: CGFloat = 120
    private static let log = Logger(subsystem: "local.scripter.Scripter", category: "fullscreen")

    private func follow() {
        guard let window, window.isVisible else { return }
        if toolbarView?.window == nil { toolbarView = Self.findToolbarView(over: window) }
        guard let view = toolbarView, let toolbarWindow = view.window else { return }
        let bottom = window.frame.maxY - toolbarWindow.convertToScreen(view.convert(view.bounds, to: nil)).minY
        #if DEBUG
        if readings.last.map({ abs($0 - bottom) > 0.5 }) ?? true { readings.append(bottom) }
        #endif
        // A toolbar window caught moving, as when switching Spaces, can be anywhere on the screen.
        // Only what a toolbar with a menu bar above it can be counts, or the band would cover the text.
        guard bottom > 0, bottom <= Self.highestRest + FullScreenHeaderBand.maxDrop,
              restingBottom.map({ bottom <= $0 + FullScreenHeaderBand.maxDrop }) ?? (bottom <= Self.highestRest) else {
            if ignored != bottom { Self.log.notice("toolbar measurement ignored: \(Double(bottom), privacy: .public) window \(String(describing: window.frame), privacy: .public) toolbar window \(String(describing: toolbarWindow.frame), privacy: .public)") }
            ignored = bottom
            return
        }
        // The menu bar only ever pushes the toolbar down, so its resting place is the highest one seen.
        if restingBottom.map({ bottom < $0 - 0.5 }) ?? true {
            restingBottom = bottom
            band.top = bottom
        }
        band.follow(max(bottom - (restingBottom ?? bottom), 0), now: CACurrentMediaTime())
    }

    /// The toolbar of this window: each window in full screen has a toolbar window of its own, on top of it.
    private static func findToolbarView(over window: NSWindow) -> NSView? {
        func find(in view: NSView) -> NSView? {
            if "\(type(of: view))" == "NSToolbarView" { return view }
            for child in view.subviews { if let found = find(in: child) { return found } }
            return nil
        }
        for candidate in NSApp.windows where "\(type(of: candidate))" == "NSToolbarFullScreenWindow" && candidate.isVisible
            && abs(candidate.frame.minX - window.frame.minX) < 2 && abs(candidate.frame.width - window.frame.width) < 2 {
            if let frame = candidate.contentView?.superview, let view = find(in: frame) { return view }
        }
        return nil
    }
}

/// The band itself. Its height is changed by Core Animation alone: set from the main thread on every
/// measurement, it would trail the toolbar and move in steps. It is taller than it ever needs to be,
/// and a translation decides how much of it reaches down into the window.
final class FullScreenHeaderBand: NSView {
    static let maxDrop: CGFloat = 80
    /// How fast AppKit moves the toolbar, and how late a change of ours reaches the screen; both measured.
    private static let toolbarSpeed: CGFloat = 195
    private static let latency: CFTimeInterval = 0.033

    /// A plain layer under the band's own: a subview drawing in draw(_:) may be drawn into the band's
    /// layer instead, where the translation does not reach it, and then it covers the whole band.
    private let fill = CALayer()
    private var drop: CGFloat = 0
    /// Where a slide comes to rest; the first real one corrects it.
    private var revealedDrop: CGFloat = 30
    private var lastRead: CGFloat = 0
    private var lastChange: CFTimeInterval = 0
    private var sliding = false
    var top: CGFloat = 0 { didSet { if top != oldValue { place() } } }
    /// Where the band is headed: the drop, the duration and the delay of the move.
    var onMove: ((CGFloat, CFTimeInterval, CFTimeInterval) -> Void)?
    var color = NSColor.windowBackgroundColor { didSet { updateFill() } }

    override init(frame: NSRect) {
        super.init(frame: frame)
        wantsLayer = true
        layer?.addSublayer(fill)
        updateFill()
    }

    private func updateFill() {
        var resolved = color.cgColor
        effectiveAppearance.performAsCurrentDrawingAppearance { resolved = color.cgColor }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        fill.backgroundColor = resolved
        CATransaction.commit()
    }

    required init?(coder: NSCoder) { fatalError("not used from a nib") }

    override func layout() {
        super.layout()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        fill.frame = bounds
        CATransaction.commit()
        // A layout pass must not cut a running slide short.
        if !sliding { place() }
    }

    override func viewDidChangeEffectiveAppearance() {
        super.viewDidChangeEffectiveAppearance()
        updateFill()
    }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    /// How far the band reaches down from the top of the window right now, as shown on screen.
    var shownHeight: CGFloat {
        let shift = (layer?.presentation()?.value(forKeyPath: "sublayerTransform.translation.y") as? CGFloat) ?? shift(for: drop)
        return bounds.height - shift
    }

    func follow(_ read: CGFloat, now: CFTimeInterval) {
        let moved = read - lastRead
        if abs(moved) > 0.5 {
            lastRead = read
            lastChange = now
            let target = moved > 0 ? revealedDrop : 0
            if !sliding || target != drop { slide(to: target, from: read) }
        } else if sliding, now - lastChange > 0.15 {
            // The toolbar has stopped: where it really is decides, within what the band can show.
            sliding = false
            let settled = min(read, Self.maxDrop)
            if settled > 0 { revealedDrop = settled }
            if abs(settled - drop) > 0.5 {
                drop = settled
                place()
            }
        }
    }

    func reset() {
        lastRead = 0
        sliding = false
        drop = 0
        place()
    }

    private func shift(for drop: CGFloat) -> CGFloat { max(bounds.height - top - drop, 0) }

    private func place() {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        layer?.removeAnimation(forKey: "slide")
        layer?.sublayerTransform = CATransform3DMakeTranslation(0, shift(for: drop), 0)
        CATransaction.commit()
        onMove?(drop, 0, 0)
    }

    private func slide(to target: CGFloat, from read: CGFloat) {
        guard let layer else { return }
        let start = (layer.presentation()?.value(forKeyPath: "sublayerTransform.translation.y") as? CGFloat) ?? shift(for: drop)
        let end = shift(for: target)
        sliding = true
        drop = target
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        layer.sublayerTransform = CATransform3DMakeTranslation(0, end, 0)
        let animation = CABasicAnimation(keyPath: "sublayerTransform.translation.y")
        animation.fromValue = start
        animation.toValue = end
        // It shows up a little late, so it goes a little faster, to arrive with the toolbar.
        animation.duration = max(abs(target - read) / Self.toolbarSpeed - Self.latency, 0.05)
        animation.timingFunction = CAMediaTimingFunction(name: .linear)
        // Started now, its clock would already run before the first frame is drawn, which shows as a jump.
        animation.beginTime = layer.convertTime(CACurrentMediaTime(), from: nil) + Self.latency
        animation.fillMode = .backwards
        layer.add(animation, forKey: "slide")
        CATransaction.commit()
        onMove?(target, animation.duration, Self.latency)
        // Out at once, not at the end of the main thread's turn.
        CATransaction.flush()
    }
}

struct FullScreenHeaderHost: NSViewRepresentable {
    let band: FullScreenHeaderBand
    func makeNSView(context: Context) -> FullScreenHeaderBand { band }
    func updateNSView(_ view: FullScreenHeaderBand, context: Context) {}
}
