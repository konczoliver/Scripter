using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Scripter.Core;
using Xunit;

namespace Scripter.Core.Tests;

public class UpdateTests
{
    private static AppVersion Version(string text) => AppVersion.Parse(text)!;

    private static string Release(string name, string? url = null, string? digest = "sha256:AB12")
    {
        var asset = new Dictionary<string, string?> { ["name"] = name, ["browser_download_url"] = url ?? UpdateOffer.Downloads + "v9/" + name };
        if (digest != null) asset["digest"] = digest;
        var mac = new Dictionary<string, string?> { ["name"] = "Scripter-9.dmg", ["browser_download_url"] = UpdateOffer.Downloads + "v9/Scripter-9.dmg" };
        return JsonSerializer.Serialize(new { tag_name = "v9", assets = new[] { mac, asset } });
    }

    [Fact]
    public void VersionsCompareByNumber()
    {
        Assert.True(Version("1.0").CompareTo(Version("1.0.1")) < 0 && Version("1.0.1").CompareTo(Version("1.1")) < 0);
        Assert.True(Version("1.9").CompareTo(Version("1.10")) < 0 && Version("1.10").CompareTo(Version("2.0")) < 0);
        Assert.Equal(0, Version("1.1").CompareTo(Version("1.1.0")));
        foreach (string text in new[] { "", "v1.1", "1.", "1..2", "1.1-beta", "-1.0", "+1.0", " 1.0", "1.2.3.4.5" }) Assert.Null(AppVersion.Parse(text));
    }

    [Fact]
    public void OnlyANewerInstallerIsOffered()
    {
        var offer = UpdateOffer.Find(Release("Scripter-Setup-1.1.exe"), Version("1.0.1"));
        Assert.Equal("1.1", offer!.Version.ToString());
        Assert.Equal("ab12", offer.Sha256);
        Assert.Null(UpdateOffer.Find(Release("Scripter-Setup-1.1.exe"), Version("1.1")));
        Assert.Null(UpdateOffer.Find(Release("Scripter-Setup-1.1.exe"), Version("1.2")));
        // The first release's installer had no version in its name.
        foreach (string name in new[] { "Scripter-Setup.exe", "Scripter-Setup-.exe", "Scripter-Setup-9.zip", "Scripter-9.dmg" }) Assert.Null(UpdateOffer.Find(Release(name), Version("1.0")));
    }

    [Fact]
    public void EachProcessorGetsItsOwnInstaller()
    {
        Assert.Null(UpdateOffer.Find(Release("Scripter-Setup-ARM64-9.exe"), Version("1.0")));
        Assert.Null(UpdateOffer.Find(Release("Scripter-Setup-9.exe"), Version("1.0"), arm: true));
        Assert.Equal("9", UpdateOffer.Find(Release("Scripter-Setup-ARM64-9.exe"), Version("1.0"), arm: true)!.Version.ToString());
    }

    [Theory]
    [InlineData("https://github.com/somebody/Scripter/releases/download/v9/Scripter-Setup-9.exe")]
    [InlineData("http://github.com/konczoliver/Scripter/releases/download/v9/Scripter-Setup-9.exe")]
    [InlineData("https://github.com/konczoliver/Scripter/releases/download/../../../../somebody/x.exe")]
    [InlineData("nem cím")]
    public void AFileFromElsewhereIsRefused(string url)
    {
        var error = Assert.Throws<UpdateException>(() => UpdateOffer.Find(Release("Scripter-Setup-9.exe", url), Version("1.0")));
        Assert.Equal(UpdateProblem.Damaged, error.Problem);
    }

    [Fact]
    public void AReleaseThatCannotBeCheckedIsRefused()
    {
        foreach (string? digest in new[] { null, "", "md5:ab" })
            Assert.Equal(UpdateProblem.Damaged, Assert.Throws<UpdateException>(() => UpdateOffer.Find(Release("Scripter-Setup-9.exe", digest: digest), Version("1.0"))).Problem);
        foreach (string answer in new[] { "<html>", "[]", "{}", "{\"assets\":[{}]}" })
            Assert.Equal(UpdateProblem.Unreachable, Assert.Throws<UpdateException>(() => UpdateOffer.Find(answer, Version("1.0"))).Problem);
    }

    [Fact]
    public void ChecksAreDueByTheChosenFrequency()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.True(UpdateFrequency.Daily.IsDue(null, now));
        Assert.False(UpdateFrequency.Manual.IsDue(null, now));
        Assert.True(UpdateFrequency.Daily.IsDue(now.AddDays(-1), now));
        Assert.False(UpdateFrequency.Daily.IsDue(now.AddHours(-12), now));
        Assert.True(UpdateFrequency.Weekly.IsDue(now.AddDays(-8), now));
        Assert.False(UpdateFrequency.Weekly.IsDue(now.AddDays(-6), now));
        Assert.True(UpdateFrequency.Monthly.IsDue(now.AddDays(-30), now));
        Assert.False(UpdateFrequency.Monthly.IsDue(now.AddDays(-29), now));
        Assert.True(UpdateFrequency.Daily.IsDue(now.AddDays(1), now));
    }

    private sealed class Server(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Headers { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Headers.Add(request.Headers.ToString());
            return Task.FromResult(answer(request));
        }
    }

    private static readonly byte[] Installer = Encoding.UTF8.GetBytes(new string('x', 300_000));

    private static UpdateOffer Offer(byte[] promised) => new(Version("9"), new Uri(UpdateOffer.Downloads + "v9/Scripter-Setup-9.exe"), Convert.ToHexStringLower(SHA256.HashData(promised)));

    private static string Fresh() => Path.Combine(Path.GetTempPath(), "Scripter-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AWholeDownloadIsKept()
    {
        using var client = new UpdateClient(new Server(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Installer) }));
        string path = Fresh();
        try
        {
            var steps = new List<double>();
            await client.DownloadAsync(Offer(Installer), path, steps.Add, default);
            Assert.Equal(Installer, File.ReadAllBytes(path));
            Assert.Equal(1, steps[^1]);
            Assert.Equal(steps.Order(), steps);
            Assert.True(UpdateClient.IsIntact(path, Offer(Installer)));
            File.AppendAllText(path, "y");
            Assert.False(UpdateClient.IsIntact(path, Offer(Installer)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ADamagedDownloadLeavesNothingBehind()
    {
        using var client = new UpdateClient(new Server(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Installer) }));
        string path = Fresh();
        var error = await Assert.ThrowsAsync<UpdateException>(() => client.DownloadAsync(Offer([1, 2, 3]), path, _ => { }, default));
        Assert.Equal(UpdateProblem.Damaged, error.Problem);
        Assert.False(File.Exists(path));
        Assert.False(UpdateClient.IsIntact(path, Offer(Installer)));
    }

    [Fact]
    public async Task ACancelledDownloadLeavesNothingBehind()
    {
        using var client = new UpdateClient(new Server(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Installer) }));
        string path = Fresh();
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DownloadAsync(Offer(Installer), path, _ => cancel.Cancel(), cancel.Token));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task NoAnswerMeansUnreachable()
    {
        foreach (var server in new[] { new Server(_ => new(HttpStatusCode.NotFound)), new Server(_ => throw new HttpRequestException("no network")) })
        {
            using var client = new UpdateClient(server);
            string path = Fresh();
            Assert.Equal(UpdateProblem.Unreachable, (await Assert.ThrowsAsync<UpdateException>(() => client.LatestAsync(UpdateOffer.Feed, default))).Problem);
            Assert.Equal(UpdateProblem.Unreachable, (await Assert.ThrowsAsync<UpdateException>(() => client.DownloadAsync(Offer(Installer), path, _ => { }, default))).Problem);
            Assert.False(File.Exists(path));
        }
    }

    [Fact]
    public async Task TheRequestSaysNothingAboutTheUser()
    {
        var server = new Server(_ => new(HttpStatusCode.OK) { Content = new StringContent("{}") });
        using var client = new UpdateClient(server);
        await client.LatestAsync(UpdateOffer.Feed, default);
        Assert.Equal(["Accept: application/vnd.github+json", "User-Agent: Scripter"], server.Headers.Single().Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Order());
    }
}
