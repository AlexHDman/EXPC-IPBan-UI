namespace EXPC.IPBanManager.Core;

public enum VersionChannel { Stable, Frontier }
public enum PackageOrigin { OfficialRelease, UnofficialLocalLab }
public sealed record PackageProvenance(string Repository, string Commit, long ReleaseId, string AssetUrl,
    string SHA256, PackageOrigin Origin, bool OfficialMetadataVerified, bool PublisherSignatureVerified);
public sealed record VersionPackage(string Version, VersionChannel Channel, PackageProvenance Provenance, bool Available, bool IntegrityVerified);
public sealed class VersionCatalog(IEnumerable<VersionPackage> packages)
{
    public VersionPackage? Select(VersionChannel channel) => packages.Where(p => p.Channel == channel)
        .OrderByDescending(p => Versions.Parse(p.Version)).FirstOrDefault();
    public static string UnavailableReason(VersionPackage? p) => p == null || !p.Available ? "BINARY_UNAVAILABLE" :
        p.Provenance.Origin != PackageOrigin.OfficialRelease ? "LAB_ONLY" : !p.IntegrityVerified || !p.Provenance.OfficialMetadataVerified ? "PACKAGE_UNVERIFIED" : "";
}
public sealed record CompatibilityAssessment(string SourcePackageHash, string TargetPackageHash,
    bool ConfigurationVerified, bool DatabaseVerified, bool HistoryPreserved, string Reason)
{
    public bool Allows(VersionPackage from, VersionPackage to) => ConfigurationVerified && DatabaseVerified && HistoryPreserved &&
        SourcePackageHash == from.Provenance.SHA256 && TargetPackageHash == to.Provenance.SHA256;
}
public sealed record RollbackSnapshot(string Id, VersionPackage Package, string DatabaseHistoryHash, bool BackupVerified);
public static class RollbackCoordinator
{
    public static Task<OperationResult> RunAsync(IVersionSwitchHost host, RollbackSnapshot snapshot, string currentHistoryHash,
        CompatibilityAssessment compatibility, VersionPackage current, bool administratorConfirmed)
    {
        string reason = BlockReason(snapshot, currentHistoryHash, compatibility, current);
        return reason.Length > 0 ? Task.FromResult(new OperationResult(false, reason)) :
            VersionSwitchTransaction.RunAsync(host, current, snapshot.Package, compatibility, administratorConfirmed);
    }
    public static string BlockReason(RollbackSnapshot snapshot, string currentHistoryHash, CompatibilityAssessment compatibility, VersionPackage current) =>
        !snapshot.BackupVerified ? "BACKUP_INVALID" : VersionCatalog.UnavailableReason(snapshot.Package) is { Length: > 0 } reason ? reason :
        !compatibility.Allows(current, snapshot.Package) ? "COMPATIBILITY_UNKNOWN" :
        currentHistoryHash != snapshot.DatabaseHistoryHash ? "NEW_HISTORY_REQUIRES_VERIFIED_MERGE" : "";
}
public enum SwitchStage { Preflight, Stopping, Backup, Deploy, Start, Verify, Completed, Failed, Interrupted }
public sealed record SwitchJournal(Guid Id, string TargetHash, SwitchStage Stage, DateTimeOffset At, string Reason = "",
    string? SourceHash = null, string? RollbackSnapshotId = null, string? HistoryHash = null);
public interface IVersionSwitchHost
{
    Task<IDisposable> AcquireExclusiveAsync();
    Task<SwitchJournal?> ReadJournalAsync();
    Task WriteJournalAsync(SwitchJournal journal);
    // Adapter must check identity, disk, conflicts, rollback and independently observed current state.
    Task<bool> PreflightAsync(VersionPackage target);
    // Production adapter must delegate to existing ShutdownLifecycle (SCM + process + handles).
    Task StopAndReleaseAsync();
    Task<RollbackSnapshot> BackupQuiescentAsync();
    Task DeployPreservingDataAsync(VersionPackage target, RollbackSnapshot backup);
    Task StartAsync();
    // Exact version/identity, config, SQLite, EventLog and independent Firewall families required.
    Task<bool> VerifyAsync(VersionPackage target);
}
// Deliberately no production adapter: mocks/lab only until actual compatibility is certified.
public static class VersionSwitchTransaction
{
    public static async Task<OperationResult> RunAsync(IVersionSwitchHost host, VersionPackage from, VersionPackage target,
        CompatibilityAssessment compatibility, bool administratorConfirmed)
    {
        using var lease = await host.AcquireExclusiveAsync();
        var pending = await host.ReadJournalAsync();
        if (pending != null && pending.Stage is not (SwitchStage.Completed)) return new(false, "INTERRUPTED_TRANSACTION_REQUIRES_REVIEW");
        string reason = VersionCatalog.UnavailableReason(target);
        if (!administratorConfirmed || reason.Length > 0 || !compatibility.Allows(from, target))
            return new(false, !administratorConfirmed ? "ADMIN_CONFIRMATION_REQUIRED" : reason.Length > 0 ? reason : "COMPATIBILITY_UNKNOWN");
        if (!await host.PreflightAsync(target)) return new(false, "PREFLIGHT_FAILED");
        var journal = new SwitchJournal(Guid.NewGuid(), target.Provenance.SHA256, SwitchStage.Preflight, DateTimeOffset.UtcNow, SourceHash: from.Provenance.SHA256);
        try
        {
            await Stage(SwitchStage.Stopping); await host.StopAndReleaseAsync();
            await Stage(SwitchStage.Backup); var backup = await host.BackupQuiescentAsync();
            if (!backup.BackupVerified) throw new InvalidDataException("BACKUP_INVALID");
            journal = journal with { RollbackSnapshotId = backup.Id, HistoryHash = backup.DatabaseHistoryHash };
            await host.WriteJournalAsync(journal);
            await Stage(SwitchStage.Deploy); await host.DeployPreservingDataAsync(target, backup);
            await Stage(SwitchStage.Start); await host.StartAsync();
            await Stage(SwitchStage.Verify);
            if (!await host.VerifyAsync(target)) throw new InvalidDataException("TARGET_VERIFICATION_FAILED");
            await Stage(SwitchStage.Completed); return new(true, "VERSION_SWITCH_VERIFIED");
        }
        catch (Exception)
        {
            // Do not silently restore an older DB or guess that restart/rollback is safe.
            await host.WriteJournalAsync(journal with { Stage = SwitchStage.Failed, At = DateTimeOffset.UtcNow, Reason = "STAGE_FAILED:" + journal.Stage });
            return new(false, "VERSION_SWITCH_FAILED:" + journal.Stage);
        }
        async Task Stage(SwitchStage stage) { journal = journal with { Stage = stage, At = DateTimeOffset.UtcNow }; await host.WriteJournalAsync(journal); }
    }
}
public enum VersionHealthState { Healthy, Ready, Warning, Critical, Unknown }
public sealed record VersionHealthEvidence(Snapshot Snapshot, string? ActualRunningVersion, string ExpectedVersion,
    bool? SqliteReadable, bool? EventLogReadable, int? RecentProcessRestarts, DateTimeOffset ObservedAt);
public sealed record VersionHealthResult(VersionHealthState State, string[] Reasons, DateTimeOffset ObservedAt);
public interface IVersionHealthProbe { Task<VersionHealthResult> CheckAsync(CancellationToken cancellationToken); }
public static class VersionHealthProbe
{
    public static VersionHealthResult Evaluate(VersionHealthEvidence e, DateTimeOffset now)
    {
        VersionHealthResult Result(VersionHealthState state, string code) => new(state, [code], e.ObservedAt);
        var s = e.Snapshot;
        if (s.Service.State == "Stopped") return Result(VersionHealthState.Critical, "SERVICE_STOPPED");
        if (s.Service.State != "Running" || e.ActualRunningVersion == null || s.Error.Length > 0 || e.ObservedAt > now || now-e.ObservedAt > TimeSpan.FromSeconds(65))
            return Result(VersionHealthState.Unknown, "EVIDENCE_UNAVAILABLE_OR_STALE");
        if (!s.Service.IdentityValid || !s.ProcessIdentityValid || !s.ProcessExists || Versions.Parse(e.ActualRunningVersion) == null || Versions.Parse(e.ExpectedVersion) == null || Versions.Parse(e.ActualRunningVersion) != Versions.Parse(e.ExpectedVersion))
            return Result(VersionHealthState.Critical, "PROCESS_IDENTITY_OR_VERSION");
        if (!s.ConfigValid || e.SqliteReadable == false || e.EventLogReadable == false || e.RecentProcessRestarts >= 3)
            return Result(VersionHealthState.Critical, "CONFIG_DATABASE_EVENTLOG_OR_RESTART_LOOP");
        if (e.SqliteReadable == null || e.EventLogReadable == null || e.RecentProcessRestarts == null)
            return Result(VersionHealthState.Unknown, "HEALTH_EVIDENCE_UNAVAILABLE");
        if (s.Whitelist.Any(ip => s.Blacklist.Concat(s.CurrentBans.Active(now).Select(b => b.Address)).Any(b => AddressCoverage.Covers(ip,[b]))))
            return Result(VersionHealthState.Warning, "TRUSTED_BLOCK_CONFLICT");
        var health = ProtectionHealth.Enforcement(s, now);
        return Result(health.State switch { EnforcementState.Unverified => VersionHealthState.Unknown, EnforcementState.Degraded => VersionHealthState.Warning,
            EnforcementState.Ready => VersionHealthState.Ready, _ => VersionHealthState.Healthy }, health.Reason);
    }
}
