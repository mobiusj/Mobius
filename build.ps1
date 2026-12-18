#Requires -Version 7.2
param([switch]$CheckOnly,[switch]$BuildOnly)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$cache=[IO.Directory]::CreateDirectory("$PSScriptRoot/.build").FullName
$engine=[IO.Directory]::CreateDirectory("$cache/engine").FullName
$pending=Join-Path $engine 'Mobius.Core.pending'
[IO.File]::WriteAllText($pending,'Rebuild with native/build.ps1 before compiling the desktop.')
$env:NUGET_PACKAGES="$cache/packages"
$env:DOTNET_CLI_HOME="$cache/dotnet"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
function Fetch($file,$url,$sha) {
    if (!(Test-Path -LiteralPath $file)) {
        Invoke-WebRequest -Uri $url -OutFile "$file.part"
        if ((Get-FileHash "$file.part").Hash -ne $sha) {throw "Hash mismatch $file"}
        [IO.File]::Move("$file.part",$file)
    }
    if ((Get-FileHash $file).Hash -ne $sha) {throw "Hash mismatch $file"}
}
$upstream=[IO.Directory]::CreateDirectory("$cache/sources/$([guid]::NewGuid().ToString('N'))").FullName
foreach ($name in 'magpie','cc-switch','mihomo') {
    $pin=Get-Content -Raw "pins/$name.json" | ConvertFrom-Json
    $file="$cache/$name-$($pin.tag).zip"
    Fetch $file "https://codeload.github.com/$($pin.repo)/zip/$($pin.revision)" $pin.sha256
    if ($name -eq 'mihomo') {continue}
    [IO.Compression.ZipFile]::ExtractToDirectory($file,$upstream)
    [IO.Directory]::Move("$upstream/$name-$($pin.revision)","$upstream/$name")
}
$pin=Get-Content -Raw pins/mihomo.json | ConvertFrom-Json
$bundle="$cache/mihomo-win-$($pin.tag).zip"
Fetch $bundle "https://github.com/MetaCubeX/mihomo/releases/download/$($pin.tag)/mihomo-windows-amd64-v1-$($pin.tag).zip" $pin.windowsZip
$zip=[IO.Compression.ZipFile]::OpenRead($bundle)
try {
    [IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry('mihomo-windows-amd64-v1.exe'),"$engine/mihomo.exe",$true)
} finally { $zip.Dispose() }
if((Get-FileHash "$engine/mihomo.exe").Hash -ne $pin.windowsExe){throw 'Unexpected mihomo binary'}
./native/build.ps1 -Source "$upstream/magpie"
py tools/module-notices.py
if ($LASTEXITCODE) {throw 'Module notices failed'}
node --disable-warning=ExperimentalWarning src/catalog.mjs $upstream
if ($LASTEXITCODE) {throw 'Preset build failed'}
if (!$BuildOnly) {
    pwsh -NoProfile -STA -File tests/hover.ps1
    if ($LASTEXITCODE) {throw 'Hover regression'}
}
dotnet build tests/MobiusChecks.csproj -c Release -p:UseSharedCompilation=false --nologo
if ($LASTEXITCODE) {throw 'Build failed'}
if ($BuildOnly) { return }
dotnet tests/bin/Release/net10.0-windows/MobiusChecks.dll --updates
if ($LASTEXITCODE) {throw 'Update checks failed'}
dotnet tests/bin/Release/net10.0-windows/MobiusChecks.dll --resources
if ($LASTEXITCODE) {throw 'Resource checks failed'}
dotnet tests/bin/Release/net10.0-windows/MobiusChecks.dll --perf
if ($LASTEXITCODE) {throw 'UI checks failed'}
dotnet tests/bin/Release/net10.0-windows/MobiusChecks.dll --embedded
if ($LASTEXITCODE) {throw 'Checks failed'}
if ($CheckOnly) {return}
./publish.ps1
