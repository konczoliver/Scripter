using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Scripter.Core;

/// <summary>The Fountain markup the Format menu puts on a selection, and takes off it again.</summary>
public enum Markup { Bold, Italic, Underline, Note, Boneyard, Centered }

public static class MarkupExtensions
{
    public static string DisplayName(this Markup markup) => markup switch
    {
        Markup.Bold => Strings.L("Félkövér"),
        Markup.Italic => Strings.L("Dőlt"),
        Markup.Underline => Strings.L("Aláhúzott"),
        Markup.Note => Strings.L("Jegyzet"),
        Markup.Boneyard => Strings.L("Kihagyott rész"),
        _ => Strings.L("Középre zárt"),
    };
}

/// <summary>A `[[note]]` in the text: where it is and what it says, on one line.</summary>
public sealed record NoteInfo(int Location, string Text);

/// <summary>Text transformations behind the Format menu, the scene list's dragging and the production commands.
/// Like FountainEditing, they work on the plain text only.</summary>
public static class ScriptTools
{
    // MARK: Format

    /// <summary>Puts the markup on the selection, or takes it off when it is there already. An empty selection gets an
    /// empty pair with the caret in it. Over several lines, emphasis goes on each line on its own, since Fountain emphasis
    /// does not cross a line.</summary>
    public static TextEdit? Toggle(Markup markup, string source, TextRange selection) => markup switch
    {
        Markup.Note => ToggleWrap("[[", "]]", source, selection),
        Markup.Boneyard => ToggleWrap("/*", "*/", source, selection),
        Markup.Centered => ToggleCentered(source, selection),
        _ => ToggleEmphasis(markup, source, selection),
    };

    private static TextEdit? ToggleEmphasis(Markup markup, string text, TextRange selection)
    {
        if (selection.Length == 0)
        {
            string marker = markup == Markup.Bold ? "**" : markup == Markup.Italic ? "*" : "_";
            return new TextEdit(selection, marker + marker, selection.Location + marker.Length);
        }
        // Each line of the selection, without the spaces at its ends: Fountain wants the markers on the words.
        var segments = new List<TextRange>();
        int start = selection.Location;
        while (start < selection.End)
        {
            int stop = text.IndexOf('\n', start, selection.End - start);
            if (stop < 0) stop = selection.End;
            int from = start, to = stop;
            while (from < to && text[from] == ' ') from++;
            while (to > from && text[to - 1] == ' ') to--;
            if (to > from) segments.Add(Widened(new TextRange(from, to - from), text));
            start = stop + 1;
        }
        if (segments.Count == 0) return null;

        // The first line decides: when it has the markup, it comes off everywhere.
        bool turnOn = !Markers.Of(text.Substring(segments[0].Location, segments[0].Length)).Has(markup);
        var region = new TextRange(segments[0].Location, segments[^1].End - segments[0].Location);
        var result = new StringBuilder();
        int position = region.Location;
        Markers marked = default;
        foreach (var segment in segments)
        {
            result.Append(text, position, segment.Location - position);
            marked = Markers.Of(text.Substring(segment.Location, segment.Length)).With(markup, turnOn);
            result.Append(marked.Text);
            position = segment.End;
        }
        return segments.Count == 1
            ? new TextEdit(region, result.ToString(), region.Location + marked.PrefixLength, marked.Core.Length)
            : new TextEdit(region, result.ToString(), region.Location, result.Length);
    }

    /// <summary>A selection inside its markers reaches out to take them in: selecting "word" in "**word**" counts as the whole.</summary>
    private static TextRange Widened(TextRange range, string text)
    {
        int start = range.Location, end = range.End;
        while (start > 0 && end < text.Length && text[start - 1] == text[end] && (text[end] == '*' || text[end] == '_'))
        {
            start--;
            end++;
        }
        return new TextRange(start, end - start);
    }

    /// <summary>Text with its emphasis markers taken apart: underscores outermost, then up to three asterisks.</summary>
    private readonly record struct Markers(bool Underline, int Stars, string Core)
    {
        public static Markers Of(string text)
        {
            bool underline = text.Length >= 3 && text[0] == '_' && text[^1] == '_';
            string rest = underline ? text[1..^1] : text;
            int leading = rest.Length - rest.TrimStart('*').Length, trailing = rest.Length - rest.TrimEnd('*').Length;
            int stars = Math.Min(Math.Min(leading, trailing), Math.Min(3, Math.Max(0, (rest.Length - 1) / 2)));
            return new Markers(underline, stars, rest[stars..(rest.Length - stars)]);
        }

        public bool Has(Markup markup) => markup switch
        {
            Markup.Bold => Stars >= 2,
            Markup.Italic => Stars is 1 or 3,
            _ => Underline,
        };

        public Markers With(Markup markup, bool on)
        {
            if (Has(markup) == on) return this;
            return markup switch
            {
                Markup.Bold => this with { Stars = Stars + (on ? 2 : -2) },
                Markup.Italic => this with { Stars = Stars + (on ? 1 : -1) },
                _ => this with { Underline = on },
            };
        }

        public int PrefixLength => (Underline ? 1 : 0) + Stars;

        public string Text
        {
            get
            {
                string mark = Underline ? "_" : "", star = new('*', Stars);
                return mark + star + Core + star + mark;
            }
        }
    }

    private static TextEdit ToggleWrap(string open, string close, string text, TextRange selection)
    {
        if (selection.Length == 0) return new TextEdit(selection, open + close, selection.Location + open.Length);
        string selected = text.Substring(selection.Location, selection.Length);
        // Already inside the pair, or the pair is part of the selection: off it comes.
        if (selection.Location >= open.Length && selection.End + close.Length <= text.Length
            && string.CompareOrdinal(text, selection.Location - open.Length, open, 0, open.Length) == 0
            && string.CompareOrdinal(text, selection.End, close, 0, close.Length) == 0)
        {
            var whole = new TextRange(selection.Location - open.Length, selection.Length + open.Length + close.Length);
            return new TextEdit(whole, selected, whole.Location, selection.Length);
        }
        if (selected.Length >= open.Length + close.Length && selected.StartsOrd(open) && selected.EndsOrd(close))
        {
            string inner = selected[open.Length..^close.Length];
            return new TextEdit(selection, inner, selection.Location, inner.Length);
        }
        return new TextEdit(selection, open + selected + close, selection.Location + open.Length, selection.Length);
    }

    /// <summary>Centering is a whole-line affair: `> text &lt;` on every line the selection touches.</summary>
    private static TextEdit? ToggleCentered(string text, TextRange selection)
    {
        int start = selection.Location == 0 ? 0 : text.LastIndexOf('\n', selection.Location - 1) + 1;
        // A selection that ends at the start of a line does not touch that line.
        int last = selection.Length > 0 ? selection.End - 1 : selection.End;
        int end = last < text.Length ? text.IndexOf('\n', last) : -1;
        if (end < 0) end = text.Length;

        string[] rows = text[start..end].Split('\n');
        static bool IsCentered(string row)
        {
            string trimmed = row.TrimSpaces();
            return trimmed.Length >= 2 && trimmed.StartsOrd(">") && trimmed.EndsOrd("<");
        }
        string? first = rows.FirstOrDefault(r => r.TrimSpaces().Length != 0);
        if (first == null) return null;
        bool turnOn = !IsCentered(first);
        string replacement = string.Join("\n", rows.Select(row =>
        {
            string trimmed = row.TrimSpaces();
            if (trimmed.Length == 0) return row;
            if (turnOn) return IsCentered(row) ? row : "> " + trimmed + " <";
            return IsCentered(row) ? trimmed[1..^1].TrimSpaces() : row;
        }));
        return new TextEdit(new TextRange(start, end - start), replacement, start, replacement.Length);
    }

    // MARK: Dual dialogue

    /// <summary>The `^` after a character's name, which sets the speech beside the one before it in print. IsOn: the speech the
    /// caret is in has it. IsAvailable: the command can do something here, take it off or put it on a speech that follows another.</summary>
    public readonly record struct DualDialogueState(bool IsOn, bool IsAvailable);

    private static readonly Regex DualMarkRegex = new(@"\s*\^(?=\s*((\[\[.*?\]\]|/\*.*?\*/)\s*)*$)", RegexOptions.CultureInvariant);
    /// <summary>What may stand after a name: spaces and notes.</summary>
    private static readonly Regex LineEndRegex = new(@"\s*((\[\[.*?\]\]|/\*.*?\*/)\s*)*$", RegexOptions.CultureInvariant);

    /// <summary>The character line of the speech the caret is in: on the name, or in a line of its dialogue.</summary>
    private static int? CueIndex(Screenplay play, int caret)
    {
        if (play.Lines.Count == 0) return null;
        int index = play.LineIndex(caret);
        while (index >= 0 && play.Lines[index].Kind is ElementKind.Dialogue or ElementKind.Parenthetical or ElementKind.Comment) index--;
        return index >= 0 && play.Lines[index].Kind == ElementKind.Character ? index : null;
    }

    private static bool IsDual(Line line) => line.Body.TrimSpaces().EndsWith('^');

    /// <summary>A speech can go beside the one right before it, with nothing but empty lines and notes between them, when that
    /// one is not the second of a pair already.</summary>
    private static bool CanPair(int cue, Screenplay play)
    {
        int index = cue - 1;
        while (index >= 0 && play.Lines[index].Kind is ElementKind.Blank or ElementKind.Comment) index--;
        if (index < 0 || play.Lines[index].Kind is not (ElementKind.Dialogue or ElementKind.Parenthetical or ElementKind.Character)) return false;
        while (index >= 0 && play.Lines[index].Kind != ElementKind.Character) index--;
        return index >= 0 && !IsDual(play.Lines[index]);
    }

    public static DualDialogueState DualDialogue(Screenplay play, int caret)
    {
        if (CueIndex(play, caret) is not { } cue) return new(false, false);
        bool on = IsDual(play.Lines[cue]);
        return new(on, on || CanPair(cue, play));
    }

    public static DualDialogueState DualDialogue(string source, int caret) => DualDialogue(FountainParser.Parse(source, caret), caret);

    /// <summary>Puts the `^` after the name of the speech the caret is in, or takes it off. Null where it cannot go.</summary>
    public static TextEdit? ToggleDualDialogue(string source, int caret)
    {
        var play = FountainParser.Parse(source, caret);
        if (CueIndex(play, caret) is not { } cue) return null;
        var line = play.Lines[cue];
        TextRange range;
        string replacement;
        if (IsDual(line))
        {
            var mark = DualMarkRegex.Match(line.Text);
            if (!mark.Success) return null;
            (range, replacement) = (new TextRange(line.Range.Location + mark.Index, mark.Length), "");
        }
        else
        {
            if (!CanPair(cue, play)) return null;
            var end = LineEndRegex.Match(line.Text);
            (range, replacement) = (new TextRange(line.Range.Location + end.Index, 0), " ^");
        }
        int shift = replacement.Length - range.Length;
        int newCaret = caret >= range.End ? caret + shift : Math.Min(caret, range.Location);
        return new TextEdit(range, replacement, newCaret);
    }

    // MARK: Replace

    /// <summary>What goes in the place of a match. Names and headings written in capitals stay so, whatever was typed: ANNA
    /// replaced by "Réka" would no longer be a character, and what is under it no longer dialogue.</summary>
    public static string ReplacementFor(Screenplay play, TextRange match, string replacement)
    {
        var line = play.Lines[play.LineIndex(match.Location)];
        if (line.Kind is not (ElementKind.Character or ElementKind.SceneHeading)) return replacement;
        string found = line.Text.Substring(match.Location - line.Range.Location, match.Length);
        return found == found.Upper() ? replacement.Upper() : replacement;
    }

    // MARK: Notes

    private static readonly Regex NoteRegex = new(@"\[\[((?:(?!\n[ \t]*\n)[\s\S])*?)\]\]", RegexOptions.CultureInvariant);

    /// <summary>Every note of the text, in order, for the list of notes under the scenes.</summary>
    public static List<NoteInfo> Notes(string source)
    {
        if (!source.Contains("[[", StringComparison.Ordinal)) return [];
        return NoteRegex.Matches(source).Select(m => new NoteInfo(m.Index,
            string.Join(" ", m.Groups[1].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))).ToList();
    }

    // MARK: Scenes

    /// <summary>The scene at `from` moved so that it ends up at `to`, its place in the new order. A scene runs from its
    /// heading to the next one; what stands before the first heading stays first.</summary>
    public static string? MoveScene(string source, int from, int to)
    {
        string[] lines = source.Split('\n');
        var parsed = FountainParser.Parse(source).Lines;
        var headings = Enumerable.Range(0, parsed.Count).Where(i => parsed[i].Kind == ElementKind.SceneHeading).ToList();
        if (from < 0 || from >= headings.Count) return null;

        string Block(int start, int end)
        {
            while (end > start && lines[end - 1].TrimSpaces().Length == 0) end--;
            return string.Join("\n", lines[start..end]);
        }
        string prefix = Block(0, headings[0]);
        var scenes = headings.Select((line, i) => Block(line, i + 1 < headings.Count ? headings[i + 1] : lines.Length)).ToList();
        string moving = scenes[from];
        scenes.RemoveAt(from);
        scenes.Insert(Math.Clamp(to, 0, scenes.Count), moving);
        if (prefix.Length != 0) scenes.Insert(0, prefix);
        string text = string.Join("\n\n", scenes);
        return source.EndsOrd("\n") ? text + "\n" : text;
    }

    // MARK: Production

    /// <summary>At the end of a heading, or with only notes after it.</summary>
    private static readonly Regex LockedNumberRegex = new(@"\s*#[\w.\-]+#(?=\s*((\[\[.*?\]\]|/\*.*?\*/)\s*)*$)", RegexOptions.CultureInvariant);

    /// <summary>Fixes the scene numbers in the text, as `#12#` after each heading, so they stay put when scenes come and
    /// go. Headings that have a number keep it; a new scene after a numbered one gets its letter: 12A, 12B.</summary>
    public static string LockSceneNumbers(string source)
    {
        string[] lines = source.Split('\n');
        var parsed = FountainParser.Parse(source).Lines;
        var headings = Enumerable.Range(0, parsed.Count).Where(i => parsed[i].Kind == ElementKind.SceneHeading).ToList();
        bool anyLocked = headings.Any(i => parsed[i].SceneNumber != null);
        var used = headings.Select(i => parsed[i].SceneNumber).OfType<string>().ToHashSet();
        string? before = null;
        int letter = 0;
        for (int count = 0; count < headings.Count; count++)
        {
            int index = headings[count];
            if (parsed[index].SceneNumber is { } locked)
            {
                before = locked;
                letter = 0;
                continue;
            }
            string number = (count + 1).ToString(CultureInfo.InvariantCulture);
            // Between 12 and 12A comes 12B: a number never goes to two scenes.
            if (anyLocked)
            {
                do number = (before ?? "0") + LetterSuffix(++letter);
                while (!used.Add(number));
            }
            lines[index] = lines[index].TrimEnd() + " #" + number + "#";
        }
        return string.Join("\n", lines);
    }

    /// <summary>A, B … Z, then AA, AB …</summary>
    private static string LetterSuffix(int index)
    {
        string result = "";
        for (index--; index >= 0; index = index / 26 - 1) result = (char)('A' + index % 26) + result;
        return result;
    }

    /// <summary>Takes the fixed scene numbers off every heading.</summary>
    public static string UnlockSceneNumbers(string source)
    {
        string[] lines = source.Split('\n');
        var parsed = FountainParser.Parse(source).Lines;
        for (int i = 0; i < parsed.Count; i++)
        {
            if (parsed[i].Kind == ElementKind.SceneHeading && parsed[i].SceneNumber != null)
                lines[i] = LockedNumberRegex.Replace(lines[i], "");
        }
        return string.Join("\n", lines);
    }

    /// <summary>The lines of `current` that are new or changed since `before`, by index: the revision marks of the PDF.</summary>
    public static HashSet<int> RevisedLines(string before, string current)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int Id(string line)
        {
            if (!ids.TryGetValue(line, out int id)) ids[line] = id = ids.Count;
            return id;
        }
        string[] lines = current.Split('\n');
        int[] old = before.Split('\n').Select(Id).ToArray(), now = lines.Select(Id).ToArray();
        var kept = new bool[now.Length];
        Match(old, 0, old.Length, now, 0, now.Length, kept);
        return Enumerable.Range(0, now.Length).Where(i => !kept[i] && lines[i].TrimSpaces().Length != 0).ToHashSet();
    }

    /// <summary>Marks the lines of `b` in a longest common subsequence with `a`, in linear space (Hirschberg).</summary>
    private static void Match(int[] a, int aStart, int aEnd, int[] b, int bStart, int bEnd, bool[] kept)
    {
        while (aStart < aEnd && bStart < bEnd && a[aStart] == b[bStart])
        {
            kept[bStart++] = true;
            aStart++;
        }
        while (aStart < aEnd && bStart < bEnd && a[aEnd - 1] == b[bEnd - 1])
        {
            kept[--bEnd] = true;
            aEnd--;
        }
        if (aStart == aEnd || bStart == bEnd) return;
        if (aEnd - aStart == 1)
        {
            int at = Array.IndexOf(b, a[aStart], bStart, bEnd - bStart);
            if (at >= 0) kept[at] = true;
            return;
        }

        int middle = (aStart + aEnd) / 2, width = bEnd - bStart;
        var head = new int[width + 1];
        for (int i = aStart; i < middle; i++)
        {
            int diagonal = 0;
            for (int j = 1; j <= width; j++)
            {
                int above = head[j];
                head[j] = a[i] == b[bStart + j - 1] ? diagonal + 1 : Math.Max(above, head[j - 1]);
                diagonal = above;
            }
        }
        var tail = new int[width + 1];
        for (int i = aEnd - 1; i >= middle; i--)
        {
            int diagonal = 0;
            for (int j = width - 1; j >= 0; j--)
            {
                int below = tail[j];
                tail[j] = a[i] == b[bStart + j] ? diagonal + 1 : Math.Max(below, tail[j + 1]);
                diagonal = below;
            }
        }
        int split = 0;
        for (int j = 1; j <= width; j++)
            if (head[j] + tail[j] > head[split] + tail[split]) split = j;
        Match(a, aStart, middle, b, bStart, bStart + split, kept);
        Match(a, middle, aEnd, b, bStart + split, bEnd, kept);
    }
}
