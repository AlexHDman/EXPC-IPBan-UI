using EXPC.IPBanManager.Infrastructure.Windows;
using EXPC.IPBanManager.Core;
using Xunit;

namespace EXPC.IPBanManager.Tests;

public class VersionCatalog068Tests
{
    [Fact] public void MissingFrontierAssetsAreVisibleButNotActivatable()
    {
        string json="""[{"id":123,"tag_name":"4.2.0","prerelease":true,"draft":false,"assets":[]}]""";
        var package=Assert.Single(VersionCatalogClient.Parse(json));Assert.Equal(VersionChannel.Frontier,package.Channel);
        Assert.Equal("4.2.0",package.Version);Assert.Equal("BINARY_UNAVAILABLE",VersionCatalog.UnavailableReason(package));
    }
    [Theory][InlineData(true,"4.2.0")][InlineData(false,"bad4.2.0")]
    public void DraftAndMalformedTagAreNeverSelected(bool draft,string tag)
    {
        string json=System.Text.Json.JsonSerializer.Serialize(new[]{new{id=123,tag_name=tag,prerelease=true,draft,assets=Array.Empty<object>()}});
        Assert.Empty(VersionCatalogClient.Parse(json));
    }
    [Theory][InlineData("https://example.invalid/package.zip")][InlineData("http://github.com/DigitalRuby/IPBan/releases/download/4.1.0/package.zip")]
    public void AssetOriginSpoofCannotBecomeTrustedMetadata(string url)
    {
        string json=System.Text.Json.JsonSerializer.Serialize(new[]{new{id=123,tag_name="4.1.0",prerelease=false,draft=false,
            assets=new[]{new{name="IPBan-Windows-x64_4_1_0.zip",browser_download_url=url,digest="sha256:"+new string('a',64)}}}});
        var p=Assert.Single(VersionCatalogClient.Parse(json));Assert.False(p.Provenance.OfficialMetadataVerified);Assert.False(p.IntegrityVerified);
    }
}
