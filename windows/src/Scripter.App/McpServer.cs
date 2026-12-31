using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Principal;
using System.Text.Json;
using Scripter.Core;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace Scripter.App;

/// <summary>The app's end of the pipe to the AI assistants, there only while the setting is on.</summary>
internal static class McpServer
{
    private static McpListener? listener;

    /// <summary>One for each user of the computer: the names of pipes are common to all.</summary>
    public static string PipeName
    {
        get
        {
            using var user = WindowsIdentity.GetCurrent();
#if DEBUG
            // A development build must not answer in place of the installed app.
            const string app = "local.scripter.Scripter-Debug";
#else
            const string app = "local.scripter.Scripter";
#endif
            return $"{app}.{user.User?.Value}.mcp";
        }
    }

    public static void ApplySetting()
    {
        if (AppSettings.Current.McpEnabled)
        {
            listener ??= new McpListener(PipeName, AnswerAsync);
        }
        else
        {
            listener?.Dispose();
            listener = null;
        }
    }

    /// <summary>The work itself is done on the windows' thread, like everything else that touches a script.</summary>
    private static Task<string?> AnswerAsync(string line)
    {
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool queued = App.Queue?.TryEnqueue(async () =>
        {
            string? answer = null;
            try
            {
                // It may have been turned off since the connection was made.
                if (AppSettings.Current.McpEnabled)
                {
                    using var request = JsonDocument.Parse(line);
                    request.RootElement.TryGetProperty("arguments", out var arguments);
                    var reply = await McpTools.CallAsync(request.RootElement.GetProperty("tool").GetString() ?? "", arguments);
                    answer = McpProtocol.Encoded(reply.Json);
                }
            }
            catch (Exception e)
            {
                App.WriteCrashLog(e.ToString());
            }
            done.TrySetResult(answer);
        }) == true;
        if (!queued) done.TrySetResult(null);
        return done.Task;
    }
}

/// <summary>The assistants' tools in the running app, on the open screenplays.</summary>
internal static class McpTools
{
    public static async Task<McpReply> CallAsync(string name, JsonElement arguments)
    {
        string? Text(string key) => McpProtocol.TextArgument(arguments, key);
        var open = App.OpenScripts;
        // What was typed last may not have been taken over from the text box yet.
        foreach (var each in open) each.EditorView.SyncFromDocument();
        if (name == "list_screenplays")
        {
            if (open.Count == 0) return new McpReply("No screenplay is open in Scripter.");
            return new McpReply(string.Join("\n", open.Select(each => $"{each.Id}: {each.DisplayName} ({McpText.Length(each.EditorView.Text)})")));
        }
        try
        {
            var script = McpText.Choose(open, Text("screenplay"), d => d.Id, d => d.DisplayName);
            var editor = script.EditorView;
            switch (name)
            {
                case "get_outline":
                    return new McpReply(McpText.Outline(editor.Text));
                case "read_screenplay":
                    string text = McpText.Passage(editor.Text, Text("scene"));
                    return new McpReply(text.Length == 0 ? "The screenplay is empty." : text);
                case "edit_screenplay":
                    if (Text("old_text") is not { } old || Text("new_text") is not { } fresh) return McpReply.Failure("old_text and new_text are needed.");
                    return Finish(script, AssistantEdits.Apply(McpText.Replacing(old, fresh, editor.Text), editor));
                case "insert_text":
                    if (Text("text") is not { } added) return McpReply.Failure("text is needed.");
                    return Finish(script, AssistantEdits.Apply(McpText.Inserting(added, editor.Text, Text("after_scene")), editor));
                case "undo_last_edit":
                    return Finish(script, AssistantEdits.UndoLast(editor));
                case "create_snapshot":
                    string given = Text("name")?.Trim() ?? "";
                    var snapshot = script.Library.Add(given.Length == 0 ? script.Library.NextDefaultName : given, editor.Text);
                    script.MarkSnapshotsChanged();
                    return new McpReply($"Saved as {snapshot.Name}.");
                case "list_snapshots":
                    return new McpReply(McpText.List(script.Library.Items));
                case "restore_snapshot":
                    if (Text("snapshot") is not { } version) return McpReply.Failure("snapshot is needed.");
                    int kept = script.Library.Items.Count;
                    var reply = Finish(script, AssistantEdits.Restore(McpText.Snapshot(version, script.Library.Items), editor, script.Library));
                    if (script.Library.Items.Count != kept) script.MarkSnapshotsChanged();
                    return reply;
                case "preview_page":
                    return await PreviewAsync(script, McpProtocol.NumberArgument(arguments, "page") ?? 1);
                default:
                    return McpReply.Failure("Unknown tool.");
            }
        }
        catch (McpText.Failure failure)
        {
            return McpReply.Failure(failure.Message);
        }
    }

    private static McpReply Finish(ScriptDocumentView script, McpReply reply)
    {
        if (!reply.IsError) script.ShowAssistantEdit();
        return reply;
    }

    private static async Task<McpReply> PreviewAsync(ScriptDocumentView script, int number)
    {
        try
        {
            var document = await PdfImages.OpenAsync(script.MakePdf());
            if (document.PageCount == 0) return McpReply.Failure("There is nothing to print yet.");
            if (number < 1 || number > document.PageCount) return McpReply.Failure($"There is no page {number}: the screenplay has {document.PageCount}.");
            using var page = document.GetPage((uint)number - 1);
            using var output = new InMemoryRandomAccessStream();
            // One and a half pixels to a point, as on the Mac. The size of the page is in the system's units, 96 to an inch.
            const double scale = 1.5 * 72 / 96;
            await page.RenderToStreamAsync(output, new PdfPageRenderOptions
            {
                DestinationWidth = (uint)(page.Size.Width * scale), DestinationHeight = (uint)(page.Size.Height * scale), BackgroundColor = Microsoft.UI.Colors.White,
            });
            var png = new byte[output.Size];
            output.Seek(0);
            await output.ReadAsync(png.AsBuffer(), (uint)png.Length, InputStreamOptions.None);
            return new McpReply($"Page {number} of {document.PageCount}.") { Png = png };
        }
        catch (COMException)
        {
            return McpReply.Failure("The page could not be drawn.");
        }
    }
}
