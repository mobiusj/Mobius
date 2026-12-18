#Requires -Version 7.2
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$version=([xml](Get-Content -Raw src/Mobius.csproj)).Project.PropertyGroup.Version
$dist=[IO.Directory]::CreateDirectory("$PSScriptRoot/dist").FullName
if($env:MOBIUS_OUTPUT) { $dist=[IO.Directory]::CreateDirectory($env:MOBIUS_OUTPUT).FullName }
$stage=[IO.Directory]::CreateDirectory("$PSScriptRoot/.build/publish/$([guid]::NewGuid().ToString('N'))").FullName
$app="$stage/app"
$env:NUGET_PACKAGES="$PSScriptRoot/.build/packages"
$notices=[IO.Directory]::CreateDirectory("$PSScriptRoot/.build/notices").FullName
dotnet build src/Mobius.csproj -c Release -r win-x64 --self-contained true -p:UseSharedCompilation=false --nologo
if ($LASTEXITCODE) {throw 'Runtime resolution failed'}
$runtime=(Get-Content -Raw 'src/bin/Release/net10.0-windows/win-x64/Mobius.runtimeconfig.json' | ConvertFrom-Json).runtimeOptions.includedFrameworks
foreach($framework in $runtime) {
    $package="$env:NUGET_PACKAGES/$($framework.name).Runtime.win-x64/$($framework.version)"
    foreach($notice in 'LICENSE','LICENSE.TXT','THIRD-PARTY-NOTICES.TXT') {
        if(Test-Path "$package/$notice") {
            $target=if($notice -eq 'LICENSE'){'LICENSE.txt'}else{$notice}
            Copy-Item "$package/$notice" "$notices/$($framework.name)-$target"
        }
    }
}
if(!(Test-Path "$notices/Microsoft.NETCore.App-LICENSE.TXT")){throw 'Missing runtime license'}
dotnet publish src/Mobius.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:UseSharedCompilation=false -o $app --nologo
if ($LASTEXITCODE) {throw 'Publish failed'}
if((Get-ChildItem -LiteralPath $app -Force).Count -ne 1){throw 'Unexpected external dependencies'}
if((Get-Item "$app/Mobius.exe").VersionInfo.ProductVersion -ne $version){throw 'Version mismatch'}
$env:DOTNET_BUNDLE_EXTRACT_BASE_DIR="$stage/cache"
try {
    foreach($pass in 1,2) {
        $test=Start-Process -FilePath "$app/Mobius.exe" -ArgumentList '--self-test' -WindowStyle Hidden -WorkingDirectory $app -PassThru
        if(!$test.WaitForExit(55000)){ $test.Kill();throw 'Self test timed out' }
        if($test.ExitCode -ne 0){throw "Single file check failed $($test.ExitCode)"}
        if((Get-ChildItem $app -Force).Count -ne 1){throw 'Unexpected adjacent files'}
        Write-Host "PASS isolated app launch $pass (Agent, panel, license files, single EXE)"
    }
    $unpacked=Get-ChildItem "$stage/cache/Mobius" -Directory | Select-Object -First 1
    $pin=Get-Content -Raw pins/mihomo.json | ConvertFrom-Json
    if((Get-FileHash (Join-Path $unpacked.FullName 'engine/mihomo.exe')).Hash -ne $pin.windowsExe){throw 'Wrong bundled network core'}
    Copy-Item ".build/mihomo-$($pin.tag).zip" "$dist/mihomo-$($pin.tag).zip" -Force
    if((Get-FileHash "$dist/mihomo-$($pin.tag).zip").Hash -ne $pin.sha256){throw 'Wrong core source'} 
    foreach($name in 'licenses/mihomo.txt','engine/presets.json','Mobius.Core.dll','WebView2Loader.dll','licenses/Go-Notices.txt','licenses/Components.txt','licenses/Microsoft.NETCore.App-LICENSE.TXT','licenses/WebView2.txt','licenses/WebView2-Notice.txt','licenses/Magpie-Dependencies.txt','licenses/NSIS.txt','licenses/Additional-Notices.txt') {
        if(!(Test-Path (Join-Path $unpacked.FullName $name))){throw "Missing $name"}
    }
    if((Get-ChildItem $app -Force).Count -ne 1){throw 'Unexpected adjacent files'}
    Compress-Archive -LiteralPath (Join-Path $unpacked.FullName 'licenses') -DestinationPath "$dist/Third-Party-Notices.zip" -Force
} finally { Remove-Item Env:DOTNET_BUNDLE_EXTRACT_BASE_DIR -ErrorAction SilentlyContinue }
[IO.File]::Move("$app/Mobius.exe","$dist/Mobius.exe",$true)
$hash=(Get-FileHash "$dist/Mobius.exe").Hash.ToLowerInvariant()
"$hash  Mobius.exe" | Set-Content "$dist/SHA256SUMS.txt" -Encoding ascii
Write-Host "PASS single file self-test · Published $dist/Mobius.exe"
