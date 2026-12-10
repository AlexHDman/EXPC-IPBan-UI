using EXPC.IPBanManager.Core;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace EXPC.IPBanManager.Infrastructure.Windows;

public static class VersionCatalogClient
{
    public static async Task<VersionPackage[]> DiscoverAsync(HttpClient http)
    {
        string json = await http.GetStringAsync("https://api.github.com/repos/DigitalRuby/IPBan/releases?per_page=40");
        return Parse(json);
    }
    public static VersionPackage[] Parse(string json)
    {
        using var doc=JsonDocument.Parse(json);
        var packages=new List<VersionPackage>();
        foreach(var release in doc.RootElement.EnumerateArray()) {
            if(release.GetProperty("draft").GetBoolean())continue;
            string tag=release.GetProperty("tag_name").GetString()??"";
            if(!Regex.IsMatch(tag,"^v?[0-9]+\\.[0-9]+\\.[0-9]+$",RegexOptions.CultureInvariant))continue;
            string version=tag.TrimStart('v');
            var assets=release.GetProperty("assets").EnumerateArray().Where(a=>a.GetProperty("name").GetString()=="IPBan-Windows-x64_"+version.Replace('.','_')+".zip").ToArray();
            string url=assets.Length==1?assets[0].GetProperty("browser_download_url").GetString()??"":"";
            string digest=assets.Length==1&&assets[0].TryGetProperty("digest",out var d)?d.GetString()??"":"";
            bool official=Uri.TryCreate(url,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.Host=="github.com"&&uri.AbsolutePath.StartsWith("/DigitalRuby/IPBan/releases/download/"+tag+"/",StringComparison.Ordinal)&&Regex.IsMatch(digest,"^sha256:[a-fA-F0-9]{64}$");
            packages.Add(new(version,release.GetProperty("prerelease").GetBoolean()?VersionChannel.Frontier:VersionChannel.Stable,
                new("https://github.com/DigitalRuby/IPBan","",release.GetProperty("id").GetInt64(),url,official?digest[7..]:"",PackageOrigin.OfficialRelease,official,false),assets.Length==1,false));
        }
        return packages.ToArray();
    }
}
