using EXPC.IPBanManager.Core;
using EXPC.IPBanManager.Infrastructure.Windows;
using System.IO.Compression;
using System.Security.Cryptography;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class VersionPackageValidationTests
{
    private static string Fixture(string name)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root.Parent != null && !File.Exists(Path.Combine(root.FullName,"EXPC-IPBan.sln"))) root=root.Parent;
        return Directory.CreateDirectory(Path.Combine(root.FullName,"artifacts","test-fixtures",name+Guid.NewGuid().ToString("N"))).FullName;
    }
    private static VersionPackage Package(string hash) => new("4.2.0",VersionChannel.Frontier,
        new("https://github.com/DigitalRuby/IPBan",new string('a',40),123,"https://github.com/DigitalRuby/IPBan/releases/download/4.2.0/mock.zip",hash,PackageOrigin.OfficialRelease,true,false),true,false);
    private static byte[] Pe(ushort architecture=0x8664)
    {
        var bytes=new byte[128];bytes[0]=(byte)'M';bytes[1]=(byte)'Z';BitConverter.GetBytes(64).CopyTo(bytes,60);
        BitConverter.GetBytes(0x4550).CopyTo(bytes,64);BitConverter.GetBytes(architecture).CopyTo(bytes,68);return bytes;
    }
    [Theory]
    [InlineData("valid",null)][InlineData("traversal","PACKAGE_PATH_INVALID")]
    [InlineData("symlink","PACKAGE_PATH_INVALID")][InlineData("duplicate","PACKAGE_DUPLICATE_PATH")]
    [InlineData("x86","PACKAGE_NOT_X64")][InlineData("missing","PACKAGE_EXE_MISSING")]
    [InlineData("tampered","PACKAGE_HASH_MISMATCH")][InlineData("unofficial","PACKAGE_PROVENANCE_INVALID")]
    public async Task UntrustedArchiveNeverBecomesVerifiedPackage(string kind,string? error)
    {
        string path=Path.Combine(Fixture("zip-"),"fixture.zip");
        using(var zip=ZipFile.Open(path,ZipArchiveMode.Create)) {
            if(kind!="missing") {using var output=zip.CreateEntry("DigitalRuby.IPBan.exe").Open();output.Write(Pe(kind=="x86"?(ushort)0x014c:(ushort)0x8664));}
            if(kind=="traversal")zip.CreateEntry("../outside.txt");
            if(kind=="symlink")zip.CreateEntry("link").ExternalAttributes=unchecked((int)0xA0000000);
            if(kind=="duplicate")zip.CreateEntry("DIGITALRUBY.IPBAN.EXE");
        }
        var package=Package(Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path))));
        if(kind=="tampered")package=package with {Provenance=package.Provenance with {SHA256=new string('0',64)}};
        if(kind=="unofficial")package=package with {Provenance=package.Provenance with {Origin=PackageOrigin.UnofficialLocalLab}};
        if(error==null)await PackageCache.ValidatePackageAsync(package,path);
        else Assert.Equal(error,(await Assert.ThrowsAsync<InvalidDataException>(()=>PackageCache.ValidatePackageAsync(package,path))).Message);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }
}
