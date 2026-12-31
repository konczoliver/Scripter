using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Scripter.App;

/// <summary>Turns the PDF into images, with the system's own PDF renderer.</summary>
public static class PdfImages
{
    public static async Task<PdfDocument> OpenAsync(byte[] data)
    {
        var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(data.AsBuffer());
        stream.Seek(0);
        return await PdfDocument.LoadFromStreamAsync(stream);
    }

    public static async Task<BitmapImage> RenderAsync(PdfPage page, double pixelWidth)
    {
        using var output = new InMemoryRandomAccessStream();
        var options = new PdfPageRenderOptions { DestinationWidth = (uint)pixelWidth, BackgroundColor = Colors.White };
        await page.RenderToStreamAsync(output, options);
        output.Seek(0);
        var image = new BitmapImage();
        await image.SetSourceAsync(output);
        return image;
    }
}

/// <summary>The print-ready preview: pages in a column, in a scroller that zooms. Fits the width until the user zooms,
/// as PDFView does in the macOS app, and keeps the zoom and page when the content changes. Only the pages near the
/// view are kept as images.</summary>
public sealed partial class PdfPreviewView : Grid
{
    private readonly ScrollViewer scroller = new()
    {
        ZoomMode = ZoomMode.Enabled,
        MinZoomFactor = 0.25f,
        MaxZoomFactor = 6,
        HorizontalScrollMode = ScrollMode.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly StackPanel column = new() { Spacing = 16, Padding = new Thickness(0, 16, 0, 16), HorizontalAlignment = HorizontalAlignment.Center };
    private PdfDocument? document;
    private byte[]? shown;
    private readonly List<Image> images = [];
    /// <summary>The pages that are there as images, with the width they were drawn at.</summary>
    private readonly Dictionary<int, double> rendered = [];
    private readonly HashSet<int> rendering = [];
    private double pageWidth = 595, pageHeight = 842;
    private bool fitsWidth = true;
    private int generation;

    private const double Spacing = 16;
    private const double SideMargin = 20;

    public PdfPreviewView()
    {
        scroller.IsTabStop = true;
        scroller.UseSystemFocusVisuals = false;
        scroller.AddHandler(PointerPressedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => FocusView()), true);
        scroller.Content = column;
        Children.Add(scroller);
        _ = new MiddleClickScroller(scroller, this, () => scroller);
        scroller.ViewChanged += (_, e) =>
        {
            if (!e.IsIntermediate) _ = RenderVisibleAsync();
        };
        SizeChanged += (_, _) =>
        {
            if (fitsWidth) ApplyFit();
            _ = RenderVisibleAsync();
        };
        DoubleTapped += (_, _) =>
        {
            // A fitted page zooms in, anything else returns to the fit.
            if (fitsWidth) SetZoom(scroller.ZoomFactor * 2);
            else ZoomToFit();
        };
        scroller.AddHandler(PointerWheelChangedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) =>
        {
            // The scroller zooms by itself on Ctrl+wheel; a zoom it made is no longer a fit.
            if (Math.Abs(scroller.ZoomFactor - FitFactor) > 0.001) fitsWidth = false;
        }), true);
    }

    private float FitFactor
    {
        get
        {
            if (ActualWidth <= 0) return 1;
            return (float)Math.Clamp((ActualWidth - SideMargin * 2) / pageWidth, scroller.MinZoomFactor, scroller.MaxZoomFactor);
        }
    }

    public async Task ShowAsync(byte[] data)
    {
        if (shown != null && data.SequenceEqual(shown)) return;
        shown = data;
        int run = ++generation;
        double offset = scroller.VerticalOffset;
        var opened = await PdfImages.OpenAsync(data);
        if (run != generation) return;
        document = opened;

        images.Clear();
        rendered.Clear();
        rendering.Clear();
        column.Children.Clear();
        for (uint i = 0; i < opened.PageCount; i++)
        {
            using var page = opened.GetPage(i);
            pageWidth = page.Size.Width;
            pageHeight = page.Size.Height;
            var image = new Image { Stretch = Stretch.Fill, Width = pageWidth, Height = pageHeight };
            var sheet = new Border
            {
                Background = new SolidColorBrush(Colors.White),
                BorderBrush = (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Child = image,
            };
            images.Add(image);
            column.Children.Add(sheet);
        }
        column.UpdateLayout();
        if (fitsWidth) ApplyFit();
        else scroller.ChangeView(null, offset, null, true);
        await RenderVisibleAsync();
    }

    private async Task RenderVisibleAsync()
    {
        if (document == null || images.Count == 0) return;
        int run = generation;
        float zoom = scroller.ZoomFactor;
        double rowHeight = (pageHeight + Spacing + 2) * zoom;
        int first = Math.Max(0, (int)(scroller.VerticalOffset / rowHeight) - 1);
        int last = Math.Min(images.Count - 1, (int)((scroller.VerticalOffset + ActualHeight) / rowHeight) + 1);

        foreach (int index in rendered.Keys.Where(i => i < first - 3 || i > last + 3).ToList())
        {
            images[index].Source = null;
            rendered.Remove(index);
        }
        double scale = XamlRoot?.RasterizationScale ?? 1;
        // A little sharper than the screen, so that zooming in does not blur at once.
        double pixels = pageWidth * Math.Clamp(zoom * 1.5, 1.5, 6) * scale;
        for (int index = first; index <= last; index++)
        {
            // Drawn again when zooming in has made it blurred.
            if ((rendered.TryGetValue(index, out double width) && width >= pixels * 0.8) || !rendering.Add(index)) continue;
            using var page = document.GetPage((uint)index);
            var bitmap = await PdfImages.RenderAsync(page, pixels);
            rendering.Remove(index);
            if (run != generation) return;
            images[index].Source = bitmap;
            rendered[index] = pixels;
        }
        // Zoomed again in the meantime.
        if (scroller.ZoomFactor > zoom * 1.25) await RenderVisibleAsync();
    }

    private void ApplyFit() => scroller.ChangeView(null, null, FitFactor, true);

    private void SetZoom(float factor)
    {
        fitsWidth = false;
        factor = Math.Clamp(factor, scroller.MinZoomFactor, scroller.MaxZoomFactor);
        // What is in the middle of the view stays there.
        double grown = factor / scroller.ZoomFactor;
        double Offset(double offset, double view, double extent) => Math.Max(0, (offset + Math.Min(view, extent) / 2) * grown - view / 2);
        scroller.ChangeView(Offset(scroller.HorizontalOffset, scroller.ViewportWidth, scroller.ExtentWidth),
            Offset(scroller.VerticalOffset, scroller.ViewportHeight, scroller.ExtentHeight), factor, true);
    }

    /// <summary>The keyboard goes here while the preview is up, not to the text covered by it.</summary>
    public void FocusView() => scroller.Focus(FocusState.Programmatic);

    public double VerticalOffset => scroller.VerticalOffset;
    public double ScrollableHeight => scroller.ScrollableHeight;

    /// <summary>Page Up and Down move by the height of the view, Home and End go to the first and last page.</summary>
    public bool Navigate(Windows.System.VirtualKey key)
    {
        const double arrowStep = 48;
        double view = scroller.ViewportHeight;
        double? target = key switch
        {
            Windows.System.VirtualKey.PageDown => scroller.VerticalOffset + view * 0.9,
            Windows.System.VirtualKey.PageUp => scroller.VerticalOffset - view * 0.9,
            Windows.System.VirtualKey.Down => scroller.VerticalOffset + arrowStep,
            Windows.System.VirtualKey.Up => scroller.VerticalOffset - arrowStep,
            Windows.System.VirtualKey.Home => 0,
            Windows.System.VirtualKey.End => scroller.ScrollableHeight,
            _ => null,
        };
        if (target is not double y) return false;
        scroller.ChangeView(null, Math.Clamp(y, 0, scroller.ScrollableHeight), null, true);
        return true;
    }

    public void Zoom(bool zoomIn) => SetZoom(scroller.ZoomFactor * (zoomIn ? 1.25f : 0.8f));

    public void ZoomToFit()
    {
        fitsWidth = true;
        ApplyFit();
    }

    /// <summary>`yOnPage` is in points from the top of the page.</summary>
    public void GoTo(int pageIndex, double yOnPage)
    {
        double y = (16 + pageIndex * (pageHeight + Spacing + 2) + yOnPage) * scroller.ZoomFactor;
        scroller.ChangeView(null, Math.Max(0, y - 24), null, true);
    }

    public void Clear()
    {
        generation++;
        shown = null;
        document = null;
        images.Clear();
        rendered.Clear();
        rendering.Clear();
        column.Children.Clear();
    }
}
