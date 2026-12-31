using System.Text.Json;
using System.Text.Json.Serialization;
using Scripter.Core;

namespace Scripter.App;

/// <summary>What the macOS app keeps in UserDefaults. A plain file, as an unpackaged app has no package settings.</summary>
public sealed class AppSettings
{
    public string EditorTheme { get; set; } = Core.EditorTheme.Classic.Id;
    public string PageFormat { get; set; } = Core.PageFormat.A4.Name;
    [JsonConverter(typeof(JsonStringEnumConverter<PageNumbering>))]
    public PageNumbering PageNumbering { get; set; } = PageNumbering.FromSecond;
    /// <summary>The document's name at the top of the printed pages.</summary>
    public bool PrintHeader { get; set; }
    public bool FocusMode { get; set; }
    public double EditorFontSize { get; set; } = 14;
    /// <summary>Whether AI assistants may use the app. Off until the user turns it on.</summary>
    public bool McpEnabled { get; set; }
    /// <summary>The code of the interface's language, or empty to follow Windows. Read when the app starts.</summary>
    public string Language { get; set; } = "";
    /// <summary>How often the app looks for a new version of itself.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<UpdateFrequency>))]
    public UpdateFrequency UpdateFrequency { get; set; } = UpdateFrequency.Daily;
    public DateTimeOffset? UpdateLastCheck { get; set; }
    /// <summary>The tab of the settings window that was open last.</summary>
    public string SettingsTab { get; set; } = "";
    public double SidebarWidth { get; set; } = 270;
    public bool SidebarVisible { get; set; } = true;
    public List<string> RecentFiles { get; set; } = [];
    public List<string> SessionFiles { get; set; } = [];

#if DEBUG
    // A development build must not touch the settings of the installed app.
    private const string FolderName = "Scripter-Debug";
#else
    private const string FolderName = "Scripter";
#endif
    internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);
    /// <summary>The self-test changes settings to check what they do, and that must stay out of the real ones.</summary>
    private static bool Transient => Environment.GetCommandLineArgs().Contains("--selftest");
    private static string FilePath => Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static AppSettings Current { get; } = Load();

    /// <summary>Another window changed the theme, the page size, the text size, focus mode or what goes on a printed page.</summary>
    public static event Action? Changed;

    public static void NotifyChanged()
    {
        Current.Save();
        Changed?.Invoke();
    }

    /// <summary>For the copies the assistants start: as it is in the file now, whatever it was when they started. They only
    /// ever read the file, and never keep the app from writing it.</summary>
    internal static bool ReadMcpEnabled()
    {
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (!File.Exists(FilePath)) return false;
                using var file = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return JsonSerializer.Deserialize<AppSettings>(file)?.McpEnabled ?? false;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                // The app may be writing it just now.
                Thread.Sleep(50);
            }
        }
        return false;
    }

    private static AppSettings Load()
    {
        if (Transient) return new AppSettings();
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            // Settings are not worth refusing to start over.
        }
        return new AppSettings();
    }

    public void Save()
    {
        if (Transient) return;
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next change tries again.
        }
    }

    /// <summary>The list of files is emptied; the files stay.</summary>
    public void ClearRecents()
    {
        RecentFiles.Clear();
        Save();
        RecentsCleared?.Invoke();
    }

    public static event Action? RecentsCleared;

    public void AddRecent(string path)
    {
        // The sample lives among the temporary files and would soon be a dead entry.
        if (path.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)) return;
        RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, path);
        if (RecentFiles.Count > 20) RecentFiles.RemoveRange(20, RecentFiles.Count - 20);
        Save();
    }
}
