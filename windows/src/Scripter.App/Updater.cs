using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using Scripter.Core;

namespace Scripter.App;

/// <summary>The app's own updater: it asks GitHub for the latest release, downloads the installer in it and checks it, then hands
/// over to it and quits. The installer puts the new version in the place of the old one and starts it. What it is doing shows on
/// the Updates tab of the settings. Checking by itself, it asks before installing: see UpdateWindow.</summary>
internal static class Updater
{
    internal enum Step
    {
        Idle, Checking, UpToDate, Downloading, Installing,
        /// <summary>The app is asking about a screenplay that has not been saved.</summary>
        WaitingForSave,
        /// <summary>Downloaded, and waiting for the user's word: found by the app itself, or the user kept a screenplay open.</summary>
        Ready,
        Failed,
    }

    /// <param name="Problem">Why it failed, or why what is ready could not be installed yet.</param>
    internal sealed record State(Step Step, AppVersion? Version = null, double Progress = 0, UpdateProblem? Problem = null);

    /// <summary>The installer's switch: it waits for the process given after it to end, installs, and starts the app again.</summary>
    private const string InstallerSwitch = "--update";
    /// <summary>How the installer tells the app it starts that the old version is still there.</summary>
    private const string FailedArgument = "--update-failed", InUseArgument = "--update-in-use";

    public static State Current { get; private set; } = new(Step.Idle);
    public static event Action? Changed;

    private static AppSettings Settings => AppSettings.Current;
    private static readonly AppVersion Own = AppVersion.Parse(AppInfo.Version)!;
    private static string Folder => Path.Combine(AppSettings.Folder, "Update");

    private static DispatcherQueueTimer? timer;
    private static CancellationTokenSource? work;
    private static bool askedByUser;
    private static (UpdateOffer Offer, string File)? downloaded;
    private static bool handedOver;

#if DEBUG
    // For trying it out with a release of its own, installed in a sandbox (see the installer's --sandbox).
    private static readonly string Feed = Environment.GetEnvironmentVariable("SCRIPTER_UPDATE_FEED") ?? UpdateOffer.Feed;
    private static readonly string Downloads = Environment.GetEnvironmentVariable("SCRIPTER_UPDATE_DOWNLOADS") ?? UpdateOffer.Downloads;
    private static readonly string? Sandbox = Environment.GetEnvironmentVariable("SCRIPTER_UPDATE_SANDBOX");
    private static bool ChecksByItself => Environment.GetEnvironmentVariable("SCRIPTER_UPDATE_FEED") != null;
#else
    private const string Feed = UpdateOffer.Feed, Downloads = UpdateOffer.Downloads;
    private const string? Sandbox = null;
    private const bool ChecksByItself = true;
#endif

    public static bool IsBusy => Current.Step is Step.Checking or Step.Downloading or Step.Installing or Step.WaitingForSave;

    private static void Set(State state)
    {
        if (state == Current) return;
        Current = state;
        Changed?.Invoke();
    }

    public static string Message(UpdateProblem problem) => Strings.L(problem switch
    {
        UpdateProblem.Unreachable => "Nem sikerült elérni a GitHubot. Próbáld újra később.",
        UpdateProblem.Damaged => "A letöltött fájl hibás, ezért nem lett telepítve.",
        UpdateProblem.CannotReplace => "A Scripter innen nem tudja frissíteni magát. Telepítsd a telepítőjével, és indítsd onnan.",
        UpdateProblem.InUse => "Egy MI-asszisztens most a Scriptert használja. Zárd be az asszisztenst, és próbáld újra.",
        _ => "A telepítés nem sikerült.",
    });

    // MARK: Checking

    /// <summary>Called once, when the app starts.</summary>
    public static void Start(string[] arguments)
    {
        _ = Task.Run(() => DeleteLeftovers(Folder));
        if (arguments.Contains(FailedArgument) || arguments.Contains(InUseArgument))
        {
            Set(new(Step.Failed, Problem: arguments.Contains(InUseArgument) ? UpdateProblem.InUse : UpdateProblem.NotInstalled));
            SettingsWindow.OpenUpdates();
        }
        if (!ChecksByItself) return;
        timer = App.Queue!.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(3);
        timer.Tick += (_, _) =>
        {
            timer.Interval = TimeSpan.FromHours(1);
            CheckIfDue();
        };
        timer.Start();
    }

    public static void CheckIfDue()
    {
        if (ChecksByItself && Settings.UpdateFrequency.IsDue(Settings.UpdateLastCheck, DateTimeOffset.Now)) _ = CheckAsync(byUser: false);
    }

    /// <summary>By itself, the app only speaks up if there is a new version, and only installs it when told to. Asked by the user,
    /// it always answers, and goes all the way.</summary>
    public static async Task CheckAsync(bool byUser)
    {
        if (IsBusy || downloaded != null) return;
        if (byUser)
        {
            askedByUser = true;
            Set(new(Step.Checking));
        }
        // One it has just begun by itself: that becomes the user's.
        if (work != null) return;
        askedByUser = byUser;
        using var cancel = work = new CancellationTokenSource();
        try
        {
            using var client = new UpdateClient();
            var offer = UpdateOffer.Find(await client.LatestAsync(Feed, cancel.Token), Own, RuntimeInformation.ProcessArchitecture == Architecture.Arm64, Downloads);
            Settings.UpdateLastCheck = DateTimeOffset.Now;
            Settings.Save();
            if (offer == null)
            {
                if (askedByUser || Current.Step != Step.Idle) Set(new(Step.UpToDate));
                return;
            }
            await GetAsync(client, offer, cancel.Token);
        }
        catch (OperationCanceledException)
        {
            Set(new(Step.Idle));
        }
        catch (Exception e) when (e is UpdateException or IOException or UnauthorizedAccessException)
        {
            if (askedByUser || Current.Step != Step.Idle) Set(new(Step.Failed, Problem: e is UpdateException known ? known.Problem : UpdateProblem.NotInstalled));
        }
        finally
        {
            work = null;
        }
        if (downloaded is not { } ready) return;
        if (askedByUser)
        {
            await InstallAsync();
        }
        else
        {
            Set(new(Step.Ready, ready.Offer.Version));
            UpdateWindow.Ask(ready.Offer.Version);
        }
    }

    public static void Cancel()
    {
        if (Current.Step == Step.Downloading) work?.Cancel();
    }

    private static async Task GetAsync(UpdateClient client, UpdateOffer offer, CancellationToken cancel)
    {
        if (!CanReplace)
        {
            // There is a new version, but the user has to do something for it.
            if (!askedByUser) UpdateWindow.Ask(offer.Version, UpdateProblem.CannotReplace);
            Set(new(Step.Failed, Problem: UpdateProblem.CannotReplace));
            return;
        }
        Set(new(Step.Downloading, offer.Version));
        string folder = Directory.CreateDirectory(Path.Combine(Folder, Guid.NewGuid().ToString("N"))).FullName;
        string file = Path.Combine(folder, "Scripter-Setup.exe");
        try
        {
            var queue = App.Queue!;
            int shown = 0;
            await Task.Run(() => client.DownloadAsync(offer, file, done =>
            {
                int percent = (int)(done * 100);
                if (percent == shown) return;
                shown = percent;
                queue.TryEnqueue(() =>
                {
                    if (Current.Step == Step.Downloading && !cancel.IsCancellationRequested) Set(new(Step.Downloading, offer.Version, percent / 100.0));
                });
            }, cancel), cancel);
            cancel.ThrowIfCancellationRequested();
            downloaded = (offer, file);
        }
        catch
        {
            DeleteLeftovers(folder);
            throw;
        }
    }

    // MARK: Installing

    /// <summary>Only the copy the installer put here, whose folder it has written down: the one in dist, or one copied by hand, is
    /// not what it would replace.</summary>
    private static bool CanReplace
    {
        get
        {
            string root = Sandbox == null ? "Software" : @"Software\Scripter-Setup-Sandbox";
            using var key = Registry.CurrentUser.OpenSubKey(root + @"\Microsoft\Windows\CurrentVersion\Uninstall\Scripter");
            return key?.GetValue("InstallLocation") is string installed && installed.Length > 0
                && string.Equals(Trimmed(installed), Trimmed(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string Trimmed(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>The copies AI assistants keep running, which would be in the installer's way. They are the user's to close.</summary>
    private static bool IsInUse
    {
        get
        {
            bool found = false;
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath)))
            {
                using (process)
                {
                    try
                    {
                        found |= process.Id != Environment.ProcessId && string.Equals(process.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
                    }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                    {
                        // Another user's, or it has just ended.
                    }
                }
            }
            return found;
        }
    }

    /// <summary>Asks about every unsaved screenplay, then leaves the rest to the installer.</summary>
    public static async Task InstallAsync()
    {
        if (downloaded is not { } ready || IsBusy && Current.Step != Step.Downloading && Current.Step != Step.Checking) return;
        var version = ready.Offer.Version;
        UpdateWindow.CloseOpen();
        Set(new(Step.Installing, version));
        // An open dialog holds what has not been stored yet, and there can only be one at a time.
        while (App.IsDialogOpen) await Task.Delay(300);
        if (await Task.Run(() => IsInUse))
        {
            Set(new(Step.Ready, version, Problem: UpdateProblem.InUse));
            return;
        }
        if (!await Task.Run(() => UpdateClient.IsIntact(ready.File, ready.Offer)))
        {
            Discard();
            Set(new(Step.Failed, Problem: UpdateProblem.Damaged));
            return;
        }
        if (App.HasUnsaved) Set(new(Step.WaitingForSave, version));
        handedOver = await App.RestartAsync(() => Set(new(Step.Installing, version)), () => StartInstaller(ready.File));
        // Still here: the user chose Cancel at one of the screenplays, or the installer did not start.
        if (!handedOver) Set(new(Step.Ready, version));
    }

    private static Process? StartInstaller(string file)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() };
        start.ArgumentList.Add(InstallerSwitch);
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        if (Sandbox != null)
        {
            start.ArgumentList.Add("--sandbox");
            start.ArgumentList.Add(Sandbox);
        }
        return Process.Start(start);
    }

    /// <summary>The last thing before the app is gone. An update the user has not agreed to is thrown away.</summary>
    public static void Finish()
    {
        work?.Cancel();
        if (!handedOver) Discard();
    }

    private static void Discard()
    {
        if (downloaded is not { } ready) return;
        downloaded = null;
        DeleteLeftovers(Path.GetDirectoryName(ready.File)!);
    }

    /// <summary>The installer that has just started this copy may not be gone yet.</summary>
    private static void DeleteLeftovers(string folder)
    {
        // Not one that this copy makes meanwhile.
        List<string> old;
        try
        {
            if (!Directory.Exists(folder)) return;
            old = folder == Folder ? [.. Directory.GetDirectories(folder)] : [folder];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        foreach (string each in old)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try
                {
                    Directory.Delete(each, recursive: true);
                    break;
                }
                catch (DirectoryNotFoundException)
                {
                    break;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(500);
                }
            }
        }
        try
        {
            Directory.Delete(Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Something is still in it, and the next start clears it away.
        }
    }
}
