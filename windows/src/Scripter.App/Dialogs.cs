using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Scripter.Core;

namespace Scripter.App;

/// <summary>The sheets of the macOS app, as the system's content dialogs.</summary>
public static class Dialogs
{
    private static ContentDialog Make(XamlRoot root, string title, object? content, string primary, string close)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = title,
            Content = content,
            PrimaryButtonText = primary,
            CloseButtonText = close,
            DefaultButton = ContentDialogButton.Primary,
            Style = (Style)Application.Current.Resources["DefaultContentDialogStyle"],
        };
        // The dialog's style remembers the colors it was first shown with, so after a change of theme
        // the strip with the buttons, which paints with the dialog's own background, would keep the old one.
        bool dark = IsDark(root);
        if (ThemeChrome.Find("ContentDialogBackground", dark) is { } background) dialog.Background = background;
        if (ThemeChrome.Find("ContentDialogForeground", dark) is { } foreground) dialog.Foreground = foreground;
        if (ThemeChrome.Find("ContentDialogBorderBrush", dark) is { } border) dialog.BorderBrush = border;
        return dialog;
    }

    private static bool IsDark(XamlRoot root) => (root.Content as FrameworkElement)?.ActualTheme == ElementTheme.Dark;

    /// <summary>With its color given, as the style of a link remembers the first theme's as well.</summary>
    private static HyperlinkButton Link(XamlRoot root, string text)
    {
        var link = new HyperlinkButton { Content = text, Padding = new Thickness(0) };
        if (ThemeChrome.Find("HyperlinkButtonForeground", IsDark(root)) is { } color) link.Foreground = color;
        return link;
    }

    public static async Task<string?> AskNameAsync(XamlRoot root, string title, string name, string action)
    {
        var box = new TextBox { Header = Strings.L("Név"), Text = name, MinWidth = 320, IsSpellCheckEnabled = false };
        box.SelectAll();
        var dialog = Make(root, title, box, action, Strings.L("Mégse"));
        void Validate() => dialog.IsPrimaryButtonEnabled = box.Text.Trim().Length > 0;
        box.TextChanged += (_, _) => Validate();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter && box.Text.Trim().Length > 0)
            {
                e.Handled = true;
                dialog.Tag = "submit";
                dialog.Hide();
            }
        };
        Validate();
        var result = await dialog.ShowAsync();
        return result == ContentDialogResult.Primary || dialog.Tag is "submit" ? box.Text.Trim() : null;
    }

    public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message, string action, bool destructive = false)
    {
        var dialog = Make(root, title, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }, action, Strings.L("Mégse"));
        if (destructive) dialog.DefaultButton = ContentDialogButton.Close;
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public static async Task InfoAsync(XamlRoot root, string title, string message)
    {
        var dialog = Make(root, title, new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true }, "", Strings.L("OK"));
        dialog.DefaultButton = ContentDialogButton.Close;
        await dialog.ShowAsync();
    }

    public enum SaveChoice { Save, Discard, Cancel }

    public static async Task<SaveChoice> AskSaveAsync(XamlRoot root, string name)
    {
        var dialog = Make(root, "Scripter", new TextBlock { Text = Strings.L("Menti a(z) „%@” módosításait?").Replace("%@", name), TextWrapping = TextWrapping.Wrap },
            Strings.L("Mentés"), Strings.L("Mégse"));
        dialog.SecondaryButtonText = Strings.L("Ne mentse");
        return await dialog.ShowAsync() switch
        {
            ContentDialogResult.Primary => SaveChoice.Save,
            ContentDialogResult.Secondary => SaveChoice.Discard,
            _ => SaveChoice.Cancel,
        };
    }

    public static async Task<TitlePage?> EditTitlePageAsync(XamlRoot root, TitlePage page)
    {
        TextBox Field(string header, string text, string? hint = null, bool multiline = false)
        {
            var box = new TextBox { Header = Strings.L(header), Text = text, PlaceholderText = hint == null ? "" : Strings.L(hint), IsSpellCheckEnabled = false };
            // A field of one line would cut off the rest of a title or of authors that stand in several.
            if (multiline || text.Contains('\n'))
            {
                box.AcceptsReturn = true;
                box.Text = text;
                box.TextWrapping = TextWrapping.Wrap;
                box.MinHeight = 60;
                box.MaxHeight = 110;
            }
            return box;
        }
        var title = Field("Cím", page.Title);
        var credit = Field("Szerzőség", page.Credit, "írta");
        var author = Field("Szerző", page.Author);
        var source = Field("Forrásmű", page.Source, "Pl. azonos című regény alapján");
        var draft = Field("Változat dátuma", page.DraftDate);
        var contact = Field("Elérhetőség", page.Contact, multiline: true);
        var copyright = Field("Szerzői jog", page.Copyright);
        var panel = new StackPanel { Spacing = 10, MinWidth = 400 };
        foreach (var box in new[] { title, credit, author, source, draft, contact, copyright }) panel.Children.Add(box);
        var dialog = Make(root, Strings.L("Címlap"), new ScrollViewer { Content = panel, Padding = new Thickness(0, 0, 16, 0) }, Strings.L("Mentés"), Strings.L("Mégse"));
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return null;
        return new TitlePage
        {
            Title = Value(title),
            Credit = Value(credit),
            Author = Value(author),
            Source = Value(source),
            DraftDate = Value(draft),
            Contact = Value(contact),
            Copyright = Value(copyright),
        };
        // The text box's line end is a CR.
        static string Value(TextBox box) => box.Text.ReplaceLineEndings("\n");
    }

    public static async Task ShowAboutAsync(XamlRoot root)
    {
        var panel = new StackPanel { Spacing = 8, MinWidth = 300, MaxWidth = 420 };
        // The icon, with what there is to know about the app beside it.
        var about = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        about.Children.Add(new TextBlock { Text = Strings.L("Verzió") + " " + AppInfo.Version });
        about.Children.Add(new TextBlock { Text = Strings.L("Fejlesztők") + ": " + Strings.L("Koncz Olivér") + " & Claude", TextWrapping = TextWrapping.Wrap });
        var site = Link(root, "konczoliver.com");
        site.NavigateUri = new Uri("https://konczoliver.com");
        about.Children.Add(site);
        // The same row as the Mac's About panel, with the name in the order of the language.
        about.Children.Add(new TextBlock { Text = Strings.L(AppInfo.Copyright + " · MIT") });
        var header = new Grid { ColumnSpacing = 20 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.Children.Add(new Image { Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri("ms-appx:///Assets/Scripter.png")), Width = 112, Height = 112, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(about, 1);
        header.Children.Add(about);
        panel.Children.Add(header);

        // The components that come with the app. Their licenses ask for the notices and for the terms to be passed on.
        panel.Children.Add(new TextBlock { Text = Strings.L("Külső összetevők"), FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 0) });
        panel.Children.Add(Small("PDFsharp · © empira Software GmbH · MIT\n.NET · © .NET Foundation and Contributors · MIT\n"
            + "Windows App SDK, Windows SDK, C#/WinRT, WebView2 · © Microsoft"));
        panel.Children.Add(Small(Strings.L("Mindegyikre a saját licence érvényes; a program használatával ezeket is elfogadod.")));
        var licenses = Link(root, Strings.L("A licencek szövege"));
        licenses.Click += (_, _) => OpenLicenses();
        panel.Children.Add(licenses);
        static TextBlock Small(string text) => new() { Text = text, FontSize = 12, LineHeight = 18, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var dialog = Make(root, "Scripter", new ScrollViewer { Content = panel, Padding = new Thickness(0, 0, 16, 0) }, "", Strings.L("Bezárás"));
        dialog.DefaultButton = ContentDialogButton.Close;
        await dialog.ShowAsync();
    }

    /// <summary>The folder with the texts, which each open in the user's own text editor.</summary>
    private static void OpenLicenses()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "Licenses");
        if (!Directory.Exists(folder)) return;
        using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
    }
}

public static class AppInfo
{
    public static string Copyright =>
        typeof(AppInfo).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyCopyrightAttribute), false)
            .OfType<System.Reflection.AssemblyCopyrightAttribute>().FirstOrDefault()?.Copyright ?? "";

    public static string Version
    {
        get
        {
            var version = typeof(AppInfo).Assembly.GetName().Version;
            if (version == null) return "1.0";
            // As it is released: 1.1, but 1.1.2.
            return version.Build > 0 ? version.ToString(3) : version.ToString(2);
        }
    }
}
