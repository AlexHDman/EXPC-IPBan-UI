using EXPC.IPBanManager.App;
using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using Xunit;

namespace EXPC.IPBanManager.Tests;

[Collection("Language")]
public class OperationalInstall067Tests
{
    [Theory]
    [InlineData("install")][InlineData("protection")][InlineData("whitelist")]
    [InlineData("blocked")][InlineData("maintenance")][InlineData("system")]
    public void SharedOperationalLayoutUsesSideLogAndFallsBackWhenNarrow(string page)
    {
        Assert.True(OperationalLayout.UseSideLog(page, false, 1600));
        Assert.True(OperationalLayout.UseSideLog(page, false, OperationalLayout.MinimumSideWidth));
        Assert.False(OperationalLayout.UseSideLog(page, false, OperationalLayout.MinimumSideWidth - 1));
    }
    [Theory][InlineData("home", false)][InlineData("recent", false)][InlineData("blocked", true)]
    public void DashboardAndRecentHistoryKeepFullWidth(string page, bool recent) => Assert.False(OperationalLayout.UseSideLog(page, recent, 3000));

    [Theory]
    [InlineData(true, false, 0, RebootClassification.Hard)]
    [InlineData(false, true, 0, RebootClassification.Hard)]
    [InlineData(true, true, 2, RebootClassification.Hard)]
    [InlineData(true, false, 2, RebootClassification.Hard)]
    [InlineData(false, false, 2, RebootClassification.Soft)]
    [InlineData(false, false, 0, RebootClassification.None)]
    public void RebootClassificationIsEvidenceBased(bool cbs, bool update, int count, RebootClassification expected)
    {
        var evidence = new PendingRebootEvidence(cbs, update, count);
        Assert.Equal(expected, evidence.Classification);
        Assert.Equal(expected == RebootClassification.Hard, (new Snapshot { Reboot = evidence }).PendingReboot);
    }

    [Theory][InlineData("ru")][InlineData("en")]
    public void AbsentIPBanAndUnrelatedPFRODoNotSilentlyBlockInstall(string language)
    {
        try
        {
            L.SetLanguage(language);
            var reboot = PendingRebootProbe.Classify(false, false,
                [@"\??\C:\Windows\SystemTemp\SyntheticUpdate\update.exe", "", @"C:\Temp\AnotherVendor\old.bin", @"C:\Temp\AnotherVendor\new.bin"], Paths.Install);
            Assert.Equal(2, reboot.PFROCount); Assert.Equal(RebootClassification.Soft, reboot.Classification);
            var snapshot = new Snapshot { Reboot = reboot };
            Assert.False(snapshot.PendingReboot); Assert.True(InstallPresentation.Availability(snapshot).Enabled);
            Assert.NotEmpty(StatusPresentation.Reboot(snapshot).Text);
            Assert.DoesNotContain("SyntheticUpdate", reboot.Diagnostics); Assert.DoesNotContain("C:\\", reboot.Diagnostics);
        }
        finally { L.SetLanguage("ru"); }
    }

    [Theory][InlineData(@"\??\C:\Program Files\IPBan\ipban.sqlite")]
    [InlineData(@"!\??\C:\Program Files\IPBan\ipban.config")]
    [InlineData(@"\\?\C:\Program Files\IPBan\DigitalRuby.IPBan.exe")]
    public void PFROAffectingInstallationCannotBeIgnored(string path)
    {
        var evidence = PendingRebootProbe.Classify(false, false, [@"C:\Temp\synthetic.bin", path], Paths.Install);
        Assert.Equal(RebootClassification.Soft, evidence.Classification); Assert.True(evidence.AffectsIPBan);
        var snapshot = new Snapshot { Reboot = evidence }; Assert.True(snapshot.PendingReboot);
        Assert.False(InstallPresentation.Availability(snapshot).Enabled);
        Assert.Equal(L.Get("RebootIPBanQueued"), InstallPresentation.Availability(snapshot).Reason);
    }
    [Fact] public void PFROFolderMatchingUsesBoundaryNotSubstringAndEmptyQueueIsNone()
    {
        var evidence = PendingRebootProbe.Classify(false, false, [@"C:\Program Files\IPBan-other\test.bin", ""], Paths.Install);
        Assert.False(evidence.AffectsIPBan); Assert.False(evidence.BlocksIPBanFileMutation);
        Assert.Equal(RebootClassification.None, PendingRebootProbe.Classify(false, false, ["", ""], Paths.Install).Classification);
    }
    [Theory][InlineData("ru")][InlineData("en")]
    public void HardAndOtherInstallBlockersAlwaysExplainWhyAndNextAction(string language)
    {
        try
        {
            L.SetLanguage(language);
            foreach (var snapshot in new[] { new Snapshot { Reboot = new(true) }, new Snapshot { Reboot = new(false, true) },
                new Snapshot { PendingReboot = true }, new Snapshot { InstallerActive = true }, new Snapshot { Error = "SyntheticFailure" },
                new Snapshot { Folder = true }, ContractTests.Healthy })
            {
                var notice = InstallPresentation.Availability(snapshot);
                Assert.False(notice.Enabled); Assert.NotEmpty(notice.Reason); Assert.NotEmpty(notice.Next);
            }
        }
        finally { L.SetLanguage("ru"); }
    }
    [Fact] public void AbsentInstallationNeverHasInstallationPassFromACompletedProbe()
    {
        var snapshot = new Snapshot();
        Assert.Equal(InstallStageState.Ready, InstallPresentation.Stage(0, snapshot, true, ActionStatus.Idle));
        foreach (int index in Enumerable.Range(1, 5)) Assert.Equal(InstallStageState.NotStarted, InstallPresentation.Stage(index, snapshot, true, ActionStatus.Idle));
        Assert.Equal(InstallStageState.Running, InstallPresentation.Stage(1, snapshot, true, new(UiActionPhase.Working, "", "", "do-install")));
        Assert.Equal(InstallStageState.Fail, InstallPresentation.Stage(1, snapshot, true, new(UiActionPhase.Error, "", "", "do-install")));
        Assert.Equal(InstallStageState.NotStarted, InstallPresentation.Stage(1, snapshot, true, new(UiActionPhase.Success, "", "", "refresh")));
    }
    [Fact] public void ObservedInstalledPayloadRatherThanActionTextProvesInstallStage()
    {
        Assert.Equal(InstallStageState.Pass, InstallPresentation.Stage(1, ContractTests.Healthy, true, ActionStatus.Idle));
        Assert.Equal(InstallStageState.NotStarted, InstallPresentation.Stage(1, new Snapshot(), true, new(UiActionPhase.Success, "", "", "do-install")));
    }
}
