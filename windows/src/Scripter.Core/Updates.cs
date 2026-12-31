using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace Scripter.Core;

// What the updater decides without a window: which version is newer, what a release offers, and whether a download is what
// was promised. The rest of it is Updater in the app.

/// <summary>A version number such as 1.0.1. Missing parts count as zero: 1.1 is the same as 1.1.0.</summary>
public sealed class AppVersion : IComparable<AppVersion>
{
    private readonly int[] parts;
    private readonly string text;

    private AppVersion(string text, int[] parts) => (this.text, this.parts) = (text, parts);

    public static AppVersion? Parse(string text)
    {
        var pieces = text.Split('.');
        if (pieces.Length > 4) return null;
        var parts = new int[4];
        for (int i = 0; i < pieces.Length; i++)
        {
            if (!int.TryParse(pieces[i], NumberStyles.None, CultureInfo.InvariantCulture, out parts[i])) return null;
        }
        return new AppVersion(text, parts);
    }

    public int CompareTo(AppVersion? other) => other == null ? 1 : parts.AsSpan().SequenceCompareTo(other.parts);

    public override string ToString() => text;
}

public enum UpdateProblem
{
    /// <summary>No network, or GitHub answers something else.</summary>
    Unreachable,
    Damaged,
    /// <summary>This copy is not the one the installer put here.</summary>
    CannotReplace,
    /// <summary>AI assistants keep copies of the app running.</summary>
    InUse,
    NotInstalled,
}

public sealed class UpdateException(UpdateProblem problem) : Exception(problem.ToString())
{
    public UpdateProblem Problem { get; } = problem;
}

public enum UpdateFrequency { Daily, Weekly, Monthly, Manual }

public static class UpdateSchedule
{
    /// <summary>A last check in the future, left by a clock that was wrong, does not count.</summary>
    public static bool IsDue(this UpdateFrequency frequency, DateTimeOffset? last, DateTimeOffset now)
    {
        int days = frequency switch { UpdateFrequency.Daily => 1, UpdateFrequency.Weekly => 7, UpdateFrequency.Monthly => 30, _ => 0 };
        if (days == 0) return false;
        return last is not { } then || then > now || now - then >= TimeSpan.FromDays(days);
    }
}

public sealed record UpdateOffer(AppVersion Version, Uri Url, string Sha256)
{
    public const string Feed = "https://api.github.com/repos/konczoliver/Scripter/releases/latest";
    public const string Downloads = "https://github.com/konczoliver/Scripter/releases/download/";

    /// <summary>What the installer's file is called before its version. The one for ARM has its own name.</summary>
    public static string InstallerName(bool arm) => arm ? "Scripter-Setup-ARM64-" : "Scripter-Setup-";

    /// <summary>The installer in the latest release, if it is newer. Its version is in its own name, not in the release's: a
    /// release may be about the Mac app only, and then it has the Windows app of an earlier one.</summary>
    public static UpdateOffer? Find(string answer, AppVersion current, bool arm = false, string downloads = Downloads)
    {
        try
        {
            using var json = JsonDocument.Parse(answer);
            foreach (var asset in json.RootElement.GetProperty("assets").EnumerateArray())
            {
                string name = asset.GetProperty("name").GetString() ?? "", start = InstallerName(arm);
                if (!name.StartsWith(start, StringComparison.Ordinal) || !name.EndsWith(".exe", StringComparison.Ordinal) || name.Length < start.Length + 4) continue;
                if (AppVersion.Parse(name[start.Length..^4]) is not { } version || version.CompareTo(current) <= 0) continue;
                // As the address will be used, so that no ".." in it leads elsewhere.
                if (!Uri.TryCreate(asset.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var url)
                    || !url.AbsoluteUri.StartsWith(downloads, StringComparison.Ordinal)
                    || !asset.TryGetProperty("digest", out var digest) || digest.ValueKind != JsonValueKind.String
                    || digest.GetString() is not { } sum || !sum.StartsWith("sha256:", StringComparison.Ordinal))
                    throw new UpdateException(UpdateProblem.Damaged);
                return new UpdateOffer(version, url, sum["sha256:".Length..].ToLowerInvariant());
            }
            return null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new UpdateException(UpdateProblem.Unreachable);
        }
    }
}

/// <summary>Talks to GitHub. The requests say "Scripter", and nothing about the user or the computer.</summary>
public sealed class UpdateClient : IDisposable
{
    private readonly HttpClient http;

    public UpdateClient(HttpMessageHandler? handler = null)
    {
        http = handler == null ? new HttpClient() : new HttpClient(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Scripter");
        // Each wait has its own limit below: a slow download is not an error.
        http.Timeout = Timeout.InfiniteTimeSpan;
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    public async Task<string> LatestAsync(string feed, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, feed);
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await http.SendAsync(request, limit.Token);
            if (response.StatusCode != HttpStatusCode.OK) throw new UpdateException(UpdateProblem.Unreachable);
            return await response.Content.ReadAsStringAsync(limit.Token);
        }
        catch (Exception e) when (IsNetwork(e) && !cancel.IsCancellationRequested)
        {
            throw new UpdateException(UpdateProblem.Unreachable);
        }
    }

    /// <summary>Leaves nothing behind unless the file is whole and has the promised checksum.</summary>
    /// <param name="progress">From 0 to 1.</param>
    public async Task DownloadAsync(UpdateOffer offer, string path, Action<double> progress, CancellationToken cancel)
    {
        bool complete = false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try
        {
            using var response = await http.GetAsync(offer.Url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (response.StatusCode != HttpStatusCode.OK) throw new UpdateException(UpdateProblem.Unreachable);
            long total = response.Content.Headers.ContentLength ?? 0, done = 0;
            using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = await response.Content.ReadAsStreamAsync(limit.Token))
            await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            {
                var buffer = new byte[128 * 1024];
                while (true)
                {
                    // Counted from the last piece that came.
                    limit.CancelAfter(Patience);
                    int count = await source.ReadAsync(buffer, limit.Token);
                    if (count == 0) break;
                    sum.AppendData(buffer, 0, count);
                    await file.WriteAsync(buffer.AsMemory(0, count), limit.Token);
                    done += count;
                    if (total > 0) progress(Math.Min(1, (double)done / total));
                }
            }
            if (Convert.ToHexStringLower(sum.GetHashAndReset()) != offer.Sha256) throw new UpdateException(UpdateProblem.Damaged);
            complete = true;
        }
        catch (Exception e) when (IsNetwork(e) && !cancel.IsCancellationRequested)
        {
            throw new UpdateException(UpdateProblem.Unreachable);
        }
        finally
        {
            if (!complete) File.Delete(path);
        }
    }

    /// <summary>Whether the file is still the one that was downloaded: it may wait for hours before it is started.</summary>
    public static bool IsIntact(string path, UpdateOffer offer)
    {
        try
        {
            using var file = File.OpenRead(path);
            return Convert.ToHexStringLower(SHA256.HashData(file)) == offer.Sha256;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsNetwork(Exception e) => e is HttpRequestException or OperationCanceledException or IOException;

    public void Dispose() => http.Dispose();
}
