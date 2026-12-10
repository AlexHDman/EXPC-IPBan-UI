namespace EXPC.IPBanManager.App;

// One shared layout policy. Recent history deliberately retains a full-width table.
public static class OperationalLayout
{
    public const double MinimumSideWidth = 1200;
    public static bool IsOperational(string page, bool recentHistory) => page is "install" or "protection" or "whitelist" or "maintenance" or "system"
        || page == "blocked" && !recentHistory;
    public static bool UseSideLog(string page, bool recentHistory, double availableWidth) =>
        IsOperational(page, recentHistory) && availableWidth >= MinimumSideWidth;
}
