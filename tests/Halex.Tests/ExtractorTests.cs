using Halex.Core;

namespace Halex.Tests;

public class ExtractorTests
{
    private static readonly ExtractLimits L = new(1000, 10 << 20, 50 << 20);

    [Fact] public void ExtractsNormalAndRootedDirEntries()
    {
        using var t = new TempDir();
        var zip = Zips.Write(t.Path, "a.zip", Zips.Make(("/", ""), ("/sub/", ""), ("sub/a.txt", "hi"), ("b.txt", "yo")));
        SafeExtractor.Extract(zip, t.Combine("out"), L);
        Assert.Equal("hi", File.ReadAllText(t.Combine("out", "sub", "a.txt")));
        Assert.True(File.Exists(t.Combine("out", "b.txt")));
    }

    public static IEnumerable<object[]> Evil() =>
    [
        ["../evil.txt"], ["..\\evil.txt"], ["a/../../evil.txt"], ["/abs.txt"], ["\\abs.txt"], ["C:\\evil.txt"], ["C:evil.txt"],
        ["\\\\server\\share\\x.txt"], ["x.txt:stream"], ["CON.txt"], ["sub/NUL"], ["COM1"], ["trail."], ["trail "], ["a\0b.txt"], ["a/./../../x"],
    ];

    [Theory, MemberData(nameof(Evil))]
    public void RejectsAndWritesNothingOutside(string name)
    {
        using var t = new TempDir();
        var zip = Zips.Write(t.Path, "e.zip", Zips.Make((name, "pwn")));
        var out_ = t.Combine("out");
        Assert.Throws<ExtractionException>(() => SafeExtractor.Extract(zip, out_, L));
        Assert.Empty(Directory.EnumerateFiles(t.Path, "evil*", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(t.Path, "abs*", SearchOption.AllDirectories));
    }

    [Fact] public void RejectsPrefixSiblingTrick()
    {
        using var t = new TempDir();
        var zip = Zips.Write(t.Path, "e.zip", Zips.Make(("..\\out-evil\\x.txt", "pwn")));
        Assert.Throws<ExtractionException>(() => SafeExtractor.Extract(zip, t.Combine("out"), L));
        Assert.False(Directory.Exists(t.Combine("out-evil")));
    }

    [Fact] public void RejectsCaseDuplicates()
    {
        using var t = new TempDir();
        var zip = Zips.Write(t.Path, "d.zip", Zips.Make(("A.txt", "1"), ("a.txt", "2")));
        Assert.Throws<ExtractionException>(() => SafeExtractor.Extract(zip, t.Combine("out"), L));
    }

    [Fact] public void RejectsBombRatioAndTotals()
    {
        using var t = new TempDir();
        var zip = Zips.Write(t.Path, "b.zip", Zips.Make(("zeros.bin", new byte[8 << 20])));
        Assert.Throws<ExtractionException>(() => SafeExtractor.Extract(zip, t.Combine("o1"), L));            // ratio
        Assert.Throws<ExtractionException>(() => SafeExtractor.Extract(zip, t.Combine("o2"), new(10, 20 << 20, 1 << 20, 100000))); // total
        Assert.Throws<ExtractionException>(() => SafeExtractor.Extract(zip, t.Combine("o3"), new(10, 1 << 20, 50 << 20, 100000)));  // per-file
        Assert.Throws<ExtractionException>(() => SafeExtractor.Extract(zip, t.Combine("o4"), new(0, 20 << 20, 50 << 20)));          // entries
    }

    [Fact] public void RefusesReparsePointInPath()
    {
        using var t = new TempDir();
        var outside = t.Combine("outside"); Directory.CreateDirectory(outside);
        var root = t.Combine("out"); Directory.CreateDirectory(root);
        try { Directory.CreateSymbolicLink(Path.Combine(root, "link"), outside); } catch (Exception) { return; } // symlink privilege not available: skip
        var zip = Zips.Write(t.Path, "r.zip", Zips.Make(("link/pwn.txt", "x")));
        Assert.Throws<ExtractionException>(() => SafeExtractor.Extract(zip, root, L));
        Assert.Empty(Directory.GetFiles(outside));
    }
}
