using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Scripter.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;
using static Scripter.Core.Strings;

namespace Scripter.App;

/// <summary>One open document, the content of one tab: the sidebar, the editor, the preview, the snapshots and the
/// status bubbles, with the file behind them. The window around it holds the tab strip, the menu and the command bar.</summary>
public sealed partial class ScriptDocumentView : UserControl
{
    private const double DefaultFontSize = 14;

    private static int lastId;
    /// <summary>What an assistant can call it by, as several may have the same name. It stays the same while the document is open.</summary>
    public string Id { get; } = "script" + ++lastId;
    public string? FilePath { get; private set; }
    private ScriptWindow host;
    private readonly SnapshotLibrary library;
    private string savedText;
    private bool snapshotsChanged;
    private byte[]? previewData;
    private ScriptSnapshot? viewedSnapshot;
    private readonly ScriptEditorView viewer = new(readOnly: true);
    private int sidebarTab;
    /// <summary>The snapshot the PDF's revision marks compare with, for this session.</summary>
    private Guid? revisionBase;

    /// <summary>The scenes, each followed by its notes.</summary>
    private readonly ObservableCollection<object> sceneRows = [];
    private readonly ObservableCollection<object> characterRows = [];
    private readonly ObservableCollection<SnapshotRow> snapshotRows = [];

    private static AppSettings Settings => AppSettings.Current;

    /// <summary>The name, the unsaved mark or the state of the commands has changed.</summary>
    public event Action? StateChanged;

    public ScriptDocumentView(ScriptWindow window, string? path)
    {
        host = window;
        string body = "";
        var snapshots = new List<ScriptSnapshot>();
        if (path != null)
        {
            (body, snapshots) = ScreenplayFile.Read(path);
            FilePath = path;
        }
        library = new SnapshotLibrary(snapshots);
        savedText = body;

        InitializeComponent();
        GettingFocus += (_, e) =>
        {
            // Not every move of the focus can be refused, as when a window loses it: TryCancel says so instead of throwing.
            if (!shown) e.TryCancel();
        };
        SnapshotHost.Children.Add(viewer);
        BuildSidebar();
        BuildEmptyHint();
        WireEditor();
        WireSnapshotView();
        WireFindBar();
        WireSidebarGrip();
        ContentHost.SizeChanged += (_, _) => FitStatus();
        SidebarColumn.Width = new GridLength(Settings.SidebarWidth);
        SetSidebarVisible(Settings.SidebarVisible);

        ApplySettings();
        Editor.Load(body);
        RefreshSnapshots();
        RefreshAll();
        EmptyHint.Visibility = Editor.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    public bool IsUntouchedUntitled => FilePath == null && !IsDirty;
    public ScriptEditorView EditorView => Editor;
    public SnapshotLibrary Library => library;
    public bool IsDirty => snapshotsChanged || Editor.Text != savedText;
    public string DisplayName => FilePath != null ? Path.GetFileNameWithoutExtension(FilePath) : L("Névtelen");
    public bool IsPreviewing => previewData != null;
    public bool IsViewingSnapshot => viewedSnapshot != null;

    private void Notify() => StateChanged?.Invoke();

    /// <summary>What the settings say, shared by all tabs: page size, text size, theme.</summary>
    public void ApplySettings()
    {
        Editor.PageFormat = PageFormat.Named(Settings.PageFormat);
        viewer.PageFormat = Editor.PageFormat;
        Editor.SetFontSize(Settings.EditorFontSize);
        viewer.SetFontSize(Settings.EditorFontSize);
        ApplyTheme();
        Editor.SetFocusMode(Settings.FocusMode);
        // The change may come from another window, such as the settings, which keeps the focus.
        if (previewData != null) _ = ShowPreviewAsync(takeFocus: false);
    }

    public void ApplyTheme()
    {
        var theme = EditorTheme.Named(Settings.EditorTheme);
        bool dark = host.IsDark;
        Editor.SetTheme(theme, dark);
        viewer.SetTheme(theme, dark);
        var ink = new SolidColorBrush(ToColor(theme.Palette(dark).Synopsis));
        EmptyHintTitle.Foreground = ink;
        foreach (var line in EmptyHintLines.Children.OfType<TextBlock>()) line.Foreground = ink;
    }

    private static Color ToColor(uint hex) => Color.FromArgb(255, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    /// <summary>The keyboard goes to what is on show: the text, the snapshot or the preview.</summary>
    public void FocusEditor()
    {
        if (previewData != null) Preview.FocusView();
        else ShownEditor.FocusEditor();
    }

    internal PdfPreviewView PreviewView => Preview;

    private bool shown = true;

    /// <summary>A document not on show stays laid out, just out of sight: collapsing it would make the text box wrap
    /// all its text again when it comes back, which shows as a flicker. It only gives up the focus and the pointer.</summary>
    public void SetShown(bool value)
    {
        shown = value;
        Opacity = value ? 1 : 0;
        IsHitTestVisible = value;
        Canvas.SetZIndex(this, value ? 1 : 0);
    }

    public void RestyleText()
    {
        Editor.Restyle();
        if (viewedSnapshot != null) viewer.Restyle();
    }

    /// <summary>The tab was dragged to another window.</summary>
    public void MoveTo(ScriptWindow window)
    {
        host = window;
        Editor.UpdateRoot();
        viewer.UpdateRoot();
    }

    /// <summary>The panels on the window's surface color; null is the plain Windows look.</summary>
    public void SetChrome(Brush? surface)
    {
        Root.Background = surface;
    }

    /// <summary>A search goes to the text, so whatever covers it steps aside.</summary>
    public void UncoverEditor()
    {
        if (previewData != null) TogglePreview();
        if (viewedSnapshot != null) CloseSnapshot();
    }

    private const double SidebarAnimationMs = 200;
    private EventHandler<object>? sidebarFrame;

    /// <summary>Slides by the width of its column. The panel inside keeps its own width and is cut off by the column,
    /// so its lists do not wrap again at every frame. Without animation if the system is set to none.</summary>
    public void SetSidebarVisible(bool visible, bool animate = false)
    {
        if (sidebarFrame != null)
        {
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= sidebarFrame;
            sidebarFrame = null;
        }
        Sidebar.Width = Settings.SidebarWidth;
        Sidebar.HorizontalAlignment = HorizontalAlignment.Left;
        SidebarGrip.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        double target = visible ? Settings.SidebarWidth : 0;
        void Finish()
        {
            SidebarColumn.Width = new GridLength(target);
            Sidebar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            ContentHost.CornerRadius = new CornerRadius(visible ? 8 : 0, 0, 0, 0);
            ContentHost.BorderThickness = new Thickness(visible ? 1 : 0, 1, 0, 0);
            Editor.CornerRadius = ContentHost.CornerRadius;
        }
        double from = SidebarColumn.ActualWidth;
        if (!animate || Math.Abs(from - target) < 1 || !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            Finish();
            return;
        }
        Sidebar.Visibility = Visibility.Visible;
        ContentHost.CornerRadius = new CornerRadius(8, 0, 0, 0);
        ContentHost.BorderThickness = new Thickness(1, 1, 0, 0);
        Editor.CornerRadius = ContentHost.CornerRadius;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        sidebarFrame = (_, _) =>
        {
            double progress = Math.Min(1, clock.Elapsed.TotalMilliseconds / SidebarAnimationMs);
            double eased = 1 - Math.Pow(1 - progress, 3);
            SidebarColumn.Width = new GridLength(from + (target - from) * eased);
            if (progress < 1) return;
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= sidebarFrame;
            sidebarFrame = null;
            Finish();
        };
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += sidebarFrame;
    }

    internal double SidebarWidthNow => SidebarColumn.ActualWidth;

    public void SetSidebarWidth(double width)
    {
        Sidebar.Width = width;
        SidebarColumn.Width = new GridLength(width);
    }

    // MARK: Sidebar

    private void BuildSidebar()
    {
        foreach (string title in new[] { "Jelenetek", "Szereplők", "Változatok" })
            SidebarTabs.Items.Add(new SelectorBarItem { Text = L(title) });
        SidebarTabs.SelectedItem = SidebarTabs.Items[0];
        SidebarTabs.SelectionChanged += (_, _) => SelectSidebarTab(SidebarTabs.Items.IndexOf(SidebarTabs.SelectedItem));

        SceneList.ItemsSource = sceneRows;
        CharacterList.ItemsSource = characterRows;
        SnapshotList.ItemsSource = snapshotRows;
        SceneList.ItemClick += (_, e) =>
        {
            if (e.ClickedItem is SceneRow row) GoToScene(row.Scene);
            else if (e.ClickedItem is NoteRow note) GoToNote(note.Note);
        };
        // A scene moves with its notes and its text, so only scenes can be picked up.
        SceneList.DragItemsStarting += (_, e) => e.Cancel = e.Items.Count != 1 || e.Items[0] is not SceneRow;
        SceneList.DragItemsCompleted += (_, e) => OnSceneDropped((SceneRow)e.Items[0]);
        CharacterList.ItemClick += OnCharacterClick;
        SnapshotList.ItemClick += (_, e) => ToggleViewing(((SnapshotRow)e.ClickedItem).Snapshot);
        SnapshotList.ContextFlyout = null;
        SnapshotList.RightTapped += OnSnapshotRightTapped;

        NewSnapshotButton.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { new FontIcon { Glyph = "", FontSize = 14 }, new TextBlock { Text = L("Új pillanatkép") } },
        };
        ToolTipService.SetToolTip(NewSnapshotButton, L("A jelenlegi szöveg mentése (⌥⌘S)"));
        NewSnapshotButton.Click += (_, _) => _ = NewSnapshotAsync();
        library.Items.CollectionChanged += (_, _) => RefreshSnapshots();
    }

    private void SelectSidebarTab(int tab)
    {
        if (tab < 0) return;
        sidebarTab = tab;
        SidebarTabs.SelectedItem = SidebarTabs.Items[tab];
        SceneList.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
        CharacterList.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
        SnapshotPanel.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (tab != 1 && Editor.SelectedCharacter != null) Editor.SelectCharacter(null);
        if (tab != 2 && viewedSnapshot != null) CloseSnapshot();
        UpdatePlaceholder();
    }

    private void UpdatePlaceholder()
    {
        (string Title, string Detail, bool Empty) state = sidebarTab switch
        {
            0 => ("Még nincs jelenet", "Írj egy sort így: BELSŐ. LAKÁS - NAPPAL", sceneRows.Count == 0),
            1 => ("Még nincs szereplő", "Egy csupa nagybetűs név új sorban, alatta a szövege", characterRows.Count == 0),
            _ => ("Még nincs pillanatkép", "A pillanatképek a forgatókönyv fájljában tárolódnak", snapshotRows.Count == 0),
        };
        SidebarPlaceholder.Visibility = state.Empty ? Visibility.Visible : Visibility.Collapsed;
        PlaceholderTitle.Text = L(state.Title);
        PlaceholderDetail.Text = L(state.Detail);
    }

    // MARK: Grip

    private void WireSidebarGrip()
    {
        bool dragging = false;
        double startX = 0, startWidth = 0;
        SidebarGrip.PointerEntered += (_, _) => SetGripCursor(true);
        SidebarGrip.PointerExited += (_, _) => { if (!dragging) SetGripCursor(false); };
        SidebarGrip.PointerPressed += (_, e) =>
        {
            dragging = SidebarGrip.CapturePointer(e.Pointer);
            startX = e.GetCurrentPoint(Root).Position.X;
            startWidth = SidebarColumn.ActualWidth;
        };
        SidebarGrip.PointerMoved += (_, e) =>
        {
            if (!dragging) return;
            double width = Math.Clamp(startWidth + e.GetCurrentPoint(Root).Position.X - startX, 200, 400);
            Settings.SidebarWidth = width;
            host.SetSidebarWidth(width);
        };
        SidebarGrip.PointerReleased += (_, e) =>
        {
            dragging = false;
            SidebarGrip.ReleasePointerCapture(e.Pointer);
            SetGripCursor(false);
            Settings.Save();
        };
    }

    private void SetGripCursor(bool resize) => GripCursor.Set(SidebarGrip, resize);

    // MARK: Outline

    private void RefreshAll()
    {
        RefreshOutline();
        UpdateCaretUi();
        UpdateOccurrenceUi();
    }

    private void RefreshOutline()
    {
        RefreshSceneRows();
        RebuildCharacterRows();
        var stats = Editor.Stats;
        SetStatus(StatusPages, Count(stats.Pages, "oldal"));
        SetStatus(StatusScenes, Count(stats.Scenes, "jelenet"));
        SetStatus(StatusWords, Count(stats.Words, "szó"));
        SetStatus(StatusCharacters, Count(stats.Characters, "karakter"));
        ToolTipService.SetToolTip(StatusCharacters, L("Szóközök nélkül"));
        SetStatus(StatusMinutes, Format("kb. %d perc", stats.Pages));
        ToolTipService.SetToolTip(StatusMinutes, L("Egy oldal körülbelül egy perc a vásznon"));
        FitStatus();
        UpdatePlaceholder();
    }

    private readonly Dictionary<TextBlock, double> statusWidths = [];

    private void SetStatus(TextBlock block, string text)
    {
        if (block.Text == text) return;
        block.Text = text;
        // A hidden one measures nothing.
        block.Visibility = Visibility.Visible;
        block.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        statusWidths[block] = block.DesiredSize.Width;
    }

    /// <summary>In a narrow window the two bubbles would run into each other: what matters least is left out.</summary>
    private void FitStatus()
    {
        if (ContentHost.ActualWidth <= 0) return;
        double Width(TextBlock block) => statusWidths.GetValueOrDefault(block);
        const double frame = 26, margins = 28, apart = 12, spacing = 14;
        double room = ContentHost.ActualWidth - margins - apart - 2 * frame - Width(StatusKind) - Width(StatusPages);
        foreach (var block in (TextBlock[])[StatusScenes, StatusWords, StatusMinutes, StatusCharacters])
        {
            room -= Width(block) + spacing;
            block.Visibility = room >= 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void RefreshSceneRows()
    {
        var rows = new List<object>();
        var scenes = Editor.Scenes;
        var notes = new Queue<NoteInfo>(Editor.Notes);
        void AddNotes(int until)
        {
            while (notes.Count > 0 && notes.Peek().Location < until) rows.Add(new NoteRow(notes.Dequeue()));
        }
        // Notes before the first scene go on top.
        AddNotes(scenes.Count > 0 ? scenes[0].Location : int.MaxValue);
        for (int i = 0; i < scenes.Count; i++)
        {
            rows.Add(new SceneRow(scenes[i]));
            AddNotes(i + 1 < scenes.Count ? scenes[i + 1].Location : int.MaxValue);
        }
        Sync(sceneRows, rows, (a, b) => (a, b) switch
        {
            (SceneRow one, SceneRow other) => one.Scene == other.Scene,
            (NoteRow one, NoteRow other) => one.Note == other.Note,
            _ => false,
        });
        SyncSceneSelection();
    }

    /// <summary>The list has already put the row in its new place; the text follows.</summary>
    private void OnSceneDropped(SceneRow row)
    {
        int to = sceneRows.OfType<SceneRow>().ToList().IndexOf(row);
        // After the drag has ended, as the list is still busy with it now.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (to >= 0 && to != row.Scene.Number - 1) Editor.MoveScene(row.Scene.Number - 1, to);
            // Dropped among its own notes, or nowhere: the rows go back in order.
            RefreshSceneRows();
            if (previewData != null) _ = ShowPreviewAsync();
        });
    }

    private void GoToNote(NoteInfo note)
    {
        if (previewData != null) TogglePreview();
        Editor.Reveal(note.Location);
    }

    private static void Sync<T>(ObservableCollection<T> target, List<T> fresh, Func<T, T, bool> same)
    {
        int shared = Math.Min(target.Count, fresh.Count);
        for (int i = 0; i < shared; i++)
            if (!same(target[i], fresh[i])) target[i] = fresh[i];
        while (target.Count > fresh.Count) target.RemoveAt(target.Count - 1);
        for (int i = shared; i < fresh.Count; i++) target.Add(fresh[i]);
    }

    private void SyncSceneSelection()
    {
        var current = sceneRows.OfType<SceneRow>().FirstOrDefault(r => r.Scene.Id == Editor.CurrentSceneId);
        if (!ReferenceEquals(SceneList.SelectedItem, current)) SceneList.SelectedItem = current;
    }

    private void RebuildCharacterRows()
    {
        var rows = new List<object>();
        foreach (var character in Editor.Characters)
        {
            bool expanded = Editor.SelectedCharacter == character.Name;
            rows.Add(new CharacterRow(character, expanded));
            if (expanded)
            {
                for (int i = 0; i < Editor.Occurrences.Count; i++) rows.Add(new OccurrenceRow(Editor.Occurrences[i], i));
            }
        }
        characterRows.Clear();
        foreach (var row in rows) characterRows.Add(row);
        SyncOccurrenceSelection();
    }

    private void SyncOccurrenceSelection()
    {
        var current = characterRows.OfType<OccurrenceRow>().FirstOrDefault(r => r.Index == Editor.CurrentOccurrence);
        CharacterList.SelectedItem = current;
        if (current != null) CharacterList.ScrollIntoView(current);
    }

    private void OnCharacterClick(object sender, ItemClickEventArgs e)
    {
        switch (e.ClickedItem)
        {
            case CharacterRow row:
                if (previewData != null) TogglePreview();
                Editor.SelectCharacter(Editor.SelectedCharacter == row.Name ? null : row.Name);
                break;
            case OccurrenceRow row:
                Editor.ShowOccurrence(row.Index);
                break;
        }
    }

    private void GoToScene(SceneInfo scene)
    {
        Editor.Reveal(scene);
        if (previewData != null && Editor.PdfPosition(scene) is { } position)
        {
            var format = Editor.PageFormat;
            Preview.GoTo(position.Page, format.MarginTop + position.Row * format.LineHeight);
            // Revealing the scene in the covered text took the focus there.
            Preview.FocusView();
        }
    }

    // MARK: Events

    private void WireEditor()
    {
        Editor.TextEdited += () =>
        {
            Notify();
            EmptyHint.Visibility = Editor.IsEmpty && !IsCoveringEditor ? Visibility.Visible : Visibility.Collapsed;
        };
        Editor.OutlineChanged += RefreshOutline;
        Editor.CaretStateChanged += UpdateCaretUi;
        Editor.OccurrencesChanged += UpdateOccurrenceUi;
        Editor.WheelZoomRequested += direction => Zoom(direction);
        viewer.WheelZoomRequested += direction => Zoom(direction);
        OccurrencePrevious.Click += (_, _) => Editor.StepOccurrence(-1);
        OccurrenceNext.Click += (_, _) => Editor.StepOccurrence(1);
        OccurrenceClose.Click += (_, _) =>
        {
            Editor.SelectCharacter(null);
        };
        ToolTipService.SetToolTip(OccurrencePrevious, L("Előző találat (⇧⌘G)"));
        ToolTipService.SetToolTip(OccurrenceNext, L("Következő találat (⌘G)"));
        ToolTipService.SetToolTip(OccurrenceClose, L("Kiemelés kikapcsolása (Esc)"));
    }

    private void UpdateCaretUi()
    {
        string name = Editor.CurrentKind.DisplayName();
        SetStatus(StatusKind, name);
        FitStatus();
        SyncSceneSelection();
        Notify();
    }

    private void UpdateOccurrenceUi()
    {
        // A character picked in the sidebar, or Esc in the text, ends the search in the bar.
        if (IsFinding && (Editor.SelectedCharacter != null || (Editor.SearchQuery == null && FindBox.Text.Length != 0))) IsFinding = false;
        FindBar.Visibility = IsFinding && !IsCoveringEditor ? Visibility.Visible : Visibility.Collapsed;
        FindCount.Text = Editor.SearchQuery == null ? "" : Editor.CurrentOccurrence is int at ? $"{at + 1} / {Editor.Occurrences.Count}" : L("nincs találat");
        FindPrevious.IsEnabled = FindNext.IsEnabled = ReplaceOne.IsEnabled = ReplaceEvery.IsEnabled = Editor.SearchQuery != null && Editor.Occurrences.Count > 0;
        bool show = Editor.HasOccurrenceMode && !IsCoveringEditor && !IsFinding;
        OccurrenceBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (Editor.HasOccurrenceMode)
        {
            OccurrenceName.Text = Editor.SelectedCharacter ?? $"“{Editor.SearchQuery}”";
            OccurrenceCount.Text = Editor.CurrentOccurrence is int current ? $"{current + 1} / {Editor.Occurrences.Count}" : L("nincs találat");
            OccurrencePrevious.IsEnabled = OccurrenceNext.IsEnabled = Editor.Occurrences.Count > 0;
        }
        if (characterRows.OfType<CharacterRow>().Any(r => r.Chevron == "" != (r.Name == Editor.SelectedCharacter))
            || characterRows.OfType<OccurrenceRow>().Count() != (Editor.SelectedCharacter != null ? Editor.Occurrences.Count : 0))
        {
            RebuildCharacterRows();
        }
        else
        {
            SyncOccurrenceSelection();
        }
        Notify();
    }

    // MARK: Find and replace

    /// <summary>The bar with the replace row is open. It takes over the search from the field in the header.</summary>
    public bool IsFinding { get; private set; }

    private void WireFindBar()
    {
        FindBox.PlaceholderText = L("Keresés");
        ReplaceBox.PlaceholderText = L("Csere erre");
        ReplaceOne.Content = L("Csere");
        ReplaceEvery.Content = L("Összes cseréje");
        ToolTipService.SetToolTip(FindPrevious, L("Előző találat (⇧⌘G)"));
        ToolTipService.SetToolTip(FindNext, L("Következő találat (⌘G)"));
        ToolTipService.SetToolTip(FindClose, L("Kiemelés kikapcsolása (Esc)"));
        FindBox.TextChanged += (_, _) =>
        {
            if (IsFinding && FindBox.Text != (Editor.SearchQuery ?? "")) Editor.Search(FindBox.Text);
        };
        FindPrevious.Click += (_, _) => Editor.StepOccurrence(-1, takeFocus: false);
        FindNext.Click += (_, _) => Editor.StepOccurrence(1, takeFocus: false);
        FindClose.Click += (_, _) => CloseFindBar();
        ReplaceOne.Click += (_, _) => Replace(() => Editor.ReplaceOccurrence(ReplaceBox.Text));
        ReplaceEvery.Click += (_, _) => Replace(() => Editor.ReplaceOccurrences(ReplaceBox.Text));
        void Replace(Action action)
        {
            action();
            // The button has gone gray and would lose the focus to somewhere outside the bar, where Esc does not close it.
            if (Editor.Occurrences.Count == 0) FindBox.Focus(FocusState.Programmatic);
        }
        FindBar.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Escape)
            {
                e.Handled = true;
                CloseFindBar();
            }
            else if (e.Key == Windows.System.VirtualKey.Enter && e.OriginalSource is TextBox box)
            {
                e.Handled = true;
                bool shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
                    .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
                if (ReferenceEquals(box, ReplaceBox)) Editor.ReplaceOccurrence(ReplaceBox.Text);
                else Editor.StepOccurrence(shift ? -1 : 1, takeFocus: false);
            }
        };
    }

    /// <param name="query">What was typed in the header; else the selected words, else what was last looked for.</param>
    public void OpenFindBar(string query)
    {
        UncoverEditor();
        string selected = Editor.SelectedText;
        if (query.Length == 0 && selected.Length is > 0 and < 100 && !selected.Contains('\n')) query = selected;
        if (query.Length != 0) FindBox.Text = query;
        IsFinding = true;
        // This also ends the marking of a character.
        Editor.Search(FindBox.Text);
        // After a menu has closed and given the focus back.
        DispatcherQueue.TryEnqueue(() =>
        {
            FindBox.Focus(FocusState.Programmatic);
            FindBox.SelectAll();
        });
    }

    /// <summary>Back to the text, with the match that was on show selected.</summary>
    public void CloseFindBar(bool toText = true)
    {
        var match = Editor.CurrentOccurrence is int index ? Editor.Occurrences[index].Range : (Scripter.Core.TextRange?)null;
        IsFinding = false;
        Editor.Search("");
        if (!toText) return;
        if (match is { } range) Editor.SetSelection(range.Location, range.Length);
        Editor.FocusEditor();
    }

    public bool IsCoveringEditor => previewData != null || viewedSnapshot != null;

    private void BuildEmptyHint()
    {
        EmptyHintTitle.Text = L("Kezdd el írni a forgatókönyvet");
        foreach (string key in new[]
        {
            "**BELSŐ. LAKÁS - NAPPAL**: így indul egy jelenet",
            "**Enter**: a következő elem, a formázás magától jön",
            "**Tab**: váltás cselekmény, szereplő, jelenetcím és átmenet között",
            "**Csupa nagybetűs név + Enter**: utána jöhet a párbeszéd",
        })
        {
            var block = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxWidth = 500 };
            string[] parts = L(key).Split("**");
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i].Length == 0) continue;
                var run = new Run { Text = parts[i] };
                if (i % 2 == 1) run.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                block.Inlines.Add(run);
            }
            EmptyHintLines.Children.Add(block);
        }
    }

    // MARK: Commands

    public ScriptEditorView ShownEditor => viewedSnapshot != null ? viewer : Editor;

    public void Undo()
    {
        if (!IsCoveringEditor) Editor.Undo();
    }

    public void Redo()
    {
        if (!IsCoveringEditor) Editor.Redo();
    }

    public void SetElement(ElementKind kind)
    {
        if (!IsCoveringEditor) Editor.SetCurrentElement(kind);
    }

    public void ApplyMarkup(Markup markup)
    {
        if (!IsCoveringEditor) Editor.Format(markup);
    }

    public void ToggleDualDialogue()
    {
        if (!IsCoveringEditor) Editor.ToggleDualDialogue();
    }

    /// <summary>For the menu: only in the text, not over the preview or a snapshot.</summary>
    public ScriptTools.DualDialogueState DualDialogue => IsCoveringEditor ? default : Editor.DualDialogue;

    public void SetSceneNumbersLocked(bool locked)
    {
        if (viewedSnapshot != null) CloseSnapshot();
        Editor.SetSceneNumbersLocked(locked);
        if (previewData != null) _ = ShowPreviewAsync();
    }

    public void Zoom(int direction)
    {
        if (previewData != null)
        {
            Preview.Zoom(direction > 0);
            return;
        }
        Settings.EditorFontSize = Math.Min(28, Math.Max(10, Settings.EditorFontSize + direction));
        AppSettings.NotifyChanged();
    }

    public void ResetZoom()
    {
        if (previewData != null)
        {
            Preview.ZoomToFit();
            return;
        }
        Settings.EditorFontSize = DefaultFontSize;
        AppSettings.NotifyChanged();
    }

    // MARK: Snapshots

    private void RefreshSnapshots()
    {
        snapshotRows.Clear();
        foreach (var snapshot in library.Items) snapshotRows.Add(new SnapshotRow(snapshot, snapshot.Id == revisionBase));
        SyncSnapshotSelection();
        UpdatePlaceholder();
    }

    private void SyncSnapshotSelection() =>
        SnapshotList.SelectedItem = snapshotRows.FirstOrDefault(r => r.Snapshot.Id == viewedSnapshot?.Id);

    private void OnSnapshotRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not SnapshotRow row) return;
        var snapshot = row.Snapshot;
        var menu = new MenuFlyout();
        menu.Items.Add(Item(L("Visszaállítás…"), () => _ = RestoreAsync(snapshot), glyph: ""));
        menu.Items.Add(Item(L("Átnevezés…"), () => _ = RenameSnapshotAsync(snapshot), glyph: ""));
        var mark = new ToggleMenuFlyoutItem { Text = L("Változások jelölése ehhez képest"), IsChecked = snapshot.Id == revisionBase };
        mark.Click += (_, _) => SetRevisionBase(mark.IsChecked ? snapshot.Id : null);
        menu.Items.Add(mark);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Item(L("Törlés…"), () => _ = DeleteSnapshotAsync(snapshot), glyph: ""));
        menu.ShowAt((FrameworkElement)e.OriginalSource, e.GetPosition((FrameworkElement)e.OriginalSource));
        e.Handled = true;
    }

    private void SetRevisionBase(Guid? id)
    {
        revisionBase = id;
        RefreshSnapshots();
        if (previewData != null) _ = ShowPreviewAsync();
    }

    private void WireSnapshotView()
    {
        SnapshotInsert.Content = L("Beszúrás a kurzorhoz");
        ToolTipService.SetToolTip(SnapshotInsert, L("A kijelölt rész beillesztése a forgatókönyvbe, a kurzor helyére"));
        SnapshotRestore.Content = L("Visszaállítás…");
        ToolTipService.SetToolTip(SnapshotClose, L("Vissza a szerkesztéshez"));
        SnapshotCopy.Click += (_, _) => CopyFromSnapshot();
        SnapshotInsert.Click += (_, _) => Editor.InsertAtCaret(viewer.SelectedText);
        SnapshotRestore.Click += (_, _) => { if (viewedSnapshot != null) _ = RestoreAsync(viewedSnapshot); };
        SnapshotClose.Click += (_, _) => CloseSnapshot();
        viewer.SelectionStateChanged += UpdateSnapshotButtons;
        UpdateSnapshotButtons();
    }

    private void UpdateSnapshotButtons()
    {
        SnapshotCopy.Content = L(viewer.HasSelection ? "Kijelölés másolása" : "Teljes szöveg másolása");
        SnapshotInsert.IsEnabled = viewer.HasSelection;
    }

    /// <summary>The selection, or the whole snapshot when nothing is selected.</summary>
    private void CopyFromSnapshot()
    {
        var package = new DataPackage();
        package.SetText((viewer.HasSelection ? viewer.SelectedText : viewer.Text).ReplaceLineEndings("\r\n"));
        try
        {
            Clipboard.SetContent(package);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Another program has the clipboard just now.
        }
    }

    private void ToggleViewing(ScriptSnapshot snapshot)
    {
        if (viewedSnapshot?.Id == snapshot.Id)
        {
            CloseSnapshot();
            return;
        }
        if (previewData != null) TogglePreview();
        viewedSnapshot = snapshot;
        SnapshotTitle.Text = snapshot.Name;
        SnapshotSubtitle.Text = L("Csak olvasható") + " · " + Formatting.Date(snapshot.Date);
        // Visible first: the text box gets its template now, and that resets the font of what is in it.
        SnapshotView.Visibility = Visibility.Visible;
        SnapshotView.UpdateLayout();
        viewer.Load(snapshot.Text);
        viewer.ScrollToStart();
        EmptyHint.Visibility = Visibility.Collapsed;
        SyncSnapshotSelection();
        UpdateOccurrenceUi();
    }

    private void CloseSnapshot()
    {
        viewedSnapshot = null;
        SnapshotView.Visibility = Visibility.Collapsed;
        EmptyHint.Visibility = Editor.IsEmpty && previewData == null ? Visibility.Visible : Visibility.Collapsed;
        SyncSnapshotSelection();
        UpdateOccurrenceUi();
        Editor.FocusEditor();
    }

    internal void MarkSnapshotsChanged()
    {
        snapshotsChanged = true;
        Notify();
    }

    public async Task NewSnapshotAsync()
    {
        string? name = await RunDialogAsync(() => Dialogs.AskNameAsync(Root.XamlRoot, L("Új pillanatkép"), library.NextDefaultName, L("Mentés")));
        if (name == null) return;
        library.Add(name, Editor.Text);
        MarkSnapshotsChanged();
        SelectSidebarTab(2);
    }

    private async Task RenameSnapshotAsync(ScriptSnapshot snapshot)
    {
        string? name = await RunDialogAsync(() => Dialogs.AskNameAsync(Root.XamlRoot, L("Pillanatkép átnevezése"), snapshot.Name, L("Átnevezés")));
        if (name == null) return;
        library.Rename(snapshot.Id, name);
        if (viewedSnapshot?.Id == snapshot.Id) SnapshotTitle.Text = name;
        MarkSnapshotsChanged();
    }

    public async Task RestoreAsync(ScriptSnapshot snapshot)
    {
        bool confirmed = await RunDialogAsync(() => Dialogs.ConfirmAsync(Root.XamlRoot, L("Visszaállítás") + ": " + snapshot.Name,
            L("A forgatókönyv teljes szövege erre a változatra cserélődik. Ha a mostani szöveg még nincs meg egyik pillanatképben sem, előtte automatikusan újba kerül. A művelet vissza is vonható."),
            L("Visszaállítás")));
        if (!confirmed) return;
        Editor.SyncFromDocument();
        // In full, as there is a button called SnapshotRestore here.
        var outcome = Core.SnapshotRestore.Run(snapshot, Editor.Text, library, Editor.ReplaceAll);
        if (outcome.Result == Core.SnapshotRestore.Result.NotSaved)
        {
            await host.ShowError(L("A visszaállítás nem sikerült"), L("A mostani szöveget nem sikerült pillanatképbe menteni, ezért a forgatókönyv nem változott."));
            return;
        }
        viewedSnapshot = null;
        SnapshotView.Visibility = Visibility.Collapsed;
        Editor.FocusEditor();
        SyncSnapshotSelection();
        UpdateOccurrenceUi();
        if (outcome.IsNew) MarkSnapshotsChanged();
    }

    private async Task DeleteSnapshotAsync(ScriptSnapshot snapshot)
    {
        bool confirmed = await RunDialogAsync(() => Dialogs.ConfirmAsync(Root.XamlRoot, L("Törlés") + ": " + snapshot.Name,
            L("A pillanatkép végleg törlődik a fájlból. Ez nem vonható vissza."), L("Törlés"), destructive: true));
        if (!confirmed) return;
        library.Delete(snapshot.Id);
        if (snapshot.Id == revisionBase) SetRevisionBase(null);
        if (viewedSnapshot?.Id == snapshot.Id) CloseSnapshot();
        MarkSnapshotsChanged();
    }

    // MARK: Output

    private string ScriptTitle
    {
        get
        {
            string title = TitlePage.Parse(Editor.Text).Title.Replace('\n', ' ');
            if (title.Length != 0) return title;
            return FilePath != null ? Path.GetFileNameWithoutExtension(FilePath) : L("Forgatókönyv");
        }
    }

    private PrintOptions PrintOptions => new(Settings.PageNumbering, !Settings.PrintHeader ? null : FilePath != null ? DisplayName : ScriptTitle);

    private string? RevisionText => library.Items.FirstOrDefault(s => s.Id == revisionBase)?.Text;

    internal byte[] MakePdf() => Editor.PdfData(ScriptTitle, PrintOptions, RevisionText);

    public void RestoreViewed()
    {
        if (viewedSnapshot != null) _ = RestoreAsync(viewedSnapshot);
    }

    public void TogglePreview()
    {
        if (previewData == null)
        {
            if (viewedSnapshot != null) CloseSnapshot();
            _ = ShowPreviewAsync();
        }
        else
        {
            previewData = null;
            Preview.Visibility = Visibility.Collapsed;
            Preview.Clear();
            EmptyHint.Visibility = Editor.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            UpdateOccurrenceUi();
            Editor.FocusEditor();
        }
    }

    /// <summary>The scene list and an open preview follow an assistant's edit at once.</summary>
    internal void ShowAssistantEdit()
    {
        Editor.UpdateOutline();
        if (previewData != null) _ = ShowPreviewAsync(takeFocus: false);
    }

    private async Task ShowPreviewAsync(bool takeFocus = true)
    {
        previewData = MakePdf();
        Preview.Visibility = Visibility.Visible;
        EmptyHint.Visibility = Visibility.Collapsed;
        UpdateOccurrenceUi();
        if (takeFocus) Preview.FocusView();
        await Preview.ShowAsync(previewData);
        // It may have been closed while the pages were being made.
        if (takeFocus && previewData != null) Preview.FocusView();
    }

    public async Task EditTitlePageAsync()
    {
        var page = await RunDialogAsync(() => Dialogs.EditTitlePageAsync(Root.XamlRoot, TitlePage.Parse(Editor.Text)));
        if (page == null) return;
        Editor.ReplaceAll(page.AppliedTo(Editor.Text));
        Editor.UpdateOutline();
        if (previewData != null) await ShowPreviewAsync();
    }

    public async Task ExportPdfAsync()
    {
        if (await PickExportAsync(L("PDF-dokumentum"), ".pdf") is { } path) await WriteExportAsync(path, MakePdf);
    }

    public async Task ExportFinalDraftAsync()
    {
        if (await PickExportAsync(FinalDraftKind, ".fdx") is { } path)
            await WriteExportAsync(path, () => new System.Text.UTF8Encoding(false).GetBytes(FinalDraftExporter.Fdx(Editor.Text)));
    }

    private const string FinalDraftKind = "Final Draft";

    private async Task<string?> PickExportAsync(string kind, string extension)
    {
        var picker = new FileSavePicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary, SuggestedFileName = SafeFileName(ScriptTitle) };
        picker.FileTypeChoices.Add(kind, new List<string> { extension });
        InitializeWithWindow.Initialize(picker, host.Handle);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    private async Task WriteExportAsync(string path, Func<byte[]> make)
    {
        try
        {
            await File.WriteAllBytesAsync(path, make());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await ShowError(L("A fájl nem menthető"), e.Message);
        }
    }

    /// <summary>The system's share window, with the PDF in it, named after the script.</summary>
    public async Task ShareAsync()
    {
        try
        {
            string folder = Path.Combine(Path.GetTempPath(), "Scripter");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, SafeFileName(ScriptTitle) + ".pdf");
            await File.WriteAllBytesAsync(path, MakePdf());
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            var sharing = DataTransferManagerInterop.GetForWindow(host.Handle);
            void OnRequested(DataTransferManager sender, DataRequestedEventArgs e)
            {
                sharing.DataRequested -= OnRequested;
                e.Request.Data.Properties.Title = Path.GetFileNameWithoutExtension(path);
                e.Request.Data.SetStorageItems([file]);
            }
            sharing.DataRequested += OnRequested;
            DataTransferManagerInterop.ShowShareUIForWindow(host.Handle);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            await ShowError(L("Megosztás…").TrimEnd('…'), e.Message);
        }
    }

    private static string SafeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        // A title can be longer than a file's name.
        if (name.Length > 100) name = name[..100];
        name = name.Trim(' ', '.');
        return name.Length != 0 ? name : L("Forgatókönyv");
    }

    public async Task PrintAsync()
    {
        try
        {
            await host.Printer.PrintAsync(FountainParser.Parse(Editor.Text), Editor.PageFormat, ScriptTitle, PrintOptions, Editor.RevisedSince(RevisionText));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            await ShowError(L("A nyomtatás nem indítható el"), e.Message);
        }
    }

    // MARK: Save

    public async Task<bool> SaveAsync()
    {
        if (FilePath == null) return await SaveAsAsync();
        return await WriteAsync(FilePath);
    }

    public async Task<bool> SaveAsAsync()
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = FilePath != null ? Path.GetFileNameWithoutExtension(FilePath) : SafeFileName(ScriptTitle),
        };
        // The file keeps its kind: what was a text file is offered as one first. The format follows the extension.
        var kinds = new List<(string Name, string Extension)>
        {
            (L("Fountain forgatókönyv"), ".fountain"), (L("Szövegfájl"), ".txt"), (FinalDraftKind, ".fdx"),
        };
        string extension = Path.GetExtension(FilePath ?? "");
        foreach (var kind in kinds.OrderBy(k => k.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase) ? 0 : 1))
            picker.FileTypeChoices.Add(kind.Name, new List<string> { kind.Extension });
        InitializeWithWindow.Initialize(picker, host.Handle);
        var file = await picker.PickSaveFileAsync();
        if (file == null) return false;
        if (!await WriteAsync(file.Path)) return false;
        FilePath = file.Path;
        Settings.AddRecent(file.Path);
        App.RecordSession();
        Notify();
        return true;
    }

    private async Task<bool> WriteAsync(string path)
    {
        try
        {
            string text = Editor.Text;
            ScreenplayFile.Write(path, text, library.Items);
            savedText = text;
            snapshotsChanged = false;
            Notify();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await ShowError(L("A fájl nem menthető"), path + "\n" + e.Message);
            return false;
        }
    }

    public Task<bool> ConfirmCloseAsync() => host.ConfirmCloseAsync(this);

    private Task ShowError(string title, string message) => host.ShowError(title, message);
    private Task<T> RunDialogAsync<T>(Func<Task<T>> show) => host.RunDialogAsync(show);
    private static MenuFlyoutItem Item(string text, Action action, string? shortcut = null, string? glyph = null) => ScriptWindow.Item(text, action, shortcut, glyph);
}
