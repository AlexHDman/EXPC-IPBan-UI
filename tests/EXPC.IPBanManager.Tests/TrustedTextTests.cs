using EXPC.IPBanManager.Infrastructure.Windows;
using System.Text;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class TrustedTextTests
{
    private static string DirectoryPath()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        string path = Path.Combine(root!.FullName, "artifacts", "test-fixtures", "txt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path); return path;
    }
    [Theory]
    [InlineData("192.0.2.10\r\n198.51.100.20\n203.0.113.30")]
    [InlineData(" 192.0.2.10, 198.51.100.20;203.0.113.30 ")]
    [InlineData("192.0.2.10\t198.51.100.20\u2003203.0.113.30")]
    public void AcceptedSeparators(string text)
    {
        var result = TrustedTextFile.Parse(Encoding.UTF8.GetBytes(text));
        Assert.Equal(["192.0.2.10", "198.51.100.20", "203.0.113.30"], result.Addresses);
        Assert.Empty(result.Invalid); Assert.Equal(0, result.Skipped);
    }
    [Fact] public void BomDuplicatesEmptyLinesAndInvalidEntriesAreCounted()
    {
        byte[] text = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("\r\n192.0.2.10\n192.0.2.10\nневерно;192.0.2.999;::1\n")];
        var parsed = TrustedTextFile.Parse(text);
        Assert.Equal(["192.0.2.10"], parsed.Addresses); Assert.Equal(1, parsed.Duplicates);
        Assert.Equal(["неверно", "192.0.2.999", "::1"], parsed.Invalid.Select(x => x.Value));
        Assert.Equal(4, parsed.Skipped); Assert.Equal(3, parsed.Invalid[0].Entry);
    }
    [Theory]
    [InlineData("192.0.2.01")][InlineData("192.0.2")][InlineData("192.0.2.10/32")]
    [InlineData("192.0.2.10-192.0.2.20")][InlineData("0x7f000001")]
    public void InvalidIPv4NeverAccepted(string text)
    { var result = TrustedTextFile.Parse(Encoding.UTF8.GetBytes(text)); Assert.Empty(result.Addresses); Assert.Single(result.Invalid); }
    [Theory][InlineData("")][InlineData(" \r\n\t;, ")]
    public void EmptyFileDoesNotClearExistingList(string text)
    {
        var store = new TrustedPresetStore(Path.Combine(DirectoryPath(), "trusted-ips.local.json")); store.Add("192.0.2.10");
        Assert.Equal(0, store.Merge(TrustedTextFile.Parse(Encoding.UTF8.GetBytes(text)).Addresses)); Assert.Single(store.Load());
    }
    [Fact] public void InvalidEncodingAndOversizeFail()
    {
        Assert.Throws<DecoderFallbackException>(() => TrustedTextFile.Parse([0xFF, 0xFE, 0x61]));
        Assert.Throws<InvalidDataException>(() => TrustedTextFile.Parse(new byte[TrustedTextFile.MaximumBytes + 1]));
    }
    [Fact] public void ImportMergesOnlyPresetWhileOperationalConfigRemainsLockedAndUnchanged()
    {
        string directory = DirectoryPath(), config = Path.Combine(directory, "ipban.config"), txt = Path.Combine(directory, "input.txt");
        File.WriteAllText(config, "synthetic operational config: do not write"); var before = File.ReadAllBytes(config);
        var store = new TrustedPresetStore(Path.Combine(directory, "trusted-ips.local.json")); store.Add("192.0.2.10");
        File.WriteAllText(txt, "192.0.2.10\n198.51.100.20\n198.51.100.20\n", new UTF8Encoding(false));
        using (var held = new FileStream(config, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(1, store.Merge(TrustedTextFile.Read(txt).Addresses));
        Assert.Equal(before, File.ReadAllBytes(config)); Assert.Equal(2, store.Load().Length);
        Assert.Empty(Directory.GetFiles(directory, "*.tmp"));
    }
    [Fact] public void ExportIsUtf8UniqueLinesOnlyAndRoundTrips()
    {
        string path = Path.Combine(DirectoryPath(), "список.txt");
        TrustedTextFile.Write(path, ["203.0.113.30", "192.0.2.10", "192.0.2.10"]);
        Assert.Equal(Encoding.UTF8.GetBytes("192.0.2.10\r\n203.0.113.30\r\n"), File.ReadAllBytes(path));
        Assert.Equal(["192.0.2.10", "203.0.113.30"], TrustedTextFile.Read(path).Addresses);
        Assert.Throws<ArgumentException>(() => TrustedTextFile.Write(path, ["invalid"]));
        Assert.Equal(2, TrustedTextFile.Read(path).Addresses.Length);
        TrustedTextFile.Write(path, []); Assert.Empty(File.ReadAllBytes(path));
    }
    [Fact] public void RejectedInputLogExposesInvalidOctetsButStillRedactsValidAddressesAndSecrets()
    {
        var log = new ApplicationLog(DirectoryPath());
        log.RejectedTrustedInput(1, "192.0.2.999"); log.RejectedTrustedInput(2, "192.0.2.10");
        log.RejectedTrustedInput(3, "token=synthetic-credential");
        string text = File.ReadAllText(log.FilePath);
        Assert.Contains("192.0.2.999", text); Assert.DoesNotContain("192.0.2.10", text);
        Assert.DoesNotContain("synthetic-credential", text);
    }
}
