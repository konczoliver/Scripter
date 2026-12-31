using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace Scripter.Core;

public enum PageNumbering
{
    None,
    /// <summary>As is the custom: the first page goes without a number.</summary>
    FromSecond,
    All,
}

/// <summary>What goes on a printed page besides the script: page numbers, and the document's name at the top when there is one.</summary>
public sealed record PrintOptions(PageNumbering Numbering = PageNumbering.FromSecond, string? Header = null)
{
    /// <summary>The header texts of each page: its number on the right, and the name on the left, on the same line, cut short
    /// where it would reach the number. The title page has neither and is not counted.</summary>
    public IEnumerable<(Page Page, string Number, string Name)> Headers(List<Page> pages, PageFormat format)
    {
        int count = 0;
        foreach (var page in pages)
        {
            if (page.IsTitlePage)
            {
                yield return (page, "", "");
                continue;
            }
            count++;
            string number = Numbering == PageNumbering.All || (Numbering == PageNumbering.FromSecond && count > 1) ? count + "." : "";
            string name = Header ?? "";
            int room = Math.Max(format.Columns - number.Length - 4, 8);
            var letters = name.Graphemes();
            if (letters.Length > room) name = string.Concat(letters[..(room - 1)]) + "…";
            yield return (page, number, name);
        }
    }
}

public static class PdfRenderer
{
    private static readonly object Gate = new();
    private static bool fontsReady;

    public static byte[] Render(Screenplay play, PageFormat format, string? title = null, IReadOnlySet<int>? revised = null,
        PrintOptions? options = null) =>
        Render(Paginator.Paginate(play, format, revised), format, title, options);

    public static byte[] Render(List<Page> pages, PageFormat format, string? title, PrintOptions? options = null)
    {
        // PDFsharp's font caches are process-wide, and thumbnails render on background threads.
        lock (Gate)
        {
            if (!fontsReady)
            {
                GlobalFontSettings.FontResolver = new ScreenplayFonts();
                fontsReady = true;
            }

            using var document = new PdfDocument();
            document.Info.Creator = "Scripter";
            if (!string.IsNullOrEmpty(title)) document.Info.Title = title;

            foreach (var (page, number, name) in (options ?? new PrintOptions()).Headers(pages, format))
            {
                var pdfPage = document.AddPage();
                pdfPage.Width = XUnit.FromPoint(format.Width);
                pdfPage.Height = XUnit.FromPoint(format.Height);
                using var gfx = XGraphics.FromPdfPage(pdfPage);
                Draw(new StyledText(number), format.Width - format.MarginRight - number.Length * format.CharWidth,
                    36 + format.LineHeight, format, gfx);
                Draw(new StyledText(name), format.MarginLeft, 36 + format.LineHeight, format, gfx);
                for (int row = 0; row < page.Slots.Count; row++)
                {
                    if (page.Slots[row] is not { } slot) continue;
                    double baseline = format.MarginTop + (row + 1) * format.LineHeight - 2.5;
                    Draw(slot.Text, format.MarginLeft + slot.Column * format.CharWidth, baseline, format, gfx);
                    if (slot.Beside is { } beside)
                        Draw(beside.Text, format.MarginLeft + beside.Column * format.CharWidth, baseline, format, gfx);
                    // A revision mark, in the right margin as is the custom.
                    if (slot.IsRevised || slot.Beside?.IsRevised == true)
                        Draw(new StyledText("*"), format.Width - format.MarginRight + 2 * format.CharWidth, baseline, format, gfx);
                    if (slot.SceneNumber is { } scene)
                    {
                        Draw(new StyledText(scene), format.MarginLeft - 36 - scene.Length * format.CharWidth, baseline, format, gfx);
                    }
                }
            }

            using var output = new MemoryStream();
            document.Save(output, closeStream: false);
            return PdfRepair.CompleteStreams(output.ToArray());
        }
    }

    /// <summary>Runs are positioned on the 7.2 pt character grid, so a fallback glyph cannot shift the text
    /// after it. `baseline` counts from the top of the page.</summary>
    private static void Draw(StyledText text, double x, double baseline, PageFormat format, XGraphics gfx)
    {
        int start = 0;
        while (start < text.Count)
        {
            var style = text.Styles[start];
            string family = ScreenplayFonts.FamilyFor(text.Characters[start]);
            int end = start + 1;
            while (end < text.Count && text.Styles[end] == style && ScreenplayFonts.FamilyFor(text.Characters[end]) == family) end++;

            double runX = x + start * format.CharWidth;
            string run = string.Concat(text.Characters.Skip(start).Take(end - start));
            if (!string.IsNullOrWhiteSpace(run))
                gfx.DrawString(run, ScreenplayFonts.Font(family, style), XBrushes.Black, runX, baseline, XStringFormats.BaseLineLeft);
            if (style.HasFlag(InlineStyle.Underline))
                gfx.DrawRectangle(XBrushes.Black, runX, baseline + 1.5 - 0.6, (end - start) * format.CharWidth, 0.6);
            start = end;
        }
    }
}

/// <summary>PDFsharp 6.2.4 leaves the closing checksum off every compressed stream. Most readers do not mind, but Windows' own,
/// which the preview, the thumbnails and the printing use, draws some of these pages empty. A later version of the library
/// is no way out: its licence is another one.</summary>
public static class PdfRepair
{
    private static readonly Regex Header = new(@"\G(\d+) 0 obj\n<<[^\0]*?/Length (\d+)[^\0]*?>>\s*?stream\r?\n", RegexOptions.CultureInvariant);

    /// <summary>The same document with every stream compressed anew, whole this time. It comes back as it was if it is not
    /// laid out the way PDFsharp does it.</summary>
    public static byte[] CompleteStreams(byte[] pdf)
    {
        // One character for each byte, so positions are the same in both.
        string text = Encoding.Latin1.GetString(pdf);
        int startMark = text.LastIndexOf("startxref", StringComparison.Ordinal);
        int table = startMark < 0 ? -1 : text.LastIndexOf("\nxref\n", startMark, StringComparison.Ordinal) + 1;
        int trailer = table <= 0 ? -1 : text.IndexOf("trailer", table, StringComparison.Ordinal);
        if (trailer < 0) return pdf;

        var rows = text[table..trailer].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        // "xref", "0 44", then a row for each object: its place in ten digits, a generation and whether it is in use.
        if (rows.Length < 3 || !rows[1].StartsOrd("0 ")) return pdf;
        var places = new List<(int Object, int Place)>();
        for (int i = 2; i < rows.Length; i++)
        {
            if (rows[i].TrimEnd().EndsOrd("n") && int.TryParse(rows[i].AsSpan(0, 10), out int place)) places.Add((i - 2, place));
        }
        places.Sort((a, b) => a.Place.CompareTo(b.Place));
        if (places.Count == 0) return pdf;

        using var output = new MemoryStream(pdf.Length + 4096);
        var moved = new Dictionary<int, long>();
        output.Write(pdf, 0, places[0].Place);
        for (int i = 0; i < places.Count; i++)
        {
            int start = places[i].Place, end = i + 1 < places.Count ? places[i + 1].Place : table;
            moved[places[i].Object] = output.Position;
            var header = Header.Match(text, start, end - start);
            if (header.Success && header.Value.Contains("/FlateDecode", StringComparison.Ordinal))
            {
                int data = start + header.Length, length = int.Parse(header.Groups[2].Value, CultureInfo.InvariantCulture);
                byte[] whole = Recompressed(pdf, data, length);
                var digits = header.Groups[2];
                output.Write(pdf, start, digits.Index - start);
                output.Write(Encoding.ASCII.GetBytes(whole.Length.ToString(CultureInfo.InvariantCulture)));
                output.Write(pdf, digits.Index + digits.Length, data - digits.Index - digits.Length);
                output.Write(whole);
                start = data + length;
            }
            output.Write(pdf, start, end - start);
        }
        long newTable = output.Position;
        for (int i = 2; i < rows.Length; i++)
        {
            if (moved.TryGetValue(i - 2, out long place)) rows[i] = place.ToString("D10", CultureInfo.InvariantCulture) + rows[i][10..];
        }
        output.Write(Encoding.Latin1.GetBytes(string.Join('\n', rows) + "\n" + text[trailer..startMark]));
        output.Write(Encoding.ASCII.GetBytes($"startxref\n{newTable.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n"));
        return output.ToArray();
    }

    private static byte[] Recompressed(byte[] pdf, int start, int length)
    {
        using var result = new MemoryStream(length + 16);
        // Past the two bytes of the zlib header, it is plain DEFLATE, whose end does not need the checksum.
        using (var source = new DeflateStream(new MemoryStream(pdf, start + 2, length - 2), CompressionMode.Decompress))
        using (var target = new ZLibStream(result, CompressionLevel.Optimal, leaveOpen: true))
            source.CopyTo(target);
        return result.ToArray();
    }
}

/// <summary>Courier New for everything it has, and the Windows system fonts for the scripts it lacks.</summary>
internal sealed class ScreenplayFonts : IFontResolver
{
    private const string Courier = "Courier New";

    private static readonly string FontsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
    private static readonly Dictionary<string, string> CourierFiles = new()
    {
        ["Regular"] = "cour.ttf", ["Bold"] = "courbd.ttf", ["Italic"] = "couri.ttf", ["BoldItalic"] = "courbi.ttf",
    };

    private static readonly Lazy<TrueType.CharMap?> CourierMap = new(() => TrueType.Map(Path.Combine(FontsFolder, "cour.ttf")));
    private static readonly Dictionary<string, (string File, Lazy<TrueType.CharMap?> Map)> Fallbacks = new[]
    {
        ("MS Gothic", "msgothic.ttc"), ("Yu Gothic", "YuGothR.ttc"), ("Malgun Gothic", "malgun.ttf"),
        ("Microsoft YaHei", "msyh.ttc"), ("SimSun", "simsun.ttc"), ("Segoe UI", "segoeui.ttf"), ("Segoe UI Symbol", "seguisym.ttf"),
    }.ToDictionary(f => f.Item1, f => (f.Item2, new Lazy<TrueType.CharMap?>(() => TrueType.Map(Path.Combine(FontsFolder, f.Item2)))));

    private static readonly Dictionary<(string, InlineStyle), XFont> Fonts = [];
    private static readonly XPdfFontOptions Options = new(PdfFontEncoding.Unicode);

    public static XFont Font(string family, InlineStyle style)
    {
        var key = (family, style & (InlineStyle.Bold | InlineStyle.Italic));
        if (!Fonts.TryGetValue(key, out var font))
        {
            var fontStyle = XFontStyleEx.Regular;
            if (family == Courier)
            {
                if (style.HasFlag(InlineStyle.Bold)) fontStyle |= XFontStyleEx.Bold;
                if (style.HasFlag(InlineStyle.Italic)) fontStyle |= XFontStyleEx.Italic;
            }
            Fonts[key] = font = new XFont(family, 12, fontStyle, Options);
        }
        return font;
    }

    public static string FamilyFor(string grapheme)
    {
        var rune = grapheme.EnumerateRunes().First();
        if (rune.Value < 0x250 || CourierMap.Value?.Has(rune.Value) != false) return Courier;
        foreach (string family in Order(rune.Value))
        {
            if (Fallbacks[family].Map.Value?.Has(rune.Value) == true) return family;
        }
        return Courier;
    }

    /// <summary>Han characters look different by language, so the interface language decides which font comes first.</summary>
    private static string[] Order(int c)
    {
        bool kana = c is >= 0x3040 and <= 0x30FF;
        bool hangul = c is >= 0x1100 and <= 0x11FF or >= 0xAC00 and <= 0xD7AF or >= 0x3130 and <= 0x318F;
        if (kana) return ["MS Gothic", "Yu Gothic", "Microsoft YaHei"];
        if (hangul) return ["Malgun Gothic"];
        return Strings.Language switch
        {
            "ja" => ["MS Gothic", "Yu Gothic", "Microsoft YaHei", "SimSun", "Malgun Gothic", "Segoe UI", "Segoe UI Symbol"],
            "ko" => ["Malgun Gothic", "Microsoft YaHei", "SimSun", "MS Gothic", "Segoe UI", "Segoe UI Symbol"],
            _ => ["Microsoft YaHei", "SimSun", "MS Gothic", "Malgun Gothic", "Segoe UI", "Segoe UI Symbol"],
        };
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic)
    {
        if (familyName == Courier)
            return new FontResolverInfo((bold, italic) switch
            {
                (true, true) => "BoldItalic",
                (true, false) => "Bold",
                (false, true) => "Italic",
                _ => "Regular",
            });
        return new FontResolverInfo(familyName);
    }

    public byte[]? GetFont(string faceName)
    {
        string file = CourierFiles.TryGetValue(faceName, out var courier) ? courier : Fallbacks[faceName].File;
        return TrueType.LoadFace(Path.Combine(FontsFolder, file));
    }
}

/// <summary>The little of the TrueType format needed here: which characters a font has, and
/// getting one face out of a .ttc collection, which is how Windows ships its CJK fonts.</summary>
internal static class TrueType
{
    public sealed class CharMap
    {
        private readonly List<(int Start, int End)> ranges;
        public CharMap(List<(int, int)> ranges) => this.ranges = ranges;
        public bool Has(int c)
        {
            foreach (var (start, end) in ranges)
                if (c >= start && c <= end) return true;
            return false;
        }
    }

    private static uint U32(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);
    private static int U16(byte[] d, int o) => d[o] << 8 | d[o + 1];

    public static byte[]? LoadFace(string path)
    {
        if (!File.Exists(path)) return null;
        byte[] data = File.ReadAllBytes(path);
        return Encoding.ASCII.GetString(data, 0, 4) == "ttcf" ? ExtractFirstFace(data) : data;
    }

    private static byte[] ExtractFirstFace(byte[] data)
    {
        int directory = (int)U32(data, 12);
        int tableCount = U16(data, directory + 4);
        int headerSize = 12 + tableCount * 16;
        var tables = new List<(int Entry, int Offset, int Length)>();
        int size = headerSize;
        for (int i = 0; i < tableCount; i++)
        {
            int entry = directory + 12 + i * 16;
            int length = (int)U32(data, entry + 12);
            tables.Add((entry, (int)U32(data, entry + 8), length));
            size += (length + 3) & ~3;
        }
        var result = new byte[size];
        Array.Copy(data, directory, result, 0, headerSize);
        int cursor = headerSize;
        for (int i = 0; i < tableCount; i++)
        {
            var (_, offset, length) = tables[i];
            Array.Copy(data, offset, result, cursor, length);
            int entry = 12 + i * 16;
            result[entry + 8] = (byte)(cursor >> 24);
            result[entry + 9] = (byte)(cursor >> 16);
            result[entry + 10] = (byte)(cursor >> 8);
            result[entry + 11] = (byte)cursor;
            cursor += (length + 3) & ~3;
        }
        return result;
    }

    public static CharMap? Map(string path)
    {
        byte[]? font = LoadFace(path);
        if (font == null) return null;
        int tableCount = U16(font, 4);
        int cmap = -1;
        for (int i = 0; i < tableCount; i++)
        {
            int entry = 12 + i * 16;
            if (Encoding.ASCII.GetString(font, entry, 4) == "cmap") cmap = (int)U32(font, entry + 8);
        }
        if (cmap < 0) return null;

        int best = -1, bestFormat = 0;
        int subtables = U16(font, cmap + 2);
        for (int i = 0; i < subtables; i++)
        {
            int record = cmap + 4 + i * 8;
            int platform = U16(font, record), encoding = U16(font, record + 2);
            int offset = cmap + (int)U32(font, record + 4);
            int format = U16(font, offset);
            bool unicode = platform == 0 || (platform == 3 && encoding is 1 or 10);
            if (!unicode || format is not (4 or 12)) continue;
            if (format > bestFormat) { best = offset; bestFormat = format; }
        }
        if (best < 0) return null;

        var ranges = new List<(int, int)>();
        if (bestFormat == 12)
        {
            int groups = (int)U32(font, best + 12);
            for (int g = 0; g < groups; g++)
                ranges.Add(((int)U32(font, best + 16 + g * 12), (int)U32(font, best + 20 + g * 12)));
        }
        else
        {
            int segments = U16(font, best + 6) / 2;
            for (int s = 0; s < segments; s++)
            {
                int end = U16(font, best + 14 + s * 2);
                int start = U16(font, best + 16 + segments * 2 + s * 2);
                if (start != 0xFFFF) ranges.Add((start, end));
            }
        }
        return new CharMap(ranges);
    }
}
