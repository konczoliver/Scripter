import AppKit
import CoreText
import PDFKit
import Testing
@testable import ScripterKit

private func kinds(_ source: String, caret: Int? = nil) -> [ElementKind] {
    FountainParser.parse(source, caretLocation: caret).lines.map(\.kind)
}

@Suite struct ParserTests {
    @Test func basicScene() {
        let source = "BELSŐ. LAKÁS - NAPPAL\n\nAnna bejön.\n\nANNA\n(halkan)\nSzia!\n\nVÁGÁS:\n\n.ERDŐ\n\n> KÖZÉP <"
        #expect(kinds(source) == [.sceneHeading, .blank, .action, .blank, .character, .parenthetical, .dialogue,
                                  .blank, .transition, .blank, .sceneHeading, .blank, .centered])
    }

    @Test func hungarianSentencesAreNotHeadings() {
        #expect(kinds("Int a kezével.\n\nBelső ajtó nyílik.\n\nKül. ház\n\nKÜLSŐ KERT") ==
            [.action, .blank, .action, .blank, .sceneHeading, .blank, .sceneHeading])
    }

    @Test func accentedCapitalsMakeACue() {
        let play = FountainParser.parse("\nŐRÜLT ÉVA (O.S.)\nHelló")
        #expect(play.lines[1].kind == .character)
        #expect(play.characters.first?.name == "ŐRÜLT ÉVA")
    }

    @Test func capsWithoutFollowingLineIsAction() {
        #expect(kinds("BUMM!\n\nCsend.") == [.action, .blank, .action])
    }

    @Test func caretLineUnderCueIsDialogue() {
        let source = "ANNA\n\n\nKésőbb."
        #expect(kinds(source, caret: 5) == [.character, .dialogue, .blank, .action])
        #expect(kinds(source, caret: 0) == [.action, .blank, .blank, .action])
        // The caret in the empty line after a speech leaves what follows as it was.
        #expect(kinds("ANNA\nSzia.\n\nKimegy.\n\nBENCE\nVárj!", caret: 11) == [.character, .dialogue, .dialogue, .action, .blank, .character, .dialogue])
    }

    @Test func notesAndBoneyardAreHidden() {
        let play = FountainParser.parse("Bemegy [[fontos]] a házba.\n\n/* törölt\nrész */\n\nKijön.")
        #expect(play.lines[0].body == "Bemegy  a házba.")
        #expect(play.lines[2].kind == .comment)
        #expect(play.lines[3].kind == .comment)
        #expect(play.lines[5].kind == .action)
    }

    @Test func occurrencesFindSuffixedNamesButNotLongerOnes() {
        let source = "BELSŐ. HÁZ #5#\n\nANNA\n(halkan)\nSzia Bence!\n\nBENCE\nAnnát látom, és **Annának** adom.\n\nANNAMÁRIA\nÉn is.\n\nHanna jön."
        let play = FountainParser.parse(source)
        let hits = play.occurrences(of: "ANNA")
        #expect(hits.map(\.match) == ["ANNA", "Annát", "Annának"])
        #expect(hits[0].after == ": Szia Bence!")
        #expect(hits[0].sceneLabel == "5")
        #expect(hits[2].before == "Annát látom, és ")
        #expect(hits[2].after == " adom.")
        #expect((source as NSString).substring(with: hits[1].range) == "Annát")
        #expect(play.occurrences(of: "BENCE").map(\.match) == ["Bence", "BENCE"])
    }

    @Test func textSearchIgnoresCaseButNotAccents() {
        let play = FountainParser.parse("Title: Kar\n\nA kar és a kár. KAR!")
        let hits = play.occurrences(matching: "kar")
        #expect(hits.map(\.match) == ["Kar", "kar", "KAR"])
        #expect(play.occurrences(matching: "").isEmpty)
    }

    @Test func emphasis() {
        let styled = Emphasis.styled("a **b** *c* _d_ ***e*** \\*f\\*")
        #expect(styled.string == "a b c d e *f*")
        let index = { (ch: Character) in styled.characters.firstIndex(of: ch)! }
        #expect(styled.styles[index("b")] == .bold)
        #expect(styled.styles[index("c")] == .italic)
        #expect(styled.styles[index("d")] == .underline)
        #expect(styled.styles[index("e")] == [.bold, .italic])
        #expect(styled.styles[index("f")] == [])
    }

    @Test func countsCharactersWithoutSpacesOrMarkup() {
        let play = FountainParser.parse("Title: Nem számít\n\n# Szakasz\n\nAz **ég** kék.\n\n= Ez sem\n\nANNA\nSzia!\n\n[[Megjegyzés]]")
        #expect(play.characterCount == "Azégkék.".count + "ANNA".count + "Szia!".count)
        #expect(play.wordCount == 5)
    }

    @Test func sceneNumbersAndOutline() {
        let play = FountainParser.parse("BELSŐ. HÁZ #12#\n\n= Összefoglaló\n\nKÜLSŐ. KERT\n\nANNA\nHelló világ\n\nBÉLA\nSzia\n\nANNA\nMég egy")
        #expect(play.scenes.map(\.label) == ["12", "2"])
        #expect(play.scenes[0].heading == "BELSŐ. HÁZ")
        #expect(play.scenes[0].synopsis == "Összefoglaló")
        #expect(play.characters.map(\.name) == ["ANNA", "BÉLA"])
        #expect(play.characters[0].speeches == 2)
        #expect(play.characters[0].words == 4)
    }

    @Test func titlePageRoundTrip() {
        var page = TitlePage()
        page.title = "Cím"
        page.author = "Szerző"
        page.contact = "egy\nkettő"
        let text = page.applied(to: "BELSŐ. HÁZ\n\nAkció.")
        #expect(TitlePage.parse(text) == page)
        #expect(kinds(text).prefix(4) == [.titlePage, .titlePage, .titlePage, .titlePage])
        var changed = TitlePage.parse(text)
        changed.title = "Új"
        #expect(changed.applied(to: text).hasSuffix("\n\nBELSŐ. HÁZ\n\nAkció."))
        #expect(TitlePage().applied(to: text) == "BELSŐ. HÁZ\n\nAkció.")
    }
}

@Suite struct EditingTests {
    private func run(_ edit: TextEdit?, on source: String) -> (String, Int)? {
        guard let edit else { return nil }
        return ((source as NSString).replacingCharacters(in: edit.range, with: edit.replacement), edit.caret)
    }

    @Test func enterAfterHeadingUppercasesAndSeparates() {
        let source = "belső. ház"
        let result = run(FountainEditing.enter(in: source, caret: 10), on: source)
        #expect(result?.0 == "BELSŐ. HÁZ\n\n")
        #expect(result?.1 == 12)
    }

    @Test func anEmptyLineBecomesAHeadingWithoutAPrefix() throws {
        let source = "Akció.\n\n"
        let character = try #require(run(FountainEditing.cycle(in: source, caret: 8), on: source))
        let heading = try #require(run(FountainEditing.cycle(in: character.0, caret: character.1), on: character.0))
        #expect(heading.0 == "Akció.\n\n." && heading.1 == 9)
        let play = FountainParser.parse(heading.0, caretLocation: heading.1)
        #expect(play.lines.last?.kind == .sceneHeading)
        let empty = "Akció.\n\n"
        #expect(run(FountainEditing.convert(in: empty, caret: 8, to: .sceneHeading), on: empty)?.0 == "Akció.\n\n.")
    }

    @Test func enterDropsTheDotOnceTheHeadingHasAPrefix() {
        #expect(run(FountainEditing.enter(in: ".belső. ház", caret: 11), on: ".belső. ház")?.0 == "BELSŐ. HÁZ\n\n")
        #expect(run(FountainEditing.enter(in: ".ház", caret: 4), on: ".ház")?.0 == ".HÁZ\n\n")
        #expect(run(FountainEditing.enter(in: ".", caret: 1), on: ".")?.0 == "")
        // What stands after the heading stays with it.
        let numbered = ".int. house #12# [[n]]"
        #expect(run(FountainEditing.enter(in: numbered, caret: 22), on: numbered)?.0 == "INT. HOUSE #12# [[N]]\n\n")
    }

    @Test func enterAfterCapsGoesToDialogue() throws {
        let source = "Akció.\n\nANNA"
        let result = try #require(run(FountainEditing.enter(in: source, caret: 12), on: source))
        #expect(result.0 == "Akció.\n\nANNA\n")
        #expect(FountainParser.parse(result.0, caretLocation: result.1).lines.last?.kind == .dialogue)
    }

    @Test func enterStripsCueMarker() {
        let source = "@ANNA"
        #expect(run(FountainEditing.enter(in: source, caret: 5), on: source)?.0 == "ANNA\n")
    }

    @Test func enterKeepsParagraphApartFromNextText() {
        let source = "Egy.\nKettő."
        let result = run(FountainEditing.enter(in: source, caret: 4), on: source)
        #expect(result?.0 == "Egy.\n\n\n\nKettő.")
        #expect(result?.1 == 6)
    }

    @Test func enterBeforeClosingParenKeepsItOnTheLine() {
        let source = "ANNA\n(halkan)"
        let result = run(FountainEditing.enter(in: source, caret: 12), on: source)
        #expect(result?.0 == "ANNA\n(halkan)\n")
        #expect(result?.1 == 14)
    }

    @Test func enterInsideParenDoesNotSplitIt() {
        let source = "ANNA\n(halkan)"
        #expect(run(FountainEditing.enter(in: source, caret: 8), on: source)?.0 == "ANNA\n(halkan)\n")
    }

    @Test func enterInParenMovesToExistingDialogue() throws {
        let source = "ANNA\n(halkan)\nSzia!\n\nCsend."
        for caret in [6, 12, 13] {
            let result = try #require(run(FountainEditing.enter(in: source, caret: caret), on: source))
            #expect(result.0 == source)
            #expect(result.1 == 14)
        }
    }

    @Test func enterClosesUnfinishedParen() {
        let source = "ANNA\n(halkan\nSzia!"
        let result = run(FountainEditing.enter(in: source, caret: 12), on: source)
        #expect(result?.0 == "ANNA\n(halkan)\nSzia!")
        #expect(result?.1 == 14)
    }

    @Test func enterInEmptyParenRemovesIt() {
        let alone = "ANNA\n()"
        #expect(run(FountainEditing.enter(in: alone, caret: 6), on: alone)?.0 == "ANNA\n")
        let withSpeech = "ANNA\n()\nSzia!"
        let result = run(FountainEditing.enter(in: withSpeech, caret: 6), on: withSpeech)
        #expect(result?.0 == "ANNA\nSzia!")
        #expect(result?.1 == 5)
    }

    @Test func tabCyclesEmptyLine() throws {
        var source = "Akció.\n\n"
        var caret = 8
        var seen = [ElementKind]()
        for _ in 0..<4 {
            let edit = try #require(FountainEditing.cycle(in: source, caret: caret))
            (source, caret) = try #require(run(edit, on: source))
            let play = FountainParser.parse(source, caretLocation: caret)
            seen.append(play.lines[play.lineIndex(at: caret)].kind)
        }
        #expect(seen == [.character, .sceneHeading, .transition, .blank])
        #expect(source == "Akció.\n\n")
    }

    @Test func tabTogglesParenthetical() throws {
        let source = "ANNA\n"
        let result = try #require(run(FountainEditing.cycle(in: source, caret: 5), on: source))
        #expect(result.0 == "ANNA\n()")
        #expect(result.1 == 6)
        let back = try #require(run(FountainEditing.cycle(in: result.0, caret: result.1), on: result.0))
        #expect(back.0 == "ANNA\n")
    }
}

@Suite struct PaginationTests {
    private func text(of page: Page) -> [String] {
        page.slots.compactMap { $0?.text.string }
    }

    @Test func wrapRespectsWidthAndWords() {
        let lines = Paginator.wrap(StyledText("alma körte szilva barack"), width: 11)
        #expect(lines.map(\.string) == ["alma körte", "szilva", "barack"])
        #expect(Paginator.wrap(StyledText("abcdefgh"), width: 3).map(\.string) == ["abc", "def", "gh"])
    }

    @Test func columnsMatchFormat() {
        let play = FountainParser.parse("ANNA\nSzia\n\nVÁGÁS:\n\n.ERDŐ\n\nAkció")
        let page = try! #require(Paginator.paginate(play, format: .a4).first)
        let lines = page.slots.compactMap { $0 }
        #expect(lines[0].column == 22)
        #expect(lines[1].column == 10)
        let transition = lines[2]
        #expect(transition.column + transition.text.count == PageFormat.a4.columns)
    }

    @Test func noPageOverflowsAndNumbersAreRight() {
        let scene = "BELSŐ. SZOBA\n\nEgy kicsit hosszabb cselekményleírás, ami több sorba is átnyúlik a papíron, hogy legyen mit tördelni.\n\nANNA\nEz egy hosszú replika, ami szintén több sorra tördelődik majd a keskeny párbeszéd-hasábban, így ki tudjuk próbálni.\n\n"
        let play = FountainParser.parse(String(repeating: scene, count: 60))
        let pages = Paginator.paginate(play, format: .a4)
        #expect(pages.count > 3)
        for (i, page) in pages.enumerated() {
            #expect(page.slots.count <= PageFormat.a4.linesPerPage)
            #expect(page.number == (i == 0 ? nil : i + 1))
            // A heading is never the last thing on a page.
            let last = page.slots.compactMap { $0 }.last
            #expect(last?.text.string.hasPrefix("BELSŐ.") != true)
        }
    }

    @Test func longDialogueSplitsWithMoreAndContinued() {
        let speech = (0..<120).map { "Ez a \($0). sor." }.joined(separator: "\n")
        let pages = Paginator.paginate(FountainParser.parse("ANNA\n" + speech), format: .a4)
        #expect(pages.count == 3)
        #expect(text(of: pages[0]).last == Paginator.moreLabel)
        #expect(text(of: pages[1]).first == "ANNA" + Paginator.continuedLabel)
        let all = pages.flatMap { text(of: $0) }.filter { $0.hasPrefix("Ez a") }
        #expect(all.count == 120)
    }

    @Test func scenePositionPointsAtTheHeading() throws {
        let scene = "BELSŐ. SZOBA\n\nCselekmény.\n\n"
        let play = FountainParser.parse("Title: Film\n\n" + String(repeating: scene, count: 40))
        let pages = Paginator.paginate(play, format: .a4)
        let first = try #require(Paginator.position(ofSceneAt: play.scenes[0].location, in: pages, format: .a4))
        #expect(first.page == 1)
        let last = try #require(Paginator.position(ofSceneAt: play.scenes[39].location, in: pages, format: .a4))
        #expect(last.page > 1)
    }

    @MainActor @Test func previewKeepsZoomAcrossReloadAndResize() {
        let controller = PDFPreviewController()
        let data = { (text: String) in PDFRenderer.render(FountainParser.parse(text), format: .a4) }
        controller.view.frame = NSRect(x: 0, y: 0, width: 800, height: 600)
        controller.show(data("Egy."))
        #expect(controller.view.fitsWidth)
        let fitted = controller.view.scaleFactor
        controller.view.setFrameSize(NSSize(width: 1000, height: 600))
        #expect(controller.view.scaleFactor > fitted)
        controller.view.scaleFactor = 2
        #expect(!controller.view.fitsWidth)
        controller.view.setFrameSize(NSSize(width: 700, height: 600))
        #expect(abs(controller.view.scaleFactor - 2) < 0.01)
        controller.show(data("Kettő."))
        #expect(abs(controller.view.scaleFactor - 2) < 0.01)
        controller.zoom(in: true)
        #expect(abs(controller.view.scaleFactor - 2.5) < 0.01)
        controller.zoomToFit()
        #expect(controller.view.fitsWidth)
    }

    @MainActor @Test func pinchKeepsThePointUnderTheFingers() throws {
        let controller = PDFPreviewController()
        controller.view.frame = NSRect(x: 0, y: 0, width: 800, height: 600)
        controller.show(PDFRenderer.render(FountainParser.parse("Egy."), format: .a4))
        let before = controller.view.scaleFactor
        controller.view.pinch(by: 0.5, at: NSPoint(x: 400, y: 300))
        #expect(abs(controller.view.scaleFactor - before * 1.5) < 0.01)
        #expect(!controller.view.fitsWidth)
        controller.view.pinch(by: 100, at: NSPoint(x: 400, y: 300))
        #expect(controller.view.scaleFactor == controller.view.maxScaleFactor)
    }

    @MainActor @Test func smartZoomTogglesBetweenFitAndZoomedIn() {
        let controller = PDFPreviewController()
        controller.view.frame = NSRect(x: 0, y: 0, width: 800, height: 600)
        controller.show(PDFRenderer.render(FountainParser.parse("Egy."), format: .a4))
        let fitted = controller.view.scaleFactor
        let point = NSPoint(x: 400, y: 300)
        controller.view.smartZoom(at: point, animated: false)
        #expect(abs(controller.view.scaleFactor - fitted * 2) < 0.01)
        #expect(!controller.view.fitsWidth)
        controller.view.smartZoom(at: point, animated: false)
        #expect(controller.view.fitsWidth)
        #expect(abs(controller.view.scaleFactor - fitted) < 0.01)
        controller.view.scaleFactor = 1.7
        controller.view.smartZoom(at: point, animated: false)
        #expect(controller.view.fitsWidth)
        #expect(abs(controller.view.scaleFactor - fitted) < 0.01)
    }

    @Test func forcedPageBreak() {
        let pages = Paginator.paginate(FountainParser.parse("Egy.\n\n===\n\nKettő."), format: .a4)
        #expect(pages.count == 2)
    }

    @Test func titlePageIsSeparateAndUnnumbered() {
        let pages = Paginator.paginate(FountainParser.parse("Title: A film\nAuthor: Én\n\nAkció."), format: .a4)
        #expect(pages.count == 2)
        #expect(pages[0].number == nil)
        #expect(text(of: pages[0]).contains("A FILM"))
        #expect(pages[1].number == nil)
    }

    @Test func pdfContainsHungarianText() throws {
        let data = PDFRenderer.render(FountainParser.parse("Title: Tűzőgép\n\nKÜLSŐ. ŐRSÉG\n\nÁrvíztűrő tükörfúrógép **vastag**.\n\nÉVA\nŐszintén, ő ű!"),
                                      format: .a4, title: "Tűzőgép")
        let pdf = try #require(PDFDocument(data: data))
        #expect(pdf.pageCount == 2)
        let body = try #require(pdf.page(at: 1)?.string)
        #expect(body.contains("KÜLSŐ. ŐRSÉG"))
        #expect(body.contains("Árvíztűrő tükörfúrógép"))
        #expect(body.contains("Őszintén, ő ű!"))
        #expect(!body.contains("**"))
    }

    @Test func courierNewHasHungarianGlyphs() {
        for name in ["CourierNewPSMT", "CourierNewPS-BoldMT", "CourierNewPS-ItalicMT", "CourierNewPS-BoldItalicMT"] {
            let font = CTFontCreateWithName(name as CFString, 12, nil)
            #expect(CTFontCopyPostScriptName(font) as String == name)
            let utf16 = Array("őŐűŰáéíóöúü".utf16)
            var glyphs = [CGGlyph](repeating: 0, count: utf16.count)
            #expect(CTFontGetGlyphsForCharacters(font, utf16, &glyphs, utf16.count))
        }
    }
}

/// Drives a real NSTextView the way key presses do.
@MainActor
@Suite struct EditorTests {
    @MainActor final class Harness {
        let controller = EditorController()
        let undo = UndoManager()
        var saved = ""
        init(_ text: String = "") {
            undo.groupsByEvent = false
            controller.undoManagerProvider = { [undo] in undo }
            controller.onTextChange = { [unowned self] in self.saved = $0 }
            controller.load(text)
            controller.textView.frame = NSRect(x: 0, y: 0, width: 800, height: 600)
        }
        var view: ScriptTextView { controller.textView }
        /// There is no event loop here to open undo groups, so each key press gets its own.
        func press(_ action: () -> Void) {
            undo.beginUndoGrouping()
            action()
            undo.endUndoGrouping()
        }
        func type(_ text: String) {
            for ch in text { press { view.insertText(String(ch), replacementRange: view.selectedRange()) } }
        }
        func enter() { press { view.doCommand(by: #selector(NSResponder.insertNewline(_:))) } }
        func tab() { press { view.doCommand(by: #selector(NSResponder.insertTab(_:))) } }
    }

    @Test func writesAWholeSceneWithTheKeyboard() {
        let h = Harness()
        h.type("belső. ház")
        h.enter()
        h.type("Anna bejön.")
        h.enter()
        h.type("ANNA")
        h.enter()
        h.type("Szia!")
        h.enter()
        #expect(h.view.string == "BELSŐ. HÁZ\n\nAnna bejön.\n\nANNA\nSzia!\n\n")
        #expect(h.saved == h.view.string)
        let parsedKinds = h.controller.parsed.lines.map(\.kind)
        #expect(parsedKinds == [.sceneHeading, .blank, .action, .blank, .character, .dialogue, .blank, .blank])
    }

    @Test func tabThenTypeUppercasesCue() {
        let h = Harness()
        h.tab()
        #expect(h.view.string == "@")
        h.type("éva")
        h.enter()
        h.type("Helló")
        #expect(h.view.string == "ÉVA\nHelló")
        #expect(h.controller.currentKind == .dialogue)
    }

    @Test func parentheticalWrittenWithTabStaysClosed() {
        let h = Harness("ANNA\n")
        h.view.setSelectedRange(NSRange(location: 5, length: 0))
        h.tab()
        h.type("halkan")
        h.enter()
        h.type("Szia!")
        #expect(h.view.string == "ANNA\n(halkan)\nSzia!")
        #expect(h.controller.parsed.lines.map(\.kind) == [.character, .parenthetical, .dialogue])
    }

    @Test func editingExistingParentheticalKeepsDialogueAttached() {
        let h = Harness("ANNA\n(halkan)\nSzia!\n")
        h.view.setSelectedRange(NSRange(location: 12, length: 0))
        h.type(", dühösen")
        h.enter()
        #expect(h.view.string == "ANNA\n(halkan, dühösen)\nSzia!\n")
        #expect(h.view.selectedRange().location == 23)
        #expect(h.controller.currentKind == .dialogue)
        #expect(h.controller.parsed.lines.map(\.kind).prefix(3) == [.character, .parenthetical, .dialogue])
    }

    @Test func movingOutOfParenthesisRegistersNoEdit() {
        let h = Harness("ANNA\n(halkan)\nSzia!")
        h.view.setSelectedRange(NSRange(location: 12, length: 0))
        h.enter()
        #expect(h.view.selectedRange().location == 14)
        #expect(h.saved.isEmpty)
    }

    @Test func characterSelectionStepsAndWraps() throws {
        let h = Harness("ANNA\nSzia.\n\nBENCE\nÜdv, Anna!\n")
        h.controller.selectCharacter("ANNA")
        #expect(h.controller.occurrences.count == 2)
        #expect(h.controller.currentOccurrence == 0)
        #expect(h.view.selectedRange() == NSRange(location: 4, length: 0))
        h.controller.findNext(forward: true)
        #expect(h.controller.currentOccurrence == 1)
        h.controller.findNext(forward: true)
        #expect(h.controller.currentOccurrence == 0)
        h.controller.stepOccurrence(by: -1)
        #expect(h.controller.currentOccurrence == 1)
        let attribute = h.view.layoutManager?.temporaryAttribute(.backgroundColor, atCharacterIndex: 0, effectiveRange: nil)
        #expect(attribute != nil)
        h.press { h.view.doCommand(by: #selector(NSResponder.cancelOperation(_:))) }
        #expect(h.controller.selectedCharacter == nil)
        #expect(h.view.selectedRange().length == 0)
        #expect(h.view.layoutManager?.temporaryAttribute(.backgroundColor, atCharacterIndex: 0, effectiveRange: nil) == nil)
    }

    @Test func occurrencesFollowEdits() {
        let h = Harness("ANNA\nSzia.\n\nÜdv, Anna!\n")
        h.controller.selectCharacter("ANNA")
        h.view.setSelectedRange(NSRange(location: 0, length: 0))
        h.type("Nyitás.\n\n")
        h.controller.updateOutline()
        #expect(h.controller.occurrences.map { ($0.range.location) } == [9, 26])
    }

    @Test func searchStartsAtTheCaretAndClearsWhenEmpty() {
        let h = Harness("Alma egy.\n\nAlma kettő.")
        h.view.setSelectedRange(NSRange(location: 5, length: 0))
        h.controller.search("alma")
        #expect(h.controller.occurrences.count == 2)
        #expect(h.controller.currentOccurrence == 1)
        h.controller.search("")
        #expect(h.controller.searchQuery == nil)
        #expect(h.controller.occurrences.isEmpty)
        h.controller.search("nincs ilyen")
        #expect(h.controller.currentOccurrence == nil)
        h.controller.selectCharacter("ALMA")
        #expect(h.controller.searchQuery == nil)
    }

    @Test func revealPutsTheSceneAtTheTopWithoutSelecting() throws {
        let scene = "BELSŐ. SZOBA\n\nCselekmény.\n\n"
        let h = Harness(String(repeating: scene, count: 80))
        h.controller.scrollView.frame = NSRect(x: 0, y: 0, width: 800, height: 300)
        h.view.frame = NSRect(x: 0, y: 0, width: 800, height: 300)
        h.view.sizeToFit()
        h.controller.updateOutline()
        let target = h.controller.scenes[40]
        h.controller.reveal(scene: target)
        #expect(h.view.selectedRange() == NSRange(location: target.location, length: 0))
        #expect(h.controller.scrollView.contentView.bounds.origin.y > 300)
    }

    @Test func replacingAllKeepsFormattingEvenWhereLinesAreUnchanged() {
        let h = Harness("Title: Régi\n\nANNA\nSzia!")
        func indent() -> CGFloat {
            let location = (h.view.string as NSString).range(of: "Szia").location
            return (h.view.textStorage?.attribute(.paragraphStyle, at: location, effectiveRange: nil) as? NSParagraphStyle)?.headIndent ?? 0
        }
        #expect(indent() > 0)
        h.press { h.controller.replaceAll(with: "Title: Új\n\nANNA\nSzia!") }
        #expect(indent() > 0)
        h.undo.undo()
        #expect(h.view.string.hasPrefix("Title: Régi"))
        #expect(indent() > 0)
        h.undo.redo()
        #expect(indent() > 0)
    }

    @Test func dialogueIndentIsApplied() {
        let h = Harness("ANNA\nSzia")
        let storage = h.view.textStorage!
        let style = storage.attribute(.paragraphStyle, at: 6, effectiveRange: nil) as! NSParagraphStyle
        #expect(style.headIndent > 0)
        let cueStyle = storage.attribute(.paragraphStyle, at: 0, effectiveRange: nil) as! NSParagraphStyle
        #expect(cueStyle.headIndent > style.headIndent)
    }

    @Test func completesKnownCharacterName() {
        let h = Harness("ANNAMÁRIA\nSzia.\n\n")
        h.view.setSelectedRange(NSRange(location: (h.view.string as NSString).length, length: 0))
        h.type("AN")
        #expect(h.view.string.hasSuffix("ANNAMÁRIA"))
        #expect(h.view.selectedRange().length == 7)
        h.enter()
        #expect(h.view.string == "ANNAMÁRIA\nSzia.\n\nANNAMÁRIA\n")
    }

    @Test func typingOverCompletionReplacesIt() {
        let h = Harness("ANNA\nSzia.\n\n")
        h.view.setSelectedRange(NSRange(location: (h.view.string as NSString).length, length: 0))
        h.type("ANT")
        #expect(h.view.string.hasSuffix("\n\nANT"))
    }

    @Test func undoRestoresTextAndStyling() {
        let h = Harness("Akció.\n\n")
        h.view.setSelectedRange(NSRange(location: 8, length: 0))
        h.tab()
        #expect(h.view.string == "Akció.\n\n@")
        h.undo.undo()
        #expect(h.view.string == "Akció.\n\n")
        #expect(h.saved == "Akció.\n\n")
    }

    @Test func pasteNormalizesLineEndings() {
        let h = Harness()
        h.press { h.view.insertText("Egy.\r\n\r\nKettő.", replacementRange: h.view.selectedRange()) }
        #expect(h.view.string == "Egy.\n\nKettő.")
    }

    @Test func scenesAndStatsUpdate() {
        let h = Harness("BELSŐ. HÁZ\n\nANNA\nSzia\n\nKÜLSŐ. KERT")
        h.controller.updateOutline()
        #expect(h.controller.scenes.count == 2)
        #expect(h.controller.characters.map(\.name) == ["ANNA"])
        #expect(h.controller.stats.scenes == 2)
        #expect(h.controller.stats.pages == 1)
    }

    @Test func titlePageReplaceIsUndoable() {
        let h = Harness("Akció.")
        var page = TitlePage()
        page.title = "Cím"
        h.press { h.controller.replaceAll(with: page.applied(to: h.controller.text)) }
        #expect(h.view.string == "Title: Cím\n\nAkció.")
        h.undo.undo()
        #expect(h.view.string == "Akció.")
    }

    @Test func largeScriptStaysFast() {
        let scene = "BELSŐ. SZOBA - NAPPAL\n\nHosszabb cselekményleírás, több szóval.\n\nANNA\nEgy replika, ami elég hosszú.\n\n"
        let h = Harness(String(repeating: scene, count: 1500))
        h.view.setSelectedRange(NSRange(location: (h.view.string as NSString).length, length: 0))
        let start = Date()
        h.type("Gépelés.")
        let perKey = Date().timeIntervalSince(start) / 8
        print("ms/key, 1500 scenes:", perKey * 1000)
        #expect(perKey < 0.1)
    }
}

@Suite struct ThemeTests {
    /// The chip in the appearance menu has to show the paper and the text the theme really has.
    @MainActor @Test func swatchesShowTheColorsOfTheirMode() {
        func pixel(_ color: NSColor) -> [Int] {
            let c = color.usingColorSpace(.sRGB)!
            return [c.redComponent, c.greenComponent, c.blueComponent].map { Int(($0 * 255).rounded()) }
        }
        func hex(_ value: UInt32) -> [Int] { [Int(value >> 16 & 0xFF), Int(value >> 8 & 0xFF), Int(value & 0xFF)] }
        for theme in EditorTheme.all {
            for (name, palette) in [(NSAppearance.Name.aqua, theme.light), (.darkAqua, theme.dark)] {
                let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 32, pixelsHigh: 32, bitsPerSample: 8, samplesPerPixel: 4,
                                           hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
                NSAppearance(named: name)!.performAsCurrentDrawingAppearance {
                    NSGraphicsContext.saveGraphicsState()
                    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
                    theme.swatch.draw(in: NSRect(x: 0, y: 0, width: 32, height: 32))
                    NSGraphicsContext.restoreGraphicsState()
                }
                let dot = pixel(rep.colorAt(x: 16, y: 16)!), chip = pixel(rep.colorAt(x: 6, y: 16)!)
                let close = { (a: [Int], b: [Int]) in zip(a, b).allSatisfy { abs($0 - $1) <= 3 } }
                #expect(close(dot, hex(palette.text)), "\(theme.id) \(name.rawValue) dot \(dot)")
                #expect(close(chip, hex(palette.paper)), "\(theme.id) \(name.rawValue) chip \(chip)")
            }
        }
    }

    @Test func everyThemeIsReadableInBothModes() {
        for theme in EditorTheme.all {
            for palette in [theme.light, theme.dark] {
                for ink in [palette.text, palette.heading, palette.character, palette.dialogue] {
                    #expect(EditorTheme.contrast(ink, palette.paper) >= 4.5, "\(theme.name) \(String(ink, radix: 16))")
                }
                for ink in [palette.parenthetical, palette.transition, palette.section, palette.synopsis, palette.note] {
                    #expect(EditorTheme.contrast(ink, palette.paper) >= 3, "\(theme.name) \(String(ink, radix: 16))")
                }
            }
        }
    }

    @Test func themesAreDistinct() {
        #expect(Set(EditorTheme.all.map(\.id)).count == EditorTheme.all.count)
        #expect(Set(EditorTheme.all.map(\.light.paper)).count >= EditorTheme.all.count - 1)
        #expect(Set(EditorTheme.all.map(\.dark.paper)).count == EditorTheme.all.count)
    }

    @Test func classicKeepsThePlainWhiteLook() {
        #expect(EditorTheme.classic.light.paper == 0xFFFFFF)
        #expect(EditorTheme.classic.light.desk == EditorTheme.classic.light.paper)
        #expect(EditorTheme.named("nincs ilyen").id == "classic")
        #expect(EditorTheme.all.first?.id == "classic")
    }

    @MainActor @Test func applyingAThemeRecolorsWithoutTouchingText() {
        let controller = EditorController()
        controller.load("BELSŐ. HÁZ\n\nANNA\nSzia!")
        let before = controller.text
        let cream = EditorTheme.named("cream")
        controller.setTheme(cream)
        #expect(controller.text == before)
        let color = controller.textView.textStorage?.attribute(.foregroundColor, at: 12, effectiveRange: nil) as? NSColor
        func rgb(_ color: NSColor?) -> NSColor? {
            var resolved: NSColor?
            NSAppearance(named: .aqua)?.performAsCurrentDrawingAppearance { resolved = color?.usingColorSpace(.sRGB) }
            return resolved
        }
        #expect(rgb(color) == rgb(cream.character))
    }
}

@Suite struct SnapshotArchiveTests {
    private func sample(_ name: String, _ text: String) -> ScriptSnapshot {
        ScriptSnapshot(name: name, text: text, date: Date(timeIntervalSince1970: 1_800_000_000))
    }

    @Test func noSnapshotsLeavesTheFileUntouched() {
        for body in ["", "Akció.", "Akció.\n\n", "/* sima megjegyzés */\n"] {
            #expect(SnapshotArchive.join(body: body, snapshots: []) == body)
            #expect(SnapshotArchive.split(body).body == body)
        }
    }

    @Test func roundTripKeepsBodyExactly() {
        let snapshots = [sample("Ő/ű *név*", "BELSŐ. HÁZ\n\nÁrvíztűrő."), sample("Második", "")]
        for body in ["", "Akció.", "Akció.\n", "Akció.\n\n\n", "\n\nAkció."] {
            let parts = SnapshotArchive.split(SnapshotArchive.join(body: body, snapshots: snapshots))
            #expect(parts.body == body)
            #expect(parts.snapshots == snapshots)
        }
    }

    @Test func scriptWithBoneyardCannotBreakTheBlock() {
        let tricky = "Szöveg /* megjegyzés */ és */ meg /* scripter:snapshot hamis"
        let file = SnapshotArchive.join(body: tricky, snapshots: [sample("A", tricky)])
        let parts = SnapshotArchive.split(file)
        #expect(parts.body == tricky)
        #expect(parts.snapshots.first?.text == tricky)
    }

    @Test func otherProgramsSeeOnlyAComment() {
        let file = SnapshotArchive.join(body: "Akció.", snapshots: [sample("A", "BELSŐ. TITKOS\n\nANNA\nSzia")])
        let play = FountainParser.parse(file)
        #expect(play.scenes.isEmpty)
        #expect(play.characters.isEmpty)
        #expect(play.lines.filter { $0.kind == .comment }.count > 0)
        #expect(Paginator.paginate(play, format: .a4).count == 1)
    }

    @Test func finalNewlineFromAnotherEditorIsDropped() {
        let file = SnapshotArchive.join(body: "Akció.", snapshots: [sample("A", "x")]) + "\n"
        #expect(SnapshotArchive.split(file).body == "Akció.")
    }

    @Test func textAddedAfterTheBlockSurvives() {
        let file = SnapshotArchive.join(body: "Akció.", snapshots: [sample("A", "x")]) + "\n\nÚj sor."
        let parts = SnapshotArchive.split(file)
        #expect(parts.body == "Akció.\n\nÚj sor.")
        #expect(parts.snapshots.count == 1)
    }

    @Test func damagedBlockStaysVisibleInTheText() {
        let good = SnapshotArchive.join(body: "Akció.", snapshots: [sample("A", "x")])
        let damaged = "Akció.\n\n/* scripter:snapshot\nAAAA\n*/"
        #expect(SnapshotArchive.split(damaged).body == damaged)
        #expect(SnapshotArchive.split(damaged).snapshots.isEmpty)
        #expect(SnapshotArchive.split(good + "\n\n/* scripter:snapshot\nAAAA\n*/").snapshots.count == 1)
    }

    @Test func libraryOperations() {
        let library = SnapshotLibrary()
        #expect(library.nextDefaultName == "1. változat")
        let first = library.add(name: "A", text: "egy")
        library.add(name: "B", text: "kettő")
        #expect(library.items.map(\.name) == ["B", "A"])
        #expect(library.version(withText: "egy") != nil)
        library.rename(first.id, to: "C")
        #expect(library.items.last?.name == "C")
        library.delete(first.id)
        #expect(library.items.map(\.name) == ["B"])
        #expect(library.nextDefaultName == "2. változat")
    }

    @MainActor @Test func viewerIsReadOnlyAndCopiesSelection() {
        let viewer = SnapshotViewer()
        viewer.textView.frame = NSRect(x: 0, y: 0, width: 800, height: 600)
        viewer.show("ANNA\nSzia!\n\nAkció.")
        #expect(!viewer.textView.isEditable)
        #expect(!viewer.hasSelection)
        let style = viewer.textView.textStorage?.attribute(.paragraphStyle, at: 6, effectiveRange: nil) as? NSParagraphStyle
        #expect((style?.headIndent ?? 0) > 0)
        viewer.textView.setSelectedRange(NSRange(location: 5, length: 5))
        #expect(viewer.hasSelection)
        #expect(viewer.selectedText == "Szia!")
    }

    @MainActor @Test func insertAtCaretIsUndoable() {
        let controller = EditorController()
        let undo = UndoManager()
        undo.groupsByEvent = false
        controller.undoManagerProvider = { undo }
        controller.load("Eleje. Vége.")
        controller.textView.setSelectedRange(NSRange(location: 7, length: 0))
        undo.beginUndoGrouping()
        controller.insertAtCaret("Közepe. ")
        undo.endUndoGrouping()
        #expect(controller.text == "Eleje. Közepe. Vége.")
        undo.undo()
        #expect(controller.text == "Eleje. Vége.")
    }
}

@Suite struct DocumentTests {
    @Test func quickLookPreviewIsPaginatedAndHidesSnapshots() throws {
        let body = "Title: Tűz\n\nBELSŐ. HÁZ\n\nANNA\nŐszintén, ő ű!"
        let file = SnapshotArchive.join(body: body, snapshots: [ScriptSnapshot(name: "Titok", text: "KÜLSŐ. TITKOS HELY")])
        let pdf = try #require(PDFDocument(data: ScreenplayDocument.previewPDF(fileData: Data(file.utf8), format: .a4)))
        #expect(pdf.pageCount == 2)
        let page = try #require(pdf.page(at: 1)?.string)
        #expect(page.contains("BELSŐ. HÁZ"))
        #expect(page.contains("Őszintén, ő ű!"))
        #expect(pdf.string?.contains("TITKOS") == false)
        #expect(pdf.string?.contains("scripter:snapshot") == false)
    }

    @Test func decodesLegacyEncodingAndLineEndings() {
        let data = "Tűz\r\nŐrség".data(using: .windowsCP1250)!
        #expect(ScreenplayDocument.decode(data) == "Tűz\nŐrség")
        #expect(ScreenplayDocument.decode(Data("\u{FEFF}Alma".utf8)) == "Alma")
    }

    /// The sample shows everything there is: each kind of line, emphasis, notes, dual dialogue, two pages.
    @Test(arguments: [(SampleScript.hungarianText, "Határidő", ["ANNA", "BENCE"]), (SampleScript.englishText, "Deadline", ["ANNA", "BEN"])])
    func sampleScriptShowsEverything(sample: String, title: String, names: [String]) {
        let text = sample.replacingOccurrences(of: "\n    ", with: "\n")
        let play = FountainParser.parse(text)
        let kinds = Set(play.lines.map(\.kind))
        let all: [ElementKind] = [.titlePage, .section, .synopsis, .comment, .sceneHeading, .action, .character, .parenthetical,
                               .dialogue, .transition, .centered, .lyrics, .pageBreak]
        #expect(all.allSatisfy(kinds.contains), "missing: \(all.filter { !kinds.contains($0) })")
        #expect(TitlePage.parse(text).title == title)
        #expect(play.scenes.count == 6, "\(play.scenes.map(\.label))")
        #expect(Set(names).isSubset(of: Set(play.characters.map(\.name))), "\(play.characters.map(\.name))")
        #expect(play.lines.contains { $0.kind == .character && $0.body.hasSuffix("^") }, "dual dialogue")
        #expect(text.contains("**") && text.contains("_") && text.contains("[[") && text.contains("/*"))
        let pages = Paginator.paginate(play, format: .a4)
        #expect(pages.count >= 4, "a title page and at least three pages: \(pages.count)")
        #expect(pages.flatMap(\.slots).contains { !($0?.beside.isEmpty ?? true) }, "printed side by side")
    }
}

@Suite struct DualDialogueTests {
    private let source = "BELSŐ. KONYHA - ESTE\n\nANNA\nNem megyek sehova, ma este itthon maradok veled.\n\nBENCE ^\n(egyszerre)\nDe hát megígérted!\n\nAnna kimegy."

    @Test func twoSpeechesShareTheirRows() {
        let format = PageFormat.a4
        let page = Paginator.paginate(FountainParser.parse(source), format: format)[0]
        let rows = page.slots.compactMap { $0 }
        guard let cueRow = rows.first(where: { $0.text.string == "ANNA" }) else { return #expect(Bool(false), "no cue") }
        #expect(cueRow.beside.first?.text.string == "BENCE", "the second cue is beside the first, without its caret")
        let half = format.columns / 2
        let leftColumns = rows.filter { !$0.beside.isEmpty || $0.text.count > 0 }.filter { $0.text.count > 0 && !$0.text.string.contains("Anna kimegy") }
        #expect(leftColumns.allSatisfy { $0.column + $0.text.count <= half }, "the left speech stays in the left half")
        let right = rows.flatMap(\.beside)
        #expect(right.allSatisfy { $0.column > half }, "the right speech stays in the right half")
        #expect(right.contains { $0.text.string == "(egyszerre)" } && right.contains { $0.text.string.contains("megígérted") })
        #expect(rows.contains { $0.text.string == "Anna kimegy." }, "what follows is printed after both")
    }

    @Test func aCaretWithoutASpeechBeforeIsAnOrdinarySpeech() {
        let rows = Paginator.paginate(FountainParser.parse("BENCE ^\nSzia!"), format: .a4)[0].slots.compactMap { $0 }
        #expect(rows.contains { $0.text.string == "BENCE" } && rows.allSatisfy(\.beside.isEmpty))
    }
}

@Suite struct FinalDraftTests {
    private let source = """
    Title: Az utolsó villamos
    Author: Minta Szerző

    # Első felvonás

    = Összefoglaló, ami nem kerül bele.

    KÜLSŐ. MEGÁLLÓ - ÉJSZAKA #12#

    Anna **vár**, & *fázik* <nagyon>.

    ANNA
    (halkan)
    Hol _van_ már?

    BENCE ^
    Itt vagyok!

    ===

    > ELSÖTÉTEDÉS
    """

    private func document() throws -> XMLDocument {
        try XMLDocument(xmlString: FinalDraftExporter.fdx(from: source))
    }

    @Test func itIsAFinalDraftDocument() throws {
        let root = try document().rootElement()
        #expect(root?.name == "FinalDraft")
        #expect(root?.attribute(forName: "DocumentType")?.stringValue == "Script")
    }

    @Test func paragraphsHaveFinalDraftsTypes() throws {
        let types = try document().nodes(forXPath: "/FinalDraft/Content//Paragraph[@Type]").compactMap { ($0 as? XMLElement)?.attribute(forName: "Type")?.stringValue }
        #expect(types == ["Scene Heading", "Action", "Character", "Parenthetical", "Dialogue", "Character", "Dialogue", "Transition"], "\(types)")
    }

    @Test func sceneNumbersStylesAndEscaping() throws {
        let doc = try document()
        let heading = try doc.nodes(forXPath: "//Paragraph[@Type='Scene Heading']").first as? XMLElement
        #expect(heading?.attribute(forName: "Number")?.stringValue == "12")
        #expect(heading?.stringValue == "KÜLSŐ. MEGÁLLÓ - ÉJSZAKA")
        let action = try doc.nodes(forXPath: "//Paragraph[@Type='Action']").first as? XMLElement
        #expect(action?.stringValue == "Anna vár, & fázik <nagyon>.")
        let styles = (action?.elements(forName: "Text") ?? []).compactMap { $0.attribute(forName: "Style")?.stringValue }
        #expect(styles == ["Bold", "Italic"], "\(styles)")
        let underline = try doc.nodes(forXPath: "//Paragraph[@Type='Dialogue']/Text[@Style='Underline']").first?.stringValue
        #expect(underline == "van")
    }

    @Test func dualDialogueAndPageBreak() throws {
        let doc = try document()
        let dual = try doc.nodes(forXPath: "//DualDialogue/Paragraph[@Type='Character']").map { $0.stringValue ?? "" }
        #expect(dual == ["ANNA", "BENCE"], "\(dual)")
        let transition = try doc.nodes(forXPath: "//Paragraph[@Type='Transition']").first as? XMLElement
        #expect(transition?.attribute(forName: "StartsNewPage")?.stringValue == "Yes")
    }

    @Test func titlePageButNoNotes() throws {
        let doc = try document()
        let title = try doc.nodes(forXPath: "/FinalDraft/TitlePage/Content/Paragraph").map { $0.stringValue ?? "" }
        #expect(title.contains("AZ UTOLSÓ VILLAMOS") && title.contains("Minta Szerző"), "\(title)")
        let content = try doc.nodes(forXPath: "/FinalDraft/Content").first?.stringValue ?? ""
        #expect(!content.contains("Első felvonás") && !content.contains("Összefoglaló"))
    }
}

@Suite struct FormatTests {
    private func apply(_ markup: Markup, _ source: String, _ selected: String, occurrence: Int = 0) -> (String, String) {
        var range = (source as NSString).range(of: selected)
        if occurrence > 0 {
            range = (source as NSString).range(of: selected, range: NSRange(location: NSMaxRange(range), length: (source as NSString).length - NSMaxRange(range)))
        }
        guard let edit = ScriptTools.toggle(markup, in: source, selection: range) else { return (source, "") }
        let result = (source as NSString).replacingCharacters(in: edit.range, with: edit.replacement)
        return (result, (result as NSString).substring(with: NSRange(location: edit.caret, length: edit.selectionLength)))
    }

    @Test func boldItalicUnderlineGoOnAndOff() {
        #expect(apply(.bold, "Anna vár.", "vár").0 == "Anna **vár**.")
        #expect(apply(.bold, "Anna **vár**.", "vár").0 == "Anna vár.", "selecting the word inside its markers")
        #expect(apply(.bold, "Anna **vár**.", "**vár**").0 == "Anna vár.", "selecting the markers too")
        #expect(apply(.italic, "Anna **vár**.", "vár").0 == "Anna ***vár***.")
        #expect(apply(.bold, "Anna ***vár***.", "vár").0 == "Anna *vár*.")
        #expect(apply(.italic, "Anna ***vár***.", "vár").0 == "Anna **vár**.")
        #expect(apply(.underline, "Anna *vár*.", "vár").0 == "Anna _*vár*_.")
        #expect(apply(.underline, "Anna _*vár*_.", "vár").0 == "Anna *vár*.")
    }

    @Test func theWordStaysSelected() {
        #expect(apply(.bold, "Anna vár.", "vár").1 == "vár")
    }

    @Test func spacesStayOutsideTheMarkers() {
        #expect(apply(.italic, "Anna vár itt.", " vár ").0 == "Anna *vár* itt.")
    }

    @Test func eachLineGetsItsOwn() {
        #expect(apply(.bold, "Egy sor.\nMásik sor.", "Egy sor.\nMásik sor.").0 == "**Egy sor.**\n**Másik sor.**")
        #expect(apply(.bold, "**Egy sor.**\n**Másik sor.**", "**Egy sor.**\n**Másik sor.**").0 == "Egy sor.\nMásik sor.")
    }

    @Test func anEmptySelectionGetsAnEmptyPair() {
        let edit = ScriptTools.toggle(.bold, in: "Anna ", selection: NSRange(location: 5, length: 0))
        #expect(edit?.replacement == "****" && edit?.caret == 7)
    }

    @Test func notesBoneyardAndCentering() {
        #expect(apply(.note, "Közeli a kalapról.", "Közeli a kalapról.").0 == "[[Közeli a kalapról.]]")
        #expect(apply(.note, "[[Közeli a kalapról.]]", "Közeli a kalapról.").0 == "Közeli a kalapról.")
        #expect(apply(.boneyard, "Egy\nkét sor.", "Egy\nkét sor.").0 == "/*Egy\nkét sor.*/")
        #expect(apply(.centered, "VÉGE\n", "VÉGE").0 == "> VÉGE <\n")
        #expect(apply(.centered, "> VÉGE <\n", "VÉG").0 == "VÉGE\n")
    }
}

@Suite struct SceneToolTests {
    private let source = "Title: Próba\n\nBELSŐ. A - NAPPAL\n\nElső.\n\nKÜLSŐ. B - ÉJSZAKA\n\nMásodik.\n\n\nBELSŐ. C - REGGEL\n\nHarmadik.\n"

    @Test func aSceneMovesWithItsText() {
        let moved = ScriptTools.moveScenes(in: source, from: [2], to: 0)
        #expect(moved == "Title: Próba\n\nBELSŐ. C - REGGEL\n\nHarmadik.\n\nBELSŐ. A - NAPPAL\n\nElső.\n\nKÜLSŐ. B - ÉJSZAKA\n\nMásodik.\n")
        let down = ScriptTools.moveScenes(in: source, from: [0], to: 2)
        #expect(FountainParser.parse(down ?? "").scenes.map(\.heading) == ["KÜLSŐ. B - ÉJSZAKA", "BELSŐ. A - NAPPAL", "BELSŐ. C - REGGEL"])
    }

    @Test func sceneNumbersAreFixedAndFreed() {
        let locked = ScriptTools.lockSceneNumbers(in: source)
        #expect(FountainParser.parse(locked).scenes.map(\.label) == ["1", "2", "3"])
        // A scene added later keeps the others' numbers and takes a letter.
        let added = locked.replacingOccurrences(of: "BELSŐ. C", with: "KÜLSŐ. ÚJ - DÉL\n\nÚj.\n\nBELSŐ. C")
        #expect(FountainParser.parse(ScriptTools.lockSceneNumbers(in: added)).scenes.map(\.label) == ["1", "2", "2A", "3"])
        #expect(ScriptTools.unlockSceneNumbers(in: locked) == source)
    }

    @Test func revisedLinesAreTheChangedOnes() {
        let changed = source.replacingOccurrences(of: "Második.", with: "Második, átírva.")
        let lines = changed.components(separatedBy: "\n")
        #expect(ScriptTools.revisedLines(from: source, to: changed).map { lines[$0] } == ["Második, átírva."])
    }
}

@Suite struct HelpTests {
    @Test func markupBecomesPieces() {
        let pieces = HelpContent.pieces("A **jelenetcím** `INT.`, a ⟦Címlap…⟧ menüpont, `**félkövér**` marad.")
        #expect(pieces == [.text("A "), .strong("jelenetcím"), .text(" "), .key("INT."), .text(", a "), .menuItem("Címlap…"),
                           .text(" menüpont, "), .key("**félkövér**"), .text(" marad.")])
    }

    @Test func everyParagraphIsWellFormed() {
        for key in HelpContent.allKeys {
            #expect(key.filter { $0 == "`" }.count % 2 == 0, "\(key)")
            #expect(key.components(separatedBy: "⟦").count == key.components(separatedBy: "⟧").count, "\(key)")
        }
    }
}

@Suite struct FinalDraftImportTests {
    private let source = """
    Title: Az utolsó villamos
    Credit: írta
    Author: Minta Szerző

    KÜLSŐ. MEGÁLLÓ - ÉJSZAKA #12#

    Anna **vár**, és *fázik*.

    ANNA
    (halkan)
    Hol _van_ már?

    BENCE ^
    Itt vagyok!

    ===

    > ELSÖTÉTEDÉS
    """

    @Test func whatWasExportedComesBack() throws {
        let fdx = Data(FinalDraftExporter.fdx(from: source).utf8)
        #expect(FinalDraftImporter.isFinalDraft(fdx))
        let back = try FinalDraftImporter.fountain(from: fdx)
        let play = FountainParser.parse(back)
        #expect(play.scenes.map(\.label) == ["12"])
        #expect(play.scenes.first?.heading == "KÜLSŐ. MEGÁLLÓ - ÉJSZAKA")
        #expect(back.contains("Anna **vár**, és *fázik*."))
        #expect(back.contains("ANNA\n(halkan)\nHol _van_ már?"))
        #expect(back.contains("BENCE ^\nItt vagyok!"))
        #expect(back.contains("===\n\n> ELSÖTÉTEDÉS"))
        let page = TitlePage.parse(back)
        #expect(page.title == "AZ UTOLSÓ VILLAMOS" && page.author == "Minta Szerző", "\(page)")
        // And it prints like the original.
        let original = Paginator.paginate(FountainParser.parse(source), format: .a4).dropFirst().flatMap(\.slots).compactMap { $0?.text.string }
        let imported = Paginator.paginate(play, format: .a4).dropFirst().flatMap(\.slots).compactMap { $0?.text.string }
        #expect(original == imported)
    }

    @Test func aHeadingFinalDraftAcceptsButFountainWouldNotIsForced() throws {
        let fdx = #"<?xml version="1.0"?><FinalDraft DocumentType="Script" Version="5"><Content><Paragraph Type="Scene Heading"><Text>A PADLÁSON</Text></Paragraph><Paragraph Type="Character"><Text>Anna</Text></Paragraph><Paragraph Type="Dialogue"><Text>Szia.</Text></Paragraph></Content></FinalDraft>"#
        let back = try FinalDraftImporter.fountain(from: Data(fdx.utf8))
        let play = FountainParser.parse(back)
        #expect(play.scenes.first?.heading == "A PADLÁSON", "\(back)")
        #expect(play.characters.map(\.name) == ["Anna"] || play.characters.map(\.name) == ["ANNA"], "\(back)")
    }

    @Test func quickLookShowsAFinalDraftFile() {
        let fdx = Data(FinalDraftExporter.fdx(from: source).utf8)
        let pdf = ScreenplayDocument.previewPDF(fileData: fdx, format: .a4)
        #expect((PDFDocument(data: pdf)?.pageCount ?? 0) >= 2)
        #expect(PDFDocument(data: pdf)?.string?.contains("ELSÖTÉTEDÉS") == true)
    }
}

@Suite struct SpellingTests {
    @MainActor @Test func charactersNamesAreNotMisspellings() {
        let controller = EditorController()
        controller.load("BELSŐ. SZOBA - NAPPAL\n\nZSOMBORKA\nSzia!\n\nZsomborka kimegy.")
        controller.updateOutline()
        #expect(controller.textView.isContinuousSpellCheckingEnabled)
        #expect(!controller.textView.isAutomaticSpellingCorrectionEnabled)
        let checker = NSSpellChecker.shared
        let tag = controller.textView.spellCheckerDocumentTag
        func misspelled(_ text: String) -> Bool {
            checker.checkSpelling(of: text, startingAt: 0, language: "hu", wrap: false, inSpellDocumentWithTag: tag, wordCount: nil).location != NSNotFound
        }
        // The checker knows neither the name nor these words otherwise; the misspelling is there to show that it checks.
        #expect(!misspelled("ZSOMBORKA Zsomborka Title Draft"))
        #expect(misspelled("Zsomborkaa"))
    }
}

@Suite struct DocumentTabTests {
    @MainActor @Test func theSystemPreferenceDecidesUnlessATabWasAskedFor() {
        func tab(_ preference: NSWindow.UserTabbingPreference, asked: Bool = false, fullScreen: Bool = false) -> Bool {
            DocumentTabs.opensAsTab(preference: preference, askedForTab: asked, frontIsFullScreen: fullScreen)
        }
        #expect(tab(.always))
        #expect(!tab(.manual))
        #expect(!tab(.inFullScreen))
        #expect(tab(.inFullScreen, fullScreen: true))
        #expect(!tab(.manual, fullScreen: true))
        #expect(tab(.manual, asked: true))
        #expect(tab(.inFullScreen, asked: true))
    }
}

@Suite struct EditorResizeTests {
    /// A window being resized must not make lines near the full width wrap back and forth.
    @MainActor @Test func wrappingStaysPutWhileTheWidthChanges() {
        let controller = EditorController()
        let view = controller.textView
        controller.replaceAll(with: (56...64).map { String(repeating: "x", count: $0 / 2 - 1) + " " + String(repeating: "y", count: $0 - $0 / 2) }.joined(separator: "\n\n"))
        var widths = [CGFloat](), lineCounts = Set<Int>()
        for width in stride(from: 800.0, through: 830.0, by: 1.0) {
            view.setFrameSize(NSSize(width: width, height: 600))
            let manager = view.layoutManager!
            manager.ensureLayout(for: view.textContainer!)
            var lines = 0
            manager.enumerateLineFragments(forGlyphRange: manager.glyphRange(for: view.textContainer!)) { _, _, _, _, _ in lines += 1 }
            widths.append(view.textContainer!.size.width)
            lineCounts.insert(lines)
        }
        #expect(widths.max()! - widths.min()! < 0.01, "\(widths)")
        #expect(lineCounts.count == 1, "\(lineCounts)")
    }
}

@Suite struct ToolbarFoldTests {
    @Test func zoomFoldsOnlyAfterTheSearchHasFolded() {
        let wide = ToolbarFit(items: ToolbarFit.defaultItems, detailWidth: 1000, sidebarShown: true, searchInUse: false)
        #expect(!wide.zoomCompact && wide.searchExpanded)
        let smallest = ToolbarFit(items: ToolbarFit.defaultItems, detailWidth: ToolbarFit.minimumDetailWidth(sidebarShown: true), sidebarShown: true, searchInUse: false)
        #expect(smallest.zoomCompact && !smallest.searchExpanded && smallest.hiddenItems.isEmpty)
        // Somewhere in between: the search is a button, the zoom buttons still three.
        let between = ToolbarFit(items: ToolbarFit.defaultItems, detailWidth: ToolbarFit.minimumDetailWidth(sidebarShown: true) + 90, sidebarShown: true, searchInUse: false)
        #expect(!between.zoomCompact && !between.searchExpanded)
    }
}

@Suite struct ToolbarFitTests {
    private func fit(width: CGFloat, sidebar: Bool = true, inUse: Bool = false, items: [String] = ToolbarFit.defaultItems) -> ToolbarFit {
        ToolbarFit(items: items, detailWidth: width, sidebarShown: sidebar, searchInUse: inUse)
    }

    @Test func wideWindowHasTheFullField() {
        let wide = fit(width: 1000)
        #expect(wide.searchHasRoom && wide.searchExpanded && wide.hiddenItems.isEmpty)
    }

    @Test func minimumWindowHasARoundButtonAndEveryItem() {
        for sidebar in [true, false] {
            let narrow = fit(width: ToolbarFit.minimumDetailWidth(sidebarShown: sidebar), sidebar: sidebar)
            #expect(!narrow.searchExpanded && narrow.hiddenItems.isEmpty)
        }
    }

    @Test func openedInANarrowWindowItsNeighborsMakeWay() {
        let open = fit(width: ToolbarFit.minimumDetailWidth(sidebarShown: true), inUse: true)
        #expect(open.searchExpanded && !open.searchHasRoom)
        #expect(open.hiddenItems == ["export", "preview", "titlePage", "focus", "theme"])
    }

    @Test func nothingMakesWayForARemovedSearch() {
        let items = ToolbarFit.defaultItems.filter { $0 != "search" }
        #expect(fit(width: 600, items: items).hiddenItems.isEmpty)
    }
}

@Suite struct PrintOptionsTests {
    /// Two pages of action, and the first line of each page's text.
    private func headers(_ options: PrintOptions, titlePage: Bool = false) -> [String] {
        let body = (1...80).map { "Sor \($0) a cselekményből." }.joined(separator: "\n\n")
        let source = (titlePage ? "Title: Próba\n\n" : "") + body
        let data = PDFRenderer.render(FountainParser.parse(source), format: .a4, title: "Próba", options: options)
        let pdf = PDFDocument(data: data)!
        return (0..<pdf.pageCount).map { (pdf.page(at: $0)?.string ?? "").components(separatedBy: "\n").prefix(2).joined(separator: " ") }
    }

    @Test func numberingFromTheSecondPageIsTheDefault() {
        let pages = headers(PrintOptions())
        #expect(pages.count >= 2)
        #expect(pages[0].hasPrefix("Sor 1") && !pages[0].contains("1."), "\(pages[0])")
        #expect(pages[1].contains("2."), "\(pages[1])")
    }

    @Test func everyPageOrNone() {
        #expect(headers(PrintOptions(numbering: .all))[0].contains("1."))
        #expect(headers(PrintOptions(numbering: .none)).allSatisfy { $0.hasPrefix("Sor") })
    }

    @Test func documentNameAtTheTop() {
        let pages = headers(PrintOptions(numbering: .all, header: true), titlePage: true)
        #expect(!pages[0].contains("Próba 1."), "the title page stays clean: \(pages[0])")
        #expect(pages[1].contains("Próba") && pages[1].contains("1."), "\(pages[1])")
    }
}

@Suite @MainActor struct FinalDraftSaveTests {
    @Test func savedAsFinalDraftWithoutTheSnapshots() throws {
        let document = ScreenplayDocument()
        document.text = "KÜLSŐ. UDVAR - NAP\n\nAnna vár.\n\n[[jegyzet]]"
        let snapshot = SnapshotArchive.join(body: document.text, snapshots: [ScriptSnapshot(name: "régi", text: "Régi szöveg.")])
        let fdx = String(decoding: try #require(FinalDraftExporter.fdx(from: SnapshotArchive.split(snapshot).body).data(using: .utf8)), as: UTF8.self)
        #expect(fdx.contains("<FinalDraft") && fdx.contains("UDVAR") && !fdx.contains("Régi szöveg"))
        #expect(ScreenplayDocument.writableContentTypes.contains(.finalDraft))
    }
}

@Suite @MainActor struct WholeTextEditTests {
    private let source = "BELSŐ. A - NAPPAL\n\nElső.\n\nKÜLSŐ. B - ÉJSZAKA\n\nMásodik.\n\nBELSŐ. C - REGGEL\n\nHarmadik."

    @Test func lockingSceneNumbersKeepsTheCaretInItsLine() {
        let h = EditorTests.Harness(source)
        let place = NSRange(location: (source as NSString).range(of: "ásodik").location, length: 0)
        h.view.setSelectedRange(place)
        h.press { h.controller.setSceneNumbersLocked(true) }
        #expect((h.controller.text as NSString).substring(from: h.view.selectedRange().location).hasPrefix("ásodik"), "\(h.view.selectedRange())")
        h.undo.undo()
        #expect(h.controller.text == source)
        #expect(h.view.selectedRange() == place, "undo brings the caret back: \(h.view.selectedRange())")
    }

    @Test func aMovedSceneTakesTheCaretAlongAndUndoBringsItBack() {
        let h = EditorTests.Harness(source)
        h.view.setSelectedRange(NSRange(location: 3, length: 0))
        h.press { h.controller.moveScenes(from: [2], to: 0) }
        #expect(h.controller.scenes.first?.heading == "BELSŐ. C - REGGEL" && h.view.selectedRange().location == 0)
        h.undo.undo()
        #expect(h.controller.text == source && h.view.selectedRange().location == 3)
    }

    @Test func textAboveTheCaretMovesIt() {
        let h = EditorTests.Harness("Anna 😀 él.")
        h.view.setSelectedRange(NSRange(location: 9, length: 0))
        h.press { h.controller.replaceAll(with: "Title: Próba\n\nAnna 😁 él.") }
        #expect(h.controller.text == "Title: Próba\n\nAnna 😁 él.")
        #expect((h.controller.text as NSString).substring(from: h.view.selectedRange().location) == "l.", "\(h.view.selectedRange())")
    }

    @Test func aNoteLeavesTheSpaceAfterTheWordOut() {
        let edit = ScriptTools.toggle(.note, in: "Egy szó itt", selection: NSRange(location: 4, length: 4))
        #expect(edit?.replacement == "[[szó]]" && edit?.range == NSRange(location: 4, length: 3))
        let off = ScriptTools.toggle(.note, in: "Egy [[szó]] itt", selection: NSRange(location: 4, length: 8))
        #expect(off?.replacement == "szó" && off?.range == NSRange(location: 4, length: 7))
    }

    @Test func controlCharactersStayOutOfFinalDraft() throws {
        let fdx = FinalDraftExporter.fdx(from: "BELSŐ. HÁZ - NAP\n\nAnna\u{0B} leül\u{01}.")
        #expect(try FinalDraftImporter.fountain(from: Data(fdx.utf8)).contains("Anna leül."))
    }

    @Test func theFileNameGoesToTheTopOfThePages() {
        let data = PDFRenderer.render(FountainParser.parse("Anna leül."), format: .a4, title: "Cím", name: "fajlnev", options: PrintOptions(header: true))
        let pdf = PDFDocument(data: data)
        #expect(pdf?.string?.contains("fajlnev") == true && pdf?.string?.contains("Cím") == false)
        #expect(pdf?.documentAttributes?[PDFDocumentAttribute.titleAttribute] as? String == "Cím")
    }
}

/// Nothing the user wrote may get lost on the way: by a command, in a file or through Final Draft.
@Suite @MainActor struct SafetyTests {
    private func after(_ source: String, _ edit: TextEdit?) -> String? {
        edit.map { (source as NSString).replacingCharacters(in: $0.range, with: $0.replacement) }
    }
    private func throughFinalDraft(_ source: String) throws -> String {
        try FinalDraftImporter.fountain(from: Data(FinalDraftExporter.fdx(from: source).utf8))
    }

    @Test func changingTheTypeOfALineKeepsItsNotes() {
        let source = "Anna bejön [[ellenőrizni]]"
        let edit = FountainEditing.cycle(in: source, caret: 3)
        #expect(after(source, edit) == "@ANNA BEJÖN [[ellenőrizni]]" && edit?.caret == 11)
        let speech = "ANNA\nSzia [[n]]"
        #expect(after(speech, FountainEditing.convert(in: speech, caret: 6, to: .parenthetical)) == "ANNA\n(Szia) [[n]]")
        #expect(FountainEditing.convert(in: "[[fontos]]", caret: 3, to: .action) == nil)
        #expect(FountainEditing.convert(in: "/* rész */", caret: 3, to: .sceneHeading) == nil)
        #expect(FountainEditing.convert(in: "Anna /* több\nsor */", caret: 2, to: .sceneHeading) == nil)
    }

    @Test func aSceneHeadingKeepsItsNumber() {
        #expect(after("int. ház #12#", FountainEditing.convert(in: "int. ház #12#", caret: 3, to: .sceneHeading)) == "INT. HÁZ #12#")
    }

    @Test func enterKeepsTheMarkersThatMatter() {
        #expect(after("!BUMM", FountainEditing.enter(in: "!BUMM", caret: 5)) == "!BUMM\n\n")
        #expect(after("@BELSŐ HANG", FountainEditing.enter(in: "@BELSŐ HANG", caret: 11)) == "@BELSŐ HANG\n")
        #expect(after("@ANNA", FountainEditing.enter(in: "@ANNA", caret: 5)) == "ANNA\n")
    }

    @Test func theTitlePageFormKeepsWhatItHasNoFieldFor() {
        let source = "Title: X\nNotes: fontos\n    sor\nRevision: kék\n\nAnna."
        var page = TitlePage.parse(source)
        page.title = "Y"
        #expect(page.applied(to: source) == "Title: Y\nNotes: fontos\n    sor\nRevision: kék\n\nAnna.")
        #expect(TitlePage().applied(to: "Title: X\nNotes: fontos\n\nAnna.") == "Notes: fontos\n\nAnna.")
    }

    @Test func noTwoScenesGetTheSameNumber() {
        let locked = ScriptTools.lockSceneNumbers(in: "INT. A #12#\n\nINT. B\n\nINT. C #12A#\n\nINT. D")
        #expect(FountainParser.parse(locked).scenes.map(\.label) == ["12", "12B", "12A", "12AA"])
        #expect(ScriptTools.unlockSceneNumbers(in: "INT. A #1# [[n]]") == "INT. A [[n]]")
    }

    @Test func utf16FilesAreRead() {
        let little = Data([0xFF, 0xFE]) + "Őrült ég. 😀\r\n".data(using: .utf16LittleEndian)!
        let big = Data([0xFE, 0xFF]) + "Őrült ég.".data(using: .utf16BigEndian)!
        #expect(ScreenplayDocument.decode(little) == "Őrült ég. 😀\n")
        #expect(ScreenplayDocument.decode(big) == "Őrült ég.")
    }

    @Test func unknownBytesDoNotEmptyTheFile() {
        #expect(ScreenplayDocument.decode(Data([0x41, 0x81, 0x83, 0x98, 0xFF, 0x42])).hasPrefix("A"))
    }

    @Test func controlCharactersAreLeftOut() {
        #expect(ScreenplayDocument.clean("a\u{0B}b\u{0C}c\u{2028}d\r\n\te\u{00}\u{01}f\rg\n\nh") == "a\nb\nc\nd\n\tef\ng\n\nh")
        #expect(ScreenplayDocument.decode(Data("INT. A\u{00}\n".utf8)) == "INT. A\n")
    }

    @Test func aTabTakesFourColumnsInPrint() {
        let pages = Paginator.paginate(FountainParser.parse("\tAnna\tül."), format: .a4)
        #expect(pages[0].slots[0]?.text.string == "    Anna    ül.")
    }

    @Test func snapshotNamesDoNotRepeat() {
        let library = SnapshotLibrary()
        let first = library.add(name: library.nextDefaultName, text: "a")
        library.add(name: library.nextDefaultName, text: "b")
        library.delete(first.id)
        #expect(!library.items.map(\.name).contains(library.nextDefaultName))
    }

    @Test(arguments: ["!INT. nem jelenet", "!.45-ös pisztoly.", "!# nem szakasz", "!Title: nem címlap",
                      "INT. HÁZ\n\n@BELSŐ HANG\nSzia.", "ANNA\n  \n\nBejön."])
    func finalDraftKeepsWhatALineIs(source: String) throws {
        #expect(try throughFinalDraft(source) == source + "\n")
    }

    @Test func anEmptyLineOfDialogueDoesNotCutOffTheRest() throws {
        let fdx = #"<?xml version="1.0"?><FinalDraft DocumentType="Script" Version="5"><Content><Paragraph Type="Character"><Text>ANNA</Text></Paragraph><Paragraph Type="Dialogue"><Text>Egy.</Text></Paragraph><Paragraph Type="Dialogue"><Text></Text></Paragraph><Paragraph Type="Dialogue"><Text>Kettő.</Text></Paragraph></Content></FinalDraft>"#
        #expect(try FinalDraftImporter.fountain(from: Data(fdx.utf8)) == "ANNA\nEgy.\nKettő.\n")
    }

    @Test(arguments: ["Title: CÍM\nCredit: geschrieben von\nAuthor: Minta\nSource: Regény", "Title: CÍM\nCredit: Írta és rendezte\nAuthor: Minta",
                      "Title: CÍM\nAuthor: Minta", "Title: CÍM\nCredit: írta\nAuthor: Minta\nContact: cim@pelda.hu",
                      "Title:\n    CÍM\n    ALCÍM\nCredit: írta\nAuthor: Minta"])
    func finalDraftKeepsTheTitlePage(page: String) throws {
        #expect(try throughFinalDraft(page + "\n\nAnna ül.") == page + "\n\nAnna ül.\n")
    }

    /// The calls the find bar makes on "All", from the last match to the first.
    @Test func replacingANameKeepsItACharacter() {
        let source = "Anna ül.\n\nANNA (O.S.)\nSzia, Anna!\n\n@McAnna\nIgen?"
        let h = EditorTests.Harness(source)
        let ranges = h.controller.parsed.occurrences(matching: "anna").map(\.range)
        func replaceAll(with name: String) {
            h.press {
                #expect(h.view.shouldReplaceCharacters(inRanges: ranges.map { NSValue(range: $0) }, with: ranges.map { _ in name }))
                for range in ranges.reversed() { h.view.replaceCharacters(in: range, with: name) }
                h.view.perform(Selector(("didReplaceCharacters")))
            }
        }
        replaceAll(with: "Réka")
        #expect(h.controller.text == "Réka ül.\n\nRÉKA (O.S.)\nSzia, Réka!\n\n@McRéka\nIgen?")
        h.undo.undo()
        #expect(h.controller.text == source)
        // In capitals it is longer.
        replaceAll(with: "Weiß")
        #expect(h.controller.text == "Weiß ül.\n\nWEISS (O.S.)\nSzia, Weiß!\n\n@McWeiß\nIgen?")
        h.undo.undo()
        #expect(h.controller.text == source)
    }
}

@Suite struct DualDialogueCommandTests {
    private let speeches = "ANNA\nNem kell app!\n\nBENCE\n(halkan)\nNem kell gondolkodnod.\n\nAnna kimegy."

    private func after(_ source: String, _ edit: TextEdit?) -> String? {
        edit.map { (source as NSString).replacingCharacters(in: $0.range, with: $0.replacement) }
    }
    private func caret(at text: String, in source: String) -> Int { (source as NSString).range(of: text).location }

    @Test func goesOnTheSecondSpeechFromAnyOfItsLines() {
        for place in ["BENCE", "halkan", "gondolkodnod"] {
            let edit = ScriptTools.toggleDualDialogue(in: speeches, caret: caret(at: place, in: speeches))
            #expect(after(speeches, edit) == speeches.replacingOccurrences(of: "BENCE\n", with: "BENCE ^\n"), "\(place)")
        }
        let state = ScriptTools.dualDialogue(in: speeches, caret: caret(at: "halkan", in: speeches))
        #expect(state == .init(isOn: false, isAvailable: true))
    }

    @Test func comesOffAgain() {
        let dual = speeches.replacingOccurrences(of: "BENCE\n", with: "BENCE ^\n")
        #expect(ScriptTools.dualDialogue(in: dual, caret: caret(at: "gondolkodnod", in: dual)) == .init(isOn: true, isAvailable: true))
        #expect(after(dual, ScriptTools.toggleDualDialogue(in: dual, caret: caret(at: "gondolkodnod", in: dual))) == speeches)
        let noted = "ANNA\nIgen.\n\nBENCE ^ [[n]]\nNem."
        #expect(after(noted, ScriptTools.toggleDualDialogue(in: noted, caret: caret(at: "Nem", in: noted))) == "ANNA\nIgen.\n\nBENCE [[n]]\nNem.")
    }

    @Test func goesBeforeTheNotesOfTheName() {
        let noted = "ANNA\nIgen.\n\nBENCE (O.S.) [[n]]\nNem."
        #expect(after(noted, ScriptTools.toggleDualDialogue(in: noted, caret: caret(at: "Nem", in: noted))) == "ANNA\nIgen.\n\nBENCE (O.S.) ^ [[n]]\nNem.")
    }

    @Test func needsASpeechRightBeforeIt() {
        for (source, place) in [(speeches, "ANNA"), (speeches, "kimegy"), ("Anna ül.\n\nBENCE\nNem.", "Nem"),
                                ("ANNA\nIgen.\n\nBenc bejön.\n\nBENCE\nNem.", "Nem"), ("ANNA\nA.\n\nBENCE ^\nB.\n\nCILI\nC.", "C.")] {
            #expect(ScriptTools.toggleDualDialogue(in: source, caret: caret(at: place, in: source)) == nil, "\(place)")
            #expect(!ScriptTools.dualDialogue(in: source, caret: caret(at: place, in: source)).isAvailable, "\(place)")
        }
    }

    @Test func theCaretStaysAtItsWord() {
        let place = caret(at: "gondolkodnod", in: speeches)
        let edit = ScriptTools.toggleDualDialogue(in: speeches, caret: place)
        let changed = after(speeches, edit)! as NSString
        #expect(changed.substring(from: edit!.caret).hasPrefix("gondolkodnod"))
    }

    @Test func printsSideBySide() {
        let edit = ScriptTools.toggleDualDialogue(in: speeches, caret: caret(at: "BENCE", in: speeches))
        let pages = Paginator.paginate(FountainParser.parse(after(speeches, edit)!), format: .a4)
        #expect(pages[0].slots.contains { $0?.beside != nil })
    }
}

@Suite @MainActor struct LockedLayoutTests {
    @Test func staysHorizontalAndInCourier() {
        let h = EditorTests.Harness("BELSŐ. HÁZ\n\nAnna bejön.")
        let font = h.view.textStorage?.attribute(.font, at: 12, effectiveRange: nil) as? NSFont
        h.view.setLayoutOrientation(.vertical)
        h.view.changeLayoutOrientation(nil)
        #expect(h.view.layoutOrientation == .horizontal)
        h.view.setSelectedRange(NSRange(location: 0, length: 20))
        NSFontManager.shared.setSelectedFont(NSFont.systemFont(ofSize: 30), isMultiple: false)
        h.view.changeFont(NSFontManager.shared)
        #expect(h.view.textStorage?.attribute(.font, at: 12, effectiveRange: nil) as? NSFont == font)
        #expect(!h.view.usesFontPanel)
    }

    @Test func theFontSubmenuIsLeftOut() {
        let menu = NSMenu()
        menu.addItem(withTitle: "Másolás", action: #selector(NSText.copy(_:)), keyEquivalent: "")
        menu.addItem(.separator())
        let font = NSMenuItem(title: "Betűtípus", action: nil, keyEquivalent: "")
        font.submenu = NSMenu()
        font.submenu?.addItem(withTitle: "Betűtípusok megjelenítése", action: #selector(NSFontManager.orderFrontFontPanel(_:)), keyEquivalent: "")
        menu.addItem(font)
        menu.addItem(.separator())
        menu.addItem(withTitle: "Beszéd", action: nil, keyEquivalent: "")
        let event = NSEvent.mouseEvent(with: .rightMouseDown, location: .zero, modifierFlags: [], timestamp: 0, windowNumber: 0,
                                       context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
        let h = EditorTests.Harness("Anna.")
        h.view.menu = menu
        let shown = h.view.menu(for: event)
        #expect(shown?.items.contains { $0.title == "Betűtípus" } == false)
        #expect(shown?.items.contains { $0.title == "Másolás" } == true && shown?.items.contains { $0.title == "Beszéd" } == true)
    }
}

@Suite struct MCPTests {
    private func ask(_ line: String, call: (String, [String: Any]) -> [String: Any] = { _, _ in MCPReply("ok").json }) throws -> [String: Any]? {
        guard let answer = MCPProtocol.answer(line, version: "1.0", call: call) else { return nil }
        #expect(!answer.contains("\n"))
        return try JSONSerialization.jsonObject(with: Data(answer.utf8)) as? [String: Any]
    }

    @Test func introducesItself() throws {
        let known = try #require(try ask(#"{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05"}}"#)?["result"] as? [String: Any])
        #expect(known["protocolVersion"] as? String == "2024-11-05")
        #expect((known["capabilities"] as? [String: Any])?["tools"] != nil)
        let unknown = try ask(#"{"jsonrpc":"2.0","id":"a","method":"initialize","params":{"protocolVersion":"1999-01-01"}}"#)
        #expect((unknown?["result"] as? [String: Any])?["protocolVersion"] as? String == MCPProtocol.versions[0] && unknown?["id"] as? String == "a")
        #expect(try ask(#"{"jsonrpc":"2.0","method":"notifications/initialized"}"#) == nil)
        #expect(try ask(#"{"jsonrpc":"2.0","id":2,"method":"ping"}"#)?["result"] != nil)
    }

    @Test func passesToolCallsOn() throws {
        let tools = (try ask(#"{"jsonrpc":"2.0","id":1,"method":"tools/list"}"#)?["result"] as? [String: Any])?["tools"] as? [[String: Any]]
        #expect(tools?.count == 10)
        var seen = ""
        let answer = try ask(#"{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"read_screenplay","arguments":{"scene":"3"}}}"#) { name, arguments in
            seen = name + (arguments["scene"] as? String ?? "")
            return MCPReply("a\nb").json
        }
        #expect(seen == "read_screenplay3")
        let content = (answer?["result"] as? [String: Any])?["content"] as? [[String: Any]]
        #expect(content?.first?["text"] as? String == "a\nb")
    }

    @Test func refusesWhatItDoesNotKnow() throws {
        func code(_ line: String) throws -> Int? { (try ask(line)?["error"] as? [String: Any])?["code"] as? Int }
        #expect(try code("nem json") == -32700)
        #expect(try code("[1]") == -32600)
        #expect(try code(#"{"id":1,"method":"resources/list"}"#) == -32601)
        #expect(try code(#"{"id":1,"method":"tools/call","params":{"name":"delete_all"}}"#) == -32602)
    }

    private let source = "BELSŐ. A\n\nAnna ül.\n\nKÜLSŐ. B #7A#\n\nAnna áll.\n\nBELSŐ. C\n\nVége.\n"

    @Test func findsScenes() throws {
        #expect(try MCPText.passage(of: source, scene: "7a") == "KÜLSŐ. B #7A#\n\nAnna áll.")
        #expect(try MCPText.passage(of: source, scene: "3") == "BELSŐ. C\n\nVége.")
        #expect(try MCPText.passage(of: source, scene: nil) == source)
        #expect(throws: MCPText.Failure.self) { try MCPText.passage(of: source, scene: "9") }
    }

    @Test func replacesOnlyWhatIsUnique() throws {
        #expect(try MCPText.replacing("Anna ül.", with: "Anna fekszik.\r\nCsend.", in: source).text.contains("Anna fekszik.\nCsend.\n\nKÜLSŐ"))
        #expect(try MCPText.replacing("\n\nVége.", with: "", in: source).text.hasSuffix("BELSŐ. C\n"))
        for text in ["Anna", "anna ül.", "", "nincs"] {
            #expect(throws: MCPText.Failure.self, "\(text)") { try MCPText.replacing(text, with: "x", in: source) }
        }
    }

    @Test func insertsWithBlankLines() throws {
        #expect(try MCPText.inserting("\nUtána.\n", into: source, afterScene: "1").text.hasPrefix("BELSŐ. A\n\nAnna ül.\n\nUtána.\n\nKÜLSŐ. B"))
        #expect(try MCPText.inserting("Utána.", into: source, afterScene: nil).text.hasSuffix("Vége.\n\nUtána.\n"))
        #expect(try MCPText.inserting("Első.", into: "", afterScene: nil).text == "Első.")
        #expect(throws: MCPText.Failure.self) { try MCPText.inserting(" \n", into: source, afterScene: nil) }
    }

    @Test func outlineListsScenesAndCharacters() {
        let source = "BELSŐ. A\n\n= Kezdet\n\nANNA\nSzia, Bence.\n\n[[Rövidíteni]]"
        let outline = MCPText.outline(of: FountainParser.parse(source), source: source)
        #expect(outline.contains("1. BELSŐ. A = Kezdet") && outline.contains("ANNA: 1 scene, 1 speech, 2 words") && outline.contains("- Rövidíteni"))
    }

    @Test func oneIsSingular() {
        func outline(_ source: String) -> [String] { MCPText.outline(of: FountainParser.parse(source), source: source).components(separatedBy: "\n") }
        #expect(outline("BELSŐ. A\n\nTÍMEA\nSzia.").contains("TÍMEA: 1 scene, 1 speech, 1 word"))
        #expect(outline("BELSŐ. A\n\nTÍMEA\nSzia.\n\nBELSŐ. B\n\nTÍMEA\nSzia.").contains("TÍMEA: 2 scenes, 2 speeches, 2 words"))
        #expect(MCPText.length(of: "") == "0 scenes, 0 words" && MCPText.length(of: "Csend.") == "0 scenes, 1 word")
        #expect(MCPText.length(of: "BELSŐ. A\n\nAnna ül.").hasPrefix("1 scene, ") && MCPText.length(of: source).hasPrefix("3 scenes, "))
        #expect([0, 1, 2, 11].map { MCPText.counted($0, "word") } == ["0 words", "1 word", "2 words", "11 words"])
    }

    private func chosen(_ wanted: String?) throws -> String {
        let open = [("script3", "Névtelen"), ("script1", "Őrség"), ("script2", "Névtelen"), ("script4", "script1")]
        return try MCPText.choose(wanted, from: open, id: \.0, name: \.1).0
    }

    @Test func choosesTheScreenplay() throws {
        // The frontmost one is the first.
        #expect(try chosen(nil) == "script3" && chosen("script2") == "script2")
        #expect(try chosen("Őrség") == "script1" && chosen("ŐRSÉG") == "script1")
        // An id goes before a name that looks like one.
        #expect(try chosen("script1") == "script1")
    }

    @Test func neverGuessesBetweenScreenplaysOfTheSameName() {
        #expect(throws: MCPText.Failure(message: "Several open screenplays have this name. Use the id from list_screenplays.")) { try chosen("Névtelen") }
        #expect(throws: MCPText.Failure(message: "No open screenplay is called Nincs. list_screenplays lists them.")) { try chosen("Nincs") }
        #expect(throws: MCPText.Failure.self) { try chosen("") }
        #expect(throws: MCPText.Failure(message: "No screenplay is open in Scripter. Ask the user to open one.")) {
            try MCPText.choose(nil, from: [String](), id: { $0 }, name: { $0 })
        }
    }

    /// preview_page counts the sheets of the PDF, so those have to be all there, the title page as the first.
    @Test func theTitlePageIsTheFirstSheetAndTheLastOneIsThere() throws {
        let scenes = (1...120).map { "BELSŐ. SZOBA \($0) - NAP\n\nAnna leül, és hosszan néz ki az ablakon.\n\nANNA\nMondat \($0)." }.joined(separator: "\n\n") + "\n\nZárókép."
        func pdf(_ source: String) throws -> PDFDocument { try #require(PDFDocument(data: PDFRenderer.render(FountainParser.parse(source), format: .a4))) }
        let with = try pdf("Title: Őrtűz\nAuthor: Valaki\n\n" + scenes), without = try pdf(scenes)
        #expect(without.pageCount > 10 && with.pageCount == without.pageCount + 1)
        func text(_ page: Int) -> String { (with.page(at: page)?.string ?? "").filter { !$0.isWhitespace } }
        #expect(text(0).contains("Valaki") && !text(0).contains("SZOBA"))
        #expect(text(1).contains("SZOBA1-NAP") && text(with.pageCount - 1).contains("Zárókép."))
    }

    @Test func aCallCrossesTheSocket() throws {
        let path = "/tmp/scripter-test-\(getpid()).mcp"
        let server = try #require(MCPSocket.listen(at: path))
        defer { close(server); unlink(path) }
        let mode = try #require(try FileManager.default.attributesOfItem(atPath: path)[.posixPermissions] as? Int)
        #expect(mode == 0o600)
        // Longer than a single read takes.
        let long = String(repeating: "árvíztűrő ", count: 40_000)
        let client = try #require(MCPSocket.connect(to: path))
        let connection = accept(server, nil, nil)
        defer { close(client); close(connection) }
        #expect(MCPSocket.isOwn(connection))
        DispatchQueue.global().async { MCPSocket.write(long, to: client) }
        #expect(MCPSocket.readLine(from: connection, timeout: 5) == long)
        #expect(MCPSocket.connect(to: path + "x") == nil)
    }

    @Test func theAssistantGetsAValidConfiguration() throws {
        let text = "{" + AssistantSettings.configuration(program: #"/Applications/A "b".app/Contents/MacOS/Scripter"#) + "}"
        let server = (try JSONSerialization.jsonObject(with: Data(text.utf8)) as? [String: [String: Any]])?["scripter"]
        #expect(server?["command"] as? String == #"/Applications/A "b".app/Contents/MacOS/Scripter"# && server?["args"] as? [String] == ["--mcp"])
    }

    @Test func languagesGoByTheirOwnName() {
        #expect(LanguageSettings.currentName("hu") == "Magyar" && LanguageSettings.currentName("de") == "Deutsch")
    }
}

/// The assistant's edits in a real text view, with undo steps that end with the event loop's turn, as in the app.
@MainActor
@Suite struct AssistantEditTests {
    @MainActor final class Script {
        let controller = EditorController()
        let undo = UndoManager()
        init(_ text: String) {
            controller.undoManagerProvider = { [undo] in undo }
            controller.load(text)
            controller.textView.frame = NSRect(x: 0, y: 0, width: 800, height: 600)
        }
        var text: String { controller.text }
        /// The end of an event, which closes the undo step.
        func turn() {
            RunLoop.main.run(until: Date() + 0.01)
            #expect(undo.groupingLevel == 0)
        }
        func insert(_ text: String, after scene: String? = nil) throws -> String {
            defer { turn() }
            return AssistantEdits.apply(try MCPText.inserting(text, into: controller.text, afterScene: scene), to: controller).text
        }
        func replace(_ old: String, _ new: String) throws -> String {
            defer { turn() }
            return AssistantEdits.apply(try MCPText.replacing(old, with: new, in: controller.text), to: controller).text
        }
        func undoLast() -> MCPReply {
            defer { turn() }
            return AssistantEdits.undoLast(in: controller)
        }
        func userReplaces(_ old: String, _ new: String) {
            let range = (text as NSString).range(of: old)
            #expect(range.location != NSNotFound)
            controller.textView.insertText(new, replacementRange: range)
            turn()
        }
        func userTypes(_ text: String) {
            // As the keyboard does it: at the caret, letter by letter, which the text view joins into one step.
            controller.textView.setSelectedRange(NSRange(location: (self.text as NSString).length, length: 0))
            for letter in text {
                controller.textView.insertText(String(letter), replacementRange: NSRange(location: NSNotFound, length: 0))
                turn()
            }
        }
    }

    private let source = "BELSŐ. A\n\nAnna ül.\n\nBELSŐ. B\n\nBence áll.\n\nKÜLSŐ. C\n\nVége.\n"
    private let end = " The user can undo it in Scripter."

    @Test func insertionNamesTheNewScene() throws {
        let middle = Script(source)
        #expect(try middle.insert("BELSŐ. FOLYOSÓ - ESTE\n\nŐ fut.", after: "1")
                == "Added scene 2, BELSŐ. FOLYOSÓ - ESTE. Later scenes were renumbered: old 2–3 are now 3–4." + end)
        #expect(MCPText.outline(of: FountainParser.parse(middle.text), source: middle.text).contains("2. BELSŐ. FOLYOSÓ - ESTE\n3. BELSŐ. B\n4. KÜLSŐ. C"))
        #expect(try Script(source).insert("BELSŐ. D\n\nŰr.", after: "2") == "Added scene 3, BELSŐ. D. Later scenes were renumbered: old 3 is now 4." + end)
        #expect(try Script(source).insert("KÜLSŐ. ŰRHAJÓ\n\nCsend.") == "Added scene 4, KÜLSŐ. ŰRHAJÓ." + end)
        #expect(try Script(source).insert("Bence leül.", after: "2") == "Edited scene 2, BELSŐ. B." + end)
        #expect(try Script("").insert("BELSŐ. ELSŐ\n\nŐ.") == "Added scene 1, BELSŐ. ELSŐ." + end)
        #expect(try Script("").insert("Csak szöveg.") == "Edited the text, which has no scenes." + end)
        // The same heading again: it is still the inserted one that is new.
        #expect(try Script(source).insert("BELSŐ. B\n\nMás.", after: "1") == "Added scene 2, BELSŐ. B. Later scenes were renumbered: old 2–3 are now 3–4." + end)
    }

    @Test func replacementNamesTheScenes() throws {
        #expect(try Script(source).replace("BELSŐ. A", "BELSŐ. NULLA\n\nŰr.\n\nBELSŐ. A")
                == "Added scene 1, BELSŐ. NULLA. Later scenes were renumbered: old 1–3 are now 2–4." + end)
        #expect(try Script(source).replace("BELSŐ. B\n\nBence áll.\n\n", "") == "Removed old scene 2, BELSŐ. B. Later scenes were renumbered: old 3 is now 2." + end)
        #expect(try Script(source).replace("Bence áll.", "Bence őrjöng.") == "Edited scene 2, BELSŐ. B." + end)
        #expect(try Script(source).replace("KÜLSŐ. C", "KÜLSŐ. TETŐ") == "Changed the heading of scene 3, KÜLSŐ. TETŐ (it was KÜLSŐ. C)." + end)
        #expect(try Script("Title: Tűz\n\n" + source).replace("Tűz", "Őr") == "Edited the text before the first scene." + end)
    }

    @Test func numbersAreThoseOfTheOutline() throws {
        let script = Script("BELSŐ. A\n\nA.\n\nBELSŐ. B\n\nB.\n\nBELSŐ. C #12A#\n\nC.\n\nBELSŐ. D\n\nD.")
        #expect(try script.insert("BELSŐ. ÚJ #1A#\n\nÚj.", after: "1") == "Added scene 1A, BELSŐ. ÚJ. Later scenes were renumbered: old 2 is now 3, old 4 is now 5." + end)
        #expect(try script.replace("C.", "Ő.") == "Edited scene 12A, BELSŐ. C." + end)
        #expect(MCPText.outline(of: FountainParser.parse(script.text), source: script.text).contains("1A. BELSŐ. ÚJ\n3. BELSŐ. B\n12A. BELSŐ. C\n5. BELSŐ. D"))
    }

    @Test func undoesStepByStepAndTheUserCanRedo() throws {
        let script = Script(source)
        _ = try script.insert("BELSŐ. ŐRSÉG\n\nŰrlap.", after: "1")
        let first = script.text
        _ = try script.replace("Bence áll.", "Bence őrjöng.")
        let second = script.text
        #expect(script.undoLast() == MCPReply("Undid your last edit. The text of scene 3, BELSŐ. B was restored. The user can redo it in Scripter."))
        #expect(script.text == first)
        #expect(script.undoLast() == MCPReply("Undid your last edit. The added scene 2, BELSŐ. ŐRSÉG was removed. Later scenes were renumbered: old 3–4 are now 2–3. The user can redo it in Scripter."))
        #expect(script.text == source)
        let none = script.undoLast()
        #expect(none.isError && none.text.hasPrefix("There is no edit of yours") && script.text == source)
        script.undo.redo(); script.turn()
        #expect(script.text == first)
        script.undo.redo(); script.turn()
        #expect(script.text == second)
        // What the user has redone is the assistant's again.
        #expect(!script.undoLast().isError && script.text == first)
    }

    @Test func undoTellsWhatCameBack() throws {
        func undone(_ source: String, _ edit: (Script) throws -> String) throws -> String {
            let script = Script(source)
            _ = try edit(script)
            let reply = script.undoLast()
            #expect(!reply.isError && script.text == source)
            let start = "Undid your last edit. ", end = " The user can redo it in Scripter."
            #expect(reply.text.hasPrefix(start) && reply.text.hasSuffix(end))
            return String(reply.text.dropFirst(start.count).dropLast(end.count))
        }
        #expect(try undone(source) { try $0.replace("BELSŐ. B\n\nBence áll.\n\n", "") } == "Scene 2, BELSŐ. B is back. Later scenes were renumbered: old 2 is now 3.")
        #expect(try undone(source) { try $0.replace("BELSŐ. A\n\nAnna ül.\n\nBELSŐ. B\n\nBence áll.\n\n", "") }
                == "Scenes 1, BELSŐ. A; 2, BELSŐ. B are back. Later scenes were renumbered: old 1 is now 3.")
        #expect(try undone(source) { try $0.insert("BELSŐ. Ő\n\nŰr.\n\nBELSŐ. Ű\n\nŐr.") } == "The added scenes 4, BELSŐ. Ő; 5, BELSŐ. Ű were removed.")
        #expect(try undone(source) { try $0.insert("Bence leül.", after: "2") } == "The text of scene 2, BELSŐ. B was restored.")
        #expect(try undone(source) { try $0.replace("KÜLSŐ. C", "KÜLSŐ. TETŐ") } == "The heading of scene 3, KÜLSŐ. C (it was KÜLSŐ. TETŐ) was restored.")
        #expect(try undone("Title: Tűz\n\n" + source) { try $0.replace("Tűz", "Őr") } == "Restored the text before the first scene.")
        #expect(try undone("") { try $0.insert("Csak szöveg.") } == "Restored the text, which has no scenes.")
        #expect(try undone("BELSŐ. A #12A#\n\nŐ.\n\nKÜLSŐ. B") { try $0.replace("BELSŐ. A #12A#\n\nŐ.\n\n", "") }
                == "Scene 12A, BELSŐ. A is back. Later scenes were renumbered: old 1 is now 2.")
    }

    @Test func eachEditIsOneStepForTheUser() throws {
        let script = Script(source)
        _ = try script.insert("Első.")
        let first = script.text
        _ = try script.insert("Második.")
        script.undo.undo(); script.turn()
        #expect(script.text == first)
        script.undo.undo(); script.turn()
        #expect(script.text == source && script.undoLast().isError)
        // Before the last step is closed, nothing can become part of it.
        let edit = try MCPText.inserting("Első.", into: script.text, afterScene: nil)
        #expect(!AssistantEdits.apply(edit, to: script.controller).isError)
        #expect(AssistantEdits.apply(try MCPText.inserting("Második.", into: script.text, afterScene: nil), to: script.controller).isError)
        #expect(AssistantEdits.undoLast(in: script.controller).isError && script.text == edit.text)
        script.turn()
    }

    @Test func neverUndoesWhatTheUserDid() throws {
        let script = Script(source)
        script.userTypes("Elő")
        #expect(script.undoLast().isError)
        _ = try script.insert("Asszisztens.")
        let edited = script.text
        script.userTypes("ő")
        let typed = script.text
        let refused = script.undoLast()
        #expect(refused.isError && refused.text.contains("the user has changed the screenplay") && script.text == typed)
        // The user takes back their own change: the assistant's edit is the last one again, and what is under it stays.
        script.undo.undo(); script.turn()
        #expect(script.text == edited && !script.undoLast().isError)
        let before = script.text
        #expect(script.undoLast().isError && script.text == before && before.contains("Elő"))
    }

    /// Whatever the user did, wherever it is, and also if the text is the same again in the end.
    @Test(arguments: ["before", "inside", "after", "deletes the edit", "there and back", "after undoing it"])
    func theUsersTextIsLeftAlone(_ what: String) throws {
        let script = Script(source)
        _ = try script.insert("Asszisztens szövege.", after: "2")
        switch what {
        case "before": script.userReplaces("Anna ül.", "Anna fekszik.")
        case "inside": script.userReplaces("szövege", "átírt szövege")
        case "after": script.userReplaces("Vége.", "Nincs vége.")
        case "deletes the edit": script.userReplaces("Asszisztens szövege.\n\n", "")
        case "there and back":
            script.userReplaces("Vége.", "")
            script.userReplaces("KÜLSŐ. C\n\n", "KÜLSŐ. C\n\nVége.")
        default:
            script.undo.undo(); script.turn()
            script.userReplaces("Vége.", "Nincs vége.")
        }
        let typed = script.text
        for _ in 1...2 {
            let refused = script.undoLast()
            #expect(refused.isError && script.text == typed && script.undo.canUndo)
            #expect(refused.text.hasPrefix(what == "after undoing it" ? "There is no edit of yours to undo"
                                           : "Nothing was undone: the user has changed the screenplay since your last edit."))
        }
    }

    // MARK: Versions

    private func version(_ name: String, _ text: String, _ time: TimeInterval = 1_800_000_000) -> ScriptSnapshot {
        ScriptSnapshot(name: name, text: text, date: Date(timeIntervalSince1970: time))
    }

    private func restore(_ name: String, _ script: Script, _ library: SnapshotLibrary) throws -> MCPReply {
        defer { script.turn() }
        return AssistantEdits.restore(try MCPText.snapshot(name, in: library.items), in: script.controller, library: library)
    }

    @Test func listsVersionsNewestFirst() {
        #expect(MCPText.list(of: []).hasPrefix("This screenplay has no saved versions."))
        let old = version("Ősi", source), new = version("Űrös", "", 1_800_009_000), middle = version("Közép", "BELSŐ. A\n\nŐ ül.", 1_800_005_000)
        let lines = MCPText.list(of: [old, new, middle]).components(separatedBy: "\n")
        #expect(lines.count == 3)
        #expect(lines[0].hasPrefix("\(new.id.uuidString): Űrös (20") && lines[0].hasSuffix(", 0 scenes, 0 words)"))
        #expect(lines[1].hasPrefix("\(middle.id.uuidString): Közép (") && lines[1].contains(", 1 scene, "))
        #expect(lines[2].hasPrefix("\(old.id.uuidString): Ősi (") && lines[2].contains(", 3 scenes, "))
        // Saved at the same moment: in the order of the app's list.
        let same = [version("Második", "b"), version("Első", "a")]
        #expect(MCPText.list(of: same).components(separatedBy: "\n")[0].contains("Második"))
    }

    @Test func restoresByIDAndByName() throws {
        let first = version("Őrült változat", "BELSŐ. ŰRHAJÓ\n\nŐ fut."), second = version("Másik", "Másik.")
        for name in [first.id.uuidString, first.id.uuidString.lowercased(), "Őrült változat", " őrült VÁLTOZAT "] {
            let script = Script(source), library = SnapshotLibrary(items: [second, first])
            let reply = try restore(name, script, library)
            #expect(!reply.isError && script.text == first.text)
            let backup = try #require(library.items.first)
            #expect(library.items == [backup, second, first] && backup.text == source && backup.name.hasSuffix("(Őrült változat)"))
            #expect(reply.text.hasPrefix("Restored Őrült változat. The screenplay now has 1 scene. The text from before was saved as \(backup.name), id \(backup.id.uuidString)."))
            #expect(reply.text.contains("get_outline"))
            #expect(SnapshotArchive.split(SnapshotArchive.join(body: script.text, snapshots: library.items)).snapshots.map(\.text) == library.items.map(\.text))
        }
    }

    @Test func refusesUnclearOrUnknownVersions() throws {
        let one = version("Kész", "Egy."), two = version("Kész", "Kettő.")
        let script = Script(source), library = SnapshotLibrary(items: [one, two])
        #expect(throws: MCPText.Failure(message: "Several saved versions have this name. Use the id from list_snapshots.")) { try restore("Kész", script, library) }
        #expect(throws: MCPText.Failure(message: "This screenplay has no saved version called Nincs. list_snapshots lists them.")) { try restore("Nincs", script, library) }
        #expect(script.text == source && library.items == [one, two] && !script.undo.canUndo)
        #expect(try !restore(two.id.uuidString, script, library).isError && script.text == "Kettő.")
    }

    @Test func restoringWhatIsThereChangesNothing() throws {
        let other = version("Más", "Más."), same = version("Ugyanez", source)
        let script = Script(source), library = SnapshotLibrary(items: [other, same])
        let reply = try restore("Ugyanez", script, library)
        #expect(!reply.isError && reply.text == "Nothing changed: the text is already the same as Ugyanez.")
        #expect(library.items == [other, same] && !script.undo.canUndo)
        #expect(SnapshotArchive.canKeep(version("Ő/ű */", "/* ő */ ű")) && SnapshotArchive.canKeep(version("", "")))
    }

    @Test func aRestoredVersionIsOneStep() throws {
        let kept = version("Ő", "KÜLSŐ. ŰR\n\nŐr.")
        let script = Script(source), library = SnapshotLibrary(items: [kept])
        _ = try restore("Ő", script, library)
        script.undo.undo(); script.turn()
        #expect(script.text == source && !script.undo.canUndo)
        script.undo.redo(); script.turn()
        #expect(script.text == kept.text)
        let reply = script.undoLast()
        #expect(!reply.isError && reply.text.hasPrefix("Undid your last edit. ") && script.text == source)
        script.undo.redo(); script.turn()
        #expect(script.text == kept.text && library.items.count == 2 && library.items.last == kept)
        // After the user's change it stays.
        script.userTypes(" Új.")
        let typed = script.text
        #expect(script.undoLast().isError && script.text == typed)
    }

    /// From the versions' list in the window, and by the assistant.
    private enum Way: CaseIterable { case window, assistant }

    private func restore(_ snapshot: ScriptSnapshot, _ script: Script, _ library: SnapshotLibrary, by way: Way,
                         canKeep: (ScriptSnapshot) -> Bool = SnapshotArchive.canKeep) -> (failed: Bool, text: String) {
        defer { script.turn() }
        if way == .window {
            return (SnapshotRestore.run(snapshot, in: script.controller, library: library, canKeep: canKeep) == .notSaved, "")
        }
        let reply = AssistantEdits.restore(snapshot, in: script.controller, library: library, canKeep: canKeep)
        return (reply.isError, reply.text)
    }

    @Test func bothWaysOfRestoringSaveOnlyWhatIsNotSavedYet() throws {
        for way in Way.allCases {
            let target = version("Ő", "KÜLSŐ. ŰR\n\nŐr."), script = Script(source), library = SnapshotLibrary(items: [target])
            #expect(!restore(target, script, library, by: way).failed)
            let backup = try #require(library.items.first)
            #expect(library.items == [backup, target] && backup.text == source && script.text == target.text)
            script.undo.undo(); script.turn()
            #expect(script.text == source && !script.undo.canUndo)
            script.undo.redo(); script.turn()
            #expect(script.text == target.text && library.items.count == 2)
            script.undo.undo(); script.turn()

            // The text is in the backup now: no second one, and the versions stay as they are, equal ones too.
            let twin = version("Ugyanaz", source), more = SnapshotLibrary(items: [backup, twin, target])
            let again = restore(target, script, more, by: way, canKeep: { _ in false })
            #expect(!again.failed && script.text == target.text && more.items == [backup, twin, target])
            if way == .assistant {
                #expect(again.text.contains("No new version was needed, as the text from before is already saved as \(backup.name), id \(backup.id.uuidString)."))
            }
            script.undo.undo(); script.turn()
            #expect(script.text == source)
            script.undo.redo(); script.turn()
            #expect(script.text == target.text)
        }
    }

    /// What the user typed right before is a step of its own, which neither restoring nor the assistant's edits take along.
    @Test func typingBeforeIsAStepOfItsOwn() throws {
        for start in ["", source] {
            for way in Way.allCases {
                let target = version("Ő", "KÜLSŐ. ŰR\n\nŐr."), script = Script(start), library = SnapshotLibrary(items: [target])
                script.userTypes("Még nem mentett")
                let typed = script.text
                #expect(!restore(target, script, library, by: way).failed)
                script.undo.undo(); script.turn()
                #expect(script.text == typed, "\(way)")
                script.undo.redo(); script.turn()
                #expect(script.text == target.text, "\(way)")
            }
            let script = Script(start)
            script.userTypes("Még nem mentett")
            let typed = script.text
            _ = try script.insert("Ő új.")
            #expect(!script.undoLast().isError && script.text == typed)
            _ = try script.replace("nem mentett", "nem ő mentett")
            #expect(!script.undoLast().isError && script.text == typed)
        }
    }

    @Test func neitherWayRestoresWithoutTheBackup() {
        for way in Way.allCases {
            let target = version("Ő", "Őr."), script = Script(source), library = SnapshotLibrary(items: [target])
            #expect(restore(target, script, library, by: way, canKeep: { _ in false }).failed)
            #expect(script.text == source && library.items == [target] && !script.undo.canUndo)
        }
    }

    @Test func onlyExactlyTheSameTextCountsAsSaved() {
        let composed = "\u{151}", decomposed = "o\u{30B}"
        #expect(composed == decomposed)
        let library = SnapshotLibrary(items: [version("A", composed)])
        #expect(library.version(withText: composed) != nil && library.version(withText: decomposed) == nil && library.version(withText: composed + "\n") == nil)
    }

    @Test func restoresAnEmptyVersion() throws {
        let script = Script(source), library = SnapshotLibrary(items: [version("Üres", "")])
        #expect(try restore("Üres", script, library).text.contains("now has no scenes.") && script.text.isEmpty && library.items[0].text == source)
        #expect(!script.undoLast().isError && script.text == source)
    }

    @Test func versionsStayWithTheirScreenplay() throws {
        let one = Script(source), two = Script("Második."), mine = version("Enyém", "Első ő."), theirs = version("Övé", "Másik ű.")
        let library = SnapshotLibrary(items: [mine]), other = SnapshotLibrary(items: [theirs])
        #expect(throws: MCPText.Failure.self) { try restore("Övé", one, library) }
        #expect(throws: MCPText.Failure.self) { try restore(theirs.id.uuidString, one, library) }
        #expect(one.text == source)
        _ = try restore("Enyém", one, library)
        #expect(one.text == "Első ő." && two.text == "Második." && other.items == [theirs])
    }

    /// Typed into a heading it would become capitals; the assistant's text and a version stay as they are.
    @Test func textStaysAsItWasGiven() throws {
        let script = Script(source)
        #expect(try script.replace("BELSŐ. B", "Csak ő ül") .hasPrefix("Removed old scene 2, BELSŐ. B."))
        #expect(script.text.contains("Csak ő ül"))
        #expect(!script.undoLast().isError && script.text == source)
    }

    @Test func undoStaysInItsOwnScreenplay() throws {
        let one = Script(source), two = Script(source)
        _ = try one.insert("Egy.")
        _ = try two.insert("Kettő.")
        let other = two.text
        #expect(!one.undoLast().isError && one.text == source && two.text == other)
        #expect(one.undoLast().isError && two.text == other)
    }
}

struct UpdaterTests {
    private func version(_ text: String) -> AppVersion { AppVersion(text)! }

    private func release(_ name: String, url: String? = nil, digest: String? = "sha256:AB12") -> Data {
        let asset = ["name": name, "browser_download_url": url ?? UpdateOffer.downloads + "v9/" + name, "digest": digest]
        let other = ["name": "Scripter-Setup.exe", "browser_download_url": UpdateOffer.downloads + "v9/Scripter-Setup.exe"]
        return try! JSONSerialization.data(withJSONObject: ["tag_name": "v9", "assets": [other, asset.compactMapValues { $0 }]])
    }

    @Test func versionsCompareByNumber() {
        #expect(version("1.0") < version("1.0.1") && version("1.0.1") < version("1.1"))
        #expect(version("1.9") < version("1.10") && version("1.10") < version("2.0"))
        #expect(version("1.1") == version("1.1.0"))
        for text in ["", "v1.1", "1.", "1..2", "1.1-beta", "-1.0", "1.2.3.4.5"] { #expect(AppVersion(text) == nil) }
    }

    @Test func onlyANewerDiskImageIsOffered() throws {
        let offer = try UpdateOffer.find(in: release("Scripter-1.1.dmg"), newerThan: version("1.0.1"))
        #expect(offer?.version == version("1.1") && offer?.sha256 == "ab12")
        #expect(try UpdateOffer.find(in: release("Scripter-1.1.dmg"), newerThan: version("1.1")) == nil)
        #expect(try UpdateOffer.find(in: release("Scripter-1.1.dmg"), newerThan: version("1.2")) == nil)
        #expect(try UpdateOffer.find(in: release("Scripter-9.zip"), newerThan: version("1.0")) == nil)
    }

    @Test func aReleaseThatCannotBeCheckedIsRefused() {
        let elsewhere = "https://github.com/somebody/Scripter/releases/download/v9/Scripter-9.dmg"
        #expect(throws: UpdateError.damaged) { try UpdateOffer.find(in: release("Scripter-9.dmg", url: elsewhere), newerThan: version("1.0")) }
        #expect(throws: UpdateError.damaged) { try UpdateOffer.find(in: release("Scripter-9.dmg", digest: nil), newerThan: version("1.0")) }
        #expect(throws: UpdateError.unreachable) { try UpdateOffer.find(in: Data("<html>".utf8), newerThan: version("1.0")) }
    }

    @MainActor @Test func checksAreDueByTheChosenFrequency() {
        let now = Date(), day = 86400.0
        #expect(Updater.Frequency.daily.isDue(last: nil, now: now))
        #expect(!Updater.Frequency.manual.isDue(last: nil, now: now))
        #expect(Updater.Frequency.daily.isDue(last: now - day, now: now) && !Updater.Frequency.daily.isDue(last: now - day / 2, now: now))
        #expect(Updater.Frequency.weekly.isDue(last: now - 8 * day, now: now) && !Updater.Frequency.weekly.isDue(last: now - 6 * day, now: now))
        #expect(!Updater.Frequency.monthly.isDue(last: now - 29 * day, now: now))
        #expect(Updater.Frequency.daily.isDue(last: now + day, now: now))
    }

    @Test func aDamagedDownloadIsNotOpened() throws {
        let image = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString + ".dmg")
        try Data("nem lemezkép".utf8).write(to: image)
        defer { try? FileManager.default.removeItem(at: image) }
        let offer = UpdateOffer(version: version("9"), url: image, sha256: "00")
        #expect(throws: UpdateError.damaged) { try UpdateInstaller.unpack(image, offer: offer, for: image, identifier: "x") }
    }
}
