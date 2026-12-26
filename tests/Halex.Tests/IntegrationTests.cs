using System.Security.Cryptography;
using System.Text;
using Halex.Core;
using Halex.Integrations;

namespace Halex.Tests;

public class LogTests
{
    [Theory]
    [InlineData("2026-12-17T14:07:41.318Z,242.318008,56c8,6 [FLog::Output] ! Joining game 'a1b2c3d4-0000-1111-2222-333344445555' place 1234567890 at 128.116.1.2", LogEventKind.JoinStart)]
    [InlineData("2026-12-17T14:07:41.326Z,242.326019,56bc,7 [FLog::Network] UDMUX Address = 128.116.1.2, Port = 61645 | RCC Server Address = 128.116.1.2, Port = 61645", LogEventKind.ServerAddress)]
    [InlineData("2026-12-17T14:07:41.407Z,242.407028,56bc,6,Info [DFLog::NetworkClient] Connection accepted from 128.116.1.2|61645", LogEventKind.Connected)]
    [InlineData("2026-12-17T14:11:39.032Z,480.032745,52f8,6 [FLog::SingleSurfaceApp] leaveUGCGameInternal", LogEventKind.Left)]
    public void ParsesRealLines(string line, LogEventKind kind) => Assert.Equal(kind, LogPatterns.Parse(line)!.Kind);

    [Fact] public void JoinCapturesIds()
    {
        var e = LogPatterns.Parse("x [FLog::Output] ! Joining game 'a1b2c3d4-0000-1111-2222-333344445555' place 1234567890 at 128.116.1.2")!;
        Assert.Equal((1234567890L, "a1b2c3d4-0000-1111-2222-333344445555", "128.116.1.2"), (e.PlaceId, e.JobId, e.Ip));
    }

    [Theory] [InlineData("random chat text ! Joining game 'x'")] [InlineData("")] [InlineData("[FLog::Network] serverId: 1.2.3.4|5")]
    public void IgnoresOthers(string l) => Assert.Null(LogPatterns.Parse(l));

    [Fact] public void StateMachineFollowsTeleportAndLeave()
    {
        var t = new SessionTracker(); var seen = new List<SessionPhase>(); t.Changed += s => seen.Add(s.Phase);
        t.Apply(new(LogEventKind.JoinStart, "j1", 1, "1.1.1.1")); t.Apply(new(LogEventKind.Connected, Ip: "1.1.1.1", Port: 1));
        t.Apply(new(LogEventKind.JoinStart, "j2", 2, "2.2.2.2")); t.Apply(new(LogEventKind.Connected, Ip: "2.2.2.2", Port: 1)); t.Apply(new(LogEventKind.Left));
        Assert.Equal([SessionPhase.Joining, SessionPhase.InGame, SessionPhase.Joining, SessionPhase.InGame, SessionPhase.Left], seen);
        Assert.Equal(2, t.State.PlaceId);
    }

    [Fact] public void DiscoverSkipsCrashHandlerOldAndClaimed()
    {
        using var t = new TempDir(); var now = DateTime.UtcNow; string N(DateTime d, string kind, string id) => $"0.751.0.7511591_{d:yyyyMMdd'T'HHmmss'Z'}_{kind}_{id}_last.log";
        File.WriteAllText(t.Combine(N(now.AddMinutes(-30), "Player", "AAAAA")), "");           // too old
        File.WriteAllText(t.Combine(N(now, "Player_CrashHandler", "BBBBB").Replace("Player_CrashHandler_BBBBB", "Player_BBBBB_CrashHandler")), ""); // crash handler sibling
        var good = t.Combine(N(now, "Player", "CCCCC")); File.WriteAllText(good, "");
        var w = new LogWatcher(t.Path);
        Assert.Equal(good, w.Discover(now));
        Assert.Null(w.Discover(now, new HashSet<string> { good }));
    }

    [Fact] public void TailHandlesPartialLinesAndTruncation()
    {
        using var t = new TempDir(); var f = t.Combine("l.log"); var ev = new List<LogEvent>(); long off = 0; var part = new StringBuilder();
        var line = "x [FLog::SingleSurfaceApp] leaveUGCGameInternal";
        File.WriteAllText(f, line[..20]); LogWatcher.ReadNew(f, ref off, part, ev.Add); Assert.Empty(ev);
        File.AppendAllText(f, line[20..] + "\r\n"); LogWatcher.ReadNew(f, ref off, part, ev.Add); Assert.Single(ev);
        File.WriteAllText(f, line + "\n"); LogWatcher.ReadNew(f, ref off, part, ev.Add); Assert.Equal(2, ev.Count); // truncated + recreated
        using var hold = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite); // writer keeps it open: reader must not block
        LogWatcher.ReadNew(f, ref off, part, ev.Add);
    }

    [Fact] public async Task WatcherRunsEndToEndUntilPlayerExits()
    {
        using var t = new TempDir(); var now = DateTime.UtcNow;
        var f = t.Combine($"0.751.0.1_{now:yyyyMMdd'T'HHmmss'Z'}_Player_ABCDE_last.log");
        File.WriteAllText(f, "a [FLog::Output] ! Joining game 'a1b2c3d4-0000-1111-2222-333344445555' place 9 at 8.8.8.8\n");
        var exit = new TaskCompletionSource(); var got = new List<LogEvent>();
        var run = new LogWatcher(t.Path).RunAsync(now, got.Add, exit.Task, default);
        await Task.Delay(400); File.AppendAllText(f, "a [FLog::SingleSurfaceApp] leaveUGCGameInternal\n"); await Task.Delay(400);
        exit.SetResult(); await run.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal([LogEventKind.JoinStart, LogEventKind.Left], got.Select(e => e.Kind));
    }
}

public class HistoryAndWebTests
{
    [Fact] public void HistoryRotatesAndHashesJobs()
    {
        using var t = new TempDir(); var h = new SessionHistory(t.Combine("s.jsonl"), 3);
        for (var i = 0; i < 5; i++) h.Append(new($"id{i}", DateTime.UtcNow, DateTime.UtcNow, 1, "g", SessionHistory.HashJob("job" + i), null, 1, "normal", "v"));
        File.AppendAllText(t.Combine("s.jsonl"), "{torn");
        var all = h.ReadAll(); Assert.Equal(["id2", "id3", "id4"], all.Select(a => a.Id)); Assert.DoesNotContain("job", File.ReadAllText(t.Combine("s.jsonl")));
        Assert.Equal(12, all[0].JobIdHash!.Length);
    }

    [Fact] public async Task WebClientResolvesGameAndCaches()
    {
        using var s = new TestServer();
        s.Files["universes/v1/places/42/universe"] = Encoding.UTF8.GetBytes("{\"universeId\":7}");
        s.Files["v1/games"] = Encoding.UTF8.GetBytes("{\"data\":[{\"name\":\"Cool\",\"creator\":{\"name\":\"Dev\"}}]}");
        s.Files["v1/games/icons"] = Encoding.UTF8.GetBytes("{\"data\":[{\"imageUrl\":\"https://tr.rbxcdn.com/x.png\"}]}");
        var b = s.Base.ToString().TrimEnd('/'); var c = new RobloxWebClient(new HttpClient(), b, b, b);
        var g = await c.GetGameAsync(42, default);
        Assert.Equal(("Cool", "Dev", 7L), (g!.Name, g.Creator, g.UniverseId));
        var n = s.Requests; Assert.NotNull(await c.GetGameAsync(42, default)); Assert.Equal(n, s.Requests);
        Assert.Null(await c.GetGameAsync(999, default)); // 404 → null, no throw
    }

    [Theory] [InlineData("8.8.8.8", true)] [InlineData("10.1.2.3", false)] [InlineData("192.168.0.1", false)] [InlineData("127.0.0.1", false)]
    [InlineData("172.20.0.1", false)] [InlineData("not-an-ip", false)] [InlineData("1.2.3.4/../x", false)]
    public void RegionOnlySendsPublicIpv4(string ip, bool ok) => Assert.Equal(ok, RegionLookup.IsPublic(ip));
}

public class UpdaterTests
{
    private static (string Pub, string Priv) Keys = SelfUpdater.GenerateKeys();

    [Fact] public void SignatureVerifies()
    {
        var data = Encoding.UTF8.GetBytes("sums"); var sig = SelfUpdater.Sign(data, Keys.Priv);
        Assert.True(SelfUpdater.VerifySignature(data, sig, Keys.Pub));
        Assert.False(SelfUpdater.VerifySignature(Encoding.UTF8.GetBytes("sumz"), sig, Keys.Pub));
        Assert.False(SelfUpdater.VerifySignature(data, sig, SelfUpdater.GenerateKeys().Pub)); // wrong key
        Assert.False(SelfUpdater.VerifySignature(data, sig, "")); // unconfigured key fails closed
        Assert.False(SelfUpdater.VerifySignature(data, [1, 2, 3], Keys.Pub));
    }

    private static (TestServer, SelfUpdater, byte[]) Server(string exeText, bool tamper = false, bool badSig = false)
    {
        var s = new TestServer(); var exe = Encoding.UTF8.GetBytes(exeText); var v = new Version(2, 0, 0);
        var sums = Encoding.UTF8.GetBytes($"{Convert.ToHexStringLower(SHA256.HashData(exe))}  {SelfUpdater.ExeAssetName(v)}\n");
        var sig = SelfUpdater.Sign(sums, badSig ? SelfUpdater.GenerateKeys().Priv : Keys.Priv);
        s.Files["dl/exe"] = tamper ? Encoding.UTF8.GetBytes(exeText + "x") : exe; s.Files["dl/sums"] = sums; s.Files["dl/sig"] = sig;
        var b = s.Base.ToString().TrimEnd('/');
        s.Files["repos/o/r/releases/latest"] = Encoding.UTF8.GetBytes($$"""
            {"tag_name":"v2.0.0","draft":false,"prerelease":false,"assets":[
              {"name":"{{SelfUpdater.ExeAssetName(v)}}","browser_download_url":"{{b}}/dl/exe"},
              {"name":"SHA256SUMS","browser_download_url":"{{b}}/dl/sums"},
              {"name":"SHA256SUMS.sig","browser_download_url":"{{b}}/dl/sig"}]}
            """);
        return (s, new SelfUpdater(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }), "o/r", Keys.Pub, ["127.0.0.1"], b, false), exe);
    }

    [Fact] public async Task HappyPathDownloadsVerifiedExe()
    {
        var (s, u, exe) = Server("NEW-EXE"); using var _ = s; using var t = new TempDir();
        var rel = await u.CheckAsync(new Version(1, 0, 0), false, default);
        Assert.Equal(new Version(2, 0, 0), rel!.Version);
        Assert.Equal(exe, File.ReadAllBytes(await u.DownloadVerifiedAsync(rel, t.Path, default)));
    }

    [Fact] public async Task NoDowngradeOrSameVersion()
    {
        var (s, u, _) = Server("x"); using var _ = s;
        Assert.Null(await u.CheckAsync(new Version(2, 0, 0), false, default)); Assert.Null(await u.CheckAsync(new Version(3, 0, 0), false, default));
    }

    [Fact] public async Task TamperedExeRejected()
    {
        var (s, u, _) = Server("NEW", tamper: true); using var _s = s; using var t = new TempDir();
        var rel = await u.CheckAsync(new Version(1, 0, 0), false, default);
        Assert.Equal("HLX-UPD-003", (await Assert.ThrowsAsync<HalexException>(() => u.DownloadVerifiedAsync(rel!, t.Path, default))).Code);
        Assert.Empty(Directory.GetFiles(t.Path));
    }

    [Fact] public async Task BadSignatureRejected()
    {
        var (s, u, _) = Server("NEW", badSig: true); using var _s = s; using var t = new TempDir();
        var rel = await u.CheckAsync(new Version(1, 0, 0), false, default);
        Assert.Equal("HLX-UPD-001", (await Assert.ThrowsAsync<HalexException>(() => u.DownloadVerifiedAsync(rel!, t.Path, default))).Code);
    }

    [Fact] public async Task AssetOnDisallowedHostIsIgnored()
    {
        var (s, _, _) = Server("x"); using var _s = s;
        const string rel = "repos/o/r/releases/latest"; // the API is trusted, the files it points at are elsewhere
        s.Files[rel] = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(s.Files[rel]).Replace("127.0.0.1", "localhost"));
        var strict = new SelfUpdater(new HttpClient(), "o/r", Keys.Pub, ["127.0.0.1"], s.Base.ToString().TrimEnd('/'), false);
        Assert.Null(await strict.CheckAsync(new Version(1, 0, 0), false, default));
    }

    [Fact] public void SumsParser()
    {
        var d = SelfUpdater.ParseSums($"{new string('a', 64)}  Halex.exe\n{new string('b', 64)} *other.exe\nnot a line\n{new string('z', 64)}  bad.exe\n");
        Assert.Equal(2, d.Count); Assert.Equal(new string('b', 64), d["other.exe"]);
    }

    [Fact] public void SwapRollsBackWhenCopyFails()
    {
        using var t = new TempDir(); var cur = t.Combine("Halex.exe"); File.WriteAllText(cur, "OLD");
        Assert.ThrowsAny<Exception>(() => SelfUpdater.SwapAndRestart(t.Combine("missing.exe"), cur));
        Assert.Equal("OLD", File.ReadAllText(cur)); Assert.False(File.Exists(cur + ".old"));
    }
}

public class SwapTests
{
    [Fact] public void SwapPutsNewBuildInPlaceKeepsOldAsDotOldAndCleansUp()
    {
        using var t = new TempDir(); var cur = t.Combine("Halex.exe"); var nw = t.Combine("new.exe");
        File.WriteAllText(cur, "OLD"); File.WriteAllText(nw, "NEW");
        SelfUpdater.Swap(nw, cur);
        Assert.Equal("NEW", File.ReadAllText(cur)); Assert.Equal("OLD", File.ReadAllText(cur + ".old"));
        File.WriteAllText(nw, "NEWER"); SelfUpdater.Swap(nw, cur);                       // a second swap replaces a stale .old
        Assert.Equal("NEWER", File.ReadAllText(cur)); Assert.Equal("NEW", File.ReadAllText(cur + ".old"));
    }

    [Fact] public void ReleaseConstantsAreConfiguredAndKeyIsAValidPublicKey()
    {
        Assert.True(Release.Configured); Assert.Equal("timdimmith-max/halex", Release.Repo);
        var keys = Release.PublicKeyB64.Split(';'); Assert.Equal(2, keys.Distinct().Count()); // main + backup
        foreach (var b in keys) { using var k = System.Security.Cryptography.ECDsa.Create(); k.ImportSubjectPublicKeyInfo(Convert.FromBase64String(b), out _); } // throws if malformed
    }
}
