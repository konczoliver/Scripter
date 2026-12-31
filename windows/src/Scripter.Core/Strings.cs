using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Scripter.Core;

/// <summary>The interface follows the Windows display language, unless the user has chosen another one. The Hungarian text
/// is the key. Translations come from translations.txt, a copy of the macOS app's table, plus windows-strings.txt for what
/// the macOS system supplies itself there, such as the File and Edit menus.</summary>
public static class Strings
{
    private static readonly Lazy<Dictionary<string, Dictionary<string, string>>> Loaded = new(Load);
    private static Dictionary<string, Dictionary<string, string>> Tables => Loaded.Value;
    private static string? language;

    /// <summary>The table column in use. Settable for the tests.</summary>
    public static string Language
    {
        get => language ??= SystemLanguage;
        set => language = value;
    }

    /// <summary>The languages there are, by their own names. The code is the column of the tables.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } =
    [
        ("de", "Deutsch"), ("en", "English"), ("es", "Español"), ("fr", "Français"), ("it", "Italiano"), ("hu", "Magyar"), ("pl", "Polski"),
        ("pt-BR", "Português (Brasil)"), ("ru", "Русский"), ("ja", "日本語"), ("ko", "한국어"), ("zh-Hans", "简体中文"),
    ];

    /// <summary>What following Windows gives: its display language, or English if there is no translation for that.</summary>
    public static string SystemLanguage { get; } = Pick(CultureInfo.CurrentUICulture);

    /// <summary>The user's choice. Anything that is not one of the languages, such as an empty text, follows Windows.</summary>
    public static void Use(string? choice) => Language = Languages.Any(l => l.Code == choice) ? choice! : SystemLanguage;

    public static string Pick(CultureInfo culture)
    {
        string name = culture.Name;
        if (name.StartsWith("pt", StringComparison.OrdinalIgnoreCase)) return "pt-BR";
        if (name.StartsWith("zh", StringComparison.OrdinalIgnoreCase)) return "zh-Hans";
        string two = culture.TwoLetterISOLanguageName;
        return two is "hu" or "en" or "de" or "fr" or "es" or "it" or "pl" or "ru" or "ja" or "ko" ? two : "en";
    }

    public static string L(string key)
    {
        if (Tables.TryGetValue(key, out var row) && row.TryGetValue(Language, out var value)) return Windowsify(value);
        return Windowsify(key);
    }

    /// <summary>A text with a `%d` in it, such as "%d. változat".</summary>
    public static string Format(string key, int value) =>
        L(key).Replace("%d", value.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal);

    /// <summary>`word` is the Hungarian unit, as in the keys "%d oldal" and "1 oldal".</summary>
    public static string Count(int count, string word) =>
        count == 1 ? L("1 " + word) : Format("%d " + word, count);

    private static readonly char[] MacKeys = ['⌘', '⌥', '⌃', '⇧', '↩'];

    /// <summary>The shared table is written for macOS: its key names and Apple's terms get their Windows form.</summary>
    private static string Windowsify(string text)
    {
        if (text.IndexOfAny(MacKeys) >= 0)
        {
            // First the shortcuts that are different here, as Ctrl+Alt would be AltGr, then the rest, sign by sign.
            text = text.Replace("⌥⌘S", "Ctrl+Shift+P").Replace("⌥⌘F", "Ctrl+H").Replace("⌥⌘N", "Ctrl+Shift+M")
                .Replace("⌥⌘K", "Ctrl+Shift+K").Replace("⌥⌘C", "Ctrl+Shift+C").Replace("⌃⌘S", "Ctrl+Shift+B")
                .Replace("⇧⌘G", "Shift+F3").Replace("⌘G", "F3")
                .Replace("⇧⌘", "Ctrl+Shift+").Replace("⌘", "Ctrl+").Replace("⇧↩", "Shift+Enter").Replace("↩", "Enter");
        }
        if (text.Contains("Return**", StringComparison.Ordinal)) text = text.Replace("Return**", "Enter**");
        return Language switch
        {
            "de" => text.Replace("Sichern", "Speichern").Replace("sichern", "speichern").Replace("gesichert", "gespeichert"),
            "zh-Hans" => text.Replace("存储", "保存").Replace("拷贝", "复制"),
            _ => text,
        };
    }

    private static Dictionary<string, Dictionary<string, string>> Load()
    {
        var tables = new Dictionary<string, Dictionary<string, string>>();
        var assembly = Assembly.GetExecutingAssembly();
        foreach (string resource in new[] { "translations.txt", "windows-strings.txt" })
        {
            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException("Missing resource " + resource);
            using var reader = new StreamReader(stream);
            string[]? languages = null;
            while (reader.ReadLine() is { } raw)
            {
                if (raw.Length == 0) continue;
                // A ␠ stands for a space at the edge of a text, which the column separator would otherwise swallow.
                var columns = raw.Split(" | ").Select(c => c.Replace('␠', ' ')).ToArray();
                if (languages == null)
                {
                    languages = columns;
                    continue;
                }
                var row = new Dictionary<string, string>();
                for (int i = 0; i < Math.Min(columns.Length, languages.Length); i++) row[languages[i]] = columns[i];
                // Only what is shown, never the key.
                row["hu"] = WithNoBreakSpaces(row["hu"]);
                tables[columns[0]] = row;
            }
        }
        return tables;
    }

    private const string NoBreakSpace = "\u00A0";
    private static readonly Regex ProtectedRegex = new("`[^`]*`|⟦[^⟧]*⟧");
    private static readonly Regex NumberRegex = new(@"(?<![\p{L}\p{N}])(%d|[0-9]+) (?=\p{L})");
    private static readonly Regex AboutRegex = new(@"(?<!\p{L})(kb\.) ");
    private static readonly Regex ShortWordRegex = new(@"(?<![\p{L}\p{N}-])(a|az|egy|s|és|de|ha|ne|nem|sem) ", RegexOptions.IgnoreCase);
    private static readonly Regex AlsoRegex = new(@" (?=is(?!\p{L}))");
    private static readonly Regex ProductRegex = new("(Final|US) (?=Draft|Letter)");

    /// <summary>Hungarian text with no-break spaces where a line should not end: after articles and short conjunctions, before
    /// "is", between a number and its unit, inside product names. Code (`…`) and menu items (⟦…⟧, themselves keys) stay as
    /// they are, and so do short labels, which never wrap.</summary>
    public static string WithNoBreakSpaces(string text)
    {
        bool wraps = text.Length >= 30 && !text.EndsOrd("…");
        string Prose(string prose)
        {
            prose = NumberRegex.Replace(prose, "$1" + NoBreakSpace);
            prose = AboutRegex.Replace(prose, "$1" + NoBreakSpace);
            if (!wraps) return prose;
            prose = ShortWordRegex.Replace(prose, "$1" + NoBreakSpace);
            prose = AlsoRegex.Replace(prose, NoBreakSpace);
            return ProductRegex.Replace(prose, "$1" + NoBreakSpace);
        }
        var result = new StringBuilder();
        int position = 0;
        foreach (Match match in ProtectedRegex.Matches(text))
        {
            result.Append(Prose(text[position..match.Index])).Append(match.Value);
            position = match.Index + match.Length;
        }
        return result.Append(Prose(text[position..])).ToString();
    }

    /// <summary>Every key that has a row, for the checks in the tests.</summary>
    public static IReadOnlyCollection<string> Keys => Tables.Keys;
    public static IReadOnlyDictionary<string, string> Row(string key) => Tables[key];
}
