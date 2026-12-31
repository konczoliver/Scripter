using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Scripter.Core;
using Windows.UI;

namespace Scripter.App;

/// <summary>Black on white, or the other way round, whatever the theme is, and never in the system's accent color: the look of the
/// settings and of the question about an update.</summary>
internal sealed record PlainLook(Brush Text, Brush Secondary, Brush Surface, Brush Header, Brush Fill, Brush Edge, Brush Inverse, Brush OnInverse, Brush InverseHover)
{
    public static PlainLook For(bool dark)
    {
        var palette = EditorTheme.Classic.Chrome(dark);
        static SolidColorBrush Solid(uint color) => new(ThemeChrome.ToColor(color));
        return new(Solid(palette.Text), Solid(palette.Secondary), Solid(dark ? palette.Surface : 0xFFFFFF), Veil(dark, 0.05), Veil(dark, dark ? 0.05 : 0.035), Veil(dark, 0.09),
            Solid(dark ? 0xFFFFFFu : 0x000000), Solid(dark ? 0x000000u : 0xFFFFFF), Solid(dark ? 0xDCDCDCu : 0x2E2E2E));
    }

    public static SolidColorBrush Veil(bool dark, double share)
    {
        byte ink = (byte)(dark ? 255 : 0);
        return new(Color.FromArgb((byte)Math.Round(255 * share), ink, ink, ink));
    }

    /// <summary>The controls paint with the app's shared resources, which carry the colors of the editor's theme or the system's
    /// accent. Here they get their own, under the names they look for.</summary>
    public void Apply(ResourceDictionary resources)
    {
        void Set(Brush brush, params string[] names)
        {
            foreach (string name in names) resources[name] = brush;
        }
        static string[] States(string name) => [name, name + "PointerOver", name + "Pressed"];
        Set(Text, [.. States("ButtonForeground"), .. States("ComboBoxForeground"), "ComboBoxForegroundFocused", "ComboBoxForegroundFocusedPressed",
            "ComboBoxDropDownForeground", "ComboBoxDropDownGlyphForeground", "ComboBoxDropDownGlyphForegroundFocused", "ComboBoxDropDownGlyphForegroundFocusedPressed",
            .. States("ComboBoxItemForeground"), .. States("ComboBoxItemForegroundSelected"), "ComboBoxItemForegroundSelectedUnfocused",
            .. States("CheckBoxForegroundUnchecked"), .. States("CheckBoxForegroundChecked")]);
        Set(Surface, "ComboBoxDropDownBackground");
        // The mark beside the chosen row of a list.
        Set(Inverse, "ComboBoxItemPillFillBrush");
        Set(Inverse, "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundStrokeChecked");
        Set(InverseHover, "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPointerOver",
            "CheckBoxCheckBackgroundFillCheckedPressed", "CheckBoxCheckBackgroundStrokeCheckedPressed");
        Set(OnInverse, States("CheckBoxCheckGlyphForegroundChecked"));
        Set(Inverse, "AccentButtonBackground", "ProgressBarForeground");
        Set(InverseHover, "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed");
        Set(OnInverse, States("AccentButtonForeground"));
        Set(new SolidColorBrush(Microsoft.UI.Colors.Transparent), States("AccentButtonBorderBrush"));
    }
}
