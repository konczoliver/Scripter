using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;

namespace Scripter.Setup;

/// <summary>Scripter-Setup.exe and Uninstall.exe. Options: --quiet works without a window, with the choices the window would
/// offer; --folder folder installs there; --sandbox folder keeps to that folder and a registry key of its own, for trying it out; --copy marks the uninstaller's
/// copy among the temporary files. Exit codes: 0 done, 1 failed, 2 Scripter is running.</summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] arguments)
    {
        int at = Array.IndexOf(arguments, "--sandbox");
        var installation = new Installation(at >= 0 && at + 1 < arguments.Length ? Path.GetFullPath(arguments[at + 1]) : null);
        bool quiet = arguments.Contains("--quiet"), isCopy = arguments.Contains("--copy");
        if (!Installation.HasPayload && !isCopy)
        {
            // Only the installed one has something to remove; a copy from elsewhere says so in its window.
            return installation.ContinueFromCopy(arguments, wait: quiet);
        }
        try
        {
            int folder = Array.IndexOf(arguments, "--folder");
            if (Installation.HasPayload && folder >= 0 && folder + 1 < arguments.Length && installation.Choose(arguments[folder + 1]) is { } problem)
            {
                if (!quiet) MessageBox.Show(Texts.L(problem), "Scripter");
                return 1;
            }
            if (quiet) return RunQuietly(installation);
            var app = new Application();
            app.Run(new SetupWindow(installation));
            return 0;
        }
        finally
        {
            if (isCopy) Installation.DeleteCopy();
        }
    }

    private static int RunQuietly(Installation installation)
    {
        if (Installation.HasPayload && Installation.Obstacle != null) return 1;
        if (installation.IsRunning) return 2;
        try
        {
            if (Installation.HasPayload) installation.Install(installation.HasDesktopShortcut, fileTypes: true, _ => { });
            else installation.Uninstall(settingsToo: false, _ => { });
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }
}

/// <summary>The texts in the language of Windows, as in the app: English where there is no translation.</summary>
internal static class Texts
{
    private static readonly Dictionary<string, string> Table = Load();

    public static string L(string key) => Table.TryGetValue(key, out string text) ? text : key;

    private static Dictionary<string, string> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("setup-strings.txt")!;
        using var reader = new StreamReader(stream);
        var rows = reader.ReadToEnd().Split('\n').Where(l => l.Trim().Length != 0).Select(l => l.TrimEnd('\r').Split('|')).ToList();
        int column = Array.IndexOf(rows[0], Language());
        return rows.Skip(1).ToDictionary(r => r[0], r => r[column]);
    }

    private static string Language()
    {
        // For checking a translation without changing the language of Windows.
        if (Environment.GetEnvironmentVariable("SCRIPTER_LANG") is { Length: > 0 } wanted) return wanted;
        string two = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        return two switch
        {
            "pt" => "pt-BR",
            "zh" => "zh-Hans",
            "hu" or "en" or "de" or "fr" or "es" or "it" or "pl" or "ru" or "ja" or "ko" => two,
            _ => "en",
        };
    }
}
