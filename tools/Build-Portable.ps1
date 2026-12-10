param([switch]$Uncompressed)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
& (Join-Path $PSScriptRoot 'Assert-UnreleasedVersion.ps1')
$env:DOTNET_CLI_HOME=Join-Path $root 'artifacts\dotnet-home'
$env:NUGET_PACKAGES=Join-Path $root 'artifacts\nuget'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
dotnet restore EXPC-IPBan.sln --configfile NuGet.Config
if($LASTEXITCODE){throw 'RESTORE FAIL'}
dotnet build EXPC-IPBan.sln -c Release --no-restore
if($LASTEXITCODE){throw 'BUILD FAIL'}
dotnet test EXPC-IPBan.sln -c Release --no-build --logger 'trx;LogFileName=phase02.trx' --results-directory artifacts/test-results
if($LASTEXITCODE){throw 'TEST FAIL'}
$compression=(-not $Uncompressed).ToString().ToLowerInvariant()
dotnet publish src/EXPC.IPBanManager.App/EXPC.IPBanManager.App.csproj -c Release -r win-x64 --self-contained true --no-restore "-p:EnableCompressionInSingleFile=$compression" -p:PublishReadyToRun=false -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -o artifacts/portable
if($LASTEXITCODE){throw 'PUBLISH FAIL'}
Copy-Item -LiteralPath (Join-Path $root 'docs\PORTABLE_README.txt') -Destination (Join-Path $root 'artifacts\portable\README.txt') -Force
& (Join-Path $PSScriptRoot 'Collect-Licenses.ps1')
