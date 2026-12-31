using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scripter.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using WinRT.Interop;
using static Scripter.Core.Strings;

namespace Scripter.App;

/// <summary>A window with its documents on tabs, as the macOS app's window tabs. Laid out the way Windows 11 apps are:
/// the tab strip in the title bar, then the menu bar, the search and a command bar that overflows by itself when the
/// window narrows. Everything that belongs to one document is in ScriptDocumentView.</summary>
public sealed partial class ScriptWindow : Window
{
    private static readonly ElementKind[] ElementChoices =
        [ElementKind.Action, ElementKind.SceneHeading, ElementKind.Character, ElementKind.Parenthetical, ElementKind.Dialogue, ElementKind.Transition];

    private readonly List<ScriptDocumentView> documents = [];
    private readonly Dictionary<ScriptDocumentView, TabViewItem> tabItems = [];
    private readonly Dictionary<ScriptDocumentView, Action> stateHandlers = [];
    private const string TabDataFormat = "Scripter.Tab";
    /// <summary>Kept and recolored, so that what uses them follows a change of mode without being set again.</summary>
    private readonly SolidColorBrush surfaceBrush = new(), stripBrush = new();
    private ScriptDocumentView? current;
    private bool closingConfirmed;
    private bool dialogOpen;
    internal bool IsDialogOpen => dialogOpen;
    private bool switching;
    private EditorTheme? appliedTheme;
    private bool appliedDark;
    private ScriptPrinter? printer;

    private DropDownButton? elementButton;
    private TextBlock? elementLabel;
    private readonly List<RadioMenuFlyoutItem> themeItems = [];
    private readonly List<RadioMenuFlyoutItem> pageItems = [];
    private AppBarToggleButton? previewButton;
    private readonly List<RadioMenuFlyoutItem> numberingItems = [];
    private ToggleMenuFlyoutItem? printHeaderItem, focusItem;
    private AppBarToggleButton? focusButton;
    private MenuFlyoutItem? restoreViewedItem;
    private ToggleMenuFlyoutItem? sidebarItem;
    private MenuFlyoutSubItem? recentMenu;
    private ToggleMenuFlyoutItem? dualDialogueItem;

    private static AppSettings Settings => AppSettings.Current;

    /// <param name="withDocument">False for a window that a torn out tab is about to arrive in.</param>
    public ScriptWindow(string? path, bool withDocument = true)
    {
        InitializeComponent();
        SetUpWindow();
        BuildMenu();
        BuildToolbar();
        if (withDocument) AddDocument(new ScriptDocumentView(this, path));
        ApplyChrome();

        Root.ActualThemeChanged += (_, _) =>
        {
            // The system switched modes. A refresh of the resources also passes through here, without any change.
            if (IsDark == appliedDark) return;
            ApplyChrome();
            foreach (var document in documents) document.ApplyTheme();
            // The text box repaints its text in the new mode's own color when it gets there, after this.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                foreach (var document in documents) document.RestyleText();
            });
        };
#if DEBUG
        // For checking a switch of the system's mode while running, without changing the system's setting.
        if (Environment.GetEnvironmentVariable("SCRIPTER_FLIP") == "1")
        {
            var flip = DispatcherQueue.CreateTimer();
            flip.Interval = TimeSpan.FromSeconds(7);
            flip.IsRepeating = false;
            flip.Tick += (_, _) => Root.RequestedTheme = IsDark ? ElementTheme.Light : ElementTheme.Dark;
            flip.Start();
        }
#endif
        AppSettings.Changed += OnSettingsChanged;
        Closed += (_, _) => AppSettings.Changed -= OnSettingsChanged;
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) App.NoteActive(this);
        };
        Root.Loaded += (_, _) =>
        {
            FitDragRegion();
            current?.FocusEditor();
        };
    }

    /// <summary>The document on show.</summary>
    public new ScriptDocumentView Current => current!;
    public IReadOnlyList<ScriptDocumentView> Documents => documents;
    public bool IsDark => Root.ActualTheme == ElementTheme.Dark;
    public nint Handle => WindowNative.GetWindowHandle(this);
    public ScriptPrinter Printer => printer ??= new ScriptPrinter(Handle);

    private void SetUpWindow()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(DragRegion);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Standard;
        string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "Scripter.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            // A whole line of 60 columns fits at the default text size, beside a sidebar of the default width.
            presenter.PreferredMinimumWidth = 850;
            presenter.PreferredMinimumHeight = 520;
        }
        double scale = GetDpi() / 96.0;
        AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1120 * scale), (int)(800 * scale)));
        AppWindow.Closing += OnClosing;

        SearchBox.PlaceholderText = L("Keresés");
        SearchBox.TextChanged += OnSearchTextChanged;
        SearchBox.QuerySubmitted += (_, _) =>
        {
            // The magnifying glass submits too, but here it opens a menu.
            if (searchMenu?.IsOpen != true) Current.EditorView.StepOccurrence(1, takeFocus: false);
        };
        SearchBox.PreviewKeyDown += OnSearchKeyDown;
        SearchBox.Loaded += (_, _) => AttachSearchMenu();

        ToolTipService.SetToolTip(SidebarToggle, L("Oldalsáv") + " (Ctrl+Shift+B)");
        SidebarToggle.Click += (_, _) => ToggleSidebar();
        Tabs.AddTabButtonClick += (_, _) => NewTab();
        Tabs.TabCloseRequested += (sender, e) => { _ = CloseTabAsync(DocumentOf(e.Tab)); };
        // Plain drag and drop rather than the tab view's live tear-out, which also takes a drag of the
        // title bar for a drag of the selected tab, and pulls it out of the window.
        Tabs.TabDragStarting += (_, e) =>
        {
            App.BeginTabDrag(e.Tab, this);
            e.Data.SetData(TabDataFormat, "tab");
            e.Data.RequestedOperation = DataPackageOperation.Move;
        };
        Tabs.TabDragCompleted += (_, _) => App.EndTabDrag();
        Tabs.TabStripDragOver += OnHeaderDragOver;
        Tabs.TabStripDrop += OnHeaderDrop;
        // The whole header takes a tab from another window, not just the tabs: the empty part of the strip and the menu row.
        foreach (var target in new UIElement[] { Tabs, CommandRow })
        {
            target.AllowDrop = true;
            target.DragOver += OnHeaderDragOver;
            target.Drop += OnHeaderDrop;
        }
        Tabs.TabDroppedOutside += (_, e) =>
        {
            // The only tab of a window is already in a window of its own, and the window's own header is not "outside".
            if (documents.Count < 2 || CursorIsOverHeader()) return;
            var document = DocumentOf(e.Tab);
            DispatcherQueue.TryEnqueue(() => TearOut(document));
        };
        Tabs.SelectionChanged += (_, _) =>
        {
            if (!switching && Tabs.SelectedItem is TabViewItem item) Show(DocumentOf(item));
        };
        Root.PreviewKeyDown += OnRootPreviewKeyDown;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);
    private uint GetDpi() => GetDpiForWindow(Handle);

    /// <summary>Keeps room to grab the window beside the tabs, and clear of the caption buttons.</summary>
    private void FitDragRegion()
    {
        double scale = GetDpi() / 96.0;
        DragRegion.MinWidth = AppWindow.TitleBar.RightInset / scale + 48;
    }

    // MARK: Tabs

    private ScriptDocumentView DocumentOf(object tab) => tabItems.First(p => ReferenceEquals(p.Value, tab)).Key;

    public ScriptDocumentView NewTab()
    {
        var document = new ScriptDocumentView(this, null);
        AddDocument(document);
        return document;
    }

    /// <summary>Opening a file replaces the blank document the window may have started with, as in Notepad.</summary>
    public void OpenTab(string path)
    {
        var blank = documents.Where(d => d.IsUntouchedUntitled).ToList();
        AddDocument(new ScriptDocumentView(this, path));
        foreach (var document in blank) RemoveDocument(document);
    }

    private bool Holds(object tab) => tabItems.Values.Any(item => ReferenceEquals(item, tab));

    private void AddDocument(ScriptDocumentView document, int? index = null)
    {
        documents.Add(document);
        document.SetShown(false);
        document.SetChrome(surfaceBrush);
        DocumentHost.Children.Add(document);
        var item = new TabViewItem();
        tabItems[document] = item;
        if (index is int at) Tabs.TabItems.Insert(Math.Clamp(at, 0, Tabs.TabItems.Count), item);
        else Tabs.TabItems.Add(item);
        Action handler = () =>
        {
            UpdateTab(document);
            if (ReferenceEquals(document, current)) RefreshCommands();
        };
        stateHandlers[document] = handler;
        document.StateChanged += handler;
        UpdateTab(document);
        Show(document);
    }

    private void RemoveDocument(ScriptDocumentView document)
    {
        var item = tabItems[document];
        int index = documents.IndexOf(document);
        documents.Remove(document);
        tabItems.Remove(document);
        document.StateChanged -= stateHandlers[document];
        stateHandlers.Remove(document);
        switching = true;
        Tabs.TabItems.Remove(item);
        switching = false;
        DocumentHost.Children.Remove(document);
        if (ReferenceEquals(document, current))
        {
            current = null;
            if (documents.Count > 0) Show(documents[Math.Min(index, documents.Count - 1)]);
        }
        App.RecordSession();
    }

    private void OnHeaderDragOver(object sender, DragEventArgs e)
    {
        // Within a window the strip reorders by itself.
        if (App.DraggedTab is { } dragged && !ReferenceEquals(dragged.Source, this)) e.AcceptedOperation = DataPackageOperation.Move;
    }

    private void OnHeaderDrop(object sender, DragEventArgs e)
    {
        if (App.DraggedTab is not { } dragged || ReferenceEquals(dragged.Source, this)) return;
        int index = Tabs.TabItems.Count;
        for (int i = 0; i < Tabs.TabItems.Count; i++)
        {
            if (Tabs.TabItems[i] is TabViewItem item && e.GetPosition(item).X < item.ActualWidth / 2)
            {
                index = i;
                break;
            }
        }
        // The event can come by two ways, from the strip and from the tab view around it.
        App.EndTabDrag();
        // After the drop has finished, as the tab is still the source of it now.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (dragged.Source.Holds(dragged.Tab)) dragged.Source.MoveDocument(dragged.Source.DocumentOf(dragged.Tab), this, index);
            Activate();
        });
    }

    /// <summary>The part of the title bar that moves the window takes no drops, so while a tab from elsewhere is
    /// on its way, a single pixel plays that part. The window cannot be moved during a drag anyway.</summary>
    internal void SetAcceptingTab(bool accepting) => SetTitleBar(accepting ? CaptionStub : DragRegion);

    /// <summary>For the self-test: the size of the area that moves the window, in square pixels.</summary>
    internal long CaptionArea =>
        Microsoft.UI.Input.InputNonClientPointerSource.GetForWindowId(AppWindow.Id).GetRegionRects(Microsoft.UI.Input.NonClientRegionKind.Caption)
            .Sum(r => (long)r.Width * r.Height);

    private bool CursorIsOverHeader()
    {
        if (!GetCursorPos(out var at)) return false;
        double scale = GetDpi() / 96.0;
        var place = AppWindow.Position;
        return at.X >= place.X && at.X < place.X + AppWindow.Size.Width
            && at.Y >= place.Y && at.Y < place.Y + (Tabs.ActualHeight + CommandRow.ActualHeight) * scale;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out CursorPoint point);

    /// <summary>A tab dropped away from any tab strip gets a window of its own, there where it was dropped.</summary>
    private void TearOut(ScriptDocumentView document)
    {
        var window = App.NewHiddenWindow();
        if (GetCursorPos(out var at)) window.AppWindow.Move(new Windows.Graphics.PointInt32(Math.Max(0, at.X - 120), Math.Max(0, at.Y - 20)));
        MoveDocument(document, window);
        window.Activate();
    }

    /// <summary>The document goes to the other window as it is, with the text, selection and undo in them.
    /// A window that gives up its last tab closes.</summary>
    public void MoveDocument(ScriptDocumentView document, ScriptWindow target, int? index = null)
    {
        RemoveDocument(document);
        document.MoveTo(target);
        // A new tab rather than the old one, which would keep the look it had while being dragged.
        target.AddDocument(document, index);
        target.ApplyChrome();
        if (target.AppWindow.IsVisible) target.Activate();
        App.RecordSession();
        if (documents.Count == 0)
        {
            closingConfirmed = true;
            DispatcherQueue.TryEnqueue(Close);
        }
    }

    public void Show(ScriptDocumentView document)
    {
        bool changed = !ReferenceEquals(current, document);
        document.SetShown(true);
        if (changed) current?.SetShown(false);
        current = document;
        switching = true;
        Tabs.SelectedItem = tabItems[document];
        switching = false;
        RefreshCommands();
        // Each document has its own search.
        string query = document.IsFinding ? "" : document.EditorView.SearchQuery ?? "";
        if (SearchBox.Text != query) SearchBox.Text = query;
        if (changed) DispatcherQueue.TryEnqueue(() => { if (ReferenceEquals(current, document)) document.FocusEditor(); });
    }

    private void StepTab(int step)
    {
        if (documents.Count < 2) return;
        var order = Tabs.TabItems.Select(DocumentOf).ToList();
        Show(order[(order.IndexOf(Current) + step + order.Count) % order.Count]);
    }

    private void UpdateTab(ScriptDocumentView document)
    {
        var item = tabItems[document];
        item.Header = (document.IsDirty ? "● " : "") + document.DisplayName;
        ToolTipService.SetToolTip(item, document.FilePath ?? document.DisplayName);
    }

    /// <summary>What shows the state of the current document: the window's title and the commands.</summary>
    private void RefreshCommands()
    {
        var document = current;
        if (document == null) return;
        AppWindow.Title = (document.IsDirty ? "● " : "") + document.DisplayName + " - Scripter";
        if (elementLabel != null) elementLabel.Text = document.EditorView.CurrentKind.DisplayName();
        if (elementButton != null) elementButton.IsEnabled = !document.IsCoveringEditor;
        if (previewButton != null) previewButton.IsChecked = document.IsPreviewing;
        if (restoreViewedItem != null) restoreViewedItem.IsEnabled = document.IsViewingSnapshot;
        // A character selection or Esc in the text ended the search.
        if ((document.EditorView.SearchQuery == null || document.IsFinding) && SearchBox.Text.Length != 0) SearchBox.Text = "";
    }

    private void OnSettingsChanged()
    {
        ApplyChrome();
        foreach (var document in documents) document.ApplySettings();
        foreach (var item in themeItems) item.IsChecked = (string)item.Tag == Settings.EditorTheme;
        foreach (var item in pageItems) item.IsChecked = (string)item.Tag == Settings.PageFormat;
        foreach (var item in numberingItems) item.IsChecked = (PageNumbering)item.Tag == Settings.PageNumbering;
        if (printHeaderItem != null) printHeaderItem.IsChecked = Settings.PrintHeader;
        if (focusItem != null) focusItem.IsChecked = Settings.FocusMode;
        if (focusButton != null) focusButton.IsChecked = Settings.FocusMode;
    }

    /// <summary>The selected theme on the window itself. White Sheet stays the plain Windows look, with Mica.</summary>
    private void ApplyChrome()
    {
        var theme = EditorTheme.Named(Settings.EditorTheme);
        bool changed = appliedTheme != null && (!ReferenceEquals(appliedTheme, theme) || appliedDark != IsDark);
        appliedTheme = theme;
        appliedDark = IsDark;
        ThemeChrome.Apply(theme, IsDark);
        var bar = AppWindow.TitleBar;
        if (!theme.TintsWindow)
        {
            if (SystemBackdrop is not MicaBackdrop) SystemBackdrop = new MicaBackdrop();
            // A veil of white over the Mica on everything but the strip: the selected tab
            // is the same color as the row under it, and the strip stays a shade darker.
            surfaceBrush.Color = Windows.UI.Color.FromArgb((byte)(IsDark ? 0x12 : 0x80), 255, 255, 255);
            Root.Background = null;
            CommandRow.Background = surfaceBrush;
            Tabs.Resources["TabViewItemHeaderBackgroundSelected"] = surfaceBrush;
            bar.ButtonForegroundColor = bar.ButtonHoverForegroundColor = bar.ButtonInactiveForegroundColor = bar.ButtonPressedForegroundColor = null;
            bar.ButtonHoverBackgroundColor = bar.ButtonPressedBackgroundColor = null;
            foreach (var document in documents) document.SetChrome(surfaceBrush);
        }
        else
        {
            var colors = theme.Chrome(IsDark);
            SystemBackdrop = null;
            surfaceBrush.Color = ThemeChrome.ToColor(colors.Surface);
            stripBrush.Color = ThemeChrome.ToColor(colors.Strip);
            Root.Background = stripBrush;
            CommandRow.Background = surfaceBrush;
            Tabs.Resources["TabViewItemHeaderBackgroundSelected"] = surfaceBrush;
            var ink = ThemeChrome.ToColor(colors.Text);
            bar.ButtonForegroundColor = bar.ButtonHoverForegroundColor = bar.ButtonPressedForegroundColor = ink;
            bar.ButtonInactiveForegroundColor = ThemeChrome.ToColor(colors.Secondary);
            bar.ButtonHoverBackgroundColor = ThemeChrome.ToColor(colors.Divider);
            bar.ButtonPressedBackgroundColor = ThemeChrome.ToColor(colors.Divider);
            foreach (var document in documents) document.SetChrome(surfaceBrush);
        }
        // Last: the controls look their resources up here, so the tab's color has to be in place by now.
        if (changed) ThemeChrome.Refresh(Root);
    }

    /// <summary>After a menu has closed, so that writing can go on where it stopped.</summary>
    private void ReturnToText() => DispatcherQueue.TryEnqueue(() => current?.FocusEditor());

    private void ToggleSidebar()
    {
        Settings.SidebarVisible = !Settings.SidebarVisible;
        Settings.Save();
        foreach (var document in documents) document.SetSidebarVisible(Settings.SidebarVisible, animate: ReferenceEquals(document, current));
        if (sidebarItem != null) sidebarItem.IsChecked = Settings.SidebarVisible;
    }

    private void ToggleFocusMode()
    {
        Settings.FocusMode = !Settings.FocusMode;
        AppSettings.NotifyChanged();
        ReturnToText();
    }

    public void SetSidebarWidth(double width)
    {
        foreach (var document in documents) document.SetSidebarWidth(width);
    }

    // MARK: Search

    private void FocusSearch() => SearchBox.Focus(FocusState.Keyboard);

    /// <summary>What was typed in the header moves into the bar, where it can be replaced as well.</summary>
    private void FindAndReplace()
    {
        string query = SearchBox.Text;
        Current.OpenFindBar(query);
        RefreshCommands();
    }

    private MenuFlyout? searchMenu;

    /// <summary>The magnifying glass of the field opens a menu. It is a part of the field's template, so it is there once the field is.</summary>
    private void AttachSearchMenu()
    {
        if (FindDescendant(SearchBox, "QueryButton") is not Button button || button.Flyout != null) return;
        searchMenu = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        // After the menu has closed and given the focus back.
        searchMenu.Items.Add(Item(L("Keresés"), () => DispatcherQueue.TryEnqueue(FocusSearch), "Ctrl+F"));
        searchMenu.Items.Add(Item(L("Keresés és csere…"), FindAndReplace, "Ctrl+H"));
        button.Flyout = searchMenu;
    }

    private static FrameworkElement? FindDescendant(DependencyObject parent, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && element.Name == name) return element;
            if (FindDescendant(child, name) is { } deeper) return deeper;
        }
        return null;
    }

    private void OnSearchTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (current == null) return;
        string text = sender.Text;
        var editor = current.EditorView;
        // The bar with the replace row has emptied the field, and goes on with the search by itself.
        if (current.IsFinding && text.Length == 0) return;
        if (current.IsFinding) current.CloseFindBar(toText: false);
        if (text == (editor.SearchQuery ?? "")) return;
        if (text.Length != 0) current.UncoverEditor();
        editor.Search(text);
    }

    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            SearchBox.Text = "";
            Current.EditorView.Search("");
            Current.FocusEditor();
        }
    }

    private void FindNext(bool forward) => Current.EditorView.FindNext(forward);

    private bool InTextBox => FocusManager.GetFocusedElement(Root.XamlRoot) is TextBox;

    // MARK: Files

    private async Task OpenAsync()
    {
        foreach (string path in await PickFilesAsync(Handle))
        {
            App.NoteActive(this);
            App.OpenFile(path);
        }
    }

    public static async Task<IReadOnlyList<string>> PickFilesAsync(nint window)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add(".fountain");
        picker.FileTypeFilter.Add(".fdx");
        picker.FileTypeFilter.Add(".txt");
        picker.FileTypeFilter.Add("*");
        InitializeWithWindow.Initialize(picker, window);
        var files = await picker.PickMultipleFilesAsync();
        return files.Select(f => f.Path).ToList();
    }

    // MARK: Closing

    /// <summary>The tab's close button and Ctrl+W: asks about unsaved changes, and the last tab takes the window with it.</summary>
    public async Task CloseTabAsync(ScriptDocumentView document)
    {
        if (document.IsDirty)
        {
            Show(document);
            if (!await ConfirmCloseAsync(document)) return;
        }
        if (documents.Count == 1)
        {
            closingConfirmed = true;
            App.RecordSession();
            Close();
            return;
        }
        RemoveDocument(document);
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (closingConfirmed || !documents.Any(d => d.IsDirty)) return;
        args.Cancel = true;
        _ = CloseAllAsync();
    }

    /// <summary>Close() itself skips the Closing event, which only the title bar's button and Alt+F4 raise.</summary>
    private async Task CloseAllAsync()
    {
        if (dialogOpen) return;
        foreach (var document in documents.Where(d => d.IsDirty).ToList())
        {
            Show(document);
            if (!await ConfirmCloseAsync(document)) return;
        }
        closingConfirmed = true;
        Close();
    }

    public async Task<bool> ConfirmCloseAsync(ScriptDocumentView document)
    {
        if (dialogOpen) return false;
        var choice = await RunDialogAsync(() => Dialogs.AskSaveAsync(Root.XamlRoot, document.DisplayName));
        if (choice == Dialogs.SaveChoice.Cancel) return false;
        return choice != Dialogs.SaveChoice.Save || await document.SaveAsync();
    }

    /// <summary>A window a drag asked for and never used: there is nothing in it to save.</summary>
    internal void CloseIfEmpty()
    {
        if (documents.Count != 0) return;
        closingConfirmed = true;
        Close();
    }

    /// <summary>In the order of the tabs. A screenplay without a file has nothing to be opened from: only a blank one is left of it.</summary>
    internal RestartState.WindowState StateForRestart()
    {
        var shown = Tabs.TabItems.Select(DocumentOf).Where(d => d.FilePath != null).ToList();
        bool maximized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        var place = new RestartState.Place(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height, maximized);
        if (shown.Count == 0) return new(place, [new(null, 0, 0)], 0);
        return new(place, [.. shown.Select(d => new RestartState.Tab(d.FilePath, d.EditorView.CaretPosition, d.EditorView.VerticalOffset))], Math.Max(0, shown.IndexOf(Current)));
    }

    internal void Put(RestartState.Place place)
    {
        // A minimized window is far outside every screen.
        if (place.X > -30_000 && !place.Maximized) AppWindow.MoveAndResize(new(place.X, place.Y, place.Width, place.Height));
        if (!place.Maximized || AppWindow.Presenter is not OverlappedPresenter presenter) return;
        // To the screen it was on first.
        AppWindow.Move(new(place.X + 40, place.Y + 40));
        presenter.Maximize();
    }

    /// <summary>For a restart, which has asked already, and for the self-test, which has no one to answer the dialogs.</summary>
    internal void CloseWithoutAsking()
    {
        closingConfirmed = true;
        Close();
    }

    private Task ShowAboutAsync() => RunDialogAsync(async () =>
    {
        await Dialogs.ShowAboutAsync(Root.XamlRoot);
        return true;
    });

    public Task ShowError(string title, string message) =>
        RunDialogAsync(async () =>
        {
            await Dialogs.InfoAsync(Root.XamlRoot, title, message);
            return true;
        });

    /// <summary>The system allows one content dialog at a time in a window; shortcuts wait for it too.</summary>
    public async Task<T> RunDialogAsync<T>(Func<Task<T>> show)
    {
        if (dialogOpen) return default!;
        dialogOpen = true;
        try
        {
            return await show();
        }
        finally
        {
            dialogOpen = false;
            current?.FocusEditor();
        }
    }

    // MARK: Menu

    internal static MenuFlyoutItem Item(string text, Action action, string? shortcut = null, string? glyph = null)
    {
        var item = new MenuFlyoutItem { Text = text };
        if (shortcut != null) item.KeyboardAcceleratorTextOverride = shortcut;
        if (glyph != null) item.Icon = new FontIcon { Glyph = glyph };
        item.Click += (_, _) => action();
        return item;
    }

    private void BuildMenu()
    {
        var file = new MenuBarItem { Title = L("Fájl") };
        file.Items.Add(Item(L("Új"), () => NewTab(), "Ctrl+N", ""));
        file.Items.Add(Item(L("Megnyitás…"), () => _ = OpenAsync(), "Ctrl+O", ""));
        file.Items.Add(Item(L("Új ablak"), App.NewWindow, "Ctrl+Shift+N"));
        recentMenu = new MenuFlyoutSubItem { Text = L("Legutóbbiak"), Icon = new FontIcon { Glyph = "" } };
        file.Items.Add(recentMenu);
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Item(L("Mentés"), () => _ = Current.SaveAsync(), "Ctrl+S", ""));
        file.Items.Add(Item(L("Mentés másként…"), () => _ = Current.SaveAsAsync(), "Ctrl+Shift+S", ""));
        file.Items.Add(Item(L("Exportálás PDF-be…"), () => _ = Current.ExportPdfAsync(), "Ctrl+Shift+E", ""));
        file.Items.Add(Item(L("Exportálás Final Draft formátumba…"), () => _ = Current.ExportFinalDraftAsync()));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Item(L("Nyomtatás…"), () => _ = Current.PrintAsync(), "Ctrl+P", ""));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Item(L("Beállítások…"), SettingsWindow.Open, "Ctrl+,", "\uE713"));
        file.Items.Add(new MenuFlyoutSeparator());
        file.Items.Add(Item(L("Bezárás"), () => _ = CloseTabAsync(Current), "Ctrl+W"));
        MainMenu.Items.Add(file);
        file.PointerEntered += (_, _) => RefreshRecentMenu();
        file.GotFocus += (_, _) => RefreshRecentMenu();
        RefreshRecentMenu();

        var edit = new MenuBarItem { Title = L("Szerkesztés") };
        edit.Items.Add(Item(L("Visszavonás"), () => Current.Undo(), "Ctrl+Z", ""));
        edit.Items.Add(Item(L("Mégis"), () => Current.Redo(), "Ctrl+Y", ""));
        edit.Items.Add(new MenuFlyoutSeparator());
        edit.Items.Add(Item(L("Kivágás"), () => { if (!Current.IsCoveringEditor) Current.EditorView.Cut(); }, "Ctrl+X", ""));
        edit.Items.Add(Item(L("Másolás"), () => Current.ShownEditor.Copy(), "Ctrl+C", ""));
        edit.Items.Add(Item(L("Beillesztés"), () => { if (!Current.IsCoveringEditor) Current.EditorView.PasteFromClipboard(); }, "Ctrl+V", ""));
        edit.Items.Add(Item(L("Összes kijelölése"), () => Current.ShownEditor.SelectAll(), "Ctrl+A", ""));
        edit.Items.Add(new MenuFlyoutSeparator());
        edit.Items.Add(ScriptEditorView.FormatMenu(markup => Current.ApplyMarkup(markup)));
        edit.Items.Add(new MenuFlyoutSeparator());
        edit.Items.Add(Item(L("Keresés…"), FocusSearch, "Ctrl+F", ""));
        edit.Items.Add(Item(L("Keresés és csere…"), FindAndReplace, "Ctrl+H"));
        edit.Items.Add(Item(L("Következő találat"), () => FindNext(true), "F3"));
        edit.Items.Add(Item(L("Előző találat"), () => FindNext(false), "Shift+F3"));
        MainMenu.Items.Add(edit);

        var view = new MenuBarItem { Title = L("Nézet") };
        sidebarItem = new ToggleMenuFlyoutItem { Text = L("Oldalsáv"), KeyboardAcceleratorTextOverride = "Ctrl+Shift+B", IsChecked = Settings.SidebarVisible };
        sidebarItem.Click += (_, _) => ToggleSidebar();
        view.Items.Add(sidebarItem);
        focusItem = new ToggleMenuFlyoutItem { Text = L("Fókusz mód"), KeyboardAcceleratorTextOverride = "Ctrl+Shift+F", IsChecked = Settings.FocusMode };
        focusItem.Click += (_, _) => ToggleFocusMode();
        view.Items.Add(focusItem);
        view.Items.Add(new MenuFlyoutSeparator());
        view.Items.Add(Item(L("Nagyítás"), () => Current.Zoom(1), "Ctrl++", ""));
        view.Items.Add(Item(L("Kicsinyítés"), () => Current.Zoom(-1), "Ctrl+-", ""));
        view.Items.Add(Item(L("Alapméret"), () => Current.ResetZoom(), "Ctrl+0", ""));
        view.Items.Add(new MenuFlyoutSeparator());
        var appearance = new MenuFlyoutSubItem { Text = L("Megjelenés"), Icon = new FontIcon { Glyph = "" } };
        foreach (var item in ThemeMenuItems("menu")) appearance.Items.Add(item);
        view.Items.Add(appearance);
        MainMenu.Items.Add(view);

        var script = new MenuBarItem { Title = L("Forgatókönyv") };
        for (int i = 0; i < ElementChoices.Length; i++)
        {
            var kind = ElementChoices[i];
            script.Items.Add(Item(kind.DisplayName(), () => Current.SetElement(kind), $"Ctrl+{i + 1}"));
        }
        // Checked on the second speech of a pair; gray where there is no speech right before to pair it with.
        dualDialogueItem = new ToggleMenuFlyoutItem { Text = L("Kettős párbeszéd"), KeyboardAcceleratorTextOverride = "Ctrl+Shift+D" };
        dualDialogueItem.Click += (_, _) =>
        {
            Current.ToggleDualDialogue();
            RefreshDualDialogueItem();
        };
        script.Items.Add(dualDialogueItem);
        script.PointerEntered += (_, _) => RefreshDualDialogueItem();
        script.GotFocus += (_, _) => RefreshDualDialogueItem();
        script.Items.Add(new MenuFlyoutSeparator());
        script.Items.Add(Item(L("Címlap…"), () => _ = Current.EditTitlePageAsync(), "Ctrl+Shift+T", ""));
        script.Items.Add(Item(L("Előnézet be/ki"), () => Current.TogglePreview(), "Ctrl+Shift+R", ""));
        var pageSize = new MenuFlyoutSubItem { Text = L("Oldalméret") };
        foreach (var format in new[] { PageFormat.A4, PageFormat.Letter })
        {
            var item = new RadioMenuFlyoutItem { Text = format.Name, GroupName = "page", Tag = format.Name, IsChecked = Settings.PageFormat == format.Name };
            item.Click += (_, _) =>
            {
                Settings.PageFormat = format.Name;
                AppSettings.NotifyChanged();
                ReturnToText();
            };
            pageItems.Add(item);
            pageSize.Items.Add(item);
        }
        script.Items.Add(pageSize);
        var numbering = new MenuFlyoutSubItem { Text = L("Oldalszámok") };
        foreach (var (choice, name) in new[] { (PageNumbering.None, "Nincs"), (PageNumbering.FromSecond, "A második oldaltól"), (PageNumbering.All, "Minden oldalon") })
        {
            var item = new RadioMenuFlyoutItem { Text = L(name), GroupName = "numbering", Tag = choice, IsChecked = Settings.PageNumbering == choice };
            item.Click += (_, _) =>
            {
                Settings.PageNumbering = choice;
                AppSettings.NotifyChanged();
                ReturnToText();
            };
            numberingItems.Add(item);
            numbering.Items.Add(item);
        }
        script.Items.Add(numbering);
        printHeaderItem = new ToggleMenuFlyoutItem { Text = L("Dokumentumnév a lapok tetején"), IsChecked = Settings.PrintHeader };
        printHeaderItem.Click += (_, _) =>
        {
            Settings.PrintHeader = printHeaderItem.IsChecked;
            AppSettings.NotifyChanged();
            ReturnToText();
        };
        script.Items.Add(printHeaderItem);
        script.Items.Add(new MenuFlyoutSeparator());
        script.Items.Add(Item(L("Jelenetszámok rögzítése"), () => Current.SetSceneNumbersLocked(true)));
        script.Items.Add(Item(L("Rögzített jelenetszámok törlése"), () => Current.SetSceneNumbersLocked(false)));
        script.Items.Add(new MenuFlyoutSeparator());
        script.Items.Add(Item(L("Új pillanatkép…"), () => _ = Current.NewSnapshotAsync(), "Ctrl+Shift+P", ""));
        restoreViewedItem = Item(L("Visszaállítás a megnyitott pillanatképből…"), () => Current.RestoreViewed());
        restoreViewedItem.IsEnabled = false;
        script.Items.Add(restoreViewedItem);
        MainMenu.Items.Add(script);

        var help = new MenuBarItem { Title = L("Súgó") };
        help.Items.Add(Item(L("Scripter súgó"), HelpWindow.Open, "F1", ""));
        help.Items.Add(Item(L("Mintaforgatókönyv megnyitása"), App.OpenSample));
        help.Items.Add(new MenuFlyoutSeparator());
        help.Items.Add(Item(L("Frissítések keresése…"), SettingsWindow.CheckForUpdates));
        help.Items.Add(Item(L("A Scripter névjegye"), () => _ = ShowAboutAsync()));
        MainMenu.Items.Add(help);

        // Alt + the first letter, as in every Windows menu.
        var used = new HashSet<string>();
        foreach (var menu in MainMenu.Items)
        {
            string? key = menu.Title.Select(c => c.ToString().ToUpperInvariant()).FirstOrDefault(c => char.IsLetter(c[0]) && !used.Contains(c));
            if (key == null) continue;
            used.Add(key);
            menu.AccessKey = key;
        }
    }

    private void RefreshDualDialogueItem()
    {
        if (dualDialogueItem == null || current == null) return;
        var state = current.DualDialogue;
        dualDialogueItem.IsChecked = state.IsOn;
        dualDialogueItem.IsEnabled = state.IsAvailable;
    }

    private void RefreshRecentMenu()
    {
        if (recentMenu == null) return;
        recentMenu.Items.Clear();
        var recents = Settings.RecentFiles.Where(File.Exists).Take(10).ToList();
        foreach (string path in recents)
        {
            recentMenu.Items.Add(Item(Path.GetFileName(path), () => App.OpenFile(path)));
        }
        recentMenu.IsEnabled = recents.Count > 0;
    }

    private IEnumerable<RadioMenuFlyoutItem> ThemeMenuItems(string group)
    {
        foreach (var theme in EditorTheme.All)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = theme.DisplayName,
                GroupName = "theme-" + group,
                Tag = theme.Id,
                IsChecked = Settings.EditorTheme == theme.Id,
                Icon = Swatch(theme),
            };
            item.Click += (_, _) =>
            {
                Settings.EditorTheme = theme.Id;
                AppSettings.NotifyChanged();
                ReturnToText();
            };
            themeItems.Add(item);
            yield return item;
        }
    }

    private void BuildToolbar()
    {
        var elementFlyout = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        foreach (var kind in ElementChoices) elementFlyout.Items.Add(Item(kind.DisplayName(), () => Current.SetElement(kind)));
        // Fixed, wide enough for the longest type, so the toolbar does not shift while typing.
        double longest = ElementChoices.Max(kind =>
        {
            var sample = new TextBlock { Text = kind.DisplayName() };
            sample.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            return sample.DesiredSize.Width;
        });
        elementLabel = new TextBlock { Width = Math.Clamp(Math.Ceiling(longest) + 2, 92, 140), TextTrimming = TextTrimming.CharacterEllipsis };
        elementButton = new DropDownButton { Content = elementLabel, Flyout = elementFlyout, Height = 32, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        ToolTipService.SetToolTip(elementButton, L("Az aktuális sor típusa"));
        Tools.PrimaryCommands.Add(new AppBarElementContainer { Content = elementButton, VerticalContentAlignment = VerticalAlignment.Center });

        AppBarButton Command(string label, string glyph, string tip, Action action)
        {
            var button = new AppBarButton { Label = label, Icon = new FontIcon { Glyph = glyph }, Width = ToolWidth, AllowFocusOnInteraction = false };
            ToolTipService.SetToolTip(button, tip);
            button.Click += (_, _) => action();
            Tools.PrimaryCommands.Add(button);
            return button;
        }

        Command(L("Kicsinyítés"), "", L("Kicsinyítés (⌘-)"), () => Current.Zoom(-1));
        Command(L("Alapméret"), "", L("Alapértelmezett betűméret (⌘0)"), () => Current.ResetZoom());
        Command(L("Nagyítás"), "", L("Nagyítás (⌘+)"), () => Current.Zoom(1));

        var themeFlyout = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        foreach (var item in ThemeMenuItems("toolbar")) themeFlyout.Items.Add(item);
        var themeButton = new AppBarButton { Label = L("Megjelenés"), Icon = new FontIcon { Glyph = "" }, Flyout = themeFlyout, Width = ToolWidth, AllowFocusOnInteraction = false };
        ToolTipService.SetToolTip(themeButton, L("A szerkesztő megjelenése"));
        Tools.PrimaryCommands.Add(themeButton);

        focusButton = new AppBarToggleButton { Label = L("Fókusz mód"), Icon = new FontIcon { Glyph = "" }, Width = ToolWidth, AllowFocusOnInteraction = false, IsChecked = Settings.FocusMode };
        ToolTipService.SetToolTip(focusButton, L("Fókusz mód (⇧⌘F)"));
        focusButton.Click += (_, _) => ToggleFocusMode();
        Tools.PrimaryCommands.Add(focusButton);

        Command(L("Címlap"), "", L("Címlap szerkesztése"), () => _ = Current.EditTitlePageAsync());

        previewButton = new AppBarToggleButton { Label = L("Előnézet"), Icon = new FontIcon { Glyph = "" }, Width = ToolWidth, AllowFocusOnInteraction = false };
        ToolTipService.SetToolTip(previewButton, L("Nyomdakész előnézet"));
        previewButton.Click += (_, _) => Current.TogglePreview();
        Tools.PrimaryCommands.Add(previewButton);

        var shareFlyout = new MenuFlyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedRight };
        shareFlyout.Items.Add(Item(L("Exportálás PDF-be…"), () => _ = Current.ExportPdfAsync(), glyph: ""));
        shareFlyout.Items.Add(Item(L("Exportálás Final Draft formátumba…"), () => _ = Current.ExportFinalDraftAsync()));
        shareFlyout.Items.Add(Item(L("Nyomtatás…"), () => _ = Current.PrintAsync(), glyph: ""));
        shareFlyout.Items.Add(new MenuFlyoutSeparator());
        shareFlyout.Items.Add(Item(L("Megosztás…"), () => _ = Current.ShareAsync(), glyph: ""));
        var shareButton = new AppBarButton { Label = L("Exportálás és megosztás"), Icon = new FontIcon { Glyph = "" }, Flyout = shareFlyout, Width = ToolWidth, AllowFocusOnInteraction = false };
        ToolTipService.SetToolTip(shareButton, L("Exportálás és megosztás"));
        Tools.PrimaryCommands.Add(shareButton);
        FitOverflow();
    }

    /// <summary>Narrower than the standard 68, so that all of them fit in a window of the starting size.</summary>
    private const double ToolWidth = 42;

    /// <summary>In the overflow menu a command is a row with its name, which the narrow width would leave empty.</summary>
    private void FitOverflow()
    {
        void SetWidths(bool open)
        {
            foreach (var command in Tools.PrimaryCommands.OfType<Control>().Where(c => c is AppBarButton or AppBarToggleButton))
            {
                bool inMenu = command is AppBarButton { IsInOverflow: true } or AppBarToggleButton { IsInOverflow: true };
                command.Width = open && inMenu ? double.NaN : ToolWidth;
            }
        }
        Tools.Opening += (_, _) => SetWidths(true);
        Tools.Closed += (_, _) => SetWidths(false);
    }

    private static bool Down(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>All shortcuts in one place, ahead of the text box, which has its own idea of Ctrl+1 and Ctrl+5.
    /// The right Alt on a Hungarian keyboard is Ctrl+Alt, which types `[`, `]` and more, so Alt rules a shortcut out.</summary>
    private void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool ctrl = Down(VirtualKey.Control), shift = Down(VirtualKey.Shift), alt = Down(VirtualKey.Menu);
        if (dialogOpen || alt) return;
        if (current is { IsPreviewing: true } && !InTextBox && current.PreviewView.Navigate(e.Key))
        {
            e.Handled = true;
            return;
        }
        e.Handled = HandleShortcut(e.Key, ctrl, shift, e.KeyStatus.WasKeyDown);
    }

    private bool systemWindowOpen;

    /// <summary>The system's file and print windows open once the keys of the shortcut are up, and only one at a time. Opened
    /// while Ctrl was still down, a file window could take every letter typed into it for a shortcut, and a held key
    /// repeating could open a second one behind the first.</summary>
    private bool OpenSystemWindow(VirtualKey key, bool repeat, Func<Task> show)
    {
        if (repeat || systemWindowOpen) return true;
        systemWindowOpen = true;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(15);
        timer.Tick += async (_, _) =>
        {
            if ((Down(VirtualKey.Control) || Down(VirtualKey.Shift) || Down(key)) && clock.ElapsedMilliseconds < 3000) return;
            timer.Stop();
            try
            {
                await show();
            }
            catch (Exception error)
            {
                App.WriteCrashLog(error.ToString());
            }
            finally
            {
                systemWindowOpen = false;
            }
        };
        timer.Start();
        return true;
    }

    private bool HandleShortcut(VirtualKey key, bool ctrl, bool shift, bool repeat = false)
    {
        if (key == VirtualKey.F3 && !ctrl)
        {
            FindNext(!shift);
            return true;
        }
        if (key == VirtualKey.F1 && !ctrl)
        {
            HelpWindow.Open();
            return true;
        }
        if (!ctrl) return false;
        if (key >= VirtualKey.Number1 && key <= VirtualKey.Number6 && !shift)
        {
            Current.SetElement(ElementChoices[key - VirtualKey.Number1]);
            return true;
        }
        const VirtualKey plus = (VirtualKey)0xBB, minus = (VirtualKey)0xBD, comma = (VirtualKey)0xBC;
        switch (key)
        {
            case comma when !shift: SettingsWindow.Open(); return true;
            case VirtualKey.N when !shift: NewTab(); return true;
            case VirtualKey.N: App.NewWindow(); return true;
            case VirtualKey.O when !shift: return OpenSystemWindow(key, repeat, OpenAsync);
            case VirtualKey.S when !shift: return OpenSystemWindow(key, repeat, () => Current.SaveAsync());
            case VirtualKey.S: return OpenSystemWindow(key, repeat, () => Current.SaveAsAsync());
            case VirtualKey.W when !shift: _ = CloseTabAsync(Current); return true;
            case VirtualKey.Tab: StepTab(shift ? -1 : 1); return true;
            case VirtualKey.P when !shift: return OpenSystemWindow(key, repeat, () => Current.PrintAsync());
            case VirtualKey.P: _ = Current.NewSnapshotAsync(); return true;
            case VirtualKey.E when shift: return OpenSystemWindow(key, repeat, () => Current.ExportPdfAsync());
            case VirtualKey.T when shift: _ = Current.EditTitlePageAsync(); return true;
            case VirtualKey.R when shift: Current.TogglePreview(); return true;
            case VirtualKey.B when shift: ToggleSidebar(); return true;
            case VirtualKey.D when shift && !InTextBox: Current.ToggleDualDialogue(); return true;
            case VirtualKey.F when !shift: FocusSearch(); return true;
            case VirtualKey.F: ToggleFocusMode(); return true;
            case VirtualKey.H when !shift: FindAndReplace(); return true;
            // Not for the text in a search field.
            case VirtualKey.B or VirtualKey.I or VirtualKey.U when !shift && !InTextBox:
                Current.ApplyMarkup(key == VirtualKey.B ? Markup.Bold : key == VirtualKey.I ? Markup.Italic : Markup.Underline);
                return true;
            case VirtualKey.M or VirtualKey.K or VirtualKey.C when shift && !InTextBox:
                Current.ApplyMarkup(key == VirtualKey.M ? Markup.Note : key == VirtualKey.K ? Markup.Boneyard : Markup.Centered);
                return true;
            case VirtualKey.G: FindNext(!shift); return true;
            // A text box such as the search field has its own undo.
            case VirtualKey.Z when InTextBox:
            case VirtualKey.Y when InTextBox:
                return false;
            case VirtualKey.Z when !shift: Current.Undo(); return true;
            case VirtualKey.Z:
            case VirtualKey.Y: Current.Redo(); return true;
            case VirtualKey.Add:
            case plus:
            case VirtualKey.Number3 when shift: // The + of a Hungarian keyboard.
                Current.Zoom(1);
                return true;
            case VirtualKey.Subtract:
            case minus:
                Current.Zoom(-1);
                return true;
            case VirtualKey.Number0:
            case VirtualKey.NumberPad0:
                Current.ResetZoom();
                return true;
        }
        return false;
    }

    /// <summary>A chip for the menus: the theme's paper and its ink, cut diagonally, in their light colors whatever the
    /// mode. Those are what tell the themes apart: the dark papers are all near black, which vanishes on a dark menu.</summary>
    private static ImageIcon Swatch(EditorTheme theme)
    {
        const int size = 48;
        const double half = size / 2.0;
        var bitmap = new WriteableBitmap(size, size);
        var pixels = new byte[size * size * 4];
        var palette = theme.Light;
        uint ink = palette.Text;
        if (!theme.TintsWindow && Application.Current.Resources["SystemAccentColor"] is Color accent)
            ink = (uint)(accent.R << 16 | accent.G << 8 | accent.B);
        double radius = half * 0.36, inner = half - radius - 1;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double px = x + 0.5, py = y + 0.5;
                // The signed distance to the edge of the rounded square, for soft edges.
                double qx = Math.Abs(px - half) - inner, qy = Math.Abs(py - half) - inner;
                double edge = Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0)) + Math.Min(Math.Max(qx, qy), 0) - radius;
                double cover = Math.Clamp(0.5 - edge, 0, 1);
                if (cover <= 0) continue;
                double share = Math.Clamp((px + py - size) / Math.Sqrt(2) + 0.5, 0, 1);
                double r = Blend(palette.Paper >> 16 & 0xFF, ink >> 16 & 0xFF, share);
                double g = Blend(palette.Paper >> 8 & 0xFF, ink >> 8 & 0xFF, share);
                double b = Blend(palette.Paper & 0xFF, ink & 0xFF, share);
                // A thin gray rim, visible on both a light and a dark menu.
                double rim = Math.Clamp(edge + 2.5, 0, 1) * 0.6;
                r = Blend(r, 128, rim);
                g = Blend(g, 128, rim);
                b = Blend(b, 128, rim);
                int p = (y * size + x) * 4;
                pixels[p] = (byte)(b * cover);
                pixels[p + 1] = (byte)(g * cover);
                pixels[p + 2] = (byte)(r * cover);
                pixels[p + 3] = (byte)(255 * cover);
            }
        }
        using (var stream = System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsStream(bitmap.PixelBuffer)) stream.Write(pixels);
        bitmap.Invalidate();
        return new ImageIcon { Source = bitmap, Width = 20, Height = 20 };
    }

    private static double Blend(double a, double b, double t) => a + (b - a) * t;
}

/// <summary>The resize cursor belongs to a protected member of UIElement, so it takes a helper class.</summary>
internal sealed class GripCursor : Microsoft.UI.Xaml.Controls.Grid
{
    private static readonly System.Reflection.PropertyInfo? Cursor =
        typeof(UIElement).GetProperty("ProtectedCursor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    public static void Set(UIElement element, bool resize) =>
        Cursor?.SetValue(element, InputSystemCursor.Create(resize ? InputSystemCursorShape.SizeWestEast : InputSystemCursorShape.Arrow));
}
