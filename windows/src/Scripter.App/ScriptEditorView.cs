using System.Text;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Scripter.Core;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;
using VirtualKey = Windows.System.VirtualKey;

namespace Scripter.App;

public sealed record ScriptStats(int Pages, int Scenes, int Words, int Characters);

/// <summary>The screenplay editor: a RichEditBox, which brings the system's caret, selection, input methods and
/// accessibility, with the screenplay behaviour of the macOS EditorController on top. The text cached here always
/// has LF line ends and the same UTF-16 offsets as the document, which stores a paragraph mark as a single CR.
/// Undo is kept here too: the document's own would also record every formatting change.</summary>
public sealed partial class ScriptEditorView : Grid, IAssistedScript
{
    public RichEditBox Box { get; } = new();
    private readonly PaperBackground paper = new();
    private ScrollViewer? scroller;

    private const double TopMargin = 48;
    private const double BottomMargin = 72;
    /// <summary>The height of the status bubbles over the lower edge, with the space around them: the caret stays above it.</summary>
    private const double StatusRoom = 48;
    /// <summary>The document measures in points, XAML in device-independent pixels.</summary>
    private const double PointsPerDip = 0.75;

    public string Text { get; private set; } = "";
    public Screenplay Parsed { get; private set; } = FountainParser.Parse("");
    internal List<SceneInfo> Scenes { get; private set; } = [];
    internal List<CharacterInfo> Characters { get; private set; } = [];
    internal List<NoteInfo> Notes { get; private set; } = [];
    public ScriptStats Stats { get; private set; } = new(1, 0, 0, 0);
    public ElementKind CurrentKind { get; private set; } = ElementKind.Action;
    public int? CurrentSceneId { get; private set; }
    public bool IsEmpty => Text.Length == 0;
    public string? SelectedCharacter { get; private set; }
    internal List<CharacterOccurrence> Occurrences { get; private set; } = [];
    public int? CurrentOccurrence { get; private set; }
    public string? SearchQuery { get; private set; }
    public bool HasOccurrenceMode => SelectedCharacter != null || SearchQuery != null;
    public bool IsReadOnlyView { get; }
    public bool HasSelection { get; private set; }

    /// <summary>The user or a command changed the text.</summary>
    public event Action? TextEdited;
    public event Action? OutlineChanged;
    public event Action? CaretStateChanged;
    public event Action? OccurrencesChanged;
    public event Action? SelectionStateChanged;
    public event Action<int>? WheelZoomRequested;

    private PageFormat pageFormat = PageFormat.A4;
    public PageFormat PageFormat
    {
        get => pageFormat;
        set
        {
            if (pageFormat == value) return;
            pageFormat = value;
            UpdateOutline();
        }
    }

    private double fontSize = 14;
    private EditorTheme theme = EditorTheme.Classic;
    private bool isDark;
    private double charWidth = 8.4;
    /// <summary>In half points, the only sizes the document's RTF can hold.</summary>
    private double FontPoints => Math.Round(fontSize * PointsPerDip * 2) / 2;
    private double LineHeight => Math.Round(fontSize * 1.25);
    private double PaperWidth => charWidth * 60;

    private readonly Dictionary<ElementKind, ITextCharacterFormat> characterFormats = [];
    private readonly Dictionary<ElementKind, ITextParagraphFormat> paragraphFormats = [];

    private readonly MiddleClickScroller middleScroller;
    private bool templateApplied;
    private int applying;
    private bool composing;
    private string? textBeforeComposition;
    private int caretLine = -1;
    private TextRange? ghostRange;
    private bool typedOneCharacter;
    private TextRange? editedRange;
    private readonly DispatcherQueueTimer outlineTimer;
    private readonly List<int> highlightedLines = [];

    /// <summary>The steps of undo, those of the assistant marked.</summary>
    public UndoHistory History { get; } = new();

    public ScriptEditorView() : this(false) { }

    public ScriptEditorView(bool readOnly)
    {
        IsReadOnlyView = readOnly;
        Children.Add(paper);
        Children.Add(Box);
        SetUpSpelling();

        Box.AcceptsReturn = true;
        Box.IsSpellCheckEnabled = false;
        Box.IsTextPredictionEnabled = false;
        Box.TextWrapping = TextWrapping.Wrap;
        Box.BorderThickness = new Thickness(0);
        Box.Background = new SolidColorBrush(Colors.Transparent);
        Box.DisabledFormattingAccelerators = DisabledFormattingAccelerators.All;
        Box.ClipboardCopyFormat = RichEditClipboardFormat.PlainText;
        Box.IsTabStop = true;
        Box.MinHeight = 0;
        Box.MinWidth = 0;
        Box.CornerRadius = new CornerRadius(0);
        Box.SelectionFlyout = null;
        Box.HorizontalAlignment = HorizontalAlignment.Stretch;
        Box.VerticalAlignment = VerticalAlignment.Stretch;
        // The control normally repaints its own plate on hover and focus; here the paper stays visible behind it.
        foreach (string key in new[]
        {
            "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused", "TextControlBackgroundDisabled",
            "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused", "TextControlBorderBrushDisabled",
        })
        {
            Box.Resources[key] = new SolidColorBrush(Colors.Transparent);
        }
        ScrollViewer.SetVerticalScrollBarVisibility(Box, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(Box, ScrollBarVisibility.Disabled);
        // Screen readers and the search-as-you-type of the system need a name for the field.
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(Box, Strings.L("Forgatókönyv"));

        Box.Document.UndoLimit = 0;
        outlineTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        outlineTimer.Interval = TimeSpan.FromMilliseconds(250);
        outlineTimer.IsRepeating = false;
        outlineTimer.Tick += (_, _) => App.Safely(UpdateOutline);

        // TextChanged, not TextChanging: by then the caret stands after what was typed.
        Box.TextChanged += (_, _) => SyncFromDocument();
        Box.SelectionChanged += (_, _) => OnSelectionChanged();
        Box.Paste += OnPaste;
        Box.PreviewKeyDown += OnPreviewKeyDown;
        Box.TextCompositionStarted += (_, _) => { composing = true; textBeforeComposition = Text; };
        Box.TextCompositionEnded += (_, _) => OnCompositionEnded();
        // The first size means the control has its template, which puts its own font and color on all the text
        // in it. With a tab or view that starts out hidden, this comes only when it is first shown.
        Box.SizeChanged += (_, _) =>
        {
            if (templateApplied || Box.ActualWidth <= 0) return;
            templateApplied = true;
            AttachScroller();
            if (Text.Length != 0) StyleAllSilently();
        };
        middleScroller = new MiddleClickScroller(Box, this, () => scroller);
        Box.AddHandler(PointerWheelChangedEvent, new PointerEventHandler(OnPointerWheel), true);
        Box.AddHandler(PointerPressedEvent, new PointerEventHandler(OnRightPressed), true);
        Box.ContextFlyout = BuildContextMenu();
        SizeChanged += (_, _) =>
        {
            UpdateInsets();
            // The room under the text goes by the height of the view.
            if (FocusMode && Parsed.Lines.Count > 0) Silently(() => StyleLine(Parsed.Lines[^1]));
        };
        Box.IsReadOnly = readOnly;
        RebuildStyles();
    }

    // MARK: Document access

    private string ReadDocument()
    {
        Box.Document.GetText(TextGetOptions.None, out string raw);
        // The document always ends in a paragraph mark of its own, which is not part of the text.
        if (raw.EndsWith('\r')) raw = raw[..^1];
        return raw.Replace('\r', '\n');
    }

    /// <summary>Runs a change the document would refuse in a read-only view, and that is not a user's edit.</summary>
    private void Silently(Action action)
    {
        applying++;
        bool wasReadOnly = Box.IsReadOnly;
        if (wasReadOnly) Box.IsReadOnly = false;
        try
        {
            action();
        }
        finally
        {
            if (wasReadOnly) Box.IsReadOnly = true;
            applying--;
        }
    }

    private void WriteRange(int start, int end, string replacement) => Silently(() =>
    {
        var range = Box.Document.GetRange(start, end);
        if (replacement.Length == 0) range.Delete(TextRangeUnit.Character, 0);
        else range.SetText(TextSetOptions.None, replacement.Replace('\n', '\r'));
    });

    public int CaretPosition => Math.Min(Box.Document.Selection.StartPosition, Text.Length);

    /// <summary>Within the text. Select All, or a drag to the very end, also takes the document's closing paragraph mark,
    /// which is not part of the text, and a selection that reaches past its end cannot be replaced.</summary>
    public TextRange SelectedRange
    {
        get
        {
            var selection = Box.Document.Selection;
            int start = Math.Min(selection.StartPosition, Text.Length), end = Math.Clamp(selection.EndPosition, start, Text.Length);
            return new TextRange(start, end - start);
        }
    }

    public void SetSelection(int start, int length = 0) => Box.Document.Selection.SetRange(start, start + length);

    public string SelectedText
    {
        get
        {
            var r = SelectedRange;
            return r.Length == 0 ? "" : Text.Substring(r.Location, Math.Min(r.Length, Text.Length - r.Location));
        }
    }

    // MARK: Commands

    /// <summary>Replaces the whole text without touching undo: for loading a document.</summary>
    public void Load(string text)
    {
        text = ScreenplayFile.Clean(text);
        Silently(() =>
        {
            Parsed = FountainParser.Parse(text, 0);
            LoadStyled(text);
            SetSelection(0);
        });
        History.Clear();
        AfterTextChange();
        UpdateOutline();
    }

    /// <summary>Replaces the whole text as a single undoable edit, which what is typed next does not join.</summary>
    public void ReplaceAll(string text) => Apply(Difference(ScreenplayFile.Clean(text), CaretPosition), isClosed: true);

    /// <summary>The edit that turns the text into this one, without what stays at the start and at the end: undo then
    /// comes back to where the change was.</summary>
    private TextEdit Difference(string text, int caret)
    {
        int shared = Math.Min(text.Length, Text.Length), prefix = 0, suffix = 0;
        while (prefix < shared && text[prefix] == Text[prefix]) prefix++;
        while (suffix < shared - prefix && text[text.Length - 1 - suffix] == Text[Text.Length - 1 - suffix]) suffix++;
        // Never through the middle of a character written as two units, such as an emoji.
        if (prefix > 0 && char.IsHighSurrogate(text[prefix - 1])) prefix--;
        if (suffix > 0 && char.IsLowSurrogate(text[text.Length - suffix])) suffix--;
        return new TextEdit(new TextRange(prefix, Text.Length - prefix - suffix), text[prefix..(text.Length - suffix)], Math.Clamp(caret, 0, text.Length));
    }

    /// <summary>Puts the markup on the selection, or takes it off.</summary>
    public void Format(Markup markup)
    {
        if (IsReadOnlyView) return;
        SyncFromDocument();
        var range = SelectedRange;
        // A double click takes the space after the word along.
        while (range.Length > 0 && Text[range.End - 1] == ' ') range = range with { Length = range.Length - 1 };
        var edit = ScriptTools.Toggle(markup, Text, range);
        if (edit != null) Apply(edit);
    }

    /// <summary>A scene to another place in the order, with its text. The caret goes with it.</summary>
    public void MoveScene(int from, int to)
    {
        SyncFromDocument();
        if (ScriptTools.MoveScene(Text, from, to) is not { } moved || moved == Text) return;
        var scenes = FountainParser.Parse(moved).Scenes;
        Apply(Difference(moved, scenes[Math.Clamp(to, 0, scenes.Count - 1)].Location));
        UpdateOutline();
    }

    /// <summary>Writes the scene numbers into the headings, or takes them out. The caret stays on its line.</summary>
    public void SetSceneNumbersLocked(bool locked)
    {
        SyncFromDocument();
        string text = locked ? ScriptTools.LockSceneNumbers(Text) : ScriptTools.UnlockSceneNumbers(Text);
        if (text == Text) return;
        int line = Parsed.LineIndex(CaretPosition), column = CaretPosition - Parsed.Lines[line].Range.Location;
        var range = FountainParser.Parse(text).Lines[line].Range;
        double offset = scroller?.VerticalOffset ?? 0;
        Apply(Difference(text, range.Location + Math.Min(column, range.Length)));
        scroller?.ChangeView(null, offset, null, true);
        UpdateOutline();
    }

    /// <summary>Inserts text at the caret as one undoable edit.</summary>
    public void InsertAtCaret(string inserted)
    {
        var range = SelectedRange;
        Apply(new TextEdit(range, inserted, range.Location + inserted.Length));
    }

    public void SetFontSize(double size)
    {
        if (size == fontSize) return;
        fontSize = size;
        RebuildStyles();
        UpdateInsets();
        StyleAllSilently();
        HighlightOccurrences();
    }

    public void SetTheme(EditorTheme newTheme, bool dark)
    {
        if (newTheme == theme && dark == isDark) return;
        theme = newTheme;
        isDark = dark;
        RebuildStyles();
        UpdateInsets();
        StyleAllSilently();
        HighlightOccurrences();
    }

    /// <summary>Whether the speech the caret is in is the second of a dual dialogue, and whether the command can do anything there.</summary>
    public ScriptTools.DualDialogueState DualDialogue => ScriptTools.DualDialogue(Text, CaretPosition);

    /// <summary>The `^` after the name of the speech the caret is in, on or off, as one step of undo.</summary>
    public void ToggleDualDialogue()
    {
        if (IsReadOnlyView) return;
        SyncFromDocument();
        var edit = ScriptTools.ToggleDualDialogue(Text, CaretPosition);
        if (edit != null) Apply(edit);
    }

    public void SetCurrentElement(ElementKind kind)
    {
        var edit = FountainEditing.Convert(Text, CaretPosition, kind);
        if (edit != null) Apply(edit);
    }

    public void FocusEditor() => Box.Focus(FocusState.Programmatic);

    internal void Reveal(SceneInfo scene) => Reveal(scene.Location);

    public void Reveal(int location)
    {
        location = Math.Min(location, Text.Length);
        FocusEditor();
        SetSelection(location);
        ScrollToTop(location);
    }

    /// <summary>Puts the line at the top of the view; a plain scroll into view would leave a scene at the bottom edge.</summary>
    private void ScrollToTop(int location)
    {
        if (scroller == null) return;
        var range = Box.Document.GetRange(location, location);
        range.GetRect(PointOptions.ClientCoordinates, out var rect, out _);
        // The rectangle counts from the top of the document, wherever it is scrolled to.
        scroller.ChangeView(null, Math.Max(0, rect.Top - 16), null, true);
    }

    /// <summary>Where the line is in the document, for the checks in the self-test.</summary>
    internal double DocumentTop(int location)
    {
        Box.Document.GetRange(location, location).GetRect(PointOptions.ClientCoordinates, out var rect, out _);
        return rect.Top;
    }

    public void ScrollToStart() => scroller?.ChangeView(null, 0, null, true);

    /// <summary>Where the user was, in a text that has just been opened again. The text can only be scrolled once it is laid out.</summary>
    internal void RestorePlace(int caret, double offset)
    {
        void Go()
        {
            SetSelection(Math.Min(caret, Text.Length));
            // After the text box has brought the caret into view.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => scroller?.ChangeView(null, offset, null, true));
        }
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            Box.Loaded -= OnLoaded;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Go);
        }
        Box.Loaded += OnLoaded;
    }

    public double VerticalOffset => scroller?.VerticalOffset ?? 0;

    public void FindNext(bool forward)
    {
        if (HasOccurrenceMode) StepOccurrence(forward ? 1 : -1);
    }

    public bool Undo()
    {
        if (History.TakeUndo() is not { } step) return false;
        Replay(step.Location, step.Inserted.Length, step.Removed, step.Before);
        if (step.View is { } view) ScrollTo(view);
        return true;
    }

    public bool Redo()
    {
        if (History.TakeRedo() is not { } step) return false;
        Replay(step.Location, step.Removed.Length, step.Inserted, step.After);
        return true;
    }

    public bool CanUndo => History.CanUndo;
    public bool CanRedo => History.CanRedo;

    private void ScrollTo(double offset) => scroller?.ChangeView(null, offset, null, true);

    private void Replay(int location, int removeLength, string insert, TextRange? selection, bool keepsView = false)
    {
        double offset = VerticalOffset;
        if (IsLarge(location, removeLength, insert))
        {
            ReplaceWhole(Text[..location] + insert + Text[(location + removeLength)..]);
        }
        else
        {
            WriteRange(location, location + removeLength, insert);
            Text = Text[..location] + insert + Text[(location + removeLength)..];
            MarkEdited(location, insert.Length);
        }
        ghostRange = null;
        if (selection is { } range) SetSelection(range.Location, range.Length);
        else SetSelection(location + insert.Length);
        AfterTextChange();
        NudgeCaret();
        TextEdited?.Invoke();
        ScheduleOutline();
        if (keepsView) ScrollTo(offset);
        else FollowCaret();
    }

    // MARK: The assistant

    bool IAssistedScript.IsComposing => composing;

    /// <summary>The user may be reading or writing elsewhere in the text: nothing moves but what the edit changes.</summary>
    void IAssistedScript.Apply(McpText.Edit edit)
    {
        SyncFromDocument();
        double offset = VerticalOffset;
        var selection = SelectedRange;
        var change = Difference(edit.Text, 0);
        var after = Moved(selection, change.Range, change.Replacement.Length);
        Apply(change with { Caret = after.Location, SelectionLength = after.Length }, edit, offset);
    }

    void IAssistedScript.UndoInPlace()
    {
        var selection = SelectedRange;
        if (History.TakeUndo() is not { } step) return;
        Replay(step.Location, step.Inserted.Length, step.Removed,
            Moved(selection, new TextRange(step.Location, step.Inserted.Length), step.Removed.Length), keepsView: true);
    }

    /// <summary>Where a selection is once the text in the range has been replaced with one of the given length. Within the range it
    /// becomes a caret at the same place, or at the end of what is there now.</summary>
    private static TextRange Moved(TextRange selection, TextRange replaced, int length)
    {
        if (selection.End <= replaced.Location) return selection;
        if (selection.Location >= replaced.End) return selection with { Location = selection.Location - replaced.Length + length };
        return new TextRange(Math.Min(selection.Location, replaced.Location + length), 0);
    }

    /// <summary>The whole text, or a good part of it: formatting that much line by line would take too long.</summary>
    private bool IsLarge(int location, int removeLength, string insert) =>
        (location == 0 && removeLength == Text.Length) || removeLength + insert.Length > 4000;

    /// <summary>Only when the caret's line is not in view: the document's own scrolling takes it to the bottom edge even when it is.</summary>
    private void ScrollCaretIntoView()
    {
        // Below the view it is left to the document, which knows its new height before the scroller does.
        if (scroller != null && DocumentTop(Box.Document.Selection.EndPosition) + LineHeight <= scroller.VerticalOffset + scroller.ViewportHeight)
            BringCaretIntoView(forward: true);
        else
        {
            Box.Document.Selection.ScrollIntoView(PointOptions.None);
            KeepCaretClear();
        }
    }

    /// <summary>After the document has scrolled by itself, which goes only to the edge of the view, under the status bubbles.</summary>
    private void KeepCaretClear()
    {
        if (FocusMode) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => BringCaretIntoView(forward: true));
    }

    /// <summary>When a paragraph changes its look under the caret, the control keeps drawing the caret
    /// where it was, until it moves. So it moves, there and back.</summary>
    private void NudgeCaret()
    {
        var selection = SelectedRange;
        if (selection.Length != 0) return;
        applying++;
        SetSelection(selection.Location > 0 ? selection.Location - 1 : selection.Location + 1);
        SetSelection(selection.Location);
        applying--;
    }

    public void Cut()
    {
        if (!IsReadOnlyView) Box.Document.Selection.Cut();
    }

    public void Copy() => Box.Document.Selection.Copy();

    public void SelectAll() => SetSelection(0, Text.Length);

    public async void PasteFromClipboard()
    {
        try
        {
            var content = Clipboard.GetContent();
            if (!IsReadOnlyView && content.Contains(StandardDataFormats.Text)) InsertPlain(await content.GetTextAsync());
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            // Another program has the clipboard just now, or took back what it had put on it. Nothing is pasted.
        }
    }

    private void InsertPlain(string pasted)
    {
        string text = Normalize(pasted);
        var range = SelectedRange;
        Apply(new TextEdit(range, text, range.Location + text.Length));
    }

    private static string Normalize(string text) => ScreenplayFile.Clean(text);

    // MARK: Character occurrences

    /// <summary>Marks every occurrence of the name in the text and goes to the first. Null clears it all.</summary>
    public void SelectCharacter(string? name)
    {
        SearchQuery = null;
        SelectedCharacter = name;
        Occurrences = name != null ? FountainParser.Parse(Text).Occurrences(name) : [];
        CurrentOccurrence = null;
        if (Occurrences.Count == 0) HighlightOccurrences();
        else ShowOccurrence(0);
        OccurrencesChanged?.Invoke();
    }

    /// <summary>Marks every match of the text while it is being typed. The search field keeps the focus.</summary>
    public void Search(string query)
    {
        SelectedCharacter = null;
        SearchQuery = query.Length == 0 ? null : query;
        Occurrences = FountainParser.Parse(Text).OccurrencesMatching(query);
        CurrentOccurrence = null;
        if (Occurrences.Count == 0)
        {
            HighlightOccurrences();
        }
        else
        {
            int caret = CaretPosition;
            int first = Occurrences.FindIndex(o => o.Range.Location >= caret);
            ShowOccurrence(first >= 0 ? first : 0, takeFocus: false);
        }
        OccurrencesChanged?.Invoke();
    }

    public void ShowOccurrence(int index, bool takeFocus = true)
    {
        if (index < 0 || index >= Occurrences.Count) return;
        CurrentOccurrence = index;
        HighlightOccurrences();
        var range = Occurrences[index].Range;
        // The current match is marked by color alone, not selected: a click in the sidebar or the
        // search field keeps the focus away from the text.
        if (takeFocus)
        {
            SetSelection(range.End);
            DispatcherQueue.TryEnqueue(FocusEditor);
        }
        Box.Document.GetRange(range.Location, range.End).ScrollIntoView(PointOptions.None);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (scroller == null || range.End > Text.Length) return;
            double hidden = DocumentTop(range.Location) + LineHeight - scroller.VerticalOffset - (scroller.ViewportHeight - StatusRoom);
            if (hidden > 0) ScrollTo(scroller.VerticalOffset + hidden);
        });
        OccurrencesChanged?.Invoke();
    }

    public void StepOccurrence(int step, bool takeFocus = true)
    {
        if (Occurrences.Count == 0) return;
        int count = Occurrences.Count;
        ShowOccurrence(((CurrentOccurrence ?? -Math.Sign(step)) + step + count) % count, takeFocus);
    }

    /// <summary>Replaces the current match and goes on to the next one.</summary>
    public void ReplaceOccurrence(string replacement)
    {
        if (IsReadOnlyView || SearchQuery == null) return;
        SyncFromDocument();
        RefreshOccurrences(FountainParser.Parse(Text));
        if (CurrentOccurrence is not int index) return;
        var range = Occurrences[index].Range;
        replacement = ScriptTools.ReplacementFor(Parsed, range, replacement);
        Apply(new TextEdit(range, replacement, range.Location + replacement.Length));
        Search(SearchQuery);
    }

    /// <summary>Replaces every match, as a single step of undo.</summary>
    public void ReplaceOccurrences(string replacement)
    {
        if (IsReadOnlyView || SearchQuery == null) return;
        SyncFromDocument();
        RefreshOccurrences(FountainParser.Parse(Text));
        if (Occurrences.Count == 0) return;
        int start = Occurrences[0].Range.Location, position = start;
        var text = new StringBuilder();
        foreach (var occurrence in Occurrences)
        {
            text.Append(Text, position, occurrence.Range.Location - position).Append(ScriptTools.ReplacementFor(Parsed, occurrence.Range, replacement));
            position = occurrence.Range.End;
        }
        Apply(new TextEdit(new TextRange(start, position - start), text.ToString(), start + text.Length));
        Search(SearchQuery);
    }

    private void HighlightOccurrences()
    {
        var lines = Parsed.Lines;
        Silently(() =>
        {
            Box.Document.BatchDisplayUpdates();
            foreach (int index in highlightedLines)
                if (index < lines.Count) StyleLine(lines[index]);
            highlightedLines.Clear();
            var palette = theme.Palette(isDark);
            for (int i = 0; i < Occurrences.Count; i++)
            {
                var range = Occurrences[i].Range;
                if (range.End > Text.Length) continue;
                var format = Box.Document.GetRange(range.Location, range.End).CharacterFormat;
                if (i == CurrentOccurrence)
                {
                    format.BackgroundColor = ToColor(palette.Text);
                    format.ForegroundColor = ToColor(palette.Paper);
                }
                else
                {
                    format.BackgroundColor = ToColor(palette.Highlight);
                }
                if (lines.Count > 0) highlightedLines.Add(Parsed.LineIndex(range.Location));
            }
            Box.Document.ApplyDisplayUpdates();
        });
    }

    private void RefreshOccurrences(Screenplay play)
    {
        if (!HasOccurrenceMode) return;
        int oldLocation = CurrentOccurrence is int c && c < Occurrences.Count ? Occurrences[c].Range.Location : 0;
        var fresh = SelectedCharacter != null ? play.Occurrences(SelectedCharacter) : play.OccurrencesMatching(SearchQuery ?? "");
        if (!fresh.SequenceEqual(Occurrences))
        {
            Occurrences = fresh;
            int next = fresh.FindIndex(o => o.Range.Location >= oldLocation);
            CurrentOccurrence = fresh.Count == 0 ? null : next >= 0 ? next : fresh.Count - 1;
            OccurrencesChanged?.Invoke();
        }
        HighlightOccurrences();
    }

    /// <summary>The lines that changed since the given text, to be marked in print.</summary>
    internal IReadOnlySet<int>? RevisedSince(string? earlier) => earlier == null ? null : ScriptTools.RevisedLines(earlier, Text);

    internal byte[] PdfData(string? title, PrintOptions? options = null, string? revisedSince = null) =>
        PdfRenderer.Render(FountainParser.Parse(Text), pageFormat, title, RevisedSince(revisedSince), options);

    public (int Page, int Row)? PdfPosition(SceneInfo scene) =>
        Paginator.Position(scene.Location, Paginator.Paginate(FountainParser.Parse(Text), pageFormat));

    // MARK: Edits

    private void Apply(TextEdit edit, McpText.Edit? assistant = null, double? view = null, bool isClosed = false)
    {
        if (IsReadOnlyView) return;
        SyncFromDocument();
        if (edit.Range.Length == 0 && edit.Replacement.Length == 0)
        {
            // Only the caret moves, so the document must not count as edited.
            SetSelection(edit.Caret, edit.SelectionLength);
            OnSelectionChanged();
            ScrollCaretIntoView();
            return;
        }
        string removed = Text.Substring(edit.Range.Location, edit.Range.Length);
        var before = SelectedRange;
        if (IsLarge(edit.Range.Location, edit.Range.Length, edit.Replacement))
        {
            ReplaceWhole(Text[..edit.Range.Location] + edit.Replacement + Text[edit.Range.End..]);
        }
        else
        {
            WriteRange(edit.Range.Location, edit.Range.End, edit.Replacement);
            Text = Text[..edit.Range.Location] + edit.Replacement + Text[edit.Range.End..];
            MarkEdited(edit.Range.Location, edit.Replacement.Length);
        }
        History.Push(new UndoStep(edit.Range.Location, removed, edit.Replacement, DateTime.UtcNow, before, new TextRange(edit.Caret, edit.SelectionLength))
        {
            Assistant = assistant, View = view, IsClosed = isClosed,
        }, canMerge: false);
        ghostRange = null;
        SetSelection(edit.Caret, edit.SelectionLength);
        AfterTextChange();
        NudgeCaret();
        TextEdited?.Invoke();
        ScheduleOutline();
        if (view is { } offset) ScrollTo(offset);
        else FollowCaret();
    }

    /// <summary>A new text for the whole document goes in the way a loaded file does. Working on a document
    /// left empty range by range crashes its component from time to time, in native code that nothing here can catch.</summary>
    private void ReplaceWhole(string text) => Silently(() =>
    {
        Parsed = FountainParser.Parse(text, 0);
        LoadStyled(text);
        editedRange = null;
    });

    private void MarkEdited(int location, int length)
    {
        var range = new TextRange(location, length);
        if (editedRange is { } old)
        {
            int start = Math.Min(old.Location, range.Location);
            int end = Math.Max(old.End, range.End);
            editedRange = new TextRange(start, end - start);
        }
        else
        {
            editedRange = range;
        }
    }

    /// <summary>Whatever the document did by itself (typing, Backspace, cut, drag and drop): works out the edit
    /// from the difference, and from there it goes the same way as an edit made by a command.</summary>
    internal void SyncFromDocument()
    {
        if (applying > 0) return;
        string current = ReadDocument();
        if (current == Text) return;

        int prefix = 0;
        int shared = Math.Min(current.Length, Text.Length);
        while (prefix < shared && current[prefix] == Text[prefix]) prefix++;
        int suffix = 0;
        while (suffix < shared - prefix && current[current.Length - 1 - suffix] == Text[Text.Length - 1 - suffix]) suffix++;
        string removed = Text.Substring(prefix, Text.Length - prefix - suffix);
        string inserted = current.Substring(prefix, current.Length - prefix - suffix);

        if (composing)
        {
            Text = current;
            MarkEdited(prefix, inserted.Length);
            AfterTextChange();
            return;
        }

        string normalized = Normalize(inserted);
        if (!normalized.Contains('\n') && Parsed.Lines.Count > 0)
        {
            var kind = Parsed.Lines[Parsed.LineIndex(prefix)].Kind;
            if (kind is ElementKind.Character or ElementKind.SceneHeading) normalized = normalized.Upper();
        }
        if (normalized != inserted)
        {
            // From the document itself: CaretPosition keeps within Text, which is still the one before the typing.
            int caretOffset = Box.Document.Selection.StartPosition - (prefix + inserted.Length);
            WriteRange(prefix, prefix + inserted.Length, normalized);
            current = current[..prefix] + normalized + current[(prefix + inserted.Length)..];
            inserted = normalized;
            SetSelection(prefix + inserted.Length + caretOffset);
        }

        typedOneCharacter = inserted.Length > 0 && inserted.Graphemes().Length == 1 && inserted != "\n";
        Text = current;
        MarkEdited(prefix, inserted.Length);
        History.Push(new UndoStep(prefix, removed, inserted, DateTime.UtcNow), canMerge: true);
        AfterTextChange();
        TextEdited?.Invoke();
        ScheduleOutline();
        CenterCaret();
        KeepCaretClear();
        CompleteCharacterName();
    }

    private void OnCompositionEnded()
    {
        composing = false;
        string? before = textBeforeComposition;
        textBeforeComposition = null;
        if (before == null) return;
        string after = ReadDocument();
        // Back to the state before the composition, so the result counts as one typed edit.
        Text = before;
        if (after != before) SyncFromDocument();
    }

    private void OnPaste(object sender, TextControlPasteEventArgs e)
    {
        // Plain text only: the document must not take over fonts from elsewhere.
        e.Handled = true;
        PasteFromClipboard();
    }

    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool shift = IsDown(VirtualKey.Shift);
        bool ctrl = IsDown(VirtualKey.Control);
        if (e.Key is VirtualKey.PageUp or VirtualKey.PageDown or VirtualKey.Home or VirtualKey.End && !IsDown(VirtualKey.Menu))
        {
            e.Handled = Navigate(e.Key, ctrl, shift);
            return;
        }
        if (e.Key is VirtualKey.Down or VirtualKey.Right) KeepCaretClear();
        if (IsReadOnlyView) return;
        switch (e.Key)
        {
            case VirtualKey.Enter when !ctrl:
                e.Handled = true;
                if (shift)
                {
                    InsertPlain("\n");
                }
                else
                {
                    PressEnter();
                }
                break;
            case VirtualKey.Tab when !ctrl && !shift:
                e.Handled = true;
                PressTab();
                break;
            case VirtualKey.Escape when HasOccurrenceMode:
                e.Handled = true;
                PressEscape();
                break;
        }
    }

    /// <summary>Page Up and Down, Home and End. The document's own handling of the page keys only walks the caret to the
    /// edge of the view the first time, and leaves the top margin hanging out at the start of the text.</summary>
    public bool Navigate(VirtualKey key, bool ctrl, bool shift)
    {
        var selection = Box.Document.Selection;
        switch (key)
        {
            case VirtualKey.Home:
                selection.HomeKey(ctrl ? TextRangeUnit.Story : TextRangeUnit.Line, shift);
                if (ctrl) scroller?.ChangeView(null, 0, null, true);
                else BringCaretIntoView(forward: false);
                return true;
            case VirtualKey.End:
                selection.EndKey(ctrl ? TextRangeUnit.Story : TextRangeUnit.Line, shift);
                if (ctrl) scroller?.ChangeView(null, scroller.ScrollableHeight, null, true);
                else BringCaretIntoView(forward: true);
                return true;
            case VirtualKey.PageDown:
            case VirtualKey.PageUp:
                if (scroller == null) return false;
                bool down = key == VirtualKey.PageDown;
                // A page less a line, so that the eye has something to hold on to.
                int lines = Math.Max(1, (int)((scroller.ViewportHeight - StatusRoom) / LineHeight) - 1);
                // Read before moving: the document scrolls by itself to follow the caret.
                double before = scroller.VerticalOffset;
                int moved = down ? selection.MoveDown(TextRangeUnit.Line, lines, shift) : selection.MoveUp(TextRangeUnit.Line, lines, shift);
                if (moved < lines)
                {
                    // Near the end the caret runs out of lines: the rest of the way goes to the end itself.
                    if (down) selection.EndKey(TextRangeUnit.Story, shift);
                    else selection.HomeKey(TextRangeUnit.Story, shift);
                }
                double step = lines * LineHeight;
                double target = Math.Clamp(before + (down ? step : -step), 0, scroller.ScrollableHeight);
                scroller.ChangeView(null, moved < lines ? (down ? scroller.ScrollableHeight : 0) : target, null, true);
                if (moved >= lines) BringCaretIntoView(down, target);
                return true;
        }
        return false;
    }

    /// <summary>Scrolls only as far as the caret's line needs.</summary>
    private void BringCaretIntoView(bool forward, double? from = null)
    {
        if (scroller == null) return;
        var selection = Box.Document.Selection;
        double top = DocumentTop(forward ? selection.EndPosition : selection.StartPosition);
        double offset = from ?? scroller.VerticalOffset;
        if (top < offset) offset = top - LineHeight;
        else if (top + LineHeight > offset + scroller.ViewportHeight - StatusRoom) offset = top + LineHeight - scroller.ViewportHeight + StatusRoom;
        else if (from == null) return;
        scroller.ChangeView(null, Math.Clamp(offset, 0, scroller.ScrollableHeight), null, true);
    }

    public void PressEnter()
    {
        SyncFromDocument();
        AcceptGhost();
        var selection = SelectedRange;
        var edit = selection.Length == 0 ? FountainEditing.Enter(Text, selection.Location) : null;
        if (edit != null) Apply(edit);
        else Apply(new TextEdit(selection, "\n", selection.Location + 1));
    }

    public void PressTab()
    {
        SyncFromDocument();
        if (AcceptGhost()) return;
        var edit = FountainEditing.Cycle(Text, CaretPosition);
        if (edit != null) Apply(edit);
    }

    public void PressEscape()
    {
        int caret = SelectedRange.End;
        SelectCharacter(null);
        SetSelection(caret);
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnPointerWheel(object sender, PointerRoutedEventArgs e)
    {
        if (!IsDown(VirtualKey.Control)) return;
        int delta = e.GetCurrentPoint(Box).Properties.MouseWheelDelta;
        if (delta != 0) WheelZoomRequested?.Invoke(Math.Sign(delta));
        e.Handled = true;
    }

    private void OnSelectionChanged()
    {
        var selection = SelectedRange;
        if (ghostRange is { } ghost && selection != ghost) ghostRange = null;
        bool selected = selection.Length > 0;
        if (selected != HasSelection)
        {
            HasSelection = selected;
            SelectionStateChanged?.Invoke();
        }
        if (Parsed.Lines.Count == 0 || applying > 0) return;
        // Typing also lands here, just before the new text is taken over. The caret is already where the new text puts it: in
        // the old one that can be the next line, which would make the single letter before it a character's name.
        if (Box.Document.GetRange(0, TextConstants.MaxUnitCount).EndPosition != Text.Length + 1) return;
        // Only moving to another line can change how the text is classified.
        if (Parsed.LineIndex(selection.Location) != caretLine)
        {
            AfterTextChange();
            return;
        }
        UpdateCaretState();
        // The word the caret has just left may be a mistake.
        ScheduleMarks();
    }

    private MenuFlyout BuildContextMenu()
    {
        var menu = new MenuFlyout();
        // Each time it opens, as the corrections for a misspelled word go on top.
        menu.Opening += (_, _) => FillContextMenu(menu);
        FillContextMenu(menu);
        return menu;
    }

    private void FillContextMenu(MenuFlyout menu)
    {
        menu.Items.Clear();
        if (!IsReadOnlyView) AddSuggestions(menu);
        void Add(string key, Symbol icon, Action action, string shortcut)
        {
            var item = new MenuFlyoutItem { Text = Strings.L(key), Icon = new SymbolIcon(icon), KeyboardAcceleratorTextOverride = shortcut };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        if (!IsReadOnlyView) Add("Kivágás", Symbol.Cut, Cut, "Ctrl+X");
        Add("Másolás", Symbol.Copy, Copy, "Ctrl+C");
        if (!IsReadOnlyView) Add("Beillesztés", Symbol.Paste, PasteFromClipboard, "Ctrl+V");
        menu.Items.Add(new MenuFlyoutSeparator());
        if (!IsReadOnlyView)
        {
            Add("Visszavonás", Symbol.Undo, () => Undo(), "Ctrl+Z");
            Add("Mégis", Symbol.Redo, () => Redo(), "Ctrl+Y");
            menu.Items.Add(new MenuFlyoutSeparator());
        }
        Add("Összes kijelölése", Symbol.SelectAll, SelectAll, "Ctrl+A");
        if (IsReadOnlyView) return;
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(FormatMenu(Format));
        menu.Items.Add(new MenuFlyoutSeparator());
        var dual = DualDialogue;
        var dualItem = new ToggleMenuFlyoutItem
        {
            Text = Strings.L("Kettős párbeszéd"), KeyboardAcceleratorTextOverride = "Ctrl+Shift+D", IsChecked = dual.IsOn, IsEnabled = dual.IsAvailable,
        };
        dualItem.Click += (_, _) => ToggleDualDialogue();
        menu.Items.Add(dualItem);
    }

    /// <summary>The Format submenu, for the menu bar and the context menu alike.</summary>
    internal static MenuFlyoutSubItem FormatMenu(Action<Markup> format)
    {
        var menu = new MenuFlyoutSubItem { Text = Strings.L("Formázás"), Icon = new SymbolIcon(Symbol.Font) };
        foreach (var (markup, shortcut) in new[]
        {
            (Markup.Bold, "Ctrl+B"), (Markup.Italic, "Ctrl+I"), (Markup.Underline, "Ctrl+U"),
            (Markup.Note, "Ctrl+Shift+M"), (Markup.Boneyard, "Ctrl+Shift+K"), (Markup.Centered, "Ctrl+Shift+C"),
        })
        {
            var item = new MenuFlyoutItem { Text = markup.DisplayName(), KeyboardAcceleratorTextOverride = shortcut };
            item.Click += (_, _) => format(markup);
            menu.Items.Add(item);
            if (markup == Markup.Underline) menu.Items.Add(new MenuFlyoutSeparator());
        }
        return menu;
    }

    // MARK: Styling

    private static Color ToColor(uint hex) => Color.FromArgb(255, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    private void RebuildStyles()
    {
        // Courier New's advance is 1229/2048 of the size, the same on every system.
        charWidth = FontPoints / PointsPerDip * 1229.0 / 2048.0;
        var palette = theme.Palette(isDark);
        characterFormats.Clear();
        paragraphFormats.Clear();
        foreach (var kind in Enum.GetValues<ElementKind>())
        {
            var (character, paragraph) = Formats(kind, palette);
            characterFormats[kind] = character;
            paragraphFormats[kind] = paragraph;
        }
        // The caret takes its color from this, and it should stand out on the theme's paper.
        Box.Foreground = new SolidColorBrush(ToColor(palette.Heading));
        Box.SelectionHighlightColor = new SolidColorBrush((Color)Application.Current.Resources["SystemAccentColor"]);
        Box.Resources["TextControlForeground"] = Box.Foreground;
        Box.Resources["TextControlForegroundPointerOver"] = Box.Foreground;
        Box.Resources["TextControlForegroundFocused"] = Box.Foreground;
        // On this view rather than the paper layer, so that it can follow the rounded corner of the window's content.
        Background = new SolidColorBrush(ToColor(palette.Desk));
        paper.Update(theme, isDark, PaperWidth, LineHeight, TopMargin);
    }

    /// <summary>How an element looks, whichever way it gets into the document.</summary>
    private readonly record struct ElementStyle(uint Color, bool Bold, bool Italic, double LeftColumns, double RightColumns, ParagraphAlignment Alignment);

    private static ElementStyle StyleOf(ElementKind kind, ThemePalette palette)
    {
        // The right indent counts from the paper's right edge, 60 columns from its left.
        static double Right(double start, double width) => 60 - start - width;
        var left = ParagraphAlignment.Left;
        return kind switch
        {
            ElementKind.SceneHeading => new(palette.Heading, true, false, 0, 0, left),
            ElementKind.Character => new(palette.Character, false, false, 22, 0, left),
            ElementKind.Parenthetical => new(palette.Parenthetical, false, false, 16, Right(16, 25), left),
            ElementKind.Dialogue => new(palette.Dialogue, false, false, 10, Right(10, 35), left),
            ElementKind.Transition => new(palette.Transition, false, false, 0, 0, ParagraphAlignment.Right),
            ElementKind.Centered => new(palette.Text, false, false, 0, 0, ParagraphAlignment.Center),
            ElementKind.Lyrics => new(palette.Text, false, true, 0, 0, left),
            ElementKind.Section => new(palette.Section, true, false, 0, 0, left),
            ElementKind.Synopsis => new(palette.Synopsis, false, true, 0, 0, left),
            ElementKind.PageBreak or ElementKind.Comment or ElementKind.TitlePage => new(palette.Synopsis, false, false, 0, 0, left),
            _ => new(palette.Text, false, false, 0, 0, left),
        };
    }

    private (ITextCharacterFormat, ITextParagraphFormat) Formats(ElementKind kind, ThemePalette palette)
    {
        var style = StyleOf(kind, palette);
        var character = Box.Document.GetDefaultCharacterFormat().GetClone();
        var paragraph = Box.Document.GetDefaultParagraphFormat().GetClone();
        character.Name = "Courier New";
        character.Size = (float)FontPoints;
        character.Bold = style.Bold ? FormatEffect.On : FormatEffect.Off;
        character.Italic = style.Italic ? FormatEffect.On : FormatEffect.Off;
        character.Underline = UnderlineType.None;
        character.ForegroundColor = ToColor(style.Color);
        character.BackgroundColor = Colors.Transparent;
        paragraph.SetIndents(0, (float)(style.LeftColumns * charWidth * PointsPerDip), (float)(style.RightColumns * charWidth * PointsPerDip));
        paragraph.Alignment = style.Alignment;
        paragraph.SetLineSpacing(LineSpacingRule.Exactly, (float)(LineHeight * PointsPerDip));
        paragraph.SpaceBefore = 0;
        paragraph.SpaceAfter = 0;
        return (character, paragraph);
    }

    private readonly record struct TextRun(int Start, int End, uint Color, bool Bold, bool Italic, bool Underline);

    /// <summary>The line cut into pieces of one look: markup and markers fade, notes get their color, emphasis applies.</summary>
    private List<TextRun> RunsOf(Line line, ThemePalette palette)
    {
        var runs = LitRunsOf(line, palette);
        if (!IsDimmed(line)) return runs;
        uint dimmed = Dimmed(palette);
        return runs.Select(r => r with { Color = dimmed }).ToList();
    }

    private static List<TextRun> LitRunsOf(Line line, ThemePalette palette)
    {
        var style = StyleOf(line.Kind, palette);
        int length = line.Range.Length;
        bool emphasis = line.Kind != ElementKind.TitlePage && line.Kind != ElementKind.PageBreak && (line.Text.Contains('*') || line.Text.Contains('_'));
        if (!emphasis && line.MarkerLength == 0 && line.Hidden.Count == 0)
            return [new TextRun(0, length, style.Color, style.Bold, style.Italic, false)];

        var colors = new uint[length];
        var faded = new bool[length];
        Array.Fill(colors, style.Color);
        InlineStyle[]? styles = null;
        if (emphasis)
        {
            (styles, faded) = Emphasis.Scan(line.Text);
            for (int i = 0; i < length; i++)
            {
                if (faded[i]) colors[i] = palette.Marker;
            }
        }
        for (int i = 0; i < Math.Min(line.MarkerLength, length); i++) colors[i] = palette.Marker;
        foreach (var hidden in line.Hidden)
        {
            for (int i = hidden.Location; i < hidden.End; i++) colors[i] = palette.Note;
        }

        var runs = new List<TextRun>();
        int start = 0;
        while (start < length)
        {
            var inline = styles?[start] ?? InlineStyle.None;
            int end = start + 1;
            while (end < length && colors[end] == colors[start] && faded[end] == faded[start] && (styles?[end] ?? InlineStyle.None) == inline) end++;
            // Markup characters keep the element's own weight.
            bool plain = faded[start];
            runs.Add(new TextRun(start, end, colors[start],
                style.Bold || (!plain && inline.HasFlag(InlineStyle.Bold)),
                style.Italic || (!plain && inline.HasFlag(InlineStyle.Italic)),
                !plain && inline.HasFlag(InlineStyle.Underline)));
            start = end;
        }
        return runs;
    }

    private void StyleLine(Line line)
    {
        // With its paragraph mark, which is what holds the paragraph's format.
        var whole = Box.Document.GetRange(line.Range.Location, line.Range.End + 1);
        whole.CharacterFormat = characterFormats[line.Kind];
        whole.ParagraphFormat = paragraphFormats[line.Kind];
        if (line.Range.Location == 0) whole.ParagraphFormat.SpaceBefore = (float)(TopMargin * PointsPerDip);
        if (line.Range.End == Text.Length) whole.ParagraphFormat.SpaceAfter = (float)(RoomBelow * PointsPerDip);
        if (line.Range.Length == 0) return;
        var palette = theme.Palette(isDark);
        var style = StyleOf(line.Kind, palette);
        foreach (var run in RunsOf(line, palette))
        {
            if (run.Color == style.Color && run.Bold == style.Bold && run.Italic == style.Italic && !run.Underline) continue;
            var format = Box.Document.GetRange(line.Range.Location + run.Start, line.Range.Location + run.End).CharacterFormat;
            if (run.Color != style.Color) format.ForegroundColor = ToColor(run.Color);
            if (run.Bold != style.Bold) format.Bold = FormatEffect.On;
            if (run.Italic != style.Italic) format.Italic = FormatEffect.On;
            if (run.Underline) format.Underline = UnderlineType.Single;
        }
    }

    /// <summary>Puts the whole text in at once, formatted. As RTF, a long script takes a fraction of a second
    /// where formatting it line by line through the document's interface takes many.</summary>
    private void LoadStyled(string text)
    {
        const char B = (char)92;
        Text = text;
        focused = ParagraphAround(Parsed, Math.Min(CaretPosition, text.Length));
        var palette = theme.Palette(isDark);
        var table = new List<uint>();
        int ColorIndex(uint color)
        {
            int at = table.IndexOf(color);
            if (at < 0)
            {
                table.Add(color);
                at = table.Count - 1;
            }
            return at + 1;
        }

        var body = new StringBuilder(text.Length * 2 + 1024);
        int size = (int)Math.Round(FontPoints * 2);
        int lineTwips = (int)Math.Round(LineHeight * PointsPerDip * 20);
        double columnTwips = charWidth * PointsPerDip * 20;
        for (int l = 0; l < Parsed.Lines.Count; l++)
        {
            var line = Parsed.Lines[l];
            var style = StyleOf(line.Kind, palette);
            body.Append(B).Append("pard").Append(B).Append("li").Append((int)Math.Round(style.LeftColumns * columnTwips))
                .Append(B).Append("ri").Append((int)Math.Round(style.RightColumns * columnTwips))
                .Append(B).Append("sl-").Append(lineTwips).Append(B).Append("slmult0").Append(B).Append("sa0")
                .Append(B).Append("sb").Append(l == 0 ? (int)Math.Round(TopMargin * PointsPerDip * 20) : 0)
                .Append(B).Append(style.Alignment == ParagraphAlignment.Right ? "qr" : style.Alignment == ParagraphAlignment.Center ? "qc" : "ql");
            // The empty line's paragraph mark needs the look as well.
            body.Append(B).Append("f0").Append(B).Append("fs").Append(size).Append(B).Append("cf").Append(ColorIndex(style.Color))
                .Append(B).Append(style.Bold ? "b" : "b0").Append(B).Append(style.Italic ? "i" : "i0").Append(B).Append("ul0 ");
            foreach (var run in RunsOf(line, palette))
            {
                if (run.End == run.Start) continue;
                body.Append('{').Append(B).Append("cf").Append(ColorIndex(run.Color))
                    .Append(B).Append(run.Bold ? "b" : "b0").Append(B).Append(run.Italic ? "i" : "i0").Append(B).Append(run.Underline ? "ul " : "ul0 ");
                AppendEscaped(body, line.Text, run.Start, run.End);
                body.Append('}');
            }
            if (l + 1 < Parsed.Lines.Count) body.Append(B).Append("par");
            body.Append((char)10);
        }

        var rtf = new StringBuilder(body.Length + table.Count * 32 + 128);
        rtf.Append('{').Append(B).Append("rtf1").Append(B).Append("ansi").Append(B).Append("ansicpg1252").Append(B).Append("deff0").Append(B).Append("uc1")
            .Append('{').Append(B).Append("fonttbl{").Append(B).Append("f0").Append(B).Append("fmodern").Append(B).Append("fcharset0 Courier New;}}")
            .Append('{').Append(B).Append("colortbl ;");
        foreach (uint color in table)
            rtf.Append(B).Append("red").Append(color >> 16 & 0xFF).Append(B).Append("green").Append(color >> 8 & 0xFF).Append(B).Append("blue").Append(color & 0xFF).Append(';');
        rtf.Append('}').Append((char)10).Append(body).Append('}');
        Box.Document.SetText(TextSetOptions.FormatRtf, rtf.ToString());

        // RTF cannot carry everything a text may have in it, such as control characters.
        if (ReadDocument() != text)
        {
            Box.Document.SetText(TextSetOptions.None, text.Replace((char)10, (char)13));
            StyleAll();
        }
        else
        {
            // The last paragraph has no mark of its own in RTF, and would keep the document's default look.
            StyleLine(Parsed.Lines[^1]);
        }
    }

    private static void AppendEscaped(StringBuilder target, string text, int start, int end)
    {
        const char B = (char)92;
        for (int i = start; i < end; i++)
        {
            char c = text[i];
            if (c == B || c == '{' || c == '}') target.Append(B).Append(c);
            else if (c == (char)9) target.Append(B).Append("tab ");
            else if (c < 128) target.Append(c);
            else target.Append(B).Append('u').Append((short)c).Append('?');
        }
    }

    private void StyleAll()
    {
        Box.Document.BatchDisplayUpdates();
        foreach (var line in Parsed.Lines) StyleLine(line);
        Box.Document.ApplyDisplayUpdates();
    }

    /// <summary>A new look for the whole text, with the selection and the place in the text left where they were.</summary>
    private void StyleAllSilently() => Silently(() =>
    {
        var selection = SelectedRange;
        double offset = scroller?.VerticalOffset ?? 0;
        LoadStyled(Text);
        SetSelection(selection.Location, selection.Length);
        scroller?.ChangeView(null, offset, null, true);
    });

    private void AfterTextChange()
    {
        int caret = CaretPosition;
        if (Text.Length == 0 && editedRange != null)
        {
            ReplaceWhole("");
            caret = 0;
        }
        var fresh = FountainParser.Parse(Text, caret);
        var kindBefore = Parsed.Lines.Count > 0 ? Parsed.Lines[Parsed.LineIndex(caret)].Kind : ElementKind.Blank;
        bool moved = RestyleDifferences(Parsed, fresh, ParagraphAround(fresh, caret));
        Parsed = fresh;
        if (moved && HasOccurrenceMode) HighlightOccurrences();
        ScheduleMarks();
        caretLine = fresh.LineIndex(caret);
        if (fresh.Lines[caretLine].Kind != kindBefore) NudgeCaret();
        UpdateCaretState();
    }

    /// <summary>Restyles what an edit changed, and in focus mode what the caret has left or entered. True when it was the latter.</summary>
    private bool RestyleDifferences(Screenplay old, Screenplay fresh, TextRange paragraph)
    {
        var left = focused;
        focused = paragraph;
        var edited = editedRange;
        editedRange = null;
        if (fresh.Lines.Count == 0) return false;
        int shared = Math.Min(old.Lines.Count, fresh.Lines.Count);
        int prefix = 0;
        while (prefix < shared && old.Lines[prefix].SameContent(fresh.Lines[prefix])) prefix++;
        int suffix = 0;
        while (suffix < shared - prefix && old.Lines[old.Lines.Count - 1 - suffix].SameContent(fresh.Lines[fresh.Lines.Count - 1 - suffix])) suffix++;
        int first = prefix;
        int end = fresh.Lines.Count - suffix;
        if (edited is { } range)
        {
            first = Math.Min(first, fresh.LineIndex(range.Location));
            end = Math.Max(end, fresh.LineIndex(Math.Min(range.End, Text.Length)) + 1);
        }
        // Lines that are the same as before, but not as sharp, or sharper.
        var refocused = new List<int>();
        if (FocusMode)
        {
            int shift = fresh.Lines.Count - old.Lines.Count;
            for (int i = 0; i < fresh.Lines.Count; i++)
            {
                int before = i < prefix ? i : i >= fresh.Lines.Count - suffix ? i - shift : -1;
                if (before >= 0 && IsIn(old.Lines[before], left) != IsIn(fresh.Lines[i], paragraph)) refocused.Add(i);
            }
        }
        if (first >= end && refocused.Count == 0) return false;
        Silently(() =>
        {
            Box.Document.BatchDisplayUpdates();
            foreach (int i in refocused) StyleLine(fresh.Lines[i]);
            // The paragraph mark of the line before an edit can carry stale formatting after a join.
            if (first < end)
            {
                for (int i = Math.Max(0, first - 1); i < end; i++) StyleLine(fresh.Lines[i]);
            }
            Box.Document.ApplyDisplayUpdates();
        });
        return refocused.Count > 0;
    }

    private void UpdateCaretState()
    {
        if (Parsed.Lines.Count == 0) return;
        int index = Parsed.LineIndex(CaretPosition);
        var kind = Parsed.Lines[index].Kind;
        var shown = kind is ElementKind.Action or ElementKind.Blank && Parsed.LooksLikeCharacter(index) ? ElementKind.Character : kind;
        int? sceneId = Scenes.LastOrDefault(s => s.LineIndex <= index)?.Id;
        if (CurrentKind != shown || CurrentSceneId != sceneId)
        {
            CurrentKind = shown;
            CurrentSceneId = sceneId;
            CaretStateChanged?.Invoke();
        }
    }

    // MARK: Character name completion

    /// <summary>Offers the rest of a known name as selected text; typing over it replaces it, Enter or Tab keeps it.</summary>
    private void CompleteCharacterName()
    {
        if (!typedOneCharacter || Parsed.Lines.Count == 0) return;
        typedOneCharacter = false;
        var selection = SelectedRange;
        int index = Parsed.LineIndex(selection.Location);
        var line = Parsed.Lines[index];
        if (selection.Length != 0 || selection.Location != line.Range.End || !Parsed.LooksLikeCharacter(index)) return;
        string typed = line.Body;
        if (typed.Graphemes().Length < (line.MarkerLength > 0 ? 1 : 2)) return;

        var known = new SortedSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Parsed.Lines.Count; i++)
        {
            if (i != index && Parsed.Lines[i].Kind == ElementKind.Character) known.Add(Screenplay.CharacterName(Parsed.Lines[i].Body));
        }
        string? match = known.FirstOrDefault(n => n.StartsOrd(typed) && n != typed);
        if (match == null) return;
        string suffix = match[typed.Length..];
        WriteRange(selection.Location, selection.Location, suffix);
        Text = Text[..selection.Location] + suffix + Text[selection.Location..];
        MarkEdited(selection.Location, suffix.Length);
        History.Push(new UndoStep(selection.Location, "", suffix, DateTime.UtcNow), canMerge: false);
        var ghost = new TextRange(selection.Location, suffix.Length);
        applying++;
        SetSelection(ghost.Location, ghost.Length);
        applying--;
        ghostRange = ghost;
        AfterTextChange();
        TextEdited?.Invoke();
    }

    private bool AcceptGhost()
    {
        if (ghostRange is not { } ghost || SelectedRange != ghost) return false;
        ghostRange = null;
        SetSelection(ghost.End);
        return true;
    }

    // MARK: Outline

    private void ScheduleOutline()
    {
        outlineTimer.Stop();
        outlineTimer.Start();
    }

    public void UpdateOutline()
    {
        outlineTimer.Stop();
        var play = FountainParser.Parse(Text);
        var newScenes = play.Scenes;
        var newCharacters = play.Characters;
        int bodyPages = Paginator.Paginate(play, pageFormat).Count(p => !p.IsTitlePage);
        Scenes = newScenes;
        Characters = newCharacters;
        Notes = ScriptTools.Notes(Text);
        Stats = new ScriptStats(Math.Max(1, bodyPages), newScenes.Count, play.WordCount, play.CharacterCount);
        RefreshOccurrences(play);
        UpdateCaretState();
        OutlineChanged?.Invoke();
        CheckSpelling();
    }

    // MARK: Layout

    /// <summary>A flyout stays bound to the window it was first shown in, so another window needs a new one.</summary>
    internal void UpdateRoot() => Box.ContextFlyout = BuildContextMenu();

    /// <summary>Puts the theme's colors back on the text.</summary>
    public void Restyle()
    {
        if (Text.Length == 0) return;
        StyleAllSilently();
        HighlightOccurrences();
    }

    internal void AttachForTest() => AttachScroller();

    private void AttachScroller()
    {
        scroller = FindChild<ScrollViewer>(Box);
        if (scroller == null) return;
        void Scrolled(double offset)
        {
            paper.SetScroll(offset);
            ScrollMarks(offset);
        }
        scroller.ViewChanging += (_, e) => Scrolled(e.NextView.VerticalOffset);
        scroller.ViewChanged += (_, _) => Scrolled(scroller.VerticalOffset);
        // Zooming belongs to the commands: the text size is what changes, not a magnification of it.
        scroller.ZoomMode = ZoomMode.Disabled;
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (FindChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    private void UpdateInsets()
    {
        double width = ActualWidth;
        if (width <= 0) return;
        double left = Math.Round(Math.Max(24, (width - PaperWidth) / 2));
        double right = Math.Max(24, width - left - PaperWidth);
        // Sideways only. A padding above and below would be a fixed band that cuts the text off in mid-air
        // while scrolling; those margins are paragraph spacing, so they scroll away with the text.
        Box.Padding = new Thickness(left, 0, right, 0);
        paper.SetSheet(left, PaperWidth, ActualHeight);
        ScheduleMarks();
    }
}
