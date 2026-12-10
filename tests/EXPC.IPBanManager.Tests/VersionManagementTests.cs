using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class VersionManagementTests
{
    private static VersionPackage Package(string v, VersionChannel channel) => new(v,channel,
        new("https://github.com/DigitalRuby/IPBan",new string('a',40),123,"https://github.com/DigitalRuby/IPBan/releases/download/"+v+"/package.zip",new string(v=="4.1.0"?'a':'b',64),PackageOrigin.OfficialRelease,true,false),true,true);
    private static VersionPackage Stable => Package("4.1.0",VersionChannel.Stable);
    private static VersionPackage Frontier => Package("4.2.0",VersionChannel.Frontier);
    private static CompatibilityAssessment Compatible => new(Stable.Provenance.SHA256,Frontier.Provenance.SHA256,true,true,true,"");
    private sealed class Lease(Action release) : IDisposable { public void Dispose() => release(); }
    private sealed class Host : IVersionSwitchHost
    {
        public readonly List<string> Stages=[];
        public string Failure=""; public bool Locked; public bool Verified=true; public bool BackupValid=true; public SwitchJournal? Journal;
        public string Data="config:192.0.2.10;permanent:203.0.113.10;dynamic:198.51.100.10;sqlite-history";
        public Task<IDisposable> AcquireExclusiveAsync() {if(Locked)throw new IOException("BUSY");Locked=true;return Task.FromResult<IDisposable>(new Lease(()=>Locked=false));}
        public Task<SwitchJournal?> ReadJournalAsync()=>Task.FromResult(Journal);
        public Task WriteJournalAsync(SwitchJournal j){Journal=j;return Task.CompletedTask;}
        public Task<bool> PreflightAsync(VersionPackage target)=>Task.FromResult(Failure!="preflight");
        private Task Step(string stage){Stages.Add(stage);if(Failure==stage)throw new IOException(stage);return Task.CompletedTask;}
        public Task StopAndReleaseAsync()=>Step("stop/scm/process/files");
        public async Task<RollbackSnapshot> BackupQuiescentAsync(){await Step("backup");return new("snapshot",Stable,"history",BackupValid);}
        public Task DeployPreservingDataAsync(VersionPackage t,RollbackSnapshot s)=>Step("deploy");
        public Task StartAsync()=>Step("start");
        public async Task<bool> VerifyAsync(VersionPackage t){await Step("verify");return Verified;}
    }
    [Fact] public void CatalogSeparatesChannelsAndUnavailableSourceIsNotReady()
    {
        var source=Frontier with {Available=false,IntegrityVerified=false};var catalog=new VersionCatalog([Stable,source]);
        Assert.Equal(Stable,catalog.Select(VersionChannel.Stable));Assert.Equal("BINARY_UNAVAILABLE",VersionCatalog.UnavailableReason(catalog.Select(VersionChannel.Frontier)));
        Assert.Equal("LAB_ONLY",VersionCatalog.UnavailableReason(Frontier with {Provenance=Frontier.Provenance with {Origin=PackageOrigin.UnofficialLocalLab}}));
    }
    [Fact] public async Task SuccessfulSwitchPreservesAllDataAndCommitsOnlyAfterVerify()
    {
        var h=new Host();string before=h.Data;var result=await VersionSwitchTransaction.RunAsync(h,Stable,Frontier,Compatible,true);
        Assert.True(result.Success);Assert.Equal(before,h.Data);Assert.Equal(["stop/scm/process/files","backup","deploy","start","verify"],h.Stages);Assert.Equal(SwitchStage.Completed,h.Journal!.Stage);
    }
    [Theory][InlineData("preflight")][InlineData("stop/scm/process/files")][InlineData("backup")][InlineData("deploy")][InlineData("start")][InlineData("verify")]
    public async Task FailureNeverDiscardsHistoryOrSilentlyRollsBack(string stage)
    {
        var h=new Host{Failure=stage};string before=h.Data;Assert.False((await VersionSwitchTransaction.RunAsync(h,Stable,Frontier,Compatible,true)).Success);
        Assert.Equal(before,h.Data);Assert.False(h.Locked);if(stage!="preflight")Assert.Equal(SwitchStage.Failed,h.Journal!.Stage);
    }
    [Theory][InlineData(false,true)][InlineData(true,false)]
    public async Task InvalidBackupOrFailedEnforcementCannotCommit(bool backup,bool verification)
    {
        var h=new Host{BackupValid=backup,Verified=verification};Assert.False((await VersionSwitchTransaction.RunAsync(h,Stable,Frontier,Compatible,true)).Success);Assert.NotEqual(SwitchStage.Completed,h.Journal!.Stage);
    }
    [Theory][InlineData(false,true)][InlineData(true,false)]
    public async Task NoConfirmationOrUnknownSchemaStopsBeforeService(bool confirmation,bool schema)
    {
        var h=new Host();Assert.False((await VersionSwitchTransaction.RunAsync(h,Stable,Frontier,Compatible with {DatabaseVerified=schema},confirmation)).Success);Assert.Empty(h.Stages);
    }
    [Fact] public async Task InterruptedTransactionRequiresReviewAndConcurrentEntryIsRejected()
    {
        var h=new Host{Journal=new(Guid.NewGuid(),"hash",SwitchStage.Deploy,DateTimeOffset.UtcNow)};
        Assert.False((await VersionSwitchTransaction.RunAsync(h,Stable,Frontier,Compatible,true)).Success);Assert.Empty(h.Stages);
        h.Locked=true;await Assert.ThrowsAsync<IOException>(()=>VersionSwitchTransaction.RunAsync(h,Stable,Frontier,Compatible,true));
    }
    [Fact] public void OfflineRollbackNeedsExactCompatibilityAndMustNotEraseNewBans()
    {
        var snapshot=new RollbackSnapshot("id",Stable,"old-history",true);
        var compatible=new CompatibilityAssessment(Frontier.Provenance.SHA256,Stable.Provenance.SHA256,true,true,true,"");
        Assert.Equal("",RollbackCoordinator.BlockReason(snapshot,"old-history",compatible,Frontier));
        Assert.Equal("NEW_HISTORY_REQUIRES_VERIFIED_MERGE",RollbackCoordinator.BlockReason(snapshot,"new-history",compatible,Frontier));
        Assert.Equal("COMPATIBILITY_UNKNOWN",RollbackCoordinator.BlockReason(snapshot,"old-history",compatible with {DatabaseVerified=false},Frontier));
    }
    [Theory][InlineData(null,VersionHealthState.Unknown)][InlineData(false,VersionHealthState.Critical)][InlineData(true,VersionHealthState.Ready)]
    public void NoBansIsReadyButUnreadableSqliteIsNeverHealthy(bool? database,VersionHealthState expected)
    {
        var now=DateTimeOffset.UtcNow;var s=ContractTests.Healthy with {ProcessExists=true,ProcessIdentityValid=true,Whitelist=[],Blacklist=[],Firewall=new(true,false,false,[],[],true)};
        Assert.Equal(expected,VersionHealthProbe.Evaluate(new(s,"4.1.0","4.1.0",database,true,0,now),now).State);
    }
    [Fact] public async Task CacheRejectsUnverifiedProvenanceAndJournalPersistsAcrossInstances()
    {
        var root=FindRoot();var path=Path.Combine(root,"artifacts","test-fixtures","versions-"+Guid.NewGuid().ToString("N"));
        using var identity=System.Security.Principal.WindowsIdentity.GetCurrent();
        if(new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator)) {
            var cache=new PackageCache(path);
            await Assert.ThrowsAsync<InvalidDataException>(()=>cache.ImportAsync(Stable with {Provenance=Stable.Provenance with {OfficialMetadataVerified=false}},"unused"));
        } else Assert.Throws<UnauthorizedAccessException>(()=>new PackageCache(path));
        var fixture=new FixtureDirectory(path);var store=new VersionTransactionStore(fixture);
        using(var lease=store.AcquireExclusive()){Assert.Throws<IOException>(()=>store.AcquireExclusive());await store.WriteAsync(new(Guid.NewGuid(),Stable.Provenance.SHA256,SwitchStage.Deploy,DateTimeOffset.UtcNow));}
        Assert.Equal(SwitchStage.Deploy,(await new VersionTransactionStore(fixture).ReadAsync())!.Stage);
    }
    private sealed class FixtureDirectory(string path) : IProtectedVersionDirectory
    {
        public string Root {get;}=Directory.CreateDirectory(path).FullName;
        public void AssertProtected(){if(!Root.StartsWith(Path.Combine(FindRoot(),"artifacts","test-fixtures")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Fixture boundary");}
    }
    private static string FindRoot(){var d=new DirectoryInfo(AppContext.BaseDirectory);while(d!=null&&!File.Exists(Path.Combine(d.FullName,"EXPC-IPBan.sln")))d=d.Parent;return d!.FullName;}
}
