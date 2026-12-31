import AppKit
import SwiftUI

/// The help, in the Help menu: the app's icon, what it is for, and how it is used, section by section.
/// The text is in Resources/translations.txt like the rest of the interface, with a little markup:
/// `…` is a key or a piece of Fountain, set as a key cap; **…** is emphasis; ⟦…⟧ is a menu item,
/// shown as the menu shows it, from the menu's own translation.
enum HelpContent {
    static let title = "Scripter súgó"
    static let developers = "Fejlesztők"
    static let introduction = "A Scripter forgatókönyvíró program a Fountain formátumra épül: sima szöveget írsz, a forgatókönyv szabványos formáját pedig a program adja meg. A kész művet nyomdakész PDF-be vagy Final Draft formátumba exportálhatod."

    static let sections: [(title: String, items: [String])] = [
        ("Első lépések", [
            "Induláskor az üdvözlőablakban új forgatókönyvet kezdhetsz (`↩`), megnyithatsz egy meglévőt, vagy folytathatod az előző munkamenetet.",
            "Új forgatókönyv: `⌘N`, megnyitás: `⌘O`. A program magától ment, a fájl `.fountain` kiterjesztésű sima szöveg.",
            "A ⟦Mintaforgatókönyv megnyitása⟧ menüpont kész példát mutat a formátumra.",
            "A Finderben a Gyorsnézet (`Szóköz`) formázott előnézetet ad a forgatókönyvről.",
            "Final Draft (`.fdx`) fájl is megnyitható és menthető, a Gyorsnézet is mutatja. A Final Draft formátum a jegyzeteket, a szakaszokat és a pillanatképeket nem őrzi meg; ezekhez a ⟦Mentés másként…⟧ ablakban válaszd a Fountain formátumot.",
        ]),
        ("Írás", [
            "A sorok típusát a program a szövegből ismeri fel. A **jelenetcím** `BELSŐ.`, `KÜLSŐ.`, `INT.` vagy `EXT.` kezdetű sor, a **szereplő** csupa nagybetűs név egy üres sor után.",
            "`↩`: új sor a következő elemmel, a formázás magától jön; szereplő után párbeszéd következik. `⇧↩`: sortörés új bekezdés nélkül.",
            "`Tab`: üres sorban váltogat a cselekmény, a szereplő, a jelenetcím és az átmenet között; párbeszédben instrukciót kezd.",
            "`⌘1`–`⌘6`: a sortípus közvetlen kiválasztása. A fejléc első gombja is mutatja és váltja.",
            "A már szereplő neveket gépelés közben felajánlja; `↩` vagy `Tab` elfogadja, további gépelés felülírja.",
            "A helyesírást gépelés közben ellenőrzi, de nem javít magától. A szereplők nevét nem jelöli hibának.",
            "`⌘B`, `⌘I`, `⌘U`: félkövér, dőlt és aláhúzott a kijelölt szövegre, még egyszer leveszi. Jegyzet: `⌥⌘N`, kihagyott rész: `⌥⌘K`, középre zárás: `⌥⌘C`. A ⟦Formázás⟧ menüben és a másodlagos kattintással nyíló menüben is megvan.",
        ]),
        ("Jelölések", [
            "Kiemelés: `**félkövér**`, `*dőlt*`, `_aláhúzott_`.",
            "Jegyzet: `[[…]]`, kihagyott rész: `/* … */`, szakasz: `# Cím`, összefoglaló: `= szöveg`. Ezek a PDF-ben nem jelennek meg.",
            "Oldaltörés: `===`, középre zárt szöveg: `> szöveg <`, kényszerített átmenet: `> ÁTTŰNÉS`.",
            "Kettős párbeszéd: a második replikában állva a ⟦Kettős párbeszéd⟧ menüpont (`⇧⌘D`) a szereplő neve után teszi a `^` jelet, például `BENCE ^`, újra kiválasztva leveszi. A PDF-ben a két párbeszéd egymás mellé kerül, a szerkesztőben egymás alatt marad.",
            "Címlap: a ⟦Címlap…⟧ menüpont (`⇧⌘T`) egy űrlapon szerkeszti; a fájl elején `Title:` és `Author:` sorokként áll.",
        ]),
        ("Az oldalsáv", [
            "**Jelenetek**: kattintásra a jelenethez ugrik.",
            "**Szereplők**: egy névre kattintva kiemeli az összes előfordulását; `⌘G` és `⇧⌘G` lép közöttük, `Esc` kikapcsolja.",
            "**Változatok**: pillanatképek a forgatókönyvről (`⌥⌘S`). Ugyanabban a fájlban tárolódnak; egészben visszaállíthatók, vagy részletek másolhatók ki belőlük.",
            "**Véglegesítéskor mindig exportálj** PDF-be vagy Final Draft formátumba: a `.fountain` fájl végén ott maradnak a pillanatképek, a régi változatok szövegével együtt.",
            "A jelenetek húzással átrendezhetők, a szövegükkel együtt. A jegyzetek a jelenetük alatt látszanak, kattintásra odaugranak.",
            "A szereplők mellett látszik, hány jelenetben szólalnak meg, hány replikájuk és hány szavuk van.",
            "Az oldalsáv `⌃⌘S`-sel rejthető el és hozható vissza.",
        ]),
        ("Keresés", [
            "`⌘F`: keresés a fejléc keresőmezőjében; `↩` a következő találatra ugrik.",
            "`⌥⌘F`: keresés és csere egyesével vagy mindenhol, visszavonhatóan.",
            "A keresőmező nagyítójára kattintva egy menüből a keresés és csere is elindítható.",
        ]),
        ("Előnézet és export", [
            "`⇧⌘R`: nyomdakész előnézet oldalakra tördelve. Az ⟦Oldalméret⟧ menüben A4 vagy US Letter választható.",
            "`⇧⌘E`: exportálás PDF-be, `⌘P`: nyomtatás.",
            "A ⟦Forgatókönyv⟧ menüben az ⟦Oldalszámok⟧ (nincs, a második oldaltól vagy minden oldalon) és a ⟦Dokumentumnév a lapok tetején⟧ állítható; az előnézetre, a PDF-re és a nyomtatásra is érvényes.",
            "A fejléc megosztás gombja egy menüben kínálja a PDF-et, a Final Draft formátumot, a nyomtatást és a rendszer megosztási lehetőségeit.",
            "Az ⟦Exportálás Final Draft formátumba…⟧ menüpont `.fdx` fájlt készít a címlappal, a jelenetszámokkal és a kettős párbeszéddel.",
            "A ⟦Jelenetszámok rögzítése⟧ a jelenetcímek után írja a számukat, így új jelenetnél sem változnak (`12A`, `12B`). Egy pillanatkép másodlagos kattintással nyíló menüjében a ⟦Változások jelölése ehhez képest⟧ után a PDF csillaggal jelöli a változott sorokat.",
        ]),
        ("Megjelenés", [
            "A ⟦Megjelenés⟧ menüben és a fejléc palettagombjával papírstílus választható, mindegyik világos és sötét változattal. A PDF mindig fekete-fehér.",
            "`⌘+`, `⌘-`, `⌘0`: betűméret, előnézetben nagyítás. A trackpaden csíptetéssel és dupla koppintással is nagyíthatsz.",
            "`⇧⌘F`: fókusz mód. Csak az épp írt bekezdés éles, a gépelt sor a nézet közepén marad.",
            "A palettagomb mellett a fókusz mód kapcsolója áll. Szűk ablakban a három nagyítógomb egyetlen gombbá húzódik össze, amely buborékban nyitja meg őket.",
            "A fejléc gombjai átrendezhetők: kattints a fejlécre másodlagos kattintással (vagy a Control billentyűt nyomva tartva), és válaszd a testreszabást.",
            "`⌃⌘T`: a lapsor megjelenítése vagy elrejtése. Az új dokumentum a rendszerbeállítás szerint lapon vagy új ablakban nyílik.",
            "`⌘,`: beállítások. Az **MI-asszisztens** fülön engedélyezheted, hogy egy MCP-n kapcsolódó asszisztens, például a Claude, olvassa és szerkessze a megnyitott forgatókönyveket.",
        ]),
    ]

    /// Every key, for the check that each has a translation.
    static var allKeys: [String] { [title, introduction, developers] + sections.flatMap { [$0.title] + $0.items } }

    enum Piece: Equatable {
        case text(String)
        case strong(String)
        case key(String)
        case menuItem(String)
    }

    /// A translated paragraph, cut at its markup. Key caps first, as they may hold asterisks of their own.
    static func pieces(_ paragraph: String) -> [Piece] {
        var result = [Piece]()
        for (index, part) in paragraph.components(separatedBy: "`").enumerated() {
            if index % 2 == 1 {
                result.append(.key(part))
                continue
            }
            for (index, part) in part.components(separatedBy: "**").enumerated() {
                if index % 2 == 1 {
                    result.append(.strong(part))
                    continue
                }
                var rest = Substring(part)
                while let open = rest.firstIndex(of: "⟦"), let close = rest[open...].firstIndex(of: "⟧") {
                    if open > rest.startIndex { result.append(.text(String(rest[..<open]))) }
                    result.append(.menuItem(L(String(rest[rest.index(after: open)..<close]))))
                    rest = rest[rest.index(after: close)...]
                }
                if !rest.isEmpty { result.append(.text(String(rest))) }
            }
        }
        return result.filter { $0 != .text("") }
    }
}

/// A key cap: rounded, a little shaded, the label in a monospaced face, at the size of the text.
private func keyCap(_ label: String, dark: Bool) -> NSImage {
    let font = NSFont.monospacedSystemFont(ofSize: 13, weight: .semibold)
    let attributes: [NSAttributedString.Key: Any] = [.font: font, .foregroundColor: dark ? NSColor.white : NSColor.black]
    let textSize = (label as NSString).size(withAttributes: attributes)
    let size = NSSize(width: ceil(textSize.width) + 14, height: 22)
    return NSImage(size: size, flipped: false) { rect in
        let cap = NSBezierPath(roundedRect: rect.insetBy(dx: 0.5, dy: 0.5), xRadius: 6, yRadius: 6)
        NSColor(white: dark ? 1 : 0, alpha: dark ? 0.12 : 0.06).setFill()
        cap.fill()
        NSColor(white: dark ? 1 : 0, alpha: dark ? 0.18 : 0.12).setStroke()
        cap.lineWidth = 1
        cap.stroke()
        (label as NSString).draw(at: NSPoint(x: 7, y: (rect.height - textSize.height) / 2), withAttributes: attributes)
        return true
    }
}

struct HelpView: View {
    @Environment(\.colorScheme) private var colorScheme

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 0) {
                HStack(alignment: .top, spacing: 32) {
                    Image(nsImage: NSApp.applicationIconImage)
                        .resizable()
                        .frame(width: 150, height: 150)
                        .accessibilityHidden(true)
                    VStack(alignment: .leading, spacing: 18) {
                        Text(L(HelpContent.title))
                            .font(.system(size: 34, weight: .bold))
                        Text(L(HelpContent.introduction))
                            .font(.title3)
                            .foregroundStyle(.secondary)
                            .lineSpacing(5)
                            .fixedSize(horizontal: false, vertical: true)
                    }
                    .padding(.top, 10)
                }
                .padding(.bottom, 36)

                ForEach(HelpContent.sections, id: \.title) { section in
                    Divider()
                    Text(L(section.title))
                        .font(.title2.weight(.bold))
                        .padding(.top, 28)
                        .padding(.bottom, 14)
                    VStack(alignment: .leading, spacing: 12) {
                        ForEach(section.items, id: \.self) { item in
                            HStack(alignment: .firstTextBaseline, spacing: 12) {
                                Text("•").foregroundStyle(.secondary)
                                paragraph(L(item))
                                    .font(.title3)
                                    .lineSpacing(5)
                                    .fixedSize(horizontal: false, vertical: true)
                            }
                        }
                    }
                    .padding(.bottom, 28)
                }

                Divider()
                // The credits, in the app's own colors: gray, with the link in the text's color.
                HStack(spacing: 6) {
                    Text(L(HelpContent.developers) + ": " + L("Koncz Olivér") + " & Claude")
                    Text("·")
                    Link("konczoliver.com", destination: URL(string: "https://konczoliver.com")!)
                        .foregroundStyle(.primary)
                        .fontWeight(.medium)
                        .pointingHandCursor()
                }
                .font(.body)
                .foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, alignment: .center)
                .padding(.top, 28)
            }
            .textSelection(.enabled)
            .padding(.horizontal, 56)
            .padding(.vertical, 44)
            .frame(maxWidth: 900, alignment: .leading)
            .frame(maxWidth: .infinity)
        }
        .background(Color(nsColor: .textBackgroundColor))
    }

    private func paragraph(_ text: String) -> Text {
        HelpContent.pieces(text).reduce(Text("")) { result, piece in
            switch piece {
            case let .text(string):
                return result + Text(string)
            case let .strong(string):
                return result + Text(string).bold()
            case let .menuItem(string):
                return result + Text(string).foregroundStyle(.secondary)
            case let .key(label):
                return result + Text(Image(nsImage: keyCap(label, dark: colorScheme == .dark))).baselineOffset(-5)
            }
        }
    }
}

private extension View {
    func pointingHandCursor() -> some View {
        onHover { inside in
            if inside { NSCursor.pointingHand.push() } else { NSCursor.pop() }
        }
    }
}

/// One help window for the app, brought forward when asked for again.
@MainActor
enum HelpWindow {
    private(set) static var window: NSWindow?

    static func show() {
        if let window {
            window.makeKeyAndOrderFront(nil)
            return
        }
        let help = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 880, height: 900),
                            styleMask: [.titled, .closable, .miniaturizable, .resizable],
                            backing: .buffered, defer: false)
        help.title = L(HelpContent.title)
        help.isReleasedWhenClosed = false
        help.tabbingMode = .disallowed
        // Inside a plain view: as the window's own content, SwiftUI would replace the smallest size below with none.
        let host = NSHostingView(rootView: HelpView())
        host.sizingOptions = []
        let content = NSView(frame: NSRect(x: 0, y: 0, width: 880, height: 900))
        host.frame = content.bounds
        host.autoresizingMask = [.width, .height]
        content.addSubview(host)
        help.contentView = content
        // Wide enough for the title beside the icon on one line, in every language.
        let smallest = NSSize(width: 720, height: 480)
        help.contentMinSize = smallest
        help.setFrameAutosaveName("ScripterHelp")
        // The size kept from before may be smaller.
        let size = content.frame.size
        if size.width < smallest.width || size.height < smallest.height {
            let top = help.frame.maxY
            help.setContentSize(NSSize(width: max(size.width, smallest.width), height: max(size.height, smallest.height)))
            help.setFrameTopLeftPoint(NSPoint(x: help.frame.minX, y: top))
        }
        if help.frame.origin == .zero { help.center() }
        window = help
        NSApp.activate(ignoringOtherApps: true)
        help.makeKeyAndOrderFront(nil)
    }
}
