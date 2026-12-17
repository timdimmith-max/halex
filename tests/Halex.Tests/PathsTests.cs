using Halex.Core;

namespace Halex.Tests;

public class PathsTests
{
    private readonly Paths _p = new(@"C:\x\Halex");

    [Fact] public void Layout() => Assert.Equal(@"C:\x\Halex\Versions", _p.Versions);

    [Fact] public void GoodGuid() =>
        Assert.Equal(@"C:\x\Halex\Versions\version-dd5930ab197f4590", _p.Version("version-dd5930ab197f4590"));

    [Theory]
    [InlineData(@"..\..\evil")]
    [InlineData("version-DD5930AB197F4590")]
    [InlineData("version-dd5930ab197f459")]
    [InlineData("")]
    public void BadGuid(string g) => Assert.Throws<ArgumentException>(() => _p.Version(g));
}
