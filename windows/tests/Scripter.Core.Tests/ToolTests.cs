using System.Text;
using System.Xml.Linq;
using Scripter.Core;
using UglyToad.PdfPig;
using Xunit;

// The interface language is process-wide, and some tests change it.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Scripter.Core.Tests;

public class DualDialogueTests
{
    private const string Source = "BELSŐ. KONYHA - ESTE\n\nANNA\nNem megyek sehova, ma este itthon maradok veled.\n\nBENCE ^\n(egyszerre)\nDe hát megígérted!\n\nAnna kimegy.";

    [Fact]
    public void TwoSpeechesShareTheirRows()
    {
        var rows = Paginator.Paginate(FountainParser.Parse(Source), PageFormat.A4)[0].Slots.OfType<LaidOutLine>().ToList();
        Assert.Equal("BENCE", rows.Single(r => r.Text.String == "ANNA").Beside?.Text.String);
        int half = PageFormat.A4.Columns / 2;
        Assert.All(rows.Where(r => r.Beside != null), r => Assert.True(r.Column + r.Text.Count <= half));
        var right = rows.Where(r => r.Beside != null).Select(r => r.Beside!).ToList();
        Assert.All(right, r => Assert.True(r.Column > half));
        Assert.Contains(right, r => r.Text.String == "(egyszerre)");
        Assert.Contains(right, r => r.Text.String.Contains("megígérted"));
        Assert.Contains(rows, r => r.Text.String == "Anna kimegy.");
    }

    [Fact]
    public void ACaretWithoutASpeechBeforeIsAnOrdinarySpeech()
    {
        var rows = Paginator.Paginate(FountainParser.Parse("BENCE ^\nSzia!"), PageFormat.A4)[0].Slots.OfType<LaidOutLine>().ToList();
        Assert.Contains(rows, r => r.Text.String == "BENCE");
        Assert.All(rows, r => Assert.Null(r.Beside));
    }
}

public class FinalDraftTests
{
    private const string Source = """
        Title: Az utolsó villamos
        Credit: írta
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
        """;

    private static byte[] Fdx => Encoding.UTF8.GetBytes(FinalDraftExporter.Fdx(Source.ReplaceLineEndings("\n")));
    private static XElement Root => XDocument.Parse(Encoding.UTF8.GetString(Fdx), LoadOptions.PreserveWhitespace).Root!;
    private static List<XElement> OfType(string type) =>
        Root.Element("Content")!.Descendants("Paragraph").Where(p => p.Attribute("Type")?.Value == type).ToList();

    [Fact]
    public void ParagraphsHaveFinalDraftsTypes()
    {
        Assert.Equal("FinalDraft", Root.Name.LocalName);
        Assert.Equal("Script", Root.Attribute("DocumentType")!.Value);
        Assert.Equal(["Scene Heading", "Action", "Character", "Parenthetical", "Dialogue", "Character", "Dialogue", "Transition"],
            Root.Element("Content")!.Descendants("Paragraph").Select(p => p.Attribute("Type")?.Value).OfType<string>());
    }

    [Fact]
    public void SceneNumbersStylesAndEscaping()
    {
        var heading = OfType("Scene Heading")[0];
        Assert.Equal("12", heading.Attribute("Number")!.Value);
        Assert.Equal("KÜLSŐ. MEGÁLLÓ - ÉJSZAKA", heading.Value);
        var action = OfType("Action")[0];
        Assert.Equal("Anna vár, & fázik <nagyon>.", action.Value);
        Assert.Equal(["Bold", "Italic"], action.Elements("Text").Select(t => t.Attribute("Style")?.Value).OfType<string>());
        Assert.Contains("Style=\"Bold+Italic\"", FinalDraftExporter.Fdx("Anna ***vár***."));
    }

    [Fact]
    public void DualDialoguePageBreakAndTitlePage()
    {
        Assert.Equal(["ANNA", "BENCE"], Root.Descendants("DualDialogue").Elements("Paragraph")
            .Where(p => p.Attribute("Type")?.Value == "Character").Select(p => p.Value));
        Assert.Equal("Yes", OfType("Transition")[0].Attribute("StartsNewPage")?.Value);
        var title = Root.Element("TitlePage")!.Descendants("Paragraph").Select(p => p.Value).ToList();
        Assert.Contains("AZ UTOLSÓ VILLAMOS", title);
        Assert.Contains("Minta Szerző", title);
        Assert.DoesNotContain("felvonás", Root.Element("Content")!.Value);
        Assert.DoesNotContain("Összefoglaló", Root.Element("Content")!.Value);
    }

    [Fact]
    public void WhatWasExportedComesBack()
    {
        Assert.True(FinalDraftImporter.IsFinalDraft(Fdx));
        string back = FinalDraftImporter.Fountain(Fdx);
        var play = FountainParser.Parse(back);
        Assert.Equal("12", play.Scenes.Single().Label);
        Assert.Equal("KÜLSŐ. MEGÁLLÓ - ÉJSZAKA", play.Scenes[0].Heading);
        Assert.Contains("Anna **vár**, & *fázik* <nagyon>.", back);
        Assert.Contains("ANNA\n(halkan)\nHol _van_ már?", back);
        Assert.Contains("BENCE ^\nItt vagyok!", back);
        Assert.Contains("===\n\n> ELSÖTÉTEDÉS", back);
        Assert.Equal("AZ UTOLSÓ VILLAMOS", TitlePage.Parse(back).Title);
        Assert.Equal("Minta Szerző", TitlePage.Parse(back).Author);
    }

    [Theory]
    [InlineData(0x01)]
    [InlineData(0x0B)]
    [InlineData(0xFFFE)]
    [InlineData(0xFFFF)]
    public void CharactersXmlCannotHoldAreLeftOut(int code)
    {
        string fdx = FinalDraftExporter.Fdx($"BELSŐ. HÁZ - NAP\n\nAnna{(char)code} leül.");
        Assert.Contains("Anna leül.", FinalDraftImporter.Fountain(Encoding.UTF8.GetBytes(fdx)));
    }

    [Fact]
    public void AHeadingFountainWouldNotAcceptIsForced()
    {
        const string fdx = """<?xml version="1.0"?><FinalDraft DocumentType="Script" Version="5"><Content><Paragraph Type="Scene Heading"><Text>A PADLÁSON</Text></Paragraph><Paragraph Type="Character"><Text>Anna</Text></Paragraph><Paragraph Type="Dialogue"><Text>Szia.</Text></Paragraph></Content></FinalDraft>""";
        var play = FountainParser.Parse(FinalDraftImporter.Fountain(Encoding.UTF8.GetBytes(fdx)));
        Assert.Equal("A PADLÁSON", play.Scenes.Single().Heading);
        Assert.Equal("ANNA", play.Characters.Single().Name);
    }

    [Fact]
    public void TheFileNameDecidesWhatIsWritten()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string path = Path.Combine(folder, "próba.FDX");
            ScreenplayFile.Write(path, "KÜLSŐ. UDVAR - NAP\n\nAnna vár.\n\n[[jegyzet]]", [new ScriptSnapshot("régi", "Régi szöveg.")]);
            string written = File.ReadAllText(path);
            Assert.Contains("<FinalDraft", written);
            Assert.DoesNotContain("Régi", written);
            Assert.DoesNotContain("jegyzet", written);
            Assert.DoesNotContain("scripter:snapshot", written);
            // Known by its content, under any name.
            string renamed = Path.Combine(folder, "próba.xml");
            File.Move(path, renamed);
            Assert.Equal("KÜLSŐ. UDVAR - NAP\n\nAnna vár.\n", ScreenplayFile.Read(renamed).Body);

            File.WriteAllText(path, "<FinalDraft><Content>");
            Assert.Throws<InvalidDataException>(() => ScreenplayFile.Read(path));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}

public class FormatTests
{
    private static (string Text, string Selected) Apply(Markup markup, string source, string selected)
    {
        var edit = ScriptTools.Toggle(markup, source, new TextRange(source.IndexOf(selected, StringComparison.Ordinal), selected.Length));
        if (edit == null) return (source, "");
        string result = source[..edit.Range.Location] + edit.Replacement + source[edit.Range.End..];
        return (result, result.Substring(edit.Caret, edit.SelectionLength));
    }

    [Theory]
    [InlineData(Markup.Bold, "Anna vár.", "vár", "Anna **vár**.")]
    [InlineData(Markup.Bold, "Anna **vár**.", "vár", "Anna vár.")]
    [InlineData(Markup.Bold, "Anna **vár**.", "**vár**", "Anna vár.")]
    [InlineData(Markup.Italic, "Anna **vár**.", "vár", "Anna ***vár***.")]
    [InlineData(Markup.Bold, "Anna ***vár***.", "vár", "Anna *vár*.")]
    [InlineData(Markup.Italic, "Anna ***vár***.", "vár", "Anna **vár**.")]
    [InlineData(Markup.Underline, "Anna *vár*.", "vár", "Anna _*vár*_.")]
    [InlineData(Markup.Underline, "Anna _*vár*_.", "vár", "Anna *vár*.")]
    [InlineData(Markup.Italic, "Anna vár itt.", " vár ", "Anna *vár* itt.")]
    [InlineData(Markup.Bold, "Egy sor.\nMásik sor.", "Egy sor.\nMásik sor.", "**Egy sor.**\n**Másik sor.**")]
    [InlineData(Markup.Bold, "**Egy sor.**\n**Másik sor.**", "**Egy sor.**\n**Másik sor.**", "Egy sor.\nMásik sor.")]
    [InlineData(Markup.Note, "Közeli a kalapról.", "Közeli a kalapról.", "[[Közeli a kalapról.]]")]
    [InlineData(Markup.Note, "[[Közeli a kalapról.]]", "Közeli a kalapról.", "Közeli a kalapról.")]
    [InlineData(Markup.Boneyard, "Egy\nkét sor.", "Egy\nkét sor.", "/*Egy\nkét sor.*/")]
    [InlineData(Markup.Centered, "VÉGE\n", "VÉGE", "> VÉGE <\n")]
    [InlineData(Markup.Centered, "> VÉGE <\n", "VÉG", "VÉGE\n")]
    public void MarkupGoesOnAndOff(Markup markup, string source, string selected, string expected) =>
        Assert.Equal(expected, Apply(markup, source, selected).Text);

    [Fact]
    public void TheWordStaysSelected() => Assert.Equal("vár", Apply(Markup.Bold, "Anna vár.", "vár").Selected);

    [Fact]
    public void AnEmptySelectionGetsAnEmptyPair() =>
        Assert.Equal(new TextEdit(new TextRange(5, 0), "****", 7), ScriptTools.Toggle(Markup.Bold, "Anna ", new TextRange(5, 0)));
}

public class SceneToolTests
{
    private const string Source = "Title: Próba\n\nBELSŐ. A - NAPPAL\n\nElső.\n\nKÜLSŐ. B - ÉJSZAKA\n\nMásodik.\n\n\nBELSŐ. C - REGGEL\n\nHarmadik.\n";

    [Fact]
    public void ASceneMovesWithItsText()
    {
        Assert.Equal("Title: Próba\n\nBELSŐ. C - REGGEL\n\nHarmadik.\n\nBELSŐ. A - NAPPAL\n\nElső.\n\nKÜLSŐ. B - ÉJSZAKA\n\nMásodik.\n",
            ScriptTools.MoveScene(Source, 2, 0));
        Assert.Equal(["KÜLSŐ. B - ÉJSZAKA", "BELSŐ. A - NAPPAL", "BELSŐ. C - REGGEL"],
            FountainParser.Parse(ScriptTools.MoveScene(Source, 0, 1)!).Scenes.Select(s => s.Heading));
    }

    [Fact]
    public void SceneNumbersAreFixedAndFreed()
    {
        static IEnumerable<string> Labels(string text) => FountainParser.Parse(text).Scenes.Select(s => s.Label);
        string locked = ScriptTools.LockSceneNumbers(Source);
        Assert.Equal(["1", "2", "3"], Labels(locked));
        // A scene added later keeps the others' numbers and takes a letter.
        string added = locked.Replace("BELSŐ. C", "KÜLSŐ. ÚJ - DÉL\n\nÚj.\n\nBELSŐ. C");
        Assert.Equal(["1", "2", "2A", "3"], Labels(ScriptTools.LockSceneNumbers(added)));
        Assert.Equal(Source, ScriptTools.UnlockSceneNumbers(locked));
    }

    [Fact]
    public void RevisedLinesAreTheChangedOnes()
    {
        string changed = Source.Replace("Második.", "Második, átírva.").Replace("Harmadik.", "Új sor.\n\nHarmadik.");
        string[] lines = changed.Split('\n');
        Assert.Equal(["Második, átírva.", "Új sor."], ScriptTools.RevisedLines(Source, changed).Order().Select(i => lines[i]));
        Assert.Empty(ScriptTools.RevisedLines(Source, Source));
        var pages = Paginator.Paginate(FountainParser.Parse(changed), PageFormat.A4, ScriptTools.RevisedLines(Source, changed));
        Assert.Equal(["Második, átírva.", "Új sor."], pages.SelectMany(p => p.Slots).Where(s => s?.IsRevised == true).Select(s => s!.Text.String));
    }

    [Fact]
    public void NotesAndScenesPerCharacter()
    {
        string text = Source.Replace("Második.", "[[Egy\nkét]]\n\nANNA\nSzia!\n\nANNA\nNa?").Replace("Harmadik.", "ANNA\nJó.");
        Assert.Equal([new NoteInfo(text.IndexOf("[[", StringComparison.Ordinal), "Egy két")], ScriptTools.Notes(text));
        Assert.Equal(new CharacterInfo("ANNA", 3, 3, 2), FountainParser.Parse(text).Characters.Single());
    }
}

public class HelpTests
{
    [Fact]
    public void MarkupBecomesPieces() => Assert.Equal(
        [
            new(HelpContent.PieceKind.Text, "A "), new(HelpContent.PieceKind.Strong, "jelenetcím"), new(HelpContent.PieceKind.Text, " "),
            new(HelpContent.PieceKind.Key, "INT."), new(HelpContent.PieceKind.Text, ", a "), new(HelpContent.PieceKind.MenuItem, "Címlap…"),
            new(HelpContent.PieceKind.Text, " menüpont, "), new(HelpContent.PieceKind.Key, "**félkövér**"), new(HelpContent.PieceKind.Text, " marad."),
        ],
        HelpContent.Pieces("A **jelenetcím** `INT.`, a ⟦Címlap…⟧ menüpont, `**félkövér**` marad."));

    [Fact]
    public void EveryParagraphIsTranslatedWithoutMacKeys()
    {
        string saved = Strings.Language;
        try
        {
            foreach (string language in new[] { "hu", "en", "de", "fr", "es", "it", "pt-BR", "pl", "ru", "ja", "ko", "zh-Hans" })
            {
                Strings.Language = language;
                foreach (string key in HelpContent.AllKeys)
                {
                    Assert.Contains(key, Strings.Keys);
                    string text = Strings.L(key);
                    Assert.Equal(-1, text.IndexOfAny(['⌘', '⌥', '⌃', '⇧', '↩']));
                    Assert.True(text.Count(c => c == '`') % 2 == 0, text);
                    // A menu item is a key of its own, so it must be in the table as it stands.
                    foreach (string part in text.Split('⟦').Skip(1)) Assert.Contains(part[..part.IndexOf('⟧')], Strings.Keys);
                }
            }
        }
        finally
        {
            Strings.Language = saved;
        }
    }

    [Fact]
    public void ShortcutsGetTheirWindowsForm() => Assert.Equal("`Ctrl+Shift+R`, `Ctrl+H`, `Shift+Enter`, `Enter`, `Ctrl+Shift+B`",
        Strings.L("`⇧⌘R`, `⌥⌘F`, `⇧↩`, `↩`, `⌃⌘S`"));

    [Fact]
    public void NoBreakSpacesOnlyInSentences()
    {
        Assert.Equal("Ez a\u00A0mondat elég hosszú, és\u00A0itt\u00A0is tördelhető, `a b` ⟦a b⟧.",
            Strings.WithNoBreakSpaces("Ez a mondat elég hosszú, és itt is tördelhető, `a b` ⟦a b⟧."));
        Assert.Equal("Ugrás a végére", Strings.WithNoBreakSpaces("Ugrás a végére"));
        Assert.Equal("kb.\u00A0%d\u00A0perc", Strings.WithNoBreakSpaces("kb. %d perc"));
    }
}

public class PrintOptionsTests
{
    /// <summary>Two pages of action, and what stands above the text on each.</summary>
    private static List<string> Headers(PrintOptions options, bool titlePage = false)
    {
        string source = (titlePage ? "Title: Próba\n\n" : "") + string.Join("\n\n", Enumerable.Range(1, 80).Select(i => $"Sor {i} a cselekményből."));
        using var pdf = PdfDocument.Open(PdfRenderer.Render(FountainParser.Parse(source), PageFormat.A4, "Cím", options: options));
        return pdf.GetPages().Select(p => string.Concat(p.Letters.Where(l => l.Location.Y > p.Height - 60).Select(l => l.Value))).ToList();
    }

    [Fact]
    public void NumberingFromTheSecondPageIsTheDefault() => Assert.Equal(["", "2.", "3."], Headers(new PrintOptions()).Take(3));

    [Fact]
    public void EveryPageOrNone()
    {
        Assert.Equal("1.", Headers(new PrintOptions(PageNumbering.All))[0]);
        Assert.All(Headers(new PrintOptions(PageNumbering.None)), h => Assert.Equal("", h));
    }

    [Fact]
    public void DocumentNameAtTheTopButNotOnTheTitlePage()
    {
        var pages = Headers(new PrintOptions(PageNumbering.All, "Próba"), titlePage: true);
        Assert.Equal("", pages[0]);
        Assert.Contains("Próba", pages[1]);
        Assert.Contains("1.", pages[1]);
        Assert.Contains("…", Headers(new PrintOptions(Header: new string('x', 200)))[1]);
    }
}

public class SpellingTests
{
    [Fact]
    public void NamesAndTitleKeysAreNeverMistakes()
    {
        var ignored = Spelling.Ignored(FountainParser.Parse("ANNA MARIA\nSzia!").Characters);
        Assert.Superset(new HashSet<string> { "ANNA", "Anna", "MARIA", "Maria", "Title", "Draft", "date" }, ignored);
    }

    [Fact]
    public void MarkupAndAddressesAreNotWords()
    {
        var line = FountainParser.Parse("Egy **vastag** _szó_, anna@pelda.hu, 12A és x.").Lines[0];
        Assert.Equal(["Egy", "vastag", "szó", "és"], Spelling.Words(line).Select(w => line.Text.Substring(w.Location, w.Length)));
    }
}
