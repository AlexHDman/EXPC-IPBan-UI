using EXPC.IPBanManager.Core;

namespace EXPC.IPBanManager.App;

public enum InstallStageState { NotStarted, Ready, Running, Pass, Attention, Fail }
public sealed record InstallAvailability(bool Enabled, string Reason, string Next);

public static class InstallPresentation
{
    public static InstallAvailability Availability(Snapshot s)
    {
        if (s.Error.Length > 0 || !s.Service.IdentityValid || s.Classification == InstallationState.UNKNOWN)
            return new(false, L.Get("UI023"), L.Get("InstallNextCheck"));
        if (s.InstallerActive) return new(false, L.Get("UI024"), L.Get("InstallNextInstaller"));
        if (s.PendingReboot) return new(false, L.Get(s.Reboot.AffectsIPBan && s.Reboot.Classification != RebootClassification.Hard ? "RebootIPBanQueued" : "InstallHardReboot"), L.Get("InstallNextReboot"));
        if (s.Classification == InstallationState.HEALTHY) return new(false, L.Get("UI191"), L.Get("InstallNextProtection"));
        if (s.Classification != InstallationState.NOT_INSTALLED) return new(false, L.Get("UI192"), L.Get("InstallNextRecovery"));
        return new(true, "", "");
    }

    public static InstallStageState Stage(int index, Snapshot s, bool stateReady, ActionStatus action)
    {
        if (index is < 0 or > 5) throw new ArgumentOutOfRangeException(nameof(index));
        bool installed = s.Classification == InstallationState.HEALTHY;
        if (index == 0) return stateReady && s.Error.Length == 0 && !s.PendingReboot && !s.InstallerActive
            ? InstallStageState.Ready : InstallStageState.Attention;
        if (index == 1 && action.Action == "do-install")
        {
            if (action.IsWorking) return InstallStageState.Running;
            if (action.Phase == UiActionPhase.Error) return InstallStageState.Fail;
        }
        if (!installed) return s.Classification == InstallationState.NOT_INSTALLED ? InstallStageState.NotStarted : InstallStageState.Attention;
        return index switch
        {
            1 => InstallStageState.Pass,
            2 => s.Whitelist.Length > 0 ? InstallStageState.Pass : InstallStageState.NotStarted,
            3 => s.PolicyValid ? InstallStageState.Pass : InstallStageState.NotStarted,
            4 => s.Overall is "PROTECTED" or "READY" ? InstallStageState.Pass : InstallStageState.Attention,
            _ => s.Protected ? InstallStageState.Pass : InstallStageState.Ready
        };
    }
    public static StatusText Status(InstallStageState state) => new(L.Get("InstallStage." + state), state switch
    {
        InstallStageState.Pass => StatusTone.Pass,
        InstallStageState.Attention => StatusTone.Warning,
        InstallStageState.Fail => StatusTone.Error,
        InstallStageState.Ready or InstallStageState.Running => StatusTone.Value,
        _ => StatusTone.Neutral
    });
}
