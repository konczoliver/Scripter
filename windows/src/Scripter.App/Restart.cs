using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Dispatching;
using Scripter.Core;

namespace Scripter.App;

/// <summary>What was open when the app restarted itself, for the copy that takes over: every window with its tabs, in place.</summary>
internal sealed class RestartState
{
    internal sealed record Tab(string? Path, int Caret, double Offset);
    internal sealed record Place(int X, int Y, int Width, int Height, bool Maximized);
    internal sealed record WindowState(Place Place, List<Tab> Tabs, int Selected);

    /// <summary>The one at the back first, so that the last to open is in front.</summary>
    public List<WindowState> Windows { get; set; } = [];

    private const string Argument = "--restarted=";
    private static string FilePath => Path.Combine(AppSettings.Folder, "restart.json");

    /// <summary>The new copy waits for the old one to be gone: until then that is the one instance, and the settings are its.</summary>
    internal static bool WaitForOld(string[] args)
    {
        string? given = args.FirstOrDefault(a => a.StartsWith(Argument, StringComparison.Ordinal));
        if (given == null || !int.TryParse(given[Argument.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out int id)) return false;
        try
        {
            using var old = Process.GetProcessById(id);
            old.WaitForExit(15_000);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // Gone already.
        }
        return true;
    }

    internal static RestartState? Take()
    {
        try
        {
            string text = File.ReadAllText(FilePath);
            File.Delete(FilePath);
            return JsonSerializer.Deserialize<RestartState>(text);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Starts the copy that takes over, or the installer that will start it. Null if it went well, and what went wrong
    /// otherwise.</summary>
    internal string? Start(Func<Process?>? installer)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
            using var next = installer != null ? installer() : Process.Start(new ProcessStartInfo(Environment.ProcessPath!, Argument + Environment.ProcessId.ToString(CultureInfo.InvariantCulture)) { UseShellExecute = false });
            // It may come to the front, as this copy would have.
            if (next != null) AllowSetForegroundWindow(next.Id);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception or InvalidOperationException)
        {
            return e.Message;
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int process);
}

public partial class App
{
    private static bool restarting;

    /// <summary>Closes everything and opens it again, after asking about the unsaved changes. Nothing happens, and `before` does
    /// not run either, if the user cancels one of those questions.</summary>
    /// <param name="installer">Starts what replaces the app on the way, and then starts it again.</param>
    /// <returns>Whether this copy is on its way out.</returns>
    internal static async Task<bool> RestartAsync(Action before, Func<Process?>? installer = null)
    {
        if (restarting) return false;
        restarting = true;
        try
        {
            var letGo = new HashSet<ScriptDocumentView>();
            // Again from the start after every question: the other windows can be typed in meanwhile.
            while (WithDocuments.SelectMany(w => w.Documents.Select(d => (Window: w, Document: d))).FirstOrDefault(p => p.Document.IsDirty && !letGo.Contains(p.Document))
                is { Document: { } document, Window: { } window })
            {
                window.Activate();
                window.Show(document);
                if (!await window.ConfirmCloseAsync(document)) return false;
                if (document.IsDirty) letGo.Add(document);
            }
            var state = new RestartState
            {
                Windows = [.. WithDocuments.OrderByDescending(w => byRecency.IndexOf(w) is >= 0 and var at ? at : int.MaxValue).Select(w => w.StateForRestart())],
            };
            before();
            if (state.Start(installer) is { } error)
            {
                if (Target is { } host) await host.ShowError(Strings.L("A Scripter nem tudott újraindulni"), error);
                else welcome?.ShowError(Strings.L("A Scripter nem tudott újraindulni"), error);
                return false;
            }
            foreach (var window in Windows.ToList()) window.CloseWithoutAsking();
            welcome?.Close();
            SettingsWindow.CloseOpen();
            HelpWindow.CloseOpen();
            UpdateWindow.CloseOpen();
            return true;
        }
        finally
        {
            restarting = false;
        }
    }

    private static void OpenAgain(RestartState state)
    {
        var unreadable = new List<string>();
        foreach (var saved in state.Windows)
        {
            ScriptWindow? window = null;
            ScriptDocumentView? selected = null;
            for (int i = 0; i < saved.Tabs.Count; i++)
            {
                var tab = saved.Tabs[i];
                try
                {
                    // First on its own, as in OpenFile.
                    if (tab.Path != null) ScreenplayFile.Read(tab.Path);
                    if (window == null) Show(window = new ScriptWindow(tab.Path));
                    else if (tab.Path != null) window.OpenTab(tab.Path);
                    else window.NewTab();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    unreadable.Add(tab.Path!);
                    continue;
                }
                var document = window.Documents[^1];
                document.EditorView.RestorePlace(tab.Caret, tab.Offset);
                if (i == saved.Selected) selected = document;
            }
            if (window == null) continue;
            if (selected != null) window.Show(selected);
            window.Put(saved.Place);
        }
        if (Windows.Count == 0) ShowWelcome();
        RecordSession();
        // This says what is wrong with them, once there is a window to say it in.
        if (unreadable.Count > 0) Queue!.TryEnqueue(DispatcherQueuePriority.Low, () => unreadable.ForEach(OpenFile));
    }
}
