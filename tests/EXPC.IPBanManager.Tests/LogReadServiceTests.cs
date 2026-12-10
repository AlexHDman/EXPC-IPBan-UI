using EXPC.IPBanManager.App;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class LogReadServiceTests
{
    private static string FixtureDirectory()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "EXPC-IPBan.sln"))) root = root.Parent;
        Assert.NotNull(root);
        string directory = Path.Combine(root.FullName, "artifacts", "test-fixtures", "log-view-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    [Fact]
    public async Task MissingNativeIsInlineInformationAndDoesNotCreateAnything()
    {
        string directory = FixtureDirectory();
        string path = Path.Combine(directory, "not-installed", "logfile.txt");
        var service = new LogReadService(() => Path.Combine(directory, "application.log"), path);
        var result = await service.ReadAsync(LogSource.Native);
        Assert.False(result.Success); Assert.True(result.Unavailable);
        Assert.Equal("— IPBan log unavailable", result.Message); Assert.Empty(result.Entries);
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    [Fact]
    public async Task ClearViewDoesNotChangeSourceAndRefreshRestoresView()
    {
        string path = Path.Combine(FixtureDirectory(), "application.log");
        await File.WriteAllTextAsync(path, "2026-10-03T18:50:25+03:00 INFO Started\r\nERROR Synthetic failure\n");
        byte[] original = await File.ReadAllBytesAsync(path);
        var service = new LogReadService(() => path, path);
        var view = new LogViewBuffer();
        var result = await service.ReadAsync(LogSource.Application);
        Assert.True(result.Success); view.Replace(result.Entries); Assert.Equal(2, view.Entries.Count);
        view.Clear(); Assert.Empty(view.Entries);
        Assert.Equal(SHA256.HashData(original), SHA256.HashData(await File.ReadAllBytesAsync(path)));
        view.Replace((await service.ReadAsync(LogSource.Application)).Entries);
        Assert.Equal(2, view.Entries.Count);
    }

    [Fact]
    public async Task InitialReadIsBoundedTailAndExplicitFullIncludesOlderData()
    {
        string path = Path.Combine(FixtureDirectory(), "native.log");
        string text = string.Concat(Enumerable.Range(0, 100).Select(i => "INFO synthetic entry " + i.ToString("D3") + "\n"));
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false));
        var service = new LogReadService(() => path, path, tailBytes: 256, maximumFullBytes: 4096);
        var recent = await service.ReadAsync(LogSource.Native);
        Assert.True(recent.Success); Assert.True(recent.IsPartial); Assert.InRange(recent.BytesRead, 1, 256);
        Assert.DoesNotContain("entry 000", LogPresentation.Content(recent.Entries));
        Assert.Contains("entry 099", LogPresentation.Content(recent.Entries));
        var full = await service.ReadAsync(LogSource.Native, full: true);
        Assert.True(full.Success); Assert.False(full.IsPartial); Assert.Equal(text, LogPresentation.Content(full.Entries));
    }

    [Fact]
    public async Task ExplicitFullLimitIsTransparentAndDoesNotReadUnboundedFile()
    {
        string path = Path.Combine(FixtureDirectory(), "native.log");
        await File.WriteAllTextAsync(path, new string('x', 20000), new UTF8Encoding(false));
        var result = await new LogReadService(() => path, path, 128, 1024).ReadAsync(LogSource.Native, full: true);
        Assert.True(result.Success); Assert.True(result.IsPartial); Assert.Equal(1024, result.BytesRead);
        Assert.Contains("ограниченный хвост", result.Message); Assert.Equal(1024, Assert.Single(result.Entries).Raw.Length);
        Assert.Equal(20000, new FileInfo(path).Length);
    }

    [Fact]
    public async Task MillionCharacterLineRemainsReadableWithBoundedStructuredPreview()
    {
        string path = Path.Combine(FixtureDirectory(), "native.log");
        string text = "WARN Event query " + new string('x', 1000000);
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false));
        var service = new LogReadService(() => path, path);
        var tail = await service.ReadAsync(LogSource.Native);
        Assert.True(tail.IsPartial); Assert.True(tail.BytesRead <= 262144);
        Assert.True(Assert.Single(tail.Entries).DisplayMessage.Length < 1700);
        var full = await service.ReadAsync(LogSource.Native, true);
        Assert.False(full.IsPartial); Assert.Equal(text, LogPresentation.Content(full.Entries));
    }

    [Theory]
    [InlineData("utf8")]
    [InlineData("utf16le")]
    [InlineData("utf16be")]
    [InlineData("utf32")]
    public async Task CommonUnicodeEncodingsSupportFullAndTail(string name)
    {
        Encoding encoding = name switch { "utf16le" => Encoding.Unicode, "utf16be" => Encoding.BigEndianUnicode, "utf32" => Encoding.UTF32, _ => new UTF8Encoding(true) };
        string path = Path.Combine(FixtureDirectory(), "unicode.log");
        string text = string.Concat(Enumerable.Range(0, 200).Select(i => "INFO Проверка журнала " + i + "\r\n"));
        await File.WriteAllTextAsync(path, text, encoding);
        var service = new LogReadService(() => path, path, 301, 65536);
        var tail = await service.ReadAsync(LogSource.Native);
        Assert.True(tail.IsPartial); Assert.DoesNotContain('\uFFFD', LogPresentation.Content(tail.Entries));
        Assert.Contains("Проверка журнала 199", LogPresentation.Content(tail.Entries));
        var full = await service.ReadAsync(LogSource.Native, true);
        Assert.False(full.IsPartial); Assert.Equal(text, LogPresentation.Content(full.Entries));
    }

    [Fact]
    public async Task SharedWriterDoesNotPreventRead()
    {
        string path = Path.Combine(FixtureDirectory(), "active.log");
        await File.WriteAllTextAsync(path, "INFO Active writer\n");
        using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        var result = await new LogReadService(() => path, path).ReadAsync(LogSource.Application);
        Assert.True(result.Success); Assert.Single(result.Entries);
    }

    [Fact]
    public async Task ApplicationPathIsResolvedOnEachReadForMidnightRotation()
    {
        string directory = FixtureDirectory(); string first = Path.Combine(directory, "first.log"), second = Path.Combine(directory, "second.log");
        await File.WriteAllTextAsync(first, "INFO First day"); await File.WriteAllTextAsync(second, "INFO Next day");
        string current = first; var reader = new LogReadService(() => current, Path.Combine(directory, "native.log"));
        Assert.Contains("First day", LogPresentation.Content((await reader.ReadAsync(LogSource.Application)).Entries));
        current = second;
        Assert.Contains("Next day", LogPresentation.Content((await reader.ReadAsync(LogSource.Application)).Entries));
    }

    [Fact]
    public async Task EmptyLogSucceedsAndReadErrorsAreSanitized()
    {
        string path = Path.Combine(FixtureDirectory(), "empty.log"); await File.WriteAllTextAsync(path, "");
        var reader = new LogReadService(() => path, path);
        var empty = await reader.ReadAsync(LogSource.Application);
        Assert.True(empty.Success); Assert.False(empty.IsPartial); Assert.Empty(empty.Entries);
        using var exclusive = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var failed = await reader.ReadAsync(LogSource.Application);
        Assert.False(failed.Success); Assert.False(failed.Unavailable); Assert.Contains("Ошибка чтения", failed.Message);
        Assert.DoesNotContain(path, failed.Message);
    }

    [Fact]
    public async Task PreCancelledReadDoesNotOpenSource()
    {
        string path = Path.Combine(FixtureDirectory(), "never-created.log");
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new LogReadService(() => path, path).ReadAsync(LogSource.Native, cancellationToken: cancellation.Token));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task RowLimitProtectsVirtualizedCollectionFromTinyLineFlood()
    {
        string path = Path.Combine(FixtureDirectory(), "tiny-lines.log");
        await File.WriteAllTextAsync(path, new string('\n', LogReadService.MaximumEntries + 1));
        var result = await new LogReadService(() => path, path).ReadAsync(LogSource.Native, true);
        Assert.True(result.IsPartial); Assert.Equal(LogReadService.MaximumEntries, result.Entries.Count);
    }

    [Fact]
    public async Task SaveAsWritesOnlySelectedExactTextAndLeavesSourcesUntouched()
    {
        string directory = FixtureDirectory(); string source = Path.Combine(directory, "source.log"), target = Path.Combine(directory, "selected.txt");
        string text = "INFO Started\r\nERROR Synthetic failure\nWARNING Synthetic warning\r\n";
        await File.WriteAllTextAsync(source, text);
        var selected = LogPresentation.Select(LogPresentation.Parse(text, LogSource.Application), LogFilter.Errors, "warning");
        await LogExport.SaveAsync(target, LogPresentation.Content(selected), [source]);
        Assert.Equal("WARNING Synthetic warning\r\n", await File.ReadAllTextAsync(target));
        Assert.Equal(text, await File.ReadAllTextAsync(source));
        Assert.Empty(Directory.GetFiles(directory, ".expc-log-export-*.tmp"));
    }

    [Fact]
    public async Task SaveAsCanReplaceAnExplicitExportButCannotReplaceEitherSource()
    {
        string directory = FixtureDirectory(); string application = Path.Combine(directory, "application.log"), native = Path.Combine(directory, "native.log"), export = Path.Combine(directory, "export.log");
        await File.WriteAllTextAsync(application, "INFO Application"); await File.WriteAllTextAsync(native, "WARN Native"); await File.WriteAllTextAsync(export, "Older export");
        await LogExport.SaveAsync(export, "Selected export", [application, native]);
        Assert.Equal("Selected export", await File.ReadAllTextAsync(export));
        await Assert.ThrowsAsync<IOException>(() => LogExport.SaveAsync(application, "overwrite", [application, native]));
        await Assert.ThrowsAsync<IOException>(() => LogExport.SaveAsync(native, "overwrite", [application, native]));
        Assert.Equal("INFO Application", await File.ReadAllTextAsync(application)); Assert.Equal("WARN Native", await File.ReadAllTextAsync(native));
    }

    [Fact]
    public async Task SaveAsRejectsExistingHardlinkToProtectedSource()
    {
        string directory = FixtureDirectory(); string source = Path.Combine(directory, "source.log"), alias = Path.Combine(directory, "alias.log");
        await File.WriteAllTextAsync(source, "INFO Source unchanged");
        Assert.True(CreateHardLink(alias, source, IntPtr.Zero), "Synthetic source hardlink creation failed: " + Marshal.GetLastWin32Error());
        await Assert.ThrowsAsync<IOException>(() => LogExport.SaveAsync(alias, "overwrite", [source]));
        Assert.Equal("INFO Source unchanged", await File.ReadAllTextAsync(source));
        Assert.Equal("INFO Source unchanged", await File.ReadAllTextAsync(alias));
    }

    [Fact]
    public async Task CancelledSaveDoesNotReplaceDestinationAndRemovesOwnTemporaryFile()
    {
        string directory = FixtureDirectory(); string target = Path.Combine(directory, "export.log");
        await File.WriteAllTextAsync(target, "Existing export");
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LogExport.SaveAsync(target, "Cancelled export", [], cancellation.Token));
        Assert.Equal("Existing export", await File.ReadAllTextAsync(target));
        Assert.Empty(Directory.GetFiles(directory, ".expc-log-export-*.tmp"));
    }

    [Fact]
    public void RelativeSourcePathsAndInvalidLimitsAreRejected()
    {
        string path = Path.Combine(FixtureDirectory(), "source.log");
        Assert.Throws<ArgumentException>(() => new LogReadService(() => path, "relative.log"));
        Assert.Throws<ArgumentException>(() => new LogReadService(() => "relative.log", path).GetPath(LogSource.Application));
        Assert.Throws<ArgumentOutOfRangeException>(() => new LogReadService(() => path, path, 0));
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string fileName, string existingFileName, IntPtr securityAttributes);
}
