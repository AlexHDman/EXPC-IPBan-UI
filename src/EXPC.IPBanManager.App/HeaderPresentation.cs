using EXPC.IPBanManager.Core;

namespace EXPC.IPBanManager.App;

// Header wording only; service identity, health and policy classification stay authoritative.
public static class HeaderPresentation
{
    public static StatusText Service(Snapshot snapshot)
    {
        var status = StatusPresentation.Service(snapshot);
        return status.Tone == StatusTone.Active ? new(L.Get("HeaderRunning"), StatusTone.Pass) : status;
    }

    public static StatusText Policy(Snapshot snapshot)
    {
        var status = StatusPresentation.Policy(snapshot);
        return status.Tone == StatusTone.Pass ? new(L.Get("HeaderPolicyActive"), StatusTone.Pass) :
            new(status.Text[..2] + "6-24-30: " + L.Display(status.Text[2..]), status.Tone);
    }

    public static string Version(Snapshot snapshot) => snapshot.DisplayVersion is "—" or "UNKNOWN" ? "—" : "v" + snapshot.DisplayVersion;
}
