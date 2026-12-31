using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Scripter.Setup;

/// <summary>What installing and uninstalling do, without any window. Everything belongs to the current user: the files, the
/// shortcuts and the registry keys alike.</summary>
internal sealed class Installation
{
    private const string ProgId = "Scripter.Fountain";
    private const string PayloadName = "payload.zip";

    /// <summary>Lists what the installer put in its folder. Anything else there is the user's, and is never deleted.</summary>
    private const string ListName = "Uninstall.files";

    /// <summary>Where everything goes unless the user chooses another folder. With a sandbox folder, for trying the installer out, nothing outside of that folder
    /// and a registry key of its own is touched.</summary>
    public string DefaultDestination { get; }
    public string Destination { get; private set; }
    /// <summary>Where it is installed now, if it is. Installing to another folder moves it.</summary>
    private readonly string? previous;
    public string SettingsFolder { get; }
    private readonly string startMenu, desktop, registryRoot;
    private readonly string? sandbox;

    public Installation(string? sandboxFolder)
    {
        sandbox = sandboxFolder;
        if (sandboxFolder == null)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            DefaultDestination = Path.Combine(local, "Programs", "Scripter");
            SettingsFolder = Path.Combine(local, "Scripter");
            startMenu = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
            desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            registryRoot = "Software";
        }
        else
        {
            DefaultDestination = Path.Combine(sandboxFolder, "Programs", "Scripter");
            SettingsFolder = Path.Combine(sandboxFolder, "Settings");
            startMenu = Directory.CreateDirectory(Path.Combine(sandboxFolder, "Start menu")).FullName;
            desktop = Directory.CreateDirectory(Path.Combine(sandboxFolder, "Desktop")).FullName;
            registryRoot = @"Software\Scripter-Setup-Sandbox";
        }
        if (RegisteredLocation is { Length: > 0 } registered && IsInstalledIn(registered)) previous = registered;
        else if (IsInstalledIn(DefaultDestination)) previous = DefaultDestination;
        Destination = previous ?? (HasPayload ? null : RegisteredLocation) ?? DefaultDestination;
    }

    public string Executable => Path.Combine(Destination, "Scripter.exe");
    private string UninstallKey => registryRoot + @"\Microsoft\Windows\CurrentVersion\Uninstall\Scripter";
    private string Classes => registryRoot + @"\Classes";
    private string StartMenuShortcut => Path.Combine(startMenu, "Scripter.lnk");
    private string DesktopShortcut => Path.Combine(desktop, "Scripter.lnk");

    /// <summary>The app's files are packed into the installer; the uninstaller is the same program without them.</summary>
    public static bool HasPayload => Assembly.GetExecutingAssembly().GetManifestResourceNames().Contains(PayloadName);

    public static string Version
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version.ToString(version.Build > 0 ? 3 : 2);
        }
    }

    private static bool IsInstalledIn(string folder) => File.Exists(Path.Combine(folder, "Scripter.exe")) && File.Exists(Path.Combine(folder, "Uninstall.exe"));

    public bool IsInstalled => previous != null;
    public bool HasFileTypes
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey($@"{Classes}\{ProgId}");
            return key != null;
        }
    }

    public bool HasDesktopShortcut => PointsHere(DesktopShortcut);

    /// <summary>Takes another folder. It gets a Scripter folder in it, unless it is one itself: the app never shares a folder with
    /// anything else.</summary>
    /// <returns>Why it cannot go there, or null if it can.</returns>
    public string? Choose(string folder)
    {
        const string unusable = "Ebbe a mappába nem telepíthető. Válassz másikat.";
        string wanted;
        try
        {
            wanted = Path.GetFullPath(folder);
            if (!string.Equals(Path.GetFileName(wanted.TrimEnd('\\')), "Scripter", StringComparison.OrdinalIgnoreCase)) wanted = Path.Combine(wanted, "Scripter");
            wanted = wanted.TrimEnd('\\');
            // The settings are to outlive the app, and an installation cannot move into itself.
            if (IsSame(wanted, SettingsFolder) || IsInside(wanted, SettingsFolder) || IsInside(SettingsFolder, wanted)) return unusable;
            if (previous != null && !IsSame(wanted, previous) && (IsInside(wanted, previous) || IsInside(previous, wanted))) return unusable;
            if (File.Exists(wanted)) return unusable;
            if (Directory.Exists(wanted) && !(previous != null && IsSame(wanted, previous)) && !File.Exists(Path.Combine(wanted, ListName)) && Directory.EnumerateFileSystemEntries(wanted).Any())
                return "Ebben a mappában már vannak fájlok. Válassz másikat.";
            // Told now rather than after unpacking everything.
            string existing = wanted;
            while (!Directory.Exists(existing)) existing = Path.GetDirectoryName(existing) ?? throw new DirectoryNotFoundException(wanted);
            string trial = Path.Combine(existing == wanted ? Path.GetDirectoryName(wanted)! : existing, "Scripter-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(trial);
            Directory.Delete(trial);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return unusable;
        }
        Destination = wanted;
        return null;
    }

    /// <summary>Where the registry says it was installed: the uninstaller only ever removes that folder.</summary>
    public string? RegisteredLocation
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") as string;
        }
    }

    /// <summary>The reason this computer cannot have it, if there is one.</summary>
    public static string? Obstacle
    {
        get
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if (int.TryParse(key?.GetValue("CurrentBuildNumber") as string, out int build) && build < 22000)
                return "A Scripterhez Windows 11 szükséges.";
#if ARM64_PAYLOAD
            if (RuntimeInformation.OSArchitecture != Architecture.Arm64) return "Ez a telepítő ARM processzoros gépekhez készült.";
#endif
            return null;
        }
    }

    /// <summary>The installed copy only: one running from elsewhere is in nobody's way.</summary>
    public bool IsRunning => Running.Length != 0;

    /// <summary>Only AI assistants keep it running, by copies without a window, which there is no other way to close.</summary>
    public bool IsRunningForAssistants => Running is { Length: > 0 } running && running.All(process => process.MainWindowHandle == IntPtr.Zero);

    private Process[] Running => Process.GetProcessesByName("Scripter").Where(process =>
    {
        try
        {
            string program = process.MainModule.FileName;
            return IsInside(program, Destination) || (previous != null && IsInside(program, previous));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // Another user's, or it has just ended.
            return false;
        }
    }).ToArray();

    private static bool IsInside(string path, string folder) =>
        Path.GetFullPath(path).StartsWith(Path.GetFullPath(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    private static bool IsSame(string one, string other) =>
        string.Equals(Path.GetFullPath(one).TrimEnd('\\'), Path.GetFullPath(other).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    // MARK: Install

    /// <param name="progress">From 0 to 1.</param>
    public void Install(bool desktopShortcut, bool fileTypes, Action<double> progress)
    {
        // Unpacked beside the old version, which is only replaced once the new one is complete.
        string fresh = Destination + NewSuffix, old = Destination + OldSuffix;
        bool hadShortcut = HasDesktopShortcut;
        Patiently(() => DeleteFolder(fresh));
        Patiently(() => DeleteFolder(old));
        try
        {
            Unpack(fresh, _ => true, progress);
            File.WriteAllLines(Path.Combine(fresh, ListName), FilesIn(fresh));
            // Whatever the user keeps in the folder stays in it.
            foreach (string file in ForeignFiles(Destination))
            {
                string copy = Path.Combine(fresh, file);
                if (File.Exists(copy)) copy += ".old";
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(Path.Combine(Destination, file), copy);
            }
            if (Directory.Exists(Destination)) Move(Destination, old);
            try
            {
                Move(fresh, Destination);
            }
            catch
            {
                if (Directory.Exists(old)) Move(old, Destination);
                throw;
            }
        }
        catch
        {
            TryDeleteFolder(fresh);
            throw;
        }
        TryDeleteFolder(old);

        CreateShortcut(StartMenuShortcut);
        if (desktopShortcut) CreateShortcut(DesktopShortcut);
        else if (hadShortcut) File.Delete(DesktopShortcut);
        if (fileTypes) RegisterFileTypes();
        RegisterUninstaller();
        // Moved from another folder: nothing leads there any more.
        if (previous != null && !IsSame(previous, Destination)) DeleteOwnFiles(previous, _ => { });
        NotifyShell();
        progress(1);
    }

    // Unlike any name the user might have given to a folder of their own.
    private const string NewSuffix = ".setup-new", OldSuffix = ".setup-old";

    private static List<string> FilesIn(string folder) => !Directory.Exists(folder) ? [] :
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => f.Substring(folder.Length).TrimStart('\\')).ToList();

    /// <summary>The files the installer did not put there. The first versions made no list, but they only knew the default folder.</summary>
    private List<string> ForeignFiles(string folder, string? inNow = null)
    {
        var files = FilesIn(inNow ?? folder);
        string list = Path.Combine(inNow ?? folder, ListName);
        if (!File.Exists(list)) return IsSame(folder, DefaultDestination) ? [] : files;
        var own = new HashSet<string>(File.ReadAllLines(list), StringComparer.OrdinalIgnoreCase) { ListName };
        return files.Where(f => !own.Contains(f)).ToList();
    }

    private static void Unpack(string folder, Func<string, bool> wanted, Action<double> progress)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadName)
            ?? throw new InvalidOperationException(PayloadName);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entries = zip.Entries.Where(e => e.Name.Length != 0 && wanted(e.FullName.Replace('\\', '/'))).ToList();
        double total = Math.Max(1, entries.Sum(e => e.Length)), done = 0;
        foreach (var entry in entries)
        {
            string path = Path.GetFullPath(Path.Combine(folder, entry.FullName));
            if (!IsInside(path, folder)) throw new InvalidDataException(entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var source = entry.Open())
            using (var target = File.Create(path)) source.CopyTo(target);
            File.SetLastWriteTime(path, entry.LastWriteTime.LocalDateTime);
            done += entry.Length;
            // The last of it is for the shortcuts and the registry.
            progress(done / total * 0.97);
        }
    }

    /// <summary>The license texts, to be read before installing.</summary>
    public static string UnpackLicenses()
    {
        string folder = Path.Combine(Path.GetTempPath(), "Scripter-Licenses");
        Unpack(folder, name => name.StartsWith("Licenses/", StringComparison.OrdinalIgnoreCase), _ => { });
        return Path.Combine(folder, "Licenses");
    }

    private void CreateShortcut(string path)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link = shell.CreateShortcut(path);
        link.TargetPath = Executable;
        link.WorkingDirectory = Destination;
        link.IconLocation = Executable + ",0";
        link.Save();
    }

    private bool PointsHere(string shortcut)
    {
        if (!File.Exists(shortcut)) return false;
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            string target = (string)shell.CreateShortcut(shortcut).TargetPath;
            return IsSame(target, Executable) || (previous != null && IsSame(target, Path.Combine(previous, "Scripter.exe")));
        }
        catch (Exception e) when (e is COMException or ArgumentException)
        {
            return false;
        }
    }

    private static void SetValue(string key, string name, object value)
    {
        using var opened = Registry.CurrentUser.CreateSubKey(key);
        opened.SetValue(name, value);
    }

    /// <summary>.fountain opens in Scripter, unless another program has it already. The rest is only offered under "Open with":
    /// Notepad and Final Draft stay the defaults of their files.</summary>
    private void RegisterFileTypes()
    {
        string open = $"\"{Executable}\" \"%1\"";
        SetValue($@"{Classes}\{ProgId}", "", "Fountain Screenplay");
        SetValue($@"{Classes}\{ProgId}\DefaultIcon", "", Executable + ",0");
        SetValue($@"{Classes}\{ProgId}\shell\open\command", "", open);
        using (var fountain = Registry.CurrentUser.CreateSubKey($@"{Classes}\.fountain"))
        {
            if (string.IsNullOrEmpty(fountain.GetValue("") as string)) fountain.SetValue("", ProgId);
        }
        SetValue($@"{Classes}\Applications\Scripter.exe\shell\open\command", "", open);
        foreach (string extension in Extensions)
        {
            SetValue($@"{Classes}\{extension}\OpenWithProgids", ProgId, "");
            SetValue($@"{Classes}\Applications\Scripter.exe\SupportedTypes", extension, "");
        }
    }

    private static readonly string[] Extensions = [".fountain", ".txt", ".fdx"];

    /// <summary>The entry in Settings » Apps, whose Uninstall starts the program given here.</summary>
    private void RegisterUninstaller()
    {
        string uninstaller = $"\"{Path.Combine(Destination, "Uninstall.exe")}\"" + (sandbox == null ? "" : $" --sandbox \"{sandbox}\"");
        long size = new DirectoryInfo(Destination).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        // Made anew rather than written over: an entry of an earlier version once kept its old uninstall command.
        Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Scripter");
        key.SetValue("DisplayIcon", Executable + ",0");
        key.SetValue("DisplayVersion", Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
        key.SetValue("Publisher", "Koncz Olivér");
        key.SetValue("URLInfoAbout", "https://konczoliver.com");
        key.SetValue("InstallLocation", Destination);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture));
        key.SetValue("EstimatedSize", (int)(size / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("UninstallString", uninstaller);
        key.SetValue("QuietUninstallString", uninstaller + " --quiet");
        key.Flush();
        using var written = Registry.CurrentUser.OpenSubKey(UninstallKey);
        if (written?.GetValue("UninstallString") as string != uninstaller) throw new IOException("UninstallString");
    }

    // MARK: Uninstall

    /// <summary>Screenplays are nowhere near, and the settings stay unless asked for.</summary>
    public void Uninstall(bool settingsToo, Action<double> progress)
    {
        if (RegisteredLocation is not { } registered || !IsSame(registered, Destination))
            throw new InvalidOperationException(Texts.L("Ez a Scripter nem a telepítővel került a gépre."));

        // The shortcuts first, while what they point to can still be told.
        foreach (string shortcut in new[] { StartMenuShortcut, DesktopShortcut })
        {
            if (PointsHere(shortcut)) File.Delete(shortcut);
        }
        DeleteOwnFiles(Destination, progress);

        foreach (string key in new[] { $@"{Classes}\{ProgId}", $@"{Classes}\Applications\Scripter.exe", UninstallKey })
            Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        foreach (string extension in Extensions)
        {
            using var progIds = Registry.CurrentUser.OpenSubKey($@"{Classes}\{extension}\OpenWithProgids", writable: true);
            progIds?.DeleteValue(ProgId, throwOnMissingValue: false);
        }
        // .fountain goes back to having no default, but only if the default was this app.
        bool isDefault;
        using (var fountain = Registry.CurrentUser.OpenSubKey($@"{Classes}\.fountain")) isDefault = fountain?.GetValue("") as string == ProgId;
        if (isDefault) Registry.CurrentUser.DeleteSubKeyTree($@"{Classes}\.fountain", throwOnMissingSubKey: false);

        if (settingsToo) DeleteFolder(SettingsFolder);
        if (sandbox != null) Registry.CurrentUser.DeleteSubKeyTree(registryRoot, throwOnMissingSubKey: false);
        NotifyShell();
        progress(1);
    }

    /// <summary>What the installer put in the folder, and the folder itself if nothing else is in it.</summary>
    private void DeleteOwnFiles(string folder, Action<double> progress)
    {
        if (!Directory.Exists(folder)) return;
        // Moved away in one step: if a file is in use, nothing has been lost yet.
        string old = folder + OldSuffix;
        Patiently(() => DeleteFolder(old));
        Move(folder, old);
        // The user's own files go back first.
        foreach (string file in ForeignFiles(folder, inNow: old))
        {
            string back = Path.Combine(folder, file);
            Directory.CreateDirectory(Path.GetDirectoryName(back)!);
            File.Move(Path.Combine(old, file), back);
        }
        var files = Directory.GetFiles(old, "*", SearchOption.AllDirectories);
        for (int i = 0; i < files.Length; i++)
        {
            // What will not go now gets another chance below.
            try
            {
                File.SetAttributes(files[i], FileAttributes.Normal);
                File.Delete(files[i]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            progress((i + 1) / (double)files.Length * 0.95);
        }
        // The uninstaller that started this copy may still be waiting for it. Its file cannot be deleted then, but it can be
        // moved, to where this copy is and is cleared away afterwards.
        string starter = Path.Combine(old, "Uninstall.exe");
        if (File.Exists(starter) && CopyFolder is { } copyFolder)
        {
            try
            {
                File.Move(starter, Path.Combine(copyFolder, "Starter.exe"));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        TryDeleteFolder(old);
    }

    /// <summary>A running program cannot delete its own file, so the uninstaller goes on from a copy among the temporary files.</summary>
    public int ContinueFromCopy(IEnumerable<string> arguments, bool wait)
    {
        string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "Scripter-Uninstall-" + Guid.NewGuid().ToString("N").Substring(0, 8))).FullName;
        string copy = Path.Combine(folder, "Uninstall.exe");
        File.Copy(Assembly.GetExecutingAssembly().Location, copy);
        string line = string.Join(" ", arguments.Concat(new[] { "--copy" }).Select(a => a.Contains(" ") ? $"\"{a}\"" : a));
        // Not from within the folder that is about to go.
        var process = Process.Start(new ProcessStartInfo(copy, line) { UseShellExecute = false, WorkingDirectory = folder });
        if (!wait || process == null) return 0;
        process.WaitForExit();
        return process.ExitCode;
    }

    /// <summary>The temporary folder this copy of the uninstaller runs from, if it is one.</summary>
    private static string? CopyFolder
    {
        get
        {
            string folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
            return Path.GetFileName(folder).StartsWith("Scripter-Uninstall-", StringComparison.Ordinal) ? folder : null;
        }
    }

    /// <summary>The copy cannot delete itself either: a command that outlives it does.</summary>
    public static void DeleteCopy()
    {
        if (CopyFolder is not { } folder) return;
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping -n 3 127.0.0.1 >nul & rd /s /q \"{folder}\"")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetTempPath(),
        });
    }

    // MARK: Helpers

    private static void DeleteFolder(string folder)
    {
        if (!Directory.Exists(folder)) return;
        foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories)) File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(folder, recursive: true);
    }

    private static void TryDeleteFolder(string folder)
    {
        try
        {
            Patiently(() => DeleteFolder(folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Something still holds on to it; the next installation clears it away.
        }
    }

    private static void Move(string from, string to) => Patiently(() => Directory.Move(from, to));

    /// <summary>A program that has just been closed, or a virus scanner, can keep a file busy for a few moments more.</summary>
    private static void Patiently(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (attempt < 10 && (e is IOException || e is UnauthorizedAccessException))
            {
                System.Threading.Thread.Sleep(500);
            }
        }
    }

    /// <summary>Tells Explorer that the file types have changed.</summary>
    private static void NotifyShell() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
