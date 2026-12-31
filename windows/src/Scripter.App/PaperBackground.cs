using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Scripter.Core;
using Windows.Foundation;
using Windows.UI;

namespace Scripter.App;

/// <summary>Paints the desk and the sheet behind the text. The sheet never moves sideways; its pattern is built for
/// the visible height and only shifted while scrolling, by less than one repeat of the pattern.</summary>
public sealed partial class PaperBackground : Canvas
{
    private readonly Rectangle sheet = new();
    private readonly Rectangle leftEdge = new() { Width = 1 };
    private readonly Rectangle rightEdge = new() { Width = 1 };
    private readonly Canvas patternHost = new();
    private readonly Canvas pattern = new();
    private readonly TranslateTransform shift = new();
    private readonly RectangleGeometry patternClip = new();

    private EditorTheme theme = EditorTheme.Classic;
    private bool dark;
    private double paperWidth = 504, lineHeight = 18, topMargin = 48;
    private double left, height;
    private double scroll;
    /// <summary>How far the pattern moves before it looks the same again.</summary>
    private double period = 18;
    private double phase;

    public PaperBackground()
    {
        IsHitTestVisible = false;
        Children.Add(sheet);
        Children.Add(patternHost);
        Children.Add(leftEdge);
        Children.Add(rightEdge);
        patternHost.Children.Add(pattern);
        patternHost.Clip = patternClip;
        pattern.RenderTransform = shift;
    }

    public void Update(EditorTheme newTheme, bool isDark, double newPaperWidth, double newLineHeight, double newTopMargin)
    {
        theme = newTheme;
        dark = isDark;
        paperWidth = newPaperWidth;
        lineHeight = newLineHeight;
        topMargin = newTopMargin;
        Rebuild();
    }

    public void SetSheet(double textLeft, double newPaperWidth, double newHeight)
    {
        left = textLeft;
        paperWidth = newPaperWidth;
        height = newHeight;
        Rebuild();
    }

    public void SetScroll(double offset)
    {
        scroll = offset;
        ApplyShift();
    }

    private void ApplyShift()
    {
        if (period <= 0) return;
        double moved = (phase - scroll) % period;
        shift.Y = moved > 0 ? moved - period : moved;
    }

    private static Color C(uint hex, double alpha = 1) =>
        Color.FromArgb((byte)(alpha * 255), (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    private (EditorTheme?, bool, double, double, double, double, double) built;

    private void Rebuild()
    {
        double sideMargin = Math.Min(left, lineHeight * 2.4);
        var wanted = (theme, dark, paperWidth, lineHeight, topMargin, sideMargin, height);
        if (wanted == built)
        {
            double movedLeft = left - sideMargin;
            SetLeft(sheet, movedLeft);
            SetLeft(leftEdge, movedLeft - 1);
            SetLeft(rightEdge, movedLeft + paperWidth + sideMargin * 2);
            SetLeft(patternHost, movedLeft);
            return;
        }
        built = wanted;
        var palette = theme.Palette(dark);
        pattern.Children.Clear();
        // Without a desk around it there is no sheet to draw: the text simply sits on the background.
        bool hasSheet = theme.HasSheet && height > 0;
        sheet.Visibility = leftEdge.Visibility = rightEdge.Visibility = patternHost.Visibility = hasSheet ? Visibility.Visible : Visibility.Collapsed;
        if (!hasSheet) return;

        double margin = Math.Min(left, lineHeight * 2.4);
        double sheetLeft = left - margin;
        double sheetWidth = paperWidth + margin * 2;

        sheet.Width = sheetWidth;
        sheet.Height = height;
        sheet.Fill = new SolidColorBrush(C(palette.Paper));
        SetLeft(sheet, sheetLeft);
        var edge = new SolidColorBrush(Color.FromArgb((byte)(dark ? 128 : 20), 0, 0, 0));
        leftEdge.Fill = rightEdge.Fill = edge;
        leftEdge.Height = rightEdge.Height = height;
        SetLeft(leftEdge, sheetLeft - 1);
        SetLeft(rightEdge, sheetLeft + sheetWidth);

        SetLeft(patternHost, sheetLeft);
        patternClip.Rect = new Rect(0, 0, sheetWidth, height);

        period = lineHeight;
        phase = topMargin;
        int rows = (int)(height / lineHeight) + 3;
        Rectangle Bar(double x, double y, double w, double h, Color color)
        {
            var bar = new Rectangle { Width = w, Height = h, Fill = new SolidColorBrush(color) };
            SetLeft(bar, x);
            SetTop(bar, y);
            pattern.Children.Add(bar);
            return bar;
        }

        switch (theme.Pattern)
        {
            case PaperPattern.Plain:
                break;
            case PaperPattern.Grain:
                period = 128;
                phase = 0;
                pattern.Children.Add(GrainImage(sheetWidth, height + 256));
                break;
            case PaperPattern.Ruled:
            case PaperPattern.Legal:
            {
                var color = C(palette.Marker, theme.Pattern == PaperPattern.Legal ? 0.8 : 0.5);
                for (int row = 0; row < rows; row++) Bar(0, row * lineHeight - 1, sheetWidth, 1, color);
                break;
            }
            case PaperPattern.Grid:
            {
                var color = C(palette.Marker, 0.55);
                for (int row = 0; row < rows; row++) Bar(0, row * lineHeight - 1, sheetWidth, 0.5, color);
                for (double x = 0; x < sheetWidth; x += lineHeight) Bar(x, -lineHeight, 0.5, height + lineHeight * 3, color);
                break;
            }
            case PaperPattern.Dots:
            {
                var brush = new SolidColorBrush(C(palette.Marker));
                var group = new GeometryGroup();
                for (int row = 0; row < rows; row++)
                {
                    for (double x = lineHeight / 2; x < sheetWidth; x += lineHeight)
                        group.Children.Add(new EllipseGeometry { Center = new Point(x, row * lineHeight - 2), RadiusX = 0.75, RadiusY = 0.75 });
                }
                pattern.Children.Add(new Microsoft.UI.Xaml.Shapes.Path { Data = group, Fill = brush });
                break;
            }
        }
        if (theme.Pattern == PaperPattern.Legal)
        {
            // The red margin line of a legal pad does not repeat, but moving with the rows does not show.
            Bar(margin * 0.6, -lineHeight, 1, height + lineHeight * 3, Color.FromArgb((byte)(dark ? 115 : 102), 255, 59, 48));
        }
        ApplyShift();
    }

    private Image GrainImage(double width, double imageHeight)
    {
        int w = Math.Max(1, (int)width), h = Math.Max(1, (int)imageHeight);
        var bitmap = new WriteableBitmap(w, h);
        var pixels = new byte[w * h * 4];
        // A repeating tile, so that the shift by its height is invisible.
        const int size = 128;
        var tile = new byte[size * size];
        ulong state = 0x5C21_9A7E;
        for (int i = 0; i < tile.Length; i++)
        {
            state = unchecked(state * 6364136223846793005 + 1442695040888963407);
            tile[i] = (byte)((state >> 56 & 0xFF) * 0.05);
        }
        byte ink = (byte)(dark ? 255 : 0);
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                byte alpha = tile[y % size * size + x % size];
                // Premultiplied BGRA.
                byte value = (byte)(ink * alpha / 255);
                int p = (y * w + x) * 4;
                pixels[p] = value;
                pixels[p + 1] = value;
                pixels[p + 2] = value;
                pixels[p + 3] = alpha;
            }
        }
        using (var stream = bitmap.PixelBuffer.AsStream()) stream.Write(pixels);
        bitmap.Invalidate();
        return new Image { Source = bitmap, Width = w, Height = h, Stretch = Stretch.None };
    }
}
