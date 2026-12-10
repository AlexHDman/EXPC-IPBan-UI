using EXPC.IPBanManager.Core;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text.Json;

namespace EXPC.IPBanManager.Infrastructure.Windows;

// Not instantiated on GUI startup: provisioning is explicit and never changes IPBan.
public interface IProtectedVersionDirectory { string Root { get; } void AssertProtected(); }
public sealed class PackageCache : IProtectedVersionDirectory
{
    public string Root { get; }
    public static string ProductionPath => Path.Combine(Paths.Data, "VersionPackages");
    public PackageCache(string root)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) throw new UnauthorizedAccessException("CACHE_REQUIRES_ELEVATED_ADMIN");
        Root = Path.GetFullPath(root); Paths.AssertOrdinaryDirectory(Root);
        var security = new DirectorySecurity(); security.SetAccessRuleProtection(true, false);
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        security.SetOwner(admins);
        foreach (var sid in new[] { admins, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        var directory = new DirectoryInfo(Root);
        if (!directory.Exists) directory.Create(security);
        AssertProtected();
    }
    public void AssertProtected()
    {
        Paths.AssertOrdinaryDirectory(Root);
        var acl = new DirectoryInfo(Root).GetAccessControl();
        if (acl.GetOwner(typeof(SecurityIdentifier))?.Value is not ("S-1-5-18" or "S-1-5-32-544")) throw new UnauthorizedAccessException("CACHE_OWNER_UNTRUSTED");
        if (!acl.AreAccessRulesProtected) throw new UnauthorizedAccessException("CACHE_ACL_INHERITED");
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow && rule.IdentityReference.Value is not ("S-1-5-18" or "S-1-5-32-544"))
                throw new UnauthorizedAccessException("CACHE_ACL_UNTRUSTED_PRINCIPAL");
    }
    public async Task<string> ImportAsync(VersionPackage package, string zipPath)
    {
        AssertProtected();
        await ValidatePackageAsync(package, zipPath);
        using var input = File.Open(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        string hash = Convert.ToHexString(await SHA256.HashDataAsync(input));
        if (!hash.Equals(package.Provenance.SHA256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("PACKAGE_HASH_MISMATCH");
        string destination = Path.Combine(Root, hash + ".zip");
        if (File.Exists(destination))
        {
            Paths.AssertOrdinaryDirectory(destination);
            using var cached = File.OpenRead(destination);
            if (Convert.ToHexString(await SHA256.HashDataAsync(cached)) != hash) throw new InvalidDataException("CACHE_TAMPERED");
            return destination;
        }
        string temp = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".pending");
        input.Position = 0;
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { await input.CopyToAsync(output); output.Flush(true); }
        using (var check = File.OpenRead(temp))
            if (Convert.ToHexString(await SHA256.HashDataAsync(check)) != hash) throw new InvalidDataException("CACHE_COPY_INVALID");
        AssertProtected();
        File.Move(temp, destination); return destination;
    }
    // Read-only validation is independently testable without provisioning or weakening cache ACLs.
    public static async Task ValidatePackageAsync(VersionPackage package, string zipPath)
    {
        var p = package.Provenance;
        if (p.Origin != PackageOrigin.OfficialRelease || !p.OfficialMetadataVerified || p.Repository != "https://github.com/DigitalRuby/IPBan" ||
            !Uri.TryCreate(p.AssetUrl, UriKind.Absolute, out var url) || url.Scheme != "https" || url.Host != "github.com" ||
            !url.AbsolutePath.StartsWith("/DigitalRuby/IPBan/releases/download/", StringComparison.Ordinal) ||
            !System.Text.RegularExpressions.Regex.IsMatch(p.SHA256, "^[a-fA-F0-9]{64}$") || p.ReleaseId <= 0)
            throw new InvalidDataException("PACKAGE_PROVENANCE_INVALID");
        Paths.AssertOrdinaryDirectory(zipPath);
        using var input = File.Open(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        string hash = Convert.ToHexString(await SHA256.HashDataAsync(input)); input.Position = 0;
        if (!hash.Equals(p.SHA256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("PACKAGE_HASH_MISMATCH");
        using (var zip = new ZipArchive(input, ZipArchiveMode.Read, true))
        {
            if (zip.Entries.Count > 20000 || zip.Entries.Sum(x => x.Length) > 2L * 1024 * 1024 * 1024) throw new InvalidDataException("PACKAGE_LIMIT");
            if (zip.Entries.Select(x => x.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
                throw new InvalidDataException("PACKAGE_DUPLICATE_PATH");
            foreach (var entry in zip.Entries)
                if (entry.FullName.Contains('\\') || entry.FullName.Contains(':') || entry.FullName.StartsWith('/') || entry.FullName.Split('/').Any(x => x is ".." or ".") || (entry.ExternalAttributes >> 16 & 0xF000) == 0xA000)
                    throw new InvalidDataException("PACKAGE_PATH_INVALID");
            var exe = zip.Entries.SingleOrDefault(x => x.FullName == "DigitalRuby.IPBan.exe") ?? throw new InvalidDataException("PACKAGE_EXE_MISSING");
            if (exe.Length > 512L * 1024 * 1024) throw new InvalidDataException("PACKAGE_EXE_LIMIT");
            using var s = exe.Open(); using var memory = new MemoryStream(); await s.CopyToAsync(memory);
            var b = memory.ToArray();
            if (b.Length < 64 || b[0] != 'M' || b[1] != 'Z') throw new InvalidDataException("PACKAGE_PE_INVALID");
            int offset = BitConverter.ToInt32(b, 60);
            if (offset < 64 || offset > b.Length-6 || BitConverter.ToUInt32(b, offset) != 0x4550 || BitConverter.ToUInt16(b, offset+4) != 0x8664)
                throw new InvalidDataException("PACKAGE_NOT_X64");
        }
    }
}
public sealed class VersionTransactionStore(IProtectedVersionDirectory cache)
{
    private string JournalPath => Path.Combine(cache.Root, "transaction.json");
    public IDisposable AcquireExclusive()
    {
        cache.AssertProtected();
        return new FileStream(Path.Combine(cache.Root, "transaction.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    public async Task<SwitchJournal?> ReadAsync()
    {
        cache.AssertProtected();
        if (!File.Exists(JournalPath)) return null;
        return JsonSerializer.Deserialize<SwitchJournal>(await File.ReadAllTextAsync(JournalPath)) ?? throw new InvalidDataException("JOURNAL_INVALID");
    }
    public async Task WriteAsync(SwitchJournal journal)
    {
        cache.AssertProtected();
        string temp = Path.Combine(cache.Root, Guid.NewGuid().ToString("N") + ".journal-pending");
        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        { await JsonSerializer.SerializeAsync(output, journal); output.Flush(true); }
        File.Move(temp, JournalPath, true);
    }
}
