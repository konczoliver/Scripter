using System.ComponentModel;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scripter.Core;
using WinRT.Interop;
using static Scripter.Core.Strings;

namespace Scripter.App;

public sealed class RecentScript(string path) : INotifyPropertyChanged
{
    public string Path { get; } = path;
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
    public string Date => new DateTimeOffset(File.GetLastWriteTime(Path)).ToString("g", System.Globalization.CultureInfo.CurrentCulture);

    private ImageSource? thumbnail;
    public ImageSource? Thumbnail
    {
        get => thumbnail;
        set
        {
            thumbnail = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public override string ToString() => Name + ", " + Folder;
}

/// <summary>Shown at launch, when no file was opened.</summary>
public sealed partial class WelcomeWindow : Window
{
    public WelcomeWindow()
    {
        InitializeComponent();
        // Always the default black and white, whichever theme the documents use.
        void Recolor()
        {
            bool dark = Root.ActualTheme == ElementTheme.Dark;
            ThemeChrome.Apply(EditorTheme.Classic, dark);
            Root.Background = new SolidColorBrush(ThemeChrome.ToColor(EditorTheme.Classic.Chrome(dark).Surface));
        }
        ThemeChrome.Apply(EditorTheme.Classic, Application.Current.RequestedTheme == ApplicationTheme.Dark);
        Root.Loaded += (_, _) => Recolor();
        Root.ActualThemeChanged += (_, _) =>
        {
            Recolor();
            ThemeChrome.Refresh(Root);
        };
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragArea);
        Title = L("Üdvözöljük") + " - Scripter";
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Scripter.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        double scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(800 * scale), (int)(540 * scale)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
        }
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new Windows.Graphics.PointInt32(area.X + (area.Width - AppWindow.Size.Width) / 2, area.Y + (area.Height - AppWindow.Size.Height) / 2));

        VersionText.Text = L("Verzió") + " " + AppInfo.Version;
        CreditText.Text = L("Fejlesztők") + ": " + L("Koncz Olivér") + " & Claude";
        RecentTitle.Text = L("Legutóbbi forgatókönyvek");
        NoRecents.Text = L("Még nincs legutóbbi forgatókönyv");
        NewButton.Content = Labeled("", L("Új forgatókönyv"));
        OpenButton.Content = Labeled("", L("Megnyitás…"));
        ResumeButton.Content = Labeled("", L("Munkamenet folytatása"));

        NewButton.Click += (_, _) => App.NewScript();
        OpenButton.Click += async (_, _) =>
        {
            foreach (string path in await ScriptWindow.PickFilesAsync(WindowNative.GetWindowHandle(this))) App.OpenFile(path);
        };
        ResumeButton.Click += (_, _) => App.ResumeSession();
        ResumeButton.IsEnabled = App.SessionFiles.Count > 0;

        void ListRecents()
        {
            var recents = AppSettings.Current.RecentFiles.Where(File.Exists).Select(p => new RecentScript(p)).ToList();
            RecentList.ItemsSource = recents;
            NoRecents.Visibility = recents.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var recent in recents) _ = LoadThumbnailAsync(recent);
        }
        ListRecents();
        RecentList.ItemClick += (_, e) => App.OpenFile(((RecentScript)e.ClickedItem).Path);
        // Emptied in the settings.
        AppSettings.RecentsCleared += ListRecents;
        Closed += (_, _) => AppSettings.RecentsCleared -= ListRecents;

        // There is no menu here for the settings, but the shortcut works.
        Root.PreviewKeyDown += (_, e) =>
        {
            bool ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            if (!ctrl || e.Key != (Windows.System.VirtualKey)0xBC) return;
            e.Handled = true;
            SettingsWindow.Open();
        };

        // Enter starts a new script, whatever has the focus.
        Root.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && !e.Handled && e.OriginalSource is not (Button or ListViewItem or HyperlinkButton))
            {
                e.Handled = true;
                App.NewScript();
            }
        };
        Root.Loaded += (_, _) => NewButton.Focus(FocusState.Programmatic);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private static StackPanel Labeled(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 8,
        Children = { new FontIcon { Glyph = glyph, FontSize = 14 }, new TextBlock { Text = text } },
    };

    private static async Task LoadThumbnailAsync(RecentScript recent)
    {
        try
        {
            byte[] pdf = await Task.Run(() => ScreenplayFile.PreviewPdf(File.ReadAllBytes(recent.Path), PageFormat.A4));
            var document = await PdfImages.OpenAsync(pdf);
            // The first page of the actual script says more than a title page.
            using var page = document.GetPage(document.PageCount > 1 ? 1u : 0u);
            recent.Thumbnail = await PdfImages.RenderAsync(page, 156);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or System.Runtime.InteropServices.COMException)
        {
            // A blank sheet stands in for a file that cannot be read now.
        }
    }

    private readonly Queue<(string Title, string Message)> errors = [];
    private bool showingErrors;

    /// <summary>One after the other, as the system allows one dialog at a time, and once the window is there to show them.</summary>
    public async void ShowError(string title, string message)
    {
        errors.Enqueue((title, message));
        if (showingErrors) return;
        showingErrors = true;
        if (!Root.IsLoaded)
        {
            var loaded = new TaskCompletionSource();
            Root.Loaded += (_, _) => loaded.TrySetResult();
            await loaded.Task;
        }
        while (errors.TryDequeue(out var error)) await Dialogs.InfoAsync(Root.XamlRoot, error.Title, error.Message);
        showingErrors = false;
    }
}
