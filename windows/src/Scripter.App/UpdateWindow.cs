using System.Runtime.InteropServices;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Scripter.Core;
using WinRT.Interop;
using static Scripter.Core.Strings;

namespace Scripter.App;

/// <summary>Asks whether to install the version the app has found and downloaded by itself. It comes up in front of the app's
/// windows, but the keys still go where the user is writing. Closing it means later: the Updates tab of the settings offers the
/// same until the app quits.</summary>
public sealed partial class UpdateWindow : Window
{
    private const double Width = 340;
    private static UpdateWindow? open;

    private readonly Canvas root = new();
    private readonly AppVersion version;
    private readonly UpdateProblem? problem;
    private StackPanel? page;
    /// <summary>What Enter does.</summary>
    private Button? main;

    /// <summary>With a problem, there is a new version, but it cannot be installed: then that is what it says, without a question.</summary>
    internal static void Ask(AppVersion version, UpdateProblem? problem = null)
    {
        CloseOpen();
        open = new UpdateWindow(version, problem);
        open.Closed += (_, _) => open = null;
        open.AppWindow.Show(activateWindow: false);
        open.KeepInFront();
        open.FollowForeground();
    }

    internal static void CloseOpen() => open?.Close();

    /// <summary>Over every window while the user is in Scripter, or the first click into the screenplay would cover it. Once another
    /// program is in front, it steps back to right over the app's own window.</summary>
    private void KeepInFront()
    {
        nint own = WindowNative.GetWindowHandle(this), front = App.FrontWindow is { } window ? WindowNative.GetWindowHandle(window) : 0;
        const nint topmost = -1, notTopmost = -2;
        const int previous = 3;
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out int active);
        nint place = topmost;
        if (active != Environment.ProcessId)
        {
            // Under the lowest of the windows that are over the app's, unless that is one of those that are always on top.
            place = front == 0 ? 0 : GetWindow(front, previous);
            while (place == own) place = GetWindow(place, previous);
            if (place == 0 || (GetWindowLong(place, -20) & 8) != 0) place = notTopmost;
        }
        const uint noSize = 1, noMove = 2, noActivate = 0x10;
        _ = SetWindowPos(own, place, 0, 0, 0, 0, noSize | noMove | noActivate);
    }

    /// <summary>Told by the system whenever another window comes to the front, in any program.</summary>
    private void FollowForeground()
    {
        const uint foreground = 3;
        ForegroundChanged changed = (_, _, _, _, _, _, _) => App.Safely(KeepInFront);
        nint hook = SetWinEventHook(foreground, foreground, 0, changed, 0, 0, 0);
        Closed += (_, _) =>
        {
            UnhookWinEvent(hook);
            // The system has only a bare pointer to it.
            GC.KeepAlive(changed);
        };
    }

    private UpdateWindow(AppVersion version, UpdateProblem? problem)
    {
        this.version = version;
        this.problem = problem;
        Title = L("Frissítések");
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Scripter.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        ExtendsContentIntoTitleBar = true;
        if (AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        AppWindow.IsShownInSwitchers = false;
        Content = root;
        // Out of sight until it has the height of its content.
        Cloak(true);
        Resize(300);
        Build();
        root.ActualThemeChanged += (_, _) => Build();
        // Only once the user has turned to this window: focus given to a button would bring the window the keys as well.
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) main?.Focus(FocusState.Programmatic);
        };
        root.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    private void Build()
    {
        bool dark = root.ActualTheme == ElementTheme.Dark;
        var look = PlainLook.For(dark);
        look.Apply(root.Resources);
        root.Background = look.Surface;
        AppWindow.TitleBar.PreferredTheme = dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        AppWindow.TitleBar.ButtonBackgroundColor = AppWindow.TitleBar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;

        var buttons = new Grid { ColumnSpacing = 10, Margin = new Thickness(0, 20, 0, 0) };
        var later = new Button { Content = L(problem == null ? "Később" : "Bezárás"), HorizontalAlignment = HorizontalAlignment.Stretch };
        later.Click += (_, _) => Close();
        buttons.Children.Add(later);
        if (problem == null)
        {
            var install = new Button { Content = L("Telepítés"), HorizontalAlignment = HorizontalAlignment.Stretch, Style = (Style)Application.Current.Resources["AccentButtonStyle"] };
            install.Click += (_, _) => _ = InstallAsync();
            buttons.ColumnDefinitions.Add(new ColumnDefinition());
            buttons.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(install, 1);
            buttons.Children.Add(install);
            main = install;
        }
        page = new StackPanel
        {
            Width = Width, Padding = new Thickness(24, 32, 24, 24),
            Children =
            {
                new Image { Source = new BitmapImage(new Uri("ms-appx:///Assets/Scripter.png")), Width = 72, Height = 72 },
                new TextBlock
                {
                    Text = L("Megjelent a Scripter %@").Replace("%@", version.ToString()), FontSize = 17, FontWeight = FontWeights.SemiBold, Foreground = look.Text,
                    TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 10, 0, 0),
                },
                new TextBlock
                {
                    Text = problem is { } known ? Updater.Message(known) : L("Telepíted most? A Scripter újraindul, és megnyitja a mostani forgatókönyveidet."),
                    Foreground = look.Secondary, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0),
                },
                buttons,
            },
        };
        page.SizeChanged += (_, _) =>
        {
            Resize(page.ActualHeight);
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Cloak(false));
        };
        root.Children.Clear();
        root.Children.Add(page);
    }

    /// <summary>The settings say how it goes on if it cannot, as this window is gone by then.</summary>
    private static async Task InstallAsync()
    {
        await Updater.InstallAsync();
        if (Updater.Current is { Problem: not null }) SettingsWindow.OpenUpdates();
    }

    /// <summary>In the middle of the window the user is working in.</summary>
    private void Resize(double height)
    {
        double scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        int wide = (int)Math.Round(Width * scale) + AppWindow.Size.Width - AppWindow.ClientSize.Width, high = (int)Math.Round(height * scale) + AppWindow.Size.Height - AppWindow.ClientSize.Height;
        var front = App.FrontWindow?.AppWindow;
        bool usable = front is { IsVisible: true } && front.Presenter is not OverlappedPresenter { State: OverlappedPresenterState.Minimized };
        var area = DisplayArea.GetFromWindowId(usable ? front!.Id : AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var middle = usable ? new Windows.Graphics.RectInt32(front!.Position.X, front.Position.Y, front.Size.Width, front.Size.Height) : area;
        int x = middle.X + (middle.Width - wide) / 2, y = middle.Y + (middle.Height - high) / 3;
        AppWindow.MoveAndResize(new(Math.Clamp(x, area.X, Math.Max(area.X, area.X + area.Width - wide)), Math.Clamp(y, area.Y, Math.Max(area.Y, area.Y + area.Height - high)), wide, high));
    }

    private void Cloak(bool on)
    {
        int value = on ? 1 : 0;
        _ = DwmSetWindowAttribute(WindowNative.GetWindowHandle(this), 13, ref value, sizeof(int));
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
    private delegate void ForegroundChanged(nint hook, uint change, nint window, int item, int child, uint thread, uint time);
    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, ForegroundChanged callback, int process, int thread, uint flags);
    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, int which);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
