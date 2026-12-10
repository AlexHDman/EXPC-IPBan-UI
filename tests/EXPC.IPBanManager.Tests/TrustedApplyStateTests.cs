using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Text;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class TrustedApplyStateTests
{
    private static readonly string[] Existing = ["192.0.2.10", "192.0.2.20", "198.51.100.30", "203.0.113.40"];

    [Theory]
    [InlineData("192.0.2.50", true)]
    [InlineData("192.0.2.10\n192.0.2.20\n198.51.100.30\n203.0.113.40", false)]
    [InlineData("192.0.2.10\n192.0.2.10", false)]
    [InlineData("invalid\n192.0.2.999", false)]
    [InlineData("192.0.2.50\ninvalid\n192.0.2.10", true)]
    [InlineData("192.0.2.50\n192.0.2.50", true)]
    [InlineData("", false)]
    public void ImportImmediatelyReevaluatesEffectiveMerge(string input, bool changed)
    {
        var state = new TrustedApplyState(); state.Observe(Existing);
        Assert.False(state.HasChanges(Existing, Existing));
        var imported = TrustedTextFile.Parse(Encoding.UTF8.GetBytes(input));
        var merged = Existing.Concat(imported.Addresses).Distinct().Order().ToArray();
        state.Observe(merged); state.Imported(merged.Length > Existing.Length);
        Assert.Equal(changed, state.IsDirty);
        Assert.Equal(changed, state.HasChanges(merged, Existing));
        Assert.Equal(4, Existing.Length); // Runtime configuration untouched.
    }

    [Fact] public void NoOpOrInvalidImportDoesNotEraseAlreadyPendingChanges()
    {
        var state = new TrustedApplyState(); state.Observe(Existing);
        state.Imported(true); state.Imported(false); state.Observe(Existing);
        Assert.True(state.HasChanges(Existing, Existing));
        state.Applied(); Assert.False(state.HasChanges(Existing, Existing));
    }

    [Fact] public void MergeKeepsOperationalExtrasAndDetectsMissingPersonalEntriesAfterRestart()
    {
        var state = new TrustedApplyState(); state.Observe(Existing);
        Assert.False(state.HasChanges(Existing, Existing.Append("192.0.2.60")));
        Assert.True(state.HasChanges(Existing, Existing.Take(3)));
    }
}
