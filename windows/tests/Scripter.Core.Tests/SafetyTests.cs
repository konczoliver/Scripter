using System.Text;
using Scripter.Core;
using Xunit;
using K = Scripter.Core.ElementKind;

namespace Scripter.Core.Tests;

/// <summary>Nothing the user wrote may get lost on the way: by a command, in a file or through Final Draft.</summary>
public class SafetyTests
{
    private static string? After(string source, TextEdit? edit) =>
        edit == null ? null : source[..edit.Range.Location] + edit.Replacement + source[edit.Range.End..];
    private static string ThroughFinalDraft(string source) =>
        FinalDraftImporter.Fountain(Encoding.UTF8.GetBytes(FinalDraftExporter.Fdx(source)));

    // MARK: Editing

    [Fact]
    public void ChangingTheTypeOfALineKeepsItsNotes()
    {
        const string source = "Anna bejön [[ellenőrizni]]";
        var edit = FountainEditing.Cycle(source, 3);
        Assert.Equal("@ANNA BEJÖN [[ellenőrizni]]", After(source, edit));
        Assert.Equal("@ANNA BEJÖN".Length, edit!.Caret);
        Assert.Equal("ANNA\n(Szia) [[n]]", After("ANNA\nSzia [[n]]", FountainEditing.Convert("ANNA\nSzia [[n]]", 6, K.Parenthetical)));
        Assert.Null(FountainEditing.Convert("[[fontos]]", 3, K.Action));
        Assert.Null(FountainEditing.Convert("/* rész */", 3, K.SceneHeading));
        Assert.Null(FountainEditing.Convert("Anna /* több\nsor */", 2, K.SceneHeading));
    }

    [Fact]
    public void ASceneHeadingKeepsItsNumber() =>
        Assert.Equal("INT. HÁZ #12#", After("int. ház #12#", FountainEditing.Convert("int. ház #12#", 3, K.SceneHeading)));

    [Fact]
    public void EnterKeepsTheMarkersThatMatter()
    {
        Assert.Equal("!BUMM\n\n", After("!BUMM", FountainEditing.Enter("!BUMM", 5)));
        Assert.Equal("@BELSŐ HANG\n", After("@BELSŐ HANG", FountainEditing.Enter("@BELSŐ HANG", 11)));
        Assert.Equal("ANNA\n", After("@ANNA", FountainEditing.Enter("@ANNA", 5)));
    }

    [Fact]
    public void AnEmptyLineBecomesAHeadingWithoutAPrefix()
    {
        const string source = "Akció.\n\n";
        var character = FountainEditing.Cycle(source, 8)!;
        string first = After(source, character)!;
        var heading = FountainEditing.Cycle(first, character.Caret)!;
        Assert.Equal("Akció.\n\n.", After(first, heading));
        Assert.Equal(9, heading.Caret);
        Assert.Equal(K.SceneHeading, FountainParser.Parse("Akció.\n\n.", 9).Lines[^1].Kind);
        Assert.Equal("Akció.\n\n.", After(source, FountainEditing.Convert(source, 8, K.SceneHeading)));
    }

    [Fact]
    public void EnterDropsTheDotOnceTheHeadingHasAPrefix()
    {
        Assert.Equal("BELSŐ. HÁZ\n\n", After(".belső. ház", FountainEditing.Enter(".belső. ház", 11)));
        Assert.Equal(".HÁZ\n\n", After(".ház", FountainEditing.Enter(".ház", 4)));
        Assert.Equal("", After(".", FountainEditing.Enter(".", 1)));
        // What stands after the heading stays with it.
        Assert.Equal("INT. HOUSE #12# [[N]]\n\n", After(".int. house #12# [[n]]", FountainEditing.Enter(".int. house #12# [[n]]", 22)));
    }

    [Fact]
    public void TheTitlePageFormKeepsWhatItHasNoFieldFor()
    {
        const string source = "Title: X\nNotes: fontos\n    sor\nRevision: kék\n\nAnna.";
        Assert.Equal("Title: Y\nNotes: fontos\n    sor\nRevision: kék\n\nAnna.", (TitlePage.Parse(source) with { Title = "Y" }).AppliedTo(source));
        Assert.Equal("Notes: fontos\n\nAnna.", new TitlePage().AppliedTo("Title: X\nNotes: fontos\n\nAnna."));
    }

    [Fact]
    public void NoTwoScenesGetTheSameNumber()
    {
        const string source = "INT. A #12#\n\nINT. B\n\nINT. C #12A#\n\nINT. D";
        Assert.Equal(["12", "12B", "12A", "12AA"], FountainParser.Parse(ScriptTools.LockSceneNumbers(source)).Scenes.Select(s => s.Label));
        Assert.Equal("INT. A [[n]]", ScriptTools.UnlockSceneNumbers("INT. A #1# [[n]]"));
    }

    [Fact]
    public void ReplacingANameKeepsItACharacter()
    {
        var play = FountainParser.Parse("Anna ül.\n\nANNA (O.S.)\nSzia, Anna!\n\n@McAnna\nIgen?");
        string Replaced(int at) => ScriptTools.ReplacementFor(play, new TextRange(at, 4), "Réka");
        Assert.Equal(["Réka", "RÉKA", "Réka", "Réka"], play.OccurrencesMatching("anna").Select(o => Replaced(o.Range.Location)));
    }

    // MARK: Files

    [Fact]
    public void Utf16FilesAreRead()
    {
        Assert.Equal("Őrült ég.\n", ScreenplayFile.Decode([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("Őrült ég.\r\n")]));
        Assert.Equal("Őrült ég.", ScreenplayFile.Decode([.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes("Őrült ég.")]));
    }

    [Fact]
    public void ControlCharactersCannotCutATextOff()
    {
        static string C(int code) => ((char)code).ToString();
        Assert.Equal("a\nb\nc\nd\n\tef", ScreenplayFile.Clean("a" + C(11) + "b" + C(12) + "c" + C(0x2028) + "d\r\n\te" + C(0) + C(1) + "f"));
        Assert.Equal("INT. A\n", ScreenplayFile.Decode(Encoding.UTF8.GetBytes("INT. A" + C(0) + "\n")));
    }

    [Fact]
    public void HalfASurrogatePairDoesNotPreventSaving()
    {
        string broken = "Anna " + (char)0xD83D + " ül.";
        var (body, snapshots) = SnapshotArchive.Split(ScreenplayFile.Decode(ScreenplayFile.Encode(broken, [new ScriptSnapshot("név", broken)])));
        Assert.StartsWith("Anna ", body);
        Assert.EndsWith(" ül.", Assert.Single(snapshots).Text);
    }

    [Fact]
    public void ATabTakesFourColumnsInPrint() =>
        Assert.Equal("    Anna    ül.", Paginator.Paginate(FountainParser.Parse("\tAnna\tül."), PageFormat.A4)[0].Slots[0]!.Text.String);

    // MARK: Final Draft

    [Theory]
    [InlineData("!INT. nem jelenet")]
    [InlineData("!.45-ös pisztoly.")]
    [InlineData("!# nem szakasz")]
    [InlineData("!Title: nem címlap")]
    [InlineData("INT. HÁZ\n\n@BELSŐ HANG\nSzia.")]
    [InlineData("ANNA\n  \n\nBejön.")]
    public void FinalDraftKeepsWhatALineIs(string source) => Assert.Equal(source + "\n", ThroughFinalDraft(source));

    [Fact]
    public void AnEmptyLineOfDialogueDoesNotCutOffTheRest()
    {
        const string fdx = """<?xml version="1.0"?><FinalDraft DocumentType="Script" Version="5"><Content><Paragraph Type="Character"><Text>ANNA</Text></Paragraph><Paragraph Type="Dialogue"><Text>Egy.</Text></Paragraph><Paragraph Type="Dialogue"><Text></Text></Paragraph><Paragraph Type="Dialogue"><Text>Kettő.</Text></Paragraph></Content></FinalDraft>""";
        Assert.Equal("ANNA\nEgy.\nKettő.\n", FinalDraftImporter.Fountain(Encoding.UTF8.GetBytes(fdx)));
    }

    [Theory]
    [InlineData("Title: CÍM\nCredit: geschrieben von\nAuthor: Minta\nSource: Regény")]
    [InlineData("Title: CÍM\nCredit: Írta és rendezte\nAuthor: Minta")]
    [InlineData("Title: CÍM\nAuthor: Minta")]
    [InlineData("Title: CÍM\nCredit: írta\nAuthor: Minta\nContact: cim@pelda.hu")]
    [InlineData("Title:\n    CÍM\n    ALCÍM\nCredit: írta\nAuthor: Minta")]
    public void FinalDraftKeepsTheTitlePage(string page) => Assert.Equal(page + "\n\nAnna ül.\n", ThroughFinalDraft(page + "\n\nAnna ül."));
}
