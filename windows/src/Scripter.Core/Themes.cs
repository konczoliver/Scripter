namespace Scripter.Core;

public enum PaperPattern { Plain, Grain, Ruled, Legal, Grid, Dots }

/// <summary>One mode of a theme, in 0xRRGGBB colors. Same values as the macOS app's Themes.swift.</summary>
public sealed record ThemePalette(
    uint Paper, uint Desk, uint Text, uint Heading, uint Character, uint Dialogue, uint Parenthetical, uint Transition,
    uint Section, uint Synopsis, uint Note, uint Marker, uint Highlight);

/// <summary>How the screenplay looks in the editor. It does not touch the PDF, which always prints black on white.</summary>
/// <summary>The theme's colors for the window around the editor, worked out from its palette.</summary>
public sealed record ChromePalette(
    uint Strip, uint Surface, uint Text, uint Secondary, uint Tertiary,
    uint Accent, uint AccentHover, uint AccentPressed, uint OnAccent, uint Divider);

public sealed record EditorTheme(string Id, string Name, PaperPattern Pattern, ThemePalette Light, ThemePalette Dark)
{
    public string DisplayName => Strings.L(Name);

    public ThemePalette Palette(bool dark) => dark ? Dark : Light;

    /// <summary>Without a desk around it there is no sheet to draw: the text simply sits on the background.</summary>
    public bool HasSheet => Light.Desk != Light.Paper;

    public static readonly IReadOnlyList<EditorTheme> All =
    [
        new("classic", "Klasszikus", PaperPattern.Plain,
            new(0xFFFFFF, 0xFFFFFF, 0x1C1C1E, 0x000000, 0x1C1C1E, 0x1C1C1E, 0x1C1C1E, 0x1C1C1E, 0x0A6C7A, 0x6E6E73, 0xA8560A, 0xC7C7CC, 0xDCDCE0),
            new(0x1E1E1E, 0x1E1E1E, 0xE5E5E7, 0xFFFFFF, 0xE5E5E7, 0xE5E5E7, 0xE5E5E7, 0xE5E5E7, 0x66C8D6, 0x98989D, 0xE0A458, 0x55555A, 0x45454A)),
        new("sheet", "Fehér lap", PaperPattern.Plain,
            new(0xFFFFFF, 0xECECEF, 0x1C1C1E, 0x000000, 0x1C1C1E, 0x1C1C1E, 0x636366, 0x636366, 0x0A6C7A, 0x6E6E73, 0xA8560A, 0xC7C7CC, 0xDCDCE0),
            new(0x242426, 0x141416, 0xE5E5E7, 0xFFFFFF, 0xE5E5E7, 0xE5E5E7, 0xA1A1A6, 0xA1A1A6, 0x66C8D6, 0x98989D, 0xE0A458, 0x55555A, 0x45454A)),
        new("cream", "Krémpapír", PaperPattern.Grain,
            new(0xFBF5E6, 0xEBE2CC, 0x3A2F23, 0x1F160D, 0x6B4220, 0x3A2F23, 0x77654F, 0x7E5126, 0x6B5D14, 0x7A6B54, 0xA6461F, 0xCDBFA3, 0xEEDDB0),
            new(0x26201A, 0x1B1611, 0xE8DCC6, 0xF7EDD8, 0xE0B878, 0xE8DCC6, 0xAD9C81, 0xC99A5B, 0xC9B458, 0x9C8D75, 0xE08A5B, 0x5A4E3E, 0x4A3D28)),
        new("typewriter", "Írógép", PaperPattern.Grain,
            new(0xF3EDDD, 0xDFD8C5, 0x23272E, 0x8C1C13, 0x23272E, 0x23272E, 0x5C5F63, 0x8C1C13, 0x8C1C13, 0x66675F, 0x8C1C13, 0xC9C2AE, 0xE3D9BC),
            new(0x1A1C20, 0x111215, 0xD8D4C8, 0xF0715C, 0xD8D4C8, 0xD8D4C8, 0x9D9A90, 0xF0715C, 0xF0715C, 0x8F8D84, 0xF0A25C, 0x4A4C50, 0x3D3F44)),
        new("legal", "Sárga jegyzettömb", PaperPattern.Legal,
            new(0xFDF6B8, 0xE6DD98, 0x1F2A44, 0x14213D, 0x2B3A67, 0x1F2A44, 0x565C66, 0x565C66, 0x8A2B20, 0x5F6050, 0x9E2F22, 0xBDB57A, 0xF2E27A),
            new(0x2A2718, 0x1C1A10, 0xEADFA0, 0xFFF4B8, 0xA9C1F5, 0xEADFA0, 0xB0A878, 0xB0A878, 0xF09A8C, 0x9E9672, 0xF09A8C, 0x5A5535, 0x57502A)),
        new("blueprint", "Tervrajz", PaperPattern.Grid,
            new(0xEAF2FB, 0xD5E2F2, 0x17375E, 0x0B2545, 0x1B56A0, 0x17375E, 0x4A6688, 0x1B56A0, 0x0B6E7A, 0x54708F, 0xA6461F, 0xB5C8DE, 0xC6DCF5),
            new(0x0E2240, 0x091730, 0xCFE3FF, 0xFFFFFF, 0x7FB7FF, 0xCFE3FF, 0x8FB0D8, 0x7FB7FF, 0x6FE0E8, 0x86A2C4, 0xFFB27A, 0x2F4A70, 0x234673)),
        new("sage", "Zsálya", PaperPattern.Dots,
            new(0xEEF2E6, 0xDCE3D0, 0x2C3A2A, 0x1E2B1C, 0x3F6135, 0x2C3A2A, 0x5E6D59, 0x3F6135, 0x7A5C14, 0x64715E, 0x9C4F1E, 0xC2CCB5, 0xD6E3BE),
            new(0x1B241B, 0x131A13, 0xD6E2CF, 0xEEF7E8, 0x9CC28A, 0xD6E2CF, 0x9FAF97, 0x9CC28A, 0xD8BE6E, 0x8D9C86, 0xE8A36E, 0x3F4C3D, 0x34482F)),
        new("dusk", "Alkony", PaperPattern.Plain,
            new(0xFBEFEA, 0xEFDCD4, 0x43283A, 0x2C1426, 0x9C2F58, 0x43283A, 0x7A5C6C, 0x9C2F58, 0x8A4A14, 0x80636F, 0xA6461F, 0xDCC4BC, 0xF6D5C9),
            new(0x251825, 0x1A101A, 0xEBD7E2, 0xFFE9F2, 0xF08FB0, 0xEBD7E2, 0xB89AAB, 0xF08FB0, 0xF0B878, 0xA68B9A, 0xF5A47A, 0x55405A, 0x503050)),
        new("noir", "Noir", PaperPattern.Ruled,
            new(0xE9E7E2, 0xD6D3CC, 0x111111, 0x000000, 0x000000, 0x2A2A2A, 0x555555, 0x555555, 0x333333, 0x5E5E5E, 0x7A1F1F, 0xBDBAB2, 0xCFCCC4),
            new(0x000000, 0x0B0B0B, 0xC8C8C8, 0xFFFFFF, 0xFFFFFF, 0xB8B8B8, 0x8E8E8E, 0x8E8E8E, 0xE0E0E0, 0x858585, 0xE06A6A, 0x3A3A3A, 0x333333)),
    ];

    public static EditorTheme Classic => All[0];

    /// <summary>White Sheet has the plain Windows look, with Mica and the system's accent; the others color the whole window.</summary>
    public bool TintsWindow => Id != "sheet";

    public ChromePalette Chrome(bool dark)
    {
        // Classic's own desk and paper are one surface, running off both sides: its window takes the neutral grays of the sheet.
        var p = (Id == "classic" ? Named("sheet") : this).Palette(dark);
        uint surface = Mix(p.Desk, p.Paper, 0.5);
        uint strip = Mix(p.Desk, p.Text, 0.08);
        // The most colorful of the theme's strong inks that still reads on both.
        uint accent = new[] { p.Character, p.Transition, p.Heading }
            .Where(c => Contrast(c, surface) >= 3 && Contrast(c, strip) >= 3)
            .OrderByDescending(Saturation).FirstOrDefault(p.Text);
        uint onAccent = Contrast(p.Paper, accent) >= Contrast(p.Text, accent) ? p.Paper : p.Text;
        return new ChromePalette(strip, surface, p.Text,
            Readable(p.Text, surface, strip, 0.28, 4.5), Readable(p.Text, surface, strip, 0.5, 3),
            accent, Mix(accent, surface, 0.12), Mix(accent, surface, 0.25), onAccent, Mix(surface, p.Text, 0.14));
    }

    /// <summary>The text color faded toward the background, as far as it can go and still stay readable.</summary>
    private static uint Readable(uint text, uint surface, uint strip, double fade, double contrast)
    {
        for (double t = fade; t > 0; t -= 0.02)
        {
            uint color = Mix(text, surface, t);
            if (Contrast(color, surface) >= contrast && Contrast(color, strip) >= contrast) return color;
        }
        return text;
    }

    public static uint Mix(uint a, uint b, double t)
    {
        uint Channel(int shift)
        {
            double x = a >> shift & 0xFF, y = b >> shift & 0xFF;
            return (uint)Math.Round(x + (y - x) * t) << shift;
        }
        return Channel(16) | Channel(8) | Channel(0);
    }

    private static double Saturation(uint hex)
    {
        double r = (hex >> 16 & 0xFF) / 255.0, g = (hex >> 8 & 0xFF) / 255.0, b = (hex & 0xFF) / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        return max <= 0 ? 0 : (max - min) / max;
    }

    public static EditorTheme Named(string? id) => All.FirstOrDefault(t => t.Id == id) ?? Classic;

    /// <summary>WCAG contrast ratio of two 0xRRGGBB colors.</summary>
    public static double Contrast(uint a, uint b)
    {
        static double Luminance(uint hex)
        {
            static double Channel(uint hex, int shift)
            {
                double value = (hex >> shift & 0xFF) / 255.0;
                return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(hex, 16) + 0.7152 * Channel(hex, 8) + 0.0722 * Channel(hex, 0);
        }
        double x = Luminance(a), y = Luminance(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}
