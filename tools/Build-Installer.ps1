[CmdletBinding()]
param([string]$Compiler = '')
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot)).TrimEnd('\')
if ($root -cne 'C:\AI\EXPC-IPBan') { throw 'Wrong project root.' }
[xml]$metadata = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
$version = [string]$metadata.Project.PropertyGroup.Version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid installer version.' }
& (Join-Path $PSScriptRoot 'Assert-UnreleasedVersion.ps1') -Version $version
$portable = Join-Path $root 'artifacts\portable\EXPC.IPBanManager.exe'
if ((Get-Item -LiteralPath $portable).VersionInfo.ProductVersion -ne $version) { throw 'Portable version mismatch.' }
$visual = Get-Content -LiteralPath (Join-Path $root "artifacts\verification\v$version-portable\phase04\verification.json") -Raw | ConvertFrom-Json
$theme = Get-Content -LiteralPath (Join-Path $root "artifacts\verification\v$version-portable\p0-dark-nav\verification.json") -Raw | ConvertFrom-Json
if ($visual.Result -ne 'PASS' -or $theme.Result -ne 'PASS') { throw 'UI verification has not passed.' }
$hash = (Get-FileHash -LiteralPath $portable -Algorithm SHA256).Hash
if ($visual.SourceSHA256 -ne $hash -or $theme.SourceSHA256 -ne $hash) { throw 'UI evidence belongs to another executable.' }
if (!$Compiler) { $Compiler = Join-Path $root 'artifacts\toolchain\InnoSetup6\ISCC.exe' }
if (!(Test-Path -LiteralPath $Compiler -PathType Leaf)) { throw 'Inno Setup compiler unavailable.' }
& $Compiler "/DProductVersion=$version" (Join-Path $PSScriptRoot 'installer\EXPC-IPBan-Manager.iss')
if ($LASTEXITCODE) { throw 'Installer compile failed.' }
$setup = Join-Path $root "artifacts\installer\EXPC-IPBan-Manager-v$version-Setup-x64.exe"
Get-Item -LiteralPath $setup | Select-Object FullName,Length
Get-FileHash -LiteralPath $setup -Algorithm SHA256
