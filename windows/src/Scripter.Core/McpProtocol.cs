using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Scripter.Core;

// AI assistants reach Scripter through the Model Context Protocol. The assistant starts this same program with `--mcp`,
// and that copy, which shows no window, speaks the protocol with it over standard input and output. What the assistant asks
// for is passed on to the running app through a named pipe that only this user can open, and that exists only while the
// setting is on. The texts are in English, and the same as in the macOS app: assistants read them, not the user.

/// <summary>What a tool gives back to the assistant.</summary>
public sealed record McpReply(string Text, bool IsError = false)
{
    public byte[]? Png { get; init; }

    public static McpReply Failure(string text) => new(text, true);

    /// <summary>In the protocol's form, which also travels through the pipe.</summary>
    public JsonObject Json
    {
        get
        {
            var content = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = Text });
            if (Png != null) content.Add((JsonNode)new JsonObject { ["type"] = "image", ["mimeType"] = "image/png", ["data"] = System.Convert.ToBase64String(Png) });
            return new JsonObject { ["content"] = content, ["isError"] = IsError };
        }
    }
}

/// <summary>The protocol's messages, one JSON object to a line. Knows nothing of the app: tool calls go to the given function.</summary>
public static class McpProtocol
{
    /// <summary>What the assistant starts the program with.</summary>
    public const string Argument = "--mcp";

    public static readonly string[] Versions = ["2025-06-18", "2025-03-26", "2024-11-05"];

    public const string Instructions =
        "Scripter is a screenwriting app. Its screenplays are plain text in the Fountain format: scene headings such as INT. HOUSE - "
        + "DAY, character names in capitals with their dialogue on the next line, a blank line between elements. These tools work on "
        + "the screenplays the user has open. Every change shows up in the user's window at once and can be undone there. An edit "
        + "may renumber the scenes: its answer says how. Before larger changes, save a snapshot with create_snapshot. Write in the language of the screenplay.";

    private static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static JsonObject Text(string description) => new() { ["type"] = "string", ["description"] = description };

    private static JsonObject Scene => Text("The scene's number as in get_outline, such as 3 or 12A.");

    private static JsonObject Tool(string name, string title, string description, JsonObject? properties = null, string[]? required = null,
        bool changes = false, bool replacesAll = false)
    {
        properties ??= [];
        if (name != "list_screenplays")
            properties["screenplay"] = Text("Which one: its id or name from list_screenplays. Without it, the frontmost one.");
        return new JsonObject
        {
            ["name"] = name,
            ["title"] = title,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = new JsonArray((required ?? []).Select(r => (JsonNode)JsonValue.Create(r)).ToArray()),
                ["additionalProperties"] = false,
            },
            ["annotations"] = new JsonObject { ["readOnlyHint"] = !changes, ["destructiveHint"] = replacesAll, ["openWorldHint"] = false },
        };
    }

    public static readonly IReadOnlyList<JsonObject> Tools =
    [
        Tool("list_screenplays", "List open screenplays", "The screenplays open in Scripter, the frontmost one first, with their length."),
        Tool("get_outline", "Get the outline", "The scenes with their numbers, headings and synopses, the characters with how much they speak, and the notes."),
        Tool("read_screenplay", "Read a screenplay", "The text in Fountain format: all of it, or one scene.", new() { ["scene"] = Scene }),
        Tool("edit_screenplay", "Edit a screenplay", "Replaces a passage. old_text has to be in the text exactly once, line breaks included: "
            + "take in more of what is around it if it is not unique. An empty new_text deletes the passage.",
            new() { ["old_text"] = Text("The passage as it stands now."), ["new_text"] = Text("What goes in its place, in Fountain format.") },
            ["old_text", "new_text"], changes: true),
        Tool("insert_text", "Insert text", "Adds text as paragraphs of its own, at the end of the screenplay or after a scene.",
            new() { ["text"] = Text("The new text in Fountain format."), ["after_scene"] = Scene }, ["text"], changes: true),
        Tool("undo_last_edit", "Undo your last edit", "Takes back the last edit made through these tools, and called again, the one before it. "
            + "Only edits by edit_screenplay, insert_text and restore_snapshot, never the user's own: if the user has changed the text since, nothing is undone.",
            changes: true),
        Tool("create_snapshot", "Save a snapshot", "Keeps the screenplay as it is now among its versions, where the user can restore it from.",
            new() { ["name"] = Text("A short name for this version.") }, changes: true),
        Tool("list_snapshots", "List the versions", "The saved versions of the screenplay, the newest first: id, name, when it was saved, and its length."),
        Tool("restore_snapshot", "Restore a version", "Replaces the whole text of the screenplay with a saved version, and with it everything the user has "
            + "written since. Use it only when the user asks for it. If no version has the present text yet, it is saved as one first.",
            new() { ["snapshot"] = Text("Which version: its id or name from list_snapshots.") }, ["snapshot"], changes: true, replacesAll: true),
        Tool("preview_page", "Preview a page", "A picture of a page as it will be printed.",
            new()
            {
                ["page"] = new JsonObject
                {
                    ["type"] = "integer", ["minimum"] = 1, ["description"] = "Counted from the first sheet, the title page included. Without it, the first one.",
                },
            }),
    ];

    /// <summary>The answer to a message, or null for one that needs none.</summary>
    public static string? Answer(string line, string version, Func<string, JsonElement, JsonObject> call)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return Failure(null, -32700, "Parse error");
        }
        using (document)
        {
            var message = document.RootElement;
            if (!IsSound(message)) return Failure(null, -32700, "Parse error");
            if (message.ValueKind != JsonValueKind.Object || String(message, "method") is not { } method)
            {
                // An answer to something asked of the client: nothing is ever asked, so nothing waits for it.
                if (message.ValueKind == JsonValueKind.Object && (message.TryGetProperty("result", out _) || message.TryGetProperty("error", out _))) return null;
                return Failure(null, -32600, "Invalid request");
            }
            // Without an id it is a notification.
            if (!message.TryGetProperty("id", out var id) || id.ValueKind == JsonValueKind.Null) return null;
            message.TryGetProperty("params", out var parameters);
            switch (method)
            {
                case "initialize":
                    string asked = String(parameters, "protocolVersion") ?? "";
                    return Success(id, new JsonObject
                    {
                        ["protocolVersion"] = Versions.Contains(asked) ? asked : Versions[0],
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                        ["serverInfo"] = new JsonObject { ["name"] = "scripter", ["title"] = "Scripter", ["version"] = version },
                        ["instructions"] = Instructions,
                    });
                case "ping":
                    return Success(id, []);
                case "tools/list":
                    return Success(id, new JsonObject { ["tools"] = new JsonArray(Tools.Select(t => t.DeepClone()).ToArray()) });
                case "tools/call":
                    if (String(parameters, "name") is not { } name || Tools.All(t => (string?)t["name"] != name)) return Failure(id, -32602, "Unknown tool");
                    parameters.TryGetProperty("arguments", out var arguments);
                    return Success(id, call(name, arguments));
                default:
                    return Failure(id, -32601, "Method not found");
            }
        }
    }

    private static string Success(JsonElement id, JsonObject result) =>
        Encoded(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = JsonNode.Parse(id.GetRawText()), ["result"] = result });

    private static string Failure(JsonElement? id, int code, string message) => Encoded(new JsonObject
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id is { } known ? JsonNode.Parse(known.GetRawText()) : null,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    });

    /// <summary>On one line: line breaks are only inside strings, as \n.</summary>
    public static string Encoded(JsonNode node) => node.ToJsonString(Plain);

    /// <summary>What goes from the `--mcp` copy to the app.</summary>
    public static string Request(string tool, JsonElement arguments) => Encoded(new JsonObject
    {
        ["tool"] = tool,
        ["arguments"] = arguments.ValueKind == JsonValueKind.Object ? JsonNode.Parse(arguments.GetRawText()) : new JsonObject(),
    });

    /// <summary>Half of a surrogate pair can be written in JSON as an escape, but it is no text.</summary>
    private static bool IsSound(JsonElement element)
    {
        try
        {
            return element.ValueKind switch
            {
                JsonValueKind.String => element.GetString() != null,
                JsonValueKind.Object => element.EnumerateObject().All(p => p.Name != null && IsSound(p.Value)),
                JsonValueKind.Array => element.EnumerateArray().All(IsSound),
                _ => true,
            };
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static JsonElement? Property(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) ? value : null;

    private static string? String(JsonElement element, string key) =>
        Property(element, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    /// <summary>A tool's argument as text. A scene number may come as a number.</summary>
    public static string? TextArgument(JsonElement arguments, string key) => Property(arguments, key) switch
    {
        { ValueKind: JsonValueKind.String } text => text.GetString(),
        { ValueKind: JsonValueKind.Number } number => number.TryGetInt64(out long whole) ? whole.ToString(CultureInfo.InvariantCulture)
            : number.GetDouble().ToString("0.##########", CultureInfo.InvariantCulture),
        _ => null,
    };

    public static int? NumberArgument(JsonElement arguments, string key) =>
        TextArgument(arguments, key) is { } text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            ? (int)Math.Clamp(number, int.MinValue, int.MaxValue) : null;

    /// <summary>What goes into the assistant's list of servers.</summary>
    public static string Configuration(string program) =>
        $"\"scripter\": {{\n  \"command\": {JsonSerializer.Serialize(program, Plain)},\n  \"args\": [\"{Argument}\"]\n}}";
}
