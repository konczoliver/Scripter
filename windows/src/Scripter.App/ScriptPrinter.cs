using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Printing;
using Scripter.Core;
using Windows.Graphics.Printing;
using WinRT.Interop;

namespace Scripter.App;

/// <summary>Prints the same pages as the PDF, through the system's print dialog. The pages are built as text on the
/// PDF's character grid when they are asked for, which stays sharp and takes little memory however long the script is.</summary>
public sealed class ScriptPrinter
{
    /// <summary>XAML measures 96 to the inch, the page format in points.</summary>
    private const double DipsPerPoint = 96.0 / 72.0;

    private readonly nint window;
    private readonly PrintManager manager;
    private PrintDocument? document;
    private IPrintDocumentSource? source;
    private List<(Scripter.Core.Page Page, string Number, string Name)> pages = [];
    private PageFormat format = PageFormat.A4;
    private string title = "";

    public ScriptPrinter(nint windowHandle)
    {
        window = windowHandle;
        manager = PrintManagerInterop.GetForWindow(window);
        manager.PrintTaskRequested += OnPrintTaskRequested;
    }

    internal async Task PrintAsync(Screenplay play, PageFormat pageFormat, string documentTitle, PrintOptions options, IReadOnlySet<int>? revised)
    {
        title = documentTitle;
        format = pageFormat;
        pages = options.Headers(Paginator.Paginate(play, pageFormat, revised), pageFormat).ToList();

        var printing = new PrintDocument();
        document = printing;
        source = printing.DocumentSource;
        printing.Paginate += (_, _) => printing.SetPreviewPageCount(pages.Count, PreviewPageCountType.Final);
        printing.GetPreviewPage += (_, e) => printing.SetPreviewPage(e.PageNumber, BuildPage(e.PageNumber - 1));
        printing.AddPages += (_, _) =>
        {
            for (int i = 0; i < pages.Count; i++) printing.AddPage(BuildPage(i));
            printing.AddPagesComplete();
        };
        await PrintManagerInterop.ShowPrintUIForWindowAsync(window);
    }

    private Canvas BuildPage(int index)
    {
        var (page, number, name) = pages[index];
        var canvas = new Canvas
        {
            Width = format.Width * DipsPerPoint,
            Height = format.Height * DipsPerPoint,
            Background = new SolidColorBrush(Colors.White),
        };
        AddText(canvas, new StyledText(number), format.Width - format.MarginRight - number.Length * format.CharWidth, 36);
        AddText(canvas, new StyledText(name), format.MarginLeft, 36);
        for (int row = 0; row < page.Slots.Count; row++)
        {
            if (page.Slots[row] is not { } slot) continue;
            double top = format.MarginTop + row * format.LineHeight;
            AddText(canvas, slot.Text, format.MarginLeft + slot.Column * format.CharWidth, top);
            if (slot.Beside is { } beside) AddText(canvas, beside.Text, format.MarginLeft + beside.Column * format.CharWidth, top);
            if (slot.IsRevised || slot.Beside?.IsRevised == true)
                AddText(canvas, new StyledText("*"), format.Width - format.MarginRight + 2 * format.CharWidth, top);
            if (slot.SceneNumber is { } scene)
                AddText(canvas, new StyledText(scene), format.MarginLeft - 36 - scene.Length * format.CharWidth, top);
        }
        return canvas;
    }

    /// <summary>One block per run, each placed on the 7.2 pt grid, so a fallback glyph cannot shift the text after it.</summary>
    private void AddText(Canvas canvas, StyledText text, double x, double top)
    {
        int start = 0;
        while (start < text.Count)
        {
            var style = text.Styles[start];
            int end = start + 1;
            while (end < text.Count && text.Styles[end] == style) end++;
            string run = string.Concat(text.Characters.Skip(start).Take(end - start));
            var block = new TextBlock
            {
                Text = run,
                FontFamily = new FontFamily("Courier New"),
                FontSize = 12 * DipsPerPoint,
                LineHeight = format.LineHeight * DipsPerPoint,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Foreground = new SolidColorBrush(Colors.Black),
                TextWrapping = TextWrapping.NoWrap,
                IsTextScaleFactorEnabled = false,
                FontWeight = style.HasFlag(InlineStyle.Bold) ? FontWeights.Bold : FontWeights.Normal,
                FontStyle = style.HasFlag(InlineStyle.Italic) ? Windows.UI.Text.FontStyle.Italic : Windows.UI.Text.FontStyle.Normal,
                TextDecorations = style.HasFlag(InlineStyle.Underline) ? Windows.UI.Text.TextDecorations.Underline : Windows.UI.Text.TextDecorations.None,
            };
            Canvas.SetLeft(block, (x + start * format.CharWidth) * DipsPerPoint);
            Canvas.SetTop(block, top * DipsPerPoint);
            canvas.Children.Add(block);
            start = end;
        }
    }

    private void OnPrintTaskRequested(PrintManager sender, PrintTaskRequestedEventArgs args)
    {
        var task = args.Request.CreatePrintTask(title, request => request.SetSource(source));
        task.Options.MediaSize = format == PageFormat.Letter ? PrintMediaSize.NorthAmericaLetter : PrintMediaSize.IsoA4;
    }
}
