using Halex.Core;

namespace Halex.Tests;

public class ManifestTests
{
    private const string Good = "v0\nRobloxApp.zip\n8b26d046e8044fc19ce50a9fdaaf12a7\n144236594\n181872171\nRobloxPlayerInstaller.exe\nb765e782fd526dd5953a2bbdb7f042a1\n13890000\n13890000\n";

    [Fact] public void ParsesLiveShape()
    {
        var r = PackageManifest.Parse(Good.Replace("\n", "\r\n"));
        Assert.Equal(2, r.Count);
        Assert.Equal(("RobloxApp.zip", 144236594L), (r[0].Name, r[0].PackedSize));
    }

    [Theory]
    [InlineData("v1\nA.zip\n8b26d046e8044fc19ce50a9fdaaf12a7\n1\n1\n")]
    [InlineData("v0\nA.zip\n8b26d046e8044fc19ce50a9fdaaf12a7\n1\n")]
    [InlineData("v0\nA.zip\nZZ26d046e8044fc19ce50a9fdaaf12a7\n1\n1\n")]
    [InlineData("v0\n..\\evil.zip\n8b26d046e8044fc19ce50a9fdaaf12a7\n1\n1\n")]
    [InlineData("v0\nA.zip\n8b26d046e8044fc19ce50a9fdaaf12a7\n-1\n1\n")]
    [InlineData("v0\nA.zip\n8b26d046e8044fc19ce50a9fdaaf12a7\n1\n1\nA.zip\n8b26d046e8044fc19ce50a9fdaaf12a7\n1\n1\n")]
    [InlineData("v0\nA.zip\n8b26d046e8044fc19ce50a9fdaaf12a7\n9999999999999\n9999999999999\n")]
    [InlineData("")]
    public void Rejects(string t) => Assert.Throws<ManifestFormatException>(() => PackageManifest.Parse(t));

    [Fact] public void FuzzNeverThrowsOtherThanFormat()
    {
        var rnd = new Random(1);
        for (var i = 0; i < 2000; i++)
        {
            var b = new char[rnd.Next(0, 200)];
            for (var j = 0; j < b.Length; j++) b[j] = "v0\n\r.zip abcdef0123456789-".ToCharArray()[rnd.Next(26)];
            try { PackageManifest.Parse("v0\n" + new string(b)); } catch (ManifestFormatException) { }
        }
    }

    [Fact] public void PackageMapFailsClosed()
    {
        Assert.Throws<UnknownPackageException>(() => PackageMap.Resolve("surprise.zip"));
        Assert.Equal("shaders", PackageMap.Resolve("shaders.zip"));
        Assert.True(PackageMap.IsIgnored("RobloxPlayerInstaller.exe"));
    }
}

public class UriTests
{
    private const string Url = "https%3A%2F%2Fassetgame.roblox.com%2Fgame%2FPlaceLauncher.ashx%3Frequest%3DRequestGame%26placeId%3D1234567890";
    private static string Good(string url = Url) =>
        $"roblox-player:1+launchmode:play+gameinfo:SECRETTICKET123abc-_+launchtime:1766000000000+placelauncherurl:{url}+browsertrackerid:123456789+robloxLocale:en_us+gameLocale:en_us+channel:+LaunchExp:InApp";

    [Fact] public void ParsesAndExtractsPlace()
    {
        var r = LaunchRequest.Parse(Good());
        Assert.Equal(1234567890L, r.PlaceId);
        var arg = r.ToArgument(1766000009999);
        Assert.Contains("launchtime:1766000009999", arg);
        Assert.StartsWith("roblox-player:1+launchmode:play+gameinfo:SECRETTICKET123abc-_", arg);
    }

    [Fact] public void ToStringNeverLeaksTicket() => Assert.DoesNotContain("SECRET", LaunchRequest.Parse(Good()).ToString());

    [Theory]
    [InlineData("roblox-player:1+launchmode:play+gameinfo:a&calc+launchtime:1766000000000")]                       // injection chars
    [InlineData("roblox-player:1+launchmode:play+gameinfo:abc+launchtime:1766000000000+ev il:1")]                 // malformed key
    [InlineData("roblox-player:1+launchmode:play+launchmode:app+gameinfo:abc+launchtime:1766000000000")]          // duplicate
    [InlineData("roblox-player:2+launchmode:play+gameinfo:abc+launchtime:1766000000000")]                         // version token
    [InlineData("roblox-player:1+launchmode:play+gameinfo:abc")]                                                  // missing launchtime
    [InlineData("roblox-player:1+launchmode:play+gameinfo:abc+launchtime:17\n66000000000")]                       // control char
    [InlineData("calc.exe")]
    [InlineData("roblox-player:1+launchmode:play+gameinfo:\"+launchtime:1766000000000")]
    [InlineData("roblox-player:1+launchmode:play+gameinfo:--app+launchtime:1766000000000+browsertrackerid:1 -j http://evil")]
    public void RejectsHostile(string raw) => Assert.Throws<UriException>(() => LaunchRequest.Parse(raw));

    [Theory]
    [InlineData("http%3A%2F%2Fassetgame.roblox.com%2Fgame%2FPlaceLauncher.ashx")]                               // http
    [InlineData("https%3A%2F%2Fevilroblox.com%2Fgame%2FPlaceLauncher.ashx")]                                    // suffix trick
    [InlineData("https%3A%2F%2Froblox.com.evil.com%2Fgame%2FPlaceLauncher.ashx")]
    [InlineData("https%3A%2F%2Froblox.com%40evil.com%2Fgame%2FPlaceLauncher.ashx")]                             // userinfo
    [InlineData("https%3A%2F%2Fassetgame.roblox.com%3A8443%2Fgame%2FPlaceLauncher.ashx")]                       // port
    [InlineData("https%3A%2F%2Fassetgame.roblox.com%2Fadmin%2Fx")]                                              // path
    [InlineData("https%253A%252F%252Fassetgame.roblox.com%252Fgame%252FPlaceLauncher.ashx")]                    // double encoding
    public void RejectsBadLauncherUrl(string url) => Assert.Throws<UriException>(() => LaunchRequest.Parse(Good(url)));

    [Fact] public void LegitSubdomainOk() =>
        Assert.NotNull(LaunchRequest.Parse(Good("https%3A%2F%2Fgamejoin.roblox.com%2Fgame%2FPlaceLauncher.ashx%3FplaceId%3D5")));

    [Fact] public void DeepLink()
    {
        var r = LaunchRequest.Parse("roblox://experiences/start?placeId=42&gameInstanceId=abc-123");
        Assert.Equal(42L, r.PlaceId);
        Assert.Equal("roblox://experiences/start?placeId=42&gameInstanceId=abc-123", r.ToArgument(0));
        Assert.Throws<UriException>(() => LaunchRequest.Parse("roblox://evil/start?placeId=42"));
        Assert.Equal("roblox://experiences/start?placeId=42", LaunchRequest.Parse("roblox://experiences/start?placeId=42&x=1").ToArgument(0)); // unknown: left out, not fatal
        Assert.Throws<UriException>(() => LaunchRequest.Parse("roblox://experiences/start?placeId=4 2"));
    }

    [Fact] public void PropertyEveryAcceptedArgOnlyHasValidatedChars()
    {
        var rnd = new Random(7); var alpha = "abcXYZ019+:%-._~/= &|\"^;$()";
        for (var i = 0; i < 5000; i++)
        {
            var raw = "roblox-player:1+launchmode:play+gameinfo:" + new string(Enumerable.Range(0, rnd.Next(1, 30)).Select(_ => alpha[rnd.Next(alpha.Length)]).ToArray()) + "+launchtime:1766000000000";
            try { Assert.DoesNotContain(raw.Length > 0 ? "\"" : "", LaunchRequest.Parse(raw).ToArgument(1766000000000)); }
            catch (UriException) { }
        }
    }
}

public class RedactorTests
{
    [Theory]
    [InlineData("_|WARNING:-DO-NOT-SHARE-THIS.--Sharing-this-will-allow-someone-to-log-in-as-you|_ABC")]
    [InlineData("roblox-player:1+launchmode:play+gameinfo:TICKET9999+launchtime:1")]
    [InlineData("args: RobloxPlayerBeta.exe -t TICKET9999 -j x")]
    [InlineData("Authorization: Bearer abcdef")]
    [InlineData("token ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("server 128.116.45.12 port 61645")]
    [InlineData("placelauncherurl:https%3A%2F%2Fx%3FaccessCode%3Dzzz")]
    public void ScrubsAndIsIdempotent(string s)
    {
        var o = Redactor.Scrub(s);
        Assert.NotEqual(s, o);
        Assert.DoesNotContain("TICKET9999", o); Assert.DoesNotContain("128.116", o); Assert.DoesNotContain("Bearer abc", o);
        Assert.DoesNotContain("ghp_", o); Assert.DoesNotContain("DO-NOT-SHARE", o); Assert.DoesNotContain("accessCode%3Dzzz", o);
        Assert.Equal(o, Redactor.Scrub(o));
    }

    [Fact] public void KeepsLocalIps() => Assert.Equal("127.0.0.1 192.168.1.5", Redactor.Scrub("127.0.0.1 192.168.1.5"));
}

[Collection("sandbox")] // the logger is global: never while another test starts a host
public class LoggingTests
{
    [Fact] public void FileSinkNeverContainsSecrets()
    {
        using var t = new TempDir();
        Halex.Core.RedactingFileSink.Init(t.Path, "Debug", 14);
        Serilog.Log.Information("launching roblox-player:1+launchmode:play+gameinfo:SECRETTICKET+launchtime:1766000000000 with -t SECRETTICKET2 for 128.116.5.5");
        Serilog.Log.Error(new InvalidOperationException("cookie _|WARNING:-DO-NOT-SHARE-THIS.abc|_xyz"), "boom");
        Serilog.Log.CloseAndFlush();
        var text = string.Join("\n", Directory.GetFiles(t.Path).Select(File.ReadAllText));
        Assert.Contains("launching", text);
        foreach (var bad in new[] { "SECRETTICKET", "128.116.5.5", "DO-NOT-SHARE" }) Assert.DoesNotContain(bad, text);
    }
}

public class RealLinkTests
{
    // Shape captured from a real roblox.com Play button click (ticket replaced): capital /Game/, extra query keys, no channel key.
    private const string Real =
        "roblox-player:1+launchmode:play+gameinfo:AbC-dEf_0123456789AbC-dEf_0123456789+launchtime:1797160075000" +
        "+placelauncherurl:https%3A%2F%2Fwww.roblox.com%2FGame%2FPlaceLauncher.ashx%3Frequest%3DRequestGame%26browserTrackerId%3D1797160074356002%26placeId%3D129521369040100%26isPlayTogetherGame%3Dfalse%26referredByPlayerId%3D0%26joinAttemptId%3D1c9e0301-170a-455e-97d8-dd47e958467a%26joinAttemptOrigin%3DPlayButton" +
        "+browsertrackerid:1797160074356002+robloxLocale:en_us+gameLocale:en_us+LaunchExp:InApp";

    [Fact] public void AcceptsRealBrowserLink()
    {
        var r = Halex.Core.LaunchRequest.Parse(Real);
        Assert.Equal(129521369040100L, r.PlaceId); Assert.False(r.IsPrivate);
        Assert.Contains("launchtime:1797160099999", r.ToArgument(1797160099999));
    }

    [Fact] public void StillRejectsLookalikeHostsAndPaths()
    {
        Assert.Throws<Halex.Core.UriException>(() => Halex.Core.LaunchRequest.Parse(Real.Replace("www.roblox.com", "www.roblox.com.evil.com")));
        Assert.Throws<Halex.Core.UriException>(() => Halex.Core.LaunchRequest.Parse(Real.Replace("%2FGame%2FPlaceLauncher.ashx", "%2Fadmin%2FPlaceLauncher.ashx")));
    }
}
