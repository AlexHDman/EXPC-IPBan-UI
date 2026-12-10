namespace EXPC.IPBanManager.Core;

// UI intent only: importing changes the private preset, never the operational configuration.
public sealed class TrustedApplyState
{
    private string[]? observed;
    public bool IsDirty { get; private set; }

    public void Observe(IEnumerable<string> addresses)
    {
        var next = addresses.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (observed != null && !observed.SequenceEqual(next)) IsDirty = true;
        observed = next;
    }

    public void Imported(bool effectiveListChanged) => IsDirty |= effectiveListChanged;
    public void Applied() => IsDirty = false;

    // Applying is a merge, not replacement. Extra operational addresses are deliberately retained.
    public bool HasChanges(IEnumerable<string> personal, IEnumerable<string> operational) =>
        IsDirty || personal.Except(operational, StringComparer.Ordinal).Any();
}
