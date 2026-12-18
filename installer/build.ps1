#Requires -Version 7.2
param(
    [string]$Compiler = 'makensis.exe',
    [string]$LegacySource,
    [string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if ($LegacySource) {
    $app='MoBi'
    $source=(Resolve-Path -LiteralPath $LegacySource).Path
} else {
    $app='Mobius'
    $source=(Resolve-Path -LiteralPath (Join-Path $root 'dist')).Path
    if($env:MOBIUS_OUTPUT){$source=(Resolve-Path -LiteralPath $env:MOBIUS_OUTPUT).Path}
}
if (!$OutputDirectory) { $OutputDirectory=$source }
$dest=(Resolve-Path -LiteralPath $OutputDirectory).Path
$info=(Get-Item -LiteralPath (Join-Path $source "$app.exe")).VersionInfo
if ($info.ProductName -cne $app) {throw 'Unexpected application name'}
$version=$info.ProductVersion
$fullVersion=([version]$version).ToString(3)+'.0'
$output=Join-Path $dest "$app-$version-Setup-x64.exe"
$options=@('/V2','/INPUTCHARSET','UTF8',"/DAPP=$app","/DVERSION=$version","/DVER4=$fullVersion","/DSOURCE=$source","/DOUTPUT=$output")
if ($LegacySource) { $options+='/DLEGACY' }
& $Compiler @options (Join-Path $PSScriptRoot 'setup.nsi')
if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $output)) {throw 'Setup build failed'}
$assets=if ($LegacySource) { $output } else { @((Join-Path $source 'Mobius.exe'),$output,(Join-Path $source 'Third-Party-Notices.zip'),(Join-Path $source 'mihomo-v1.19.35.zip')) }
$hashes=foreach ($file in $assets) {
    (Get-FileHash -LiteralPath $file).Hash.ToLowerInvariant()+'  '+(Split-Path $file -Leaf)
}
$hashes | Set-Content -LiteralPath (Join-Path $dest 'SHA256SUMS.txt') -Encoding ascii
Write-Host "Built $output"
