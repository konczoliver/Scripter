namespace Scripter.Core;

/// <summary>One change of the text. Before and After are the selections around a command's edit, which can be far from the text
/// it changed. Typing has none: there the caret belongs at the change.</summary>
public sealed record UndoStep(int Location, string Removed, string Inserted, DateTime When, TextRange? Before = null, TextRange? After = null)
{
    /// <summary>Set on an edit made by an assistant. It stays with the step through undo and redo, so the step on top tells
    /// whose the last change was.</summary>
    public McpText.Edit? Assistant { get; init; }

    /// <summary>What is typed right after it is a step of its own.</summary>
    public bool IsClosed { get; init; }

    /// <summary>How far the view was scrolled before the edit, if undo is to bring that back too.</summary>
    public double? View { get; init; }
}

/// <summary>The steps of undo and redo of a document.</summary>
public sealed class UndoHistory
{
    private static readonly TimeSpan CoalesceWindow = TimeSpan.FromSeconds(1.2);
    private readonly List<UndoStep> undo = [], redo = [];

    public bool CanUndo => undo.Count > 0;
    public bool CanRedo => redo.Count > 0;

    /// <summary>The step undo would take back.</summary>
    public UndoStep? Last => undo.Count > 0 ? undo[^1] : null;

    /// <summary>Whether any edit of an assistant is in the text now.</summary>
    public bool HasAssistantEdit => undo.Any(step => step.Assistant != null);

    public void Clear()
    {
        undo.Clear();
        redo.Clear();
    }

    /// <param name="canMerge">Typing: it may become part of the step before it.</param>
    public void Push(UndoStep step, bool canMerge)
    {
        redo.Clear();
        if (canMerge && Last is { IsClosed: false, Assistant: null } last)
        {
            bool recent = step.When - last.When < CoalesceWindow;
            // A run of typed characters, up to the end of a word.
            if (recent && step.Removed.Length == 0 && step.Inserted.Length == 1 && step.Inserted != "\n" && last.Inserted.Length > 0
                && step.Location == last.Location + last.Inserted.Length && !last.Inserted.EndsWith('\n')
                && !(step.Inserted != " " && last.Inserted.EndsWith(' ')))
            {
                undo[^1] = last with { Inserted = last.Inserted + step.Inserted, When = step.When, After = null };
                return;
            }
            // A run of Backspaces.
            if (recent && step.Inserted.Length == 0 && step.Removed.Length == 1 && last.Inserted.Length == 0 && step.Location + 1 == last.Location)
            {
                undo[^1] = new UndoStep(step.Location, step.Removed + last.Removed, "", step.When);
                return;
            }
        }
        undo.Add(step);
    }

    /// <summary>The step to take back, which can be redone from now on.</summary>
    public UndoStep? TakeUndo() => Move(undo, redo);

    public UndoStep? TakeRedo() => Move(redo, undo);

    private static UndoStep? Move(List<UndoStep> from, List<UndoStep> to)
    {
        if (from.Count == 0) return null;
        var step = from[^1];
        from.RemoveAt(from.Count - 1);
        to.Add(step);
        return step;
    }
}
