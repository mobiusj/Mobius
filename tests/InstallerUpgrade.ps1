#Requires -Version 7.2
param([Parameter(Mandatory)][string]$OldRelease,
      [Parameter(Mandatory)][string]$NewRelease,
      [string]$Compiler)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path $PSScriptRoot -Parent)
$OldRelease=(Resolve-Path -LiteralPath $OldRelease).Path
$NewRelease=(Resolve-Path -LiteralPath $NewRelease).Path
$qa=(New-Item -ItemType Directory -Path '.build/core310/setup-qa' -Force).FullName
$lab=(New-Item -ItemType Directory -Path "$qa/run-$([guid]::NewGuid().ToString('N').Substring(0,10))").FullName
if(!$Compiler){$compiler=Get-ChildItem -Path "$env:LOCALAPPDATA/electron-builder/Cache/nsis-*/*/makensis.exe" | Select-Object -First 1 -ExpandProperty FullName}
if(!$compiler){throw 'NSIS unavailable'}
$src=(Resolve-Path src).Path
$original=Get-Content -Raw tests/fixtures/setup-3.1.0.nsi
$script=Get-Content -Raw installer/setup.nsi
$token=Split-Path $lab -Leaf
$reg="Software\MobiusSetupTest-$token"
function Convert-LabScript([string]$script){return $script.Replace('Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP}.Desktop.x64',$reg).Replace('$SMPROGRAMS',"$lab\menu").Replace('$DESKTOP',"$lab\desktop").Replace('$LOCALAPPDATA\Programs\${APP}',"$lab\隔离 安装").Replace('..\src\Mobius.ico',"$src\Mobius.ico")
}
$script=Convert-LabScript $script
$previous=Convert-LabScript $original
if($previous.Contains('CurrentVersion\Uninstall') -or !$previous.Contains($reg) -or $previous.Contains('$DESKTOP') -or $previous.Contains('$SMPROGRAMS') -or $previous.Contains('$LOCALAPPDATA')){throw 'Old template isolation failed'}
if($script.Contains('CurrentVersion\Uninstall') -or !$script.Contains($reg) -or $script.Contains('$DESKTOP') -or $script.Contains('$SMPROGRAMS') -or $script.Contains('$LOCALAPPDATA')){throw 'Isolation preflight failed'}
foreach($dir in 'menu','desktop','scratch','user','guard'){New-Item -ItemType Directory -Path "$lab/$dir" | Out-Null}
Set-Content -LiteralPath "$lab/isolated.nsi" -Value $script -Encoding utf8
foreach($version in '3.1.0','3.1.1'){
 $source=if($version -eq '3.1.0'){$OldRelease}else{$NewRelease}
 $hashes=Get-Content "$source/SHA256SUMS.txt"
 $rsa=[Security.Cryptography.RSA]::Create();try{$rsa.ImportFromPem([IO.File]::ReadAllText((Resolve-Path 'src/UpdateKey.pem')));if(!$rsa.VerifyData([IO.File]::ReadAllBytes("$source/SHA256SUMS.txt"),[IO.File]::ReadAllBytes("$source/SHA256SUMS.txt.sig"),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss)){throw 'Signature invalid'}}finally{$rsa.Dispose()}
 foreach($name in 'Mobius.exe',"Mobius-$version-Setup-x64.exe"){ $actual=(Get-FileHash "$source/$name").Hash.ToLowerInvariant(); if($hashes -notcontains "$actual  $name"){throw 'digest invalid'} }
 if($version -eq '3.1.0'){Set-Content -LiteralPath "$lab/isolated.nsi" -Value $previous -Encoding utf8}else{Set-Content -LiteralPath "$lab/isolated.nsi" -Value $script -Encoding utf8}
 $output="$lab/test-$version.exe"
 & $compiler '/V2' '/INPUTCHARSET' 'UTF8' '/DAPP=Mobius' "/DVERSION=$version" "/DVER4=$version.0" "/DSOURCE=$source" "/DOUTPUT=$output" "$lab/isolated.nsi"
 if($LASTEXITCODE -or !(Test-Path $output)){throw 'NSIS failed'}
 Write-Output "PASS $version signed inputs and isolated build"
}
$target="$lab\隔离 安装"; $app="$target\Mobius.exe"; $un="$target\Uninstall-Mobius.exe"; $key="HKCU:\Software\MobiusSetupTest-$token"; $link="$lab\menu\Mobius.lnk"
$old=(Get-FileHash "$OldRelease/Mobius.exe").Hash
$new=(Get-FileHash "$NewRelease/Mobius.exe").Hash
function Confirm-Result($good,$label){if(!$good){throw "FAIL $label"}; Write-Output "PASS $label"}
function Invoke-LabProcess([string]$path,[string]$arguments,[int]$timeout=55000){
 $s=[Diagnostics.ProcessStartInfo]::new($path,$arguments); $s.WorkingDirectory=$lab; $s.UseShellExecute=$false; $s.CreateNoWindow=$true;$s.WindowStyle='Hidden'; $v=$s.Environment; $v.Clear();foreach($name in 'SystemRoot','WINDIR','SystemDrive'){$v[$name]=[Environment]::GetEnvironmentVariable($name)}; $v['PATH']="$env:SystemRoot\System32;$env:SystemRoot"; $v['TMP']=$v['TEMP']="$lab\scratch";foreach($name in 'USERPROFILE','HOME','APPDATA','LOCALAPPDATA','XDG_CONFIG_HOME','XDG_CACHE_HOME','XDG_DATA_HOME'){$v[$name]="$lab\user"};$v['DOTNET_BUNDLE_EXTRACT_BASE_DIR']="$lab\bundle"; $v['MAGPIE_PARTNERS']='off'; $v['MAGPIE_NO_ACCOUNTS']=$v['MAGPIE_NO_INSTALL']=$v['MAGPIE_NO_STATS']=$v['DO_NOT_TRACK']='1'; $v['HTTP_PROXY']=$v['HTTPS_PROXY']=$v['ALL_PROXY']='http://127.0.0.1:1';$v['NO_PROXY']='127.0.0.1,localhost';$v['WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS']='--disable-background-networking --disable-component-update --proxy-server=http://127.0.0.1:1 --proxy-bypass-list=localhost;127.0.0.1'; $p=[Diagnostics.Process]::Start($s);try{if(!$p.WaitForExit($timeout)){ $p.Kill($true);throw 'Timeout'};return $p.ExitCode}finally{$p.Dispose()}
}
function Confirm-Install([string]$version,[string]$digest){$state=Get-ItemProperty -LiteralPath $key; $ok=$state.DisplayVersion -eq $version -and $state.InstallLocation -eq $target -and $state.UninstallString -eq ('"'+$un+'"') -and (Test-Path $un) -and (Test-Path $link) -and (Get-FileHash -LiteralPath $app).Hash -eq $digest;Confirm-Result $ok "$version payload, registry, uninstaller and menu shortcut"}
function Invoke-UninstallCheck{ $exitCode=Invoke-LabProcess $un '/S'; for($j=0;$j -lt 240 -and ((Test-Path $un) -or (Test-Path $key) -or (Test-Path $link));$j++){Start-Sleep -Milliseconds 100};Confirm-Result ($exitCode -eq 0 -and !(Test-Path $un) -and !(Test-Path $app) -and !(Test-Path $link) -and !(Test-Path $key)) 'uninstall removed owned files, registry and shortcut'}
Confirm-Result (!(Test-Path $target) -and !(Test-Path $key)) 'isolated namespace clean'
$sentinel="$lab\user\synthetic-profile.txt"; Set-Content $sentinel 'synthetic-preferences'; $original=(Get-FileHash $sentinel).Hash
Set-Content "$lab\guard\keep.txt" 'test'
$e=Invoke-LabProcess "$lab\test-3.1.1.exe" "/S /D=$lab\guard";Confirm-Result ($e -ne 0 -and !(Test-Path "$lab\guard\Mobius.exe") -and !(Test-Path $key)) 'nonempty unrelated directory refused'
$e=Invoke-LabProcess "$lab\test-3.1.1.exe" "/S /D=$target";Confirm-Result ($e -eq 0) 'clean install in Chinese path with spaces';Confirm-Install '3.1.1' $new
$e=Invoke-LabProcess $app '--self-test';Confirm-Result ($e -eq 0) 'installed app self-test'
Invoke-UninstallCheck
$e=Invoke-LabProcess "$lab\test-3.1.0.exe" "/S /D=$target";Confirm-Result ($e -eq 0) '3.1.0 install';Confirm-Install '3.1.0' $old
$lock=[IO.File]::Open($app,'Open','Read','Read');try{$e=Invoke-LabProcess "$lab\test-3.1.1.exe" "/S /D=$target" 18000}finally{$lock.Dispose()};Confirm-Result ($e -ne 0 -and (Get-FileHash $app).Hash -eq $old) 'locked upgrade refused, prior payload intact'; Confirm-Install '3.1.0' $old
$e=Invoke-LabProcess "$lab\test-3.1.1.exe" "/S /D=$target";Confirm-Result ($e -eq 0) 'in-place upgrade';Confirm-Install '3.1.1' $new
$e=Invoke-LabProcess "$lab\test-3.1.1.exe" "/S /D=$target";Confirm-Result ($e -eq 0) 'same version reinstall';Confirm-Install '3.1.1' $new
$e=Invoke-LabProcess $app '--self-test';Confirm-Result ($e -eq 0) 'upgraded app self-test'
$lock=[IO.File]::Open($app,'Open','Read','Read')
try {
    $e=Invoke-LabProcess $un '/S'
    Start-Sleep -Milliseconds 1200
    Confirm-Install '3.1.1' $new
} finally { $lock.Dispose() }
Set-Content "$target\keep.txt" 'synthetic';Invoke-UninstallCheck; Confirm-Result ((Test-Path "$target\keep.txt") -and (Get-FileHash $sentinel).Hash -eq $original) 'unrelated file and synthetic profile retained'
