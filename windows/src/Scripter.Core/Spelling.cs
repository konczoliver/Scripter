using System.Text.RegularExpressions;

namespace Scripter.Core;

/// <summary>Which words of a script the spelling checker looks at. It checks word by word, so that each word is only
/// ever asked about once.</summary>
public static class Spelling
{
    private static readonly Regex WordRegex = new(@"(?<![\p{L}\p{N}@])(?>\p{L}[\p{L}\p{M}'’\-]*)(?![\p{N}@])", RegexOptions.CultureInvariant);

    /// <summary>The keys of a title page, as they stand in the file.</summary>
    private static readonly string[] TitlePageWords =
        ["Title", "Credit", "Author", "Authors", "Source", "Draft", "date", "Date", "Contact", "Copyright", "Notes", "Revision"];

    /// <summary>The words of a line, relative to its start. Web and mail addresses are not words.</summary>
    public static IEnumerable<TextRange> Words(Line line)
    {
        if (line.Kind is ElementKind.PageBreak or ElementKind.Blank) yield break;
        string text = line.Text;
        foreach (Match match in WordRegex.Matches(text))
        {
            int start = match.Index, length = match.Value.TrimEnd('\'', '’', '-').Length, end = start + length;
            if (length < 2) continue;
            bool afterDot = start >= 2 && text[start - 1] == '.' && char.IsLetterOrDigit(text[start - 2]);
            bool beforeDot = end + 1 < text.Length && text[end] == '.' && char.IsLetterOrDigit(text[end + 1]);
            if (!afterDot && !beforeDot) yield return new TextRange(start, length);
        }
    }

    /// <summary>The characters' names, as written in cues and in the text, and the title page's keys are never mistakes.
    /// The words of a name go one by one: ANNA MARIA is Anna and Maria in the action too.</summary>
    public static HashSet<string> Ignored(IEnumerable<CharacterInfo> characters)
    {
        var words = new HashSet<string>(TitlePageWords);
        foreach (var character in characters)
        {
            foreach (Match match in WordRegex.Matches(character.Name))
            {
                string word = match.Value;
                words.Add(word);
                words.Add(char.ToUpperInvariant(word[0]) + word[1..].Lower());
            }
        }
        return words;
    }
}
