using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Scripter.Core;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace Scripter.App;

/// <summary>Spelling mistakes, underlined while typing and never corrected. The waves lie in a layer over the text and scroll
/// with it, so they are no part of the document, its undo or its colors.</summary>
public sealed partial class ScriptEditorView
{
    private readonly Canvas spellingLayer = new() { IsHitTestVisible = false };
    private readonly Path spellingMarks = new() { StrokeThickness = 1.2, Stroke = new SolidColorBrush(Color.FromArgb(255, 0xE5, 0x48, 0x4D)) };
    private readonly TranslateTransform spellingScroll = new();
    private HashSet<string> ignoredWords = [];
    private string? spellingLanguage;
    private int wordsAtLanguageChoice = -1;
    private bool spellingBusy, spellingAgain, marksScheduled;
    /// <summary>The part of the document the marks are drawn for.</summary>
    private double marksTop, marksBottom;

    private void SetUpSpelling()
    {
        spellingMarks.RenderTransform = spellingScroll;
        spellingLayer.Children.Add(spellingMarks);
        Children.Add(spellingLayer);
        spellingLayer.SizeChanged += (_, e) =>
        {
            spellingLayer.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
            ScheduleMarks();
        };
    }

    private void ScrollMarks(double offset)
    {
        spellingScroll.Y = -offset;
        if (IsReadOnlyView || scroller == null) return;
        if (offset < marksTop || offset + scroller.ViewportHeight > marksBottom) ScheduleMarks();
    }

    /// <summary>After the outline, whose characters' names are left alone.</summary>
    private async void CheckSpelling()
    {
        if (IsReadOnlyView) return;
        if (spellingBusy)
        {
            spellingAgain = true;
            return;
        }
        spellingBusy = true;
        try
        {
            do
            {
                spellingAgain = false;
                ignoredWords = Spelling.Ignored(Characters);
                var words = Parsed.Lines.SelectMany(l => Spelling.Words(l).Select(w => l.Text.Substring(w.Location, w.Length)))
                    .Distinct().Where(w => !ignoredWords.Contains(w)).ToList();
                // The language is looked at again when the text has changed a lot.
                if (wordsAtLanguageChoice < 0 || Math.Abs(words.Count - wordsAtLanguageChoice) > 10 + wordsAtLanguageChoice / 3)
                {
                    wordsAtLanguageChoice = words.Count;
                    spellingLanguage = words.Count == 0 ? null : await SpellChecker.LanguageOfAsync(words);
                }
                if (spellingLanguage is { } language && words.Any(w => SpellChecker.IsWrong(language, w) == null))
                    await SpellChecker.CheckAsync(language, words);
            }
            while (spellingAgain);
        }
        finally
        {
            spellingBusy = false;
        }
        ScheduleMarks();
    }

    private bool IsMistake(string word) =>
        spellingLanguage is { } language && SpellChecker.IsWrong(language, word) == true && !ignoredWords.Contains(word);

    /// <summary>Once the text has been laid out; several changes in a row draw once.</summary>
    private void ScheduleMarks()
    {
        if (IsReadOnlyView || marksScheduled) return;
        marksScheduled = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            marksScheduled = false;
            App.Safely(DrawMarks);
        });
    }

    private void DrawMarks()
    {
        var geometry = new PathGeometry();
        spellingMarks.Data = geometry;
        marksTop = marksBottom = 0;
        if (scroller == null || spellingLanguage == null || Parsed.Lines.Count == 0 || Text.Length == 0) return;
        // A screen more above and below, to have something to scroll into.
        double view = Math.Max(scroller.ViewportHeight, 200);
        marksTop = Math.Max(0, scroller.VerticalOffset - view);
        marksBottom = scroller.VerticalOffset + 2 * view;

        int low = 0, high = Parsed.Lines.Count - 1;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (DocumentTop(Parsed.Lines[middle].Range.End) < marksTop) low = middle + 1; else high = middle;
        }
        int caret = SelectedRange is { Length: 0 } at ? at.Location : -1;
        for (int i = low; i < Parsed.Lines.Count; i++)
        {
            var line = Parsed.Lines[i];
            if (line.Range.End > Text.Length) break;
            if (line.Range.Length == 0 || IsDimmed(line)) continue;
            if (DocumentTop(line.Range.Location) > marksBottom) break;
            foreach (var word in Spelling.Words(line))
            {
                int start = line.Range.Location + word.Location, end = start + word.Length;
                // Not the word being typed.
                if ((caret > start && caret <= end) || !IsMistake(line.Text.Substring(word.Location, word.Length))) continue;
                Box.Document.GetRange(start, end).GetRect(PointOptions.ClientCoordinates, out var rect, out _);
                // The first line's rectangle starts at the top of the paper, with the margin over the text in it.
                double top = rect.Top < LineHeight ? rect.Top + TopMargin : rect.Top;
                if (rect.Width > 0) geometry.Figures.Add(Wave(Box.Padding.Left + rect.Left, Box.Padding.Left + rect.Right, top + LineHeight - 2));
            }
        }
    }

    private static PathFigure Wave(double left, double right, double y)
    {
        const double step = 2;
        var figure = new PathFigure { StartPoint = new Windows.Foundation.Point(left, y), IsFilled = false };
        var points = new PolyLineSegment();
        bool up = true;
        for (double x = left + step; x <= right; x += step, up = !up) points.Points.Add(new Windows.Foundation.Point(x, up ? y - step : y));
        figure.Segments.Add(points);
        return figure;
    }

    /// <summary>A right click outside the selection takes the caret along, as in other editors, but not in the text box by itself.</summary>
    private void OnRightPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(Box);
        if (!point.Properties.IsRightButtonPressed) return;
        // The document counts from its own corner, wherever it is scrolled to.
        var at = new Windows.Foundation.Point(point.Position.X - Box.Padding.Left, point.Position.Y + VerticalOffset);
        int location = Math.Min(Box.Document.GetRangeFromPoint(at, PointOptions.ClientCoordinates).StartPosition, Text.Length);
        var selection = SelectedRange;
        if (selection.Length == 0 || location < selection.Location || location > selection.End) SetSelection(location);
    }

    /// <summary>The corrections for the mistake at the caret, which a right click has just put there, at the top of the context menu.</summary>
    private void AddSuggestions(MenuFlyout menu)
    {
        if (Parsed.Lines.Count == 0 || spellingLanguage is not { } language) return;
        var selection = SelectedRange;
        var line = Parsed.Lines[Parsed.LineIndex(selection.Location)];
        foreach (var word in Spelling.Words(line))
        {
            var range = new TextRange(line.Range.Location + word.Location, word.Length);
            if (selection.Location < range.Location || selection.End > range.End) continue;
            string text = line.Text.Substring(word.Location, word.Length);
            if (!IsMistake(text)) return;
            var suggestions = SpellChecker.Suggestions(language, text);
            foreach (string suggestion in suggestions)
            {
                var item = new MenuFlyoutItem { Text = suggestion, FontWeight = FontWeights.SemiBold };
                item.Click += (_, _) => Apply(new TextEdit(range, suggestion, range.Location + suggestion.Length));
                menu.Items.Add(item);
            }
            if (suggestions.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());
            return;
        }
    }
}
