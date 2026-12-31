using System.Globalization;

namespace Scripter.Core;

/// <summary>The assistant's tools' work on the text itself.</summary>
public static class McpText
{
    public sealed class Failure(string message) : Exception(message);

    /// <summary>A new text, and where it differs: `Old` in the text before it was replaced by `New` in this one.</summary>
    public sealed record Edit(string Text, TextRange Old, TextRange New);

    private static bool Same(string one, string other) =>
        string.Equals(SnapshotArchive.Repaired(one).Normalize(), SnapshotArchive.Repaired(other).Normalize(), StringComparison.OrdinalIgnoreCase);

    /// <summary>"1 scene", but "0 scenes" and "2 scenes".</summary>
    public static string Counted(int count, string one, string? several = null) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + (count == 1 ? one : several ?? one + "s");

    /// <summary>How long a screenplay is, as the lists of screenplays and of versions tell it.</summary>
    public static string Length(string source)
    {
        var play = FountainParser.Parse(source);
        return $"{Counted(play.Scenes.Count, "scene")}, {Counted(play.WordCount, "word")}";
    }

    /// <summary>Which of the open screenplays is meant, the frontmost one being the first: by its id, or else by its name, if only
    /// one has it. The names are compared as those of the versions are.</summary>
    public static T Choose<T>(IReadOnlyList<T> open, string? wanted, Func<T, string> id, Func<T, string> name)
    {
        if (open.Count == 0) throw new Failure("No screenplay is open in Scripter. Ask the user to open one.");
        if (wanted == null) return open[0];
        var matches = open.Where(d => id(d) == wanted).ToList();
        if (matches.Count == 0) matches = open.Where(d => Same(name(d), wanted)).ToList();
        if (matches.Count == 0) throw new Failure($"No open screenplay is called {wanted}. list_screenplays lists them.");
        if (matches.Count > 1) throw new Failure("Several open screenplays have this name. Use the id from list_screenplays.");
        return matches[0];
    }

    /// <summary>By its label, as shown in the scene list, or else by its place in the order.</summary>
    private static TextRange Scene(string name, Screenplay play)
    {
        var scenes = play.Scenes;
        string wanted = name.TrimSpaces();
        int index = scenes.FindIndex(s => Same(s.Label, wanted));
        if (index < 0) index = scenes.FindIndex(s => s.Number.ToString(CultureInfo.InvariantCulture) == wanted);
        if (index < 0) throw new Failure($"There is no scene {wanted}. get_outline lists the scenes.");
        int end = index + 1 < scenes.Count ? scenes[index + 1].Location : play.Lines[^1].Range.End;
        return new TextRange(scenes[index].Location, end - scenes[index].Location);
    }

    public static string Outline(string source)
    {
        var play = FountainParser.Parse(source);
        var parts = new List<string>();
        var scenes = play.Scenes;
        parts.Add(scenes.Count == 0 ? "No scenes yet."
            : "Scenes:\n" + string.Join("\n", scenes.Select(s => $"{s.Label}. {s.Heading}" + (s.Synopsis != null ? " = " + s.Synopsis : ""))));
        var characters = play.Characters;
        if (characters.Count != 0)
            parts.Add("Characters:\n" + string.Join("\n", characters.Select(c => $"{c.Name}: {Counted(c.Scenes, "scene")}, {Counted(c.Speeches, "speech", "speeches")}, {Counted(c.Words, "word")}")));
        var notes = ScriptTools.Notes(source);
        if (notes.Count != 0) parts.Add("Notes:\n" + string.Join("\n", notes.Select(n => "- " + n.Text)));
        return string.Join("\n\n", parts);
    }

    public static string Passage(string source, string? scene)
    {
        if (scene == null) return source;
        var range = Scene(scene, FountainParser.Parse(source));
        return source.Substring(range.Location, range.Length).Trim('\n');
    }

    public static Edit Replacing(string old, string with, string source)
    {
        old = ScreenplayFile.Clean(old);
        string fresh = ScreenplayFile.Clean(with);
        if (old.Length == 0) throw new Failure("old_text is empty. To add text, use insert_text.");
        // Ordinal, so that accents and capitals count and the lengths are those of the text itself.
        int first = source.IndexOf(old, StringComparison.Ordinal);
        if (first < 0) throw new Failure("old_text is not in the screenplay. Read it again: the user may have changed it.");
        if (source.IndexOf(old, first + 1, StringComparison.Ordinal) >= 0)
            throw new Failure("old_text is in the screenplay more than once. Take in more of the text around it.");
        return new Edit(source[..first] + fresh + source[(first + old.Length)..], new TextRange(first, old.Length), new TextRange(first, fresh.Length));
    }

    /// <summary>One blank line before and after what is put in, as between any two elements.</summary>
    public static Edit Inserting(string added, string source, string? afterScene)
    {
        added = ScreenplayFile.Clean(added).Trim('\n');
        if (string.IsNullOrWhiteSpace(added)) throw new Failure("text is empty.");
        int place = afterScene != null ? Scene(afterScene, FountainParser.Parse(source)).End : source.Length;
        static string Trimmed(string part, bool atEnd)
        {
            var lines = part.Split('\n').ToList();
            while (lines.Count > 0 && (atEnd ? lines[^1] : lines[0]).TrimSpaces().Length == 0) lines.RemoveAt(atEnd ? lines.Count - 1 : 0);
            return string.Join("\n", lines);
        }
        string before = Trimmed(source[..place], atEnd: true), after = Trimmed(source[place..], atEnd: false);
        string result = string.Join("\n\n", new[] { before, added, after }.Where(p => p.Length != 0)) + (source.EndsWith('\n') && after.Length == 0 ? "\n" : "");
        return new Edit(result, new TextRange(before.Length, source.Length - after.Length - before.Length),
            new TextRange(before.Length, result.Length - after.Length - before.Length));
    }

    // MARK: Versions

    /// <summary>As the app and the file show it.</summary>
    public static string IdOf(ScriptSnapshot snapshot) => snapshot.Id.ToString("D").ToUpperInvariant();

    /// <summary>The newest first, with the time as the user's clock shows it. Those of the same moment stay in the order of the
    /// app's own list, which is also the newest first.</summary>
    public static string List(IEnumerable<ScriptSnapshot> snapshots)
    {
        var lines = snapshots.OrderByDescending(s => s.Date).Select(snapshot =>
        {
            string time = snapshot.Date.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            return $"{IdOf(snapshot)}: {snapshot.Name} ({time}, {Length(snapshot.Text)})";
        }).ToList();
        return lines.Count == 0 ? "This screenplay has no saved versions. create_snapshot saves one." : string.Join("\n", lines);
    }

    /// <summary>By its id, or else by its name, if only one has it.</summary>
    public static ScriptSnapshot Snapshot(string name, IReadOnlyCollection<ScriptSnapshot> snapshots)
    {
        string wanted = name.Trim();
        if (snapshots.FirstOrDefault(s => Same(IdOf(s), wanted)) is { } known) return known;
        var matches = snapshots.Where(s => Same(s.Name.Trim(), wanted)).ToList();
        if (matches.Count == 0) throw new Failure($"This screenplay has no saved version called {wanted}. list_snapshots lists them.");
        if (matches.Count > 1) throw new Failure("Several saved versions have this name. Use the id from list_snapshots.");
        return matches[0];
    }

    // MARK: Changes

    private sealed record Part(SceneInfo Info, int HeadingEnd, string Body)
    {
        public string Name => $"{Info.Label}, {Info.Heading}";
    }

    private static (string Front, List<Part> Scenes) Parts(string source)
    {
        var play = FountainParser.Parse(source);
        var scenes = play.Scenes;
        string Trimmed(int from, int to) => source[from..Math.Max(from, to)].Trim();
        return (Trimmed(0, scenes.Count > 0 ? scenes[0].Location : source.Length), scenes.Select((scene, index) =>
        {
            int headingEnd = Math.Min(play.Lines[scene.LineIndex].Range.End, source.Length);
            return new Part(scene, headingEnd, Trimmed(headingEnd, index + 1 < scenes.Count ? scenes[index + 1].Location : source.Length));
        }).ToList());
    }

    /// <summary>The pairs of a longest common subsequence, by their places in the two lists.</summary>
    private static List<(int Old, int New)> Common(List<string> old, List<string> fresh)
    {
        var length = new int[old.Count + 1, fresh.Count + 1];
        for (int i = old.Count - 1; i >= 0; i--)
            for (int j = fresh.Count - 1; j >= 0; j--)
                length[i, j] = old[i] == fresh[j] ? length[i + 1, j + 1] + 1 : Math.Max(length[i + 1, j], length[i, j + 1]);
        var pairs = new List<(int, int)>();
        for (int i = 0, j = 0; i < old.Count && j < fresh.Count;)
        {
            if (old[i] == fresh[j]) pairs.Add((i++, j++));
            else if (length[i + 1, j] >= length[i, j + 1]) i++;
            else j++;
        }
        return pairs;
    }

    /// <summary>What an edit did to the scenes, with the numbers of get_outline: which it added, removed or changed, and which
    /// others have a new number. `old` and `fresh` are the ranges that differ. Outside them a heading is known by its place, as
    /// there may be several alike. With `undoing` it tells what came back, `result` being the text from before an edit.</summary>
    public static string Changes(string source, string result, TextRange old, TextRange fresh, bool undoing = false)
    {
        var before = Parts(source);
        var after = Parts(result);
        var places = after.Scenes.Select((scene, index) => (scene.Info.Location, index)).ToDictionary(p => p.Location, p => p.index);
        var pairs = new List<(int Old, int New)>();
        var gone = new List<int>();
        for (int index = 0; index < before.Scenes.Count; index++)
        {
            var scene = before.Scenes[index];
            int? place = scene.HeadingEnd <= old.Location ? scene.Info.Location
                : scene.Info.Location >= old.End ? scene.Info.Location - old.End + fresh.End : null;
            if (place is { } at && places.TryGetValue(at, out int match)) pairs.Add((index, match));
            else gone.Add(index);
        }
        var placed = pairs.Select(p => p.New).ToHashSet();
        var added = Enumerable.Range(0, after.Scenes.Count).Where(i => !placed.Contains(i)).ToList();
        // Within the edit, a scene is the same if its heading is.
        var common = Common(gone.Select(i => before.Scenes[i].Info.Heading).ToList(), added.Select(i => after.Scenes[i].Info.Heading).ToList())
            .Select(p => (Old: gone[p.Old], New: added[p.New])).ToList();
        pairs.AddRange(common);
        gone.RemoveAll(i => common.Any(p => p.Old == i));
        added.RemoveAll(i => common.Any(p => p.New == i));
        // As many new headings as old ones: rewritten ones.
        if (gone.Count == added.Count)
        {
            pairs.AddRange(gone.Zip(added));
            gone.Clear();
            added.Clear();
        }
        pairs.Sort((a, b) => a.New.CompareTo(b.New));

        var what = new List<string>();
        // "one name end." or "several name; name severalEnd."
        void Tell(string one, string several, IEnumerable<string> all, string end = "", string severalEnd = "")
        {
            var names = all.ToList();
            if (names.Count == 0) return;
            if (names.Count == 1)
            {
                what.Add($"{one} {names[0]}{end}.");
                return;
            }
            var shown = names.Count > 8 ? names.Take(6).Append($"and {names.Count - 6} more") : names;
            what.Add($"{several} {string.Join("; ", shown)}{severalEnd}.");
        }
        bool IsRenamed((int Old, int New) p) => before.Scenes[p.Old].Info.Heading != after.Scenes[p.New].Info.Heading;
        var addedNames = added.Select(i => after.Scenes[i].Name);
        var goneNames = gone.Select(i => before.Scenes[i].Name);
        var renamed = pairs.Where(IsRenamed).Select(p => $"{after.Scenes[p.New].Name} (it was {before.Scenes[p.Old].Info.Heading})");
        var edited = pairs.Where(p => !IsRenamed(p) && before.Scenes[p.Old].Body != after.Scenes[p.New].Body).Select(p => after.Scenes[p.New].Name);
        if (undoing)
        {
            Tell("Scene", "Scenes", addedNames, " is back", " are back");
            Tell("The added scene", "The added scenes", goneNames, " was removed", " were removed");
            Tell("The heading of scene", "The headings of scenes", renamed, " was restored", " were restored");
            Tell("The text of scene", "The text of scenes", edited, " was restored", " was restored");
        }
        else
        {
            Tell("Added scene", "Added scenes", addedNames);
            Tell("Removed old scene", "Removed old scenes", goneNames);
            Tell("Changed the heading of scene", "Changed the headings of scenes", renamed);
            Tell("Edited scene", "Edited scenes", edited);
        }
        if (before.Front != after.Front && before.Scenes.Count == 0 == (after.Scenes.Count == 0))
        {
            string place = after.Scenes.Count == 0 ? "the text, which has no scenes" : "the text before the first scene";
            what.Add((undoing ? "Restored " : "Edited ") + place + ".");
        }
        if (what.Count == 0) what.Add("Only blank lines changed.");
        if (Renumbered(pairs.Select(p => (before.Scenes[p.Old].Info.Label, after.Scenes[p.New].Info.Label))) is { } renumbered) what.Add(renumbered);
        return string.Join(" ", what);
    }

    private sealed record Run(string Old, string New, int? FirstOld = null, int? FirstNew = null, int Count = 1);

    /// <summary>Runs of numbers that moved together, as ranges.</summary>
    private static string? Renumbered(IEnumerable<(string Old, string New)> labels)
    {
        static int? Number(string label) => int.TryParse(label, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number) ? number : null;
        var runs = new List<Run>();
        foreach (var (from, to) in labels.Where(l => l.Old != l.New))
        {
            int? old = Number(from), fresh = Number(to);
            if (old == null || fresh == null) runs.Add(new Run(from, to));
            else if (runs.Count > 0 && runs[^1] is { FirstOld: { } firstOld, FirstNew: { } firstNew } last && firstOld + last.Count == old && firstNew + last.Count == fresh)
                runs[^1] = last with { Count = last.Count + 1 };
            else runs.Add(new Run(from, to, old, fresh));
        }
        if (runs.Count == 0) return null;
        var moved = runs.Take(5).Select(run => run.Count == 1 ? $"old {run.Old} is now {run.New}"
            : $"old {run.FirstOld}–{run.FirstOld + run.Count - 1} are now {run.FirstNew}–{run.FirstNew + run.Count - 1}").ToList();
        if (runs.Count > moved.Count) moved.Add("and others, see get_outline");
        return "Later scenes were renumbered: " + string.Join(", ", moved) + ".";
    }
}
