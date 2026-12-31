namespace Scripter.Core;

public sealed record PageFormat(string Name, double Width, double Height)
{
    public double MarginTop => 72;
    public double MarginBottom => 72;
    public double MarginLeft => 108;
    public double MarginRight => 72;
    /// <summary>12 pt Courier: ten characters and six lines per inch.</summary>
    public double CharWidth => 7.2;
    public double LineHeight => 12;

    public static readonly PageFormat A4 = new("A4", 595.28, 841.89);
    public static readonly PageFormat Letter = new("US Letter", 612, 792);
    public static PageFormat Named(string? name) => name == Letter.Name ? Letter : A4;

    public int LinesPerPage => (int)((Height - MarginTop - MarginBottom) / LineHeight);
    public int Columns => (int)((Width - MarginLeft - MarginRight) / CharWidth);
}

public sealed class LaidOutLine
{
    public required StyledText Text { get; init; }
    public required int Column { get; init; }
    public string? SceneNumber { get; set; }
    /// <summary>For a scene heading: where it starts in the source text.</summary>
    public int? SourceLocation { get; set; }
    /// <summary>Printed on the same line: the right column of a dual dialogue.</summary>
    public LaidOutLine? Beside { get; set; }
    /// <summary>Changed since the revision the marks compare with: an asterisk in the right margin.</summary>
    public bool IsRevised { get; init; }
}

public sealed class Page
{
    /// <summary>One slot per printed line; null is an empty line.</summary>
    public List<LaidOutLine?> Slots { get; init; } = [];
    public int? Number { get; set; }
    public bool IsTitlePage { get; init; }
}

public static class Paginator
{
    public static string MoreLabel => Strings.L("(TOVÁBB)");
    public static string ContinuedLabel => Strings.L(" (FOLYT.)");

    private const int DialogueColumn = 10, DialogueWidth = 35;
    private const int ParentheticalColumn = 16, ParentheticalWidth = 25;
    private const int CharacterColumn = 22;

    private abstract record Block;
    private sealed record ParagraphBlock(List<LaidOutLine> Lines, int SpaceBefore, bool KeepWithNext) : Block;
    private sealed record DialogueBlock(Speech Speech, List<(LaidOutLine Line, bool IsParenthetical)> Body) : Block;
    /// <summary>Two speeches side by side; the rows are printed as they are.</summary>
    private sealed record DualBlock(List<LaidOutLine> Rows) : Block;
    private sealed record PageBreakBlock : Block;

    /// <summary>A speech before it is wrapped: dual dialogue wraps it narrower.</summary>
    private sealed record Speech(StyledText Cue, bool CueRevised, List<SpeechPart> Parts);
    private sealed record SpeechPart(StyledText Text, bool IsParenthetical, bool IsRevised);

    /// <summary>`revised`: the source lines to mark as changed, by index.</summary>
    public static List<Page> Paginate(Screenplay play, PageFormat format, IReadOnlySet<int>? revised = null)
    {
        var pages = new List<Page>();
        var current = new Page();

        void Flush()
        {
            pages.Add(current);
            current = new Page();
        }
        int Room() => format.LinesPerPage - current.Slots.Count;
        void AddBlank(int count)
        {
            for (int i = 0; i < count; i++) current.Slots.Add(null);
        }

        void PlaceParagraph(List<LaidOutLine> lines, int spaceBefore, int reserve, bool keepWhole)
        {
            var remaining = new List<LaidOutLine>(lines);
            int space = current.Slots.Count == 0 ? 0 : spaceBefore;
            if (remaining.Count + space + reserve > Room())
            {
                int cut = Math.Min(Room() - space, remaining.Count - 2);
                if (keepWhole || cut < 2)
                {
                    if (current.Slots.Count != 0) Flush();
                    space = 0;
                }
                else
                {
                    AddBlank(space);
                    current.Slots.AddRange(remaining.Take(cut));
                    remaining.RemoveRange(0, cut);
                    Flush();
                    space = 0;
                }
            }
            AddBlank(space);
            while (remaining.Count > 0)
            {
                if (Room() == 0) Flush();
                int take = Math.Min(Room(), remaining.Count);
                current.Slots.AddRange(remaining.Take(take));
                remaining.RemoveRange(0, take);
            }
        }

        void PlaceDialogue(Speech speech, List<(LaidOutLine Line, bool IsParenthetical)> bodyLines)
        {
            var body = new List<(LaidOutLine Line, bool IsParenthetical)>(bodyLines);
            bool first = true;
            while (true)
            {
                int space = current.Slots.Count == 0 ? 0 : 1;
                var label = first ? speech.Cue : new StyledText(speech.Cue.String + ContinuedLabel);
                var cueLine = new LaidOutLine { Text = label, Column = CharacterColumn, IsRevised = speech.CueRevised };
                if (space + 1 + body.Count <= Room())
                {
                    AddBlank(space);
                    current.Slots.Add(cueLine);
                    current.Slots.AddRange(body.Select(b => b.Line));
                    return;
                }
                int cut = Math.Min(Room() - space - 2, body.Count - 2);
                while (cut > 0 && body[cut - 1].IsParenthetical) cut--;
                if (cut < 2)
                {
                    if (current.Slots.Count != 0)
                    {
                        Flush();
                        continue;
                    }
                    cut = Math.Max(1, Math.Min(Room() - 2, body.Count - 1));
                }
                AddBlank(space);
                current.Slots.Add(cueLine);
                current.Slots.AddRange(body.Take(cut).Select(b => b.Line));
                current.Slots.Add(new LaidOutLine { Text = new StyledText(MoreLabel), Column = CharacterColumn });
                body.RemoveRange(0, cut);
                Flush();
                first = false;
            }
        }

        var blocks = BuildBlocks(play, format, revised ?? new HashSet<int>());
        for (int i = 0; i < blocks.Count; i++)
        {
            switch (blocks[i])
            {
                case PageBreakBlock:
                    if (current.Slots.Count != 0) Flush();
                    break;
                case ParagraphBlock p:
                    int reserve = p.KeepWithNext && i + 1 < blocks.Count ? MinimumLines(blocks[i + 1]) : 0;
                    PlaceParagraph(p.Lines, p.SpaceBefore, reserve, p.KeepWithNext);
                    break;
                case DialogueBlock d:
                    PlaceDialogue(d.Speech, d.Body);
                    break;
                case DualBlock d:
                    PlaceParagraph(d.Rows, 1, 0, d.Rows.Count < format.LinesPerPage);
                    break;
            }
        }
        if (current.Slots.Count != 0 || pages.Count == 0) Flush();

        for (int i = 1; i < pages.Count; i++) pages[i].Number = i + 1;
        var title = TitlePageFrom(play, format);
        if (title != null) pages.Insert(0, title);
        return pages;
    }

    /// <summary>The page index and the row on it of a scene heading.</summary>
    public static (int Page, int Row)? Position(int sceneLocation, List<Page> pages)
    {
        for (int index = 0; index < pages.Count; index++)
        {
            int row = pages[index].Slots.FindIndex(s => s?.SourceLocation == sceneLocation);
            if (row >= 0) return (index, row);
        }
        return null;
    }

    private static int MinimumLines(Block block) => block switch
    {
        ParagraphBlock p => p.SpaceBefore + Math.Min(2, p.Lines.Count),
        DialogueBlock d => 2 + Math.Min(2, d.Body.Count),
        DualBlock d => 1 + d.Rows.Count,
        _ => 0,
    };

    /// <summary>A tab is four columns, as Fountain has it: the font has nothing to draw for one.</summary>
    private static StyledText Printed(string text) => Emphasis.Styled(text.Replace("\t", "    "));

    private static List<Block> BuildBlocks(Screenplay play, PageFormat format, IReadOnlySet<int> revised)
    {
        var blocks = new List<Block>();
        var lines = play.Lines;
        int columns = format.Columns;
        int i = 0;

        List<LaidOutLine> Wrapped(StyledText text, int source) =>
            Wrap(text, columns).Select(t => new LaidOutLine { Text = t, Column = 0, IsRevised = revised.Contains(source) }).ToList();
        List<LaidOutLine> Aligned(StyledText text, bool center, int source) =>
            Wrap(text, columns).Select(t => new LaidOutLine
            {
                Text = t,
                Column = center ? Math.Max(0, (columns - t.Count) / 2) : Math.Max(0, columns - t.Count),
                IsRevised = revised.Contains(source),
            }).ToList();

        while (i < lines.Count)
        {
            var line = lines[i];
            switch (line.Kind)
            {
                case ElementKind.SceneHeading:
                {
                    var laid = Wrapped(new StyledText(Printed(line.Body.Upper()).String, InlineStyle.Bold), i);
                    if (laid.Count > 0)
                    {
                        laid[0].SceneNumber = line.SceneNumber;
                        laid[0].SourceLocation = line.Range.Location;
                        blocks.Add(new ParagraphBlock(laid, 2, true));
                    }
                    i++;
                    break;
                }
                case ElementKind.Action:
                case ElementKind.Lyrics:
                {
                    var kind = line.Kind;
                    var laid = new List<LaidOutLine>();
                    while (i < lines.Count && (lines[i].Kind == kind || lines[i].Kind == ElementKind.Comment))
                    {
                        if (lines[i].Kind != ElementKind.Comment)
                        {
                            var styled = Printed(lines[i].Body);
                            var text = kind == ElementKind.Lyrics ? styled.Adding(InlineStyle.Italic) : styled;
                            if (text.Count == 0) laid.Add(new LaidOutLine { Text = new StyledText(), Column = 0 });
                            else laid.AddRange(Wrapped(text, i));
                        }
                        i++;
                    }
                    if (laid.Count > 0) blocks.Add(new ParagraphBlock(laid, 1, false));
                    break;
                }
                case ElementKind.Character:
                {
                    bool isSecondOfDual = line.Body.TrimSpaces().EndsOrd("^");
                    var parts = new List<SpeechPart>();
                    var speech = new Speech(new StyledText(CueText(line.Body)), revised.Contains(i), parts);
                    i++;
                    while (i < lines.Count && lines[i].Kind is ElementKind.Parenthetical or ElementKind.Dialogue or ElementKind.Comment)
                    {
                        if (lines[i].Kind != ElementKind.Comment)
                            parts.Add(new SpeechPart(Printed(lines[i].Body), lines[i].Kind == ElementKind.Parenthetical, revised.Contains(i)));
                        i++;
                    }
                    while (parts.Count > 0 && !parts[^1].IsParenthetical && parts[^1].Text.Count == 0) parts.RemoveAt(parts.Count - 1);
                    // `^` after a cue puts this speech beside the one before it.
                    if (isSecondOfDual && blocks.Count > 0 && blocks[^1] is DialogueBlock first)
                        blocks[^1] = new DualBlock(DualRows(first.Speech, speech, columns));
                    else
                        blocks.Add(new DialogueBlock(speech, Laid(speech, (DialogueColumn, DialogueWidth), (ParentheticalColumn, ParentheticalWidth))));
                    break;
                }
                case ElementKind.Transition:
                {
                    var laid = Aligned(Printed(line.Body.Upper()), false, i);
                    if (laid.Count > 0) blocks.Add(new ParagraphBlock(laid, 1, false));
                    i++;
                    break;
                }
                case ElementKind.Centered:
                {
                    var laid = Aligned(Printed(line.Body), true, i);
                    if (laid.Count > 0) blocks.Add(new ParagraphBlock(laid, 1, false));
                    i++;
                    break;
                }
                case ElementKind.PageBreak:
                    blocks.Add(new PageBreakBlock());
                    i++;
                    break;
                default:
                    i++;
                    break;
            }
        }
        return blocks;
    }

    /// <summary>A speech wrapped into its columns: (column, width) for its dialogue and its parentheticals.</summary>
    private static List<(LaidOutLine Line, bool IsParenthetical)> Laid(Speech speech, (int Column, int Width) dialogue, (int Column, int Width) parenthetical) =>
        speech.Parts.SelectMany(part =>
        {
            var (column, width) = part.IsParenthetical ? parenthetical : dialogue;
            var wrapped = part.Text.Count == 0 ? [new StyledText()] : Wrap(part.Text, width);
            return wrapped.Select(t => (new LaidOutLine { Text = t, Column = column, IsRevised = part.IsRevised }, part.IsParenthetical));
        }).ToList();

    /// <summary>Two speeches side by side, each in half the page, its cue centered over it.</summary>
    private static List<LaidOutLine> DualRows(Speech left, Speech right, int columns)
    {
        static List<LaidOutLine> Side(Speech speech, int start, int width)
        {
            var cue = new LaidOutLine { Text = speech.Cue, Column = start + Math.Max(0, (width - speech.Cue.Count) / 2), IsRevised = speech.CueRevised };
            return [cue, .. Laid(speech, (start, width), (start + 3, Math.Max(8, width - 6))).Select(l => l.Line)];
        }
        int half = columns / 2;
        var rows = Side(left, 0, half - 2);
        var beside = Side(right, half + 1, columns - half - 1);
        while (rows.Count < beside.Count) rows.Add(new LaidOutLine { Text = new StyledText(), Column = 0 });
        for (int row = 0; row < beside.Count; row++) rows[row].Beside = beside[row];
        return rows;
    }

    private static string CueText(string body)
    {
        string cue = body.TrimSpaces();
        if (cue.EndsOrd("^")) cue = cue[..^1].TrimSpaces();
        return cue.Upper();
    }

    private static Page? TitlePageFrom(Screenplay play, PageFormat format)
    {
        string source = string.Join("\n", play.Lines.TakeWhile(l => l.Kind == ElementKind.TitlePage).Select(l => l.Text));
        var info = TitlePage.Parse(source);
        if (info.IsEmpty) return null;

        var slots = Enumerable.Repeat<LaidOutLine?>(null, format.LinesPerPage).ToList();
        int Center(string text, int start, InlineStyle style = InlineStyle.None)
        {
            int row = start;
            foreach (string part in text.Split('\n'))
            {
                foreach (var wrapped in Wrap(new StyledText(part, style), format.Columns))
                {
                    if (row >= slots.Count) break;
                    slots[row] = new LaidOutLine { Text = wrapped, Column = Math.Max(0, (format.Columns - wrapped.Count) / 2) };
                    row++;
                }
            }
            return row;
        }
        int row = format.LinesPerPage / 3;
        if (info.Title.Length != 0) row = Center(info.Title.Upper(), row, InlineStyle.Bold) + 2;
        if (info.Credit.Length != 0) row = Center(info.Credit, row) + 1;
        if (info.Author.Length != 0) row = Center(info.Author, row) + 2;
        if (info.Source.Length != 0) row = Center(info.Source, row) + 1;

        var footer = new[] { info.DraftDate, info.Contact, info.Copyright }.Where(s => s.Length != 0)
            .SelectMany(s => s.Split('\n'))
            .SelectMany(s => Wrap(new StyledText(s), format.Columns))
            .ToList();
        int footerRow = Math.Max(row, format.LinesPerPage - footer.Count);
        foreach (var text in footer)
        {
            if (footerRow >= slots.Count) break;
            slots[footerRow] = new LaidOutLine { Text = text, Column = 0 };
            footerRow++;
        }
        return new Page { Slots = slots, IsTitlePage = true };
    }

    public static List<StyledText> Wrap(StyledText text, int width)
    {
        if (width <= 0) return [text];
        var result = new List<StyledText>();
        int start = 0, count = text.Count;
        while (start < count)
        {
            if (count - start <= width)
            {
                result.Add(text.Slice(start, count));
                break;
            }
            int end = start + width;
            int breakAt = -1;
            for (int i = end; i > start; i--)
            {
                if (text.Characters[i] == " ") { breakAt = i; break; }
            }
            if (breakAt >= 0) end = breakAt;
            result.Add(text.Slice(start, end));
            start = end;
            while (start < count && text.Characters[start] == " ") start++;
        }
        return result;
    }
}
