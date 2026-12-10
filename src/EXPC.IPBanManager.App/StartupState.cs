namespace EXPC.IPBanManager.App;

public enum StartupPhase { Initializing, Checking, Ready, Error }

// Presentation gate. A default/partial Snapshot is never evidence of a final state.
public sealed class StartupState
{
    public StartupPhase Phase { get; private set; } = StartupPhase.Initializing;
    public string Step { get; private set; } = L.Get("UI262");
    public bool IsBusy => Phase is StartupPhase.Initializing or StartupPhase.Checking;
    public bool CanUseState => Phase == StartupPhase.Ready;
    public string Badge => Phase switch { StartupPhase.Initializing => "INITIALIZING", StartupPhase.Checking => "CHECKING", StartupPhase.Error => "CHECK FAILED", _ => "" };
    public void Begin() { Phase = StartupPhase.Initializing; Step = L.Get("UI262"); }
    public void Checking(string step) { if (IsBusy) { Phase = StartupPhase.Checking; Step = step; } }
    public void Complete(bool success)
    {
        if (!IsBusy) return;
        Phase = success ? StartupPhase.Ready : StartupPhase.Error;
        Step = success ? L.Get("UI263") : L.Get("UI264");
    }
}
