using EXPC.IPBanManager.Core;
using System.Security.Cryptography;
using System.Text.Json;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public sealed class BackupService(string install = Paths.Install, string data = Paths.Data)
{
    public static readonly string[] Preserved = ["ipban.config", "ipban.override.config", "ipban.sqlite", "nlog.config", "ipban.sqlite-wal", "ipban.sqlite-shm", "ipban.sqlite-journal"];
    public static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
    public BackupResult Create(string category, string operation, Snapshot snapshot)
    {
        if (category is not ("Config" or "Update" or "Recovery")) throw new ArgumentException("Invalid backup category.");
        Paths.AssertOrdinaryDirectory(install); Paths.AssertOrdinaryDirectory(data);
        bool quiescent = !snapshot.ProcessExists && snapshot.Service.State is "Stopped" or "Absent";
        if (category == "Recovery" && !quiescent) throw new LifecycleException("Backup requires exited process", install, false);
        var destination = Path.Combine(data, "Backups", category, DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N")[..8]);
        Paths.AssertOrdinaryDirectory(destination);
        var files = new List<BackupFile>();
        var sources = new Dictionary<string, FileStream>();
        string current = install;
        try
        {
        // Acquire the complete preserved set before copying anything. No SQLite writer can coexist
        // with these read-only sharing contracts; all sources remain pinned until manifest commit.
        foreach (var name in Preserved)
        {
            if (name.StartsWith("ipban.sqlite", StringComparison.Ordinal) && (category == "Config" || !quiescent)) continue;
            var source = current = Path.Combine(install, name); if (!Paths.Exists(source)) continue;
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new IOException("Backup source is a reparse point.");
            sources.Add(name, new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read));
        }
        Directory.CreateDirectory(destination);
        foreach (var (name, input) in sources)
        {
            current = Path.Combine(install, name);
            string target = Path.Combine(destination, name);
            using (var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { input.CopyTo(output); output.Flush(true); }
            var hash = Hash(target);
            if (hash != Hash(current)) throw new IOException("Source changed during backup; mutation blocked.");
            files.Add(new(name, new FileInfo(target).Length, hash));
        }
        var manifest = new BackupManifest(DateTimeOffset.UtcNow, Environment.MachineName, operation, snapshot.Version, snapshot.Service.State, quiescent, files.ToArray());
        File.WriteAllText(Path.Combine(destination, "manifest.json"), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
        return new(destination, manifest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new LifecycleException("Backup preserved files", current, (ex.HResult & 0xffff) is 32 or 33, ex); }
        finally { foreach (var input in sources.Values) input.Dispose(); }
    }
    public static void Verify(BackupResult backup)
    {
        foreach (var f in backup.Manifest.Files) if (Hash(Path.Combine(backup.Directory, f.Name)) != f.SHA256) throw new IOException("Backup integrity mismatch.");
    }
}
