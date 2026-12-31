using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Scripter.Core;
using UglyToad.PdfPig;
using Xunit;
using K = Scripter.Core.ElementKind;

namespace Scripter.Core.Tests;

/// <summary>Ported from the macOS app's Tests/ScripterKitTests, so both parse and lay out text the same way.</summary>
internal static class Setup
{
    [ModuleInitializer]
    internal static void Init() => Strings.Language = "hu";
}

public class ParserTests
{
    private static K[] Kinds(string source, int? caret = null) => FountainParser.Parse(source, caret).Lines.Select(l => l.Kind).ToArray();

    [Fact]
    public void BasicScene() => Assert.Equal(
        [K.SceneHeading, K.Blank, K.Action, K.Blank, K.Character, K.Parenthetical, K.Dialogue, K.Blank, K.Transition, K.Blank, K.SceneHeading, K.Blank, K.Centered],
        Kinds("BELSŐ. LAKÁS - NAPPAL\n\nAnna bejön.\n\nANNA\n(halkan)\nSzia!\n\nVÁGÁS:\n\n.ERDŐ\n\n> KÖZÉP <"));

    [Fact]
    public void HungarianSentencesAreNotHeadings() => Assert.Equal(
        [K.Action, K.Blank, K.Action, K.Blank, K.SceneHeading, K.Blank, K.SceneHeading],
        Kinds("Int a kezével.\n\nBelső ajtó nyílik.\n\nKül. ház\n\nKÜLSŐ KERT"));

    [Fact]
    public void AccentedCapitalsMakeACue()
    {
        var play = FountainParser.Parse("\nŐRÜLT ÉVA (O.S.)\nHelló");
        Assert.Equal(K.Character, play.Lines[1].Kind);
        Assert.Equal("ŐRÜLT ÉVA", play.Characters[0].Name);
    }

    [Fact]
    public void CapsWithoutFollowingLineIsAction() => Assert.Equal([K.Action, K.Blank, K.Action], Kinds("BUMM!\n\nCsend."));

    [Fact]
    public void CaretLineUnderCueIsDialogue()
    {
        const string source = "ANNA\n\n\nKésőbb.";
        Assert.Equal([K.Character, K.Dialogue, K.Blank, K.Action], Kinds(source, 5));
        Assert.Equal([K.Action, K.Blank, K.Blank, K.Action], Kinds(source, 0));
        // The caret in the empty line after a speech leaves what follows as it was.
        Assert.Equal([K.Character, K.Dialogue, K.Dialogue, K.Action, K.Blank, K.Character, K.Dialogue],
            Kinds("ANNA\nSzia.\n\nKimegy.\n\nBENCE\nVárj!", 11));
    }

    [Fact]
    public void NotesAndBoneyardAreHidden()
    {
        var play = FountainParser.Parse("Bemegy [[fontos]] a házba.\n\n/* törölt\nrész */\n\nKijön.");
        Assert.Equal("Bemegy  a házba.", play.Lines[0].Body);
        Assert.Equal(K.Comment, play.Lines[2].Kind);
        Assert.Equal(K.Comment, play.Lines[3].Kind);
        Assert.Equal(K.Action, play.Lines[5].Kind);
    }

    [Fact]
    public void OccurrencesFindSuffixedNamesButNotLongerOnes()
    {
        const string source = "BELSŐ. HÁZ #5#\n\nANNA\n(halkan)\nSzia Bence!\n\nBENCE\nAnnát látom, és **Annának** adom.\n\nANNAMÁRIA\nÉn is.\n\nHanna jön.";
        var play = FountainParser.Parse(source);
        var hits = play.Occurrences("ANNA");
        Assert.Equal(["ANNA", "Annát", "Annának"], hits.Select(h => h.Match));
        Assert.Equal(": Szia Bence!", hits[0].After);
        Assert.Equal("5", hits[0].SceneLabel);
        Assert.Equal("Annát látom, és ", hits[2].Before);
        Assert.Equal(" adom.", hits[2].After);
        Assert.Equal("Annát", source.Substring(hits[1].Range.Location, hits[1].Range.Length));
        Assert.Equal(["Bence", "BENCE"], play.Occurrences("BENCE").Select(h => h.Match));
    }

    [Fact]
    public void TextSearchIgnoresCaseButNotAccents()
    {
        var play = FountainParser.Parse("Title: Kar\n\nA kar és a kár. KAR!");
        Assert.Equal(["Kar", "kar", "KAR"], play.OccurrencesMatching("kar").Select(h => h.Match));
        Assert.Empty(play.OccurrencesMatching(""));
    }

    [Fact]
    public void EmphasisStyles()
    {
        var styled = Emphasis.Styled("a **b** *c* _d_ ***e*** \\*f\\*");
        Assert.Equal("a b c d e *f*", styled.String);
        InlineStyle At(string ch) => styled.Styles[styled.Characters.IndexOf(ch)];
        Assert.Equal(InlineStyle.Bold, At("b"));
        Assert.Equal(InlineStyle.Italic, At("c"));
        Assert.Equal(InlineStyle.Underline, At("d"));
        Assert.Equal(InlineStyle.Bold | InlineStyle.Italic, At("e"));
        Assert.Equal(InlineStyle.None, At("f"));
    }

    [Fact]
    public void CountsCharactersWithoutSpacesOrMarkup()
    {
        var play = FountainParser.Parse("Title: Nem számít\n\n# Szakasz\n\nAz **ég** kék.\n\n= Ez sem\n\nANNA\nSzia!\n\n[[Megjegyzés]]");
        Assert.Equal("Azégkék.".Length + "ANNA".Length + "Szia!".Length, play.CharacterCount);
        Assert.Equal(5, play.WordCount);
    }

    [Fact]
    public void SceneNumbersAndOutline()
    {
        var play = FountainParser.Parse("BELSŐ. HÁZ #12#\n\n= Összefoglaló\n\nKÜLSŐ. KERT\n\nANNA\nHelló világ\n\nBÉLA\nSzia\n\nANNA\nMég egy");
        Assert.Equal(["12", "2"], play.Scenes.Select(s => s.Label));
        Assert.Equal("BELSŐ. HÁZ", play.Scenes[0].Heading);
        Assert.Equal("Összefoglaló", play.Scenes[0].Synopsis);
        Assert.Equal(["ANNA", "BÉLA"], play.Characters.Select(c => c.Name));
        Assert.Equal(2, play.Characters[0].Speeches);
        Assert.Equal(4, play.Characters[0].Words);
    }

    [Fact]
    public void TitlePageRoundTrip()
    {
        var page = new TitlePage { Title = "Cím", Author = "Szerző", Contact = "egy\nkettő" };
        string text = page.AppliedTo("BELSŐ. HÁZ\n\nAkció.");
        Assert.Equal(page, TitlePage.Parse(text));
        Assert.Equal([K.TitlePage, K.TitlePage, K.TitlePage, K.TitlePage], Kinds(text).Take(4));
        var changed = TitlePage.Parse(text);
        changed.Title = "Új";
        Assert.EndsWith("\n\nBELSŐ. HÁZ\n\nAkció.", changed.AppliedTo(text), StringComparison.Ordinal);
        Assert.Equal("BELSŐ. HÁZ\n\nAkció.", new TitlePage().AppliedTo(text));
    }
}

public class EditingTests
{
    private static (string Text, int Caret)? Run(TextEdit? edit, string source) => edit == null ? null
        : (source[..edit.Range.Location] + edit.Replacement + source[edit.Range.End..], edit.Caret);

    [Fact]
    public void EnterAfterHeadingUppercasesAndSeparates()
    {
        const string source = "belső. ház";
        var result = Run(FountainEditing.Enter(source, 10), source);
        Assert.Equal("BELSŐ. HÁZ\n\n", result?.Text);
        Assert.Equal(12, result?.Caret);
    }

    [Fact]
    public void EnterAfterCapsGoesToDialogue()
    {
        const string source = "Akció.\n\nANNA";
        var result = Run(FountainEditing.Enter(source, 12), source)!.Value;
        Assert.Equal("Akció.\n\nANNA\n", result.Text);
        Assert.Equal(K.Dialogue, FountainParser.Parse(result.Text, result.Caret).Lines[^1].Kind);
    }

    [Fact]
    public void EnterStripsCueMarker() => Assert.Equal("ANNA\n", Run(FountainEditing.Enter("@ANNA", 5), "@ANNA")?.Text);

    [Fact]
    public void EnterKeepsParagraphApartFromNextText()
    {
        const string source = "Egy.\nKettő.";
        var result = Run(FountainEditing.Enter(source, 4), source);
        Assert.Equal("Egy.\n\n\n\nKettő.", result?.Text);
        Assert.Equal(6, result?.Caret);
    }

    [Fact]
    public void EnterBeforeClosingParenKeepsItOnTheLine()
    {
        const string source = "ANNA\n(halkan)";
        var result = Run(FountainEditing.Enter(source, 12), source);
        Assert.Equal("ANNA\n(halkan)\n", result?.Text);
        Assert.Equal(14, result?.Caret);
    }

    [Fact]
    public void EnterInsideParenDoesNotSplitIt() =>
        Assert.Equal("ANNA\n(halkan)\n", Run(FountainEditing.Enter("ANNA\n(halkan)", 8), "ANNA\n(halkan)")?.Text);

    [Theory]
    [InlineData(6)]
    [InlineData(12)]
    [InlineData(13)]
    public void EnterInParenMovesToExistingDialogue(int caret)
    {
        const string source = "ANNA\n(halkan)\nSzia!\n\nCsend.";
        var result = Run(FountainEditing.Enter(source, caret), source)!.Value;
        Assert.Equal(source, result.Text);
        Assert.Equal(14, result.Caret);
    }

    [Fact]
    public void EnterClosesUnfinishedParen()
    {
        const string source = "ANNA\n(halkan\nSzia!";
        var result = Run(FountainEditing.Enter(source, 12), source);
        Assert.Equal("ANNA\n(halkan)\nSzia!", result?.Text);
        Assert.Equal(14, result?.Caret);
    }

    [Fact]
    public void EnterInEmptyParenRemovesIt()
    {
        Assert.Equal("ANNA\n", Run(FountainEditing.Enter("ANNA\n()", 6), "ANNA\n()")?.Text);
        const string withSpeech = "ANNA\n()\nSzia!";
        var result = Run(FountainEditing.Enter(withSpeech, 6), withSpeech);
        Assert.Equal("ANNA\nSzia!", result?.Text);
        Assert.Equal(5, result?.Caret);
    }

    [Fact]
    public void TabCyclesEmptyLine()
    {
        string source = "Akció.\n\n";
        int caret = 8;
        var seen = new List<K>();
        for (int i = 0; i < 4; i++)
        {
            (source, caret) = Run(FountainEditing.Cycle(source, caret), source)!.Value;
            var play = FountainParser.Parse(source, caret);
            seen.Add(play.Lines[play.LineIndex(caret)].Kind);
        }
        Assert.Equal([K.Character, K.SceneHeading, K.Transition, K.Blank], seen);
        Assert.Equal("Akció.\n\n", source);
    }

    [Fact]
    public void TabTogglesParenthetical()
    {
        var result = Run(FountainEditing.Cycle("ANNA\n", 5), "ANNA\n")!.Value;
        Assert.Equal("ANNA\n()", result.Text);
        Assert.Equal(6, result.Caret);
        Assert.Equal("ANNA\n", Run(FountainEditing.Cycle(result.Text, result.Caret), result.Text)?.Text);
    }
}

public class PaginationTests
{
    private static List<string> Text(Page page) => page.Slots.Where(s => s != null).Select(s => s!.Text.String).ToList();

    [Fact]
    public void WrapRespectsWidthAndWords()
    {
        Assert.Equal(["alma körte", "szilva", "barack"], Paginator.Wrap(new StyledText("alma körte szilva barack"), 11).Select(l => l.String));
        Assert.Equal(["abc", "def", "gh"], Paginator.Wrap(new StyledText("abcdefgh"), 3).Select(l => l.String));
    }

    [Fact]
    public void ColumnsMatchFormat()
    {
        var page = Paginator.Paginate(FountainParser.Parse("ANNA\nSzia\n\nVÁGÁS:\n\n.ERDŐ\n\nAkció"), PageFormat.A4)[0];
        var lines = page.Slots.Where(s => s != null).ToList();
        Assert.Equal(22, lines[0]!.Column);
        Assert.Equal(10, lines[1]!.Column);
        Assert.Equal(PageFormat.A4.Columns, lines[2]!.Column + lines[2]!.Text.Count);
    }

    [Fact]
    public void NoPageOverflowsAndNumbersAreRight()
    {
        const string scene = "BELSŐ. SZOBA\n\nEgy kicsit hosszabb cselekményleírás, ami több sorba is átnyúlik a papíron, hogy legyen mit tördelni.\n\nANNA\nEz egy hosszú replika, ami szintén több sorra tördelődik majd a keskeny párbeszéd-hasábban, így ki tudjuk próbálni.\n\n";
        var pages = Paginator.Paginate(FountainParser.Parse(string.Concat(Enumerable.Repeat(scene, 60))), PageFormat.A4);
        Assert.True(pages.Count > 3);
        for (int i = 0; i < pages.Count; i++)
        {
            Assert.True(pages[i].Slots.Count <= PageFormat.A4.LinesPerPage);
            Assert.Equal(i == 0 ? null : i + 1, pages[i].Number);
            // A heading is never the last thing on a page.
            Assert.False(Text(pages[i])[^1].StartsWith("BELSŐ.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void LongDialogueSplitsWithMoreAndContinued()
    {
        string speech = string.Join("\n", Enumerable.Range(0, 120).Select(i => $"Ez a {i}. sor."));
        var pages = Paginator.Paginate(FountainParser.Parse("ANNA\n" + speech), PageFormat.A4);
        Assert.Equal(3, pages.Count);
        Assert.Equal(Paginator.MoreLabel, Text(pages[0])[^1]);
        Assert.Equal("ANNA" + Paginator.ContinuedLabel, Text(pages[1])[0]);
        Assert.Equal(120, pages.SelectMany(Text).Count(t => t.StartsWith("Ez a", StringComparison.Ordinal)));
    }

    [Fact]
    public void ScenePositionPointsAtTheHeading()
    {
        var play = FountainParser.Parse("Title: Film\n\n" + string.Concat(Enumerable.Repeat("BELSŐ. SZOBA\n\nCselekmény.\n\n", 40)));
        var pages = Paginator.Paginate(play, PageFormat.A4);
        Assert.Equal(1, Paginator.Position(play.Scenes[0].Location, pages)!.Value.Page);
        Assert.True(Paginator.Position(play.Scenes[39].Location, pages)!.Value.Page > 1);
    }

    [Fact]
    public void ForcedPageBreak() => Assert.Equal(2, Paginator.Paginate(FountainParser.Parse("Egy.\n\n===\n\nKettő."), PageFormat.A4).Count);

    [Fact]
    public void TitlePageIsSeparateAndUnnumbered()
    {
        var pages = Paginator.Paginate(FountainParser.Parse("Title: A film\nAuthor: Én\n\nAkció."), PageFormat.A4);
        Assert.Equal(2, pages.Count);
        Assert.Null(pages[0].Number);
        Assert.Contains("A FILM", Text(pages[0]));
        Assert.Null(pages[1].Number);
    }

    private static string PageText(PdfDocument pdf, int number) => string.Concat(pdf.GetPage(number).Letters.Select(l => l.Value));

    [Fact]
    public void PdfContainsHungarianText()
    {
        byte[] data = PdfRenderer.Render(FountainParser.Parse("Title: Tűzőgép\n\nKÜLSŐ. ŐRSÉG\n\nÁrvíztűrő tükörfúrógép **vastag**.\n\nÉVA\nŐszintén, ő ű!"), PageFormat.A4, "Tűzőgép");
        using var pdf = PdfDocument.Open(data);
        Assert.Equal(2, pdf.NumberOfPages);
        string body = PageText(pdf, 2).Replace(" ", "");
        Assert.Contains("KÜLSŐ.ŐRSÉG", body);
        Assert.Contains("Árvíztűrőtükörfúrógép", body);
        Assert.Contains("Őszintén,őű!", body);
        Assert.DoesNotContain("**", body);
        Assert.Equal("Tűzőgép", pdf.Information.Title);
    }

    [Fact]
    public void PdfTextSitsOnTheCharacterGrid()
    {
        byte[] data = PdfRenderer.Render(FountainParser.Parse("Árvíz **tűrő** tükör"), PageFormat.A4);
        using var pdf = PdfDocument.Open(data);
        var page = pdf.GetPage(1);
        Assert.Equal(595.28, page.Width, 1);
        Assert.Equal(841.89, page.Height, 1);
        var letters = page.Letters.Where(l => l.Value != " ").ToList();
        Assert.All(letters, l => Assert.Contains("Courier", l.FontName, StringComparison.OrdinalIgnoreCase));
        double first = letters[0].StartBaseLine.X;
        Assert.Equal(108, first, 1);
        // "tükör" starts at column 11.
        var t = letters.Last(l => l.Value == "t");
        Assert.Equal(108 + 11 * 7.2, t.StartBaseLine.X, 1);
        Assert.Equal(841.89 - 72 - 12 + 2.5, letters[0].StartBaseLine.Y, 1);
    }

    [Fact]
    public void PdfEmbedsCjkAndCyrillicFallbacks()
    {
        byte[] data = PdfRenderer.Render(FountainParser.Parse("Привет 世界 かな 한글 ok"), PageFormat.A4);
        using var pdf = PdfDocument.Open(data);
        string text = PageText(pdf, 1).Replace(" ", "");
        Assert.Contains("Привет", text);
        Assert.Contains("世界", text);
        Assert.Contains("かな", text);
        Assert.Contains("한글", text);
        Assert.Contains("ok", text);
    }
}

public class ThemeTests
{
    [Fact]
    public void EveryThemeIsReadableInBothModes()
    {
        foreach (var theme in EditorTheme.All)
        {
            foreach (var p in new[] { theme.Light, theme.Dark })
            {
                foreach (uint ink in new[] { p.Text, p.Heading, p.Character, p.Dialogue })
                    Assert.True(EditorTheme.Contrast(ink, p.Paper) >= 4.5, theme.Name);
                foreach (uint ink in new[] { p.Parenthetical, p.Transition, p.Section, p.Synopsis, p.Note })
                    Assert.True(EditorTheme.Contrast(ink, p.Paper) >= 3, theme.Name);
            }
        }
    }

    [Fact]
    public void ThemesAreDistinctAndComplete()
    {
        Assert.Equal(["classic", "sheet", "cream", "typewriter", "legal", "blueprint", "sage", "dusk", "noir"], EditorTheme.All.Select(t => t.Id));
        Assert.True(EditorTheme.All.Select(t => t.Light.Paper).Distinct().Count() >= EditorTheme.All.Count - 1);
        Assert.Equal(EditorTheme.All.Count, EditorTheme.All.Select(t => t.Dark.Paper).Distinct().Count());
    }

    [Fact]
    public void ClassicKeepsThePlainWhiteLook()
    {
        Assert.Equal(0xFFFFFFu, EditorTheme.Classic.Light.Paper);
        Assert.False(EditorTheme.Classic.HasSheet);
        Assert.Equal("classic", EditorTheme.Named("nincs ilyen").Id);
    }

    [Fact]
    public void WindowColorsAreReadableInEveryThemeAndMode()
    {
        foreach (var theme in EditorTheme.All.Where(t => t.TintsWindow))
        {
            foreach (bool dark in new[] { false, true })
            {
                var c = theme.Chrome(dark);
                string name = theme.Id + (dark ? "/dark" : "/light");
                foreach (uint background in new[] { c.Surface, c.Strip })
                {
                    Assert.True(EditorTheme.Contrast(c.Text, background) >= 4.5, name + " text");
                    Assert.True(EditorTheme.Contrast(c.Secondary, background) >= 4.5, name + " secondary");
                    Assert.True(EditorTheme.Contrast(c.Tertiary, background) >= 3, name + " tertiary");
                    Assert.True(EditorTheme.Contrast(c.Accent, background) >= 3, name + " accent");
                }
                Assert.True(EditorTheme.Contrast(c.OnAccent, c.Accent) >= 4.5, name + " on accent");
                Assert.True(EditorTheme.Contrast(c.OnAccent, c.AccentPressed) >= 3, name + " on pressed accent");
                Assert.NotEqual(c.Strip, c.Surface);
            }
        }
        // The default is black and white on an endless surface, White Sheet the plain Windows look.
        Assert.True(EditorTheme.Classic.TintsWindow);
        Assert.False(EditorTheme.Classic.HasSheet);
        Assert.False(EditorTheme.Named("sheet").TintsWindow);
        Assert.True(EditorTheme.Named("sheet").HasSheet);
        Assert.Equal(EditorTheme.Named("sheet").Chrome(false), EditorTheme.Classic.Chrome(false));
        Assert.Equal(0x1C1C1Eu, EditorTheme.Classic.Chrome(false).Accent);
    }

    [Fact]
    public void ValuesMatchTheMacApp()
    {
        var cream = EditorTheme.Named("cream");
        Assert.Equal(PaperPattern.Grain, cream.Pattern);
        Assert.Equal(0xFBF5E6u, cream.Light.Paper);
        Assert.Equal(0xE0B878u, cream.Dark.Character);
        Assert.Equal(0x57502Au, EditorTheme.Named("legal").Dark.Highlight);
    }
}

public class SnapshotArchiveTests
{
    private static ScriptSnapshot Sample(string name, string text) => new(name, text, DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));

    [Theory]
    [InlineData("")]
    [InlineData("Akció.")]
    [InlineData("Akció.\n\n")]
    [InlineData("/* sima megjegyzés */\n")]
    public void NoSnapshotsLeavesTheFileUntouched(string body)
    {
        Assert.Equal(body, SnapshotArchive.Join(body, []));
        Assert.Equal(body, SnapshotArchive.Split(body).Body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Akció.")]
    [InlineData("Akció.\n")]
    [InlineData("Akció.\n\n\n")]
    [InlineData("\n\nAkció.")]
    public void RoundTripKeepsBodyExactly(string body)
    {
        var snapshots = new[] { Sample("Ő/ű *név*", "BELSŐ. HÁZ\n\nÁrvíztűrő."), Sample("Második", "") };
        var parts = SnapshotArchive.Split(SnapshotArchive.Join(body, snapshots));
        Assert.Equal(body, parts.Body);
        Assert.Equal(snapshots, parts.Snapshots);
    }

    [Fact]
    public void ScriptWithBoneyardCannotBreakTheBlock()
    {
        const string tricky = "Szöveg /* megjegyzés */ és */ meg /* scripter:snapshot hamis";
        var parts = SnapshotArchive.Split(SnapshotArchive.Join(tricky, [Sample("A", tricky)]));
        Assert.Equal(tricky, parts.Body);
        Assert.Equal(tricky, parts.Snapshots[0].Text);
    }

    [Fact]
    public void OtherProgramsSeeOnlyAComment()
    {
        var play = FountainParser.Parse(SnapshotArchive.Join("Akció.", [Sample("A", "BELSŐ. TITKOS\n\nANNA\nSzia")]));
        Assert.Empty(play.Scenes);
        Assert.Empty(play.Characters);
        Assert.Contains(play.Lines, l => l.Kind == K.Comment);
        Assert.Single(Paginator.Paginate(play, PageFormat.A4));
    }

    [Fact]
    public void FinalNewlineFromAnotherEditorIsDropped() =>
        Assert.Equal("Akció.", SnapshotArchive.Split(SnapshotArchive.Join("Akció.", [Sample("A", "x")]) + "\n").Body);

    [Fact]
    public void TextAddedAfterTheBlockSurvives()
    {
        var parts = SnapshotArchive.Split(SnapshotArchive.Join("Akció.", [Sample("A", "x")]) + "\n\nÚj sor.");
        Assert.Equal("Akció.\n\nÚj sor.", parts.Body);
        Assert.Single(parts.Snapshots);
    }

    [Fact]
    public void DamagedBlockStaysVisibleInTheText()
    {
        const string damaged = "Akció.\n\n/* scripter:snapshot\nAAAA\n*/";
        Assert.Equal(damaged, SnapshotArchive.Split(damaged).Body);
        Assert.Empty(SnapshotArchive.Split(damaged).Snapshots);
        string good = SnapshotArchive.Join("Akció.", [Sample("A", "x")]);
        Assert.Single(SnapshotArchive.Split(good + "\n\n/* scripter:snapshot\nAAAA\n*/").Snapshots);
    }

    [Fact]
    public void LibraryOperations()
    {
        var library = new SnapshotLibrary();
        Assert.Equal("1. változat", library.NextDefaultName);
        var first = library.Add("A", "egy");
        library.Add("B", "kettő");
        Assert.Equal(["B", "A"], library.Items.Select(s => s.Name));
        Assert.True(library.VersionWith("egy") != null);
        library.Rename(first.Id, "C");
        Assert.Equal("C", library.Items[^1].Name);
        library.Delete(first.Id);
        Assert.Equal(["B"], library.Items.Select(s => s.Name));
        Assert.Equal("2. változat", library.NextDefaultName);
    }
}

/// <summary>What the macOS app writes and expects, byte for byte where it matters.</summary>
public class MacCompatibilityTests
{
    /// <summary>A block as Foundation produces it: raw DEFLATE, base64 at 76 columns, `\/` in the JSON, uppercase UUID.</summary>
    private static string MacBlock(string json)
    {
        using var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, true)) deflate.Write(Encoding.UTF8.GetBytes(json));
        string flat = Convert.ToBase64String(packed.ToArray());
        var wrapped = new StringBuilder();
        for (int i = 0; i < flat.Length; i += 76)
        {
            if (i > 0) wrapped.Append('\n');
            wrapped.Append(flat, i, Math.Min(76, flat.Length - i));
        }
        return "/* scripter:snapshot\n" + wrapped + "\n*/";
    }

    private const string MacJson = """{"date":"2026-11-04T12:38:04Z","id":"0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0","text":"BELS\u0150. H\u00c1Z\n\nÁrvíztűrő \/ tükör","name":"1. változat"}""";

    [Fact]
    public void ReadsAMacFile()
    {
        string file = "Title: Film\n\nBELSŐ. HÁZ\n\nAkció.\n\n" + MacBlock(MacJson);
        var (body, snapshots) = SnapshotArchive.Split(ScreenplayFile.Decode(Encoding.UTF8.GetBytes(file)));
        Assert.Equal("Title: Film\n\nBELSŐ. HÁZ\n\nAkció.", body);
        var s = Assert.Single(snapshots);
        Assert.Equal("1. változat", s.Name);
        Assert.Equal("BELSŐ. HÁZ\n\nÁrvíztűrő / tükör", s.Text);
        Assert.Equal(Guid.Parse("0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0"), s.Id);
        Assert.Equal(new DateTimeOffset(2026, 11, 4, 12, 38, 4, TimeSpan.Zero), s.Date);
    }

    [Fact]
    public void WritesTheFormatFoundationExpects()
    {
        var snapshot = new ScriptSnapshot("Ő / név", "BELSŐ. HÁZ", new DateTimeOffset(2026, 11, 4, 13, 38, 4, 500, TimeSpan.FromHours(1)))
        {
            Id = Guid.Parse("0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0"),
        };
        string file = SnapshotArchive.Join("Akció.", [snapshot]);
        Assert.StartsWith("Akció.\n\n/* scripter:snapshot\n", file, StringComparison.Ordinal);
        Assert.EndsWith("\n*/", file, StringComparison.Ordinal);
        Assert.DoesNotContain('\r', file);

        string payload = file["Akció.\n\n/* scripter:snapshot\n".Length..^"\n*/".Length];
        Assert.All(payload.Split('\n')[..^1], line => Assert.Equal(76, line.Length));
        using var input = new MemoryStream(Convert.FromBase64String(payload.Replace("\n", "")));
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(inflate, Encoding.UTF8);
        string json = reader.ReadToEnd();
        // Foundation's date decoder takes no fractions, and this is UTC with a Z.
        Assert.Contains("\"date\":\"2026-11-04T12:38:04Z\"", json);
        Assert.Contains("\"id\":\"0F1E2D3C-4B5A-6978-8796-A5B4C3D2E1F0\"", json);
        Assert.Contains("\"name\":\"Ő / név\"", json);
    }

    [Fact]
    public void AFileSurvivesARoundTripWithItsSnapshots()
    {
        string file = "BELSŐ. HÁZ\n\nAkció.\n\n" + MacBlock(MacJson) + "\n\n" + MacBlock(MacJson.Replace("1. változat", "2. változat").Replace("0F1E2D3C", "1F1E2D3C"));
        var (body, snapshots) = SnapshotArchive.Split(file);
        var (body2, snapshots2) = SnapshotArchive.Split(SnapshotArchive.Join(body, snapshots));
        Assert.Equal(body, body2);
        Assert.Equal(["1. változat", "2. változat"], snapshots2.Select(s => s.Name));
        Assert.Equal(snapshots, snapshots2);
    }

    [Fact]
    public void DecodesLegacyEncodingAndLineEndings()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Assert.Equal("Tűz\nŐrség", ScreenplayFile.Decode(Encoding.GetEncoding(1250).GetBytes("Tűz\r\nŐrség")));
        Assert.Equal("Alma", ScreenplayFile.Decode(Encoding.UTF8.GetBytes("\uFEFFAlma")));
        Assert.Equal("a\nb\nc", ScreenplayFile.Decode(Encoding.UTF8.GetBytes("a\rb\r\nc")));
    }

    [Fact]
    public void WritesUtf8WithoutBomAndWithLf()
    {
        byte[] data = ScreenplayFile.Encode("Tűz\nŐrség\n", []);
        Assert.Equal(Encoding.UTF8.GetBytes("Tűz\nŐrség\n"), data);
    }

    [Fact]
    public void SavesWithoutLeavingATemporaryFileAndKeepsPlainTextPlain()
    {
        string folder = Directory.CreateTempSubdirectory("scripter").FullName;
        try
        {
            string path = Path.Combine(folder, "script.txt");
            ScreenplayFile.Write(path, "Egy.\n", []);
            Assert.Equal("Egy.\n", File.ReadAllText(path));
            ScreenplayFile.Write(path, "Kettő.", [new ScriptSnapshot("A", "Egy.\n")]);
            Assert.Equal(["script.txt"], Directory.GetFiles(folder).Select(Path.GetFileName));
            var (body, snapshots) = ScreenplayFile.Read(path);
            Assert.Equal("Kettő.", body);
            Assert.Equal("Egy.\n", snapshots[0].Text);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void PreviewPdfHidesSnapshots()
    {
        const string body = "Title: Tűz\n\nBELSŐ. HÁZ\n\nANNA\nŐszintén, ő ű!";
        byte[] file = ScreenplayFile.Encode(body, [new ScriptSnapshot("Titok", "KÜLSŐ. TITKOS HELY")]);
        using var pdf = PdfDocument.Open(ScreenplayFile.PreviewPdf(file, PageFormat.A4));
        Assert.Equal(2, pdf.NumberOfPages);
        string text = string.Concat(pdf.GetPages().SelectMany(p => p.Letters).Select(l => l.Value)).Replace(" ", "");
        Assert.Contains("BELSŐ.HÁZ", text);
        Assert.DoesNotContain("TITKOS", text);
        Assert.DoesNotContain("scripter:snapshot", text);
    }
}

public class SampleAndStringTests
{
    [Theory]
    [InlineData(SampleScript.HungarianText, "Határidő", new[] { "ANNA", "BENCE" })]
    [InlineData(SampleScript.EnglishText, "Deadline", new[] { "ANNA", "BEN" })]
    public void SampleScriptShowsEverything(string text, string title, string[] names)
    {
        var play = FountainParser.Parse(text);
        Assert.Superset(new HashSet<K>
        {
            K.TitlePage, K.Section, K.Synopsis, K.Comment, K.SceneHeading, K.Action, K.Character, K.Parenthetical,
            K.Dialogue, K.Transition, K.Centered, K.Lyrics, K.PageBreak,
        }, play.Lines.Select(l => l.Kind).ToHashSet());
        Assert.Equal(title, TitlePage.Parse(text).Title);
        Assert.Equal(6, play.Scenes.Count);
        Assert.Superset(names.ToHashSet(), play.Characters.Select(c => c.Name).ToHashSet());
        Assert.Contains(play.Lines, l => l.Kind == K.Character && l.Body.EndsWith('^'));
        var pages = Paginator.Paginate(play, PageFormat.A4);
        Assert.True(pages.Count >= 4, "a title page and at least three pages");
        Assert.Contains(pages.SelectMany(p => p.Slots), s => s?.Beside != null);
    }

    /// <summary>The sample goes to Final Draft and back; only notes, sections and synopses are lost.</summary>
    [Fact]
    public void SampleSurvivesFinalDraft()
    {
        string back = FinalDraftImporter.Fountain(Encoding.UTF8.GetBytes(FinalDraftExporter.Fdx(SampleScript.HungarianText)));
        // Final Draft has no lyrics: they become italic action, each line its own paragraph.
        static List<string> Printed(string source) => Paginator.Paginate(FountainParser.Parse(source), PageFormat.A4).Skip(1)
            .SelectMany(p => p.Slots).SelectMany(s => new[] { s?.Text.String, s?.Beside?.Text.String })
            .Where(t => !string.IsNullOrEmpty(t)).Select(t => t!).ToList();
        Assert.Equal(Printed(SampleScript.HungarianText), Printed(back));
    }

    [Fact]
    public void EveryRowHasEveryLanguage()
    {
        string[] languages = ["hu", "en", "de", "fr", "es", "it", "pt-BR", "pl", "ru", "ja", "ko", "zh-Hans"];
        foreach (string key in Strings.Keys)
        {
            var row = Strings.Row(key);
            foreach (string language in languages) Assert.True(row.ContainsKey(language), key + " / " + language);
        }
    }

    [Fact]
    public void TheLanguageIsTheChosenOneOrThatOfWindows()
    {
        Assert.Equal("en", Strings.Pick(new("sv-SE")));
        Assert.Equal("de", Strings.Pick(new("de-AT")));
        Assert.Equal("pt-BR", Strings.Pick(new("pt-PT")));
        Assert.Equal("zh-Hans", Strings.Pick(new("zh-CN")));
        // Every choice has a column in the tables, and every column is a choice.
        Assert.Equal(Strings.Row("Bezárás").Keys.Order(), Strings.Languages.Select(l => l.Code).Order());
        string saved = Strings.Language;
        try
        {
            Strings.Use("pl");
            Assert.Equal("pl", Strings.Language);
            foreach (string? none in new[] { "", null, "sv", "PL" })
            {
                Strings.Use(none);
                Assert.Equal(Strings.SystemLanguage, Strings.Language);
            }
        }
        finally
        {
            Strings.Language = saved;
        }
    }

    [Fact]
    public void MacKeyNamesBecomeWindowsOnes()
    {
        Assert.Equal("Kicsinyítés (Ctrl+-)", Strings.L("Kicsinyítés (⌘-)"));
        Assert.Equal("Előző találat (Shift+F3)", Strings.L("Előző találat (⇧⌘G)"));
        string saved = Strings.Language;
        Strings.Language = "en";
        try
        {
            Assert.Equal("**Return**".Replace("Return", "Enter") + ": next element, formatted for you", Strings.L("**Enter**: a következő elem, a formázás magától jön"));
        }
        finally
        {
            Strings.Language = saved;
        }
    }

    [Fact]
    public void CountsPickSingularAndPlural()
    {
        Assert.Equal("1\u00A0oldal", Strings.Count(1, "oldal"));
        Assert.Equal("3\u00A0oldal", Strings.Count(3, "oldal"));
    }
}
