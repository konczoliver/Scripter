using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Scripter.Core;

namespace Scripter.App;

/// <summary>The Windows spelling checker, one word at a time, with every answer kept. The text box has the same checker
/// built in, but no way to tell it about the characters' names. Checks run in the background; only known answers are given at once.</summary>
internal static class SpellChecker
{
    private static readonly ConcurrentDictionary<(string Language, string Word), bool> Wrong = new();
    private static readonly object Gate = new();
    private static readonly Dictionary<string, ISpellChecker> Checkers = [];
    private static ISpellCheckerFactory? factory;
    private static List<string>? languages;
    private static bool unavailable;

    /// <summary>Null when the word has not been checked yet.</summary>
    public static bool? IsWrong(string language, string word) => Wrong.TryGetValue((language, word), out bool wrong) ? wrong : null;

    /// <summary>The installed language the words fit best: the script's, which may not be the system's. Null when they fit
    /// none, as marking every other word would be no help.</summary>
    public static Task<string?> LanguageOfAsync(IReadOnlyList<string> words) => Task.Run(() =>
    {
        string system = CultureInfo.CurrentUICulture.Name;
        var sample = words.Where(w => w != w.Upper()).Take(150).ToList();
        if (sample.Count == 0) sample = words.Take(150).ToList();
        string? best = null;
        double least = 0.4;
        // The system's own language first, so that it wins a tie.
        foreach (string language in Languages().OrderBy(l => l == system ? 0 : l[..2] == system[..2] ? 1 : 2))
        {
            Check(language, sample);
            double share = sample.Count(w => IsWrong(language, w) != false) / (double)Math.Max(1, sample.Count);
            if (share >= least) continue;
            least = share;
            best = language;
        }
        return best;
    });

    public static Task CheckAsync(string language, IReadOnlyList<string> words) => Task.Run(() => Check(language, words));

    private static List<string> Languages()
    {
        lock (Gate)
        {
            if (languages != null) return languages;
            try
            {
                factory = (ISpellCheckerFactory)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("7AB36653-1796-484B-BDFA-E74F1DB7C1DC"))!)!;
                languages = Read(factory.get_SupportedLanguages());
            }
            catch (Exception e) when (e is COMException or InvalidCastException)
            {
                // Without the system's checker there are simply no marks.
                languages = [];
            }
            return languages;
        }
    }

    private static void Check(string language, IReadOnlyList<string> words)
    {
        lock (Gate)
        {
            if (unavailable) return;
            try
            {
                foreach (string word in words)
                {
                    if (Wrong.ContainsKey((language, word))) continue;
                    var checker = CheckerFor(language);
                    // A word in capitals is judged by its ordinary form as well.
                    Wrong[(language, word)] = HasError(checker, word)
                        && (word != word.Upper() || (HasError(checker, word.Lower()) && HasError(checker, word[0] + word[1..].Lower())));
                }
            }
            catch (COMException)
            {
                unavailable = true;
            }
        }
    }

    private static ISpellChecker CheckerFor(string language)
    {
        if (!Checkers.TryGetValue(language, out var checker)) Checkers[language] = checker = factory!.CreateSpellChecker(language);
        return checker;
    }

    private static bool HasError(ISpellChecker checker, string word) => checker.Check(word).Next(out _) == 0;

    public static List<string> Suggestions(string language, string word)
    {
        lock (Gate)
        {
            if (unavailable) return [];
            try
            {
                return Read(CheckerFor(language).Suggest(word)).Where(s => s != word).Take(5).ToList();
            }
            catch (COMException)
            {
                return [];
            }
        }
    }

    private static List<string> Read(IEnumString source)
    {
        var result = new List<string>();
        var one = new string[1];
        while (source.Next(1, one, IntPtr.Zero) == 0) result.Add(one[0]);
        return result;
    }

    [ComImport, Guid("8E018A9D-2415-4677-BF08-794EA61F94BB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        IEnumString get_SupportedLanguages();
        [return: MarshalAs(UnmanagedType.Bool)]
        bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string language);
        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string language);
    }

    [ComImport, Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string get_LanguageTag();
        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);
        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
    }

    [ComImport, Guid("803E3BD4-2828-4410-8290-418D1D73C762"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        /// <summary>S_FALSE when there are no more.</summary>
        [PreserveSig]
        int Next([MarshalAs(UnmanagedType.IUnknown)] out object? error);
    }
}
