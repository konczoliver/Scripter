using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Scripter.Core;
using Windows.UI;
using WinRT.Interop;
using static Scripter.Core.Strings;

namespace Scripter.App;

/// <summary>The help: the app's icon, what it is for, and how it is used, section by section. One window for the app, brought
/// forward when asked for again. Like the welcome window, it is black on white (or the other way round) whatever the theme is.</summary>
public sealed partial class HelpWindow : Window
{
    private static HelpWindow? open;

    private readonly ScrollViewer scroller = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    public static void Open()
    {
        if (open == null)
        {
            open = new HelpWindow();
            open.Closed += (_, _) => open = null;
        }
        else if (open.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        open.Activate();
    }

    internal static void CloseOpen() => open?.Close();

    private HelpWindow()
    {
        Title = L(HelpContent.Title);
        string icon = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Scripter.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);
        double scale = GetDpiForWindow(WindowNative.GetWindowHandle(this)) / 96.0;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        int width = Math.Min((int)(880 * scale), area.Width), height = Math.Min((int)(900 * scale), area.Height - (int)(48 * scale));
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            // Of the whole window in the screen's own pixels, while the size that matters is that of what is inside.
            void SetMinimum(double scale)
            {
                presenter.PreferredMinimumWidth = (int)Math.Ceiling(720 * scale) + AppWindow.Size.Width - AppWindow.ClientSize.Width;
                presenter.PreferredMinimumHeight = (int)Math.Ceiling(480 * scale) + AppWindow.Size.Height - AppWindow.ClientSize.Height;
            }
            SetMinimum(scale);
            // Another screen may be scaled in another way.
            scroller.Loaded += (_, _) => scroller.XamlRoot.Changed += (root, _) => SetMinimum(root.RasterizationScale);
        }

        scroller.IsTabStop = true;
        scroller.UseSystemFocusVisuals = false;
        var root = new Grid();
        root.Children.Add(scroller);
        Content = root;
        _ = new MiddleClickScroller(scroller, root, () => scroller);
        Build();
        scroller.ActualThemeChanged += (_, _) => Build();
        scroller.Loaded += (_, _) => scroller.Focus(FocusState.Programmatic);
        scroller.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Windows.System.VirtualKey.Escape) return;
            e.Handled = true;
            Close();
        };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private sealed record Inks(Brush Text, Brush Secondary, Brush Divider, Brush KeyFill, Brush KeyEdge);

    private void Build()
    {
        bool dark = Content is FrameworkElement { ActualTheme: ElementTheme.Dark };
        var palette = EditorTheme.Classic.Chrome(dark);
        byte ink = (byte)(dark ? 255 : 0);
        static SolidColorBrush Solid(uint color) => new(ThemeChrome.ToColor(color));
        var inks = new Inks(Solid(palette.Text), Solid(palette.Secondary), Solid(palette.Divider),
            new SolidColorBrush(Color.FromArgb((byte)(dark ? 31 : 15), ink, ink, ink)), new SolidColorBrush(Color.FromArgb((byte)(dark ? 46 : 31), ink, ink, ink)));
        scroller.Background = Solid(dark ? palette.Surface : 0xFFFFFF);
        AppWindow.TitleBar.PreferredTheme = dark ? TitleBarTheme.Dark : TitleBarTheme.Light;

        var page = new StackPanel { Padding = new Thickness(56, 44, 56, 44), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Stretch };
        page.Children.Add(Header(inks));
        foreach (var (title, items) in HelpContent.Sections)
        {
            page.Children.Add(Divider(inks));
            page.Children.Add(new TextBlock
            {
                Text = L(title), FontSize = 20, FontWeight = FontWeights.SemiBold, Foreground = inks.Text, Margin = new Thickness(0, 28, 0, 14),
                TextWrapping = TextWrapping.Wrap,
            });
            var list = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 0, 28) };
            foreach (string item in items) list.Children.Add(Item(L(item), inks));
            page.Children.Add(list);
        }
        page.Children.Add(Divider(inks));
        page.Children.Add(Footer(inks));
        scroller.Content = page;
    }

    private static Border Divider(Inks inks) => new() { Height = 1, Background = inks.Divider };

    private static Grid Header(Inks inks)
    {
        var header = new Grid { ColumnSpacing = 32, Margin = new Thickness(0, 0, 0, 36) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.Children.Add(new Image { Source = new BitmapImage(new Uri("ms-appx:///Assets/Scripter.png")), Width = 130, Height = 130, VerticalAlignment = VerticalAlignment.Top });
        var words = new StackPanel { Spacing = 16, Margin = new Thickness(0, 4, 0, 0) };
        words.Children.Add(new TextBlock { Text = L(HelpContent.Title), FontSize = 34, FontWeight = FontWeights.Bold, Foreground = inks.Text, TextWrapping = TextWrapping.Wrap });
        words.Children.Add(new TextBlock
        {
            Text = L(HelpContent.Introduction), FontSize = 15, LineHeight = 24, Foreground = inks.Secondary, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        });
        Grid.SetColumn(words, 1);
        header.Children.Add(words);
        return header;
    }

    private static Grid Item(string text, Inks inks)
    {
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock { Text = "•", FontSize = 15, LineHeight = 26, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = inks.Secondary });

        var paragraph = new Paragraph();
        foreach (var piece in HelpContent.Pieces(text))
        {
            paragraph.Inlines.Add(piece.Kind switch
            {
                HelpContent.PieceKind.Key => KeyCap(piece.Text, inks),
                HelpContent.PieceKind.Strong => new Run { Text = piece.Text, FontWeight = FontWeights.SemiBold },
                HelpContent.PieceKind.MenuItem => new Run { Text = piece.Text, Foreground = inks.Secondary },
                _ => new Run { Text = piece.Text },
            });
        }
        var block = new RichTextBlock
        {
            FontSize = 15, LineHeight = 26, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Foreground = inks.Text,
            TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true,
        };
        block.Blocks.Add(paragraph);
        Grid.SetColumn(block, 1);
        row.Children.Add(block);
        return row;
    }

    /// <summary>A key or a piece of Fountain: rounded, a little shaded, in a monospaced face, at the size of the text.</summary>
    private static InlineUIContainer KeyCap(string label, Inks inks) => new()
    {
        Child = new Border
        {
            Background = inks.KeyFill,
            BorderBrush = inks.KeyEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 1, 6, 2),
            // It stands on the line the text is written on; its label should.
            RenderTransform = new TranslateTransform { Y = 5 },
            Child = new TextBlock { Text = label, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12.5, FontWeight = FontWeights.SemiBold, Foreground = inks.Text },
        },
    };

    /// <summary>The credits, in the app's own colors: gray, with the link in the text's color.</summary>
    private static StackPanel Footer(Inks inks)
    {
        var footer = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 28, 0, 0) };
        footer.Children.Add(new TextBlock { Text = L(HelpContent.Developers) + ": " + L("Koncz Olivér") + " & Claude", Foreground = inks.Secondary });
        footer.Children.Add(new TextBlock { Text = "·", Foreground = inks.Secondary });
        var link = new Hyperlink { NavigateUri = new Uri("https://konczoliver.com"), Foreground = inks.Text, UnderlineStyle = UnderlineStyle.None, FontWeight = FontWeights.Medium };
        link.Inlines.Add(new Run { Text = "konczoliver.com" });
        var block = new TextBlock();
        block.Inlines.Add(link);
        footer.Children.Add(block);
        return footer;
    }
}
