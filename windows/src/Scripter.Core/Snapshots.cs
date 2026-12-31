using System.Buffers;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Scripter.Core;

public sealed class ScriptSnapshot : IEquatable<ScriptSnapshot>
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string Name { get; set; }
    /// <summary>Whole seconds: the file format has no room for more, and the macOS app rejects fractions.</summary>
    public DateTimeOffset Date { get; init; }
    public string Text { get; init; }

    public ScriptSnapshot(string name, string text, DateTimeOffset? date = null)
    {
        Name = name;
        Text = text;
        var when = date ?? DateTimeOffset.UtcNow;
        Date = DateTimeOffset.FromUnixTimeSeconds(when.ToUnixTimeSeconds());
    }

    public int WordCount => FountainParser.Parse(Text).WordCount;

    public bool Equals(ScriptSnapshot? other) =>
        other != null && Id == other.Id && Name == other.Name && Date == other.Date && Text == other.Text;
    public override bool Equals(object? obj) => Equals(obj as ScriptSnapshot);
    public override int GetHashCode() => Id.GetHashCode();
}

/// <summary>Keeps snapshots inside the .fountain file as boneyard blocks after the script, which other
/// Fountain programs skip as comments. The payload is base64, so it can never contain the `*/`
/// that would end the block, whatever the script has in it.
///
/// The bytes must stay readable by the macOS app, whose format is:
/// `/* scripter:snapshot\n` + base64 (76 columns, LF) + `\n*/`, the base64 being raw DEFLATE (what Apple
/// calls zlib: RFC 1951, no header) of the JSON {"id": UPPERCASE-UUID, "name", "date": ISO-8601 in
/// whole seconds with Z, "text"}. Foundation's date decoder refuses fractional seconds.</summary>
public static class SnapshotArchive
{
    private const string Marker = "scripter:snapshot";
    private static readonly Regex BlockRegex = new(@"\n{0,2}/\* scripter:snapshot\s+([A-Za-z0-9+/=\s]+?)\s*\*/", RegexOptions.CultureInvariant);

    /// <summary>A block that fails to decode stays in the text, where it is visible instead of lost.</summary>
    public static (string Body, List<ScriptSnapshot> Snapshots) Split(string file)
    {
        var snapshots = new List<ScriptSnapshot>();
        if (!file.Contains(Marker, StringComparison.Ordinal)) return (file, snapshots);
        string body = file;
        var matches = BlockRegex.Matches(file);
        for (int m = matches.Count - 1; m >= 0; m--)
        {
            var match = matches[m];
            var snapshot = Decode(match.Groups[1].Value);
            if (snapshot == null) continue;
            int matchEnd = match.Index + match.Length;
            // Other editors may add a final newline after the last block.
            bool tailIsBlank = string.IsNullOrWhiteSpace(body[matchEnd..]);
            int end = snapshots.Count == 0 && tailIsBlank ? body.Length : matchEnd;
            body = body.Remove(match.Index, end - match.Index);
            snapshots.Insert(0, snapshot);
        }
        return (body, snapshots);
    }

    public static string Join(string body, IEnumerable<ScriptSnapshot> snapshots)
    {
        var blocks = snapshots.Select(Encode).ToList();
        return blocks.Count == 0 ? body : body + "\n\n" + string.Join("\n\n", blocks);
    }

    /// <summary>Half of a surrogate pair, which a text should never have in it, must not make the file impossible to save.</summary>
    internal static string Repaired(string text) => Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(text));

    /// <summary>Whether a version would come back from the file as it is now.</summary>
    public static bool CanKeep(ScriptSnapshot snapshot) =>
        Split(Join("", [snapshot])).Snapshots is [var kept] && kept.Id == snapshot.Id && kept.Name == snapshot.Name && kept.Text == snapshot.Text;

    private static string Encode(ScriptSnapshot snapshot)
    {
        var json = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(json, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("id", snapshot.Id.ToString("D").ToUpperInvariant());
            writer.WriteString("name", Repaired(snapshot.Name));
            writer.WriteString("date", snapshot.Date.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
            writer.WriteString("text", Repaired(snapshot.Text));
            writer.WriteEndObject();
        }

        using var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(json.WrittenSpan);
        return $"/* {Marker}\n{Base64Lines(packed.ToArray())}\n*/";
    }

    private static string Base64Lines(byte[] data)
    {
        string flat = System.Convert.ToBase64String(data);
        var lines = new StringBuilder(flat.Length + flat.Length / 76 + 1);
        for (int i = 0; i < flat.Length; i += 76)
        {
            if (i > 0) lines.Append('\n');
            lines.Append(flat, i, Math.Min(76, flat.Length - i));
        }
        return lines.ToString();
    }

    private static ScriptSnapshot? Decode(string base64)
    {
        byte[] packed;
        try
        {
            var clean = new StringBuilder(base64.Length);
            foreach (char c in base64)
                if (!char.IsWhiteSpace(c)) clean.Append(c);
            packed = System.Convert.FromBase64String(clean.ToString());
        }
        catch (FormatException)
        {
            return null;
        }

        byte[]? json = Inflate(packed, zlibWrapped: false) ?? Inflate(packed, zlibWrapped: true);
        if (json == null) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return new ScriptSnapshot(root.GetProperty("name").GetString()!, root.GetProperty("text").GetString()!,
                DateTimeOffset.Parse(root.GetProperty("date").GetString()!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind))
            {
                Id = Guid.Parse(root.GetProperty("id").GetString()!),
            };
        }
        catch (Exception e) when (e is JsonException or FormatException or KeyNotFoundException or InvalidOperationException or ArgumentNullException)
        {
            return null;
        }
    }

    private static byte[]? Inflate(byte[] packed, bool zlibWrapped)
    {
        try
        {
            using var input = new MemoryStream(packed);
            using Stream inflate = zlibWrapped ? new ZLibStream(input, CompressionMode.Decompress) : new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            inflate.CopyTo(output);
            return output.Length == 0 ? null : output.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}

public sealed class SnapshotLibrary
{
    public ObservableCollection<ScriptSnapshot> Items { get; }

    public SnapshotLibrary(IEnumerable<ScriptSnapshot>? items = null) => Items = new(items ?? []);

    /// <summary>Newest first in the list; the file keeps them in the same order.</summary>
    public ScriptSnapshot Add(string name, string text)
    {
        var snapshot = new ScriptSnapshot(name, text);
        Items.Insert(0, snapshot);
        return snapshot;
    }

    public void Rename(Guid id, string name)
    {
        int index = Items.ToList().FindIndex(s => s.Id == id);
        if (index < 0) return;
        Items[index].Name = name;
        // Replacing the entry is what tells a bound list the row changed.
        Items[index] = Items[index];
    }

    public void Delete(Guid id)
    {
        var item = Items.FirstOrDefault(s => s.Id == id);
        if (item != null) Items.Remove(item);
    }

    /// <summary>One with exactly this text, character by character: an accent written in another way is another text.</summary>
    public ScriptSnapshot? VersionWith(string text) => Items.FirstOrDefault(s => s.Text == text);

    /// <summary>Not one that is there already, as after deleting an earlier one.</summary>
    public string NextDefaultName => Enumerable.Range(Items.Count + 1, Items.Count + 1).Select(n => Strings.Format("%d. változat", n))
        .First(name => Items.All(s => s.Name != name));
}

/// <summary>Reading and writing the .fountain and .txt files.</summary>
public static class ScreenplayFile
{
    static ScreenplayFile() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UTF8Encoding LenientUtf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>UTF-8 first, then the Central European encoding older Hungarian text files tend to use. UTF-16, which
    /// some Windows programs save text in, is known by the mark it starts with.</summary>
    public static string Decode(byte[] data)
    {
        string decoded;
        if (data is [0xFF, 0xFE, ..]) decoded = Encoding.Unicode.GetString(data);
        else if (data is [0xFE, 0xFF, ..]) decoded = Encoding.BigEndianUnicode.GetString(data);
        else try
        {
            decoded = StrictUtf8.GetString(data);
        }
        catch (DecoderFallbackException)
        {
            decoded = Encoding.GetEncoding(1250).GetString(data);
        }
        string text = Clean(decoded);
        return text.StartsWith('﻿') ? text[1..] : text;
    }

    /// <summary>The text with one kind of line end, and without control characters: they print nothing, and the text box
    /// breaks lines at some of them and drops everything after a NUL.</summary>
    public static string Clean(string text)
    {
        static bool IsLineEnd(char c) => c is '\v' or '\f' or (char)0x85 or (char)0x2028 or (char)0x2029;
        static bool IsDropped(char c) => c < ' ' && c is not ('\n' or '\t');
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (!text.Any(c => IsLineEnd(c) || IsDropped(c))) return text;
        return string.Concat(text.Select(c => IsLineEnd(c) ? '\n' : c).Where(c => !IsDropped(c)));
    }

    /// <summary>UTF-8 without BOM and with LF, as on macOS, so a file stays the same on both systems.</summary>
    public static byte[] Encode(string body, IEnumerable<ScriptSnapshot> snapshots) =>
        LenientUtf8.GetBytes(SnapshotArchive.Join(body, snapshots));

    /// <summary>Final Draft has no place for snapshots, notes or sections: saving as `.fdx` leaves them out.</summary>
    public static bool IsFinalDraftPath(string path) => Path.GetExtension(path).Equals(".fdx", StringComparison.OrdinalIgnoreCase);

    /// <summary>A Final Draft file is known by its content, whatever its name is. Throws an InvalidDataException when it
    /// is damaged.</summary>
    public static (string Body, List<ScriptSnapshot> Snapshots) Read(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        return FinalDraftImporter.IsFinalDraft(data) ? (FinalDraftImporter.Fountain(data), []) : SnapshotArchive.Split(Decode(data));
    }

    /// <summary>The format follows the file's extension: a `.fdx` never gets Fountain text. Goes through a temporary file, so a failed write cannot damage the existing one.</summary>
    public static void Write(string path, string body, IEnumerable<ScriptSnapshot> snapshots)
    {
        byte[] data = IsFinalDraftPath(path) ? LenientUtf8.GetBytes(FinalDraftExporter.Fdx(body)) : Encode(body, snapshots);
        string temp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllBytes(temp, data);
            if (File.Exists(path)) File.Replace(temp, path, null, ignoreMetadataErrors: true);
            else File.Move(temp, path);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    /// <summary>What a preview shows for a file: the script without its stored snapshots, laid out for print.</summary>
    public static byte[] PreviewPdf(byte[] fileData, PageFormat format)
    {
        string body = FinalDraftImporter.IsFinalDraft(fileData)
            ? FinalDraftImporter.Fountain(fileData)
            : SnapshotArchive.Split(Decode(fileData)).Body;
        string title = TitlePage.Parse(body).Title.Replace('\n', ' ');
        return PdfRenderer.Render(FountainParser.Parse(body), format, title);
    }
}
