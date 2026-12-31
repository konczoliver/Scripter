using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using static Scripter.Setup.Texts;

namespace Scripter.Setup;

/// <summary>The one window of the installer and the uninstaller: the app's icon, what is going to happen, and a button for it.
/// In the black and white of the app's Classic theme, light or dark as Windows is.</summary>
public partial class SetupWindow : Window
{
    private readonly Installation installation;
    private readonly bool installs = Installation.HasPayload;
    private Action? mainAction;
    private bool working;

    internal SetupWindow(Installation installation)
    {
        this.installation = installation;
        ApplyColors();
        InitializeComponent();
        Title = Caption.Text = L(installs ? "Scripter telepítő" : "Scripter eltávolító");
        VersionText.Text = L("Verzió") + " " + Installation.Version;
        CloseBox.Click += (_, _) => Close();
        OtherAction.Click += (_, _) => Close();
        MainAction.Click += (_, _) => mainAction?.Invoke();
        TermsText.Text = L("A telepítéssel elfogadod a licencfeltételeket.");
        TermsLink.Content = L("A licencek szövege");
        TermsLink.Click += (_, _) => ShowLicenses();
        if (installs) OfferInstallation();
        else OfferRemoval();
    }

    // MARK: Pages

    /// <summary>Only what is given shows.</summary>
    private void ShowPage(string? message = null, string? detail = null, bool choices = false, bool progress = false, bool terms = false,
        (string Text, Action Run)? main = null, string? other = null)
    {
        static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
        Message.Text = message ?? "";
        Message.Visibility = If(message != null);
        Detail.Text = detail ?? "";
        Detail.Visibility = If(detail != null);
        Choices.Visibility = If(choices);
        Choices.Margin = new Thickness(0, message != null ? 24 : 0, 0, 0);
        Track.Visibility = If(progress);
        Terms.Visibility = If(terms);
        MainAction.Visibility = If(main != null);
        MainAction.Content = main?.Text;
        mainAction = main?.Run;
        OtherAction.Visibility = If(other != null);
        OtherAction.Content = other;
        if (main != null) MainAction.Focus();
        else if (other != null) OtherAction.Focus();
    }

    private void OfferInstallation()
    {
        if (Installation.Obstacle is { } obstacle)
        {
            ShowPage(L(obstacle), other: L("Bezárás"));
            return;
        }
        FirstChoice.Content = L("A .fountain fájlok megnyitása a Scripterrel");
        FirstChoice.IsChecked = true;
        SecondChoice.Content = L("Parancsikon az asztalon");
        SecondChoice.IsChecked = installation.HasDesktopShortcut;
        FolderLabel.Text = L("Telepítés helye");
        FolderButton.Content = L("Módosítás…");
        FolderButton.Click += (_, _) => ChooseFolder();
        ShowFolder();
        ShowPage(choices: true, terms: true, main: (L(installation.IsInstalled ? "Frissítés" : "Telepítés"), Install), other: L("Mégse"));
    }

    private void ShowFolder()
    {
        FolderText.Text = installation.Destination;
        FolderText.ToolTip = installation.Destination;
        System.Windows.Automation.AutomationProperties.SetHelpText(FolderButton, installation.Destination);
    }

    private void ChooseFolder()
    {
        string start = installation.Destination;
        while (!Directory.Exists(start) && Path.GetDirectoryName(start) is { } parent) start = parent;
        if (FolderPicker.Pick(new WindowInteropHelper(this).Handle, L("Telepítés helye"), start) is not { } folder) return;
        string? problem = installation.Choose(folder);
        FolderProblem.Text = problem == null ? "" : folder + "\n" + L(problem);
        FolderProblem.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
        ShowFolder();
    }

    private void OfferRemoval()
    {
        if (installation.RegisteredLocation == null)
        {
            ShowPage(L("Ez a Scripter nem a telepítővel került a gépre."), other: L("Bezárás"));
            return;
        }
        FirstChoice.Content = L("A beállítások törlése is");
        FirstChoice.IsChecked = false;
        SecondChoice.Visibility = FolderChoice.Visibility = Visibility.Collapsed;
        ShowPage(L("Eltávolítod a Scriptert? A forgatókönyveid megmaradnak."), choices: true, main: (L("Eltávolítás"), Uninstall), other: L("Mégse"));
    }

    private async void Install()
    {
        bool fileTypes = FirstChoice.IsChecked == true, shortcut = SecondChoice.IsChecked == true;
        await Work(Install, "Telepítés folyamatban…", "A telepítés nem sikerült.", report => installation.Install(shortcut, fileTypes, report),
            () => ShowPage(L("A Scripter telepítve van."), main: (L("Scripter indítása"), () =>
            {
                Process.Start(new ProcessStartInfo(installation.Executable) { UseShellExecute = true, WorkingDirectory = installation.Destination });
                Close();
            }), other: L("Bezárás")));
    }

    private async void Uninstall()
    {
        bool settingsToo = FirstChoice.IsChecked == true;
        await Work(Uninstall, "Eltávolítás folyamatban…", "Az eltávolítás nem sikerült.", report => installation.Uninstall(settingsToo, report),
            () => ShowPage(L("A Scripter el van távolítva."), other: L("Bezárás")));
    }

    private async Task Work(Action again, string doing, string failed, Action<Action<double>> work, Action done)
    {
        // It may have unsaved work in it, so closing it is left to the user.
        if (installation.IsRunning)
        {
            ShowPage(L(installation.IsRunningForAssistants ? "Egy MI-asszisztens most a Scriptert használja. Zárd be az asszisztenst, és próbáld újra."
                : "A Scripter most fut. Mentsd el a munkádat, zárd be, és próbáld újra."), main: (L("Újra"), again), other: L("Mégse"));
            return;
        }
        working = true;
        CloseBox.IsEnabled = false;
        Bar.Width = 0;
        ShowPage(L(doing), progress: true);
        var progress = new Progress<double>(share => Bar.Width = Track.ActualWidth * Math.Min(1, Math.Max(0, share)));
        Exception? error = null;
        try
        {
            await Task.Run(() => work(((IProgress<double>)progress).Report));
        }
        catch (Exception e)
        {
            error = e;
        }
        working = false;
        CloseBox.IsEnabled = true;
        if (error == null) done();
        else ShowPage(L(failed), error.Message, main: (L("Újra"), again), other: L("Bezárás"));
    }

    /// <summary>Not halfway through.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = working;
        base.OnClosing(e);
    }

    private void ShowLicenses()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Installation.UnpackLicenses()) { UseShellExecute = true });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            MessageBox.Show(this, e.Message, Title);
        }
    }

    // MARK: Look

    private static bool IsDark
    {
        get
        {
            if (Environment.GetEnvironmentVariable("SCRIPTER_DARK") == "1") return true;
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is 0;
        }
    }

    /// <summary>The colors of the Classic theme's window in the app (EditorTheme.Chrome).</summary>
    private void ApplyColors()
    {
        bool dark = IsDark;
        void Set(string name, uint light, uint darkColor)
        {
            uint hex = dark ? darkColor : light;
            var brush = new SolidColorBrush(Color.FromRgb((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex));
            brush.Freeze();
            Resources[name] = brush;
        }
        Set("Surface", 0xF6F6F7, 0x1C1C1E);
        Set("Ink", 0x1C1C1E, 0xE5E5E7);
        Set("Secondary", 0x59595B, 0xADADAF);
        Set("Faint", 0x7C7C7D, 0x808082);
        Set("Edge", 0xD7D7D9, 0x38383A);
        Set("Control", 0xFFFFFF, 0x29292B);
        Set("ControlHover", 0xEEEEF0, 0x323234);
        Set("Accent", 0x1C1C1E, 0xA1A1A6);
        Set("AccentHover", 0x363638, 0x919196);
        Set("AccentPressed", 0x525254, 0x808084);
        Set("OnAccent", 0xFFFFFF, 0x242426);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr handle = new WindowInteropHelper(this).Handle;
        int dark = IsDark ? 1 : 0, round = 2;
        DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
        DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
