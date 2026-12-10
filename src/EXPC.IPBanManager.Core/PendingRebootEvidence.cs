namespace EXPC.IPBanManager.Core;

public enum RebootClassification { None, Soft, Hard }

// Evidence only. No queued filenames/user data are retained or logged.
public sealed record PendingRebootEvidence(bool CBS = false, bool WindowsUpdate = false, int PFROCount = 0, bool AffectsIPBan = false)
{
    public RebootClassification Classification => CBS || WindowsUpdate ? RebootClassification.Hard
        : PFROCount > 0 ? RebootClassification.Soft : RebootClassification.None;
    // Advisory file operations are not a blanket installation blocker. Operations queued against
    // the installation itself remain unsafe: a reboot could undo/replace a newly written payload.
    public bool BlocksIPBanFileMutation => Classification == RebootClassification.Hard || AffectsIPBan;
    public string Diagnostics => $"Classification={Classification}; CBS={CBS}; WindowsUpdate={WindowsUpdate}; PFRO={PFROCount > 0}; PFROCount={PFROCount}; AffectsIPBan={AffectsIPBan}";
}
