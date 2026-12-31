using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Scripter.Core.Tests;

public class PdfTests
{
    private const string Script = "Title: Próba\n\nINT. HÁZ - NAP\n\n**Anna** *leül*, _és_ ***ír***. 日本\n\nANNA\nSzia!\n\nBEN ^\nSzia!\n\n===\n\nEXT. UTCA - ÉJ\n\nVége.\n";

    /// <summary>PDFsharp leaves the last four bytes off, and Windows then draws some pages empty.</summary>
    [Fact]
    public void EveryCompressedStreamIsWhole()
    {
        byte[] pdf = PdfRenderer.Render(FountainParser.Parse(Script), PageFormat.A4, "Próba (1) \\ stream");
        string text = Encoding.Latin1.GetString(pdf);
        int streams = 0;
        foreach (Match match in Regex.Matches(text, @"\d+ 0 obj\n<<(?:(?!endobj)[\s\S])*?/Length (\d+)(?:(?!endobj)[\s\S])*?>>\s*?stream\r?\n"))
        {
            if (!match.Value.Contains("/FlateDecode")) continue;
            int start = match.Index + match.Length, length = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.StartsWith("\nendstream", text[(start + length)..(start + length + 10)]);
            using var content = new MemoryStream();
            using (var source = new ZLibStream(new MemoryStream(pdf, start, length), CompressionMode.Decompress)) source.CopyTo(content);
            uint a = 1, b = 0;
            foreach (byte value in content.ToArray())
            {
                a = (a + value) % 65521;
                b = (b + a) % 65521;
            }
            uint sum = (uint)pdf[start + length - 4] << 24 | (uint)pdf[start + length - 3] << 16 | (uint)pdf[start + length - 2] << 8 | pdf[start + length - 1];
            Assert.Equal(b << 16 | a, sum);
            streams++;
        }
        // Three pages and at least the four kinds of Courier.
        Assert.True(streams >= 7, $"{streams} streams");
    }

    [Fact]
    public void TheTableOfObjectsPointsAtThem()
    {
        string text = Encoding.Latin1.GetString(PdfRenderer.Render(FountainParser.Parse(Script), PageFormat.Letter, "Próba"));
        int table = int.Parse(Regex.Match(text, @"startxref\n(\d+)\n%%EOF\s*$").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.StartsWith("xref\n0 ", text[table..]);
        var rows = text[table..text.IndexOf("trailer", table, StringComparison.Ordinal)].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(rows.Length > 10);
        for (int i = 3; i < rows.Length; i++)
        {
            // The rows of this table are exactly twenty bytes, the line end included.
            Assert.Equal(19, rows[i].Length);
            Assert.StartsWith($"{i - 2} 0 obj\n", text[int.Parse(rows[i][..10], CultureInfo.InvariantCulture)..]);
        }
    }

    [Fact]
    public void WhatIsNotLaidOutThatWayStaysAsItWas()
    {
        byte[] other = Encoding.ASCII.GetBytes("%PDF-1.7\nsomething else\nstartxref\n0\n%%EOF\n");
        Assert.Same(other, PdfRepair.CompleteStreams(other));
        Assert.Empty(PdfRepair.CompleteStreams([]));
    }
}
