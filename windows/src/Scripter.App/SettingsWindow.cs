using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Scripter.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using WinRT.Interop;
using static Scripter.Core.Strings;

namespace Scripter.App;

/// <summary>The settings, on five tabs. One window for the app, which the user cannot resize: it takes the height of the tab that
/// is shown. Black on white, or the other way round, whatever the theme is, and never in the system's accent color.</summary>
public sealed partial class SettingsWindow : Window
{
    private enum Tab { Editor, Pages, Assistant, Language, Updates }

    private const double Width = 560;
    private const double HeaderHeight = 86;
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(0.3);

    private static SettingsWindow? open;
    private static AppSettings Settings => AppSettings.Current;

    /// <summary>The content is as tall as it needs to be, and stays so while the window's height is on its way: the window only
    /// uncovers more or less of it. A canvas gives its children all the room they ask for.</summary>
    private readonly Canvas root = new();
    private readonly StackPanel column = new() { Width = Width };
    private readonly Grid header = new() { Height = HeaderHeight };
    private readonly Border titleRow = new() { Height = 28, VerticalAlignment = VerticalAlignment.Top, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Border line = new() { Height = 1 };
    private readonly Grid host = new();
    private readonly TabStrip tabs = new();
    private FrameworkElement? page;
    /// <summary>Brings the controls of the page in line with the settings, which the menus change too.</summary>
    private Action refresh = () => { };
    private bool refreshing;
    private Tab tab;
    private PlainLook inks = null!;

    public static void Open()
    {
        if (open == null)
        {
            open = new SettingsWindow();
            open.Closed += (_, _) => open = null;
        }
        else if (open.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        open.Activate();
    }

    internal static void CloseOpen() => open?.Close();

    internal static void OpenUpdates()
    {
        Open();
        open!.tabs.Choose((int)Tab.Updates);
    }

    /// <summary>From the menu: what comes of it shows on the tab.</summary>
    internal static void CheckForUpdates()
    {
        OpenUpdates();
        _ = Updater.CheckAsync(byUser: true);
    }

    /// <summary>The language chosen but not applied yet, if there is one.</summary>
    private string? chosenLanguage;

    private SettingsWindow()
    {
        Title = L("Beállítások");
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Scripter.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        ExtendsContentIntoTitleBar = true;
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }
        tab = Enum.TryParse(Settings.SettingsTab, out Tab last) && Enum.IsDefined(last) ? last : Tab.Editor;

        header.Children.Add(tabs);
        header.Children.Add(titleRow);
        SetTitleBar(titleRow);
        column.Children.Add(header);
        column.Children.Add(line);
        column.Children.Add(host);
        root.Children.Add(column);
        Content = root;
        tabs.Selected += index => Show((Tab)index);
        Build();

        // Out of sight until it has the height of its content.
        Cloak(true);
        SetSize(400);
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new Windows.Graphics.PointInt32(area.X + (area.Width - AppWindow.Size.Width) / 2, area.Y + (area.Height - AppWindow.Size.Height) / 3));
        root.Loaded += (_, _) =>
        {
            Fit(animated: false);
            tabs.Select((int)tab, animated: false);
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Cloak(false));
            double scale = root.XamlRoot.RasterizationScale;
            root.XamlRoot.Changed += (changed, _) =>
            {
                // On to a screen that is scaled in another way.
                if (changed.RasterizationScale == scale) return;
                scale = changed.RasterizationScale;
                Fit(animated: false);
            };
        };
        root.ActualThemeChanged += (_, _) => Build();
        root.KeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape) return;
            e.Handled = true;
            Close();
        };
        AppSettings.Changed += Refresh;
        Updater.Changed += Refresh;
        // Files may have been opened since it was last in front.
        Activated += (_, _) => Refresh();
        Closed += (_, _) =>
        {
            AppSettings.Changed -= Refresh;
            Updater.Changed -= Refresh;
            StopGrowing();
        };
    }

    private void Refresh()
    {
        if (refreshing) return;
        refreshing = true;
        refresh();
        refreshing = false;
    }

    /// <summary>The user's own change of a control, as opposed to the ones Refresh makes.</summary>
    private void Change(Action change)
    {
        if (refreshing) return;
        change();
        AppSettings.NotifyChanged();
    }

    // MARK: Look

    private void Build()
    {
        bool dark = root.ActualTheme == ElementTheme.Dark;
        inks = PlainLook.For(dark);
        root.Background = inks.Surface;
        header.Background = inks.Header;
        line.Background = PlainLook.Veil(dark, 0.1);
        titleRow.Child = new TextBlock
        {
            Text = L("Beállítások"), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = inks.Text,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetHeadingLevel(titleRow.Child, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var bar = AppWindow.TitleBar;
        bar.PreferredTheme = dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        bar.ButtonBackgroundColor = bar.ButtonInactiveBackgroundColor = Microsoft.UI.Colors.Transparent;
        inks.Apply(root.Resources);
        tabs.Build(
        [
            // A caret in a word, two sheets, stars, the globe and an arrow down to a line.
            (L("Szerkesztő"), () => new FontIcon { Glyph = "\uE8AC", FontSize = 18 }), (L("Oldalak"), () => new FontIcon { Glyph = "\uE8C8", FontSize = 18 }),
            (L("MI-asszisztens"), Sparkles), (L("Nyelv"), () => new FontIcon { Glyph = "\uE774", FontSize = 18 }),
            (L("Frissítések"), () => new FontIcon { Glyph = "\uE896", FontSize = 18 }),
        ], inks.Secondary, inks.Inverse, inks.OnInverse, (int)tab);
        host.Children.Clear();
        page = null;
        Show(tab);
    }

    private static PathIcon Sparkles()
    {
        // Three stars with four points, each a curve from point to point past the middle.
        static string Star(double x, double y, double r)
        {
            double w = r * 0.16;
            return string.Create(CultureInfo.InvariantCulture,
                $"M{x},{y - r} Q{x + w},{y - w} {x + r},{y} Q{x + w},{y + w} {x},{y + r} Q{x - w},{y + w} {x - r},{y} Q{x - w},{y - w} {x},{y - r}Z ");
        }
        string data = Star(11.5, 12, 7) + Star(4, 6.5, 3.4) + Star(9, 2.6, 2.4);
        return (PathIcon)XamlReader.Load($"<PathIcon xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' Data='{data}' />");
    }

    // MARK: Tabs

    private void Show(Tab wanted)
    {
        if (wanted == tab && page != null) return;
        tab = wanted;
        if (Settings.SettingsTab != tab.ToString())
        {
            Settings.SettingsTab = tab.ToString();
            Settings.Save();
        }
        bool animated = page != null && AnimationsEnabled;
        // One after the other: the page that goes is gone before the next one shows, so their texts are never on top of each other.
        foreach (var old in host.Children.OfType<FrameworkElement>().ToList())
        {
            old.IsHitTestVisible = false;
            if (!animated || old.Opacity == 0) host.Children.Remove(old);
            else Fade(old, 0, TimeSpan.Zero, TimeSpan.FromSeconds(0.1), () => host.Children.Remove(old));
        }
        var fresh = tab switch
        {
            Tab.Editor => EditorPage(),
            Tab.Pages => PagesPage(),
            Tab.Assistant => AssistantPage(),
            Tab.Language => LanguagePage(),
            _ => UpdatesPage(),
        };
        fresh.Padding = new Thickness(20);
        fresh.VerticalAlignment = VerticalAlignment.Top;
        page = fresh;
        Refresh();
        if (animated)
        {
            fresh.Opacity = 0;
            Fade(fresh, 1, TimeSpan.FromSeconds(0.1), TimeSpan.FromSeconds(0.18));
        }
        host.Children.Add(fresh);
        fresh.SizeChanged += (_, _) =>
        {
            if (ReferenceEquals(page, fresh)) Fit(animated);
        };
    }

    private static void Fade(FrameworkElement element, double to, TimeSpan delay, TimeSpan duration, Action? done = null)
    {
        var fade = new DoubleAnimation { To = to, BeginTime = delay, Duration = duration };
        Storyboard.SetTarget(fade, element);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var story = new Storyboard { Children = { fade } };
        if (done != null) story.Completed += (_, _) => done();
        story.Begin();
    }

    internal static bool AnimationsEnabled { get; } = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;

    // MARK: Height

    private int target;
    private (int From, Stopwatch Clock)? growing;

    /// <summary>What the frame adds to the content.</summary>
    private Windows.Graphics.SizeInt32 Outer(double height)
    {
        double scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        return new((int)Math.Round(Width * scale) + AppWindow.Size.Width - AppWindow.ClientSize.Width,
            (int)Math.Round(height * scale) + AppWindow.Size.Height - AppWindow.ClientSize.Height);
    }

    private void SetSize(double height) => AppWindow.Resize(Outer(height));

    /// <summary>The top edge stays where it is.</summary>
    private void Fit(bool animated)
    {
        if (page == null) return;
        double height = page.ActualHeight;
        if (height == 0) return;
        var size = Outer(HeaderHeight + line.Height + height);
        if (target == size.Height && growing != null) return;
        target = size.Height;
        StopGrowing();
        if (!animated || !AnimationsEnabled || AppWindow.Size.Width != size.Width)
        {
            AppWindow.Resize(size);
            return;
        }
        if (AppWindow.Size.Height == target) return;
        growing = (AppWindow.Size.Height, Stopwatch.StartNew());
        CompositionTarget.Rendering += Grow;
    }

    private void Grow(object? sender, object e)
    {
        if (growing is not { } way) return;
        double time = Math.Min(1, way.Clock.Elapsed / Duration), share = time * time * (3 - 2 * time);
        AppWindow.Resize(new(AppWindow.Size.Width, (int)Math.Round(way.From + (target - way.From) * share)));
        if (time >= 1) StopGrowing();
    }

    private void StopGrowing()
    {
        if (growing == null) return;
        growing = null;
        CompositionTarget.Rendering -= Grow;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    private void Cloak(bool on)
    {
        int value = on ? 1 : 0;
        const int cloak = 13;
        _ = DwmSetWindowAttribute(WindowNative.GetWindowHandle(this), cloak, ref value, sizeof(int));
    }

    // MARK: Parts

    /// <summary>A group of rows in a rounded box, with a title over it if it has one.</summary>
    private StackPanel Box(string? title, params FrameworkElement[] rows)
    {
        var list = new StackPanel();
        foreach (var row in rows)
        {
            if (list.Children.Count > 0) list.Children.Add(new Border { Height = 1, Background = inks.Edge });
            row.Margin = new Thickness(0, 10, 0, 10);
            list.Children.Add(row);
        }
        var box = new StackPanel { Spacing = 8 };
        if (title != null) box.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Foreground = inks.Text, Margin = new Thickness(4, 0, 0, 0), TextWrapping = TextWrapping.Wrap });
        box.Children.Add(new Border
        {
            Child = list, Padding = new Thickness(12, 0, 12, 0), CornerRadius = new CornerRadius(8), Background = inks.Fill, BorderBrush = inks.Edge, BorderThickness = new Thickness(1),
        });
        return box;
    }

    /// <summary>A name, with an explanation under it if it needs one, and the control at the right edge.</summary>
    private Grid Row(string title, string? detail, FrameworkElement control) => RowWith(title, detail == null ? null : Detail(detail), control);

    private Grid RowWith(string title, TextBlock? detail, FrameworkElement control)
    {
        var words = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = title, Foreground = inks.Text, TextWrapping = TextWrapping.Wrap });
        if (detail != null) words.Children.Add(detail);
        var row = new Grid { ColumnSpacing = 16 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(words);
        Grid.SetColumn(control, 1);
        control.VerticalAlignment = VerticalAlignment.Center;
        // Buttons say their own name, but "Reset" alone does not tell what of.
        AutomationProperties.SetName(control, control is Button button ? $"{title}: {button.Content}" : title);
        row.Children.Add(control);
        return row;
    }

    private TextBlock Detail(string text) => new() { Text = text, FontSize = 12, Foreground = inks.Secondary, TextWrapping = TextWrapping.Wrap };

    /// <summary>The explanation is under the box, not in it: there the box would be in the middle of all the lines.</summary>
    private (FrameworkElement Row, CheckBox Box) Check(string title, string? detail, Action<bool> set)
    {
        var box = new CheckBox { Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, title);
        box.Click += (_, _) => set(box.IsChecked == true);
        var row = new StackPanel { Children = { box } };
        if (detail != null)
        {
            AutomationProperties.SetHelpText(box, detail);
            var words = Detail(detail);
            words.Margin = new Thickness(28, -4, 0, 4);
            row.Children.Add(words);
        }
        return (row, box);
    }

    private ComboBox Choice<T>(IEnumerable<(string Name, T Value)> choices, Action<T> set)
    {
        var box = new ComboBox { MinWidth = 120 };
        // The list opens in a layer of its own.
        inks.Apply(box.Resources);
        foreach (var (name, value) in choices) box.Items.Add(new ComboBoxItem { Content = name, Tag = value });
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedItem is ComboBoxItem { Tag: T value }) Change(() => set(value));
        };
        return box;
    }

    private static void Select<T>(ComboBox box, T value) =>
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(item => item.Tag is T other && EqualityComparer<T>.Default.Equals(other, value));

    private static Button Action(string title, Action run)
    {
        var button = new Button { Content = title };
        button.Click += (_, _) => run();
        return button;
    }

    // MARK: Pages

    private static readonly AppSettings Defaults = new();

    private StackPanel EditorPage()
    {
        var theme = Choice(EditorTheme.All.Select(t => (t.DisplayName, t.Id)), id => Settings.EditorTheme = id);
        // A size from the settings file may be between two whole ones.
        var sizes = Enumerable.Range(10, 19).Select(n => (double)n).Append(Settings.EditorFontSize).Distinct().Order();
        var size = Choice(sizes.Select(n => (n.ToString(CultureInfo.CurrentCulture) + " pt", n)), n => Settings.EditorFontSize = n);
        var (focusRow, focus) = Check(L("Fókusz mód"), L("Csak az épp írt bekezdés éles, a gépelt sor a nézet közepén marad."), on => Change(() => Settings.FocusMode = on));
        var clear = Action(L("Lista törlése"), () =>
        {
            Settings.ClearRecents();
            Refresh();
        });
        var reset = Action(L("Alaphelyzet"), () => Change(() =>
        {
            Settings.EditorTheme = Defaults.EditorTheme;
            Settings.EditorFontSize = Defaults.EditorFontSize;
            Settings.FocusMode = Defaults.FocusMode;
        }));
        refresh = () =>
        {
            Select(theme, EditorTheme.Named(Settings.EditorTheme).Id);
            Select(size, Settings.EditorFontSize);
            focus.IsChecked = Settings.FocusMode;
            clear.IsEnabled = Settings.RecentFiles.Count > 0;
            reset.IsEnabled = Settings.EditorTheme != Defaults.EditorTheme || Settings.EditorFontSize != Defaults.EditorFontSize || Settings.FocusMode;
        };
        return new StackPanel
        {
            Spacing = 18,
            Children =
            {
                Box(null, Row(L("Megjelenés"), null, theme), Row(L("Betűméret"), null, size), focusRow),
                Box(null, Row(L("Legutóbbi forgatókönyvek"), L("A fájlokat nem törli."), clear), Row(L("A szerkesztő beállításai"), null, reset)),
            },
        };
    }

    private StackPanel PagesPage()
    {
        var format = Choice(new[] { PageFormat.A4, PageFormat.Letter }.Select(f => (f.Name, f.Name)), name => Settings.PageFormat = name);
        var numbering = Choice<PageNumbering>([(L("Nincs"), PageNumbering.None), (L("A második oldaltól"), PageNumbering.FromSecond), (L("Minden oldalon"), PageNumbering.All)],
            choice => Settings.PageNumbering = choice);
        var (nameRow, name) = Check(L("Dokumentumnév a lapok tetején"), null, on => Change(() => Settings.PrintHeader = on));
        var reset = Action(L("Alaphelyzet"), () => Change(() =>
        {
            Settings.PageFormat = Defaults.PageFormat;
            Settings.PageNumbering = Defaults.PageNumbering;
            Settings.PrintHeader = Defaults.PrintHeader;
        }));
        refresh = () =>
        {
            Select(format, PageFormat.Named(Settings.PageFormat).Name);
            Select(numbering, Settings.PageNumbering);
            name.IsChecked = Settings.PrintHeader;
            reset.IsEnabled = Settings.PageFormat != Defaults.PageFormat || Settings.PageNumbering != Defaults.PageNumbering || Settings.PrintHeader;
        };
        var box = Box(null, Row(L("Oldalméret"), null, format), Row(L("Oldalszámok"), null, numbering), nameRow);
        var note = Detail(L("Az előnézetre, a PDF-re és a nyomtatásra érvényes."));
        note.Margin = new Thickness(4, 0, 4, 0);
        box.Children.Add(note);
        return new StackPanel { Spacing = 18, Children = { box, Box(null, Row(L("Az oldalak beállításai"), null, reset)) } };
    }

    private StackPanel AssistantPage()
    {
        var (allowRow, allow) = Check(L("MI-asszisztensek használhatják a Scriptert"),
            L("Az MCP-n (Model Context Protocol) kapcsolódó asszisztens, például a Claude, olvashatja és szerkesztheti a megnyitott forgatókönyveket, pillanatképeket menthet és állíthat vissza, valamint képet kérhet az oldalakról. A kapcsolat csak ezen a gépen fut, minden szerkesztés visszavonható. Az asszisztens alkalmazása a kéréseiddel együtt elküldheti ezeket a saját szolgáltatójának."),
            on =>
            {
                Change(() => Settings.McpEnabled = on);
                McpServer.ApplySetting();
            });
        string text = McpProtocol.Configuration(Environment.ProcessPath ?? "");
        var code = new TextBlock
        {
            Text = text, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, Foreground = inks.Text, TextWrapping = TextWrapping.Wrap,
            // Gray, as the color of selected text would be the system's.
            IsTextSelectionEnabled = true, SelectionHighlightColor = new SolidColorBrush(Color.FromArgb(255, 0x6E, 0x6E, 0x6E)),
        };
        var copy = new Button { VerticalAlignment = VerticalAlignment.Top };
        // As wide as the longer of its two names, so that nothing moves when it changes.
        var names = new Grid();
        var idle = new TextBlock { Text = L("Másolás"), HorizontalAlignment = HorizontalAlignment.Center };
        var done = new TextBlock { Text = L("Másolva"), HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0 };
        names.Children.Add(idle);
        names.Children.Add(done);
        copy.Content = names;
        void SetCopied(bool copied)
        {
            idle.Opacity = copied ? 0 : 1;
            done.Opacity = copied ? 1 : 0;
            AutomationProperties.SetName(copy, copied ? done.Text : idle.Text);
        }
        SetCopied(false);
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(2);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => SetCopied(false);
        copy.Click += (_, _) =>
        {
            var content = new DataPackage();
            content.SetText(text.Replace("\n", "\r\n", StringComparison.Ordinal));
            try
            {
                Clipboard.SetContent(content);
                // It stays there after the app has been closed.
                Clipboard.Flush();
            }
            catch (COMException)
            {
                // Another program has the clipboard just now.
                return;
            }
            SetCopied(true);
            timer.Stop();
            timer.Start();
        };
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(code);
        Grid.SetColumn(copy, 1);
        row.Children.Add(copy);
        var setup = Box(L("Beállítás az asszisztensben"),
            Detail(L("Add hozzá MCP-szerverként. A Claude Desktopban: Settings › Developer › Edit Config, az „mcpServers” részbe:")), row);
        refresh = () =>
        {
            allow.IsChecked = Settings.McpEnabled;
            setup.Opacity = Settings.McpEnabled ? 1 : 0.4;
            setup.IsHitTestVisible = Settings.McpEnabled;
            copy.IsEnabled = Settings.McpEnabled;
            code.IsTextSelectionEnabled = Settings.McpEnabled;
        };
        return new StackPanel { Spacing = 18, Children = { Box(null, allowRow), setup } };
    }

    /// <summary>Windows has no setting for the language of a single program, so the choice is here.</summary>
    private StackPanel LanguagePage()
    {
        // Not a ComboBox: its list has to fit in the window, and does not open at all where it cannot, as on this low page.
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var button = new DropDownButton { Flyout = menu };
        var apply = Action(L("Alkalmazás"), () =>
        {
            if (chosenLanguage is { } code) ApplyLanguage(code);
        });
        apply.HorizontalAlignment = HorizontalAlignment.Right;
        string system = Strings.Languages.First(l => l.Code == Strings.SystemLanguage).Name;
        foreach (var (code, name) in Strings.Languages.Prepend(("", $"{L("A Windows szerint")} ({system})")))
        {
            var item = new RadioMenuFlyoutItem { Text = name, Tag = code, GroupName = "language" };
            item.Click += (_, _) =>
            {
                chosenLanguage = code;
                Refresh();
            };
            menu.Items.Add(item);
            if (code.Length == 0) menu.Items.Add(new MenuFlyoutSeparator());
        }
        refresh = () =>
        {
            string current = Strings.Languages.Any(l => l.Code == Settings.Language) ? Settings.Language : "";
            string chosen = chosenLanguage ?? current;
            apply.IsEnabled = chosen != current;
            foreach (var item in menu.Items.OfType<RadioMenuFlyoutItem>())
            {
                item.IsChecked = (string)item.Tag == chosen;
                if (item.IsChecked) button.Content = item.Text;
            }
            AutomationProperties.SetName(button, $"{L("A Scripter nyelve")}: {button.Content}");
        };
        return new StackPanel
        {
            Spacing = 14,
            Children =
            {
                Box(null, Row(L("A Scripter nyelve"), L("Ha a Windows nyelvén nincs fordítás, a Scripter angolul jelenik meg. Az alkalmazáskor a Scripter újraindul, és újra megnyitja a nyitott forgatókönyveket."), button)),
                apply,
            },
        };
    }

    private StackPanel UpdatesPage()
    {
        // A menu rather than a ComboBox, for the same reason as on the page of the language.
        var menu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        var often = new DropDownButton { Flyout = menu };
        foreach (var (choice, name) in new[] { (UpdateFrequency.Daily, "Naponta"), (UpdateFrequency.Weekly, "Hetente"), (UpdateFrequency.Monthly, "Havonta"), (UpdateFrequency.Manual, "Csak kézzel") })
        {
            var item = new RadioMenuFlyoutItem { Text = L(name), Tag = choice, GroupName = "updates" };
            item.Click += (_, _) =>
            {
                Change(() => Settings.UpdateFrequency = choice);
                Updater.CheckIfDue();
            };
            menu.Items.Add(item);
        }
        var state = Detail("");
        AutomationProperties.SetLiveSetting(state, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var check = Action(L("Keresés most"), () => _ = Updater.CheckAsync(byUser: true));
        var cancel = Action(L("Mégse"), Updater.Cancel);
        var install = Action(L("Telepítés"), () => _ = Updater.InstallAsync());
        install.Style = (Style)Application.Current.Resources["AccentButtonStyle"];
        var buttons = new Grid { Children = { check, cancel, install } };
        foreach (var button in new[] { check, cancel, install }) button.HorizontalAlignment = HorizontalAlignment.Right;
        // A mere check has no bar: it is over in a moment, and the window would only jump.
        var bar = new ProgressBar { Maximum = 1, Foreground = inks.Inverse, Background = inks.Edge, Margin = new Thickness(0, 10, 0, 2) };
        refresh = () =>
        {
            foreach (var item in menu.Items.OfType<RadioMenuFlyoutItem>())
            {
                item.IsChecked = (UpdateFrequency)item.Tag == Settings.UpdateFrequency;
                if (item.IsChecked) often.Content = item.Text;
            }
            AutomationProperties.SetName(often, $"{L("Frissítések keresése")}: {often.Content}");
            var now = Updater.Current;
            string text = Describe(now);
            if (state.Text != text)
            {
                state.Text = text;
                Microsoft.UI.Xaml.Automation.Peers.FrameworkElementAutomationPeer.FromElement(state)?.RaiseAutomationEvent(Microsoft.UI.Xaml.Automation.Peers.AutomationEvents.LiveRegionChanged);
            }
            static Visibility If(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
            cancel.Visibility = If(now.Step == Updater.Step.Downloading);
            install.Visibility = If(now.Step == Updater.Step.Ready);
            check.Visibility = If(now.Step is not (Updater.Step.Downloading or Updater.Step.Ready));
            check.IsEnabled = !Updater.IsBusy;
            bar.Visibility = If(now.Step is Updater.Step.Downloading or Updater.Step.Installing or Updater.Step.WaitingForSave);
            bar.Value = now.Step == Updater.Step.Downloading ? now.Progress : 1;
            AutomationProperties.SetName(bar, text);
        };
        var box = Box(null, Row(L("Frissítések keresése"), L("A háttérben letöltött új verzió csak a jóváhagyásod után települ."), often),
            new StackPanel { Children = { RowWith("Scripter " + AppInfo.Version, state, buttons), bar } });
        var note = Detail(L("A Scripter ehhez a GitHubhoz kapcsolódik. A forgatókönyveidből semmit nem küld el."));
        note.Margin = new Thickness(4, 0, 4, 0);
        box.Children.Add(note);
        return new StackPanel { Children = { box } };
    }

    private static string Describe(Updater.State now)
    {
        string With(string text) => L(text).Replace("%@", now.Version?.ToString());
        return now switch
        {
            { Problem: { } problem } => Updater.Message(problem),
            { Step: Updater.Step.Checking } => L("Frissítés keresése…"),
            { Step: Updater.Step.UpToDate } => L("Nincs új frissítés, ez a legújabb verzió."),
            { Step: Updater.Step.Downloading } => With("Új verzió: %@. Letöltés…"),
            { Step: Updater.Step.Installing } => With("Új verzió: %@. Telepítés, majd újraindítás…"),
            { Step: Updater.Step.WaitingForSave } => L("Mentetlen forgatókönyv van nyitva. A telepítés megvárja, hogy eldöntsd, mented-e."),
            { Step: Updater.Step.Ready } => With("Új verzió: %@. Letöltve, telepíthető."),
            _ when Settings.UpdateLastCheck is { } last => L("Utoljára ellenőrizve: %@").Replace("%@", last.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
            _ => L("Még nem keresett frissítést."),
        };
    }

    /// <summary>The texts are read once, as the windows are made, so everything has to be made again. Not if the words stay the
    /// same, as when the language of Windows is chosen by its own name.</summary>
    private void ApplyLanguage(string code)
    {
        void Set()
        {
            Settings.Language = code;
            Settings.Save();
            chosenLanguage = null;
        }
        if ((code.Length == 0 ? Strings.SystemLanguage : code) != Strings.Language)
        {
            _ = App.RestartAsync(Set);
            return;
        }
        Set();
        Refresh();
    }
}

/// <summary>An icon over each name, and one bubble that slides to the selected tab: black with white in light mode, white with
/// black in dark mode. The names are there twice, the second time in the inverse color on the bubble's, and that whole layer is
/// only seen where the bubble is: so the names turn as its edge passes over them, and there can never be two bubbles.</summary>
internal sealed partial class TabStrip : Grid
{
    private const double Gap = 4, TabHeight = 48;
    private const float Corner = 12;
    /// <summary>The ring of the keyboard focus: how far the middle of its line is from the bubble, and how wide the line is.</summary>
    private const float RingDistance = 3, RingWidth = 2;
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = Gap };
    private readonly StackPanel inverse = new() { Orientation = Orientation.Horizontal, Spacing = Gap, IsHitTestVisible = false };
    private CompositionRoundedRectangleGeometry? bubble, ring;
    private CompositionSpriteShape? ringLine;
    /// <summary>The system's own ring is further from the sides than from the top, with other corners than the bubble's. This one
    /// is the bubble's shape, evenly around it, and slides along.</summary>
    private readonly Border ringHost = new() { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private Color ringColor;
    private int selected;

    public event Action<int>? Selected;

    /// <summary>A radio button without its circle: the arrow keys and screen readers take the row for what it is.</summary>
    private static readonly string Template = """
        <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='RadioButton'>
            <Border Background='Transparent' CornerRadius='12'><ContentPresenter /></Border>
        </ControlTemplate>
        """;

    public TabStrip()
    {
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Top;
        Margin = new Thickness(0, 30, 0, 0);
        Children.Add(buttons);
        Children.Add(inverse);
        Children.Add(ringHost);
        AutomationProperties.SetAccessibilityView(inverse, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        SizeChanged += (_, _) => Select(selected, animated: false);

        // Only for the keyboard, like the system's.
        buttons.GotFocus += (_, e) => ShowRing(e.OriginalSource is RadioButton { FocusState: FocusState.Keyboard });
        buttons.LostFocus += (_, _) => ShowRing(false);
        // A click on the tab that has the focus already does not move it.
        buttons.AddHandler(PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => ShowRing(false)), handledEventsToo: true);

        // One stop for the Tab key, at the selected tab; the arrows go to the ones beside it.
        buttons.TabFocusNavigation = Microsoft.UI.Xaml.Input.KeyboardNavigationMode.Once;
        buttons.GettingFocus += (_, e) =>
        {
            bool within = e.OldFocusedElement is UIElement old && buttons.Children.Contains(old);
            if (!within && selected < buttons.Children.Count && e.NewFocusedElement != buttons.Children[selected] && e.FocusState != FocusState.Pointer)
                e.TrySetNewFocusedElement(buttons.Children[selected]);
        };
        buttons.PreviewKeyDown += (_, e) =>
        {
            int step = e.Key switch { Windows.System.VirtualKey.Left => -1, Windows.System.VirtualKey.Right => 1, _ => 0 };
            if (step == 0) return;
            e.Handled = true;
            int next = selected + step;
            if (next < 0 || next >= buttons.Children.Count) return;
            var button = (RadioButton)buttons.Children[next];
            button.IsChecked = true;
            button.Focus(FocusState.Keyboard);
        };
    }

    private void ShowRing(bool on) => ringHost.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

    public void Build((string Name, Func<IconElement> Icon)[] tabs, Brush ink, Brush fill, Brush onFill, int current)
    {
        selected = current;
        buttons.Children.Clear();
        inverse.Children.Clear();
        inverse.Background = fill;
        ringColor = ((SolidColorBrush)fill).Color;
        if (ringLine != null) ringLine.StrokeBrush = ringLine.Compositor.CreateColorBrush(ringColor);
        for (int i = 0; i < tabs.Length; i++)
        {
            int index = i;
            var (name, icon) = tabs[i];
            var button = new RadioButton
            {
                Template = (ControlTemplate)XamlReader.Load(Template), Content = Label(name, icon(), ink), GroupName = "settings", IsChecked = i == current,
                MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), UseSystemFocusVisuals = false, CornerRadius = new CornerRadius(Corner),
            };
            AutomationProperties.SetName(button, name);
            button.Checked += (_, _) =>
            {
                Select(index, animated: true);
                Selected?.Invoke(index);
            };
            buttons.Children.Add(button);
            inverse.Children.Add(Label(name, icon(), onFill));
        }
    }

    private static StackPanel Label(string name, IconElement icon, Brush ink)
    {
        icon.Foreground = ink;
        icon.Height = 22;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        return new StackPanel
        {
            Height = TabHeight, MinWidth = 64, Padding = new Thickness(9, 4, 9, 0), Spacing = 1,
            Children = { icon, new TextBlock { Text = name, FontSize = 12, FontWeight = FontWeights.Medium, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center } },
        };
    }

    /// <summary>As if the user had clicked on it.</summary>
    public void Choose(int index) => ((RadioButton)buttons.Children[index]).IsChecked = true;

    public void Select(int index, bool animated)
    {
        selected = index;
        if (index >= buttons.Children.Count) return;
        double x = 0;
        for (int i = 0; i < index; i++) x += ((FrameworkElement)buttons.Children[i]).ActualWidth + Gap;
        var offset = new Vector2((float)x, 0);
        var size = new Vector2((float)((FrameworkElement)buttons.Children[index]).ActualWidth, (float)TabHeight);
        if (size.X == 0) return;
        var visual = ElementCompositionPreview.GetElementVisual(inverse);
        var compositor = visual.Compositor;
        if (bubble == null || ring == null)
        {
            bubble = compositor.CreateRoundedRectangleGeometry();
            bubble.CornerRadius = new Vector2(Corner);
            visual.Clip = compositor.CreateGeometricClip(bubble);
            ring = compositor.CreateRoundedRectangleGeometry();
            ring.CornerRadius = new Vector2(Corner + RingDistance);
            ringLine = compositor.CreateSpriteShape(ring);
            ringLine.StrokeThickness = RingWidth;
            ringLine.StrokeBrush = compositor.CreateColorBrush(ringColor);
            // Room for the ring around the tabs, as the visual cuts off what is outside it.
            var margin = new Vector2(RingDistance + RingWidth);
            ringLine.Offset = margin;
            var shapes = compositor.CreateShapeVisual();
            shapes.Offset = new Vector3(-margin, 0);
            shapes.RelativeSizeAdjustment = Vector2.One;
            shapes.Size = 2 * margin;
            shapes.Shapes.Add(ringLine);
            ElementCompositionPreview.SetElementChildVisual(ringHost, shapes);
            animated = false;
        }
        var around = new Vector2(RingDistance);
        if (!animated || !SettingsWindow.AnimationsEnabled)
        {
            foreach (var shape in new[] { bubble, ring })
            {
                shape.StopAnimation("Offset");
                shape.StopAnimation("Size");
            }
            bubble.Offset = offset;
            bubble.Size = size;
            ring.Offset = offset - around;
            ring.Size = size + 2 * around;
            return;
        }
        // From wherever it is now, on its way to another tab perhaps.
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0), new Vector2(0.58f, 1));
        void Slide(CompositionRoundedRectangleGeometry shape, string property, Vector2 to)
        {
            var slide = compositor.CreateVector2KeyFrameAnimation();
            slide.InsertKeyFrame(1, to, easing);
            slide.Duration = TimeSpan.FromSeconds(0.3);
            shape.StartAnimation(property, slide);
        }
        Slide(bubble, "Offset", offset);
        Slide(bubble, "Size", size);
        Slide(ring, "Offset", offset - around);
        Slide(ring, "Size", size + 2 * around);
    }
}
