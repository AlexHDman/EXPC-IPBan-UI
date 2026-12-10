[CmdletBinding()]
param([string]$Version = '')
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot)).TrimEnd('\')
if ($root -cne 'C:\AI\EXPC-IPBan') { throw 'Wrong project root.' }
if (!$Version) {
    [xml]$metadata = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
    $Version = [string]$metadata.Project.PropertyGroup.Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid build version.' }
$released = @(Get-Content -LiteralPath (Join-Path $root 'docs\RELEASED_VERSIONS.json') -Raw | ConvertFrom-Json)
if ($released -contains $Version) { throw "Released version $Version is immutable. Choose a NEW version before building." }
foreach ($directory in @('dist', 'artifacts\previous-dist')) {
    $path = Join-Path $root $directory
    if (!(Test-Path -LiteralPath $path)) { continue }
    $names = @("EXPC-IPBan-Manager-v$Version-Portable.exe", "EXPC-IPBan-Manager-v$Version-Setup-x64.exe")
    if (@(Get-ChildItem -LiteralPath $path -File -Recurse | Where-Object { $_.Name -in $names }).Count) {
        throw "Distributed version $Version is immutable. Choose a NEW version before building."
    }
}
