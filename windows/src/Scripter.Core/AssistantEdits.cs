namespace Scripter.Core;

/// <summary>An open screenplay as the assistant's edits see it: the text box in the app, or a stand-in in the tests.</summary>
public interface IAssistedScript
{
    string Text { get; }
    /// <summary>The user is in the middle of composing a character.</summary>
    bool IsComposing { get; }
    UndoHistory History { get; }
    /// <summary>The whole new text as one step of undo, marked as the assistant's, with the view and the caret left where they are.</summary>
    void Apply(McpText.Edit edit);
    /// <summary>Takes back the last step, with the view and the caret left where they are.</summary>
    void UndoInPlace();
}

/// <summary>The assistant's edits in the document's own undo history, where each is a step marked as the assistant's.</summary>
public static class AssistantEdits
{
    private static readonly McpReply Busy = McpReply.Failure("The user is just typing. Try again in a moment.");

    /// <summary>As a single step that the user can undo.</summary>
    public static McpReply Apply(McpText.Edit edit, IAssistedScript script)
    {
        if (script.IsComposing) return Busy;
        string source = script.Text;
        if (edit.Text == source) return new McpReply("Nothing changed: the text is the same.");
        string changes = McpText.Changes(source, edit.Text, edit.Old, edit.New);
        script.Apply(edit);
        return new McpReply(changes + " The user can undo it in Scripter.");
    }

    public static McpReply Restore(ScriptSnapshot snapshot, IAssistedScript script, SnapshotLibrary library, Func<ScriptSnapshot, bool>? canKeep = null)
    {
        if (script.IsComposing) return Busy;
        var outcome = SnapshotRestore.Run(snapshot, script.Text, library,
            text => script.Apply(new McpText.Edit(text, new TextRange(0, script.Text.Length), new TextRange(0, text.Length))), canKeep);
        switch (outcome.Result)
        {
            case SnapshotRestore.Result.Unchanged:
                return new McpReply($"Nothing changed: the text is already the same as {snapshot.Name}.");
            case SnapshotRestore.Result.NotSaved:
                return McpReply.Failure("Nothing was restored: the present text could not be saved as a version first.");
            default:
                int scenes = FountainParser.Parse(script.Text).Scenes.Count;
                return new McpReply($"Restored {snapshot.Name}. The screenplay now has {(scenes == 0 ? "no scenes" : McpText.Counted(scenes, "scene"))}. "
                    + (outcome.IsNew ? "The text from before was saved as" : "No new version was needed, as the text from before is already saved as")
                    + $" {outcome.Before!.Name}, id {McpText.IdOf(outcome.Before)}. "
                    + "Scene numbers may have changed: read the outline again with get_outline. The user can undo it in Scripter.");
        }
    }

    public static McpReply UndoLast(IAssistedScript script)
    {
        if (script.IsComposing) return Busy;
        if (!script.History.HasAssistantEdit) return McpReply.Failure("There is no edit of yours to undo in this screenplay.");
        string source = script.Text;
        if (script.History.Last?.Assistant is not { } edit || edit.Text != source)
            return McpReply.Failure("Nothing was undone: the user has changed the screenplay since your last edit. Read it again, and use edit_screenplay if something still has to change.");
        script.UndoInPlace();
        return new McpReply($"Undid your last edit. {McpText.Changes(source, script.Text, edit.New, edit.Old, undoing: true)} The user can redo it in Scripter.");
    }
}

/// <summary>Puts a version in place of the text, for the user and the assistant alike.</summary>
public static class SnapshotRestore
{
    public enum Result
    {
        /// <summary>The text is the same as the version already.</summary>
        Unchanged,
        /// <summary>The present text is in no version and could not be saved as one, so it was left as it is.</summary>
        NotSaved,
        Restored,
    }

    /// <param name="Before">The version with the text from before.</param>
    /// <param name="IsNew">Whether it was saved now, or was there already.</param>
    public readonly record struct Outcome(Result Result, ScriptSnapshot? Before = null, bool IsNew = false);

    public static Outcome Run(ScriptSnapshot snapshot, string current, SnapshotLibrary library, Action<string> replace, Func<ScriptSnapshot, bool>? canKeep = null)
    {
        string text = ScreenplayFile.Clean(snapshot.Text);
        if (text == current) return new Outcome(Result.Unchanged);
        var kept = library.VersionWith(current);
        var before = kept ?? new ScriptSnapshot(Strings.L("Visszaállítás előtt") + " (" + snapshot.Name + ")", current);
        if (kept == null)
        {
            if (!(canKeep ?? SnapshotArchive.CanKeep)(before)) return new Outcome(Result.NotSaved);
            library.Items.Insert(0, before);
        }
        replace(text);
        return new Outcome(Result.Restored, before, kept == null);
    }
}
