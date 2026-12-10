using EXPC.IPBanManager.App;
using EXPC.IPBanManager.Core;
using System.Windows;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class StartupTests
{
    [Fact] public void InitialSnapshotNeverAuthorizesFinalPresentation()
    {
        var state = new StartupState(); Assert.Equal(StartupPhase.Initializing, state.Phase);
        Assert.True(state.IsBusy); Assert.False(state.CanUseState); Assert.Equal("INITIALIZING", state.Badge);
        state.Checking("Service"); Assert.Equal("CHECKING", state.Badge); Assert.False(state.CanUseState);
        state.Complete(true); Assert.True(state.CanUseState); Assert.False(state.IsBusy); Assert.Equal("", state.Badge);
        state.Checking("Late progress"); Assert.Equal(StartupPhase.Ready, state.Phase);
    }
    [Fact] public void FailedProbeCannotRevealDefaultNotInstalledAndCanRetry()
    {
        var state = new StartupState(); state.Checking("Config"); state.Complete(false);
        Assert.Equal(StartupPhase.Error, state.Phase); Assert.False(state.CanUseState); Assert.False(state.IsBusy);
        Assert.Equal("CHECK FAILED", state.Badge); state.Checking("Late report"); Assert.Equal(StartupPhase.Error, state.Phase);
        state.Begin(); Assert.True(state.IsBusy); state.Complete(true); Assert.True(state.CanUseState);
    }
    [Fact] public void RingStartsAndStopsAnimationWithoutPercentage() => ThemeRegressionTests.Sta(() =>
    {
        var ring = new StartupIndicator(); Assert.Equal(Visibility.Collapsed, ring.Visibility);
        ring.SetActive(true); Assert.Equal(Visibility.Visible, ring.Visibility); Assert.True(ring.RenderTransform.HasAnimatedProperties);
        ring.SetActive(false); Assert.Equal(Visibility.Collapsed, ring.Visibility); Assert.False(ring.RenderTransform.HasAnimatedProperties);
    });
    [Fact] public void RebootExplanationContainsReasonStatusAndNextActionWithoutChangingGuards()
    {
        var snapshot = new Snapshot { PendingReboot = true };
        var notice = RecoveryPresentation.BlockNotice(snapshot);
        Assert.NotNull(notice); Assert.Equal("Pending reboot", notice.Status);
        Assert.Contains("перезагрузка Windows", notice.Reason); Assert.Contains("Обновить диагностику", notice.Next);
        Assert.All(RecoveryPresentation.Describe(snapshot).Options, option => Assert.False(option.Enabled));
    }
    [Fact] public void UnknownProbeReasonTakesPriorityOverReboot()
    {
        var notice = RecoveryPresentation.BlockNotice(new Snapshot { PendingReboot = true, Error = "Synthetic error" });
        Assert.NotNull(notice); Assert.NotEqual("Pending reboot", notice.Status); Assert.Contains("UNKNOWN", notice.Reason);
    }
}
