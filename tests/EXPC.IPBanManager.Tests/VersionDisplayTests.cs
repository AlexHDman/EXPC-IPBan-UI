using EXPC.IPBanManager.Core;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class VersionDisplayTests
{
    [Theory]
    [InlineData("4.1.0+0123456789abcdef", "4.1.0")]
    [InlineData("4.1.0", "4.1.0")]
    [InlineData("v4_1_0", "4.1.0")]
    [InlineData("4.1.0.0+0123456789abcdef", "4.1.0")]
    [InlineData("4.1.0.12", "4.1.0")]
    [InlineData("—", "—")]
    [InlineData("Unknown", "UNKNOWN")]
    [InlineData(null, "UNKNOWN")]
    public void MainVersionContainsNoRevisionOrCommit(string? full, string expected) => Assert.Equal(expected, Versions.Display(full));

    [Fact]
    public void DiagnosticInformationalVersionIsPreserved()
    {
        const string full = "4.1.0+0123456789abcdef";
        var snapshot = new Snapshot { Version = full };
        Assert.Equal("4.1.0", snapshot.DisplayVersion);
        Assert.Equal(full, snapshot.Version);
        Assert.Equal("UP TO DATE", Versions.Decision(snapshot.Version, "4.1.0"));
    }
}
