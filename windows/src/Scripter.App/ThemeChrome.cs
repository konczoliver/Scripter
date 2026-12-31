using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Scripter.Core;
using Windows.UI;

namespace Scripter.App;

/// <summary>Carries the selected theme over to the system's controls. The theme is one for the whole app, and the
/// controls, menus and dialogs all paint with the same few shared resources, so replacing those reaches them all,
/// the popups included, without a style for each kind of control. The originals are kept, as Classic goes back to
/// the plain Windows look.</summary>
public static class ThemeChrome
{
    private enum Role { Text, Secondary, Tertiary, Accent, AccentHover, AccentPressed, OnAccent, Surface }

    private static readonly (string Key, Role Role)[] Brushes =
    [
        ("TextFillColorPrimaryBrush", Role.Text),
        ("TextFillColorSecondaryBrush", Role.Secondary),
        ("TextFillColorTertiaryBrush", Role.Tertiary),
        ("AccentFillColorDefaultBrush", Role.Accent),
        ("AccentFillColorSecondaryBrush", Role.AccentHover),
        ("AccentFillColorTertiaryBrush", Role.AccentPressed),
        ("AccentTextFillColorPrimaryBrush", Role.Accent),
        ("AccentTextFillColorSecondaryBrush", Role.Accent),
        ("AccentTextFillColorTertiaryBrush", Role.Accent),
        ("TextOnAccentFillColorPrimaryBrush", Role.OnAccent),
        ("TextOnAccentFillColorSecondaryBrush", Role.OnAccent),
        // Selected text in a text box.
        ("AccentFillColorSelectedTextBackgroundBrush", Role.Accent),
        ("TextOnAccentFillColorSelectedTextBrush", Role.OnAccent),
        ("SolidBackgroundFillColorBaseBrush", Role.Surface),
        ("SolidBackgroundFillColorSecondaryBrush", Role.Surface),
        ("SolidBackgroundFillColorTertiaryBrush", Role.Surface),
        ("SolidBackgroundFillColorQuarternaryBrush", Role.Surface),
        ("SolidBackgroundFillColorBaseAltBrush", Role.Surface),
        ("AcrylicBackgroundFillColorDefaultBrush", Role.Surface),
        ("AcrylicInAppFillColorDefaultBrush", Role.Surface),
        // Directly by name, as these are not aliases of the brushes above.
        ("MenuFlyoutPresenterBackground", Role.Surface),
        ("MenuBarItemFlyoutBackground", Role.Surface),
        ("ContentDialogBackground", Role.Surface),
        ("ContentDialogTopOverlay", Role.Surface),
        ("FlyoutPresenterBackground", Role.Surface),
        ("CommandBarOverflowPresenterBackground", Role.Surface),
        ("AutoSuggestBoxSuggestionsListBackground", Role.Surface),
        ("LayerFillColorAltBrush", Role.Surface),
    ];

    private static readonly Dictionary<(ResourceDictionary, string), object> Originals = [];
    private static (string Id, bool Dark)? applied;

    public static Color ToColor(uint hex) => Color.FromArgb(255, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    /// <summary>The number of resources replaced, for the self-test.</summary>
    internal static int ReplacedCount { get; private set; }

    /// <summary>Replaces the entries of the mode in use, as the brushes themselves are read-only. The controls' own
    /// resources (such as the background of an accent button) are aliases of the base brushes, the same objects, so those
    /// go with them. The other mode's set stays the system's until the mode changes: written to while not in use, it
    /// leaves the controls with the wrong mode's colors when the system switches over.
    /// A control that already has its colors picks up the new ones when its tree is re-evaluated: see Refresh.</summary>
    public static void Apply(EditorTheme theme, bool dark)
    {
        if (applied == (theme.Id, dark)) return;
        var previous = applied;
        applied = (theme.Id, dark);
        var dictionaries = ThemeDictionaries().ToList();
        List<ResourceDictionary> InMode(bool mode) => dictionaries.Where(d => d.Dark == mode).Select(d => d.Dictionary).ToList();

        // What the other mode was given, it gives back.
        if (previous is { } last && last.Dark != dark) Restore(last.Dark);
        ReplacedCount = 0;
        if (!theme.TintsWindow)
        {
            Restore(dark);
            return;
        }
        // The first time, what is there is the system's: learn which brush plays which role.
        if (!Roles.ContainsKey(dark))
        {
            Roles[dark] = LearnRoles(InMode(dark));
            Gradients[dark] = LearnGradients(InMode(dark));
        }
        var colors = theme.Chrome(dark);
        var fresh = new Dictionary<Role, Brush>();
        foreach (var (dictionary, key, role) in Roles[dark])
        {
            if (!fresh.TryGetValue(role, out var brush)) fresh[role] = brush = new SolidColorBrush(Pick(colors, role));
            dictionary[key] = brush;
            ReplacedCount++;
        }
        foreach (var (dictionary, key, original, accent) in Gradients[dark])
        {
            dictionary[key] = Recolored(original, accent, ToColor(colors.Accent));
            ReplacedCount++;
        }
    }

    /// <summary>Brushes that blend the accent color in, such as the line under a text box that has the focus. They hold the
    /// color itself rather than an accent brush, so they are made again with the theme's.</summary>
    private static readonly Dictionary<bool, List<(ResourceDictionary Dictionary, string Key, LinearGradientBrush Original, Color Accent)>> Gradients = [];

    private static LinearGradientBrush Recolored(LinearGradientBrush original, Color accent, Color replacement)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = original.StartPoint,
            EndPoint = original.EndPoint,
            MappingMode = original.MappingMode,
            SpreadMethod = original.SpreadMethod,
            Opacity = original.Opacity,
        };
        // The line is drawn at the bottom by turning the brush over.
        if (original.RelativeTransform is ScaleTransform scale)
            brush.RelativeTransform = new ScaleTransform { ScaleX = scale.ScaleX, ScaleY = scale.ScaleY, CenterX = scale.CenterX, CenterY = scale.CenterY };
        foreach (var stop in original.GradientStops)
            brush.GradientStops.Add(new GradientStop { Offset = stop.Offset, Color = stop.Color == accent ? replacement : stop.Color });
        return brush;
    }

    private static void Restore(bool dark)
    {
        if (!Roles.TryGetValue(dark, out var entries)) return;
        foreach (var (dictionary, key, _) in entries)
        {
            if (Originals.TryGetValue((dictionary, key), out var original)) dictionary[key] = original;
        }
        foreach (var (dictionary, key, original, _) in Gradients[dark]) dictionary[key] = original;
    }

    private static List<(ResourceDictionary, string, LinearGradientBrush, Color)> LearnGradients(List<ResourceDictionary> dictionaries)
    {
        var result = new List<(ResourceDictionary, string, LinearGradientBrush, Color)>();
        var accent = dictionaries.Select(d => d.TryGetValue("AccentFillColorDefaultBrush", out var value) ? value as SolidColorBrush : null)
            .OfType<SolidColorBrush>().FirstOrDefault()?.Color;
        if (accent is not { } color) return result;
        foreach (var dictionary in dictionaries)
        {
            foreach (var entry in dictionary.ToList())
            {
                if (entry.Key is string key && entry.Value is LinearGradientBrush gradient && gradient.GradientStops.Any(s => s.Color == color))
                    result.Add((dictionary, key, gradient, color));
            }
        }
        return result;
    }

    private static readonly Dictionary<bool, List<(ResourceDictionary Dictionary, string Key, Role Role)>> Roles = [];

    private static List<(ResourceDictionary, string, Role)> LearnRoles(List<ResourceDictionary> dictionaries)
    {
        var byBrush = new Dictionary<object, Role>(ReferenceEqualityComparer.Instance);
        foreach (var (key, role) in Brushes)
        {
            foreach (var dictionary in dictionaries)
            {
                if (dictionary.TryGetValue(key, out var value) && value is Brush) byBrush.TryAdd(value, role);
            }
        }
        var result = new List<(ResourceDictionary, string, Role)>();
        foreach (var dictionary in dictionaries)
        {
            foreach (var entry in dictionary.ToList())
            {
                if (entry.Key is not string key || entry.Value is not Brush || !byBrush.TryGetValue(entry.Value, out var role)) continue;
                Originals[(dictionary, key)] = entry.Value;
                result.Add((dictionary, key, role));
            }
        }
        return result;
    }

    /// <summary>Makes a window's tree look its resources up again.</summary>
    public static void Refresh(FrameworkElement root)
    {
        var requested = root.RequestedTheme;
        root.RequestedTheme = root.ActualTheme == ElementTheme.Dark ? ElementTheme.Light : ElementTheme.Dark;
        root.RequestedTheme = requested;
    }

    private static Color Pick(ChromePalette colors, Role role) => ToColor(role switch
    {
        Role.Text => colors.Text,
        Role.Secondary => colors.Secondary,
        Role.Tertiary => colors.Tertiary,
        Role.Accent => colors.Accent,
        Role.AccentHover => colors.AccentHover,
        Role.AccentPressed => colors.AccentPressed,
        Role.OnAccent => colors.OnAccent,
        _ => colors.Surface,
    });

    private static Color? ColorOf(Brush brush) => brush switch
    {
        SolidColorBrush solid => solid.Color,
        AcrylicBrush acrylic => acrylic.TintColor,
        _ => null,
    };

    /// <summary>The light and the dark set of resources. High contrast is the system's business, and stays as it is.</summary>
    private static IEnumerable<(ResourceDictionary Dictionary, bool Dark)> ThemeDictionaries()
    {
        var seen = new HashSet<ResourceDictionary>();
        var pending = new Stack<ResourceDictionary>();
        pending.Push(Application.Current.Resources);
        while (pending.Count > 0)
        {
            var dictionary = pending.Pop();
            foreach (var merged in dictionary.MergedDictionaries) pending.Push(merged);
            foreach (var (name, dark) in new[] { ("Light", false), ("Default", true), ("Dark", true) })
            {
                if (dictionary.ThemeDictionaries.TryGetValue(name, out var found) && found is ResourceDictionary theme && seen.Add(theme))
                    yield return (theme, dark);
            }
        }
    }

    /// <summary>For the self-test: the color the app would paint with in the given mode.</summary>
    internal static Color? Current(string key, bool dark) => Find(key, dark) is { } brush ? ColorOf(brush) : null;

    /// <summary>The brush as it is now in the given mode.</summary>
    internal static Brush? Find(string key, bool dark)
    {
        foreach (var (dictionary, isDark) in ThemeDictionaries())
        {
            if (isDark == dark && dictionary.TryGetValue(key, out var value) && value is Brush brush) return brush;
        }
        return null;
    }
}
