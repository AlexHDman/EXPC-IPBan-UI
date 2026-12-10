using EXPC.IPBanManager.Infrastructure.Windows;
using System.Diagnostics;
using System.Text;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class TrustedPresetTests
{
    private static string FixturePath()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        Assert.NotNull(root);
        return Path.Combine(root.FullName, "artifacts", "test-fixtures", "preset-" + Guid.NewGuid().ToString("N"), "trusted-ips.local.json");
    }

    private static TrustedPresetStore WithJson(string content)
    {
        var store = new TrustedPresetStore(FixturePath());
        Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
        File.WriteAllText(store.FilePath, content, new UTF8Encoding(false));
        return store;
    }

    [Fact]
    public void DefaultPathIsPrivateRuntimeOnly()
    {
        var store = new TrustedPresetStore();
        Assert.Equal(Path.Combine(Paths.Data, "trusted-ips.local.json"), store.FilePath);
        // Do not load or create the actual machine's private preset in tests.
    }

    [Fact]
    public void AbsentFileIsEmptyAndDoesNotCreateDirectory()
    {
        var store = new TrustedPresetStore(FixturePath());
        Assert.Empty(store.Load()); Assert.False(store.Remove("192.0.2.10"));
        Assert.False(Directory.Exists(Path.GetDirectoryName(store.FilePath)));
    }

    [Fact]
    public void AddCreatesJsonAndFreshStoreReadsIt()
    {
        var store = new TrustedPresetStore(FixturePath());
        Assert.True(store.Add("192.0.2.10"));
        Assert.Equal(["192.0.2.10"], new TrustedPresetStore(store.FilePath).Load());
        Assert.Contains("\"addresses\"", File.ReadAllText(store.FilePath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(store.FilePath)!, "*.tmp"));
    }

    [Fact]
    public void DuplicateAddAndAbsentRemoveAreIdempotentWithoutRewrite()
    {
        var store = WithJson("{\"addresses\": [\"192.0.2.10\"]}");
        string original = File.ReadAllText(store.FilePath);
        DateTime modified = File.GetLastWriteTimeUtc(store.FilePath);
        Assert.False(store.Add("192.0.2.10")); Assert.False(store.Remove("203.0.113.30"));
        Assert.Equal(original, File.ReadAllText(store.FilePath)); Assert.Equal(modified, File.GetLastWriteTimeUtc(store.FilePath));
    }

    [Fact]
    public void RemovePreservesOtherAddressesAndSupportsEmptyPreset()
    {
        var store = WithJson("{\"addresses\":[\"192.0.2.10\",\"198.51.100.20\"]}");
        Assert.True(store.Remove("192.0.2.10"));
        Assert.Equal(["198.51.100.20"], store.Load());
        Assert.True(store.Remove("198.51.100.20"));
        Assert.Empty(store.Load()); Assert.True(File.Exists(store.FilePath));
    }

    [Fact]
    public void DuplicateEntriesReadAsOneAndNormalizeOnExplicitEdit()
    {
        var store = WithJson("{\"addresses\":[\"192.0.2.10\",\"192.0.2.10\"]}");
        Assert.Single(store.Load());
        Assert.True(store.Add("203.0.113.30"));
        Assert.Equal(["192.0.2.10", "203.0.113.30"], store.Load());
        Assert.Equal(1, File.ReadAllText(store.FilePath).Split("192.0.2.10").Length - 1);
    }

    [Theory]
    [InlineData("192.0.2.001")]
    [InlineData("192.0.2.256")]
    [InlineData("192.0.2")]
    [InlineData("192.0.2.0/24")]
    [InlineData("192.0.2.1-192.0.2.2")]
    [InlineData("::1")]
    [InlineData(" 192.0.2.10")]
    [InlineData("192.0.2.10 ")]
    [InlineData("")]
    public void InvalidSingleAddressesDoNotCreateFiles(string address)
    {
        var store = new TrustedPresetStore(FixturePath());
        Assert.Throws<ArgumentException>(() => store.Add(address));
        Assert.Throws<ArgumentException>(() => store.Remove(address));
        Assert.False(Directory.Exists(Path.GetDirectoryName(store.FilePath)));
    }

    [Theory]
    [InlineData("not-json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"addresses\":null}")]
    [InlineData("{\"addresses\":[null]}")]
    [InlineData("{\"addresses\":[1]}")]
    [InlineData("{\"addresses\":[\"192.0.2.999\"]}")]
    [InlineData("{\"addresses\":[],\"addresses\":[]}")]
    [InlineData("{\"addresses\":[],\"unexpected\":true}")]
    public void MalformedPresetNeverResetsOrOverwrites(string json)
    {
        var store = WithJson(json); string hash = BackupService.Hash(store.FilePath);
        Assert.Throws<InvalidDataException>(() => store.Load());
        Assert.Throws<InvalidDataException>(() => store.Add("192.0.2.10"));
        Assert.Throws<InvalidDataException>(() => store.Remove("192.0.2.10"));
        Assert.Equal(hash, BackupService.Hash(store.FilePath));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(store.FilePath)!, "*.tmp"));
    }

    [Theory]
    [InlineData("trusted-ips.local.json")]
    [InlineData(@"C:trusted-ips.local.json")]
    [InlineData(@"\\example.invalid\share\trusted-ips.local.json")]
    [InlineData(@"C:\AI\EXPC-IPBan\file.json:stream.json")]
    [InlineData(@"C:\AI\EXPC-IPBan\file.txt")]
    public void AmbiguousRemoteOrNonJsonPathsAreRejected(string path)
        => Assert.Throws<ArgumentException>(() => new TrustedPresetStore(path));

    [Fact]
    public void DirectoryAtFilePathIsRejected()
    {
        var store = new TrustedPresetStore(FixturePath()); Directory.CreateDirectory(store.FilePath);
        Assert.Throws<IOException>(() => store.Load()); Assert.Throws<IOException>(() => store.Add("192.0.2.10"));
    }

    [Fact]
    public void AncestorJunctionIsRejectedBeforeReadOrWrite()
    {
        string path = FixturePath(), directory = Path.GetDirectoryName(path)!;
        string target = Path.Combine(directory, "target"), link = Path.Combine(directory, "linked");
        Directory.CreateDirectory(target);
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, target }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        Assert.True(process.WaitForExit(5000)); Assert.Equal(0, process.ExitCode);
        Assert.True((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0);
        var store = new TrustedPresetStore(Path.Combine(link, "trusted-ips.local.json"));
        Assert.Throws<IOException>(() => store.Load()); Assert.Throws<IOException>(() => store.Add("192.0.2.10"));
        Assert.Empty(Directory.GetFiles(target));
    }

    [Fact]
    public void OversizedPresetIsRejectedWithoutModification()
    {
        var store = WithJson(new string(' ', 65537)); string hash = BackupService.Hash(store.FilePath);
        Assert.Throws<InvalidDataException>(() => store.Load());
        Assert.Throws<InvalidDataException>(() => store.Add("192.0.2.10"));
        Assert.Equal(hash, BackupService.Hash(store.FilePath));
    }

    [Fact]
    public void LockedPresetIsNotOverwritten()
    {
        var store = WithJson("{\"addresses\":[\"192.0.2.10\"]}"); string hash = BackupService.Hash(store.FilePath);
        using (var held = new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(() => store.Add("198.51.100.20"));
        Assert.Equal(hash, BackupService.Hash(store.FilePath));
    }

    [Fact]
    public async Task ConcurrentInstancesPreserveEveryExplicitAddition()
    {
        string path = FixturePath();
        string[] addresses = Enumerable.Range(1, 20).Select(index => "192.0.2." + index).ToArray();
        await Task.WhenAll(addresses.Select(address => Task.Run(() => Assert.True(new TrustedPresetStore(path).Add(address)))));
        Assert.Equal(addresses.Order(StringComparer.Ordinal), new TrustedPresetStore(path).Load());
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }
}
