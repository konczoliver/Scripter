using System.Diagnostics;
using System.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Scripter.Core;
using K = Scripter.Core.ElementKind;

namespace Scripter.App;

/// <summary>Runs the app's real editor control end to end, the counterpart of the EditorTests and SelfTest of the macOS
/// app: `Scripter.exe --selftest result.txt`. Typing goes through the document's own typing simulation, so it
/// takes the same path as key presses.</summary>
internal static class SelfTest
{
    private sealed class Harness : Window
    {
        public ScriptEditorView Editor { get; } = new();
        public Harness()
        {
            Content = Editor;
            Activate();
        }
    }

    public static async void Start(string output)
    {
        var log = new StringBuilder();
        int failures = 0;
        void Check(bool ok, string name, string detail = "")
        {
            log.AppendLine((ok ? "ok    " : "FAIL  ") + name + (ok || detail.Length == 0 ? "" : " :: " + detail.Replace("\n", "\\n")));
            if (!ok) failures++;
            File.WriteAllText(output, log.ToString());
        }
        void Same(string actual, string expected, string name) => Check(actual == expected, name, $"got [{actual}], expected [{expected}]");

        try
        {
            Strings.Language = "hu";
            var window = new Harness();
            var e = window.Editor;
            await Task.Delay(800);
            e.AttachForTest();

            void Type(string text)
            {
                foreach (var g in text.Graphemes())
                {
                    e.Box.Document.Selection.TypeText(g);
                    // What TextChanged does when the event loop runs, as it does between real key presses.
                    e.SyncFromDocument();
                }
            }
            void Reset(string text = "")
            {
                e.Load(text);
                e.SetSelection(text.Length);
            }
            K[] Kinds() => e.Parsed.Lines.Select(l => l.Kind).ToArray();
            bool KindsAre(params K[] want) => Kinds().SequenceEqual(want);

            // The document's view of offsets and line ends.
            Reset("Egy\n\nKettő\n");
            Same(e.Text, "Egy\n\nKettő\n", "load keeps the text");
            Reset("");
            Same(e.Text, "", "empty document reads back empty");
            Reset("{a} \\ *b* _c_ 世界\tx\n\nb");
            Same(e.Text, "{a} \\ *b* _c_ 世界\tx\n\nb", "special characters survive loading");
            Reset("𝒜 Ő\nb");
            Same(e.Text, "𝒜 Ő\nb", "surrogates keep their offsets");

            Reset();
            Type("belső. ház");
            e.PressEnter();
            Type("Anna bejön.");
            e.PressEnter();
            Type("ANNA");
            e.PressEnter();
            Type("Szia!");
            e.PressEnter();
            Same(e.Text, "BELSŐ. HÁZ\n\nAnna bejön.\n\nANNA\nSzia!\n\n", "writes a whole scene with the keyboard");
            Check(KindsAre(K.SceneHeading, K.Blank, K.Action, K.Blank, K.Character, K.Dialogue, K.Blank, K.Blank), "scene kinds", string.Join(",", Kinds()));

            Reset();
            e.PressTab();
            Same(e.Text, "@", "tab makes a forced cue");
            Type("éva");
            e.PressEnter();
            Type("Helló");
            Same(e.Text, "ÉVA\nHelló", "typed cue is uppercased and the marker goes");
            Check(e.CurrentKind == K.Dialogue, "caret is in dialogue", e.CurrentKind.ToString());

            Reset("ANNA\n");
            e.PressTab();
            Type("halkan");
            e.PressEnter();
            Type("Szia!");
            Same(e.Text, "ANNA\n(halkan)\nSzia!", "parenthetical written with tab stays closed");
            Check(KindsAre(K.Character, K.Parenthetical, K.Dialogue), "parenthetical kinds", string.Join(",", Kinds()));

            Reset("ANNA\n(halkan)\nSzia!\n");
            e.SetSelection(12);
            Type(", dühösen");
            e.PressEnter();
            Same(e.Text, "ANNA\n(halkan, dühösen)\nSzia!\n", "editing a parenthetical keeps the dialogue attached");
            Check(e.CaretPosition == 23, "caret moved to the dialogue", e.CaretPosition.ToString());
            Check(e.CurrentKind == K.Dialogue, "kind after leaving the parenthetical", e.CurrentKind.ToString());

            Reset("ANNA\n(halkan)\nSzia!");
            e.SetSelection(12);
            e.PressEnter();
            Check(e.CaretPosition == 14, "moving out of a parenthesis moves the caret", e.CaretPosition.ToString());
            Check(!e.CanUndo, "and is not an edit");

            Reset("ANNA\nSzia.\n\nBENCE\nÜdv, Anna!\n");
            e.SelectCharacter("ANNA");
            Check(e.Occurrences.Count == 2 && e.CurrentOccurrence == 0, "character occurrences");
            Check(e.CaretPosition == 4, "goes to the first occurrence", e.CaretPosition.ToString());
            e.FindNext(true);
            Check(e.CurrentOccurrence == 1, "find next");
            e.FindNext(true);
            Check(e.CurrentOccurrence == 0, "find next wraps");
            e.StepOccurrence(-1);
            Check(e.CurrentOccurrence == 1, "step back");
            var marked = e.Box.Document.GetRange(0, 1).CharacterFormat.BackgroundColor;
            Check(marked.A != 0, "occurrence is highlighted", marked.ToString());
            e.PressEscape();
            Check(e.SelectedCharacter == null && !e.HasSelection, "escape clears");
            var unmarked = e.Box.Document.GetRange(0, 1).CharacterFormat.BackgroundColor;
            Check(unmarked != marked, "highlight is gone", unmarked.ToString());

            Reset("ANNA\nSzia.\n\nÜdv, Anna!\n");
            e.SelectCharacter("ANNA");
            e.SetSelection(0);
            e.InsertAtCaret("Nyitás.\n\n");
            e.UpdateOutline();
            Check(e.Occurrences.Select(o => o.Range.Location).SequenceEqual([9, 26]), "occurrences follow edits", string.Join(",", e.Occurrences.Select(o => o.Range.Location)));
            e.SelectCharacter(null);

            Reset("Alma egy.\n\nAlma kettő.");
            e.SetSelection(5);
            e.Search("alma");
            Check(e.Occurrences.Count == 2 && e.CurrentOccurrence == 1, "search starts at the caret");
            e.Search("");
            Check(e.SearchQuery == null && e.Occurrences.Count == 0, "empty search clears");
            e.Search("nincs ilyen");
            Check(e.CurrentOccurrence == null, "no match");
            e.SelectCharacter("ALMA");
            Check(e.SearchQuery == null, "a character selection ends the search");
            e.SelectCharacter(null);

            // Formatting survives what replaces text.
            double Indent()
            {
                int at = e.Text.IndexOf("Szia", StringComparison.Ordinal);
                return e.Box.Document.GetRange(at, at).ParagraphFormat.LeftIndent;
            }
            Reset("Title: Régi\n\nANNA\nSzia!");
            Check(Indent() > 0, "dialogue is indented", Indent().ToString());
            e.ReplaceAll("Title: Új\n\nANNA\nSzia!");
            Check(Indent() > 0, "stays after replacing all");
            e.Undo();
            Check(e.Text.StartsWith("Title: Régi", StringComparison.Ordinal) && Indent() > 0, "and after undo");
            e.Redo();
            Check(e.Text.StartsWith("Title: Új", StringComparison.Ordinal) && Indent() > 0, "and after redo");

            Reset("ANNA\nSzia");
            double dialogueIndent = e.Box.Document.GetRange(6, 6).ParagraphFormat.LeftIndent;
            double cueIndent = e.Box.Document.GetRange(0, 0).ParagraphFormat.LeftIndent;
            Check(cueIndent > dialogueIndent && dialogueIndent > 0, "cue sits right of the dialogue", $"{cueIndent} {dialogueIndent}");

            Reset("ANNAMÁRIA\nSzia.\n\n");
            Type("AN");
            Check(e.Text.EndsWith("ANNAMÁRIA", StringComparison.Ordinal), "completes a known name", e.Text);
            Check(e.SelectedRange.Length == 7, "completion is selected", e.SelectedRange.ToString());
            e.PressEnter();
            Same(e.Text, "ANNAMÁRIA\nSzia.\n\nANNAMÁRIA\n", "enter accepts the completion");

            Reset("ANNA\nSzia.\n\n");
            Type("ANT");
            Check(e.Text.EndsWith("\n\nANT", StringComparison.Ordinal), "typing over a completion replaces it", e.Text);

            Reset("Akció.\n\n");
            e.PressTab();
            Same(e.Text, "Akció.\n\n@", "tab");
            e.Undo();
            Same(e.Text, "Akció.\n\n", "undo restores text");
            e.Redo();
            Same(e.Text, "Akció.\n\n@", "redo");

            Reset("");
            e.InsertAtCaret("Egy.\n\nKettő.");
            Same(e.Text, "Egy.\n\nKettő.", "insert at caret");

            Reset("Eleje. Vége.");
            e.SetSelection(7);
            e.InsertAtCaret("Közepe. ");
            Same(e.Text, "Eleje. Közepe. Vége.", "insert in the middle");
            e.Undo();
            Same(e.Text, "Eleje. Vége.", "undo the insert");

            Reset("Első.");
            Type(" második");
            Type(" harmadik");
            e.Undo();
            Check(e.Text.Length < "Első. második harmadik".Length && e.Text.StartsWith("Első.", StringComparison.Ordinal), "undo takes back a word at a time", e.Text);

            Reset("BELSŐ. HÁZ\n\nANNA\nSzia\n\nKÜLSŐ. KERT");
            e.UpdateOutline();
            Check(e.Scenes.Count == 2 && e.Characters.Select(c => c.Name).SequenceEqual(["ANNA"]) && e.Stats.Scenes == 2 && e.Stats.Pages == 1, "scenes and stats");

            Reset("Akció.");
            var page = new TitlePage { Title = "Cím" };
            e.ReplaceAll(page.AppliedTo(e.Text));
            Same(e.Text, "Title: Cím\n\nAkció.", "title page");
            e.Undo();
            Same(e.Text, "Akció.", "title page is undoable");

            // Themes recolor without touching the text.
            Reset("BELSŐ. HÁZ\n\nANNA\nSzia!");
            foreach (var theme in EditorTheme.All)
            {
                foreach (bool dark in new[] { false, true })
                {
                    e.SetTheme(theme, dark);
                    var color = e.Box.Document.GetRange(12, 13).CharacterFormat.ForegroundColor;
                    uint want = theme.Palette(dark).Character;
                    bool same = color.R == (byte)(want >> 16) && color.G == (byte)(want >> 8) && color.B == (byte)want;
                    Check(same, $"theme {theme.Id}/{(dark ? "dark" : "light")} colors the cue", color.ToString());
                }
            }
            Same(e.Text, "BELSŐ. HÁZ\n\nANNA\nSzia!", "themes leave the text alone");
            e.SetTheme(EditorTheme.Classic, false);

            // A far scene comes to the top of the view, and the margins belong to the text.
            Reset(string.Concat(Enumerable.Repeat("BELSŐ. SZOBA" + (char)10 + (char)10 + "Cselekmény." + (char)10 + (char)10, 200)));
            e.UpdateOutline();
            await Task.Delay(300);
            e.Reveal(e.Scenes[150]);
            await Task.Delay(500);
            double wanted = e.DocumentTop(e.Scenes[150].Location) - 16;
            Check(wanted > 300 && Math.Abs(e.VerticalOffset - wanted) < 2, "reveal puts the scene at the top", $"{e.VerticalOffset} / {wanted}");
            // Again from there, and to a scene further up: the result must not depend on where the view was.
            e.Reveal(e.Scenes[150]);
            await Task.Delay(300);
            Check(Math.Abs(e.VerticalOffset - wanted) < 2, "revealing it again stays", $"{e.VerticalOffset} / {wanted}");
            e.Reveal(e.Scenes[20]);
            await Task.Delay(300);
            double wanted20 = e.DocumentTop(e.Scenes[20].Location) - 16;
            Check(Math.Abs(e.VerticalOffset - wanted20) < 2, "reveal goes back up as well", $"{e.VerticalOffset} / {wanted20}");
            Reset("Egy." + (char)10 + (char)10 + "Kettő.");
            Check(e.Box.Document.GetRange(0, 1).ParagraphFormat.SpaceBefore > 30, "first line has the margin");
            Check(e.Box.Document.GetRange(6, 7).ParagraphFormat.SpaceAfter > 40, "last line has the margin");
            e.InsertAtCaret((char)10 + "Három.");
            Check(e.Box.Document.GetRange(6, 7).ParagraphFormat.SpaceAfter == 0, "the old last line gives it up");
            Check(e.Box.Document.GetRange(e.Text.Length - 1, e.Text.Length).ParagraphFormat.SpaceAfter > 40, "the new last line takes it");

            // Page and line keys.
            string pageLine = "BELSŐ. SZOBA" + (char)10 + (char)10 + "Egy elég hosszú cselekménysor, ami a papíron biztosan több sorba törik, mert sok szó van benne egymás után." + (char)10 + (char)10;
            Reset(string.Concat(Enumerable.Repeat(pageLine, 120)));
            e.SetSelection(0);
            await Task.Delay(400);
            double pageStart = e.VerticalOffset;
            e.Navigate(Windows.System.VirtualKey.PageDown, false, false);
            await Task.Delay(200);
            int afterPage = e.CaretPosition;
            Check(afterPage > 0, "Page Down moves the caret", afterPage.ToString());
            Check(e.VerticalOffset > pageStart + 100, "and scrolls at the first press", e.VerticalOffset.ToString());
            double onePage = e.VerticalOffset;
            e.Navigate(Windows.System.VirtualKey.PageDown, false, false);
            await Task.Delay(200);
            Check(e.VerticalOffset > onePage + 100 && e.CaretPosition > afterPage, "and again", e.VerticalOffset.ToString());
            e.Navigate(Windows.System.VirtualKey.PageUp, false, false);
            await Task.Delay(200);
            Check(Math.Abs(e.VerticalOffset - onePage) < 2, "Page Up comes back by as much", e.VerticalOffset.ToString());
            Check(e.CaretPosition == afterPage, "with the caret", e.CaretPosition.ToString());
            e.Navigate(Windows.System.VirtualKey.PageDown, false, true);
            Check(e.SelectedRange.Length > 0 && e.SelectedRange.Location == afterPage, "Shift selects along the way", e.SelectedRange.ToString());
            e.SetSelection(pageLine.Length + "BELSŐ. SZOBA".Length + 2 + 10);
            e.Navigate(Windows.System.VirtualKey.Home, false, false);
            int lineStart = e.CaretPosition;
            Check(lineStart == pageLine.Length + "BELSŐ. SZOBA".Length + 2, "Home goes to the start of the line", lineStart.ToString());
            e.Navigate(Windows.System.VirtualKey.End, false, false);
            Check(e.CaretPosition > lineStart + 10 && e.CaretPosition < lineStart + 90, "End to the end of the line, not of the paragraph", (e.CaretPosition - lineStart).ToString());
            e.Navigate(Windows.System.VirtualKey.End, true, false);
            await Task.Delay(300);
            Check(e.CaretPosition == e.Text.Length, "Ctrl+End to the end of the text", e.CaretPosition.ToString());
            Check(e.VerticalOffset > onePage * 3, "and shows it", e.VerticalOffset.ToString());
            e.Navigate(Windows.System.VirtualKey.PageDown, false, false);
            Check(e.CaretPosition == e.Text.Length, "Page Down at the end stays there");
            e.Navigate(Windows.System.VirtualKey.Home, true, false);
            await Task.Delay(300);
            Check(e.CaretPosition == 0 && e.VerticalOffset < 1, "Ctrl+Home to the very top, margin included", e.VerticalOffset.ToString());
            e.Navigate(Windows.System.VirtualKey.PageUp, false, false);
            Check(e.CaretPosition == 0, "Page Up at the start stays there");
            Same(e.Text, string.Concat(Enumerable.Repeat(pageLine, 120)), "moving around changes no text");


            // The whole text going away, as a user does it, again and again.
            for (int round = 0; round < 12; round++)
            {
                Reset("BELSŐ. HÁZ" + (char)10 + (char)10 + "ANNA" + (char)10 + "Szia!");
                e.SelectAll();
                e.Box.Document.Selection.Delete(Microsoft.UI.Text.TextRangeUnit.Character, 0);
                e.SyncFromDocument();
                Type("Új.");
                e.PressEnter();
                e.SelectAll();
                e.Box.Document.Selection.Delete(Microsoft.UI.Text.TextRangeUnit.Character, 0);
                e.SyncFromDocument();
                e.Undo();
                e.ReplaceAll("");
                e.Undo();
                e.Redo();
                e.InsertAtCaret("Vissza.");
                await Task.Delay(30);
            }
            Same(e.Text, "Vissza.", "emptying and filling the text, by hand and by command");

            // A saved theme and text size arrive before the first text does.
            var early = new ScriptEditorView();
            early.SetFontSize(18);
            early.SetTheme(EditorTheme.Named("legal"), true);
            early.Load("ANNA\nSzia!");
            Same(early.Text, "ANNA\nSzia!", "a theme set before loading");

            // A read-only view takes no typing but does get styled.
            var viewer = new ScriptEditorView(readOnly: true);
            var host = new Grid();
            host.Children.Add(viewer);
            host.Children.Add(new TextBlock());
            viewer.Load("ANNA\nSzia!\n\nAkció.");
            Same(viewer.Text, "ANNA\nSzia!\n\nAkció.", "viewer shows the text");
            Check(viewer.Box.Document.GetRange(6, 6).ParagraphFormat.LeftIndent > 0, "viewer is styled");
            Check(viewer.Box.IsReadOnly, "viewer is read-only");

            // The real windows: their XAML has to load from what the build delivered.
            string sample = Path.Combine(Path.GetTempPath(), "scripter-selftest-" + Guid.NewGuid().ToString("N") + ".fountain");
            ScreenplayFile.Write(sample, "BELSŐ. HÁZ" + (char)10 + (char)10 + "Akció.", [new ScriptSnapshot("A", "Régi.")]);
            try
            {
                var document = new ScriptWindow(sample);
                document.Activate();
                await Task.Delay(1500);
                var first = document.Current;
                Same(first.EditorView.Text, "BELSŐ. HÁZ" + (char)10 + (char)10 + "Akció.", "a document window opens its file");
                Check(first.Library.Items.Count == 1 && first.Library.Items[0].Text == "Régi.", "and reads its snapshots");
                Check(first.EditorView.Box.Document.GetRange(0, 1).CharacterFormat.Name == "Courier New", "the text is in Courier New once the window is up");

                // Tabs: each with its own text, keeping its selection, and a blank one giving way to a file.
                first.EditorView.SetSelection(7);
                var blank = document.NewTab();
                await Task.Delay(400);
                Check(document.Documents.Count == 2 && ReferenceEquals(document.Current, blank), "a new tab comes to the front");
                Check(blank.IsUntouchedUntitled, "and is an untouched one");
                blank.EditorView.InsertAtCaret("Másik szöveg.");
                await Task.Delay(100);
                Check(blank.IsDirty && !first.IsDirty, "a change marks only its own tab");
                Same(first.EditorView.Text, "BELSŐ. HÁZ" + (char)10 + (char)10 + "Akció.", "the other tab keeps its text");
                document.Show(first);
                await Task.Delay(300);
                Check(first.EditorView.SelectedRange.Location == 7, "and its selection", first.EditorView.SelectedRange.ToString());
                Check(first.Opacity == 1 && blank.Opacity == 0 && first.IsHitTestVisible && !blank.IsHitTestVisible, "only the current tab shows and takes the pointer");
                Check(blank.ActualWidth > 0, "the other stays laid out, so that switching does not wrap its text again", blank.ActualWidth.ToString());
                Check(first.EditorView.Box.Document.GetRange(0, 1).CharacterFormat.Name == "Courier New", "and its font when it comes back");
                document.Show(blank);
                await Task.Delay(200);
                var hiddenFirst = document.NewTab();
                await Task.Delay(300);
                Check(hiddenFirst.EditorView.Text.Length == 0, "a third tab starts empty");
                await document.CloseTabAsync(hiddenFirst);
                Check(document.Documents.Count == 2, "closing a clean tab asks nothing");
                string second = Path.ChangeExtension(sample, ".txt");
                File.WriteAllText(second, "Másik fájl.");
                var clean = document.NewTab();
                await Task.Delay(200);
                document.OpenTab(second);
                await Task.Delay(500);
                Check(document.Documents.Count == 3 && !document.Documents.Contains(clean), "a file replaces the blank tab", document.Documents.Count.ToString());
                Check(document.Current.FilePath == second, "and is the one on show");
                File.Delete(second);
                blank.EditorView.ReplaceAll("");
                await Task.Delay(100);
                Check(blank.IsUntouchedUntitled, "emptied again, the tab counts as untouched");

                // A tab moves to another window with what is in it, and the window it left closes when empty.
                blank.EditorView.InsertAtCaret("Vándor szöveg.");
                blank.EditorView.SetSelection(3);
                var receiver = new ScriptWindow(null, withDocument: false);
                receiver.Activate();
                await Task.Delay(500);
                int before = document.Documents.Count;
                document.MoveDocument(blank, receiver);
                await Task.Delay(600);
                Check(receiver.Documents.Count == 1 && document.Documents.Count == before - 1, "a tab moves to another window");
                Same(blank.EditorView.Text, "Vándor szöveg.", "with its text");
                Check(blank.IsDirty, "and its unsaved state");
                Check(blank.EditorView.Box.Document.GetRange(0, 1).CharacterFormat.Name == "Courier New", "and its font");
                blank.EditorView.InsertAtCaret("x");
                await Task.Delay(100);
                Check(blank.EditorView.Text.Length == 15, "it can be edited there", blank.EditorView.Text);
                blank.EditorView.Undo();
                Same(blank.EditorView.Text, "Vándor szöveg.", "and undone");
                var closed = false;
                receiver.Closed += (_, _) => closed = true;
                receiver.MoveDocument(blank, document, 0);
                await Task.Delay(800);
                Check(closed, "the window left empty closes");
                Check(document.Documents.Contains(blank) && ReferenceEquals(document.Current, blank), "and the tab is back, at the front");
                Same(blank.EditorView.Text, "Vándor szöveg.", "still with its text");
                blank.EditorView.ReplaceAll("");
                await Task.Delay(100);


                // Emptying a long text, with nothing else going on.
                var emptied = document.NewTab();
                emptied.EditorView.InsertAtCaret(string.Concat(Enumerable.Repeat(pageLine, 200)));
                await Task.Delay(300);
                emptied.EditorView.ReplaceAll("");
                await Task.Delay(300);
                Check(emptied.IsUntouchedUntitled, "a long text can be emptied");
                await document.CloseTabAsync(emptied);
                await Task.Delay(200);

                // The preview takes the keyboard, and typing does not reach the text it covers.
                var previewing = document.NewTab();
                previewing.EditorView.InsertAtCaret(string.Concat(Enumerable.Repeat(pageLine, 200)));
                string covered = previewing.EditorView.Text;
                previewing.TogglePreview();
                await Task.Delay(1500);
                var pages = previewing.PreviewView;
                Check(pages.ScrollableHeight > 500, "the preview has pages to go through", pages.ScrollableHeight.ToString());
                pages.Navigate(Windows.System.VirtualKey.PageDown);
                await Task.Delay(300);
                double previewPage = pages.VerticalOffset;
                Check(previewPage > 100, "Page Down scrolls the preview", previewPage.ToString());
                pages.Navigate(Windows.System.VirtualKey.PageUp);
                await Task.Delay(300);
                Check(pages.VerticalOffset < 1, "Page Up comes back", pages.VerticalOffset.ToString());
                pages.Navigate(Windows.System.VirtualKey.End);
                await Task.Delay(300);
                Check(Math.Abs(pages.VerticalOffset - pages.ScrollableHeight) < 2, "End goes to the last page", pages.VerticalOffset.ToString());
                pages.Navigate(Windows.System.VirtualKey.Home);
                await Task.Delay(300);
                Check(pages.VerticalOffset < 1, "Home to the first", pages.VerticalOffset.ToString());
                var focused = FocusManager.GetFocusedElement(document.Content.XamlRoot);
                Check(focused is not RichEditBox, "the focus is not in the covered text", focused?.GetType().Name ?? "none");
                Same(previewing.EditorView.Text, covered, "which stays as it was");
                previewing.TogglePreview();
                await Task.Delay(300);
                Check(!previewing.IsPreviewing, "the preview closes");
                await Task.Delay(1500);
                Check(true, "the app goes on after closing the preview");
                previewing.EditorView.ReplaceAll("");
                await Task.Delay(100);
                Check(previewing.IsUntouchedUntitled, "the tab is empty again");
                await document.CloseTabAsync(previewing);
                Check(!document.Documents.Contains(previewing), "and closes");
                await Task.Delay(400);
                Check(true, "the app goes on after closing it");


                // A window waiting for a dragged tab gives up its caption for the time being, and gets it back.
                long captionArea = document.CaptionArea;
                Check(captionArea > 1000, "the window has an area that moves it", captionArea.ToString());
                document.SetAcceptingTab(true);
                await Task.Delay(400);
                Check(document.CaptionArea < 100, "not while a tab may be dropped there", document.CaptionArea.ToString());
                document.SetAcceptingTab(false);
                await Task.Delay(400);
                Check(document.CaptionArea == captionArea, "and it is back afterwards", document.CaptionArea.ToString());

                // The sidebar slides out and back.
                var sliding = document.Current;
                double open = sliding.SidebarWidthNow;
                Check(open > 100, "the sidebar is open", open.ToString());
                sliding.SetSidebarVisible(false, animate: true);
                await Task.Delay(60);
                double halfway = sliding.SidebarWidthNow;
                await Task.Delay(500);
                Check(sliding.SidebarWidthNow == 0, "it closes", sliding.SidebarWidthNow.ToString());
                log.AppendLine($"info  sidebar width on the way: {halfway:F0} of {open:F0}");
                sliding.SetSidebarVisible(true, animate: true);
                await Task.Delay(500);
                Check(Math.Abs(sliding.SidebarWidthNow - open) < 1, "and opens again", sliding.SidebarWidthNow.ToString());

                // A window a tab drag asked for and never used goes with the last real one, so nothing stays running unseen.
                var unused = App.NewHiddenWindow();
                var unusedClosed = false;
                unused.Closed += (_, _) => unusedClosed = true;
                App.NewWindow();
                await Task.Delay(500);
                Check(App.OpenWindows.Count() == 2, "an unused window waits hidden", App.OpenWindows.Count().ToString());
                App.OpenWindows.First(w => w.Documents.Count > 0).CloseWithoutAsking();
                await Task.Delay(500);
                Check(unusedClosed && !App.OpenWindows.Any(), "and closes with the last real window");

                // The theme reaches the window's shared brushes, and White Sheet takes it back.
                AppSettings.Current.EditorTheme = "blueprint";
                AppSettings.NotifyChanged();
                await Task.Delay(500);
                bool dark = document.IsDark;
                var chrome = EditorTheme.Named("blueprint").Chrome(dark);
                var tinted = ThemeChrome.Current("TextFillColorPrimaryBrush", dark);
                Check(tinted == ThemeChrome.ToColor(chrome.Text), "a theme colors the text of the window", tinted?.ToString() ?? "no brush");
                var accent = ThemeChrome.Current("AccentFillColorDefaultBrush", dark);
                Check(accent == ThemeChrome.ToColor(chrome.Accent), "and its accent", accent?.ToString() ?? "no brush");
                var other = ThemeChrome.Current("TextFillColorPrimaryBrush", !dark);
                Check(other != ThemeChrome.ToColor(EditorTheme.Named("blueprint").Chrome(!dark).Text), "the other mode's set stays the system's until needed", other?.ToString() ?? "no brush");
                log.AppendLine("info  resources replaced by a theme: " + ThemeChrome.ReplacedCount);
                Check(ThemeChrome.ReplacedCount > 100, "a theme reaches the controls' own resources", ThemeChrome.ReplacedCount.ToString());
                AppSettings.Current.EditorTheme = "sheet";
                AppSettings.NotifyChanged();
                await Task.Delay(500);
                var restored = ThemeChrome.Current("TextFillColorPrimaryBrush", dark);
                Check(restored != null && restored != ThemeChrome.ToColor(chrome.Text), "White Sheet gives back the system's colors", restored?.ToString() ?? "no brush");

                document.CloseWithoutAsking();
                var welcome = new WelcomeWindow();
                welcome.Activate();
                await Task.Delay(500);
                welcome.Close();
                Check(true, "the welcome window opens");
            }
            finally
            {
                File.Delete(sample);
            }

            // Speed. The macOS test allows 100 ms a key on 1500 scenes.
            const string scene = "BELSŐ. SZOBA - NAPPAL\n\nHosszabb cselekményleírás, több szóval.\n\nANNA\nEgy replika, ami elég hosszú.\n\n";
            log.AppendLine("info  starting speed test");
            File.WriteAllText(output, log.ToString());
            string big = string.Concat(Enumerable.Repeat(scene, 1500));
            var watch = Stopwatch.StartNew();
            Reset(big);
            log.AppendLine($"info  load+style 1500 scenes ({big.Length} chars): {watch.ElapsedMilliseconds} ms");
            File.WriteAllText(output, log.ToString());
            watch.Restart();
            e.SetTheme(EditorTheme.Named("cream"), false);
            log.AppendLine($"info  restyle 1500 scenes: {watch.ElapsedMilliseconds} ms");
            File.WriteAllText(output, log.ToString());
            watch.Restart();
            Type("Gépelés.");
            double perKey = watch.Elapsed.TotalMilliseconds / 8;
            log.AppendLine($"info  ms/key at 1500 scenes: {perKey:F1}");
            Check(perKey < 100, "large script stays fast", perKey.ToString("F1"));
            e.SetTheme(EditorTheme.Classic, false);
        }
        catch (Exception exception)
        {
            log.AppendLine("FAIL  exception: " + exception);
            failures++;
        }
        log.AppendLine(failures == 0 ? "PASS" : $"{failures} FAILED");
        await File.WriteAllTextAsync(output, log.ToString());
        Application.Current.Exit();
    }
}
