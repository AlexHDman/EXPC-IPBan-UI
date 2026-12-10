$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$assets=Get-Content -Raw -LiteralPath (Join-Path $root 'src\EXPC.IPBanManager.App\obj\project.assets.json') | ConvertFrom-Json
$destination=Join-Path $root 'artifacts\portable\LICENSES'
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$copied=0
foreach($library in $assets.libraries.PSObject.Properties){
 if($library.Value.type -ne 'package'){continue}
 $package=Join-Path (Join-Path $root 'artifacts\nuget') $library.Value.path
 $prefix=$library.Name.Replace('/','-')
 foreach($name in $library.Value.files){
  if([IO.Path]::GetFileName($name) -match '^(LICENSE(\.txt|\.md)?|THIRD-PARTY-NOTICES(\.txt|\.md)?)$'){
   Copy-Item -LiteralPath (Join-Path $package $name) -Destination (Join-Path $destination ($prefix+'-'+[IO.Path]::GetFileName($name))) -Force
   $copied++
  }
 }
}
foreach($runtime in @('microsoft.windowsdesktop.app.runtime.win-x64','microsoft.netcore.app.runtime.win-x64')){
 $packageRoot=Join-Path (Join-Path $root 'artifacts\nuget') $runtime
 foreach($version in Get-ChildItem -Directory -LiteralPath $packageRoot){
  foreach($file in Get-ChildItem -File -LiteralPath $version.FullName | Where-Object {$_.Name -match '^(LICENSE(\.txt)?|THIRD-PARTY-NOTICES\.TXT)$'}){
   Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $destination ($runtime+'-'+$version.Name+'-'+$file.Name)) -Force
   $copied++
  }
 }
}
if($copied -lt 5){throw 'Runtime license collection incomplete.'}
Write-Output "License files copied: $copied"
