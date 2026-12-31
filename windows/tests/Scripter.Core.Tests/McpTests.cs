using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Scripter.Core;
using UglyToad.PdfPig;
using Xunit;

namespace Scripter.Core.Tests;

/// <summary>The protocol and the tools' work on the text. The same cases as the Mac's MCPTests, with the same texts expected.</summary>
public class McpTests
{
    private static JsonObject? Ask(string line, Func<string, JsonElement, JsonObject>? call = null)
    {
        string? answer = McpProtocol.Answer(line, "1.0", call ?? ((_, _) => new McpReply("ok").Json));
        if (answer == null) return null;
        Assert.DoesNotContain("\n", answer);
        return JsonNode.Parse(answer)!.AsObject();
    }

    [Fact]
    public void IntroducesItself()
    {
        var known = Ask("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05"}}""")!["result"]!;
        Assert.Equal("2024-11-05", (string?)known["protocolVersion"]);
        Assert.NotNull(known["capabilities"]!["tools"]);
        var unknown = Ask("""{"jsonrpc":"2.0","id":"a","method":"initialize","params":{"protocolVersion":"1999-01-01"}}""")!;
        Assert.Equal(McpProtocol.Versions[0], (string?)unknown["result"]!["protocolVersion"]);
        Assert.Equal("a", (string?)unknown["id"]);
        Assert.Null(Ask("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        Assert.NotNull(Ask("""{"jsonrpc":"2.0","id":2,"method":"ping"}""")!["result"]);
    }

    [Fact]
    public void PassesToolCallsOn()
    {
        var tools = Ask("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""")!["result"]!["tools"]!.AsArray();
        Assert.Equal(10, tools.Count);
        string seen = "";
        var answer = Ask("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"read_screenplay","arguments":{"scene":"3"}}}""", (name, arguments) =>
        {
            seen = name + McpProtocol.TextArgument(arguments, "scene");
            return new McpReply("a\nb").Json;
        });
        Assert.Equal("read_screenplay3", seen);
        Assert.Equal("a\nb", (string?)answer!["result"]!["content"]![0]!["text"]);
        // Without arguments, and with a scene's number as a number.
        Ask("""{"id":3,"method":"tools/call","params":{"name":"get_outline"}}""", (_, arguments) => new McpReply(McpProtocol.TextArgument(arguments, "scene") ?? "none").Json);
        Ask("""{"id":3,"method":"tools/call","params":{"name":"read_screenplay","arguments":{"scene":3}}}""", (_, arguments) =>
        {
            Assert.Equal("3", McpProtocol.TextArgument(arguments, "scene"));
            return new McpReply("").Json;
        });
    }

    [Theory]
    [InlineData("nem json", -32700)]
    [InlineData("""{"id":1,"method":"ping","params":"\ud800"}""", -32700)]
    [InlineData("[1]", -32600)]
    [InlineData("""{"id":1,"method":"resources/list"}""", -32601)]
    [InlineData("""{"id":1,"method":"tools/call","params":{"name":"delete_all"}}""", -32602)]
    [InlineData("""{"id":1,"method":"tools/call"}""", -32602)]
    public void RefusesWhatItDoesNotKnow(string line, int code) => Assert.Equal(code, (int?)Ask(line)!["error"]!["code"]);

    [Fact]
    public void AnswersToNothingAskedAreLeft() => Assert.Null(Ask("""{"id":1,"result":{}}"""));

    private const string Source = "BELSŐ. A\n\nAnna ül.\n\nKÜLSŐ. B #7A#\n\nAnna áll.\n\nBELSŐ. C\n\nVége.\n";

    [Fact]
    public void FindsScenes()
    {
        Assert.Equal("KÜLSŐ. B #7A#\n\nAnna áll.", McpText.Passage(Source, "7a"));
        Assert.Equal("BELSŐ. C\n\nVége.", McpText.Passage(Source, "3"));
        Assert.Equal(Source, McpText.Passage(Source, null));
        Assert.Throws<McpText.Failure>(() => McpText.Passage(Source, "9"));
        Assert.Throws<McpText.Failure>(() => McpText.Passage("", "1"));
    }

    [Fact]
    public void ReplacesOnlyWhatIsUnique()
    {
        Assert.Contains("Anna fekszik.\nCsend.\n\nKÜLSŐ", McpText.Replacing("Anna ül.", "Anna fekszik.\r\nCsend.", Source).Text);
        Assert.EndsWith("BELSŐ. C\n", McpText.Replacing("\n\nVége.", "", Source).Text);
        foreach (string text in new[] { "Anna", "anna ül.", "", "nincs" }) Assert.Throws<McpText.Failure>(() => McpText.Replacing(text, "x", Source));
    }

    [Fact]
    public void InsertsWithBlankLines()
    {
        Assert.StartsWith("BELSŐ. A\n\nAnna ül.\n\nUtána.\n\nKÜLSŐ. B", McpText.Inserting("\nUtána.\n", Source, "1").Text);
        Assert.EndsWith("Vége.\n\nUtána.\n", McpText.Inserting("Utána.", Source, null).Text);
        Assert.Equal("Első.", McpText.Inserting("Első.", "", null).Text);
        Assert.Throws<McpText.Failure>(() => McpText.Inserting(" \n", Source, null));
    }

    [Fact]
    public void OutlineListsScenesAndCharacters()
    {
        string outline = McpText.Outline("BELSŐ. A\n\n= Kezdet\n\nANNA\nSzia, Bence.\n\n[[Rövidíteni]]");
        Assert.Contains("1. BELSŐ. A = Kezdet", outline);
        Assert.Contains("ANNA: 1 scene, 1 speech, 2 words", outline);
        Assert.Contains("- Rövidíteni", outline);
    }

    [Fact]
    public void OneIsSingular()
    {
        Assert.Contains("TÍMEA: 1 scene, 1 speech, 1 word", McpText.Outline("BELSŐ. A\n\nTÍMEA\nSzia.").Split('\n'));
        Assert.Contains("TÍMEA: 2 scenes, 2 speeches, 2 words", McpText.Outline("BELSŐ. A\n\nTÍMEA\nSzia.\n\nBELSŐ. B\n\nTÍMEA\nSzia.").Split('\n'));
        Assert.Equal("0 scenes, 0 words", McpText.Length(""));
        Assert.Equal("0 scenes, 1 word", McpText.Length("Csend."));
        Assert.StartsWith("1 scene, ", McpText.Length("BELSŐ. A\n\nAnna ül."));
        Assert.StartsWith("3 scenes, ", McpText.Length(Source));
        Assert.Equal(["0 words", "1 word", "2 words", "11 words"], new[] { 0, 1, 2, 11 }.Select(n => McpText.Counted(n, "word")));
    }

    // MARK: Several open screenplays

    private static readonly (string Id, string Name)[] Open = [("script3", "Névtelen"), ("script1", "Őrség"), ("script2", "Névtelen"), ("script4", "script1")];

    private static string Chosen(string? wanted) => McpText.Choose(Open, wanted, d => d.Id, d => d.Name).Id;

    [Fact]
    public void ChoosesTheScreenplay()
    {
        // The frontmost one is the first.
        Assert.Equal("script3", Chosen(null));
        Assert.Equal("script2", Chosen("script2"));
        Assert.Equal("script1", Chosen("Őrség"));
        Assert.Equal("script1", Chosen("ŐRSÉG"));
        // An id goes before a name that looks like one.
        Assert.Equal("script1", Chosen("script1"));
    }

    [Fact]
    public void NeverGuessesBetweenScreenplaysOfTheSameName()
    {
        Assert.Equal("Several open screenplays have this name. Use the id from list_screenplays.", Assert.Throws<McpText.Failure>(() => Chosen("Névtelen")).Message);
        Assert.Equal("No open screenplay is called Nincs. list_screenplays lists them.", Assert.Throws<McpText.Failure>(() => Chosen("Nincs")).Message);
        Assert.Throws<McpText.Failure>(() => Chosen(""));
        Assert.Equal("No screenplay is open in Scripter. Ask the user to open one.",
            Assert.Throws<McpText.Failure>(() => McpText.Choose(Array.Empty<string>(), null, d => d, d => d)).Message);
    }

    // MARK: Pages

    /// <summary>preview_page counts the sheets of the PDF, so those have to be all there, the title page as the first.</summary>
    [Fact]
    public void TheTitlePageIsTheFirstSheetAndTheLastOneIsThere()
    {
        string scenes = string.Join("\n\n", Enumerable.Range(1, 120).Select(n => $"BELSŐ. SZOBA {n} - NAP\n\nAnna leül, és hosszan néz ki az ablakon.\n\nANNA\nMondat {n}."));
        const string title = "Title: Őrtűz\nAuthor: Valaki\n\n";
        using var with = PdfDocument.Open(PdfRenderer.Render(FountainParser.Parse(title + scenes + "\n\nZárókép."), PageFormat.A4, "Őrtűz"));
        using var without = PdfDocument.Open(PdfRenderer.Render(FountainParser.Parse(scenes + "\n\nZárókép."), PageFormat.A4, "Őrtűz"));
        Assert.True(without.NumberOfPages > 10);
        Assert.Equal(without.NumberOfPages + 1, with.NumberOfPages);
        static string TextOn(PdfDocument document, int page) => string.Concat(document.GetPage(page).Text.Where(c => !char.IsWhiteSpace(c)));
        Assert.Contains("Valaki", TextOn(with, 1));
        Assert.DoesNotContain("SZOBA", TextOn(with, 1));
        Assert.Contains("SZOBA1-NAP", TextOn(with, 2));
        Assert.Contains("Zárókép.", TextOn(with, with.NumberOfPages));
    }

    [Fact]
    public void TheAssistantGetsAValidConfiguration()
    {
        const string program = @"C:\Program Files\Őr ""b""\Scripter.exe";
        string text = McpProtocol.Configuration(program);
        Assert.Contains(@"C:\\Program Files\\Őr", text);
        var server = JsonNode.Parse("{" + text + "}")!["scripter"]!;
        Assert.Equal(program, (string?)server["command"]);
        Assert.Equal("--mcp", (string?)server["args"]!.AsArray().Single());
    }

    // MARK: The pipe

    private static string PipeName => "scripter-test-" + Guid.NewGuid().ToString("N");

    private static List<JsonNode> Talk(string pipe, Func<bool> isEnabled, params string[] lines)
    {
        var output = new MemoryStream();
        McpBridge.Run(new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n")), output, "1.0", pipe, isEnabled);
        byte[] bytes = output.ToArray();
        Assert.NotEqual(0xEF, bytes.FirstOrDefault());
        Assert.DoesNotContain((byte)'\r', bytes);
        return Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)!).ToList();
    }

    private static string Call(int id, string text) => new JsonObject
    {
        ["id"] = id, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "insert_text", ["arguments"] = new JsonObject { ["text"] = text } },
    }.ToJsonString();

    private static string? TextOf(JsonNode answer) => (string?)answer["result"]!["content"]![0]!["text"];

    [Fact]
    public void CallsCrossThePipe()
    {
        string name = PipeName;
        // Longer than a single read takes.
        string big = string.Concat(Enumerable.Repeat("árvíztűrő ", 40_000));
        using var listener = new McpListener(name, line =>
        {
            var request = JsonDocument.Parse(line).RootElement;
            Assert.Equal("insert_text", request.GetProperty("tool").GetString());
            return Task.FromResult<string?>(McpProtocol.Encoded(new McpReply("got " + McpProtocol.TextArgument(request.GetProperty("arguments"), "text")).Json));
        });
        var answers = Talk(name, () => true, Call(1, big), "", Call(2, "ő"), Call(3, "ű"));
        Assert.Equal(["got " + big, "got ő", "got ű"], answers.Select(TextOf));
        Assert.Equal([1, 2, 3], answers.Select(a => (int)a["id"]!));
    }

    [Fact]
    public void SaysWhyThereIsNoAnswer()
    {
        string name = PipeName;
        bool enabled = false;
        Assert.StartsWith("Assistants are not allowed to use Scripter.", TextOf(Talk(name, () => enabled, Call(1, "a")).Single()));
        enabled = true;
        var answer = Talk(name, () => enabled, Call(1, "a")).Single();
        Assert.Equal("Scripter is not running. Ask the user to open it.", TextOf(answer));
        Assert.True((bool)answer["result"]!["isError"]!);
        // Turned off after the connection was made: the app gives no answer.
        using (new McpListener(name, _ => Task.FromResult<string?>(null)))
            Assert.Equal("Scripter did not answer.", TextOf(Talk(name, () => enabled, Call(1, "a")).Single()));
        Thread.Sleep(100);
        Assert.StartsWith("Scripter is not running.", TextOf(Talk(name, () => enabled, Call(1, "a")).Single()));
    }
}
