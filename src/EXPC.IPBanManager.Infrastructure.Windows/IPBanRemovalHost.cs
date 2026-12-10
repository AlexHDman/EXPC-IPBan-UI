using EXPC.IPBanManager.Core;
using System.Text.Json;

namespace EXPC.IPBanManager.Infrastructure.Windows;

// Code and synthetic tests only in this phase. Live removal is explicitly forbidden.
// Only the exact rule families in the verified IPBan contract may be removed.
public sealed class IPBanRemovalHost(IPBanManager manager) : IRemovalHost
{
    private readonly ProcessRunner runner = new();
    private string[]? approvedRules;
    private const string Rules = "$rules=@(Get-NetFirewallRule -PolicyStore PersistentStore | Where-Object { $_.DisplayName -like 'IPBan_*' }); ";
    private const string Validate = "foreach($r in $rules) { if (-not (($r.DisplayName -match '^IPBan_GlobalWhitelist_[0-9]+$' -and $r.Action -eq 'Allow') -or ($r.DisplayName -match '^IPBan_Block_[0-9]+$' -and $r.Action -eq 'Block'))) { throw 'Unrecognized IPBan rule; removal blocked' } }; ";
    public Task<Snapshot> DiagnoseAsync() => manager.DiagnoseAsync();
    public Task<BackupResult> BackupAsync(string operation) => manager.BackupAsync(operation);
    public Task StopAsync(bool allowKill) => manager.StopForRecoveryAsync(false);
    public Task DeleteRegistrationAsync() => manager.DeleteRegistrationAsync();
    public Task<string?> RetainDirectoryAsync() => manager.RetainDirectoryAsync();
    public Task RestoreRetainedDirectoryAsync(string retained) => manager.RestoreRetainedDirectoryAsync(retained);
    public async Task InspectFirewallAsync()
    {
        var result = await runner.PowerShellAsync(Rules + Validate +
            "$active=@(Get-NetFirewallRule -PolicyStore ActiveStore | Where-Object {$_.DisplayName -like 'IPBan_*'}); " +
            "if (@($active | Where-Object {$_.Name -notin @($rules.Name)}).Count -gt 0) { throw 'Non-local IPBan rule; removal blocked' }; " +
            "ConvertTo-Json -InputObject @($rules | ForEach-Object { $_.Name }) -Compress");
        approvedRules = JsonSerializer.Deserialize<string[]>(result) ?? throw new InvalidDataException("Firewall inspection returned no result.");
    }
    public async Task RemoveFirewallAsync()
    {
        if (approvedRules == null) throw new InvalidOperationException("Firewall inspection required.");
        string encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(approvedRules)));
        _ = await runner.PowerShellAsync(Rules + Validate +
            "$approved=@([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + encoded + "')) | ConvertFrom-Json); " +
            "$current=@($rules | ForEach-Object {$_.Name}); if ($approved.Count -ne $current.Count -or @($current | Where-Object {$_ -notin $approved}).Count -gt 0) { throw 'Firewall rules changed; removal blocked' }; " +
            "foreach($r in $rules) { Remove-NetFirewallRule -PolicyStore PersistentStore -Name $r.Name }; 'REMOVED'");
    }
    public async Task<bool> VerifyAbsentAsync()
    {
        var state = await manager.DiagnoseAsync();
        string count = await runner.PowerShellAsync("@(Get-NetFirewallRule -PolicyStore ActiveStore | Where-Object { $_.DisplayName -like 'IPBan_*' }).Count");
        return state.Error.Length == 0 && !state.Service.Exists && !state.ProcessExists && !state.Folder && int.TryParse(count.Trim(), out int remaining) && remaining == 0;
    }
}
