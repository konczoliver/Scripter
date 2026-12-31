using Scripter.Core;
using Xunit;

namespace Scripter.Core.Tests;

/// <summary>The assistant's edits with the app's own undo history. The same cases as the Mac's AssistantEditTests, with the same texts expected.</summary>
public class AssistantEditTests
{
    private sealed class Script(string text) : IAssistedScript
    {
        public string Text { get; private set; } = text;
        public bool IsComposing { get; set; }
        public UndoHistory History { get; } = new();

        private void Do(int location, string removed, string inserted, bool typed, McpText.Edit? assistant)
        {
            Assert.Equal(removed, Text.Substring(location, removed.Length));
            Text = Text[..location] + inserted + Text[(location + removed.Length)..];
            History.Push(new UndoStep(location, removed, inserted, DateTime.UtcNow) { Assistant = assistant }, canMerge: typed);
        }

        public void Apply(McpText.Edit edit) => Do(0, Text, edit.Text, false, edit);
        public void UndoInPlace() => Undo();
        /// <summary>As the versions' list in the window does it.</summary>
        public void ReplaceAll(string text) => Do(0, Text, text, false, null);
        public void Undo()
        {
            var step = History.TakeUndo()!;
            Text = Text[..step.Location] + step.Removed + Text[(step.Location + step.Inserted.Length)..];
        }
        public void Redo()
        {
            var step = History.TakeRedo()!;
            Text = Text[..step.Location] + step.Inserted + Text[(step.Location + step.Removed.Length)..];
        }
        public string Insert(string text, string? after = null) => AssistantEdits.Apply(McpText.Inserting(text, Text, after), this).Text;
        public string Replace(string old, string with) => AssistantEdits.Apply(McpText.Replacing(old, with, Text), this).Text;
        /// <summary>A change of the user's anywhere in the text, such as a paste or a cut.</summary>
        public void UserReplaces(string old, string with) => Do(Text.IndexOf(old, StringComparison.Ordinal), old, with, false, null);
        public McpReply UndoLast() => AssistantEdits.UndoLast(this);
        /// <summary>As the keyboard does it: at the end, letter by letter, which the history joins into one step.</summary>
        public void UserTypes(string text)
        {
            foreach (char letter in text) Do(Text.Length, "", letter.ToString(), true, null);
        }
    }

    private const string Source = "BELSŐ. A\n\nAnna ül.\n\nBELSŐ. B\n\nBence áll.\n\nKÜLSŐ. C\n\nVége.\n";
    private const string End = " The user can undo it in Scripter.";

    [Fact]
    public void InsertionNamesTheNewScene()
    {
        var middle = new Script(Source);
        Assert.Equal("Added scene 2, BELSŐ. FOLYOSÓ - ESTE. Later scenes were renumbered: old 2–3 are now 3–4." + End, middle.Insert("BELSŐ. FOLYOSÓ - ESTE\n\nŐ fut.", "1"));
        Assert.Contains("2. BELSŐ. FOLYOSÓ - ESTE\n3. BELSŐ. B\n4. KÜLSŐ. C", McpText.Outline(middle.Text));
        Assert.Equal("Added scene 3, BELSŐ. D. Later scenes were renumbered: old 3 is now 4." + End, new Script(Source).Insert("BELSŐ. D\n\nŰr.", "2"));
        Assert.Equal("Added scene 4, KÜLSŐ. ŰRHAJÓ." + End, new Script(Source).Insert("KÜLSŐ. ŰRHAJÓ\n\nCsend."));
        Assert.Equal("Edited scene 2, BELSŐ. B." + End, new Script(Source).Insert("Bence leül.", "2"));
        Assert.Equal("Added scene 1, BELSŐ. ELSŐ." + End, new Script("").Insert("BELSŐ. ELSŐ\n\nŐ."));
        Assert.Equal("Edited the text, which has no scenes." + End, new Script("").Insert("Csak szöveg."));
        // The same heading again: it is still the inserted one that is new.
        Assert.Equal("Added scene 2, BELSŐ. B. Later scenes were renumbered: old 2–3 are now 3–4." + End, new Script(Source).Insert("BELSŐ. B\n\nMás.", "1"));
    }

    [Fact]
    public void ReplacementNamesTheScenes()
    {
        Assert.Equal("Added scene 1, BELSŐ. NULLA. Later scenes were renumbered: old 1–3 are now 2–4." + End, new Script(Source).Replace("BELSŐ. A", "BELSŐ. NULLA\n\nŰr.\n\nBELSŐ. A"));
        Assert.Equal("Removed old scene 2, BELSŐ. B. Later scenes were renumbered: old 3 is now 2." + End, new Script(Source).Replace("BELSŐ. B\n\nBence áll.\n\n", ""));
        Assert.Equal("Edited scene 2, BELSŐ. B." + End, new Script(Source).Replace("Bence áll.", "Bence őrjöng."));
        Assert.Equal("Changed the heading of scene 3, KÜLSŐ. TETŐ (it was KÜLSŐ. C)." + End, new Script(Source).Replace("KÜLSŐ. C", "KÜLSŐ. TETŐ"));
        Assert.Equal("Edited the text before the first scene." + End, new Script("Title: Tűz\n\n" + Source).Replace("Tűz", "Őr"));
    }

    [Fact]
    public void NumbersAreThoseOfTheOutline()
    {
        var script = new Script("BELSŐ. A\n\nA.\n\nBELSŐ. B\n\nB.\n\nBELSŐ. C #12A#\n\nC.\n\nBELSŐ. D\n\nD.");
        Assert.Equal("Added scene 1A, BELSŐ. ÚJ. Later scenes were renumbered: old 2 is now 3, old 4 is now 5." + End, script.Insert("BELSŐ. ÚJ #1A#\n\nÚj.", "1"));
        Assert.Equal("Edited scene 12A, BELSŐ. C." + End, script.Replace("C.", "Ő."));
        Assert.Contains("1A. BELSŐ. ÚJ\n3. BELSŐ. B\n12A. BELSŐ. C\n5. BELSŐ. D", McpText.Outline(script.Text));
    }

    [Fact]
    public void ManyScenesAreCutShort()
    {
        string many = string.Join("\n\n", Enumerable.Range(1, 9).Select(n => $"BELSŐ. {(char)('F' + n)}\n\nŐ."));
        Assert.StartsWith("Added scenes 4, BELSŐ. G; 5, BELSŐ. H; 6, BELSŐ. I; 7, BELSŐ. J; 8, BELSŐ. K; 9, BELSŐ. L; and 3 more.", new Script(Source).Insert(many));
    }

    [Fact]
    public void UndoesStepByStepAndTheUserCanRedo()
    {
        var script = new Script(Source);
        script.Insert("BELSŐ. ŐRSÉG\n\nŰrlap.", "1");
        string first = script.Text;
        script.Replace("Bence áll.", "Bence őrjöng.");
        string second = script.Text;
        Assert.Equal(new McpReply("Undid your last edit. The text of scene 3, BELSŐ. B was restored. The user can redo it in Scripter."), script.UndoLast());
        Assert.Equal(first, script.Text);
        Assert.Equal(new McpReply("Undid your last edit. The added scene 2, BELSŐ. ŐRSÉG was removed. Later scenes were renumbered: old 3–4 are now 2–3. The user can redo it in Scripter."), script.UndoLast());
        Assert.Equal(Source, script.Text);
        var none = script.UndoLast();
        Assert.True(none.IsError);
        Assert.StartsWith("There is no edit of yours", none.Text);
        Assert.Equal(Source, script.Text);
        script.Redo();
        Assert.Equal(first, script.Text);
        script.Redo();
        Assert.Equal(second, script.Text);
        // What the user has redone is the assistant's again.
        Assert.False(script.UndoLast().IsError);
        Assert.Equal(first, script.Text);
    }

    [Fact]
    public void UndoTellsWhatCameBack()
    {
        static string Undone(string source, Action<Script> edit)
        {
            var script = new Script(source);
            edit(script);
            var reply = script.UndoLast();
            Assert.False(reply.IsError);
            Assert.Equal(source, script.Text);
            const string start = "Undid your last edit. ", end = " The user can redo it in Scripter.";
            Assert.StartsWith(start, reply.Text);
            Assert.EndsWith(end, reply.Text);
            return reply.Text[start.Length..^end.Length];
        }
        Assert.Equal("Scene 2, BELSŐ. B is back. Later scenes were renumbered: old 2 is now 3.", Undone(Source, s => s.Replace("BELSŐ. B\n\nBence áll.\n\n", "")));
        Assert.Equal("Scenes 1, BELSŐ. A; 2, BELSŐ. B are back. Later scenes were renumbered: old 1 is now 3.",
            Undone(Source, s => s.Replace("BELSŐ. A\n\nAnna ül.\n\nBELSŐ. B\n\nBence áll.\n\n", "")));
        Assert.Equal("The added scenes 4, BELSŐ. Ő; 5, BELSŐ. Ű were removed.", Undone(Source, s => s.Insert("BELSŐ. Ő\n\nŰr.\n\nBELSŐ. Ű\n\nŐr.")));
        Assert.Equal("The text of scene 2, BELSŐ. B was restored.", Undone(Source, s => s.Insert("Bence leül.", "2")));
        Assert.Equal("The heading of scene 3, KÜLSŐ. C (it was KÜLSŐ. TETŐ) was restored.", Undone(Source, s => s.Replace("KÜLSŐ. C", "KÜLSŐ. TETŐ")));
        Assert.Equal("Restored the text before the first scene.", Undone("Title: Tűz\n\n" + Source, s => s.Replace("Tűz", "Őr")));
        Assert.Equal("Restored the text, which has no scenes.", Undone("", s => s.Insert("Csak szöveg.")));
        Assert.Equal("Scene 12A, BELSŐ. A is back. Later scenes were renumbered: old 1 is now 2.",
            Undone("BELSŐ. A #12A#\n\nŐ.\n\nKÜLSŐ. B", s => s.Replace("BELSŐ. A #12A#\n\nŐ.\n\n", "")));
    }

    [Fact]
    public void EachEditIsOneStepForTheUser()
    {
        var script = new Script(Source);
        script.Insert("Első.");
        string first = script.Text;
        script.Insert("Második.");
        script.Undo();
        Assert.Equal(first, script.Text);
        script.Undo();
        Assert.Equal(Source, script.Text);
        Assert.True(script.UndoLast().IsError);
    }

    [Fact]
    public void WaitsWhileTheUserComposesACharacter()
    {
        var script = new Script(Source);
        script.Insert("Első.");
        string edited = script.Text;
        script.IsComposing = true;
        var library = new SnapshotLibrary();
        foreach (var reply in new[] { AssistantEdits.Apply(McpText.Inserting("Második.", script.Text, null), script), script.UndoLast(), AssistantEdits.Restore(Version("Ő", "Ő."), script, library) })
            Assert.Equal(McpReply.Failure("The user is just typing. Try again in a moment."), reply);
        Assert.Equal(edited, script.Text);
        Assert.Empty(library.Items);
    }

    [Fact]
    public void NeverUndoesWhatTheUserDid()
    {
        var script = new Script(Source);
        script.UserTypes("Elő");
        Assert.True(script.UndoLast().IsError);
        script.Insert("Asszisztens.");
        string edited = script.Text;
        script.UserTypes("ő");
        string typed = script.Text;
        var refused = script.UndoLast();
        Assert.True(refused.IsError);
        Assert.Contains("the user has changed the screenplay", refused.Text);
        Assert.Equal(typed, script.Text);
        // The user takes back their own change: the assistant's edit is the last one again, and what is under it stays.
        script.Undo();
        Assert.Equal(edited, script.Text);
        Assert.False(script.UndoLast().IsError);
        string before = script.Text;
        Assert.True(script.UndoLast().IsError);
        Assert.Equal(before, script.Text);
        Assert.Contains("Elő", before);
    }

    /// <summary>Whatever the user did, wherever it is, and also if the text is the same again in the end.</summary>
    [Theory]
    [InlineData("before")]
    [InlineData("inside")]
    [InlineData("after")]
    [InlineData("deletes the edit")]
    [InlineData("there and back")]
    [InlineData("after undoing it")]
    public void TheUsersTextIsLeftAlone(string what)
    {
        var script = new Script(Source);
        script.Insert("Asszisztens szövege.", "2");
        switch (what)
        {
            case "before": script.UserReplaces("Anna ül.", "Anna fekszik."); break;
            case "inside": script.UserReplaces("szövege", "átírt szövege"); break;
            case "after": script.UserReplaces("Vége.", "Nincs vége."); break;
            case "deletes the edit": script.UserReplaces("Asszisztens szövege.\n\n", ""); break;
            case "there and back":
                script.UserReplaces("Vége.", "");
                script.UserReplaces("KÜLSŐ. C\n\n", "KÜLSŐ. C\n\nVége.");
                break;
            default:
                script.Undo();
                script.UserReplaces("Vége.", "Nincs vége.");
                break;
        }
        string typed = script.Text;
        var last = script.History.Last;
        foreach (int _ in new[] { 1, 2 })
        {
            var refused = script.UndoLast();
            Assert.True(refused.IsError);
            Assert.StartsWith(what == "after undoing it" ? "There is no edit of yours to undo" : "Nothing was undone: the user has changed the screenplay since your last edit.", refused.Text);
            Assert.Equal(typed, script.Text);
            Assert.Same(last, script.History.Last);
        }
    }

    // MARK: Versions

    private static ScriptSnapshot Version(string name, string text, long time = 1_800_000_000) => new(name, text, DateTimeOffset.FromUnixTimeSeconds(time));

    private static McpReply Restore(string name, Script script, SnapshotLibrary library) =>
        AssistantEdits.Restore(McpText.Snapshot(name, library.Items), script, library);

    [Fact]
    public void ListsVersionsNewestFirst()
    {
        Assert.StartsWith("This screenplay has no saved versions.", McpText.List([]));
        ScriptSnapshot old = Version("Ősi", Source), fresh = Version("Űrös", "", 1_800_009_000), middle = Version("Közép", "BELSŐ. A\n\nŐ ül.", 1_800_005_000);
        string[] lines = McpText.List([old, fresh, middle]).Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.StartsWith($"{McpText.IdOf(fresh)}: Űrös (20", lines[0]);
        Assert.EndsWith(", 0 scenes, 0 words)", lines[0]);
        Assert.StartsWith($"{McpText.IdOf(middle)}: Közép (", lines[1]);
        Assert.Contains(", 1 scene, ", lines[1]);
        Assert.StartsWith($"{McpText.IdOf(old)}: Ősi (", lines[2]);
        Assert.Contains(", 3 scenes, ", lines[2]);
        // Saved at the same moment: in the order of the app's list.
        Assert.Contains("Második", McpText.List([Version("Második", "b"), Version("Első", "a")]).Split('\n')[0]);
    }

    [Fact]
    public void RestoresByIdAndByName()
    {
        ScriptSnapshot first = Version("Őrült változat", "BELSŐ. ŰRHAJÓ\n\nŐ fut."), second = Version("Másik", "Másik.");
        foreach (string name in new[] { McpText.IdOf(first), McpText.IdOf(first).ToLowerInvariant(), "Őrült változat", " őrült VÁLTOZAT " })
        {
            var script = new Script(Source);
            var library = new SnapshotLibrary([second, first]);
            var reply = Restore(name, script, library);
            Assert.False(reply.IsError);
            Assert.Equal(first.Text, script.Text);
            var backup = library.Items[0];
            Assert.Equal([backup, second, first], library.Items);
            Assert.Equal(Source, backup.Text);
            Assert.EndsWith("(Őrült változat)", backup.Name);
            Assert.StartsWith($"Restored Őrült változat. The screenplay now has 1 scene. The text from before was saved as {backup.Name}, id {McpText.IdOf(backup)}.", reply.Text);
            Assert.Contains("get_outline", reply.Text);
            Assert.Equal(library.Items.Select(s => s.Text), SnapshotArchive.Split(SnapshotArchive.Join(script.Text, library.Items)).Snapshots.Select(s => s.Text));
        }
    }

    [Fact]
    public void RefusesUnclearOrUnknownVersions()
    {
        ScriptSnapshot one = Version("Kész", "Egy."), two = Version("Kész", "Kettő.");
        var script = new Script(Source);
        var library = new SnapshotLibrary([one, two]);
        Assert.Equal("Several saved versions have this name. Use the id from list_snapshots.", Assert.Throws<McpText.Failure>(() => Restore("Kész", script, library)).Message);
        Assert.Equal("This screenplay has no saved version called Nincs. list_snapshots lists them.", Assert.Throws<McpText.Failure>(() => Restore("Nincs", script, library)).Message);
        Assert.Equal(Source, script.Text);
        Assert.Equal([one, two], library.Items);
        Assert.False(script.History.CanUndo);
        Assert.False(Restore(McpText.IdOf(two), script, library).IsError);
        Assert.Equal("Kettő.", script.Text);
    }

    [Fact]
    public void RestoringWhatIsThereChangesNothing()
    {
        ScriptSnapshot other = Version("Más", "Más."), same = Version("Ugyanez", Source);
        var script = new Script(Source);
        var library = new SnapshotLibrary([other, same]);
        Assert.Equal(new McpReply("Nothing changed: the text is already the same as Ugyanez."), Restore("Ugyanez", script, library));
        Assert.Equal([other, same], library.Items);
        Assert.False(script.History.CanUndo);
        Assert.True(SnapshotArchive.CanKeep(Version("Ő/ű */", "/* ő */ ű")));
        Assert.True(SnapshotArchive.CanKeep(Version("", "")));
        Assert.False(SnapshotArchive.CanKeep(Version("a", "a\ud83d")));
    }

    [Fact]
    public void ARestoredVersionIsOneStep()
    {
        var kept = Version("Ő", "KÜLSŐ. ŰR\n\nŐr.");
        var script = new Script(Source);
        var library = new SnapshotLibrary([kept]);
        Restore("Ő", script, library);
        script.Undo();
        Assert.Equal(Source, script.Text);
        Assert.False(script.History.CanUndo);
        script.Redo();
        Assert.Equal(kept.Text, script.Text);
        var reply = script.UndoLast();
        Assert.False(reply.IsError);
        Assert.StartsWith("Undid your last edit. ", reply.Text);
        Assert.Equal(Source, script.Text);
        script.Redo();
        Assert.Equal(kept.Text, script.Text);
        Assert.Equal(2, library.Items.Count);
        Assert.Equal(kept, library.Items[^1]);
        // After the user's change it stays.
        script.UserTypes(" Új.");
        string typed = script.Text;
        Assert.True(script.UndoLast().IsError);
        Assert.Equal(typed, script.Text);
    }

    /// <summary>From the versions' list in the window, or by the assistant.</summary>
    private static (bool Failed, string Text) Restore(ScriptSnapshot snapshot, Script script, SnapshotLibrary library, bool byAssistant, Func<ScriptSnapshot, bool>? canKeep = null)
    {
        if (!byAssistant) return (SnapshotRestore.Run(snapshot, script.Text, library, script.ReplaceAll, canKeep).Result == SnapshotRestore.Result.NotSaved, "");
        var reply = AssistantEdits.Restore(snapshot, script, library, canKeep);
        return (reply.IsError, reply.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BothWaysOfRestoringSaveOnlyWhatIsNotSavedYet(bool byAssistant)
    {
        var target = Version("Ő", "KÜLSŐ. ŰR\n\nŐr.");
        var script = new Script(Source);
        var library = new SnapshotLibrary([target]);
        Assert.False(Restore(target, script, library, byAssistant).Failed);
        var backup = library.Items[0];
        Assert.Equal([backup, target], library.Items);
        Assert.Equal(Source, backup.Text);
        Assert.Equal(target.Text, script.Text);
        script.Undo();
        Assert.Equal(Source, script.Text);
        Assert.False(script.History.CanUndo);

        // The text is in the backup now: no second one, and the versions stay as they are, equal ones too.
        var twin = Version("Ugyanaz", Source);
        var more = new SnapshotLibrary([backup, twin, target]);
        var again = Restore(target, script, more, byAssistant, _ => false);
        Assert.False(again.Failed);
        Assert.Equal(target.Text, script.Text);
        Assert.Equal([backup, twin, target], more.Items);
        if (byAssistant)
            Assert.Contains($"No new version was needed, as the text from before is already saved as {backup.Name}, id {McpText.IdOf(backup)}.", again.Text);
        script.Undo();
        Assert.Equal(Source, script.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NeitherWayRestoresWithoutTheBackup(bool byAssistant)
    {
        var target = Version("Ő", "Őr.");
        var script = new Script(Source);
        var library = new SnapshotLibrary([target]);
        Assert.True(Restore(target, script, library, byAssistant, _ => false).Failed);
        Assert.Equal(Source, script.Text);
        Assert.Equal([target], library.Items);
        Assert.False(script.History.CanUndo);
        // With the app's own check: half of an emoji would not come back from the file.
        var broken = new Script("Ő \ud83d");
        Assert.True(Restore(target, broken, library, byAssistant).Failed);
        Assert.Equal([target], library.Items);
    }

    /// <summary>What the user typed right before or after is a step of its own, which the assistant's edits do not take along.</summary>
    [Theory]
    [InlineData("")]
    [InlineData(Source)]
    public void TypingAroundIsAStepOfItsOwn(string start)
    {
        var script = new Script(start);
        script.UserTypes("Még");
        string typed = script.Text;
        script.Insert("Ő új.");
        Assert.False(script.UndoLast().IsError);
        Assert.Equal(typed, script.Text);
        script.Replace("Még", "Máris");
        string edited = script.Text;
        script.UserTypes("x");
        script.Undo();
        Assert.Equal(edited, script.Text);
        script.Undo();
        Assert.Equal(typed, script.Text);
        script.Undo();
        Assert.Equal(start, script.Text);
    }

    [Fact]
    public void OnlyExactlyTheSameTextCountsAsSaved()
    {
        const string composed = "\u0151", decomposed = "o\u030B";
        var library = new SnapshotLibrary([Version("A", composed)]);
        Assert.NotNull(library.VersionWith(composed));
        Assert.Null(library.VersionWith(decomposed));
        Assert.Null(library.VersionWith(composed + "\n"));
    }

    [Fact]
    public void RestoresAnEmptyVersion()
    {
        var script = new Script(Source);
        var library = new SnapshotLibrary([Version("Üres", "")]);
        Assert.Contains("now has no scenes.", Restore("Üres", script, library).Text);
        Assert.Equal("", script.Text);
        Assert.Equal(Source, library.Items[0].Text);
        Assert.False(script.UndoLast().IsError);
        Assert.Equal(Source, script.Text);
    }

    [Fact]
    public void VersionsStayWithTheirScreenplay()
    {
        Script one = new(Source), two = new("Második.");
        ScriptSnapshot mine = Version("Enyém", "Első ő."), theirs = Version("Övé", "Másik ű.");
        SnapshotLibrary library = new([mine]), other = new([theirs]);
        Assert.Throws<McpText.Failure>(() => Restore("Övé", one, library));
        Assert.Throws<McpText.Failure>(() => Restore(McpText.IdOf(theirs), one, library));
        Assert.Equal(Source, one.Text);
        Restore("Enyém", one, library);
        Assert.Equal("Első ő.", one.Text);
        Assert.Equal("Második.", two.Text);
        Assert.Equal([theirs], other.Items);
    }

    [Fact]
    public void UndoStaysInItsOwnScreenplay()
    {
        Script one = new(Source), two = new(Source);
        one.Insert("Egy.");
        two.Insert("Kettő.");
        string other = two.Text;
        Assert.False(one.UndoLast().IsError);
        Assert.Equal(Source, one.Text);
        Assert.True(one.UndoLast().IsError);
        Assert.Equal(other, two.Text);
    }
}
