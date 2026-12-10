using System.Text;
using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.App;

public enum LogSource { Application, Native }
public enum LogFilter { All, Errors, Bans, Logins, Service }

[Flags]
public enum LogCategory { None = 0, Problem = 1, Ban = 2, Login = 4, Service = 8 }

public sealed record PresentedLogEntry(string Timestamp, string Level, string Source, string Message,
    string Raw, string LineEnding, LogCategory Categories)
{
    public const int PreviewLength = 1600;
    public string RawLevel { get; init; } = "";
    public string FullTimestamp { get; init; } = "";
    public bool IsProblem => Categories.HasFlag(LogCategory.Problem);
    public bool IsLongMessage => Message.Length > PreviewLength;
    public string DisplayMessage => IsLongMessage ? Message[..PreviewLength] + L.Get("UI052") : Source == "EXPC" ? L.Message(Message) : Message;
    public string Color => Level switch
    {
        "ERROR" or "FATAL" => "#D77780",
        "WARNING" or "BAN" => "#EABA60",
        "PASS" => "#39E78C",
        "DEBUG" or "TRACE" => "#92ADB7",
        _ => "#BCD4D8"
    };
}

// Only presentation is normalized. Raw and its original line terminator are never rewritten.
public static partial class LogPresentation
{
    [GeneratedRegex(@"^\s*(?<time>\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(?:[.,]\d+)?(?:Z|[+-]\d{2}:?\d{2})?|\d{2}:\d{2}:\d{2}(?:[.,]\d+)?)\s*(?<separator>\||\s)\s*(?<level>TRACE|DEBUG|INFO|PASS|WARN(?:ING)?|ERROR|FATAL)\b(?:\s*\|\s*|\s+|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Header();

    [GeneratedRegex(@"^\s*(?<level>TRACE|DEBUG|INFO|PASS|WARN(?:ING)?|ERROR|FATAL)\b(?:\s*\|\s*|\s+|$)", RegexOptions.IgnoreCase)]
    private static partial Regex LevelHeader();

    [GeneratedRegex(@"\b(?:exception|[A-Za-z_][A-Za-z0-9_.]*Exception|fail(?:ed|ure|ures)?|malformed|unreadable)\b|\baccess\s+denied\b", RegexOptions.IgnoreCase)]
    private static partial Regex Failure();

    [GeneratedRegex(@"\bAudit\s+Failure\b|\bfailed\s+login\s+threshold\b", RegexOptions.IgnoreCase)]
    private static partial Regex ConfigurationTerms();

    public static IReadOnlyList<PresentedLogEntry> Parse(string text, LogSource source, int maximumEntries = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (maximumEntries < 1) throw new ArgumentOutOfRangeException(nameof(maximumEntries));
        var result = new Queue<PresentedLogEntry>();
        int start = 0;
        while (start < text.Length)
        {
            int end = start;
            while (end < text.Length && text[end] is not ('\r' or '\n')) end++;
            int next = end;
            if (next < text.Length)
            {
                if (text[next++] == '\r' && next < text.Length && text[next] == '\n') next++;
            }
            result.Enqueue(ParseLine(text[start..end], text[end..next], source));
            if (result.Count > maximumEntries) result.Dequeue();
            start = next;
        }
        return result.ToArray();
    }

    private static PresentedLogEntry ParseLine(string raw, string ending, LogSource source)
    {
        // A bounded header avoids scanning an entire Event Viewer query to find a timestamp.
        string prefix = raw.Length > 256 ? raw[..256] : raw;
        var match = Header().Match(prefix);
        string timestamp = match.Success ? match.Groups["time"].Value : "";
        bool pipeFormat = match.Success && match.Groups["separator"].Value == "|";
        if (!match.Success) match = LevelHeader().Match(prefix);
        string rawLevel = match.Success ? match.Groups["level"].Value.ToUpperInvariant() : "";
        string message = match.Success ? raw[match.Length..] : raw;
        if (pipeFormat && source == LogSource.Native)
        {
            int separator = message.IndexOf('|');
            if (separator is > 0 and < 160)
            {
                string candidate = message[..separator].Trim();
                // NLog's optional logger field is an identifier, not a prose message containing pipes.
                if (candidate.Length > 0 && candidate.All(c => char.IsLetterOrDigit(c) || c is '.' or '_' or '+' or '`'))
                    message = message[(separator + 1)..].TrimStart();
            }
        }

        string semanticMessage = source == LogSource.Native ? ProblemText(message) : message;
        bool has(string term) => semanticMessage.Contains(term, StringComparison.OrdinalIgnoreCase);
        var categories = LogCategory.None;
        if (has("Banning ip address") || has("Preparing ip address") || has("Ban duration") || has("Firewall entries updated"))
            categories |= LogCategory.Ban;
        if (has("Login failure") || has("Login failed") || has("Login succeeded") || has("Successful login") || has("Failed login"))
            categories |= LogCategory.Login;
        if (has("Starting service") || has("Running service") || has("Stopping service") || has("Stopped IPBan service") ||
            has("Initializing service") || has("Service starting") || has("Service stopped") || has("Service initialized") ||
            has("Application started") || has("Service state") || source == LogSource.Application && (has("служб") || has("Приложение запущено"))) categories |= LogCategory.Service;
        bool problem = source == LogSource.Application
            ? rawLevel is "ERROR" or "FATAL" or "WARN" or "WARNING"
            : rawLevel is "ERROR" or "FATAL" || Failure().IsMatch(Regex.Replace(semanticMessage,
                @"\b(?:Login failure|Login failed|Failed login)\b", "", RegexOptions.IgnoreCase));
        if (problem) categories |= LogCategory.Problem;

        string level = rawLevel switch { "WARN" => "WARNING", "" => "INFO", _ => rawLevel };
        if (source == LogSource.Native)
        {
            // Native WARN is also used for ordinary startup, successful logins and firewall refreshes.
            level = problem ? "ERROR" : has("Login succeeded") || has("Service initialized") ? "PASS" :
                categories.HasFlag(LogCategory.Login) ? "WARNING" :
                categories.HasFlag(LogCategory.Ban) ? "BAN" : rawLevel is "WARN" or "WARNING" ? "INFO" : level;
        }
        string displayTime = timestamp.Length >= 19 && timestamp[4] == '-' ? timestamp.Substring(11, 8) :
            timestamp.Length >= 8 ? timestamp[..8] : "—";
        return new(displayTime, level, source == LogSource.Application ? "EXPC" : "IPBan", message, raw, ending, categories)
        { RawLevel = rawLevel, FullTimestamp = timestamp };
    }

    private static string ProblemText(string message)
    {
        // These are Event Viewer/configuration vocabulary, not operation outcomes.
        // Strip only a recognized query payload, keeping prose before/after it so an actual
        // "Starting service failed ... <QueryList>...</QueryList>" still remains an error.
        int query = message.IndexOf("<QueryList", StringComparison.OrdinalIgnoreCase);
        if (query >= 0)
        {
            int closing = message.IndexOf("</QueryList>", query, StringComparison.OrdinalIgnoreCase);
            message = closing >= 0 ? message[..query] + message[(closing + "</QueryList>".Length)..] : message[..query];
        }
        return ConfigurationTerms().Replace(message, " ");
    }

    public static IReadOnlyList<PresentedLogEntry> Select(IEnumerable<PresentedLogEntry> entries, LogFilter filter, string search = "")
    {
        ArgumentNullException.ThrowIfNull(entries);
        search ??= "";
        return entries.Where(entry => (filter switch
        {
            LogFilter.Errors => entry.IsProblem,
            LogFilter.Bans => entry.Categories.HasFlag(LogCategory.Ban),
            LogFilter.Logins => entry.Categories.HasFlag(LogCategory.Login),
            LogFilter.Service => entry.Categories.HasFlag(LogCategory.Service),
            _ => true
        }) && (search.Length == 0 || entry.Raw.Contains(search, StringComparison.OrdinalIgnoreCase))).ToArray();
    }

    public static string Content(IEnumerable<PresentedLogEntry> entries)
    {
        var content = new StringBuilder();
        foreach (var entry in entries) content.Append(entry.Raw).Append(entry.LineEnding);
        return content.ToString();
    }

    public static string ErrorsContent(IEnumerable<PresentedLogEntry> entries) => Content(entries.Where(entry => entry.IsProblem));
}

// No file handle or writer belongs to the view model; Clear cannot mutate a source log.
public sealed class LogViewBuffer
{
    public IReadOnlyList<PresentedLogEntry> Entries { get; private set; } = [];
    public void Replace(IEnumerable<PresentedLogEntry> entries) => Entries = entries.ToArray();
    public void Clear() => Entries = [];
}
