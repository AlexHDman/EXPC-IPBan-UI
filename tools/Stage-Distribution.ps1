[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$VerificationPath,
    [Parameter(Mandatory = $true)][string]$ReleaseDate,
    [string]$Version = '',
    [switch]$BuildOnlyCandidate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot)).TrimEnd('\')
if (-not $projectRoot.Equals('C:\AI\EXPC-IPBan', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Distribution staging is restricted to C:\AI\EXPC-IPBan.'
}

function Assert-NoReparsePath([string]$Path) {
    $checkedPath = [IO.Path]::GetFullPath($Path)
    while ($checkedPath) {
        if (Test-Path -LiteralPath $checkedPath) {
            $entry = Get-Item -LiteralPath $checkedPath -Force
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Reparse path is not permitted: $checkedPath"
            }
        }
        $parentPath = [IO.Path]::GetDirectoryName($checkedPath.TrimEnd('\'))
        if (-not $parentPath -or $parentPath -eq $checkedPath) { break }
        $checkedPath = $parentPath
    }
}

function Resolve-ProjectPath([string]$Path) {
    if (-not [IO.Path]::IsPathRooted($Path)) { $Path = Join-Path $projectRoot $Path }
    $resolvedPath = [IO.Path]::GetFullPath($Path)
    if (-not $resolvedPath.StartsWith($projectRoot + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "Path is outside the canonical project: $resolvedPath"
    }
    Assert-NoReparsePath $resolvedPath
    return $resolvedPath
}

function Get-OrdinaryTree([string]$Directory) {
    Assert-NoReparsePath $Directory
    foreach ($entry in Get-ChildItem -LiteralPath $Directory -Force) {
        if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Reparse entry is not permitted: $($entry.FullName)"
        }
        $entry
        if ($entry.PSIsContainer) { Get-OrdinaryTree $entry.FullName }
    }
}

function Get-BytesHash([byte[]]$Bytes) {
    $algorithm = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($algorithm.ComputeHash($Bytes)).Replace('-', '') }
    finally { $algorithm.Dispose() }
}

Assert-NoReparsePath $projectRoot
$verificationFile = Resolve-ProjectPath $VerificationPath
if (-not (Test-Path -LiteralPath $verificationFile -PathType Leaf)) { throw 'Verification JSON is missing.' }
$evidence = Get-Content -LiteralPath $verificationFile -Raw | ConvertFrom-Json
foreach ($required in @('ProjectRoot', 'SourcePath', 'SourceSHA256', 'Build', 'Tests', 'Publish', 'PortableLaunch', 'Privacy', 'InstallerSHA256', 'InstallerBuild', 'Install', 'Upgrade', 'Uninstall', 'ProgramDataPreservation', 'InstalledLaunch', 'Baseline', 'Visual')) {
    if ($null -eq $evidence.PSObject.Properties[$required]) { throw "Verification field is missing: $required" }
}
if ([string]$evidence.ProjectRoot -cne 'C:\AI\EXPC-IPBan') { throw 'Verification is for a different project.' }
if (([string]$evidence.SourcePath).Replace('\', '/') -cne 'artifacts/portable/EXPC.IPBanManager.exe') {
    throw 'Verification is not bound to the canonical portable source.'
}
$requiredChecks = @('Build', 'Tests', 'Publish', 'PortableLaunch', 'Privacy', 'InstallerBuild', 'Baseline', 'Visual')
$lifecycleChecks = @('Install', 'Upgrade', 'Uninstall', 'ProgramDataPreservation', 'InstalledLaunch')
if ($BuildOnlyCandidate) {
    # Explicit operator choice: no installer execution. Never represent inherited evidence as a new PASS.
    if ($null -eq $evidence.PSObject.Properties['DistributionKind'] -or $evidence.DistributionKind -cne 'BUILD_ONLY_CANDIDATE') { throw 'Explicit build-only candidate evidence required.' }
    foreach ($check in $lifecycleChecks) {
        if ([string]$evidence.$check -cne 'NOT VERIFIED - user prohibited installation') { throw "Build-only lifecycle must be explicitly unverified: $check" }
    }
}
else { $requiredChecks += $lifecycleChecks }
foreach ($check in $requiredChecks) {
    if ([string]$evidence.$check -cne 'PASS') { throw "Required verification did not PASS: $check" }
}
$approvedHash = ([string]$evidence.SourceSHA256).ToUpperInvariant()
if ($approvedHash -cnotmatch '^[0-9A-F]{64}$') { throw 'Verification SHA-256 is invalid.' }

$propsFile = Resolve-ProjectPath 'Directory.Build.props'
[xml]$props = Get-Content -LiteralPath $propsFile -Raw
$projectVersion = [string]$props.Project.PropertyGroup.Version
if (-not $Version) { $Version = $projectVersion }
if ($Version -notmatch '^\d+\.\d+\.\d+(?:-[0-9A-Za-z][0-9A-Za-z.-]*)?$') { throw 'Release version is invalid.' }
if ($Version -cne $projectVersion) { throw 'Release version must match Directory.Build.props.' }
if ($null -ne $evidence.PSObject.Properties['Version'] -and [string]$evidence.Version -cne $Version) {
    throw 'Verification version does not match the release.'
}
$parsedDate = [datetime]::MinValue
if (-not [datetime]::TryParseExact($ReleaseDate, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::None, [ref]$parsedDate)) {
    throw 'ReleaseDate must be the explicitly approved Moscow date in YYYY-MM-DD format.'
}

$sourceFile = Resolve-ProjectPath 'artifacts\portable\EXPC.IPBanManager.exe'
if (-not (Test-Path -LiteralPath $sourceFile -PathType Leaf)) { throw 'Canonical portable source is missing.' }
if ((Get-FileHash -LiteralPath $sourceFile -Algorithm SHA256).Hash -cne $approvedHash) {
    throw 'Canonical portable SHA-256 differs from verified evidence; staging stopped.'
}
$licenseRoot = Resolve-ProjectPath 'artifacts\portable\LICENSES'
if (-not (Test-Path -LiteralPath $licenseRoot -PathType Container)) { throw 'Distributable licenses are missing.' }
$licenseEntries = @(Get-OrdinaryTree $licenseRoot)
$licenseFiles = @($licenseEntries | Where-Object { -not $_.PSIsContainer })
if ($licenseFiles.Count -eq 0) { throw 'Distributable licenses are empty.' }
foreach ($license in $licenseFiles) {
    if ($license.Name -notmatch '(?i)(LICENSE|NOTICES?)(\.txt|\.md)?$') {
        throw "Unexpected non-notice file in distributable LICENSES: $($license.Name)"
    }
}

$distRoot = Resolve-ProjectPath 'dist'
$portableName = "EXPC-IPBan-Manager-v$Version-Portable.exe"
$portableRelative = "Portable/$portableName"
$installerName = "EXPC-IPBan-Manager-v$Version-Setup-x64.exe"
$installerRelative = "Installer/$installerName"
$installerSource = Resolve-ProjectPath (Join-Path 'artifacts\installer' $installerName)
$installerHash = ([string]$evidence.InstallerSHA256).ToUpperInvariant()
if ($installerHash -cnotmatch '^[0-9A-F]{64}$' -or (Get-FileHash -LiteralPath $installerSource -Algorithm SHA256).Hash -cne $installerHash) { throw 'Installer differs from verified evidence.' }
$utf8 = [Text.UTF8Encoding]::new($false)
$installerValidation = if ($BuildOnlyCandidate) { 'Build-only candidate. Installation, upgrade and uninstall of this version: NOT VERIFIED.' } else { 'Installation, upgrade and uninstall verified.' }
$readme = @"
EXPC IPBan Manager
Version: $Version
Build date: $ReleaseDate (Europe/Moscow)
Architecture: x64
Windows target: Windows 11

Portable: $portableRelative
Self-contained service/recovery edition; a separate .NET runtime installation is not required.
Launch the portable EXE and approve its administrator permission request.

Installer: $installerRelative
Standard installed edition for the current administrator profile only.
Run Setup using Run as administrator. Shortcuts and app registration are current-user only.
Verified older all-users Manager packages are migrated; IPBan and ProgramData are preserved.
$installerValidation
Installer installs EXPC Manager only. IPBan itself is managed from inside EXPC IPBan Manager.
Uninstalling Manager preserves IPBan and local settings, trusted presets, logs and backups.

SHA-256 checksums: SHA256SUMS.txt
Third-party licenses and notices: Portable/LICENSES/
"@
$readmeBytes = $utf8.GetBytes($readme.Replace("`r`n", "`n").TrimEnd() + "`n")
$checksumBytes = $utf8.GetBytes($approvedHash + '  ' + $portableRelative + "`n" + $installerHash + '  ' + $installerRelative + "`n")
$manifest = [Collections.Generic.List[object]]::new()
$manifest.Add([pscustomobject]@{ Relative = $portableRelative; Source = $sourceFile; Bytes = $null; Hash = $approvedHash })
$manifest.Add([pscustomobject]@{ Relative = $installerRelative; Source = $installerSource; Bytes = $null; Hash = $installerHash })
foreach ($license in $licenseFiles) {
    $relative = 'Portable/LICENSES/' + $license.FullName.Substring($licenseRoot.Length + 1).Replace('\', '/')
    $manifest.Add([pscustomobject]@{ Relative = $relative; Source = $license.FullName; Bytes = $null; Hash = (Get-FileHash -LiteralPath $license.FullName -Algorithm SHA256).Hash })
}
# Metadata is written last, after the EXE and all notices have been verified.
$manifest.Add([pscustomobject]@{ Relative = 'README.txt'; Source = $null; Bytes = $readmeBytes; Hash = (Get-BytesHash $readmeBytes) })
$manifest.Add([pscustomobject]@{ Relative = 'SHA256SUMS.txt'; Source = $null; Bytes = $checksumBytes; Hash = (Get-BytesHash $checksumBytes) })
$allowedFiles = @{}
$allowedDirectories = @{ $distRoot = $true }
foreach ($relative in @('Portable', 'Installer', 'Portable\LICENSES')) {
    $directory = Resolve-ProjectPath (Join-Path 'dist' $relative)
    $allowedDirectories[$directory] = $true
}
foreach ($licenseDirectory in @($licenseEntries | Where-Object { $_.PSIsContainer })) {
    $relative = $licenseDirectory.FullName.Substring($licenseRoot.Length + 1)
    $directory = Resolve-ProjectPath (Join-Path 'dist\Portable\LICENSES' $relative)
    $allowedDirectories[$directory] = $true
}
foreach ($item in $manifest) {
    $destination = Resolve-ProjectPath (Join-Path 'dist' $item.Relative)
    $allowedFiles[$destination] = $item
}

# Inspect the complete output tree before any write. Unknown or different content is never overwritten.
if (Test-Path -LiteralPath $distRoot) {
    if (-not (Test-Path -LiteralPath $distRoot -PathType Container)) { throw 'dist is not a directory.' }
    foreach ($entry in Get-OrdinaryTree $distRoot) {
        if ($entry.PSIsContainer) {
            if (-not $allowedDirectories.ContainsKey($entry.FullName)) { throw "Unexpected distribution directory: $($entry.FullName)" }
        }
        elseif (-not $allowedFiles.ContainsKey($entry.FullName)) { throw "Unexpected distribution file: $($entry.FullName)" }
        elseif ((Get-FileHash -LiteralPath $entry.FullName -Algorithm SHA256).Hash -cne $allowedFiles[$entry.FullName].Hash) {
            throw "Existing distribution file differs; manual review required: $($entry.FullName)"
        }
    }
}
foreach ($directory in @($allowedDirectories.Keys | Sort-Object { $_.Length })) {
    Assert-NoReparsePath $directory
    if (-not (Test-Path -LiteralPath $directory)) { New-Item -ItemType Directory -Path $directory | Out-Null }
    elseif (-not (Test-Path -LiteralPath $directory -PathType Container)) { throw "Output directory is occupied by a file: $directory" }
}
foreach ($item in $manifest) {
    $destination = Resolve-ProjectPath (Join-Path 'dist' $item.Relative)
    if (Test-Path -LiteralPath $destination) {
        if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -cne $item.Hash) {
            throw "Distribution changed after preflight; refusing overwrite: $destination"
        }
        continue
    }
    $outputStream = [IO.File]::Open($destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        if ($null -ne $item.Source) {
            Assert-NoReparsePath $item.Source
            $inputStream = [IO.File]::Open($item.Source, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
            try { $inputStream.CopyTo($outputStream) }
            finally { $inputStream.Dispose() }
        }
        else { $outputStream.Write($item.Bytes, 0, $item.Bytes.Length) }
        $outputStream.Flush()
    }
    finally { $outputStream.Dispose() }
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -cne $item.Hash) {
        throw "Staged file failed SHA-256 verification; distribution is incomplete: $destination"
    }
}
$installerDirectory = Join-Path $distRoot 'Installer'
if (@(Get-ChildItem -LiteralPath $installerDirectory -Force).Count -ne 1) { throw 'Installer directory must contain exactly the verified setup.' }
Write-Output "DISTRIBUTION STAGED: $portableRelative"
Write-Output "SHA256: $approvedHash"
Write-Output "INSTALLER: $installerRelative"
Write-Output "INSTALLER SHA256: $installerHash"
