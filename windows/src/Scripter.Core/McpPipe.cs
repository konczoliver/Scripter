using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Scripter.Core;

/// <summary>The named pipe between the app and its `--mcp` copies, open to this user only. One call goes through a connection:
/// a line of JSON each way.</summary>
public static class McpPipe
{
    private const int LongestMessage = 64 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static async Task<string?> ReadLineAsync(Stream stream, TimeSpan timeout)
    {
        using var limit = new CancellationTokenSource(timeout);
        using var data = new MemoryStream();
        var buffer = new byte[65536];
        while (data.Length < LongestMessage)
        {
            int count = await stream.ReadAsync(buffer, limit.Token).ConfigureAwait(false);
            if (count == 0) return null;
            data.Write(buffer, 0, count);
            if (buffer[count - 1] == '\n') return Utf8.GetString(data.GetBuffer(), 0, (int)data.Length - 1);
        }
        return null;
    }

    public static async Task WriteLineAsync(Stream stream, string line)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await stream.WriteAsync(Utf8.GetBytes(line + "\n"), limit.Token).ConfigureAwait(false);
        await stream.FlushAsync(limit.Token).ConfigureAwait(false);
    }

    /// <summary>One question to the app and its answer. Null if nobody listens at the other end.</summary>
    /// <exception cref="IOException">The app is there, but gave no answer.</exception>
    public static async Task<string?> AskAsync(string name, string request)
    {
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            // For a moment there is no free end after each connection.
            await pipe.ConnectAsync(1000).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TimeoutException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
        try
        {
            await WriteLineAsync(pipe, request).ConfigureAwait(false);
            return await ReadLineAsync(pipe, TimeSpan.FromSeconds(60)).ConfigureAwait(false) ?? throw new IOException("No answer");
        }
        catch (OperationCanceledException e)
        {
            throw new IOException("No answer in time", e);
        }
    }
}

/// <summary>The app's end of the pipe. It is there from the start until it is disposed of.</summary>
public sealed class McpListener : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly string name;
    private readonly Func<string, Task<string?>> answer;

    /// <param name="answer">The answer to a request, or null to give none.</param>
    public McpListener(string name, Func<string, Task<string?>> answer)
    {
        this.name = name;
        this.answer = answer;
        _ = Task.Run(ListenAsync);
    }

    public void Dispose() => stop.Cancel();

    private async Task ListenAsync()
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                _ = ServeAsync(pipe);
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The other end left at once, or something else has the name for now.
                pipe?.Dispose();
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        using (pipe)
        {
            try
            {
                if (await McpPipe.ReadLineAsync(pipe, TimeSpan.FromSeconds(10)).ConfigureAwait(false) is not { } request) return;
                if (await answer(request).ConfigureAwait(false) is not { } reply) return;
                await McpPipe.WriteLineAsync(pipe, reply).ConfigureAwait(false);
                // The other end closes the connection once it has the answer.
                await McpPipe.ReadLineAsync(pipe, TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
            {
                // The assistant has gone away, and with it whoever would read the answer.
            }
        }
    }
}

/// <summary>The program started by the assistant, with `--mcp`: from its input to the app and back, until the input ends.</summary>
public static class McpBridge
{
    public static void Run(Stream input, Stream output, string version, string pipeName, Func<bool> isEnabled)
    {
        using var reader = new StreamReader(input, new UTF8Encoding(false));
        using var writer = new StreamWriter(output, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
        try
        {
            while (reader.ReadLine() is { } line)
            {
                if (line.Length == 0) continue;
                if (McpProtocol.Answer(line, version, (tool, arguments) => Forward(tool, arguments, pipeName, isEnabled)) is { } answer) writer.WriteLine(answer);
            }
        }
        catch (IOException)
        {
            // The assistant closed its end.
        }
    }

    private static JsonObject Forward(string tool, JsonElement arguments, string pipeName, Func<bool> isEnabled)
    {
        // Asked anew each time: the user may just have turned it on.
        if (!isEnabled())
            return McpReply.Failure("Assistants are not allowed to use Scripter. The user can allow it in Scripter: File > Settings > AI Assistant.").Json;
        try
        {
            string? answer = McpPipe.AskAsync(pipeName, McpProtocol.Request(tool, arguments)).GetAwaiter().GetResult();
            if (answer == null) return McpReply.Failure("Scripter is not running. Ask the user to open it.").Json;
            if (JsonNode.Parse(answer) is JsonObject reply) return reply;
        }
        catch (Exception e) when (e is IOException or JsonException)
        {
            // Below.
        }
        return McpReply.Failure("Scripter did not answer.").Json;
    }
}
