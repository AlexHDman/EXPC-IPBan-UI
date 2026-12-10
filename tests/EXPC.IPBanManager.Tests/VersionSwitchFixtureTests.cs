using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.Security.Cryptography;
using Xunit;

namespace EXPC.IPBanManager.Tests;

// Disposable file adapter only. Never talks to SCM, Firewall, installed IPBan or a live SQLite DB.
public class VersionSwitchFixtureTests
{
    private static VersionPackage Package(string version) => new(version,version=="4.1.0"?VersionChannel.Stable:VersionChannel.Frontier,
        new("https://github.com/DigitalRuby/IPBan",new string('a',40),123,"https://github.com/DigitalRuby/IPBan/releases/download/"+version+"/fixture.zip",
            Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(version))),PackageOrigin.OfficialRelease,true,false),true,true);
    private static CompatibilityAssessment Compatible(VersionPackage from,VersionPackage to) => new(from.Provenance.SHA256,to.Provenance.SHA256,true,true,true,"SYNTHETIC_FIXTURE_ONLY");
    private sealed class Host : IVersionSwitchHost,IProtectedVersionDirectory
    {
        public string Root {get;}
        public readonly VersionTransactionStore Store;
        public bool Running=true;
        public bool FailDeployment;
        public RollbackSnapshot? Snapshot;
        private readonly string boundary;
        private readonly VersionPackage initial=Package("4.1.0");
        public Host()
        {
            var root=new DirectoryInfo(AppContext.BaseDirectory);
            while(root.Parent!=null&&!File.Exists(Path.Combine(root.FullName,"EXPC-IPBan.sln")))root=root.Parent;
            boundary=Path.Combine(root.FullName,"artifacts","test-fixtures")+Path.DirectorySeparatorChar;
            Root=Directory.CreateDirectory(Path.Combine(boundary,"switch-"+Guid.NewGuid().ToString("N"))).FullName;
            Store=new(this);
            File.WriteAllText(Path.Combine(Root,"DigitalRuby.IPBan.exe"),"4.1.0");
            File.WriteAllText(Path.Combine(Root,"ipban.config"),"<config trusted='192.0.2.10' permanent='203.0.113.20'/>");
            // Opaque history fixture, not proof of SQLite schema compatibility.
            File.WriteAllText(Path.Combine(Root,"ipban.sqlite"),"history:dynamic=198.51.100.10;escalation=2");
            File.WriteAllText(Path.Combine(Root,"service.fixture"),"one-service;identity=pinned");
            File.WriteAllText(Path.Combine(Root,"firewall.fixture"),"whitelist;blacklist;dynamic");
        }
        public void AssertProtected(){if(!Path.GetFullPath(Root).StartsWith(boundary,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("FIXTURE_BOUNDARY");}
        public string History => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Root,"ipban.sqlite"))));
        public Dictionary<string,string> Data() => new[]{"ipban.config","ipban.sqlite","service.fixture","firewall.fixture"}.ToDictionary(x=>x,x=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(Root,x)))));
        public Task<IDisposable> AcquireExclusiveAsync()=>Task.FromResult(Store.AcquireExclusive());
        public Task<SwitchJournal?> ReadJournalAsync()=>Store.ReadAsync();
        public Task WriteJournalAsync(SwitchJournal journal)=>Store.WriteAsync(journal);
        public Task<bool> PreflightAsync(VersionPackage target)=>Task.FromResult(Running&&File.Exists(Path.Combine(Root,"ipban.config")));
        public Task StopAndReleaseAsync(){Running=false;return Task.CompletedTask;}
        public Task<RollbackSnapshot> BackupQuiescentAsync()
        {
            Assert.False(Running);
            string backup=Directory.CreateDirectory(Path.Combine(Root,"snapshot-"+Guid.NewGuid().ToString("N"))).FullName;
            foreach(string file in Data().Keys.Append("DigitalRuby.IPBan.exe"))File.Copy(Path.Combine(Root,file),Path.Combine(backup,file));
            Snapshot=new(backup,initial,History,true);return Task.FromResult(Snapshot);
        }
        public Task DeployPreservingDataAsync(VersionPackage target,RollbackSnapshot backup)
        {
            Assert.False(Running);Assert.True(Directory.Exists(backup.Id));
            string temp=Path.Combine(Root,"binary.pending");File.WriteAllText(temp,target.Version);
            if(FailDeployment)throw new IOException("FIXTURE_DISK_FAILURE");
            File.Move(temp,Path.Combine(Root,"DigitalRuby.IPBan.exe"),true);return Task.CompletedTask;
        }
        public Task StartAsync(){Running=true;return Task.CompletedTask;}
        public Task<bool> VerifyAsync(VersionPackage target)=>Task.FromResult(Running&&File.ReadAllText(Path.Combine(Root,"DigitalRuby.IPBan.exe"))==target.Version);
    }
    [Fact] public async Task OfflineSwitchAndRollbackPreserveEveryOperationalFileByteForByte()
    {
        var host=new Host();var before=host.Data();var stable=Package("4.1.0");var frontier=Package("4.2.0");
        Assert.True((await VersionSwitchTransaction.RunAsync(host,stable,frontier,Compatible(stable,frontier),true)).Success);
        var snapshot=host.Snapshot!;
        Assert.Equal(before.OrderBy(x=>x.Key),host.Data().OrderBy(x=>x.Key));
        Assert.True((await RollbackCoordinator.RunAsync(host,snapshot,host.History,Compatible(frontier,stable),frontier,true)).Success);
        Assert.Equal("4.1.0",File.ReadAllText(Path.Combine(host.Root,"DigitalRuby.IPBan.exe")));
        Assert.Equal(before.OrderBy(x=>x.Key),host.Data().OrderBy(x=>x.Key));
        Assert.Equal(SwitchStage.Completed,(await new VersionTransactionStore(host).ReadAsync())!.Stage);
    }
    [Fact] public async Task NewHistoryBlocksRollbackWithoutTouchingFilesOrStoppingService()
    {
        var host=new Host();var stable=Package("4.1.0");var frontier=Package("4.2.0");
        Assert.True((await VersionSwitchTransaction.RunAsync(host,stable,frontier,Compatible(stable,frontier),true)).Success);
        File.AppendAllText(Path.Combine(host.Root,"ipban.sqlite"),";new-ban=203.0.113.30");var before=host.Data();
        var result=await RollbackCoordinator.RunAsync(host,host.Snapshot!,host.History,Compatible(frontier,stable),frontier,true);
        Assert.False(result.Success);Assert.Contains("NEW_HISTORY",result.Message);Assert.True(host.Running);
        Assert.Equal(before.OrderBy(x=>x.Key),host.Data().OrderBy(x=>x.Key));
        Assert.Equal("4.2.0",File.ReadAllText(Path.Combine(host.Root,"DigitalRuby.IPBan.exe")));
    }
    [Fact] public async Task FailedDeployRetainsCompleteBackupAndDataAndRequiresExplicitReview()
    {
        var host=new Host{FailDeployment=true};var before=host.Data();var stable=Package("4.1.0");var frontier=Package("4.2.0");
        Assert.False((await VersionSwitchTransaction.RunAsync(host,stable,frontier,Compatible(stable,frontier),true)).Success);
        Assert.Equal(before.OrderBy(x=>x.Key),host.Data().OrderBy(x=>x.Key));Assert.False(host.Running);
        Assert.Equal("4.1.0",File.ReadAllText(Path.Combine(host.Snapshot!.Id,"DigitalRuby.IPBan.exe")));
        Assert.Equal(SwitchStage.Failed,(await host.Store.ReadAsync())!.Stage);
        Assert.Contains("REQUIRES_REVIEW",(await VersionSwitchTransaction.RunAsync(host,stable,frontier,Compatible(stable,frontier),true)).Message);
    }
}
