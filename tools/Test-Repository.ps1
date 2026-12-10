$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
git -c safe.directory=C:/AI/EXPC-IPBan diff --check
if($LASTEXITCODE){throw 'git diff --check failed'}
$files=@(git -c safe.directory=C:/AI/EXPC-IPBan ls-files --others --exclude-standard)
$checked=0
foreach($file in $files){
 if($file -match '^_legacy' -or [IO.Path]::GetExtension($file) -notin @('.cs','.xaml','.csproj','.props','.config','.md','.txt','.ps1','.json')){continue}
 $check=@(git -c safe.directory=C:/AI/EXPC-IPBan -c core.autocrlf=false -c core.whitespace=blank-at-eol,blank-at-eof,space-before-tab,cr-at-eol diff --no-index --check -- NUL $file 2>&1)
 # --no-index implies --exit-code: 1 may simply mean the new file differs from NUL.
 if($LASTEXITCODE -gt 1 -or $check.Count -gt 0){$check | Write-Output;throw ('Untracked diff whitespace failure: '+$file)}
 $checked++
}
foreach($file in Get-ChildItem -LiteralPath (Join-Path $root 'tools') -Filter '*.ps1'){
 $tokens=$null;$errors=$null
 [void][Management.Automation.Language.Parser]::ParseFile($file.FullName,[ref]$tokens,[ref]$errors)
 if($errors.Count){throw ('PowerShell parse errors: '+$file.Name)}
}
$ignored=@('trusted-ips.local.json','PrivateAssets/probe.png','Backups/probe.txt','Logs/probe.log','Recovery/probe.dmp','ipban.config','ipban.sqlite','artifacts/portable/EXPC.IPBanManager.exe','dist/Portable/EXPC-IPBan-Manager-v0.4.0-Portable.exe')
foreach($file in $ignored){git -c safe.directory=C:/AI/EXPC-IPBan check-ignore -q --no-index -- $file; if($LASTEXITCODE -ne 0){throw ('Missing ignore rule: '+$file)}}
foreach($file in @('src/test.cs','docs/test.md','tests/test.cs')){git -c safe.directory=C:/AI/EXPC-IPBan check-ignore -q --no-index -- $file;if($LASTEXITCODE -eq 0){throw ('Source/docs wrongly ignored: '+$file)}}
Write-Output "PASS: tracked diff check; $checked new text diffs; PowerShell parser; .gitignore boundaries."
git -c safe.directory=C:/AI/EXPC-IPBan status --short
