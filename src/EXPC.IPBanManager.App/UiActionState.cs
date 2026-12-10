namespace EXPC.IPBanManager.App;

public enum UiActionPhase { Idle, Working, Success, Info, Warning, Error }

public sealed record ActionStatus(UiActionPhase Phase, string Title, string Message, string Action = "", string Page = "")
{
    public bool IsWorking => Phase == UiActionPhase.Working;
    public string Symbol => Phase switch
    {
        UiActionPhase.Working => "⟳",
        UiActionPhase.Success => "✓",
        UiActionPhase.Warning => "⚠",
        UiActionPhase.Error => "✕",
        _ => "—"
    };
    public string Color => Phase switch
    {
        UiActionPhase.Working => "#4BCBDD",
        UiActionPhase.Success => "#39E78C",
        UiActionPhase.Warning => "#EABA60",
        UiActionPhase.Error => "#D77780",
        _ => "#92ADB7"
    };
    public static ActionStatus Idle => new(UiActionPhase.Idle, L.Get("UI058"), L.Get("UI265"));
}

// Capture only immutable values. A later change to selection/input must not change a confirmation.
public sealed record UiActionRequest(string Page, string Action, string Title, string Argument = "", bool? StartService = null);
public sealed record PendingConfirmation(Guid Token, UiActionRequest Request, string Message, bool Danger);

// UI-thread state only. This class never invokes an operation or performs system I/O.
public sealed class UiActionState
{
    public static bool RequiresConfirmation(string action) => action is "force" or "do-remove";
    public bool ShowOperationStrip => IsBusy || Current.Phase == UiActionPhase.Error;
    private readonly Dictionary<string, ActionStatus> pages = new(StringComparer.Ordinal);
    public ActionStatus Current { get; private set; } = ActionStatus.Idle;
    public PendingConfirmation? Pending { get; private set; }
    public bool IsBusy => Current.IsWorking;

    public ActionStatus ForPage(string page) => pages.GetValueOrDefault(page, ActionStatus.Idle);

    public bool RequestConfirmation(UiActionRequest request, string message, bool danger = false)
    {
        if (IsBusy) return false;
        // A new request invalidates the previous token, even if the action and arguments are identical.
        CancelConfirmation(L.Get("UI266"));
        Pending = new(Guid.NewGuid(), request, message, danger);
        Set(new(danger ? UiActionPhase.Warning : UiActionPhase.Info, request.Title, message, request.Action, request.Page));
        return true;
    }

    public bool TryBegin(UiActionRequest request)
    {
        // Pending confirmation cannot be bypassed through the ordinary execution path.
        if (IsBusy || Pending != null) return false;
        Begin(request);
        return true;
    }

    public bool TryConfirm(Guid token, string currentPage, out UiActionRequest? request)
    {
        request = null;
        if (IsBusy || Pending == null || Pending.Token != token) return false;
        if (!string.Equals(Pending.Request.Page, currentPage, StringComparison.Ordinal))
        {
            CancelConfirmation(L.Get("UI267"));
            return false;
        }
        request = Pending.Request;
        Pending = null;
        Begin(request);
        return true;
    }

    public bool CancelConfirmation(string? message = null)
    {
        if (Pending == null) return false;
        var request = Pending.Request;
        Pending = null;
        Set(new(UiActionPhase.Info, request.Title, message ?? L.Get("UI268"), request.Action, request.Page));
        return true;
    }

    public bool Navigate(string page) => Pending != null && Pending.Request.Page != page
        && CancelConfirmation(L.Get("UI267"));

    public bool Progress(string message)
    {
        if (!IsBusy) return false;
        Set(Current with { Message = message });
        return true;
    }

    public bool Complete(UiActionPhase phase, string message)
    {
        if (!IsBusy) return false;
        if (phase is UiActionPhase.Idle or UiActionPhase.Working)
            throw new ArgumentOutOfRangeException(nameof(phase), "Completion must have a result state.");
        Set(Current with { Phase = phase, Message = message });
        return true;
    }

    public bool Report(UiActionPhase phase, string title, string message, string page, string action = "")
    {
        if (IsBusy || Pending != null) return false;
        if (phase == UiActionPhase.Working)
            throw new ArgumentOutOfRangeException(nameof(phase), "Use TryBegin to start an operation.");
        Set(new(phase, title, message, action, page));
        return true;
    }

    private void Begin(UiActionRequest request) => Set(new(UiActionPhase.Working, request.Title, L.Get("UI269"), request.Action, request.Page));
    private void Set(ActionStatus status)
    {
        Current = status;
        if (status.Page.Length > 0) pages[status.Page] = status;
    }
}
