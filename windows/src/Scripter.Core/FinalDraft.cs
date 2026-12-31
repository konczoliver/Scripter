using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Scripter.Core;

/// <summary>A screenplay as Final Draft's `.fdx`: the paragraph types Final Draft has (scene heading, action, character,
/// parenthetical, dialogue, transition), bold, italic and underline, the title page, scene numbers, forced page breaks and
/// dual dialogue. Sections, synopses and notes are left out, as in print.</summary>
public static class FinalDraftExporter
{
    /// <summary>One paragraph, or a character's cue and what follows it, which dual dialogue takes as a whole.</summary>
    private sealed record Node(List<string> Paragraphs, bool IsSpeech);

    public static string Fdx(string source)
    {
        var play = FountainParser.Parse(source);
        var nodes = new List<Node>();
        bool startsNewPage = false;

        string Paragraph(string type, string text, string? number = null, string? alignment = null, InlineStyle style = InlineStyle.None)
        {
            string attributes = $"Type=\"{type}\"";
            if (alignment != null) attributes += $" Alignment=\"{alignment}\"";
            if (number != null) attributes += $" Number=\"{Escaped(number)}\"";
            if (startsNewPage)
            {
                attributes += " StartsNewPage=\"Yes\"";
                startsNewPage = false;
            }
            return $"<Paragraph {attributes}>{Runs(Emphasis.Styled(text).Adding(style))}</Paragraph>";
        }
        void Add(string paragraph) => nodes.Add(new Node([paragraph], false));

        var lines = play.Lines;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            switch (line.Kind)
            {
                case ElementKind.SceneHeading:
                    Add(Paragraph("Scene Heading", line.Body, number: line.SceneNumber));
                    break;
                case ElementKind.Action:
                    if (line.Body.TrimSpaces().Length != 0) Add(Paragraph("Action", line.Body));
                    break;
                case ElementKind.Lyrics:
                    Add(Paragraph("Action", line.Body, style: InlineStyle.Italic));
                    break;
                case ElementKind.Centered:
                    Add(Paragraph("Action", line.Body, alignment: "Center"));
                    break;
                case ElementKind.Transition:
                    Add(Paragraph("Transition", line.Body));
                    break;
                case ElementKind.PageBreak:
                    startsNewPage = true;
                    break;
                case ElementKind.Character:
                    string cue = line.Body.TrimSpaces();
                    bool isSecondOfDual = cue.EndsOrd("^");
                    if (isSecondOfDual) cue = cue[..^1].TrimSpaces();
                    var speech = new List<string> { Paragraph("Character", cue.Upper()) };
                    while (i + 1 < lines.Count && lines[i + 1].Kind is ElementKind.Parenthetical or ElementKind.Dialogue or ElementKind.Comment)
                    {
                        var part = lines[++i];
                        if (part.Kind == ElementKind.Parenthetical) speech.Add(Paragraph("Parenthetical", part.Body));
                        else if (part.Kind == ElementKind.Dialogue && part.Body.TrimSpaces().Length != 0) speech.Add(Paragraph("Dialogue", part.Body));
                    }
                    // `^` after a cue puts this speech beside the one before it.
                    if (isSecondOfDual && nodes.Count > 0 && nodes[^1].IsSpeech)
                    {
                        string both = string.Concat(nodes[^1].Paragraphs) + string.Concat(speech);
                        nodes.RemoveAt(nodes.Count - 1);
                        Add("<Paragraph><DualDialogue>" + both + "</DualDialogue></Paragraph>");
                    }
                    else
                    {
                        nodes.Add(new Node(speech, true));
                    }
                    break;
            }
        }

        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"no\" ?>\n"
            + "<FinalDraft DocumentType=\"Script\" Template=\"No\" Version=\"5\">\n<Content>\n"
            + string.Join("\n", nodes.SelectMany(n => n.Paragraphs))
            + "\n</Content>\n" + TitlePageOf(play) + "\n</FinalDraft>\n";
    }

    /// <summary>The title page, centered, with the details at the bottom, as Paginator prints it.</summary>
    private static string TitlePageOf(Screenplay play)
    {
        var info = TitlePage.Parse(string.Join("\n", play.Lines.TakeWhile(l => l.Kind == ElementKind.TitlePage).Select(l => l.Text)));
        if (info.IsEmpty) return "";
        var paragraphs = new List<string>();
        void Add(string value, string alignment, InlineStyle style = InlineStyle.None)
        {
            foreach (string part in value.Split('\n').Where(p => p.TrimSpaces().Length != 0))
                paragraphs.Add($"<Paragraph Type=\"Action\" Alignment=\"{alignment}\">{Runs(new StyledText(part, style))}</Paragraph>");
        }
        void Gap() => paragraphs.Add("<Paragraph Type=\"Action\"><Text></Text></Paragraph>");
        Add(info.Title.Upper(), "Center", InlineStyle.Bold);
        Gap();
        Add(info.Credit, "Center");
        Add(info.Author, "Center");
        Add(info.Source, "Center");
        Gap();
        foreach (string value in new[] { info.DraftDate, info.Contact, info.Copyright }) Add(value, "Left");
        return "<TitlePage>\n<Content>\n" + string.Join("\n", paragraphs) + "\n</Content>\n</TitlePage>";
    }

    /// <summary>Styled text as Final Draft's runs, one `Text` element per change of style.</summary>
    private static string Runs(StyledText text)
    {
        if (text.Count == 0) return "<Text></Text>";
        var result = new StringBuilder();
        int start = 0;
        while (start < text.Count)
        {
            var style = text.Styles[start];
            int end = start + 1;
            while (end < text.Count && text.Styles[end] == style) end++;
            // "Bold+Italic", in the order of the flags.
            string attribute = style == InlineStyle.None ? "" : $" Style=\"{style.ToString().Replace(", ", "+")}\"";
            result.Append($"<Text{attribute}>{Escaped(string.Concat(text.Characters.GetRange(start, end - start)))}</Text>");
            start = end;
        }
        return result.ToString();
    }

    private static string Escaped(string text)
    {
        // Control characters, as in text pasted from a PDF, are not allowed in XML, not even escaped. Nor are the last two codes.
        static bool IsAllowed(char c) => c == '\t' || c >= ' ' && c < 0xFFFE;
        if (!text.All(IsAllowed)) text = string.Concat(text.Where(IsAllowed));
        return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
    }
}

/// <summary>A Final Draft `.fdx` read back as Fountain: the paragraph types, bold, italic and underline, scene numbers, page
/// breaks, dual dialogue and the title page. What Fountain has no word for becomes action.</summary>
public static class FinalDraftImporter
{
    public static bool IsFinalDraft(byte[] data) =>
        Encoding.UTF8.GetString(data, 0, Math.Min(data.Length, 512)).Contains("<FinalDraft", StringComparison.Ordinal);

    /// <summary>Throws an InvalidDataException when the file is damaged.</summary>
    public static string Fountain(byte[] data)
    {
        XDocument document;
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using var reader = XmlReader.Create(new MemoryStream(data), settings);
            document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException e)
        {
            throw new InvalidDataException(e.Message, e);
        }

        var blocks = new List<List<string>>();
        List<string>? speech = null;
        void EndSpeech()
        {
            if (speech == null) return;
            // A name with nothing under it would be action; two spaces stand for an empty line of dialogue.
            if (speech.Count == 1) speech.Add("  ");
            blocks.Add(speech);
            speech = null;
        }
        void Add(XElement paragraph, bool dualSecond = false)
        {
            string type = Attribute(paragraph, "Type") ?? "Action";
            string text = Runs(paragraph);
            if (Attribute(paragraph, "StartsNewPage") == "Yes")
            {
                EndSpeech();
                blocks.Add(["==="]);
            }
            switch (type)
            {
                case "Character":
                    EndSpeech();
                    string cue = text.TrimSpaces();
                    if (KindOf(cue, "x") != ElementKind.Character) cue = "@" + cue;
                    speech = [cue + (dualSecond ? " ^" : "")];
                    return;
                // Without a character, it can only be action. An empty one would cut what follows off from the character.
                case "Parenthetical" when speech != null:
                case "Dialogue" when speech != null:
                    if (text.TrimSpaces().Length != 0) speech.Add(text);
                    return;
            }
            EndSpeech();
            if (text.TrimSpaces().Length == 0) return;
            switch (type)
            {
                case "Scene Heading":
                    string heading = text.Upper();
                    if (KindOf(heading) != ElementKind.SceneHeading) heading = "." + heading;
                    if (Attribute(paragraph, "Number") is { Length: > 0 } number) heading += $" #{number}#";
                    blocks.Add([heading]);
                    break;
                case "Transition":
                    blocks.Add(["> " + text.Upper()]);
                    break;
                default:
                    if (Attribute(paragraph, "Alignment") == "Center") text = "> " + text + " <";
                    // Action that Fountain would take for something else.
                    else if (KindOf(text) != ElementKind.Action) text = "!" + text;
                    blocks.Add([text]);
                    break;
            }
        }

        foreach (var paragraph in Paragraphs(document.Root))
        {
            if (paragraph.Element("DualDialogue") is { } dual)
            {
                int characters = 0;
                foreach (var inner in dual.Elements("Paragraph"))
                {
                    bool isCue = Attribute(inner, "Type") == "Character";
                    if (isCue) characters++;
                    Add(inner, dualSecond: isCue && characters == 2);
                }
            }
            else
            {
                Add(paragraph);
            }
        }
        EndSpeech();

        string body = string.Join("\n\n", blocks.Select(b => string.Join("\n", b)));
        var title = TitlePageOf(document);
        if (title.IsEmpty && FountainParser.TitleKey(body) != null) body = "!" + body;
        return (title.IsEmpty ? "" : title.Fountain + "\n\n") + body + "\n";
    }

    /// <summary>What a paragraph of its own would be in Fountain, with this line under it.</summary>
    private static ElementKind KindOf(string text, string next = "") => FountainParser.Parse("\n" + text + "\n" + next).Lines[1].Kind;

    private static IEnumerable<XElement> Paragraphs(XElement? parent) => parent?.Element("Content")?.Elements("Paragraph") ?? [];
    private static string? Attribute(XElement element, string name) => element.Attribute(name)?.Value;

    /// <summary>The words between the title and the author, in the languages of the interface.</summary>
    private static readonly Lazy<HashSet<string>> ByLines = new(() =>
        Strings.Row("írta").Values.Select(v => v.Lower()).Concat(["by", "written by", "screenplay by", "írta"]).ToHashSet());

    /// <summary>Final Draft's title page is free-form text. The first group of centered lines is taken as the title, then come a
    /// "by" line, the author, and the rest as the source; the left-aligned lines are the contact details. Nothing is dropped.</summary>
    private static TitlePage TitlePageOf(XDocument document)
    {
        var groups = new List<List<string>>();
        var contact = new List<string>();
        bool newGroup = true;
        foreach (var paragraph in Paragraphs(document.Root?.Element("TitlePage")))
        {
            string text = Runs(paragraph).Replace("*", "").TrimSpaces();
            if (text.Length == 0)
            {
                newGroup = true;
            }
            else if (Attribute(paragraph, "Alignment") != "Center")
            {
                contact.Add(text);
            }
            else
            {
                if (newGroup) groups.Add([]);
                newGroup = false;
                groups[^1].Add(text);
            }
        }

        var lines = groups.SelectMany(g => g).ToList();
        int by = lines.Count < 2 ? -1 : lines.FindIndex(1, l => ByLines.Value.Contains(l.Lower()));
        int titleLines = lines.Count == 0 ? 0 : groups.Count > 1 ? groups[0].Count : by > 0 ? by : 1;
        if (by > 0 && by < titleLines) titleLines = by;
        var rest = lines.Skip(titleLines).ToList();
        // An unknown first line of several is most likely a "by" line too.
        string credit = "";
        if (rest.Count > 1 || (rest.Count == 1 && by > 0))
        {
            int at = by > 0 ? by - titleLines : 0;
            credit = rest[at];
            rest.RemoveAt(at);
        }
        return new TitlePage
        {
            Title = string.Join("\n", lines.Take(titleLines)), Credit = credit, Author = rest.FirstOrDefault() ?? "",
            Source = string.Join("\n", rest.Skip(1)), Contact = string.Join("\n", contact),
        };
    }

    /// <summary>A paragraph's text runs, with Fountain's markers for their styles.</summary>
    private static string Runs(XElement paragraph) => string.Concat(paragraph.Elements("Text").Select(run =>
    {
        string text = ScreenplayFile.Clean(run.Value).Replace('\n', ' '), style = Attribute(run, "Style") ?? "";
        string core = text.TrimSpaces();
        if (core.Length == 0 || style.Length == 0) return text;
        string marked = core;
        if (style.Contains("Italic")) marked = "*" + marked + "*";
        if (style.Contains("Bold")) marked = "**" + marked + "**";
        if (style.Contains("Underline")) marked = "_" + marked + "_";
        int start = text.IndexOf(core, StringComparison.Ordinal);
        return text[..start] + marked + text[(start + core.Length)..];
    }));
}
