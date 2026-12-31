using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scripter.Core;

namespace Scripter.App;

/// <summary>What the sidebar lists show. Plain data, so that x:Bind can be checked when building. The Core records
/// stay internal here: the XAML compiler generates setters for every public type it can reach.</summary>
public sealed class SceneRow(SceneInfo scene)
{
    internal SceneInfo Scene { get; } = scene;
    public string Label => Scene.Label;
    public string Heading => Scene.Heading;
    public string Synopsis => Scene.Synopsis ?? "";
    public Visibility SynopsisVisibility => Scene.Synopsis == null ? Visibility.Collapsed : Visibility.Visible;
    /// <summary>What a screen reader says for the row.</summary>
    public override string ToString() => Label + ". " + Heading;
}

/// <summary>A note under its scene.</summary>
public sealed class NoteRow(NoteInfo note)
{
    internal NoteInfo Note { get; } = note;
    public string Text => Note.Text;
    public override string ToString() => Strings.L("Jegyzet") + ": " + Text;
}

public sealed class CharacterRow(CharacterInfo character, bool expanded)
{
    internal CharacterInfo Character { get; } = character;
    public string Name => Character.Name;
    public string Chevron => expanded ? "" : "";
    public string CountsText => Strings.Count(Character.Scenes, "jelenet") + " · " + Strings.Count(Character.Speeches, "replika")
        + " · " + Strings.Count(Character.Words, "szó");
    public override string ToString() => Name + ", " + CountsText;
}

public sealed class OccurrenceRow(CharacterOccurrence occurrence, int index)
{
    public int Index { get; } = index;
    public string Label => occurrence.SceneLabel ?? "–";
    public string Before => occurrence.Before;
    public string Match => occurrence.Match;
    public string After => occurrence.After;
    public override string ToString() => Label + ": " + Before + Match + After;
}

public sealed class SnapshotRow(ScriptSnapshot snapshot, bool isRevisionBase)
{
    internal ScriptSnapshot Snapshot { get; } = snapshot;
    public string Name => Snapshot.Name;
    /// <summary>The PDF marks what has changed since this one.</summary>
    public Visibility MarkVisibility => isRevisionBase ? Visibility.Visible : Visibility.Collapsed;
    public string MarkTip => Strings.L("A PDF csillaggal jelöli az ehhez képest változott sorokat");
    public string Detail => Formatting.Date(Snapshot.Date) + " · " + Strings.Count(Snapshot.WordCount, "szó");
    public override string ToString() => Name + ", " + Detail;
}

public sealed partial class SceneRowSelector : DataTemplateSelector
{
    public DataTemplate? SceneTemplate { get; set; }
    public DataTemplate? NoteTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is NoteRow ? NoteTemplate : SceneTemplate;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

public sealed partial class CharacterRowSelector : DataTemplateSelector
{
    public DataTemplate? CharacterTemplate { get; set; }
    public DataTemplate? OccurrenceTemplate { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item is OccurrenceRow ? OccurrenceTemplate : CharacterTemplate;
    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}

public static class Formatting
{
    /// <summary>Date and time in the format of the system's language.</summary>
    public static string Date(DateTimeOffset date) =>
        date.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
}
