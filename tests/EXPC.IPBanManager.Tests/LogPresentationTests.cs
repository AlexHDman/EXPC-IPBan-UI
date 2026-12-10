using EXPC.IPBanManager.App;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class LogPresentationTests
{
    [Theory]
    [InlineData("INFO", false, "#BCD4D8")]
    [InlineData("PASS", false, "#39E78C")]
    [InlineData("WARNING", true, "#EABA60")]
    [InlineData("ERROR", true, "#D77780")]
    public void ApplicationLogParsesStructuredFields(string level, bool problem, string color)
    {
        string raw = "2026-10-03T18:50:25.1234567+03:00 " + level + " Config operation completed\r\n";
        var entry = Assert.Single(LogPresentation.Parse(raw, LogSource.Application));
        Assert.Equal("18:50:25", entry.Timestamp);
        Assert.Equal("2026-10-03T18:50:25.1234567+03:00", entry.FullTimestamp);
        Assert.Equal(level, entry.Level); Assert.Equal("EXPC", entry.Source);
        Assert.Equal("Config operation completed", entry.Message);
        Assert.Equal(problem, entry.IsProblem); Assert.Equal(color, entry.Color);
        Assert.Equal(raw, LogPresentation.Content([entry]));
    }

    [Theory]
    [InlineData("2026-10-03 18:50:25.123|WARN|DigitalRuby.IPBanCore.IPBanService|Starting service", "Starting service")]
    [InlineData("2026-10-03 18:50:25,123 | WARN | Initializing service", "Initializing service")]
    [InlineData("2026-10-03T18:50:25Z INFO Initializing service", "Initializing service")]
    [InlineData("18:50:25 INFO Initializing service", "Initializing service")]
    public void NativeLogParsesSupportedTimestampAndLoggerFormats(string raw, string message)
    {
        var entry = Assert.Single(LogPresentation.Parse(raw, LogSource.Native));
        Assert.Equal("18:50:25", entry.Timestamp); Assert.Equal("IPBan", entry.Source);
        Assert.Equal(message, entry.Message); Assert.False(entry.IsProblem);
        Assert.Equal(raw, entry.Raw);
    }

    [Theory]
    [InlineData("Starting service")]
    [InlineData("Running service")]
    [InlineData("Stopping service")]
    [InlineData("Stopped IPBan service")]
    [InlineData("Initializing service")]
    [InlineData("Service starting")]
    [InlineData("Service stopped")]
    [InlineData("Firewall updating")]
    [InlineData("Login succeeded for 192.0.2.10")]
    [InlineData("Initialization completed")]
    [InlineData("Firewall entries updated: 0")]
    public void NativeNormalWarnIsNotAProblem(string message)
    {
        var entry = Assert.Single(LogPresentation.Parse("2026-10-03 18:50:25|WARN|" + message, LogSource.Native));
        Assert.False(entry.IsProblem); Assert.NotEqual("ERROR", entry.Level);
        Assert.Empty(LogPresentation.Select([entry], LogFilter.Errors));
        Assert.Equal("", LogPresentation.ErrorsContent([entry]));
        Assert.Equal("WARN", entry.RawLevel);
    }

    [Theory]
    [InlineData("ERROR", "Config unreadable")]
    [InlineData("WARN", "Operation failure")]
    [InlineData("INFO", "Config write failed")]
    [InlineData("WARN", "System.IO.IOException: fixture failure")]
    [InlineData("WARN", "Exception while initializing service")]
    [InlineData("INFO", "Malformed query")]
    [InlineData("INFO", "Access denied")]
    public void NativeMeaningfulProblemsAreDetectedRegardlessOfRawWarn(string level, string message)
    {
        var entry = Assert.Single(LogPresentation.Parse("2026-10-03 18:50:25|" + level + "|" + message, LogSource.Native));
        Assert.True(entry.IsProblem); Assert.Equal("ERROR", entry.Level);
        Assert.Single(LogPresentation.Select([entry], LogFilter.Errors));
        Assert.Equal(entry.Raw, LogPresentation.ErrorsContent([entry]));
    }

    [Theory]
    [InlineData("Initializing service: audit filter Audit Failure, failed login threshold = 6")]
    [InlineData("Initializing service; Event Viewer query <QueryList><Query><Select>Audit Failure; Login failure; Exception</Select></Query></QueryList>")]
    public void NativeInitializationQueryVocabularyIsNotAnOperationFailure(string message)
    {
        var entry = Assert.Single(LogPresentation.Parse("WARN " + message, LogSource.Native));
        Assert.False(entry.IsProblem); Assert.Equal("INFO", entry.Level);
        Assert.Empty(LogPresentation.Select([entry], LogFilter.Errors));
        Assert.Empty(LogPresentation.Select([entry], LogFilter.Logins));
    }

    [Theory]
    [InlineData("Starting service failed; failed login threshold = 6")]
    [InlineData("Initializing service failed: <QueryList><Query>Audit Failure</Query></QueryList>")]
    [InlineData("Initializing service: <QueryList><Query>Audit Failure</Query></QueryList> System.IO.IOException")]
    public void InitializationContextNeverSuppressesAnActualFailure(string message)
    {
        var entry = Assert.Single(LogPresentation.Parse("WARN " + message, LogSource.Native));
        Assert.True(entry.IsProblem); Assert.Equal("ERROR", entry.Level);
    }

    [Theory]
    [InlineData("Banning ip address 192.0.2.10")]
    [InlineData("Preparing ip address 198.51.100.20")]
    [InlineData("Ban duration: 01:00:00")]
    [InlineData("Firewall entries updated")]
    public void BanEventsHaveTheirOwnFilterWithoutBeingErrors(string message)
    {
        var entry = Assert.Single(LogPresentation.Parse("WARN " + message, LogSource.Native));
        Assert.Single(LogPresentation.Select([entry], LogFilter.Bans));
        Assert.Empty(LogPresentation.Select([entry], LogFilter.Errors));
        Assert.Equal("BAN", entry.Level);
    }

    [Fact]
    public void LoginFailureIsActivityNotAnApplicationProblem()
    {
        var entry = Assert.Single(LogPresentation.Parse("WARN Login failure for 192.0.2.10", LogSource.Native));
        Assert.Single(LogPresentation.Select([entry], LogFilter.Logins));
        Assert.Empty(LogPresentation.Select([entry], LogFilter.Errors));
        Assert.False(entry.IsProblem); Assert.Equal("WARNING", entry.Level);
    }

    [Fact]
    public void SuccessfulLoginIsPassNotProblem()
    {
        var entry = Assert.Single(LogPresentation.Parse("WARN Login succeeded for 192.0.2.10", LogSource.Native));
        Assert.Single(LogPresentation.Select([entry], LogFilter.Logins));
        Assert.False(entry.IsProblem); Assert.Equal("PASS", entry.Level);
    }

    [Theory]
    [InlineData("Starting service")]
    [InlineData("Running service")]
    [InlineData("Stopping service")]
    [InlineData("Stopped IPBan service")]
    [InlineData("Initializing service")]
    public void ServiceLifecycleHasDedicatedFilter(string message)
    {
        var entry = Assert.Single(LogPresentation.Parse("WARN " + message, LogSource.Native));
        Assert.Single(LogPresentation.Select([entry], LogFilter.Service));
        Assert.Empty(LogPresentation.Select([entry], LogFilter.Errors));
    }

    [Fact]
    public void CopyErrorsUsesCurrentViewAndSourceSpecificMeaning()
    {
        string text = "WARN Starting service\r\nWARN Login failure for 192.0.2.10\nERROR Config unreadable\rWARN Login succeeded\n";
        var entries = LogPresentation.Parse(text, LogSource.Native);
        Assert.Equal("ERROR Config unreadable\r", LogPresentation.ErrorsContent(entries));
        var selected = LogPresentation.Select(entries, LogFilter.Logins, "192.0.2.10");
        Assert.Equal("", LogPresentation.ErrorsContent(selected));
        Assert.Equal("WARNING Check requested\nERROR Check failed", LogPresentation.ErrorsContent(
            LogPresentation.Parse("INFO Started\nWARNING Check requested\nERROR Check failed", LogSource.Application)));
    }

    [Fact]
    public void RawTextAndMixedLineEndingsArePreservedExactly()
    {
        string text = "INFO first\r\n\r\n  continuation | literal\nERROR last\rfinal without terminator";
        Assert.Equal(text, LogPresentation.Content(LogPresentation.Parse(text, LogSource.Application)));
        Assert.Empty(LogPresentation.Parse("", LogSource.Native));
    }

    [Fact]
    public void SaveSelectionUsesDisplayedFilterAndSearchNotAllSourceContent()
    {
        var entries = LogPresentation.Parse("WARN Starting service\nWARN Banning ip address 192.0.2.10\nWARN Banning ip address 198.51.100.20\n", LogSource.Native);
        var selected = LogPresentation.Select(entries, LogFilter.Bans, "198.51.100.20");
        Assert.Equal("WARN Banning ip address 198.51.100.20\n", LogPresentation.Content(selected));
        Assert.Empty(LogPresentation.Select(entries, LogFilter.All, "ABSENT SEARCH"));
    }

    [Fact]
    public void LongTechnicalLineHasBoundedPreviewButFullRawContent()
    {
        string message = "Event query " + new string('x', 2 * 1024 * 1024);
        var entry = Assert.Single(LogPresentation.Parse("INFO " + message, LogSource.Native));
        Assert.True(entry.IsLongMessage); Assert.True(entry.DisplayMessage.Length < 1700);
        Assert.Equal(message, entry.Message); Assert.Equal("INFO " + message, LogPresentation.Content([entry]));
    }

    [Fact]
    public void EntryLimitRetainsRecentRowsAndClearIsModelOnly()
    {
        var entries = LogPresentation.Parse("INFO one\nINFO two\nINFO three\n", LogSource.Native, 2);
        Assert.Equal(2, entries.Count); Assert.Equal("INFO two\nINFO three\n", LogPresentation.Content(entries));
        var buffer = new LogViewBuffer(); buffer.Replace(entries); buffer.Clear();
        Assert.Empty(buffer.Entries); Assert.Equal(2, entries.Count);
        buffer.Replace(entries); Assert.Equal(2, buffer.Entries.Count);
    }
}
