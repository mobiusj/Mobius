#Requires -Version 7.2
param([string]$OutputDirectory = "$PSScriptRoot/dist", [string]$PackageSource)
$ErrorActionPreference='Stop'
$version=([xml](Get-Content -Raw "$PSScriptRoot/src/Mobius.csproj")).Project.PropertyGroup.Version
$stage=[IO.Directory]::CreateDirectory("$PSScriptRoot/.build/compat/$([guid]::NewGuid().ToString('N'))").FullName
$app="$stage/Mobius-$version-Compat-x64"
$dest=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
$zip="$dest/Mobius-$version-Compat-x64.zip"
$restore=if($PackageSource){@('--source',$PackageSource)}else{@()}
if(!$env:NUGET_PACKAGES){$env:NUGET_PACKAGES="$PSScriptRoot/.build/packages"}
dotnet publish "$PSScriptRoot/src/Mobius.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:CompatibilityBuild=true -p:UseSharedCompilation=false -o $app --nologo @restore
if($LASTEXITCODE){throw 'Compatibility publish failed'}
foreach($file in 'Mobius.exe','Mobius.dll','hostfxr.dll','coreclr.dll','Mobius.Core.dll','WebView2Loader.dll','engine/presets.json','licenses/Go-Notices.txt','licenses/WebView2.txt','licenses/WebView2-Notice.txt'){
    if(!(Test-Path -LiteralPath "$app/$file" -PathType Leaf)){throw "Missing $file"}
}
$pin=Get-Content -Raw "$PSScriptRoot/pins/mihomo.json" | ConvertFrom-Json
if((Get-FileHash "$app/engine/mihomo.exe").Hash -ne $pin.windowsExe){throw 'Unexpected network core'}
$runtime=(Get-Content -Raw "$app/Mobius.runtimeconfig.json" | ConvertFrom-Json).runtimeOptions.includedFrameworks
foreach($framework in $runtime){
    $package="$env:NUGET_PACKAGES/$($framework.name).Runtime.win-x64/$($framework.version)"
    foreach($notice in 'LICENSE','LICENSE.TXT','THIRD-PARTY-NOTICES.TXT'){
        if(Test-Path "$package/$notice"){
            $target=if($notice -eq 'LICENSE'){'LICENSE.txt'}else{$notice}
            Copy-Item "$package/$notice" "$app/licenses/$($framework.name)-$target" -Force
        }
    }
}
Copy-Item "$PSScriptRoot/tools/compat/使用说明.txt" $app
$cmd=[IO.File]::ReadAllText("$PSScriptRoot/tools/compat/启动自检.cmd").ReplaceLineEndings([Environment]::NewLine)
[IO.File]::WriteAllText("$app/启动自检.cmd",$cmd)
# A file at the bundle extraction path reproduces a failure of the original single-file app.
$blocked="$stage/blocked"
Set-Content -LiteralPath $blocked -Value 'not a directory'
$start=[Diagnostics.ProcessStartInfo]::new("$app/Mobius.exe")
$start.UseShellExecute=$false
$start.WindowStyle='Hidden'
$start.WorkingDirectory=$app
$start.ArgumentList.Add('--self-test')
$start.Environment['DOTNET_BUNDLE_EXTRACT_BASE_DIR']=$blocked
$start.Environment['MAGPIE_PARTNERS']='off'
$start.Environment['TEMP']=$start.Environment['TMP']=$stage
$proc=[Diagnostics.Process]::Start($start)
try {
    if(!$proc.WaitForExit(120000)){$proc.Kill($true);throw 'Self-test timed out'}
    if($proc.ExitCode){throw "Compatibility self-test failed ($($proc.ExitCode))"}
} finally { $proc.Dispose() }
[IO.Compression.ZipFile]::CreateFromDirectory($app,"$stage/verified.zip",[IO.Compression.CompressionLevel]::Optimal,$true)
[IO.File]::Move("$stage/verified.zip",$zip,$true)
(Get-FileHash $zip).Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($zip) | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
Write-Host "PASS compatibility startup with unavailable extraction directory. Built $zip"
