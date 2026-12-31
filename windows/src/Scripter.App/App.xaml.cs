using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Scripter.Core;
using Windows.ApplicationModel.Activation;

namespace Scripter.App;

public static class Program
{
    private const string InstanceKey = "local.scripter.Scripter";

    [STAThread]
    public static int Main(string[] args)
    {
        // Started by an AI assistant: no window, and nothing to do with the one instance that has them.
        if (args.Contains(McpProtocol.Argument))
        {
            McpBridge.Run(Console.OpenStandardInput(), Console.OpenStandardOutput(), AppInfo.Version, McpServer.PipeName, AppSettings.ReadMcpEnabled);
            return 0;
        }
        bool restarted = RestartState.WaitForOld(args);
        WinRT.ComWrappersSupport.InitializeComWrappers();
        bool selfTest = args.Contains("--selftest");
        if (!selfTest)
        {
            // Everything lives in one process, so that the session and the windows know about each other.
            var main = AppInstance.FindOrRegisterForKey(InstanceKey);
            if (!main.IsCurrent)
            {
                var activation = AppInstance.GetCurrent().GetActivatedEventArgs();
                Task.Run(() => main.RedirectActivationToAsync(activation).AsTask()).Wait();
                return 0;
            }
            main.Activated += (_, activated) => App.Queue?.TryEnqueue(() => App.OpenFromActivation(activated));
        }
        ChooseLanguage(selfTest);
        Microsoft.UI.Xaml.Application.Start(start =>
        {
            SynchronizationContext.SetSynchronizationContext(new GuardedContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App(args, restarted);
        });
        Updater.Finish();
        return 0;
    }

    private static void ChooseLanguage(bool selfTest)
    {
        Strings.Use(AppSettings.Current.Language);
        if (selfTest || Strings.Language == Strings.SystemLanguage) return;
        // The controls have texts of their own, such as the tooltip of the new tab button.
        try
        {
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = Strings.Language;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            // They stay in the language of Windows then.
        }
    }
}

public partial class App : Application
{
    private readonly string[] arguments;
    public static DispatcherQueue? Queue { get; private set; }

    private static readonly List<ScriptWindow> Windows = [];
    private static WelcomeWindow? welcome;

    /// <summary>The tab being dragged, for the window it may be dropped on.</summary>
    internal static (object Tab, ScriptWindow Source)? DraggedTab { get; private set; }

    internal static void BeginTabDrag(object tab, ScriptWindow source)
    {
        DraggedTab = (tab, source);
        foreach (var window in Windows.Where(w => !ReferenceEquals(w, source))) window.SetAcceptingTab(true);
    }

    internal static void EndTabDrag()
    {
        if (DraggedTab is not { } dragged) return;
        DraggedTab = null;
        foreach (var window in Windows.Where(w => !ReferenceEquals(w, dragged.Source))) window.SetAcceptingTab(false);
    }

    private readonly bool restarted;

    public App(string[] args, bool restarted)
    {
        this.restarted = restarted;
        arguments = args;
#if DEBUG
        // For checking the dark or the light look without changing the system's setting: the same as its own mode, popups included.
        if (Environment.GetEnvironmentVariable("SCRIPTER_DARK") is "0" or "1") RequestedTheme = Environment.GetEnvironmentVariable("SCRIPTER_DARK") == "1" ? ApplicationTheme.Dark : ApplicationTheme.Light;
        // And for checking the interface in a language without changing the system's.
        if (Environment.GetEnvironmentVariable("SCRIPTER_LANG") is { Length: > 0 } language)
        {
            Strings.Language = language;
            // Dates go with it.
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.DefaultThreadCurrentCulture = new(language == "en" ? "en-US" : language);
        }
#endif
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            WriteCrashLog(e.Exception?.ToString() ?? e.Message);
            // Going on is better than taking the unsaved scripts down with the app.
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) => WriteCrashLog(e.Exception.ToString());
    }

    /// <summary>Runs work that the system calls back later. An error there would end the app at once, unsaved scripts and all,
    /// as it reaches no handler: it goes in the log instead.</summary>
    internal static void Safely(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            WriteCrashLog(e.ToString());
        }
    }

    /// <summary>A crash leaves no message otherwise, as there is no console to write it to.</summary>
    internal static void WriteCrashLog(string text)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Folder);
            File.AppendAllText(Path.Combine(AppSettings.Folder, "crash.log"), DateTime.Now.ToString("s") + System.Environment.NewLine + text + System.Environment.NewLine);
        }
        catch (IOException)
        {
            // Nothing more can be done about a crash that cannot be logged.
        }
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        Queue = DispatcherQueue.GetForCurrentThread();
        if (arguments.Contains("--selftest"))
        {
            int at = Array.IndexOf(arguments, "--selftest");
            SelfTest.Start(at + 1 < arguments.Length ? arguments[at + 1] : "selftest.txt");
            return;
        }
        McpServer.ApplySetting();
        // Once the windows are there, for what it may have to say.
        Queue.TryEnqueue(DispatcherQueuePriority.Low, () => Updater.Start(arguments));
        // Not with RestoreSample: the sample may be among the open ones, with changes in it.
        if (restarted && RestartState.Take() is { } state)
        {
            OpenAgain(state);
            return;
        }
        RestoreSample();
        var files = arguments.Where(a => !a.StartsWith("--", StringComparison.Ordinal)).Where(File.Exists).ToList();
        if (files.Count == 0)
        {
            ShowWelcome();
        }
        else
        {
            foreach (string file in files) OpenFile(file);
        }
    }

    internal static void OpenFromActivation(AppActivationArguments activated)
    {
        string commandLine = activated.Kind == ExtendedActivationKind.Launch && activated.Data is ILaunchActivatedEventArgs launch ? launch.Arguments : "";
        var files = SplitCommandLine(commandLine).Skip(1).Where(File.Exists).ToList();
        foreach (string file in files) OpenFile(file);
        if (files.Count != 0) return;
        var shown = (Window?)WithDocuments.LastOrDefault() ?? welcome;
        if (shown != null) shown.Activate();
        else ShowWelcome();
    }

    [DllImport("shell32.dll", SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW([MarshalAs(UnmanagedType.LPWStr)] string commandLine, out int count);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private static List<string> SplitCommandLine(string commandLine)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(commandLine)) return result;
        IntPtr argv = CommandLineToArgvW(commandLine, out int count);
        if (argv == IntPtr.Zero) return result;
        for (int i = 0; i < count; i++) result.Add(Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!);
        LocalFree(argv);
        return result;
    }

    public static void ShowWelcome()
    {
        welcome = new WelcomeWindow();
        welcome.Closed += (_, _) =>
        {
            welcome = null;
            // Nor does the question about an update keep the app running by itself.
            if (!WithDocuments.Any()) UpdateWindow.CloseOpen();
        };
        welcome.Activate();
    }

    /// <summary>The window last in front, where new documents go.</summary>
    private static ScriptWindow? active;

    internal static void NoteActive(ScriptWindow window)
    {
        active = window;
        byRecency.Remove(window);
        byRecency.Insert(0, window);
    }

    /// <summary>The windows in the order they were last in front.</summary>
    private static readonly List<ScriptWindow> byRecency = [];

    /// <summary>Every open screenplay: those on show, the frontmost first, and then the ones in the background tabs.</summary>
    internal static List<ScriptDocumentView> OpenScripts
    {
        get
        {
            var windows = WithDocuments.OrderBy(w => byRecency.IndexOf(w) is >= 0 and var at ? at : int.MaxValue).ToList();
            return [.. windows.Select(w => w.Current), .. windows.SelectMany(w => w.Documents.Where(d => !ReferenceEquals(d, w.Current)))];
        }
    }

    /// <summary>The windows the user can see. One waiting for a torn out tab does not count.</summary>
    private static IEnumerable<ScriptWindow> WithDocuments => Windows.Where(w => w.Documents.Count > 0);

    /// <summary>The one the user works in, for what comes up over it.</summary>
    internal static Window? FrontWindow => (Window?)Target ?? welcome;

    internal static bool IsDialogOpen => Windows.Any(w => w.IsDialogOpen);

    internal static bool HasUnsaved => WithDocuments.Any(w => w.Documents.Any(d => d.IsDirty));

    private static ScriptWindow? Target => active != null && WithDocuments.Contains(active) ? active : WithDocuments.LastOrDefault();

    public static void NewScript()
    {
        if (Target is { } window)
        {
            window.NewTab();
            window.Activate();
        }
        else
        {
            NewWindow();
        }
    }

    public static void NewWindow() => Show(new ScriptWindow(null));

    /// <summary>A file that is already open only comes to the front; any other opens as a new tab.</summary>
    public static void OpenFile(string path)
    {
        string full = Path.GetFullPath(path);
        foreach (var candidate in Windows)
        {
            var open = candidate.Documents.FirstOrDefault(d => string.Equals(d.FilePath, full, StringComparison.OrdinalIgnoreCase));
            if (open == null) continue;
            candidate.Show(open);
            candidate.Activate();
            return;
        }
        try
        {
            if (Target is { } window)
            {
                window.OpenTab(full);
                window.Activate();
            }
            else
            {
                // First on its own: a window that failed halfway would stay behind unseen, and keep the app running.
                ScreenplayFile.Read(full);
                Show(new ScriptWindow(full));
            }
        }
        // A damaged Final Draft file counts as one that cannot be read.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            if (Target is { } host)
            {
                _ = host.ShowError(Strings.L("A fájl nem nyitható meg"), full + "\n" + e.Message);
                return;
            }
            // Started by opening this very file, there is no window yet to say it in.
            if (welcome == null) ShowWelcome();
            welcome!.ShowError(Strings.L("A fájl nem nyitható meg"), full + "\n" + e.Message);
            return;
        }
        AppSettings.Current.AddRecent(full);
        RecordSession();
    }

    private static void Register(ScriptWindow window)
    {
        Windows.Add(window);
        window.Closed += (_, _) =>
        {
            RecordSession();
            Windows.Remove(window);
            byRecency.Remove(window);
            // Hidden windows left over from tab drags would keep the app running with nothing on the screen.
            if (!WithDocuments.Any())
            {
                foreach (var empty in Windows.ToList()) empty.CloseIfEmpty();
                UpdateWindow.CloseOpen();
            }
        };
    }

    /// <summary>For a tab being dragged out. The tab view moves it under the pointer and shows it.</summary>
    internal static ScriptWindow NewHiddenWindow()
    {
        var window = new ScriptWindow(null, withDocument: false);
        Register(window);
        return window;
    }

    private static void Show(ScriptWindow window)
    {
        Register(window);
        active = window;
        window.Activate();
        // Any document window taking over ends the welcome window for good.
        welcome?.Close();
        RecordSession();
    }

    /// <summary>Which files were open, for "Munkamenet folytatása". Closing the last window leaves
    /// the list alone, so the session can be picked up again after that too.</summary>
    public static void RecordSession()
    {
        var paths = Windows.SelectMany(w => w.Documents).Where(d => d.FilePath != null).Select(d => d.FilePath!).ToList();
        if (paths.Count == 0) return;
        AppSettings.Current.SessionFiles = paths;
        AppSettings.Current.Save();
    }

    public static List<string> SessionFiles => AppSettings.Current.SessionFiles.Where(File.Exists).ToList();

    public static void ResumeSession()
    {
        RestoreSample();
        foreach (string file in SessionFiles) OpenFile(file);
    }

    private static string SamplePath => Path.Combine(Path.GetTempPath(), Strings.L("Minta") + ".fountain");

    private static bool IsOpen(string path) =>
        Windows.SelectMany(w => w.Documents).Any(d => string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>The sample can be edited and saved like any script, but only until it is closed: it is put back at launch and
    /// before a session is resumed. Never under an open tab.</summary>
    private static void RestoreSample(bool create = false)
    {
        string path = SamplePath;
        if (IsOpen(path) || (!create && !File.Exists(path))) return;
        try
        {
            File.WriteAllText(path, SampleScript.Text, new System.Text.UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Opening it says what is wrong, if it matters.
        }
    }

    public static void OpenSample()
    {
        RestoreSample(create: true);
        OpenFile(SamplePath);
    }

    public static IEnumerable<ScriptWindow> OpenWindows => Windows;
}

/// <summary>Where the rest of an async method runs after an await: on the window's thread, as with the system's own context,
/// but an error there goes in the log instead of ending the app, which is what the system would do.</summary>
internal sealed class GuardedContext(DispatcherQueue queue) : SynchronizationContext
{
    public override void Post(SendOrPostCallback callback, object? state) => queue.TryEnqueue(() => App.Safely(() => callback(state)));

    public override void Send(SendOrPostCallback callback, object? state)
    {
        if (queue.HasThreadAccess) callback(state);
        else throw new NotSupportedException("Send to another thread is not supported.");
    }

    public override SynchronizationContext CreateCopy() => new GuardedContext(queue);
}
