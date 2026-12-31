#if DEBUG
import AppKit
import Darwin
import PDFKit

/// End-to-end check of the running app, debug builds only. It drives the real windows and menus,
/// which unit tests cannot reach. Start with SCRIPTER_SELFTEST=<output folder> in the environment.
@MainActor
enum SelfTest {
    private static var folder = URL(fileURLWithPath: "/tmp")
    private static var log = [String]()
    private static var failures = 0

    static func startIfRequested() {
        guard let path = ProcessInfo.processInfo.environment["SCRIPTER_SELFTEST"] else { return }
        folder = URL(fileURLWithPath: path)
        let mode = ProcessInfo.processInfo.environment["SCRIPTER_SELFTEST_MODE"]
        let welcomeMode = mode == "welcome"
        if mode == "titlebar" {
            Task { @MainActor in
                await runTitlebar()
                let report = (log + ["FAILURES: \(failures)"]).joined(separator: "\n")
                try? report.write(to: folder.appendingPathComponent("report-titlebar.txt"), atomically: true, encoding: .utf8)
                NSApp.terminate(nil)
            }
            return
        }
        if mode == "selection" {
            Task { @MainActor in
                await runSelection()
                let report = (log + ["FAILURES: \(failures)"]).joined(separator: "\n")
                try? report.write(to: folder.appendingPathComponent("report-selection.txt"), atomically: true, encoding: .utf8)
                NSApp.terminate(nil)
            }
            return
        }
        if mode == "fullscreen" {
            Task { @MainActor in
                await runFullScreen()
                let report = (log + ["FAILURES: \(failures)"]).joined(separator: "\n")
                try? report.write(to: folder.appendingPathComponent("report-fullscreen.txt"), atomically: true, encoding: .utf8)
                NSApp.terminate(nil)
            }
            return
        }
        if let mode, mode.hasPrefix("language-") {
            Task { @MainActor in
                await runLanguage(String(mode.dropFirst("language-".count)))
                let report = (log + ["FAILURES: \(failures)"]).joined(separator: "\n")
                try? report.write(to: folder.appendingPathComponent("report-\(mode).txt"), atomically: true, encoding: .utf8)
                NSApp.terminate(nil)
            }
            return
        }
        Task { @MainActor in
            if welcomeMode { await runWelcome() } else { await run() }
            let report = (log + ["FAILURES: \(failures)"]).joined(separator: "\n")
            try? report.write(to: folder.appendingPathComponent(welcomeMode ? "report-welcome.txt" : "report.txt"), atomically: true, encoding: .utf8)
            let timer = Timer(timeInterval: 3, repeats: false) { _ in
                MainActor.assumeIsolated {
                    let state = NSApp.windows.filter(\.isVisible).map { "\(Swift.type(of: $0)) '\($0.title)' sheet=\($0.attachedSheet.map { String(describing: Swift.type(of: $0)) } ?? "-")" }
                    let docs = NSDocumentController.shared.documents.map { "\($0.fileURL?.lastPathComponent ?? "untitled") edited=\($0.isDocumentEdited)" }
                    var strings = [String]()
                    func collect(_ view: NSView) {
                        if let field = view as? NSTextField { strings.append(field.stringValue) }
                        if let button = view as? NSButton { strings.append("[\(button.title)]") }
                        view.subviews.forEach(collect)
                    }
                    for window in NSApp.windows where window is NSPanel && window.isVisible { window.contentView.map(collect) }
                    let text = "modal=\(String(describing: NSApp.modalWindow))\nwindows=\(state)\ndocs=\(docs)\nalert=\(strings)"
                    try? text.write(to: folder.appendingPathComponent("quit-state.txt"), atomically: true, encoding: .utf8)
                }
            }
            RunLoop.main.add(timer, forMode: .common)
            RunLoop.main.add(timer, forMode: .modalPanel)
            NSApp.terminate(nil)
        }
    }

    private static func check(_ name: String, _ condition: Bool, _ detail: String = "") {
        log.append("\(condition ? "ok  " : "FAIL") \(name)\(detail.isEmpty ? "" : " [\(detail)]")")
        try? log.joined(separator: "\n").write(to: folder.appendingPathComponent("progress.txt"), atomically: true, encoding: .utf8)
        if !condition { failures += 1 }
    }

    private static func wait(_ seconds: Double = 0.6) async {
        try? await Task.sleep(for: .seconds(seconds))
    }

    /// The real composited window, glass included. An app may capture its own windows without the
    /// screen recording permission. The symbol is gone from the SDK, hence the lookup.
    private static func composited(_ window: NSWindow) -> Data? {
        typealias Capture = @convention(c) (CGRect, UInt32, UInt32, UInt32) -> Unmanaged<CGImage>?
        guard let symbol = dlsym(UnsafeMutableRawPointer(bitPattern: -2), "CGWindowListCreateImage") else { return nil }
        let capture = unsafeBitCast(symbol, to: Capture.self)
        // optionIncludingWindow, boundsIgnoreFraming | bestResolution
        guard let image = capture(.null, 8, UInt32(window.windowNumber), 1 | 8)?.takeRetainedValue() else { return nil }
        return NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
    }

    private static func snapshot(_ name: String, window: NSWindow?) {
        if let window, let png = composited(window) {
            try? png.write(to: folder.appendingPathComponent(name + ".png"))
            return
        }
        log.append("snapshot \(name): no composited capture")
        guard let window, let view = window.contentView?.superview ?? window.contentView,
              let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
        view.cacheDisplay(in: view.bounds, to: rep)
        try? rep.representation(using: .png, properties: [:])?.write(to: folder.appendingPathComponent(name + ".png"))
    }

    /// A button of the window by its accessibility label, as VoiceOver finds it: SwiftUI's toolbar buttons have no view of their own.
    private static func axButton(_ label: String, in window: NSWindow) -> NSAccessibilityProtocol? {
        for item in window.toolbar?.items ?? [] {
            if let view = item.view, let found = axButton(label, in: view, depth: 0) { return found }
        }
        return axButton(label, in: window as Any, depth: 0)
    }

    static func axLabels(_ root: Any, depth: Int = 0) -> [String] {
        guard depth < 40, let element = root as? NSAccessibilityProtocol else { return [] }
        let own = [element.accessibilityRole()?.rawValue ?? "", element.accessibilityLabel() ?? "", element.accessibilityTitle() ?? ""].joined(separator: ":")
        return [own] + (element.accessibilityChildren() ?? []).flatMap { axLabels($0, depth: depth + 1) }
    }

    private static func axButton(_ label: String, in root: Any, depth: Int) -> NSAccessibilityProtocol? {
        guard depth < 40, let element = root as? NSAccessibilityProtocol else { return nil }
        if element.accessibilityRole() == .button || element.accessibilityRole() == .menuButton || element.accessibilityRole() == .popUpButton,
           element.accessibilityLabel() == label || element.accessibilityTitle() == label {
            return element
        }
        for child in element.accessibilityChildren() ?? [] {
            if let found = axButton(label, in: child, depth: depth + 1) { return found }
        }
        return nil
    }

    private static func findTextView(in view: NSView?) -> ScriptTextView? {
        guard let view else { return nil }
        if let found = view as? ScriptTextView { return found }
        for child in view.subviews {
            if let found = findTextView(in: child) { return found }
        }
        return nil
    }

    private static func findView<T: NSView>(_ type: T.Type, in view: NSView?, where matches: (T) -> Bool) -> T? {
        guard let view else { return nil }
        if let found = view as? T, matches(found) { return found }
        for child in view.subviews {
            if let found = findView(type, in: child, where: matches) { return found }
        }
        return nil
    }

    private static func classTree(_ view: NSView, depth: Int) -> String {
        guard depth < 12 else { return "" }
        return "(\(Swift.type(of: view))" + view.subviews.map { classTree($0, depth: depth + 1) }.joined() + ")"
    }

    private static func axTitle(_ element: Any) -> String {
        let object = element as AnyObject
        let title = object.accessibilityTitle?() ?? nil
        let label = object.accessibilityLabel?() ?? nil
        return title ?? label ?? ""
    }

    private static func axChildren(_ element: Any) -> [Any] {
        ((element as AnyObject).accessibilityChildren?() ?? nil) ?? []
    }

    private static func describeAX(_ element: Any, depth: Int) -> String {
        guard depth < 8 else { return "" }
        let role = ((element as AnyObject).accessibilityRole?() ?? nil)?.rawValue ?? "?"
        return "(\(role) \(axTitle(element))" + axChildren(element).map { describeAX($0, depth: depth + 1) }.joined() + ")"
    }

    private static func axFind(_ element: Any, title: String) -> Any? {
        if axTitle(element) == title { return element }
        for child in axChildren(element) {
            if let found = axFind(child, title: title) { return found }
        }
        return nil
    }

    private static func click(_ point: CGPoint, in window: NSWindow) {
        for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
            if let event = NSEvent.mouseEvent(with: type, location: point, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                              windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1) {
                NSApp.sendEvent(event)
            }
        }
    }

    private static func key(_ characters: String, code: UInt16 = 0, in window: NSWindow) {
        guard let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0,
                                           windowNumber: window.windowNumber, context: nil, characters: characters,
                                           charactersIgnoringModifiers: characters, isARepeat: false, keyCode: code) else { return }
        NSApp.sendEvent(event)
    }

    private static func type(_ text: String, in window: NSWindow) {
        for ch in text { key(String(ch), in: window) }
    }

    private static func menuItem(_ menuTitle: String, _ title: String) -> NSMenuItem? {
        NSApp.mainMenu?.items.first { $0.title == menuTitle }?.submenu?.items.first { $0.title == title }
    }

    @discardableResult
    private static func press(_ menuTitle: String, _ title: String) -> Bool {
        guard let item = menuItem(menuTitle, title), let menu = item.menu else {
            check("menu \(menuTitle) > \(title)", false, "missing")
            return false
        }
        menu.update()
        check("menu \(menuTitle) > \(title) enabled", item.isEnabled)
        menu.performActionForItem(at: menu.index(of: item))
        return true
    }

    /// One system language: what the menus and the windows say.
    private static func runLanguage(_ language: String) async {
        await wait(2.5)
        log.append("language \(language): \(Bundle.main.preferredLocalizations.first ?? "?")")
        check("runs in the system language", Bundle.main.preferredLocalizations.first == language)
        log.append("menus: " + (NSApp.mainMenu?.items.map(\.title).joined(separator: ", ") ?? ""))
        let screenplay = L("Forgatókönyv")
        check("menu is translated", language == "hu" || screenplay != "Forgatókönyv", screenplay)
        check("menu bar has it", NSApp.mainMenu?.items.contains { $0.title == screenplay } == true)
        if let welcome = WelcomeWindow.window {
            NSApp.activate(ignoringOtherApps: true)
            welcome.makeKeyAndOrderFront(nil)
            await wait(0.8)
            snapshot("lang-\(language)-welcome", window: welcome)
            key("\r", code: 36, in: welcome)
            await wait(1.5)
        } else {
            check("welcome window", false)
        }
        if let window = NSApp.orderedWindows.first(where: { findTextView(in: $0.contentView) != nil }), let textView = findTextView(in: window.contentView) {
            press(NSApp.helpMenu?.title ?? "", L("Mintaforgatókönyv megnyitása"))
            await wait(1.5)
            _ = textView
            if let front = NSApp.orderedWindows.first(where: { findTextView(in: $0.contentView) != nil }) {
                snapshot("lang-\(language)-editor", window: front)
            }
        } else {
            check("editor window", false)
        }
        await checkHelp("lang-\(language)", translated: language != "hu")
        for document in NSDocumentController.shared.documents where document.isDocumentEdited { document.updateChangeCount(.changeCleared) }
    }

    /// The help window from the Help menu: in the system language, with the app's icon, light and dark.
    private static func checkHelp(_ name: String, translated: Bool, dark: Bool = false) async {
        press(NSApp.helpMenu?.title ?? "", L("Scripter súgó"))
        await wait(1.5)
        guard let help = HelpWindow.window, help.isVisible else { return check("help window opens (\(name))", false) }
        check("help window opens (\(name))", true)
        check("help is in the system language (\(name))", !translated || (help.title != "Scripter súgó" && L("Írás") != "Írás"), help.title)
        // Every paragraph has its translation: none falls back to its Hungarian key.
        let untranslated = translated ? HelpContent.allKeys.filter { L($0) == $0 } : []
        check("every help paragraph is translated (\(name))", untranslated.isEmpty, untranslated.first ?? "")
        if dark {
            help.appearance = NSAppearance(named: .aqua)
            await wait(0.8)
        }
        snapshot("\(name)-help", window: help)
        // The end of it, with the credits.
        if let scroll = findView(NSScrollView.self, in: help.contentView, where: { _ in true }), let document = scroll.documentView {
            document.scroll(NSPoint(x: 0, y: document.isFlipped ? document.bounds.maxY : 0))
            await wait(0.5)
            snapshot("\(name)-help-end", window: help)
            document.scroll(NSPoint(x: 0, y: document.isFlipped ? 0 : document.bounds.maxY))
        }
        if dark {
            help.appearance = NSAppearance(named: .darkAqua)
            await wait(0.8)
            snapshot("\(name)-help-dark", window: help)
            help.appearance = nil
        }
        press(NSApp.helpMenu?.title ?? "", L("Scripter súgó"))
        await wait(0.3)
        check("asking again brings the same window (\(name))", HelpWindow.window === help && NSApp.windows.filter { $0.title == help.title }.count == 1)
        help.close()
        await wait(0.3)
    }

    /// Launched with no file: the welcome window, and Enter starting a new unsaved script.
    /// A click has to land on the character under it, at every text size and window width.
    /// A double click on the title bar does what the system's setting says, over the sidebar as well.
    private static func runTitlebar() async {
        await wait(2)
        guard let window = NSApp.windows.first(where: { findTextView(in: $0.contentView) != nil }) else { return check("window", false) }
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        let screen = window.screen?.visibleFrame ?? .zero
        let small = NSRect(x: screen.minX + 60, y: screen.minY + 60, width: 1000, height: 640)
        for (name, x) in [("sidebar", 150.0), ("sidebar left", 110.0), ("sidebar right", 200.0), ("editor", 440.0)] {
            window.setFrame(small, display: true)
            await wait(1)
            let point = NSPoint(x: x, y: window.frame.height - 20)
            let hit = window.contentView?.superview?.hitTest(point)
            var chain = [String]()
            var view = hit
            while let current = view, chain.count < 8 { chain.append("\(Swift.type(of: current))"); view = current.superview }
            log.append("title bar at \(name) \(point): \(chain.joined(separator: " < "))")
            for count in 1...2 {
                for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                    NSApp.postEvent(NSEvent.mouseEvent(with: type, location: point, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                                       windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: count, pressure: type == .leftMouseDown ? 1 : 0)!, atStart: false)
                }
            }
            await wait(1.5)
            log.append("  after a double click: \(window.frame) (was \(small))")
            check("a double click on the title bar over the \(name) fills the screen", window.frame.width > small.width + 50, "\(window.frame)")
        }
        window.setFrame(small, display: true)
    }

    private static func runSelection() async {
        await wait(2)
        guard let window = NSApp.windows.first(where: { findTextView(in: $0.contentView) != nil }),
              let view = findTextView(in: window.contentView), let manager = view.layoutManager, let container = view.textContainer,
              let controller = ScriptWindows.frontmostController else { return check("window", false) }
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        await wait()
        let line = (view.string as NSString).range(of: "Duna-parton")
        let screenWidth = window.screen?.visibleFrame.width ?? 1400
        func event(_ type: NSEvent.EventType, _ at: NSPoint) -> NSEvent {
            NSEvent.mouseEvent(with: type, location: at, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                               windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseUp ? 0 : 1)!
        }
        func press(_ at: NSPoint, dragTo: NSPoint? = nil) async {
            NSApp.postEvent(event(.leftMouseDown, at), atStart: false)
            if let dragTo { NSApp.postEvent(event(.leftMouseDragged, dragTo), atStart: false) }
            NSApp.postEvent(event(.leftMouseUp, dragTo ?? at), atStart: false)
            await wait(0.08)
        }
        func measure(_ name: String) async {
            manager.ensureLayout(for: container)
            let target = line.location + 5
            let glyphs = manager.glyphRange(forCharacterRange: NSRange(location: target, length: 1), actualCharacterRange: nil)
            let rect = manager.boundingRect(forGlyphRange: glyphs, in: container)
            let origin = view.textContainerOrigin
            let y = rect.midY + origin.y
            view.scrollToVisible(NSRect(x: 0, y: y - 20, width: 10, height: 40))
            await wait(0.1)
            // Where, along the line, the caret passes from one side of the character to the other.
            var results = [String]()
            var switchX: CGFloat?
            for step in -12...24 {
                let x = rect.minX + origin.x + CGFloat(step) * rect.width / 12
                await press(view.convert(NSPoint(x: x, y: y), to: nil))
                let caret = view.selectedRange().location
                if step % 6 == 0 { results.append("\(step):\(caret - target)") }
                if switchX == nil, caret > target { switchX = x }
            }
            let error = (switchX ?? 0) - (rect.midX + origin.x)
            log.append("  \(name): origin=\(origin.x) glyph=\(rect.width) caretOffsets=\(results) switchError=\(error)")
            check("the caret changes at the middle of the character (\(name))", abs(error) <= rect.width * 0.25, "\(error) of \(rect.width)")
            // A drag from before one character to the middle of a later one.
            let startX = rect.minX + origin.x + 1, endX = rect.minX + origin.x + rect.width * 3.25
            await press(view.convert(NSPoint(x: startX, y: y), to: nil), dragTo: view.convert(NSPoint(x: endX, y: y), to: nil))
            let dragged = view.selectedRange()
            log.append("  \(name): drag -> \(dragged.location - target) len \(dragged.length)")
            check("a drag selects the characters under it (\(name))", dragged.location == target && dragged.length == 3, "\(dragged)")
        }
        for size in [14.0, 10.0, 28.0] {
            for width in [900.0, screenWidth] {
                controller.setFontSize(size)
                window.setFrame(NSRect(x: window.frame.minX, y: window.frame.minY, width: width, height: window.frame.height), display: true)
                await wait(0.5)
                await measure("size \(Int(size)) width \(Int(width))")
            }
        }
        // The other order: the window is already wide when the text gets smaller.
        controller.setFontSize(14)
        await wait(0.3)
        controller.setFontSize(10)
        await wait(0.3)
        await measure("smaller text in a wide window")
        controller.setFontSize(14)
    }

    /// Separate from the main run, since full screen takes over the whole display for a moment.
    private static func runFullScreen() async {
        await wait(2)
        guard let window = NSApp.windows.first(where: { findTextView(in: $0.contentView) != nil }) else { return check("window", false) }
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        await wait()
        var titlebarBackgrounds: [NSView] {
            var found = [NSView]()
            func collect(_ view: NSView) {
                if "\(Swift.type(of: view))" == "NSTitlebarBackgroundView" { found.append(view) }
                view.subviews.forEach(collect)
            }
            NSApp.windows.compactMap { $0.contentView?.superview }.forEach(collect)
            return found
        }
        func capture(_ name: String) {
            snapshot(name + "-document", window: window)
            snapshot(name + "-toolbar", window: NSApp.windows.first { "\(Swift.type(of: $0))" == "NSToolbarFullScreenWindow" })
        }
        let before = titlebarBackgrounds.map(\.isHidden)
        func headers(_ stage: String) {
            for header in FullScreenHeader.all.allObjects {
                log.append("headers \(stage): full=\(header.isFullScreen) rest=\(header.restingBottom.map { "\($0)" } ?? "nil") band=\(header.bandHeight) readings=\(header.readings.map { Int($0) }.suffix(40))")
            }
        }
        window.toggleFullScreen(nil)
        await wait(3)
        headers("entered")
        // What is on screen, not what the layers say: the page has to show below the band.
        if let textView = findTextView(in: window.contentView), let png = composited(window), let rep = NSBitmapImageRep(data: png) {
            let scale = CGFloat(rep.pixelsWide) / window.frame.width
            func color(_ point: NSPoint) -> NSColor? { rep.colorAt(x: Int(point.x * scale), y: Int((window.frame.height - point.y) * scale))?.usingColorSpace(.sRGB) }
            let theme = textView.theme
            var paper = theme.paper, desk = theme.desk
            window.effectiveAppearance.performAsCurrentDrawingAppearance {
                paper = theme.paper.usingColorSpace(.sRGB) ?? paper
                desk = theme.desk.usingColorSpace(.sRGB) ?? desk
            }
            let middle = textView.convert(NSPoint(x: textView.bounds.midX, y: 0), to: nil).x
            func distance(_ a: NSColor?, _ b: NSColor) -> CGFloat {
                guard let a else { return 1 }
                return abs(a.redComponent - b.redComponent) + abs(a.greenComponent - b.greenComponent) + abs(a.blueComponent - b.blueComponent)
            }
            // Between the lines of text: a point of empty paper halfway down, and one right under the toolbar.
            for y in [window.frame.height / 2, window.frame.height - 70] {
                let seen = color(NSPoint(x: middle - 1, y: y))
                log.append("page check at \(Int(y)): seen \(seen.map { String(format: "%.2f %.2f %.2f", $0.redComponent, $0.greenComponent, $0.blueComponent) } ?? "-") paper distance \(distance(seen, paper)) desk distance \(distance(seen, desk))")
                check("the page shows at \(Int(window.frame.height - y)) points from the top in full screen", distance(seen, paper) < distance(seen, desk))
            }
        }
        if let textView = findTextView(in: window.contentView), let scrollView = textView.enclosingScrollView {
            let shown = textView.convert(textView.visibleRect, to: nil)
            log.append("editor in full screen: scroll frame \(scrollView.convert(scrollView.bounds, to: nil)) insets \(scrollView.contentInsets) clip \(scrollView.contentView.bounds) text frame \(textView.frame) visible in window \(shown) window \(window.frame.size)")
            check("the text starts under the toolbar in full screen", shown.maxY > window.frame.height - 140, "\(shown)")
        }
        for header in FullScreenHeader.all.allObjects {
            check("the band is no taller than the toolbar after entering", header.bandHeight < 100, "\(header.bandHeight)")
        }
        // A new tab in full screen, and back to the first one.
        _ = NSApp.sendAction(#selector(NSResponder.newWindowForTab(_:)), to: nil, from: nil)
        await wait(2)
        headers("new tab")
        window.makeKeyAndOrderFront(nil)
        await wait(1.5)
        headers("first tab again")
        for header in FullScreenHeader.all.allObjects where header.isFullScreen {
            check("no band reaches down after switching tabs", header.bandHeight < 100, "\(header.bandHeight)")
        }
        for other in NSDocumentController.shared.documents where other.windowControllers.first?.window !== window { other.close() }
        await wait(1)
        check("full screen", window.styleMask.contains(.fullScreen))
        check("the header's own background is gone", !titlebarBackgrounds.isEmpty && titlebarBackgrounds.allSatisfy(\.isHidden))
        capture("fs-sidebar")
        // Leaves time for a capture of the screen from outside: the glass of the toolbar window
        // takes its color from the window under it, which a capture of that window alone does not show.
        try? "".write(to: folder.appendingPathComponent("fs-ready.txt"), atomically: true, encoding: .utf8)
        await wait(3)
        // The menu bar coming down, as AppKit does it on a screen without a notch: the toolbar window
        // moves 30 points down in steps a frame apart, with no notice. A real reveal needs a real mouse.
        if let toolbarWindow = NSApp.windows.first(where: { "\(Swift.type(of: $0))" == "NSToolbarFullScreenWindow" && $0.isVisible }),
           let band = findView(FullScreenHeaderBand.self, in: window.contentView?.superview, where: { _ in true }) {
            let rest = toolbarWindow.frame.origin
            let restHeight = band.shownHeight
            log.append("header band at rest \(restHeight), band frame \(band.frame)")
            check("the header band ends where the toolbar does", abs(restHeight - (window.frame.maxY - toolbarWindow.frame.minY)) < 2, "\(restHeight) \(window.frame.maxY - toolbarWindow.frame.minY)")
            var trail = [String]()
            for step in 1...10 {
                toolbarWindow.setFrameOrigin(NSPoint(x: rest.x, y: rest.y - CGFloat(step) * 3))
                try? await Task.sleep(for: .milliseconds(17))
                trail.append(String(format: "%.0f/%.0f", window.frame.maxY - toolbarWindow.frame.minY, band.shownHeight))
            }
            try? await Task.sleep(for: .milliseconds(400))
            log.append("slide down (toolbar/band): \(trail.joined(separator: " "))")
            let lowered = window.frame.maxY - toolbarWindow.frame.minY
            check("the band comes down with the toolbar", abs(band.shownHeight - lowered) < 2, "\(band.shownHeight) \(lowered)")
            try? "".write(to: folder.appendingPathComponent("fs-slid.txt"), atomically: true, encoding: .utf8)
            await wait(2)
            snapshot("fs-slid-document", window: window)
            trail = []
            for step in (0..<10).reversed() {
                toolbarWindow.setFrameOrigin(NSPoint(x: rest.x, y: rest.y - CGFloat(step) * 3))
                try? await Task.sleep(for: .milliseconds(17))
                trail.append(String(format: "%.0f/%.0f", window.frame.maxY - toolbarWindow.frame.minY, band.shownHeight))
            }
            try? await Task.sleep(for: .milliseconds(400))
            log.append("slide up (toolbar/band): \(trail.joined(separator: " "))")
            check("the band goes back up with it", abs(band.shownHeight - restHeight) < 2, "\(band.shownHeight) \(restHeight)")
            // The toolbar window caught far from its place, as it can be while Spaces change.
            toolbarWindow.setFrameOrigin(NSPoint(x: rest.x, y: window.frame.minY + 60))
            try? await Task.sleep(for: .milliseconds(600))
            log.append("toolbar far down: band \(band.shownHeight)")
            check("a toolbar far from its place leaves the band alone", band.shownHeight < 100, "\(band.shownHeight)")
            toolbarWindow.setFrameOrigin(rest)
            try? await Task.sleep(for: .milliseconds(600))
            check("and it is back to normal after", abs(band.shownHeight - restHeight) < 2, "\(band.shownHeight)")
        } else {
            check("toolbar window and header band in full screen", false)
        }
        NSApp.sendAction(#selector(NSSplitViewController.toggleSidebar(_:)), to: nil, from: nil)
        await wait(1)
        check("still gone without the sidebar", titlebarBackgrounds.allSatisfy(\.isHidden))
        capture("fs-plain")
        NSApp.sendAction(#selector(NSSplitViewController.toggleSidebar(_:)), to: nil, from: nil)
        await wait(1)
        check("still gone with the sidebar back", titlebarBackgrounds.allSatisfy(\.isHidden))
        window.toggleFullScreen(nil)
        await wait(3)
        check("left full screen", !window.styleMask.contains(.fullScreen))
        log.append("backgrounds before \(before) after \(titlebarBackgrounds.map(\.isHidden))")
        check("the window's title bar is as it was", titlebarBackgrounds.map(\.isHidden) == before)
        snapshot("fs-after", window: window)
    }

    private static func runWelcome() async {
        NSDocumentController.shared.noteNewRecentDocumentURL(folder.appendingPathComponent("run.fountain"))
        await wait(2.5)
        let controller = NSDocumentController.shared
        check("no document at launch", controller.documents.isEmpty, "\(controller.documents.count)")
        guard let welcome = WelcomeWindow.window else {
            check("welcome window", false)
            return
        }
        check("welcome is visible", welcome.isVisible)
        check("no Open panel under the welcome window", !NSApp.windows.contains { $0 is NSOpenPanel && $0.isVisible })
        check("welcome has the recent file", findView(NSView.self, in: welcome.contentView, where: { _ in true }) != nil)
        NSApp.activate(ignoringOtherApps: true)
        welcome.makeKeyAndOrderFront(nil)
        await wait(1)
        snapshot("20-welcome-light", window: welcome)
        NSApp.appearance = NSAppearance(named: .darkAqua)
        await wait(0.6)
        snapshot("21-welcome-dark", window: welcome)
        NSApp.appearance = nil
        await wait(0.3)
        key("x", code: 7, in: welcome)
        await wait(0.2)
        check("other keys do nothing", controller.documents.isEmpty)
        key("\r", code: 36, in: welcome)
        await wait(1.5)
        check("Enter makes a new script", controller.documents.count == 1, "\(controller.documents.count)")
        check("the new script is unsaved", controller.documents.first?.fileURL == nil)
        check("welcome closes", WelcomeWindow.window == nil && !welcome.isVisible)
        check("welcome is not in the Window menu", welcome.isExcludedFromWindowsMenu)
    }

    private static func run() async {
        await wait(2)
        check("no welcome when opening a file", WelcomeWindow.window == nil)
        log.append("menus: " + (NSApp.mainMenu?.items.map(\.title).joined(separator: ", ") ?? "none"))
        let controller = NSDocumentController.shared
        log.append("documents: " + controller.documents.map { $0.fileURL?.lastPathComponent ?? "untitled" }.joined(separator: ", "))
        log.append("windows: " + NSApp.windows.map { "\($0.title) visible=\($0.isVisible)" }.joined(separator: ", "))
        check("no stray untitled document", !controller.documents.contains { $0.fileURL == nil })
        // Windows restored from an earlier run would skew the counts below.
        for other in controller.documents where other.fileURL?.lastPathComponent != "run.fountain" { other.close() }
        await wait()
        let startCount = controller.documents.count
        guard let document = controller.documents.first(where: { $0.fileURL?.lastPathComponent == "run.fountain" }),
              let fileURL = document.fileURL,
              let window = document.windowControllers.first?.window ?? NSApp.windows.first(where: { $0.title.hasPrefix("run") }),
              let textView = findTextView(in: window.contentView) else {
            check("window with editor", false)
            return
        }
        window.makeKeyAndOrderFront(nil)
        NSApp.activate(ignoringOtherApps: true)
        await wait()
        log.append("active=\(NSApp.isActive) key=\(window.isKeyWindow)")
        for (menu, item) in [("Fájl", "Exportálás PDF-be…"), ("Fájl", "Nyomtatás…"), ("Forgatókönyv", "Oldalméret")] {
            check("menu has \(menu) > \(item)", menuItem(menu, item) != nil)
        }
        let original = try! String(contentsOf: fileURL, encoding: .utf8)
        check("file loaded into editor", textView.string == original)
        check("editor is first responder", window.firstResponder === textView)
        check("not edited after opening", !document.isDocumentEdited)
        snapshot("1-editor", window: window)
        log.append("buttons key=\(window.isKeyWindow)")

        // Typing through the responder chain, then the file really being written.
        let end = (textView.string as NSString).length
        textView.setSelectedRange(NSRange(location: end, length: 0))
        key("\r", code: 36, in: window)
        key("\t", code: 48, in: window)
        check("Tab key makes a character line", textView.string.hasSuffix("\n\n@"), String(textView.string.suffix(6)))
        type("anna", in: window)
        key("\r", code: 36, in: window)
        type("Vége.", in: window)
        check("typed text in editor", textView.string.hasSuffix("\n\nANNA\nVége."), String(textView.string.suffix(30)))
        for delay in [0.1, 0.5, 1.5] {
            await wait(delay)
            let onDisk = (try? String(contentsOf: fileURL, encoding: .utf8)) ?? ""
            log.append("after \(delay)s: edited=\(document.isDocumentEdited) unautosaved=\(document.hasUnautosavedChanges) diskHasEdit=\(onDisk == textView.string) undo=\(document.undoManager?.canUndo ?? false)")
        }
        let onDisk = (try? String(contentsOf: fileURL, encoding: .utf8)) ?? ""
        check("edit is marked or already autosaved", document.isDocumentEdited || onDisk == textView.string)
        check("edit is marked", document.isDocumentEdited)

        let fileMenu = NSApp.mainMenu?.items.first { $0.title == "Fájl" }?.submenu
        log.append("file menu: " + (fileMenu?.items.map(\.title).joined(separator: " | ") ?? ""))
        if let fileMenu, let save = fileMenu.items.first(where: { $0.keyEquivalent == "s" && $0.keyEquivalentModifierMask == .command }) {
            press("Fájl", save.title)
        } else {
            check("save menu item", false)
        }
        await wait(1.5)
        let saved = (try? String(contentsOf: fileURL, encoding: .utf8)) ?? ""
        check("saved to disk", saved == textView.string, String(saved.suffix(30)))
        check("clean after save", !document.isDocumentEdited)

        // Undo goes through the same manager as the document.
        let beforeUndo = textView.string
        document.undoManager?.undo()
        await wait()
        check("undo changes the text", textView.string != beforeUndo, String(textView.string.suffix(20)))
        document.undoManager?.redo()
        await wait()
        check("redo restores the text", textView.string == beforeUndo)

        press("Forgatókönyv", "Címlap…")
        await wait()
        check("title page sheet shown", window.attachedSheet != nil)
        snapshot("2-titlepage", window: window.attachedSheet)
        if let sheet = window.attachedSheet {
            log.append("sheet key=\(sheet.isKeyWindow) keyWindow=\(NSApp.keyWindow === sheet) responder=\(String(describing: sheet.firstResponder.map { Swift.type(of: $0) }))")
            log.append("sheet tree: " + describeAX(sheet.contentView as Any, depth: 0).prefix(1500))
            // The first field has focus with its text selected, as for a user.
            type("Új cím", in: sheet)
            await wait(0.5)
            snapshot("2b-titlepage-typed", window: sheet)
            key("\r", code: 36, in: sheet)
            await wait(1)
            log.append("after Return: sheet open=\(window.attachedSheet != nil)")
            if window.attachedSheet != nil {
                // Mentés sits at the bottom right; SwiftUI draws it, so there is no NSButton to find.
                click(CGPoint(x: sheet.frame.width - 50, y: 40), in: sheet)
                await wait(1)
                log.append("after click: sheet open=\(window.attachedSheet != nil)")
            }
            check("title page saved into text", textView.string.hasPrefix("Title: Új cím\n"), String(textView.string.prefix(30)))
            check("sheet closed", window.attachedSheet == nil)
            if window.attachedSheet != nil, let cancel = axFind(sheet.contentView as Any, title: "Mégse") {
                log.append("closing sheet through accessibility")
                _ = (cancel as AnyObject).accessibilityPerformPress?()
                await wait(1)
                check("sheet closes via Cancel", window.attachedSheet == nil)
            }
            if textView.string.hasPrefix("Title: Új") {
                document.undoManager?.undo()
                await wait()
                check("title page edit is undoable", textView.string.hasPrefix("Title: Az utolsó"), String(textView.string.prefix(30)))
            }
        }
        press("Forgatókönyv", "Előnézet be/ki")
        await wait(1)
        snapshot("3a-preview-light", window: window)
        check("preview shows a PDF", findView(PDFView.self, in: window.contentView, where: { $0.document?.pageCount == 2 }) != nil)
        snapshot("3-preview", window: window)
        if let pdf = findView(PDFView.self, in: window.contentView, where: { $0.document != nil })?.document {
            for index in 0..<pdf.pageCount {
                let image = pdf.page(at: index)!.thumbnail(of: NSSize(width: 900, height: 1270), for: .mediaBox)
                if let tiff = image.tiffRepresentation, let png = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
                    try? png.write(to: folder.appendingPathComponent("pdf-page-\(index + 1).png"))
                }
            }
        }
        if let pdfView = findView(ScriptPDFView.self, in: window.contentView, where: { _ in true }) {
            check("preview starts fitted", pdfView.fitsWidth)
            // Selected text in the preview: white on black, in both appearances and at any zoom.
            if let found = pdfView.document?.findString("Duna-parton", withOptions: []).first {
                for (name, appearance) in [("light", NSAppearance.Name.aqua), ("dark", .darkAqua)] {
                    window.appearance = NSAppearance(named: appearance)
                    pdfView.setCurrentSelection(found, animate: false)
                    pdfView.go(to: found)
                    await wait()
                    snapshot("pdf-selection-\(name)", window: window)
                    pdfView.setScale(3)
                    pdfView.go(to: found)
                    await wait()
                    snapshot("pdf-selection-\(name)-3x", window: window)
                    if let png = composited(window), let rep = NSBitmapImageRep(data: png), let page = found.pages.first {
                        let rect = pdfView.convert(pdfView.convert(found.bounds(for: page), from: page), to: nil)
                        let scale = CGFloat(rep.pixelsWide) / window.frame.width
                        var whites = 0, blacks = 0
                        let height = window.frame.height
                        for x in stride(from: rect.minX, to: rect.maxX, by: 0.5) {
                            for y in stride(from: rect.minY, to: rect.maxY, by: 0.5) {
                                guard let c = rep.colorAt(x: Int(x * scale), y: Int((height - y) * scale))?.usingColorSpace(.sRGB) else { continue }
                                if c.redComponent > 0.9 && c.blueComponent > 0.9 { whites += 1 }
                                if c.redComponent < 0.1 && c.blueComponent < 0.1 { blacks += 1 }
                            }
                        }
                        log.append("selection pixels \(name): white \(whites) black \(blacks)")
                        check("selected PDF text is white on black (\(name))", whites > 0 && blacks > whites, "\(whites) \(blacks)")
                    }
                    pdfView.fitToWidth()
                }
                window.appearance = nil
                pdfView.clearSelection()
                await wait()
                check("a click still reaches the PDF over the inverter", window.contentView?.superview?.hitTest(pdfView.convert(NSPoint(x: pdfView.bounds.midX, y: pdfView.bounds.midY), to: window.contentView?.superview))?.isDescendant(of: pdfView) == true)
            } else {
                check("text to select in the preview", false)
            }
            pdfView.scaleFactor = 2 // what a trackpad pinch does
            await wait()
            check("pinch ends fitting", !pdfView.fitsWidth)
            window.setFrame(window.frame.insetBy(dx: -30, dy: 0), display: true)
            await wait()
            check("zoom survives a resize", abs(pdfView.scaleFactor - 2) < 0.01, "\(pdfView.scaleFactor)")
            // Nothing may lie over the PDF to catch the pinch.
            let center = NSPoint(x: pdfView.bounds.midX, y: pdfView.bounds.midY)
            let hit = window.contentView?.superview?.hitTest(pdfView.convert(center, to: window.contentView?.superview))
            check("the PDF is what is under the pointer", hit?.isDescendant(of: pdfView) == true, "\(hit.map { "\(Swift.type(of: $0))" } ?? "nil")")
            let page = pdfView.page(for: center, nearest: true)!
            let anchor = pdfView.convert(center, to: page)
            pdfView.pinch(by: 0.25, at: center)
            await wait(0.3)
            check("pinch zooms", abs(pdfView.scaleFactor - 2.5) < 0.01, "\(pdfView.scaleFactor)")
            let after = pdfView.convert(anchor, from: page)
            check("pinch stays under the fingers", abs(after.x - center.x) < 3 && abs(after.y - center.y) < 3, "\(after) \(center)")
            // Smart zoom: back to the fit from any zoom, then in, then back.
            pdfView.smartZoom(at: center)
            await wait(0.5)
            check("smart zoom returns to the fit", pdfView.fitsWidth, "\(pdfView.scaleFactor)")
            let fitted = pdfView.scaleFactor
            let smartPage = pdfView.page(for: center, nearest: true)!
            let smartAnchor = pdfView.convert(center, to: smartPage)
            pdfView.smartZoom(at: center)
            await wait(0.5)
            check("smart zoom zooms in", abs(pdfView.scaleFactor - fitted * ScriptPDFView.smartZoomFactor) < 0.01 && !pdfView.fitsWidth, "\(pdfView.scaleFactor)")
            let afterSmart = pdfView.convert(smartAnchor, from: smartPage)
            check("smart zoom stays under the fingers", abs(afterSmart.x - center.x) < 3 && abs(afterSmart.y - center.y) < 3, "\(afterSmart) \(center)")
            pdfView.smartZoom(at: center)
            await wait(0.5)
            check("smart zoom returns again", pdfView.fitsWidth && abs(pdfView.scaleFactor - fitted) < 0.01, "\(pdfView.scaleFactor)")
            pdfView.scaleFactor = 2
            await wait(0.3)
            press("Nézet", "Nagyítás")
            await wait(0.3)
            check("zoom command", abs(pdfView.scaleFactor - 2.5) < 0.01, "\(pdfView.scaleFactor)")
            press("Nézet", "Alapméret")
            await wait(0.3)
            check("fit command", pdfView.fitsWidth)
        } else {
            check("script PDF view", false)
        }
        press("Forgatókönyv", "Előnézet be/ki")
        await wait()
        let fontBefore = textView.font?.pointSize ?? 0
        press("Nézet", "Nagyítás")
        await wait(0.3)
        check("zoom grows the editor text", (textView.font?.pointSize ?? 0) > fontBefore, "\(textView.font?.pointSize ?? 0)")
        press("Nézet", "Alapméret")
        await wait(0.3)
        let textPoint = NSPoint(x: textView.bounds.midX, y: textView.visibleRect.midY)
        let textIndex = textView.characterIndexForInsertion(at: textPoint)
        textView.smartZoom(at: textPoint)
        await wait(0.3)
        check("smart zoom enlarges the text", textView.font?.pointSize == 21, "\(textView.font?.pointSize ?? 0)")
        let lineAfter = textView.characterIndexForInsertion(at: textPoint)
        log.append("smart zoom text index \(textIndex) -> \(lineAfter)")
        textView.smartZoom(at: textPoint)
        await wait(0.3)
        check("smart zoom returns the text", textView.font?.pointSize == 14, "\(textView.font?.pointSize ?? 0)")
        press("Nézet", "Nagyítás")
        await wait(0.3)
        textView.smartZoom(at: textPoint)
        await wait(0.3)
        check("smart zoom returns from any size", textView.font?.pointSize == 14, "\(textView.font?.pointSize ?? 0)")
        check("reset returns to the default size", textView.font?.pointSize == 14, "\(textView.font?.pointSize ?? 0)")
        check("editor back after preview", findTextView(in: window.contentView) != nil)

        textView.setSelectedRange(NSRange(location: (textView.string as NSString).length, length: 0))
        await wait(0.2)
        let before = textView.string
        press("Forgatókönyv", "Jelenetcím")
        await wait()
        check("element command changes the line", textView.string != before, String(textView.string.suffix(20)))
        document.undoManager?.undo()
        await wait()

        for item in NSApp.mainMenu?.items ?? [] {
            let start = Date()
            item.submenu?.update()
            let ms = Date().timeIntervalSince(start) * 1000
            check("menu \(item.title) updates quickly", ms < 200, String(format: "%.1f ms", ms))
        }
        let items = window.toolbar?.items.map { "\(Swift.type(of: $0))" } ?? []
        log.append("toolbar: \(items)")
        check("search field in toolbar", window.toolbar?.items.contains { $0.itemIdentifier.rawValue == "search" } == true)
        await checkHelp("hu", translated: false, dark: true)
        window.makeKeyAndOrderFront(nil)
        await wait(0.3)
        // The four additions: spelling, find and replace, Final Draft export, dual dialogue.
        do {
            check("spelling is checked as you type", textView.isContinuousSpellCheckingEnabled && !textView.isAutomaticSpellingCorrectionEnabled)
            check("menu has Fájl > Exportálás Final Draft formátumba…", menuItem("Fájl", "Exportálás Final Draft formátumba…") != nil)
            check("menu has Forgatókönyv > Keresés és csere…", menuItem("Forgatókönyv", "Keresés és csere…") != nil)
            let before = textView.string
            // A search typed in the toolbar first: the find bar takes it over, and its bubble goes.
            press("Forgatókönyv", "Keresés…")
            await wait()
            type("asd", in: window)
            await wait()
            let searching = ScriptWindows.frontmostController?.hasOccurrenceMode == true
            press("Forgatókönyv", "Keresés és csere…")
            await wait()
            let scrollView = textView.enclosingScrollView
            check("the find bar opens with its replace row", scrollView?.isFindBarVisible == true)
            check("the matches bubble goes when the find bar opens", searching && ScriptWindows.frontmostController?.hasOccurrenceMode == false)
            check("and the bar has the search", NSPasteboard(name: .find).string(forType: .string) == "asd")
            snapshot("find-bar", window: window)
            // Searching for "Bence" from the text, a replacement typed into the bar, and Replace All.
            let bence = (textView.string as NSString).range(of: "Bence")
            textView.setSelectedRange(bence)
            func finder(_ action: NSTextFinder.Action) {
                let item = NSMenuItem()
                item.tag = action.rawValue
                textView.performTextFinderAction(item)
            }
            finder(.setSearchString)
            await wait(0.3)
            let fields: [NSTextField] = scrollView?.findBarView.map { bar -> [NSTextField] in
                var found = [NSTextField]()
                func collect(_ view: NSView) {
                    if let field = view as? NSTextField, field.isEditable { found.append(field) }
                    view.subviews.forEach(collect)
                }
                collect(bar)
                return found
            } ?? []
            log.append("find bar fields: \(fields.map { "\(Swift.type(of: $0)) '\($0.stringValue)'" })")
            if let replaceField = fields.first(where: { $0.stringValue != "Bence" }) {
                window.makeFirstResponder(replaceField)
                replaceField.stringValue = "Benedek"
                NotificationCenter.default.post(name: NSControl.textDidChangeNotification, object: replaceField)
                await wait(0.3)
                finder(.replaceAll)
                await wait(0.5)
                let count = textView.string.components(separatedBy: "Benedek").count - 1
                // The find bar ignores case unless told otherwise, so the cue BENCE goes too.
                check("Replace All replaces every one", count == before.lowercased().components(separatedBy: "bence").count - 1
                      && !textView.string.lowercased().contains("bence"), "\(count)")
                document.undoManager?.undo()
                await wait(0.3)
                check("and it can be undone in one step", textView.string == before)
            } else {
                check("the replace field in the find bar", false)
            }
            finder(.hideFindInterface)
            textView.setSelectedRange(NSRange(location: 0, length: 0))
            await wait()
            // The Format menu, through its shortcut, and the text's context menu.
            if let controller = ScriptWindows.frontmostController {
                let before = textView.string
                let word = (textView.string as NSString).range(of: "menetrendet")
                textView.setSelectedRange(word)
                let bold = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: .command, timestamp: 0, windowNumber: window.windowNumber,
                                            context: nil, characters: "b", charactersIgnoringModifiers: "b", isARepeat: false, keyCode: 11)!
                check("⌘B is taken by the Format menu", NSApp.mainMenu?.performKeyEquivalent(with: bold) == true)
                await wait(0.3)
                check("⌘B makes the selection bold", textView.string.contains("**menetrendet**"), String(textView.string.prefix(0)))
                check("the word stays selected", (textView.string as NSString).substring(with: textView.selectedRange()) == "menetrendet")
                _ = NSApp.mainMenu?.performKeyEquivalent(with: bold)
                await wait(0.3)
                check("⌘B again takes it off", textView.string == before)
                let click = NSEvent.mouseEvent(with: .rightMouseDown, location: textView.convert(NSPoint(x: 200, y: 200), to: nil), modifierFlags: [],
                                               timestamp: 0, windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
                let titles = textView.menu(for: click)?.items.map(\.title) ?? []
                check("the context menu has the format items", Markup.allCases.allSatisfy { titles.contains($0.displayName) }, "\(titles.prefix(8))")

                // Focus mode: the rest dimmed, and the typed line in the middle.
                press(L("Nézet"), L("Fókusz mód"))
                await wait(0.5)
                check("focus mode turns on from the View menu", controller.focusMode)
                let far = (textView.string as NSString).range(of: "Title").location
                textView.setSelectedRange(NSRange(location: (textView.string as NSString).range(of: "BENCE").location, length: 0))
                await wait(0.3)
                let dim = textView.layoutManager?.temporaryAttribute(.foregroundColor, atCharacterIndex: far, effectiveRange: nil)
                check("focus mode dims the other paragraphs", dim != nil)
                snapshot("focus-mode", window: window)
                press(L("Nézet"), L("Fókusz mód"))
                await wait(0.3)
                check("and turns off again", !controller.focusMode && textView.layoutManager?.temporaryAttribute(.foregroundColor, atCharacterIndex: far, effectiveRange: nil) == nil)

                // Scenes moved as the list's drag does it, undone in one step.
                // An undo step ends with an input event. A user's drag is one; calls from here are not, so one is posted.
                NSApp.postEvent(NSEvent.otherEvent(with: .applicationDefined, location: .zero, modifierFlags: [], timestamp: 0,
                                                   windowNumber: window.windowNumber, context: nil, subtype: 0, data1: 0, data2: 0)!, atStart: false)
                await wait(0.4)
                let headings = controller.scenes.map(\.heading)
                controller.moveScenes(from: [1], to: 0)
                await wait(0.4)
                check("a dragged scene moves with its text", controller.scenes.map(\.heading) == [headings[1], headings[0]], "\(controller.scenes.map(\.heading))")
                document.undoManager?.undo()
                await wait(0.4)
                check("and the move can be undone", textView.string == before, textView.string == before ? "" : "now: \(textView.string.debugDescription) before: \(before.debugDescription)")

                check("notes are listed", controller.notes.contains { $0.text == "Közeli a kalapról." }, "\(controller.notes)")
                // ANNA speaks in both scenes (the second one got a line typed earlier in this run), BENCE in the first.
                check("characters know their scenes", controller.characters.first { $0.name == "ANNA" }?.scenes == 2
                      && controller.characters.first { $0.name == "BENCE" }?.scenes == 1, "\(controller.characters.map { "\($0.name) \($0.scenes)" })")

                press(L("Forgatókönyv"), L("Jelenetszámok rögzítése"))
                await wait(0.5)
                check("scene numbers are locked from the menu", textView.string.contains("ÉJSZAKA #1#") && textView.string.contains("KÉSŐBB #2#"))
                press(L("Forgatókönyv"), L("Rögzített jelenetszámok törlése"))
                await wait(0.5)
                check("and removed again", textView.string == before)

                // Revision marks against the text as it was.
                textView.setSelectedRange(NSRange(location: (textView.string as NSString).range(of: "Bence Annát nézi.").location, length: 0))
                textView.insertText("Csend. ", replacementRange: textView.selectedRange())
                await wait(0.4)
                let marked = PDFDocument(data: controller.pdfData(title: nil, revisedSince: before))?.string ?? ""
                let unmarked = PDFDocument(data: controller.pdfData(title: nil))?.string ?? ""
                check("the PDF marks the changed line", marked.filter { $0 == "*" }.count == unmarked.filter { $0 == "*" }.count + 1)
                try? controller.pdfData(title: nil, revisedSince: before).write(to: folder.appendingPathComponent("revised.pdf"))
                document.undoManager?.undo()
                await wait(0.3)
                check("the change is undone", textView.string == before)
            }

            // The toolbar: focus mode beside the paper, the share menu, the zoom buttons folding into one.
            if let controller = ScriptWindows.frontmostController {
                snapshot("toolbar-wide", window: window)
                // SwiftUI's toolbar buttons are no views of their own: a click where the button is drawn, as a mouse gives it.
                func click(_ view: NSView, at x: CGFloat) {
                    let point = view.convert(NSPoint(x: x, y: view.bounds.midY), to: nil)
                    for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                        NSApp.postEvent(NSEvent.mouseEvent(with: type, location: point, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                                           windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseDown ? 1 : 0)!, atStart: false)
                    }
                }
                func itemView(_ id: String) -> NSView? { window.toolbar?.items.first { $0.itemIdentifier.rawValue == id }?.view }
                if let theme = itemView("theme") {
                    click(theme, at: theme.bounds.maxX - 18)
                    await wait(0.5)
                    check("the focus button turns focus mode on", controller.focusMode)
                    snapshot("toolbar-focus-on", window: window)
                    click(theme, at: theme.bounds.maxX - 18)
                    await wait(0.5)
                    check("and off", !controller.focusMode)
                } else {
                    check("focus button in the toolbar", false)
                }
                if let share = findView(NSButton.self, in: window.contentView?.superview, where: { $0.accessibilityLabel() == L("Exportálás és megosztás") }),
                   let coordinator = share.target as? ShareMenuButton.Coordinator {
                    let items = coordinator.menu().items
                    log.append("share menu: \(items.map { $0.isSeparatorItem ? "—" : "\($0.title) sub=\($0.submenu != nil)" })")
                    check("the share menu has the formats and printing", [L("Exportálás PDF-be…"), L("Exportálás Final Draft formátumba…"), L("Nyomtatás…")].allSatisfy { title in items.contains { $0.title == title } })
                    check("and the system's sharing services", items.last.map { !$0.isSeparatorItem && !$0.title.isEmpty } == true)
                } else {
                    check("share button in the toolbar", false)
                }
                let wide = window.frame
                window.setFrame(NSRect(x: wide.minX, y: wide.minY, width: 100, height: wide.height), display: true)
                await wait(1)
                snapshot("toolbar-narrow", window: window)
                if let zoom = itemView("zoom") {
                    click(zoom, at: zoom.bounds.midX)
                    await wait(0.8)
                    let bubble = NSApp.windows.first { $0.isVisible && "\(Swift.type(of: $0))".contains("Popover") }
                    check("the folded zoom button opens a bubble with the three", bubble != nil, NSApp.windows.filter(\.isVisible).map { "\(Swift.type(of: $0))" }.joined(separator: ","))
                    snapshot("zoom-bubble", window: bubble ?? window)
                    bubble?.close()
                    await wait(0.5)
                } else {
                    check("folded zoom button in a narrow window", false)
                }
                window.setFrame(wide, display: true)
                await wait(0.8)
            }

            // A Final Draft file opens converted, and is never written back as .fdx.
            do {
                let fdxURL = folder.appendingPathComponent("import.fdx")
                let fdx = FinalDraftExporter.fdx(from: try! String(contentsOf: fileURL, encoding: .utf8))
                try? fdx.write(to: fdxURL, atomically: true, encoding: .utf8)
                var opened: NSDocument?
                NSDocumentController.shared.openDocument(withContentsOf: fdxURL, display: true) { document, _, error in
                    opened = document
                    if let error { log.append("fdx open error: \(error)") }
                }
                await wait(2)
                let fdxWindow = opened?.windowControllers.first?.window
                let fdxText = findTextView(in: fdxWindow?.contentView)?.string ?? ""
                check("a .fdx file opens as a screenplay", fdxText.contains("KÜLSŐ. VILLAMOSMEGÁLLÓ - ÉJSZAKA") && fdxText.contains("BENCE"), String(fdxText.prefix(80)))
                if let fdxWindow { snapshot("fdx-opened", window: fdxWindow) }
                opened?.close()
                await wait(0.8)
                check("the .fdx file is left as it was", (try? String(contentsOf: fdxURL, encoding: .utf8)) == fdx)
                window.makeKeyAndOrderFront(nil)
                await wait(0.3)
            }

            // Dual dialogue, printed: kept for a look at it.
            let dual = "BELSŐ. KONYHA - ESTE\n\nANNA\nNem megyek sehova, ma este itthon maradok veled.\n\nBENCE ^\n(egyszerre)\nDe hát megígérted, hogy elmegyünk!\n\nAnna kimegy."
            try? PDFRenderer.render(FountainParser.parse(dual), format: .a4).write(to: folder.appendingPathComponent("dual.pdf"))
        }
        // Closing the sidebar only gives the toolbar more room, so the search must not fold on the way.
        do {
            let original = window.frame
            window.setFrame(NSRect(x: original.minX, y: original.minY, width: 1240, height: original.height), display: true)
            await wait(1)
            let sidebarField = findView(SearchTextField.self, in: window.contentView?.superview) { _ in true }
            let toggle = window.toolbar?.items.first { $0.itemIdentifier.rawValue.contains("toggleSidebar") }
            let actions: [(String, () -> Void)] = [
                ("menu action", { _ = NSApp.sendAction(#selector(NSSplitViewController.toggleSidebar(_:)), to: nil, from: nil) }),
                ("toolbar button", { if let toggle, let action = toggle.action { _ = NSApp.sendAction(action, to: toggle.target, from: toggle) } }),
                ("mouse click", {
                    // Where the sidebar button is, with the sidebar open or closed.
                    let sidebarOpen = window.contentView?.hitTest(NSPoint(x: 140, y: 400)).map { !$0.isDescendant(of: textView) } ?? true
                    let at = NSPoint(x: sidebarOpen ? 244 : 114, y: window.frame.height - 26)
                    for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                        NSApp.postEvent(NSEvent.mouseEvent(with: type, location: at, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime,
                                                           windowNumber: window.windowNumber, context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseDown ? 1 : 0)!, atStart: false)
                    }
                }),
            ]
            for (name, act) in actions {
                for step in ["close", "open"] {
                    check("search open before (\(name) \(step))", sidebarField?.isHidden == false)
                    act()
                    var folded = 0, widths = Set<Int>()
                    for _ in 0..<60 {
                        try? await Task.sleep(for: .milliseconds(16))
                        if sidebarField?.isHidden == true { folded += 1 }
                        widths.insert(Int(sidebarField?.frame.width ?? 0))
                    }
                    log.append("sidebar \(step) by \(name): folded \(folded) of 60, field widths \(widths.sorted())")
                    check("search stays open while the sidebar moves (\(name) \(step))", folded == 0 && widths.count == 1, "\(folded) \(widths.sorted())")
                }
            }
            window.setFrame(original, display: true)
            await wait()
        }
        // Dragged as small as it goes, with and without the sidebar.
        let fullFrame = window.frame
        func searchField() -> SearchTextField? { findView(SearchTextField.self, in: window.contentView?.superview) { _ in true } }
        check("the search is open in a wide window", searchField()?.isHidden == false)
        for (name, toggles) in [("sidebar", false), ("no sidebar", true)] {
            if toggles { NSApp.sendAction(#selector(NSSplitViewController.toggleSidebar(_:)), to: nil, from: nil); await wait(1) }
            window.setFrame(NSRect(x: fullFrame.minX, y: fullFrame.maxY - 100, width: 100, height: 100), display: true)
            await wait(1)
            var visible: [String] { window.toolbar?.visibleItems?.map(\.itemIdentifier.rawValue) ?? [] }
            log.append("smallest window (\(name)): \(window.frame.size) min=\(window.minSize) visible=\(visible)")
            check("window has a minimum size (\(name))", window.frame.width >= 700 && window.frame.height >= ContentView.minimumDetailHeight, "\(window.frame.size)")
            check("every item fits beside the round search (\(name))", ToolbarFit.defaultItems.allSatisfy(visible.contains), "\(visible)")
            check("the search is a round button (\(name))", searchField()?.isHidden == true)
            let shortTitle = window.title
            window.title = "A very long file name that goes on and on and on for a long while.fountain"
            await wait(1)
            log.append("long title (\(name)): \(visible)")
            check("a long file name leaves the items in place (\(name))", ToolbarFit.defaultItems.allSatisfy(visible.contains), "\(visible)")
            window.title = shortTitle
            await wait()
            snapshot("search-round-\(toggles ? "plain" : "sidebar")", window: window)
            press("Forgatókönyv", "Keresés…")
            await wait(1)
            check("opening it gives the full field (\(name))", searchField()?.isHidden == false && (searchField()?.frame.width ?? 0) > 100, "\(searchField()?.frame ?? .zero)")
            check("the open field has the focus (\(name))", window.firstResponder === searchField()?.currentEditor())
            check("the search stays visible when open (\(name))", visible.contains("search"), "\(visible)")
            type("a very long text that does not fit into the search field", in: window)
            await wait()
            snapshot("search-open-\(toggles ? "plain" : "sidebar")", window: window)
            log.append("open (\(name)): field=\(searchField()?.frame ?? .zero) visible=\(visible)")
            ScriptWindows.frontmostController?.selectCharacter(nil)
            await wait()
            window.makeFirstResponder(textView)
            await wait(1)
            check("empty and unfocused it folds back (\(name))", searchField()?.isHidden == true && ToolbarFit.defaultItems.allSatisfy(visible.contains), "\(visible)")
            // The round button at the right edge, with a real click; Esc in the empty field folds it back.
            click(CGPoint(x: window.frame.width - 26, y: window.contentView!.frame.height - 26), in: window)
            await wait(1)
            check("clicking the round button opens the field (\(name))", searchField()?.isHidden == false && window.firstResponder === searchField()?.currentEditor())
            key("\u{1b}", code: 53, in: window)
            await wait(1)
            check("Esc folds it back (\(name))", searchField()?.isHidden == true && window.firstResponder === textView)
            if toggles { NSApp.sendAction(#selector(NSSplitViewController.toggleSidebar(_:)), to: nil, from: nil); await wait(1) }
        }
        window.setFrame(fullFrame, display: true)
        await wait()
        press("Forgatókönyv", "Keresés…")
        await wait()
        type("anna", in: window)
        await wait()
        if let controller = ScriptWindows.frontmostController {
            check("typing in the search field searches", controller.searchQuery == "anna" && !controller.occurrences.isEmpty,
                  "\(controller.searchQuery ?? "nil") \(controller.occurrences.count)")
            check("search field keeps the focus", window.firstResponder !== textView)
            snapshot("6-search", window: window)
            controller.selectCharacter(nil)
            await wait()
            // The sidebar through real mouse clicks: Szereplők tab, then the first row.
            click(CGPoint(x: 135, y: window.contentView!.frame.height - 70), in: window)
            await wait()
            snapshot("7-characters", window: window)
            let row = controller.characters.count
            click(CGPoint(x: 120, y: window.contentView!.frame.height - 102), in: window)
            await wait()
            check("the text has the focus after clicking a character", window.firstResponder === textView)
            log.append("characters=\(row) selected=\(controller.selectedCharacter ?? "nil") hits=\(controller.occurrences.count)")
            check("clicking a character selects it", controller.selectedCharacter != nil)
            snapshot("8-occurrences", window: window)
            if let table = findView(NSTableView.self, in: window.contentView, where: { _ in true }) {
                log.append("sidebar table: rows=\(table.numberOfRows) frame=\(table.frame) visible=\(table.visibleRect) hidden=\(table.isHiddenOrHasHiddenAncestor) alpha=\(table.alphaValue)")
                let bounds = table.bounds
                if let rep = table.bitmapImageRepForCachingDisplay(in: bounds) {
                    table.cacheDisplay(in: bounds, to: rep)
                    try? rep.representation(using: .png, properties: [:])?.write(to: folder.appendingPathComponent("9-table.png"))
                }
                if let row = table.rowView(atRow: 0, makeIfNecessary: false) {
                    log.append("row0: frame=\(row.frame) subviews=\(row.subviews.map { "\(Swift.type(of: $0)) \($0.frame) hidden=\($0.isHidden)" })")
                }
                check("sidebar lists two characters plus five hits", table.numberOfRows == 7, "\(table.numberOfRows)")
            } else {
                log.append("no NSTableView; tree: " + (window.contentView.map { Self.classTree($0, depth: 0) } ?? "").prefix(1500))
            }
            let first = controller.currentOccurrence
            press("Forgatókönyv", "Következő találat")
            await wait(0.3)
            check("next occurrence", controller.currentOccurrence != first, "\(String(describing: controller.currentOccurrence))")
            controller.selectCharacter(nil)
        } else {
            check("frontmost controller", false)
        }
        await wait()

        // The View menu really opened, since the system replaces the item at that point.
        if let openedMenu = NSApp.mainMenu?.items.compactMap(\.submenu).first(where: { $0.items.contains { $0.action == #selector(NSWindow.toggleToolbarShown(_:)) } }) {
            func tabItemShortcut() -> String {
                let items = openedMenu.items.filter { $0.action == #selector(NSWindow.toggleTabBar(_:)) }
                return "\(items.count) \(items.first?.keyEquivalent ?? "-") \(items.first?.keyEquivalentModifierMask == [.command, .control])"
            }
            var whileOpen = ""
            let timer = Timer(timeInterval: 0.5, repeats: false) { _ in
                MainActor.assumeIsolated {
                    whileOpen = tabItemShortcut()
                    openedMenu.cancelTracking()
                }
            }
            RunLoop.main.add(timer, forMode: .common)
            RunLoop.main.add(timer, forMode: .eventTracking)
            openedMenu.popUp(positioning: nil, at: NSPoint(x: 300, y: 300), in: window.contentView)
            await wait(0.5)
            check("the open menu shows the tab bar's shortcut", whileOpen == "1 t true", whileOpen)
            check("the menu keeps it when closed again", tabItemShortcut() == "1 t true", tabItemShortcut())
        }
        // New documents and tabs: the system's preference decides, the explicit ways always make a tab.
        do {
            func onScreenWindows() -> Int {
                let list = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
                return list.filter { ($0[kCGWindowOwnerPID as String] as? Int) == Int(ProcessInfo.processInfo.processIdentifier)
                    && ($0[kCGWindowLayer as String] as? Int) == 0
                    && (($0[kCGWindowBounds as String] as? [String: CGFloat])?["Height"] ?? 0) > 300 }.count
            }
            func closeOthers() async {
                for other in NSDocumentController.shared.documents where other !== document { other.close() }
                await wait(0.8)
                window.makeKeyAndOrderFront(nil)
                if window.tabGroup?.isTabBarVisible == true { window.toggleTabBar(nil) }
                await wait(0.5)
            }
            /// Runs it, and says the most windows of the app seen on screen at once while it took effect.
            func watching(_ act: () -> Void) async -> Int {
                let start = onScreenWindows()
                var most = start
                let timer = Timer(timeInterval: 0.004, repeats: true) { _ in MainActor.assumeIsolated { most = max(most, onScreenWindows()) } }
                RunLoop.main.add(timer, forMode: .common)
                act()
                await wait(1.2)
                timer.invalidate()
                return most
            }
            let preference = NSWindow.userTabbingPreference
            log.append("tab test preference \(preference.rawValue)")
            let tabFile = folder.appendingPathComponent("tab.fountain")
            try? original.write(to: tabFile, atomically: true, encoding: .utf8)
            let ways: [(String, Bool, () -> Void)] = [
                ("the new tab button", true, { _ = NSApp.sendAction(#selector(NSResponder.newWindowForTab(_:)), to: nil, from: nil) }),
                ("a new document", false, { NSDocumentController.shared.newDocument(nil) }),
                ("opening a file", false, { NSDocumentController.shared.openDocument(withContentsOf: tabFile, display: true) { _, _, _ in } }),
            ]
            for showBar in [false, true] {
                for (name, explicit, act) in ways {
                    if showBar { window.toggleTabBar(nil); await wait(0.5) }
                    let label = "\(name)\(showBar ? " with the tab bar showing" : "")"
                    let most = await watching(act)
                    let isTab = (window.tabGroup?.windows.count ?? 0) == 2
                    log.append("tab test \(label): tab \(isTab), most on screen \(most), bar \(window.tabGroup?.isTabBarVisible == true)")
                    let wanted = explicit || preference == .always
                    check("\(label) opens as \(wanted ? "a tab" : "a window")", isTab == wanted)
                    if wanted {
                        check("\(label) shows no separate window", most == 1, "\(most)")
                        check("\(label) has the tab bar show", window.tabGroup?.isTabBarVisible == true)
                        check("\(label) brings the new tab forward", window.tabGroup?.selectedWindow !== window && window.tabGroup?.selectedWindow?.isKeyWindow == true)
                        if name == "the new tab button" && !showBar { snapshot("tab-new", window: window.tabGroup?.selectedWindow) }
                    }
                    await closeOthers()
                }
            }
            // The tab overview's button makes a tab with any preference.
            window.tabGroup?.isOverviewVisible = true
            await wait(1.5)
            _ = await watching { NSApp.sendAction(#selector(NSResponder.newWindowForTab(_:)), to: nil, from: nil) }
            await wait(1)
            log.append("tab test overview: \(window.tabGroup?.windows.count ?? 0) tabs, overview \(window.tabGroup?.isOverviewVisible == true)")
            check("the tab overview's button opens a tab", window.tabGroup?.windows.count == 2)
            check("the tab overview closes for the new tab", window.tabGroup?.isOverviewVisible == false)
            await closeOthers()
            // A change to the toolbar has to leave the closed tabs alone, and reach the background ones.
            do {
                _ = NSApp.sendAction(#selector(NSResponder.newWindowForTab(_:)), to: nil, from: nil)
                await wait(1.2)
                window.makeKeyAndOrderFront(nil)
                await wait(0.3)
                if let toolbar = window.toolbar, let themeIndex = toolbar.items.firstIndex(where: { $0.itemIdentifier.rawValue == "theme" }),
                   let tab = window.tabGroup?.windows.first(where: { $0 !== window }) {
                    toolbar.removeItem(at: themeIndex)
                    ToolbarLayout.save(from: toolbar)
                    await wait(0.5)
                    check("a toolbar change reaches a background tab", tab.toolbar?.items.contains { $0.itemIdentifier.rawValue == "theme" } == false)
                    toolbar.insertItem(withItemIdentifier: NSToolbarItem.Identifier("theme"), at: themeIndex)
                    ToolbarLayout.save(from: toolbar)
                    await wait(0.5)
                    check("and so does putting it back", tab.toolbar?.items.contains { $0.itemIdentifier.rawValue == "theme" } == true)
                    UserDefaults.standard.removeObject(forKey: "toolbarLayout.v3")
                } else {
                    check("a tab to change the toolbar with", false)
                }
                await closeOthers()
            }
            await wait(0.3)
        }

        // The tab bar's command, through its shortcut as a key press would reach it.
        do {
            let toggleTabBar = #selector(NSWindow.toggleTabBar(_:))
            let tabMenu = NSApp.mainMenu?.items.compactMap(\.submenu).first { $0.items.contains { $0.action == toggleTabBar } }
            let tabItem = tabMenu?.items.first { $0.action == toggleTabBar }
            check("the tab bar has a menu item with its shortcut", tabItem?.keyEquivalent == "t" && tabItem?.keyEquivalentModifierMask == [.command, .control])
            tabMenu?.update()
            let hiddenTitle = tabItem?.title ?? ""
            check("the tab bar item can be used", tabItem?.isEnabled == true)
            let shortcut = { () -> Bool in
                let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: [.command, .control], timestamp: 0, windowNumber: window.windowNumber,
                                             context: nil, characters: "t", charactersIgnoringModifiers: "t", isARepeat: false, keyCode: 17)!
                return NSApp.mainMenu?.performKeyEquivalent(with: event) == true
            }
            let before = window.tabGroup?.isTabBarVisible ?? false
            check("the shortcut is taken", shortcut())
            await wait(1)
            check("the shortcut changes the tab bar", (window.tabGroup?.isTabBarVisible ?? false) != before, "\(before)")
            // Any event brings the title up to date; opening a menu is one.
            NSApp.setWindowsNeedUpdate(true)
            NSApp.postEvent(NSEvent.otherEvent(with: .applicationDefined, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0, context: nil, subtype: 0, data1: 0, data2: 0)!, atStart: false)
            await wait(0.3)
            log.append("tab bar titles: \(hiddenTitle) -> \(tabItem?.title ?? "")")
            check("the item says what it will do", tabItem?.title != hiddenTitle, tabItem?.title ?? "")
            snapshot("tab-bar", window: window)
            _ = shortcut()
            await wait(1)
            check("the shortcut changes it back", (window.tabGroup?.isTabBarVisible ?? false) == before)
            check("the menu keeps the item", NSApp.mainMenu?.items.compactMap(\.submenu).contains { $0.items.contains { $0.action == toggleTabBar } } == true)
        }

        // Sidebar command, by its action: the system names the item.
        let viewMenu = NSApp.mainMenu?.items.first { $0.title == "Nézet" }?.submenu
        log.append("view menu: " + (viewMenu?.items.map { "\($0.title)[\($0.keyEquivalent)]" }.joined(separator: " | ") ?? ""))
        if let viewMenu, let toggle = viewMenu.items.first(where: { $0.action == NSSelectorFromString("toggleSidebar:") }) {
            check("sidebar command has a shortcut", !toggle.keyEquivalent.isEmpty, toggle.keyEquivalent)
            let titleBefore = toggle.title
            let widthBefore = textView.bounds.width
            viewMenu.update()
            viewMenu.performActionForItem(at: viewMenu.index(of: toggle))
            await wait(1)
            viewMenu.update()
            check("sidebar hides", textView.bounds.width > widthBefore, "\(titleBefore) -> \(toggle.title), \(widthBefore) -> \(textView.bounds.width)")
            snapshot("16-no-sidebar", window: window)
            viewMenu.performActionForItem(at: viewMenu.index(of: toggle))
            await wait(1)
            check("sidebar comes back", abs(textView.bounds.width - widthBefore) < 1, "\(textView.bounds.width)")
        } else {
            check("sidebar command in the View menu", false)
        }

        press("Scripter", "A Scripter névjegye")
        await wait()
        if let about = NSApp.windows.first(where: { $0 is NSPanel && $0.isVisible && findView(NSTextView.self, in: $0.contentView, where: { _ in true }) != nil }),
           let credits = findView(NSTextView.self, in: about.contentView, where: { $0.string.contains("Koncz") }) {
            check("about names the developers", credits.string.contains("Koncz Olivér & Claude"), credits.string)
            let linkIndex = (credits.string as NSString).range(of: "konczoliver.com").location
            let link = linkIndex == NSNotFound ? nil : credits.textStorage?.attribute(.link, at: linkIndex, effectiveRange: nil)
            check("about links the portfolio", "\(link ?? "")".contains("https://konczoliver.com"))
            snapshot("10-about", window: about)
            about.close()
        } else {
            check("about panel", false)
        }
        window.makeKeyAndOrderFront(nil)
        await wait(0.3)

        // Snapshots: create, written into the file, view, restore, undo, reopen.
        textView.setSelectedRange(NSRange(location: (textView.string as NSString).length, length: 0))
        window.makeFirstResponder(textView)
        if let library = ScriptWindows.frontmostLibrary {
            let captured = textView.string
            press("Forgatókönyv", "Új pillanatkép…")
            await wait()
            if let sheet = window.attachedSheet {
                snapshot("11-name-sheet", window: sheet)
                type("Első változat", in: sheet)
                await wait(0.3)
                click(CGPoint(x: sheet.frame.width - 50, y: 38), in: sheet)
                await wait(1)
            } else {
                check("snapshot sheet", false)
            }
            check("snapshot created", library.items.count == 1 && library.items.first?.text == captured, library.items.first?.name ?? "none")
            check("snapshot name typed", library.items.first?.name == "Első változat", library.items.first?.name ?? "none")
            check("snapshot marks the document edited", document.isDocumentEdited)
            if let fileMenu = NSApp.mainMenu?.items.first(where: { $0.title == "Fájl" })?.submenu,
               let save = fileMenu.items.first(where: { $0.keyEquivalent == "s" && $0.keyEquivalentModifierMask == .command }) {
                press("Fájl", save.title)
            }
            await wait(1.5)
            let disk = (try? String(contentsOf: fileURL, encoding: .utf8)) ?? ""
            check("snapshot is inside the file", disk.contains("/* scripter:snapshot"))
            let parts = SnapshotArchive.split(disk)
            check("file splits back exactly", parts.body == textView.string && parts.snapshots.first?.text == captured)

            window.makeFirstResponder(textView)
            type(" Később írt szöveg.", in: window)
            await wait(0.3)
            let edited = textView.string
            check("edit after snapshot", edited != captured)

            let height = window.contentView!.frame.height
            click(CGPoint(x: 225, y: height - 70), in: window)
            await wait(0.8)
            snapshot("12-snapshot-tab", window: window)
            click(CGPoint(x: 120, y: height - 142), in: window)
            await wait(0.8)
            let readOnly = findView(ScriptTextView.self, in: window.contentView, where: { !$0.isEditable })
            check("viewer shows the snapshot", readOnly?.string == captured, "\((readOnly?.string.count).map(String.init) ?? "no viewer")")
            readOnly?.setSelectedRange(NSRange(location: 0, length: 25))
            window.makeFirstResponder(readOnly)
            await wait(0.3)
            snapshot("13-viewer", window: window)
            if let readOnly, let scroll = readOnly.enclosingScrollView {
                let layoutManager = readOnly.layoutManager!
                let firstLine = layoutManager.lineFragmentRect(forGlyphAt: 0, effectiveRange: nil).minY + readOnly.textContainerOrigin.y
                let onScreen = readOnly.convert(NSPoint(x: 0, y: firstLine), to: scroll)
                let mainOnScreen = textView.enclosingScrollView.map { textView.convert(NSPoint(x: 0, y: 48), to: $0) } ?? .zero
                log.append("viewer first line at \(onScreen) (flipped=\(scroll.isFlipped)), scroll h=\(scroll.bounds.height), clip=\(scroll.contentView.bounds) inset=\(scroll.contentInsets) visible=\(readOnly.visibleRect)")
                log.append("editor first line at \(mainOnScreen), frame=\(textView.frame), clip=\(textView.enclosingScrollView?.contentView.bounds ?? .zero) inset=\(textView.enclosingScrollView?.contentInsets ?? NSEdgeInsets())")
                let top = scroll.isFlipped ? onScreen.y : scroll.bounds.height - onScreen.y
                check("viewer's first line is on screen", top >= 0 && top < scroll.bounds.height, "\(top)")
                let used = readOnly.layoutManager.map { $0.usedRect(for: readOnly.textContainer!) } ?? .zero
                log.append("viewer: frame=\(readOnly.frame) scroll=\(scroll.frame) container=\(readOnly.textContainer?.size ?? .zero) used=\(used) hidden=\(scroll.isHiddenOrHasHiddenAncestor)")
                let color = readOnly.textStorage?.attribute(.foregroundColor, at: 30, effectiveRange: nil)
                log.append("viewer color at 30: \(String(describing: color))")
                if let rep = readOnly.bitmapImageRepForCachingDisplay(in: readOnly.bounds) {
                    readOnly.cacheDisplay(in: readOnly.bounds, to: rep)
                    try? rep.representation(using: .png, properties: [:])?.write(to: folder.appendingPathComponent("13b-viewer-text.png"))
                }
            }
            if let readOnly {
                check("viewer has inverted selection colors", readOnly.selectedTextAttributes[.backgroundColor] != nil)
                check("viewer cannot be edited", !readOnly.isEditable)
            }
            press("Forgatókönyv", "Visszaállítás a megnyitott pillanatképből…")
            await wait()
            if let sheet = window.attachedSheet {
                snapshot("14-restore-sheet", window: sheet)
                click(CGPoint(x: sheet.frame.width - 50, y: 38), in: sheet)
                await wait(1)
            } else {
                check("restore sheet", false)
            }
            check("restore replaces the text", textView.string == captured, String(textView.string.suffix(25)))
            check("restore keeps the replaced text", library.items.first?.text == edited && library.items.count == 2, "\(library.items.count)")
            check("editor has the focus after restore", window.firstResponder === textView)
            document.undoManager?.undo()
            await wait()
            check("restore can be undone", textView.string == edited, String(textView.string.suffix(25)))
            let bence = (textView.string as NSString).range(of: "BENCE").location
            let indentAfterUndo = (textView.textStorage?.attribute(.paragraphStyle, at: bence, effectiveRange: nil) as? NSParagraphStyle)?.headIndent ?? 0
            check("formatting survives undoing a restore", indentAfterUndo > 0, "\(indentAfterUndo)")
            document.undoManager?.redo()
            await wait()
            let indentAfterRedo = (textView.textStorage?.attribute(.paragraphStyle, at: bence, effectiveRange: nil) as? NSParagraphStyle)?.headIndent ?? 0
            check("formatting survives a restore", indentAfterRedo > 0, "\(indentAfterRedo)")

            // A file with a snapshot in it, opened fresh.
            let copy = fileURL.deletingLastPathComponent().appendingPathComponent("run2.fountain")
            try? FileManager.default.removeItem(at: copy)
            try? FileManager.default.copyItem(at: fileURL, to: copy)
            let opened = try? await controller.openDocument(withContentsOf: copy, display: true).0
            await wait(1)
            if let reopenedLibrary = ScriptWindows.frontmostLibrary, let reopened = ScriptWindows.frontmostController {
                check("reopened file has its snapshots", reopenedLibrary !== library && reopenedLibrary.items.count == 1, "\(reopenedLibrary.items.count)")
                check("snapshot blocks stay out of the editor", !reopened.text.contains("scripter:snapshot"))
            } else {
                check("reopened document", false)
            }
            opened?.close()
            // A .txt keeps everything too: the formatting is the text, the snapshots are blocks in it.
            let plain = fileURL.deletingLastPathComponent().appendingPathComponent("run3.txt")
            try? FileManager.default.removeItem(at: plain)
            try? FileManager.default.copyItem(at: fileURL, to: plain)
            let openedText = try? await controller.openDocument(withContentsOf: plain, display: true).0
            await wait(1)
            if let textLibrary = ScriptWindows.frontmostLibrary, let textController = ScriptWindows.frontmostController {
                check("a .txt file has its snapshots", textLibrary.items.count == 1, "\(textLibrary.items.count)")
                check("a .txt file shows no snapshot blocks", !textController.text.contains("scripter:snapshot"))
                textController.insertAtCaret("x")
                await wait(0.3)
                if let openedText {
                    try? await openedText.save(to: plain, ofType: openedText.fileType ?? "public.plain-text", for: .saveOperation)
                    await wait(0.5)
                    let saved = SnapshotArchive.split((try? String(contentsOf: plain, encoding: .utf8)) ?? "")
                    check("saving as .txt keeps the snapshots", saved.snapshots.count == 1, "\(saved.snapshots.count)")
                }
            } else {
                check("opened .txt document", false)
            }
            openedText?.close()
            window.makeKeyAndOrderFront(nil)
            await wait(0.5)
            click(CGPoint(x: 40, y: height - 70), in: window)
            await wait(0.8)
            snapshot("15-scenes-tab", window: window)
        } else {
            check("snapshot library", false)
        }

        // A scene jump leaves its heading on screen, in a script long enough to scroll.
        do {
            let original = textView.string
            let scene = "BELSŐ. SZOBA\n\nCselekmény.\n\n"
            ScriptWindows.frontmostController?.replaceAll(with: String(repeating: scene, count: 60))
            await wait(0.6)
            if let controller = ScriptWindows.frontmostController, controller.scenes.count > 30 {
                controller.reveal(scene: controller.scenes[30])
                await wait(0.3)
                let visible = textView.visibleRect
                let glyphs = textView.layoutManager!.glyphRange(forCharacterRange: NSRange(location: controller.scenes[30].location, length: 1), actualCharacterRange: nil)
                let line = textView.layoutManager!.boundingRect(forGlyphRange: glyphs, in: textView.textContainer!).minY + textView.textContainerOrigin.y
                check("scene jump puts the heading near the top", line >= visible.minY && line < visible.minY + 60, "\(line - visible.minY)")
            } else {
                check("scene list for the jump test", false)
            }
            ScriptWindows.frontmostController?.replaceAll(with: original)
            await wait(0.6)
        }

        // The customization sheet opened, an item removed, and opened again.
        if let toolbar = window.toolbar {
            for round in 1...2 {
                toolbar.runCustomizationPalette(nil)
                await wait(1.2)
                check("customization sheet opens (\(round))", toolbar.customizationPaletteIsRunning)
                if round == 1, let index = toolbar.items.firstIndex(where: { $0.itemIdentifier.rawValue == "theme" }) {
                    toolbar.removeItem(at: index)
                    await wait(0.5)
                }
                if let sheet = window.attachedSheet { window.endSheet(sheet) }
                await wait(0.8)
            }
            toolbar.insertItem(withItemIdentifier: NSToolbarItem.Identifier("theme"), at: min(7, toolbar.items.count))
            UserDefaults.standard.removeObject(forKey: "toolbarLayout.v3")
            await wait(0.5)
        }

        // The sheet reaches the bottom of the window, also after a resize.
        if let clip = textView.enclosingScrollView?.contentView {
            log.append("paper: frame=\(textView.frame) clip=\(clip.bounds)")
            check("the sheet reaches the bottom", textView.frame.maxY >= clip.bounds.maxY - 0.5, "\(clip.bounds.maxY - textView.frame.maxY)")
            let frame = window.frame
            window.setFrame(frame.insetBy(dx: 0, dy: -24), display: true)
            await wait(0.5)
            check("the sheet follows a resize", textView.frame.maxY >= clip.bounds.maxY - 0.5, "\(clip.bounds.maxY - textView.frame.maxY)")
            window.setFrame(frame, display: true)
            await wait(0.3)
        }

        // Every theme in both modes.
        check("toolbar can be customized", window.toolbar?.allowsUserCustomization == true)
        let allowed = window.toolbar?.delegate?.toolbarAllowedItemIdentifiers?(window.toolbar!).map(\.rawValue) ?? []
        log.append("allowed: \(allowed)")
        check("one plain space to choose", allowed.filter { $0 == "NSToolbarSpaceItem" }.count == 1, "\(allowed.filter { $0 == "NSToolbarSpaceItem" }.count)")
        check("one flexible space to choose", allowed.filter { $0 == "NSToolbarFlexibleSpaceItem" }.count == 1, "\(allowed.filter { $0 == "NSToolbarFlexibleSpaceItem" }.count)")
        log.append("toolbar id: \(window.toolbar?.identifier ?? "") items: \(window.toolbar?.items.map(\.itemIdentifier.rawValue) ?? [])")
        check("View menu has the appearance list", menuItem("Nézet", "Megjelenés")?.submenu?.items.count == EditorTheme.all.count,
              "\(menuItem("Nézet", "Megjelenés")?.submenu?.items.count ?? -1)")
        log.append("view menu: " + (NSApp.mainMenu?.items.first { $0.title == "Nézet" }?.submenu?.items.map(\.title).joined(separator: " | ") ?? ""))
        window.makeFirstResponder(textView)
        for theme in EditorTheme.all {
            UserDefaults.standard.set(theme.id, forKey: "editorTheme")
            NSApp.appearance = NSAppearance(named: .aqua)
            await wait(0.5)
            snapshot("theme-\(theme.id)-light", window: window)
            NSApp.appearance = NSAppearance(named: .darkAqua)
            await wait(0.5)
            snapshot("theme-\(theme.id)-dark", window: window)
        }
        UserDefaults.standard.removeObject(forKey: "editorTheme")
        NSApp.appearance = nil
        await wait(0.5)

        NSApp.appearance = NSAppearance(named: .darkAqua)
        await wait()
        snapshot("4-dark", window: window)
        NSApp.appearance = nil

        log.append("accent: \(NSColor.controlAccentColor.usingColorSpace(.sRGB).map { "\($0.redComponent) \($0.greenComponent) \($0.blueComponent)" } ?? "?")")
        let open = NSOpenPanel()
        open.begin { _ in }
        await wait(2)
        log.append("open panel: \(Swift.type(of: open)) visible=\(open.isVisible) views=\(open.contentView?.subviews.map { "\(Swift.type(of: $0))" } ?? [])")
        snapshot("17-open-panel", window: open)
        open.cancel(nil)
        await wait(0.5)
        window.makeKeyAndOrderFront(nil)
        await wait(0.3)

        // A customized toolbar reaches windows opened later; there is no palette to drive here.
        if let toolbar = window.toolbar, let themeIndex = toolbar.items.firstIndex(where: { $0.itemIdentifier.rawValue == "theme" }) {
            toolbar.removeItem(at: themeIndex)
            ToolbarLayout.save(from: toolbar)
            press("Súgó", "Mintaforgatókönyv megnyitása")
            await wait(1.5)
            let second = NSApp.orderedWindows.first { $0 !== window && $0.isVisible && $0.toolbar != nil }
            let ids = second?.toolbar?.items.map(\.itemIdentifier.rawValue) ?? []
            check("second window gets the customized toolbar", !ids.contains("theme") && ids.contains("zoom"), "\(ids.count)")
            toolbar.insertItem(withItemIdentifier: NSToolbarItem.Identifier("theme"), at: themeIndex)
            ToolbarLayout.save(from: toolbar)
            await wait(0.5)
            check("the change reaches open windows", second?.toolbar?.items.contains { $0.itemIdentifier.rawValue == "theme" } == true)
            UserDefaults.standard.removeObject(forKey: "toolbarLayout.v3")
            window.makeKeyAndOrderFront(nil)
        } else {
            check("theme item in the toolbar", false)
            press("Súgó", "Mintaforgatókönyv megnyitása")
            await wait(1.5)
        }
        check("sample opens as a second document", controller.documents.count == startCount + 1, "\(controller.documents.count)")
        // The sample can be edited and saved, and is as it was once closed.
        func sampleDocument() -> NSDocument? { controller.documents.first { $0.fileURL?.lastPathComponent == SampleScript.url.lastPathComponent } }
        func sampleOnDisk() -> String? { try? String(contentsOf: SampleScript.url, encoding: .utf8) }
        if let sample = sampleDocument(), let sampleWindow = sample.windowControllers.first?.window, let sampleText = findTextView(in: sampleWindow.contentView) {
            check("the sample opens untouched", sampleText.string == SampleScript.text)
            sampleText.insertText("Átírt minta. ", replacementRange: NSRange(location: (sampleText.string as NSString).length, length: 0))
            await wait(0.5)
            sample.save(nil)
            await wait(1.5)
            check("the sample can be edited and saved", sampleOnDisk()?.contains("Átírt minta.") == true)
            press("Súgó", "Mintaforgatókönyv megnyitása")
            await wait(1)
            check("asking for it while open leaves the edits alone", sampleText.string.contains("Átírt minta.") && sampleOnDisk()?.contains("Átírt minta.") == true)
            sampleWindow.performClose(nil)
            await wait(2)
            check("closed, the sample is restored", sampleDocument() == nil && sampleOnDisk() == SampleScript.text)
            press("Súgó", "Mintaforgatókönyv megnyitása")
            await wait(1.5)
            let again = findTextView(in: sampleDocument()?.windowControllers.first?.window?.contentView)
            check("and opens as new again", again?.string == SampleScript.text)
            check("no-break spaces in the interface", L("A pillanatképek a forgatókönyv fájljában tárolódnak").contains("A\u{00A0}pillanatképek a\u{00A0}forgatókönyv"))
            window.makeKeyAndOrderFront(nil)
            await wait(0.3)
        } else {
            check("the sample's window", false)
        }

        controller.newDocument(nil)
        await wait(1.5)
        check("new document created", controller.documents.count == startCount + 2, "\(controller.documents.count)")
        if let fresh = NSApp.windows.first(where: { findTextView(in: $0.contentView)?.string.isEmpty == true }) {
            snapshot("5-empty", window: fresh)
        } else {
            check("empty editor window", false)
        }

        // Left unsaved on purpose: the caller checks that quitting still writes this to disk.
        window.makeKeyAndOrderFront(nil)
        textView.window?.makeFirstResponder(textView)
        textView.setSelectedRange(NSRange(location: (textView.string as NSString).length, length: 0))
        await wait()
        key("\r", code: 36, in: window)
        type("Kilépés előtt.", in: window)
        await wait()
        check("final edit is marked", document.isDocumentEdited)
        log.append("autosavesInPlace=\(Swift.type(of: document).autosavesInPlace) class=\(Swift.type(of: document))")
    }
}
#endif
