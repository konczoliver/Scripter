using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Scripter.Core;

public enum ElementKind
{
    Blank, Action, SceneHeading, Character, Parenthetical, Dialogue, Transition,
    Centered, Lyrics, Section, Synopsis, PageBreak, TitlePage, Comment,
}

public static class ElementKindExtensions
{
    public static string DisplayName(this ElementKind kind) => kind switch
    {
        ElementKind.Blank or ElementKind.Action => Strings.L("Cselekmény"),
        ElementKind.SceneHeading => Strings.L("Jelenetcím"),
        ElementKind.Character => Strings.L("Szereplő"),
        ElementKind.Parenthetical => Strings.L("Instrukció"),
        ElementKind.Dialogue => Strings.L("Párbeszéd"),
        ElementKind.Transition => Strings.L("Átmenet"),
        ElementKind.Centered => Strings.L("Középre zárt"),
        ElementKind.Lyrics => Strings.L("Dalszöveg"),
        ElementKind.Section => Strings.L("Szakasz"),
        ElementKind.Synopsis => Strings.L("Összefoglaló"),
        ElementKind.PageBreak => Strings.L("Oldaltörés"),
        ElementKind.TitlePage => Strings.L("Címlap"),
        ElementKind.Comment => Strings.L("Megjegyzés"),
        _ => "",
    };
}

/// <summary>A UTF-16 range, the unit both NSString on macOS and .NET strings count in.</summary>
public readonly record struct TextRange(int Location, int Length)
{
    public int End => Location + Length;
}

public sealed class Line
{
    /// <summary>UTF-16 range in the source, without the line terminator.</summary>
    public TextRange Range;
    public string Text = "";
    public ElementKind Kind = ElementKind.Action;
    /// <summary>Length of the forcing prefix (`@`, `.`, `>`, `!` ...), including leading whitespace.</summary>
    public int MarkerLength;
    /// <summary>The printable content: no marker, notes, boneyard or scene number.</summary>
    public string Body = "";
    public string? SceneNumber;
    /// <summary>Note and boneyard ranges, relative to the start of the line.</summary>
    public List<TextRange> Hidden = [];

    public bool SameContent(Line other) =>
        Kind == other.Kind && MarkerLength == other.MarkerLength && Text == other.Text;
}

/// <summary>The bits of Swift's String behaviour the parser depends on.</summary>
public static class TextUtil
{
    /// <summary>Foundation's `.whitespaces`: space separators and the tab, but not line ends.</summary>
    public static bool IsInlineSpace(char c) =>
        c == '\t' || char.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;

    public static string TrimSpaces(this string text)
    {
        int start = 0, end = text.Length;
        while (start < end && IsInlineSpace(text[start])) start++;
        while (end > start && IsInlineSpace(text[end - 1])) end--;
        return start == 0 && end == text.Length ? text : text[start..end];
    }

    public static string[] Graphemes(this string text)
    {
        if (text.Length == 0) return [];
        var result = new List<string>(text.Length);
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext()) result.Add(e.GetTextElement());
        return [.. result];
    }

    /// <summary>Like Swift's uppercased(): locale-independent, and ß becomes SS.</summary>
    public static string Upper(this string text) =>
        (text.Contains('ß') ? text.Replace("ß", "SS", StringComparison.Ordinal) : text).ToUpperInvariant();

    public static string Lower(this string text) => text.ToLowerInvariant();

    public static bool StartsOrd(this string text, string prefix) => text.StartsWith(prefix, StringComparison.Ordinal);
    public static bool EndsOrd(this string text, string suffix) => text.EndsWith(suffix, StringComparison.Ordinal);

    public static int WordCount(string text)
    {
        int count = 0;
        bool inWord = false;
        foreach (char c in text)
        {
            bool space = char.IsWhiteSpace(c);
            if (!space && !inWord) count++;
            inWord = !space;
        }
        return count;
    }
}

public sealed class Screenplay
{
    public List<Line> Lines { get; }

    public Screenplay(List<Line> lines) => Lines = lines;

    public static readonly Screenplay Empty = new([]);

    public int LineIndex(int location)
    {
        int low = 0, high = Lines.Count - 1;
        while (low < high)
        {
            int mid = (low + high + 1) / 2;
            if (Lines[mid].Range.Location <= location) low = mid; else high = mid - 1;
        }
        return low;
    }

    /// <summary>An all-caps line after a blank one: a character cue as soon as a line follows it.</summary>
    public bool LooksLikeCharacter(int index)
    {
        var line = Lines[index];
        if (line.Kind != ElementKind.Action && line.Kind != ElementKind.Character) return false;
        // A `!` says it is action, whatever it looks like.
        if (line.Kind == ElementKind.Action && line.MarkerLength > 0) return false;
        bool previousIsBlank = index == 0 || Lines[index - 1].Kind == ElementKind.Blank || Lines[index - 1].Kind == ElementKind.Comment;
        return previousIsBlank && FountainParser.IsUppercaseCue(line.Body);
    }

    // MARK: Outline

    public List<SceneInfo> Scenes
    {
        get
        {
            var result = new List<SceneInfo>();
            for (int i = 0; i < Lines.Count; i++)
            {
                var line = Lines[i];
                if (line.Kind != ElementKind.SceneHeading) continue;
                string? synopsis = null;
                int j = i + 1;
                while (j < Lines.Count && Lines[j].Kind == ElementKind.Blank) j++;
                if (j < Lines.Count && Lines[j].Kind == ElementKind.Synopsis) synopsis = Lines[j].Body;
                result.Add(new SceneInfo(i, line.Range.Location, result.Count + 1,
                    line.SceneNumber ?? (result.Count + 1).ToString(CultureInfo.InvariantCulture), line.Body.Upper(), synopsis));
            }
            return result;
        }
    }

    public List<CharacterInfo> Characters
    {
        get
        {
            var speeches = new Dictionary<string, int>();
            var words = new Dictionary<string, int>();
            var scenes = new Dictionary<string, HashSet<int>>();
            int scene = 0;
            string? current = null;
            foreach (var line in Lines)
            {
                switch (line.Kind)
                {
                    case ElementKind.Character:
                        string name = CharacterName(line.Body);
                        current = name.Length == 0 ? null : name;
                        if (current == null) break;
                        speeches[current] = speeches.GetValueOrDefault(current) + 1;
                        if (!scenes.TryGetValue(current, out var spokenIn)) scenes[current] = spokenIn = [];
                        spokenIn.Add(scene);
                        break;
                    case ElementKind.Dialogue:
                        if (current != null) words[current] = words.GetValueOrDefault(current) + TextUtil.WordCount(Emphasis.Styled(line.Body).String);
                        break;
                    case ElementKind.Parenthetical:
                    case ElementKind.Comment:
                        break;
                    case ElementKind.SceneHeading:
                        scene++;
                        current = null;
                        break;
                    default:
                        current = null;
                        break;
                }
            }
            var result = speeches.Select(p => new CharacterInfo(p.Key, p.Value, words.GetValueOrDefault(p.Key), scenes[p.Key].Count)).ToList();
            result.Sort((a, b) => a.Speeches != b.Speeches ? b.Speeches.CompareTo(a.Speeches) : string.CompareOrdinal(a.Name, b.Name));
            return result;
        }
    }

    public int WordCount => PrintedLines().Sum(TextUtil.WordCount);

    /// <summary>Without any white space.</summary>
    public int CharacterCount => PrintedLines().Sum(t => t.Graphemes().Count(g => !string.IsNullOrWhiteSpace(g)));

    /// <summary>The text that ends up on the page, without markup, notes or structure lines.</summary>
    private IEnumerable<string> PrintedLines()
    {
        foreach (var line in Lines)
        {
            switch (line.Kind)
            {
                case ElementKind.Action:
                case ElementKind.SceneHeading:
                case ElementKind.Character:
                case ElementKind.Dialogue:
                case ElementKind.Parenthetical:
                case ElementKind.Transition:
                case ElementKind.Centered:
                case ElementKind.Lyrics:
                    yield return Emphasis.Styled(line.Body).String;
                    break;
            }
        }
    }

    /// <summary>`ANNA (O.S.) ^` -> `ANNA`</summary>
    public static string CharacterName(string cue)
    {
        string name = cue;
        if (name.EndsOrd("^")) name = name[..^1];
        int paren = name.IndexOf('(');
        if (paren >= 0) name = name[..paren];
        return name.TrimSpaces().Upper();
    }

    // MARK: Character occurrences

    /// <summary>Every place a character is named: cues, and mentions with Hungarian suffixes
    /// ("Annát", "Bencének"), but not the longer name of another character ("ANNAMÁRIA").</summary>
    public List<CharacterOccurrence> Occurrences(string name)
    {
        var result = new List<CharacterOccurrence>();
        var regex = OccurrenceRegex(name);
        if (regex == null) return result;
        var longerNames = Characters.Select(c => c.Name).Where(n => n != name && n.StartsOrd(name)).ToList();
        int sceneNumber = 0;
        string? sceneLabel = null;
        for (int index = 0; index < Lines.Count; index++)
        {
            var line = Lines[index];
            if (line.Kind == ElementKind.SceneHeading)
            {
                sceneNumber++;
                sceneLabel = line.SceneNumber ?? sceneNumber.ToString(CultureInfo.InvariantCulture);
            }
            if (line.Kind is ElementKind.TitlePage or ElementKind.PageBreak or ElementKind.Blank || line.Text.Length == 0) continue;
            string text = line.Text;
            foreach (Match match in regex.Matches(text))
            {
                string rest = text[match.Index..].Upper();
                if (longerNames.Any(rest.StartsOrd)) continue;
                string before = text[..match.Index];
                if (line.MarkerLength <= before.Length) before = before[line.MarkerLength..];
                string after;
                if (line.Kind == ElementKind.Character)
                {
                    string? spoken = SpokenLine(index);
                    after = spoken != null ? ": " + spoken : "";
                    before = "";
                }
                else
                {
                    after = text[(match.Index + match.Length)..];
                }
                result.Add(new CharacterOccurrence(new TextRange(line.Range.Location + match.Index, match.Length),
                    sceneLabel, ContextBefore(before), match.Value, ContextAfter(after)));
            }
        }
        return result;
    }

    /// <summary>Every case-insensitive match of a search text. Accents count: "kar" does not find "kár".</summary>
    public List<CharacterOccurrence> OccurrencesMatching(string query)
    {
        var result = new List<CharacterOccurrence>();
        if (query.Length == 0) return result;
        int sceneNumber = 0;
        string? sceneLabel = null;
        foreach (var line in Lines)
        {
            if (line.Kind == ElementKind.SceneHeading)
            {
                sceneNumber++;
                sceneLabel = line.SceneNumber ?? sceneNumber.ToString(CultureInfo.InvariantCulture);
            }
            string text = line.Text;
            int from = 0;
            while (from < text.Length)
            {
                int found = text.IndexOf(query, from, StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;
                int end = found + query.Length;
                result.Add(new CharacterOccurrence(new TextRange(line.Range.Location + found, query.Length), sceneLabel,
                    ContextBefore(text[..found]), text[found..end], ContextAfter(text[end..])));
                from = end;
            }
        }
        return result;
    }

    private string? SpokenLine(int index)
    {
        int i = index + 1;
        while (i < Lines.Count && (Lines[i].Kind == ElementKind.Parenthetical || Lines[i].Kind == ElementKind.Comment)) i++;
        return i < Lines.Count && Lines[i].Kind == ElementKind.Dialogue ? Lines[i].Body : null;
    }

    private static Regex? OccurrenceRegex(string name)
    {
        var letters = name.Lower().Graphemes();
        if (letters.Length == 0) return null;
        // A name-final a/e lengthens before a suffix: Anna -> Annát, Bence -> Bencének.
        static string Escaped(string ch) => ch == " " ? "[ \\t]+" : Regex.Escape(ch);
        string last = letters[^1];
        string ending = last == "a" ? "[aá]" : last == "e" ? "[eé]" : Escaped(last);
        string pattern = "(?<![\\p{L}\\p{N}])" + string.Concat(letters[..^1].Select(Escaped)) + ending + "\\p{L}{0,6}(?![\\p{L}\\p{N}])";
        return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static string PlainContext(string text) =>
        text.Contains('*') || text.Contains('_') ? text.Replace("*", "").Replace("_", "") : text;

    private static string ContextBefore(string text, int limit = 28)
    {
        string plain = PlainContext(text);
        var g = plain.Graphemes();
        if (g.Length <= limit) return plain;
        var tail = g[^limit..];
        int space = Array.IndexOf(tail, " ");
        return "…" + (space >= 0 ? string.Concat(tail[(space + 1)..]) : string.Concat(tail));
    }

    private static string ContextAfter(string text, int limit = 48)
    {
        string plain = PlainContext(text);
        var g = plain.Graphemes();
        if (g.Length <= limit) return plain;
        var head = g[..limit];
        int space = Array.LastIndexOf(head, " ");
        return (space >= 0 ? string.Concat(head[..space]) : string.Concat(head)) + "…";
    }
}

public sealed record SceneInfo(int LineIndex, int Location, int Number, string Label, string Heading, string? Synopsis)
{
    public int Id => LineIndex;
}

/// <summary>`Scenes`: in how many scenes the character speaks.</summary>
public sealed record CharacterInfo(string Name, int Speeches, int Words, int Scenes = 0);

public sealed record CharacterOccurrence(TextRange Range, string? SceneLabel, string Before, string Match, string After)
{
    public int Id => Range.Location;
}

public static partial class FountainParser
{
    private static readonly Regex HiddenRegex = new(@"/\*[\s\S]*?\*/|\[\[(?:(?!\n[ \t]*\n)[\s\S])*?\]\]", RegexOptions.CultureInvariant);
    private static readonly Regex SceneNumberRegex = new(@"\s*#([\w.\-]+)#\s*$", RegexOptions.CultureInvariant);

    private static readonly HashSet<string> TitleKeys =
    [
        "title", "credit", "author", "authors", "source", "draft date", "date", "contact", "copyright", "notes", "revision",
    ];
    private static readonly string[] ScenePrefixes =
    [
        "BELSŐ/KÜLSŐ", "KÜLSŐ/BELSŐ", "BEL/KÜL", "KÜL/BEL", "INT/EXT", "EXT/INT", "INT./EXT", "BELSŐ", "KÜLSŐ",
        "BEL", "KÜL", "INT", "EXT", "EST", "I/E",
    ];
    private static readonly string[] HungarianTransitions = ["ÁTTŰNÉS", "VÁGÁS", "ELSÖTÉTEDÉS", "KIÚSZÁS", "BEÚSZÁS"];

    /// <summary>`caretLocation` lets an empty line under a character cue count as dialogue while it is being typed.</summary>
    public static Screenplay Parse(string source, int? caretLocation = null)
    {
        string[] pieces = source.Split('\n');
        var ranges = new TextRange[pieces.Length];
        int offset = 0;
        int caretLine = -1;
        for (int p = 0; p < pieces.Length; p++)
        {
            int length = pieces[p].Length;
            ranges[p] = new TextRange(offset, length);
            if (caretLocation is int caret && caret >= offset && caret <= offset + length) caretLine = p;
            offset += length + 1;
        }

        var hidden = new List<TextRange>?[pieces.Length];
        if (source.Contains("/*", StringComparison.Ordinal) || source.Contains("[[", StringComparison.Ordinal))
        {
            int lineCursor = 0;
            foreach (Match match in HiddenRegex.Matches(source))
            {
                int rLoc = match.Index, rEnd = match.Index + match.Length;
                while (lineCursor < ranges.Length && ranges[lineCursor].End < rLoc) lineCursor++;
                int k = lineCursor;
                while (k < ranges.Length && ranges[k].Location <= rEnd)
                {
                    var lineRange = ranges[k];
                    int start = Math.Max(rLoc, lineRange.Location);
                    int end = Math.Min(rEnd, lineRange.End);
                    if (end >= start && (end > start || lineRange.Length == 0))
                        (hidden[k] ??= []).Add(new TextRange(start - lineRange.Location, end - start));
                    k++;
                }
            }
        }

        var visible = new string[pieces.Length];
        for (int v = 0; v < pieces.Length; v++)
        {
            if (hidden[v] is not { Count: > 0 } ranges2) { visible[v] = pieces[v]; continue; }
            var mutable = new StringBuilder(pieces[v]);
            for (int r = ranges2.Count - 1; r >= 0; r--) mutable.Remove(ranges2[r].Location, ranges2[r].Length);
            visible[v] = mutable.ToString();
        }

        int titleCount = TitlePageLineCount(visible);
        var lines = new List<Line>(pieces.Length);
        bool previousBlank = true;
        bool inDialogue = false;

        bool NextIsContent(int index)
        {
            for (int n = index + 1; n < pieces.Length; n++)
            {
                if (visible[n].TrimSpaces().Length != 0) return true;
                if (hidden[n] is not { Count: > 0 }) return n == caretLine || visible[n].Length >= 2;
            }
            return false;
        }
        bool NextIsBlank(int index) => index + 1 >= pieces.Length || visible[index + 1].TrimSpaces().Length == 0;

        for (int i = 0; i < pieces.Length; i++)
        {
            var line = new Line { Range = ranges[i], Text = pieces[i], Hidden = hidden[i] ?? [] };
            string vis = visible[i];
            string trimmed = vis.TrimSpaces();
            int leading = 0;
            while (leading < vis.Length && (vis[leading] == ' ' || vis[leading] == '\t')) leading++;

            if (i < titleCount)
            {
                line.Kind = ElementKind.TitlePage;
                line.Body = trimmed;
                lines.Add(line);
                previousBlank = false;
                continue;
            }
            if (trimmed.Length == 0)
            {
                if (line.Hidden.Count > 0)
                {
                    line.Kind = ElementKind.Comment;
                }
                else if (inDialogue && (i == caretLine || vis.Length >= 2))
                {
                    line.Kind = ElementKind.Dialogue;
                    // The caret makes only its own line dialogue: what stands below an empty line is not.
                    if (vis.Length < 2)
                    {
                        inDialogue = false;
                        previousBlank = true;
                    }
                }
                else
                {
                    line.Kind = ElementKind.Blank;
                    inDialogue = false;
                    previousBlank = true;
                }
                lines.Add(line);
                continue;
            }

            if (inDialogue)
            {
                line.Kind = trimmed.StartsOrd("(") ? ElementKind.Parenthetical : ElementKind.Dialogue;
                line.Body = trimmed;
            }
            else if (trimmed.Length >= 3 && trimmed.All(c => c == '='))
            {
                line.Kind = ElementKind.PageBreak;
            }
            else
            {
                Classify(line, trimmed, leading, previousBlank, NextIsContent(i), NextIsBlank(i));
                if (line.Kind == ElementKind.Character) inDialogue = true;
            }
            previousBlank = false;
            lines.Add(line);
        }
        return new Screenplay(lines);
    }

    private static void Classify(Line line, string trimmed, int leading, bool previousBlank, bool nextIsContent, bool nextIsBlank)
    {
        void Forced(ElementKind kind, int markerCount = 1)
        {
            line.Kind = kind;
            line.MarkerLength = leading + markerCount;
            line.Body = trimmed[markerCount..].TrimSpaces();
        }
        switch (trimmed[0])
        {
            case '!': Forced(ElementKind.Action); return;
            case '#':
                int hashes = 0;
                while (hashes < trimmed.Length && trimmed[hashes] == '#') hashes++;
                Forced(ElementKind.Section, hashes);
                return;
            case '=': Forced(ElementKind.Synopsis); return;
            case '~': Forced(ElementKind.Lyrics); return;
            case '>':
                if (trimmed.EndsOrd("<") && trimmed.Length >= 2)
                {
                    Forced(ElementKind.Centered);
                    line.Body = line.Body[..^1].TrimSpaces();
                }
                else
                {
                    Forced(ElementKind.Transition);
                }
                return;
            case '@' when previousBlank: Forced(ElementKind.Character); return;
            case '.' when previousBlank && !trimmed.StartsOrd(".."):
                Forced(ElementKind.SceneHeading);
                ExtractSceneNumber(line);
                return;
        }

        if (previousBlank && IsScenePrefix(trimmed))
        {
            line.Kind = ElementKind.SceneHeading;
            line.Body = trimmed;
            ExtractSceneNumber(line);
            return;
        }
        if (previousBlank && nextIsBlank && IsTransition(trimmed))
        {
            line.Kind = ElementKind.Transition;
            line.Body = trimmed;
            return;
        }
        if (previousBlank && nextIsContent && IsUppercaseCue(trimmed))
        {
            line.Kind = ElementKind.Character;
            line.Body = trimmed;
            return;
        }
        line.Kind = ElementKind.Action;
        line.Body = line.Hidden.Count > 0 ? trimmed : line.Text;
    }

    private static void ExtractSceneNumber(Line line)
    {
        var match = SceneNumberRegex.Match(line.Body);
        if (!match.Success) return;
        line.SceneNumber = match.Groups[1].Value;
        line.Body = line.Body[..match.Index];
    }

    /// <summary>Unlike the Fountain spec, a lowercase prefix needs a dot. "Int a kezével." is a Hungarian sentence
    /// ("waves his hand"), and "Belső ajtó" must not become a heading either.</summary>
    public static bool IsScenePrefix(string text)
    {
        string upper = text.Upper();
        foreach (string prefix in ScenePrefixes)
        {
            if (!upper.StartsOrd(prefix) || upper.Length == prefix.Length) continue;
            char next = upper[prefix.Length];
            if (next == '.') return true;
            if ((next == ' ' || next == '-' || next == '–') && text.StartsOrd(prefix)) return true;
        }
        return false;
    }

    private static bool IsTransition(string text)
    {
        if (!IsUppercaseCue(text)) return false;
        if (text.EndsOrd("TO:")) return true;
        return text.EndsOrd(":") && HungarianTransitions.Any(text.StartsOrd);
    }

    /// <summary>True when the text has letters and none of them is lowercase. A parenthetical extension
    /// such as `(o.s.)` is ignored.</summary>
    public static bool IsUppercaseCue(string text)
    {
        int depth = 0;
        bool hasLetter = false;
        foreach (Rune ch in text.EnumerateRunes())
        {
            if (ch.Value == '(') { depth++; continue; }
            if (ch.Value == ')') { depth = Math.Max(0, depth - 1); continue; }
            if (depth > 0) continue;
            if (Rune.IsLower(ch)) return false;
            if (Rune.IsLetter(ch)) hasLetter = true;
        }
        return hasLetter;
    }

    private static int TitlePageLineCount(string[] lines)
    {
        if (lines.Length == 0 || TitleKey(lines[0]) == null) return 0;
        int count = 0;
        foreach (string line in lines)
        {
            if (line.TrimSpaces().Length == 0) break;
            count++;
        }
        return count;
    }

    internal static string? TitleKey(string line)
    {
        int colon = line.IndexOf(':');
        if (colon < 0 || line.StartsOrd(" ") || line.StartsOrd("\t")) return null;
        string key = line[..colon].Lower();
        return TitleKeys.Contains(key) ? key : null;
    }
}

// MARK: - Inline emphasis

[Flags]
public enum InlineStyle { None = 0, Bold = 1, Italic = 2, Underline = 4 }

public sealed class StyledText : IEquatable<StyledText>
{
    /// <summary>One entry per user-perceived character, which is one column on the page.</summary>
    public List<string> Characters { get; }
    public List<InlineStyle> Styles { get; }

    public StyledText() { Characters = []; Styles = []; }

    public StyledText(string text, InlineStyle style = InlineStyle.None)
    {
        Characters = [.. text.Graphemes()];
        Styles = Enumerable.Repeat(style, Characters.Count).ToList();
    }

    private StyledText(List<string> characters, List<InlineStyle> styles) { Characters = characters; Styles = styles; }

    public string String => string.Concat(Characters);
    public int Count => Characters.Count;

    public StyledText Slice(int start, int end) =>
        new(Characters.GetRange(start, end - start), Styles.GetRange(start, end - start));

    public StyledText Adding(InlineStyle style) => new(Characters, Styles.Select(s => s | style).ToList());

    public bool Equals(StyledText? other) =>
        other != null && Characters.SequenceEqual(other.Characters) && Styles.SequenceEqual(other.Styles);
    public override bool Equals(object? obj) => Equals(obj as StyledText);
    public override int GetHashCode() => String.GetHashCode(StringComparison.Ordinal);
}

public static class Emphasis
{
    private const RegexOptions Options = RegexOptions.CultureInvariant;
    private static readonly (Regex Regex, InlineStyle Style, int Width)[] Rules =
    [
        (new Regex(@"(?<![\\*])\*\*\*(?=[^\s*])(.+?)(?<=[^\s*])\*\*\*(?!\*)", Options), InlineStyle.Bold | InlineStyle.Italic, 3),
        (new Regex(@"(?<![\\*])\*\*(?=[^\s*])(.+?)(?<=[^\s*])\*\*(?!\*)", Options), InlineStyle.Bold, 2),
        (new Regex(@"(?<![\\*])\*(?=[^\s*])(.+?)(?<=[^\s*])\*(?!\*)", Options), InlineStyle.Italic, 1),
        (new Regex(@"(?<![\\_])_(?=[^\s_])(.+?)(?<=[^\s_])_(?!_)", Options), InlineStyle.Underline, 1),
    ];
    private static readonly Regex EscapeRegex = new(@"\\[*_]", Options);

    /// <summary>Per-UTF-16-unit styles, and which units are markup rather than text.</summary>
    public static (InlineStyle[] Styles, bool[] Markup) Scan(string text)
    {
        var styles = new InlineStyle[text.Length];
        var markup = new bool[text.Length];
        if (!text.Contains('*') && !text.Contains('_')) return (styles, markup);
        foreach (var (regex, style, width) in Rules)
        {
            foreach (Match match in regex.Matches(text))
            {
                int start = match.Index, end = match.Index + match.Length;
                if (markup[start] && width == 1) continue;
                for (int i = start; i < end; i++) styles[i] |= style;
                for (int i = 0; i < width; i++)
                {
                    markup[start + i] = true;
                    markup[end - 1 - i] = true;
                }
            }
        }
        foreach (Match match in EscapeRegex.Matches(text)) markup[match.Index] = true;
        return (styles, markup);
    }

    public static StyledText Styled(string text)
    {
        var (styles, markup) = Scan(text);
        var result = new StyledText();
        int offset = 0;
        foreach (string ch in text.Graphemes())
        {
            if (!markup[offset])
            {
                result.Characters.Add(ch);
                result.Styles.Add(styles[offset]);
            }
            offset += ch.Length;
        }
        return result;
    }
}

// MARK: - Title page

public sealed record TitlePage
{
    public string Title { get; set; } = "";
    public string Credit { get; set; } = "";
    public string Author { get; set; } = "";
    public string Source { get; set; } = "";
    public string DraftDate { get; set; } = "";
    public string Contact { get; set; } = "";
    public string Copyright { get; set; } = "";

    public bool IsEmpty => this == new TitlePage();

    /// <summary>Number of source lines the title page occupies, not counting the blank line after it.</summary>
    internal static int LineCount(string text) => ParseableLines(text).Count;

    private static List<string> ParseableLines(string text)
    {
        var lines = text.Split('\n');
        if (FountainParser.TitleKey(lines[0]) == null) return [];
        return lines.TakeWhile(l => l.TrimSpaces().Length != 0).ToList();
    }

    public static TitlePage Parse(string text)
    {
        var values = new Dictionary<string, List<string>>();
        List<string> At(string key)
        {
            if (!values.TryGetValue(key, out var list)) values[key] = list = [];
            return list;
        }
        string currentKey = "";
        foreach (string line in ParseableLines(text))
        {
            string? found = FountainParser.TitleKey(line);
            if (found != null)
            {
                currentKey = found;
                string value = line[(line.IndexOf(':') + 1)..].TrimSpaces();
                var list = At(currentKey);
                if (value.Length != 0) list.Add(value);
            }
            else
            {
                At(currentKey).Add(line.TrimSpaces());
            }
        }
        string Value(params string[] keys)
        {
            foreach (string key in keys)
                if (values.TryGetValue(key, out var list)) return string.Join("\n", list);
            return "";
        }
        return new TitlePage
        {
            Title = Value("title"),
            Credit = Value("credit"),
            Author = Value("author", "authors"),
            Source = Value("source"),
            DraftDate = Value("draft date", "date"),
            Contact = Value("contact"),
            Copyright = Value("copyright"),
        };
    }

    public string Fountain
    {
        get
        {
            (string Key, string Value)[] fields =
            [
                ("Title", Title), ("Credit", Credit), ("Author", Author), ("Source", Source),
                ("Draft date", DraftDate), ("Contact", Contact), ("Copyright", Copyright),
            ];
            var output = new List<string>();
            foreach (var (key, value) in fields)
            {
                var parts = value.Split('\n').Select(p => p.TrimSpaces()).Where(p => p.Length != 0).ToList();
                if (parts.Count == 0) continue;
                if (parts.Count == 1) output.Add($"{key}: {parts[0]}");
                else output.Add(string.Join("\n", new[] { key + ":" }.Concat(parts.Select(p => "    " + p))));
            }
            return string.Join("\n", output);
        }
    }

    /// <summary>The source text with its title page replaced by this one. Keys it has no field for stay as they were.</summary>
    public string AppliedTo(string text)
    {
        var lines = text.Split('\n').ToList();
        int count = LineCount(text);
        var others = new List<string>();
        bool isOther = false;
        foreach (string line in lines.Take(count))
        {
            if (FountainParser.TitleKey(line) is { } key) isOther = key is "notes" or "revision";
            if (isOther) others.Add(line);
        }
        lines.RemoveRange(0, count);
        while (lines.Count > 1 && lines[0].TrimSpaces().Length == 0) lines.RemoveAt(0);
        string body = string.Join("\n", lines);
        string page = string.Join("\n", (IsEmpty ? [] : new[] { Fountain }).Concat(others));
        return page.Length == 0 ? body : page + "\n\n" + body;
    }
}
