using Scripter.Core;

namespace Scripter.App;

/// <summary>Focus mode: everything but the paragraph being written is dimmed, and the line being typed stays in the middle.
/// The dimming is only a color, put on with the rest of the styling, so it is no edit.</summary>
public sealed partial class ScriptEditorView
{
    private const double DimmedInk = 0.28;

    public bool FocusMode { get; private set; }
    /// <summary>The paragraph that was sharp when the text was last styled, in the offsets of that text.</summary>
    private TextRange focused;

    public void SetFocusMode(bool on)
    {
        if (on == FocusMode || IsReadOnlyView) return;
        FocusMode = on;
        StyleAllSilently();
        HighlightOccurrences();
        ScheduleMarks();
        if (on) CenterCaret();
    }

    /// <summary>The lines between the blank lines around the caret.</summary>
    private TextRange ParagraphAround(Screenplay play, int caret)
    {
        if (!FocusMode || play.Lines.Count == 0) return default;
        int first = play.LineIndex(caret), last = first;
        if (play.Lines[first].Range.Length != 0)
        {
            while (first > 0 && play.Lines[first - 1].Range.Length != 0) first--;
            while (last + 1 < play.Lines.Count && play.Lines[last + 1].Range.Length != 0) last++;
        }
        return new TextRange(play.Lines[first].Range.Location, play.Lines[last].Range.End - play.Lines[first].Range.Location);
    }

    private static bool IsIn(Line line, TextRange paragraph) => line.Range.Location >= paragraph.Location && line.Range.Location <= paragraph.End;

    private bool IsDimmed(Line line) => FocusMode && !IsIn(line, focused);

    private static uint Dimmed(ThemePalette palette)
    {
        uint Mix(int shift)
        {
            double ink = palette.Text >> shift & 0xFF, paper = palette.Paper >> shift & 0xFF;
            return (uint)Math.Round(paper + (ink - paper) * DimmedInk) << shift;
        }
        return Mix(16) | Mix(8) | Mix(0);
    }

    /// <summary>The room under the text: half a screen in focus mode, so that the last line can stand in the middle too.</summary>
    private double RoomBelow => FocusMode ? Math.Max(BottomMargin, ActualHeight / 2) : BottomMargin;

    /// <summary>Scrolls the caret's line to the middle of the view, once the text has been laid out.</summary>
    private void CenterCaret()
    {
        if (!FocusMode) return;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (scroller == null || !FocusMode) return;
            double target = DocumentTop(CaretPosition) + LineHeight / 2 - scroller.ViewportHeight / 2;
            target = Math.Clamp(target, 0, scroller.ScrollableHeight);
            if (Math.Abs(target - scroller.VerticalOffset) > 1) scroller.ChangeView(null, target, null, true);
        });
    }

    /// <summary>After an edit: to the middle in focus mode, otherwise only as far as it takes.</summary>
    private void FollowCaret()
    {
        if (FocusMode) CenterCaret();
        else ScrollCaretIntoView();
    }
}
