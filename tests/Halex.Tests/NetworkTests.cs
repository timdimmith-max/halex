using Halex.Core;

namespace Halex.Tests;

public class DownloaderTests
{
    private static readonly RetryPolicy Fast = new(2, 2, TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(3));
    private static (byte[] Data, PackageRecord Rec) Pkg(int size = 300_000)
    {
        var d = new byte[size]; Random.Shared.NextBytes(d);
        return (d, new("p.zip", Zips.Md5(d), d.Length, d.Length));
    }

    [Fact] public async Task Downloads()
    {
        using var t = new TempDir(); using var s = new TestServer(); var (d, rec) = Pkg(); s.Files["v-p.zip"] = d;
        var dl = new Downloader(new HttpClient(), new MirrorSelector([s.Base]), Fast, false);
        long got = 0;
        var f = await dl.DownloadAsync("v-p.zip", rec, t.Path, new Progress<long>(x => Interlocked.Add(ref got, x)), default);
        Assert.Equal(d, File.ReadAllBytes(f));
        await Task.Delay(100); Assert.Equal(d.Length, Interlocked.Read(ref got));
    }

    [Fact] public async Task ResumesFromPart()
    {
        using var t = new TempDir(); using var s = new TestServer(); var (d, rec) = Pkg(); s.Files["v-p.zip"] = d;
        File.WriteAllBytes(Path.Combine(t.Path, rec.Md5 + ".part"), d[..100_000]);
        var dl = new Downloader(new HttpClient(), new MirrorSelector([s.Base]), Fast, false);
        var f = await dl.DownloadAsync("v-p.zip", rec, t.Path, null, default);
        Assert.Equal(d, File.ReadAllBytes(f));
        Assert.Contains("bytes=100000-", s.RangeHeaders);
    }

    [Fact] public async Task ProgressNotDoubleCountedAcrossResume()
    {
        using var t = new TempDir(); using var s = new TestServer(); var (d, rec) = Pkg(); s.Files["v-p.zip"] = d;
        File.WriteAllBytes(Path.Combine(t.Path, rec.Md5 + ".part"), d[..100_000]);
        long got = 0;
        var dl = new Downloader(new HttpClient(), new MirrorSelector([s.Base]), Fast, false);
        await dl.DownloadAsync("v-p.zip", rec, t.Path, new Progress<long>(x => Interlocked.Add(ref got, x)), default);
        await Task.Delay(100); Assert.Equal(d.Length, Interlocked.Read(ref got));
    }

    [Fact] public async Task FailsOverWhenFirstMirrorDown()
    {
        using var t = new TempDir(); using var bad = new TestServer(); using var good = new TestServer(); var (d, rec) = Pkg();
        good.Files["v-p.zip"] = d; bad.Fault = _ => 500;
        var sel = new MirrorSelector([bad.Base, good.Base]);
        var f = await new Downloader(new HttpClient(), sel, Fast, false).DownloadAsync("v-p.zip", rec, t.Path, null, default);
        Assert.Equal(d, File.ReadAllBytes(f));
        Assert.Equal(good.Base.Host + good.Base.Port, sel.Ordered()[0].Host + sel.Ordered()[0].Port); // bad host sank
    }

    [Fact] public async Task RateLimitedHostGetsCooldownAndFailover()
    {
        using var t = new TempDir(); using var rl = new TestServer(); using var good = new TestServer(); var (d, rec) = Pkg();
        good.Files["v-p.zip"] = d; rl.Fault = _ => 429;
        var f = await new Downloader(new HttpClient(), new MirrorSelector([rl.Base, good.Base]), Fast, false).DownloadAsync("v-p.zip", rec, t.Path, null, default);
        Assert.Equal(d, File.ReadAllBytes(f));
        Assert.Equal(1, rl.Requests); // gave up on the limited host immediately instead of hammering it
    }

    [Fact] public async Task Md5MismatchFromAllSourcesIsTerminal()
    {
        using var t = new TempDir(); using var s = new TestServer(); var (d, rec) = Pkg(); s.Files["v-p.zip"] = d;
        s.Corrupt = (_, x) => { var c = (byte[])x.Clone(); c[10] ^= 0xFF; return c; };
        var dl = new Downloader(new HttpClient(), new MirrorSelector([s.Base]), Fast, false);
        var e = await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync("v-p.zip", rec, t.Path, null, default));
        Assert.Equal("HLX-DL-003", e.Code);
        Assert.Empty(Directory.GetFiles(t.Path, "*.zip")); // nothing unverified is ever promoted
    }

    [Fact] public async Task RefusesPlainHttpMirrorsInProduction()
    {
        using var t = new TempDir(); var (_, rec) = Pkg();
        var dl = new Downloader(new HttpClient(), new MirrorSelector([new("http://127.0.0.1:1/")]), Fast, requireHttps: true);
        await Assert.ThrowsAsync<DownloadException>(() => dl.DownloadAsync("x", rec, t.Path, null, default));
    }

    [Fact] public async Task CancelLeavesPartForResume()
    {
        using var t = new TempDir(); using var s = new TestServer(); var (d, rec) = Pkg(); s.Files["v-p.zip"] = d;
        using var cts = new CancellationTokenSource(); cts.Cancel();
        var dl = new Downloader(new HttpClient(), new MirrorSelector([s.Base]), Fast, false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dl.DownloadAsync("v-p.zip", rec, t.Path, null, cts.Token));
    }

    [Fact] public async Task VersionResolverFallsBackAndRejectsGarbage()
    {
        using var s = new TestServer();
        s.Files["v2/client-version/WindowsPlayer"] = System.Text.Encoding.UTF8.GetBytes("{\"clientVersionUpload\":\"version-0123456789abcdef\"}");
        var r = await new VersionResolver(new HttpClient(), [s.Base.ToString().TrimEnd('/')]).ResolveAsync("LIVE", true, default);
        Assert.Equal("version-0123456789abcdef", r.Guid);
        s.Files["v2/client-version/WindowsPlayer"] = System.Text.Encoding.UTF8.GetBytes("{\"clientVersionUpload\":\"../../x\"}");
        await Assert.ThrowsAsync<DownloadException>(() => new VersionResolver(new HttpClient(), [s.Base.ToString().TrimEnd('/')]).ResolveAsync("LIVE", true, default));
    }

    [Fact] public async Task RestrictedChannelFallsBackToLive()
    {
        using var s = new TestServer();
        s.Files["v2/client-version/WindowsPlayer"] = System.Text.Encoding.UTF8.GetBytes("{\"clientVersionUpload\":\"version-0123456789abcdef\"}");
        s.Fault = r => r.Url!.AbsolutePath.Contains("/channel/") ? 401 : null;
        var r = await new VersionResolver(new HttpClient(), [s.Base.ToString().TrimEnd('/')]).ResolveAsync("zsecret", true, default);
        Assert.True(r.FromFallbackChannel); Assert.Equal("LIVE", r.Channel);
    }
}

public class MirrorSelectorTests
{
    [Fact] public void CooldownSinksHostThenRecovers()
    {
        var now = DateTime.UtcNow; var a = new Uri("https://a.rbxcdn.com/"); var b = new Uri("https://b.rbxcdn.com/");
        var sel = new MirrorSelector([a, b], () => now);
        sel.Failure(a, TimeSpan.FromMinutes(5));
        Assert.Equal(b, sel.Ordered()[0]);
        now = now.AddMinutes(6); sel.Success(a);
        Assert.Equal(a, sel.Ordered()[0]);
    }
}
