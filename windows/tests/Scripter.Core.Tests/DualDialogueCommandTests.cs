using Scripter.Core;
using Xunit;

namespace Scripter.Core.Tests;

/// <summary>The Dual Dialogue command: the `^` after the name, on and off. The same cases as the Mac's DualDialogueCommandTests.</summary>
public class DualDialogueCommandTests
{
    private const string Speeches = "ANNA\nNem kell app!\n\nBENCE\n(halkan)\nNem kell gondolkodnod.\n\nAnna kimegy.";

    private static string? After(string source, TextEdit? edit) =>
        edit == null ? null : source[..edit.Range.Location] + edit.Replacement + source[edit.Range.End..];
    private static int At(string text, string source) => source.IndexOf(text, StringComparison.Ordinal);

    [Theory]
    [InlineData("BENCE")]
    [InlineData("halkan")]
    [InlineData("gondolkodnod")]
    public void GoesOnTheSecondSpeechFromAnyOfItsLines(string place)
    {
        Assert.Equal(Speeches.Replace("BENCE\n", "BENCE ^\n"), After(Speeches, ScriptTools.ToggleDualDialogue(Speeches, At(place, Speeches))));
        Assert.Equal(new ScriptTools.DualDialogueState(false, true), ScriptTools.DualDialogue(Speeches, At(place, Speeches)));
    }

    [Fact]
    public void ComesOffAgain()
    {
        string dual = Speeches.Replace("BENCE\n", "BENCE ^\n");
        Assert.Equal(new ScriptTools.DualDialogueState(true, true), ScriptTools.DualDialogue(dual, At("gondolkodnod", dual)));
        Assert.Equal(Speeches, After(dual, ScriptTools.ToggleDualDialogue(dual, At("gondolkodnod", dual))));
        const string noted = "ANNA\nIgen.\n\nBENCE ^ [[n]]\nNem.";
        Assert.Equal("ANNA\nIgen.\n\nBENCE [[n]]\nNem.", After(noted, ScriptTools.ToggleDualDialogue(noted, At("Nem", noted))));
    }

    [Fact]
    public void GoesBeforeTheNotesOfTheName()
    {
        const string noted = "ANNA\nIgen.\n\nBENCE (O.S.) [[n]]\nNem.";
        Assert.Equal("ANNA\nIgen.\n\nBENCE (O.S.) ^ [[n]]\nNem.", After(noted, ScriptTools.ToggleDualDialogue(noted, At("Nem", noted))));
    }

    [Theory]
    [InlineData(Speeches, "ANNA")]
    [InlineData(Speeches, "kimegy")]
    [InlineData("Anna ül.\n\nBENCE\nNem.", "Nem")]
    [InlineData("ANNA\nIgen.\n\nBenc bejön.\n\nBENCE\nNem.", "Nem")]
    [InlineData("ANNA\nA.\n\nBENCE ^\nB.\n\nCILI\nC.", "C.")]
    public void NeedsASpeechRightBeforeIt(string source, string place)
    {
        Assert.Null(ScriptTools.ToggleDualDialogue(source, At(place, source)));
        Assert.False(ScriptTools.DualDialogue(source, At(place, source)).IsAvailable);
    }

    [Fact]
    public void TheCaretStaysAtItsWord()
    {
        var edit = ScriptTools.ToggleDualDialogue(Speeches, At("gondolkodnod", Speeches))!;
        Assert.StartsWith("gondolkodnod", After(Speeches, edit)![edit.Caret..]);
    }

    [Fact]
    public void PrintsSideBySide()
    {
        var edit = ScriptTools.ToggleDualDialogue(Speeches, At("BENCE", Speeches));
        var pages = Paginator.Paginate(FountainParser.Parse(After(Speeches, edit)!), PageFormat.A4);
        Assert.Contains(pages[0].Slots, slot => slot?.Beside != null);
    }
}
