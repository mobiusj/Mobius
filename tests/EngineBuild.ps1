#Requires -Version 7.2
# Exercise the real build in a disposable copy, preserving the developer's cache.
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
$pin=Get-Content pins/magpie.json -Raw | ConvertFrom-Json
$lab=[IO.Directory]::CreateDirectory("$PWD/.build/lab/$([guid]::NewGuid().ToString('N'))").FullName
foreach($dir in 'pins','src','native','tools','.build/engine') {
    [void][IO.Directory]::CreateDirectory("$lab/$dir")
}
Copy-Item build.ps1 $lab
Copy-Item pins/magpie.json "$lab/pins"
Copy-Item src/Mobius.csproj "$lab/src"
Copy-Item native/* "$lab/native"
Copy-Item tools/*.py "$lab/tools"
$core="$lab/.build/engine/Mobius.Core.dll"
Copy-Item .build/engine/Mobius.Core.dll $core
$original=(Get-FileHash $core).Hash
$archive=".build/magpie-$($pin.tag).zip"
[IO.File]::WriteAllText("$lab/$archive",'damaged')
foreach($attempt in 1,2) {
    try {
        & "$lab/build.ps1" -CheckOnly
        throw 'Damaged archive accepted'
    } catch {
        if ($_.Exception.Message -notlike 'Hash mismatch *') {throw}
    } finally {Set-Location "$PSScriptRoot/.."}
    if ((Get-FileHash $core).Hash -ne $original) {throw 'Last working DLL lost'}
    $log=dotnet msbuild "$lab/src/Mobius.csproj" -t:CheckWorkspaceEngine -nologo 2>&1
    if (!$LASTEXITCODE -or "$log" -notmatch 'Workspace engine build incomplete') {throw 'Desktop can reuse a stale engine'}
    Write-Host "PASS damaged archive rejected, desktop build blocked and original DLL recoverable ($attempt)"
}
# Simulate a fresh native-only build using a missing source directory.
[IO.File]::Delete("$lab/.build/engine/Mobius.Core.pending")
try {
    & "$lab/native/build.ps1" -Source "$lab/absent"
    throw 'Missing source accepted'
} catch [System.Management.Automation.ItemNotFoundException] {}
if (!(Test-Path "$lab/.build/engine/Mobius.Core.pending")) {throw 'Missing source allowed a stale desktop build'}
Write-Host 'PASS missing source blocks stale desktop build'
Copy-Item $archive "$lab/$archive" -Force
$source=[IO.Directory]::CreateDirectory("$lab/source").FullName
[IO.File]::WriteAllText("$source/main.go",'package main')
try {
    & "$lab/native/build.ps1" -Source $source
    throw 'Unverified source accepted'
} catch {
    if ($_.Exception.Message -ne 'Unverified Magpie source') {throw}
}
if ((Get-FileHash $core).Hash -ne $original) {throw 'Last working DLL lost'}
Write-Host 'PASS unverified source rejected before compilation'
