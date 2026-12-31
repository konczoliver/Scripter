namespace Scripter.Core;

/// <summary>`SelectionLength` is what stays selected from the caret on.</summary>
public sealed record TextEdit(TextRange Range, string Replacement, int Caret, int SelectionLength = 0);

/// <summary>The screenplay-aware behaviour of Enter and Tab, as pure text transformations.</summary>
public static class FountainEditing
{
    private static string DefaultScenePrefix => Strings.L("BELSŐ. ");

    public static TextEdit? Enter(string source, int caret)
    {
        var play = FountainParser.Parse(source, caret);
        if (play.Lines.Count == 0) return null;
        int index = play.LineIndex(caret);
        var line = play.Lines[index];
        if (line.Kind == ElementKind.Parenthetical) return LeaveParenthetical(line, index, play);
        if (caret != line.Range.End) return null;
        bool nextHasText = index + 1 < play.Lines.Count && play.Lines[index + 1].Kind != ElementKind.Blank;
        const string paragraph = "\n\n";

        TextEdit ClearLine() => new(line.Range, "", line.Range.Location);
        TextEdit Finish(string text, string separator)
        {
            int caretOffset = text.Length + separator.Length;
            // Text right below stays one blank line away from the new line.
            string replacement = text + separator + (separator == paragraph && nextHasText ? "\n" : "");
            return new TextEdit(line.Range, replacement, line.Range.Location + caretOffset);
        }

        if (play.LooksLikeCharacter(index) || line.Kind == ElementKind.Character)
        {
            if (line.Body.Length == 0) return ClearLine();
            bool isForced = line.MarkerLength > 0;
            // Without its `@`, a name such as BELSŐ HANG would be a scene heading.
            bool keepMarker = isForced && FountainParser.Parse(line.Body + "\nx").Lines[0].Kind != ElementKind.Character;
            return Finish(keepMarker ? line.Text : line.Body, "\n");
        }
        switch (line.Kind)
        {
            case ElementKind.Blank:
            case ElementKind.Comment:
            case ElementKind.TitlePage:
                return null;
            case ElementKind.Dialogue:
                return line.Body.Length == 0 ? null : Finish(line.Text, paragraph);
            case ElementKind.SceneHeading:
                if (line.Body.Length == 0 || IsBarePrefix(line.Body)) return ClearLine();
                // A heading begun with a dot needs it no more once it starts as headings do. Only the dot goes: a number
                // or a note at the end of the line stays.
                string heading = line.MarkerLength > 0 && FountainParser.IsScenePrefix(line.Body)
                    ? line.Text[line.MarkerLength..].TrimStart(' ', '\t')
                    : line.Text;
                return Finish(heading.Upper(), paragraph);
            case ElementKind.Action:
                if (line.MarkerLength > 0 && line.Body.Length == 0) return ClearLine();
                return line.Text.Length == 0 ? null : Finish(line.Text, paragraph);
            case ElementKind.Transition:
                if (line.Body.Length == 0) return ClearLine();
                return Finish(line.Text, paragraph);
            default:
                return Finish(line.Text, paragraph);
        }
    }

    /// <summary>Enter anywhere in a parenthetical keeps the line whole and moves on to the dialogue under it.
    /// A new line is only added when there is no dialogue to move to: an empty line left
    /// inside the block would cut the dialogue below off from its character.</summary>
    private static TextEdit LeaveParenthetical(Line line, int index, Screenplay play)
    {
        var next = index + 1 < play.Lines.Count ? play.Lines[index + 1] : null;
        bool nextIsSpeech = next != null && next.Kind is ElementKind.Dialogue or ElementKind.Parenthetical && next.Body.Length != 0;

        string inner = line.Body;
        if (inner.StartsOrd("(")) inner = inner[1..];
        if (inner.EndsOrd(")")) inner = inner[..^1];
        if (inner.TrimSpaces().Length == 0)
        {
            // Nothing was written: the empty parentheses go away and the line becomes dialogue.
            if (!nextIsSpeech) return new TextEdit(line.Range, "", line.Range.Location);
            return new TextEdit(new TextRange(line.Range.Location, line.Range.Length + 1), "", line.Range.Location);
        }

        string closing = line.Text.TrimSpaces().EndsOrd(")") ? "" : ")";
        var end = new TextRange(line.Range.End, 0);
        int afterLine = line.Range.End + closing.Length + 1;
        return new TextEdit(end, closing + (nextIsSpeech ? "" : "\n"), afterLine);
    }

    /// <summary>Tab: step the current line to the next element type.</summary>
    public static TextEdit? Cycle(string source, int caret)
    {
        var play = FountainParser.Parse(source, caret);
        if (play.Lines.Count == 0) return Convert(source, caret, ElementKind.Character);
        ElementKind? target = play.Lines[play.LineIndex(caret)].Kind switch
        {
            ElementKind.Blank or ElementKind.Action => ElementKind.Character,
            ElementKind.Character => ElementKind.SceneHeading,
            ElementKind.SceneHeading => ElementKind.Transition,
            ElementKind.Transition => ElementKind.Action,
            ElementKind.Dialogue => ElementKind.Parenthetical,
            ElementKind.Parenthetical => ElementKind.Dialogue,
            _ => null,
        };
        return target is ElementKind kind ? Convert(source, caret, kind) : null;
    }

    public static TextEdit? Convert(string source, int caret, ElementKind kind)
    {
        var play = FountainParser.Parse(source, caret);
        if (play.Lines.Count == 0) return null;
        int index = play.LineIndex(caret);
        var line = play.Lines[index];
        var previous = index > 0 ? play.Lines[index - 1] : null;

        string body;
        switch (line.Kind)
        {
            case ElementKind.Parenthetical:
                body = line.Body;
                if (body.StartsOrd("(")) body = body[1..];
                if (body.EndsOrd(")")) body = body[..^1];
                break;
            case ElementKind.SceneHeading when IsBarePrefix(line.Body):
                body = "";
                break;
            case ElementKind.TitlePage:
            case ElementKind.PageBreak:
            case ElementKind.Section:
            case ElementKind.Synopsis:
            case ElementKind.Comment:
                return null;
            default:
                body = line.Body;
                break;
        }
        body = body.TrimSpaces();
        // What is not printed stays: the notes of the line go to its end. One that runs on over other lines cannot be moved.
        string notes = "";
        foreach (var hidden in line.Hidden)
        {
            string note = line.Text.Substring(hidden.Location, hidden.Length);
            bool isWhole = (note.StartsOrd("[[") && note.EndsOrd("]]")) || (note.StartsOrd("/*") && note.EndsOrd("*/"));
            if (!isWhole) return null;
            notes += " " + note;
        }

        string newText;
        int caretFromEnd = 0;
        switch (kind)
        {
            case ElementKind.Action:
                newText = body;
                if (body.Length != 0 && WouldNotStayAction(body, source, line)) newText = "!" + body;
                break;
            case ElementKind.SceneHeading:
                // Only the mark of a heading: whether it is inside or outside, and in which language, is the writer's to say.
                if (body.Length == 0) newText = ".";
                else newText = FountainParser.IsScenePrefix(body) ? body.Upper() : "." + body.Upper();
                if (line.Kind == ElementKind.SceneHeading && line.SceneNumber != null) newText += " #" + line.SceneNumber + "#";
                break;
            case ElementKind.Character:
                newText = "@" + body.Upper();
                break;
            case ElementKind.Transition:
                newText = ">" + body.Upper();
                break;
            case ElementKind.Parenthetical:
            case ElementKind.Dialogue:
                if (previous == null || previous.Kind is not (ElementKind.Character or ElementKind.Parenthetical or ElementKind.Dialogue)) return null;
                newText = kind == ElementKind.Parenthetical ? $"({body})" : body;
                caretFromEnd = kind == ElementKind.Parenthetical ? 1 : 0;
                break;
            default:
                return null;
        }

        bool needsBlankBefore = kind is ElementKind.SceneHeading or ElementKind.Character
            && previous != null && previous.Kind != ElementKind.Blank && previous.Kind != ElementKind.Comment;
        if (needsBlankBefore) newText = "\n" + newText;
        return new TextEdit(line.Range, newText + notes, line.Range.Location + newText.Length - caretFromEnd);
    }

    private static bool IsBarePrefix(string body) => body.TrimSpaces() + " " == DefaultScenePrefix;

    private static bool WouldNotStayAction(string body, string source, Line line)
    {
        string candidate = source[..line.Range.Location] + body + source[line.Range.End..];
        var play = FountainParser.Parse(candidate);
        return play.Lines[play.LineIndex(line.Range.Location)].Kind != ElementKind.Action;
    }
}
