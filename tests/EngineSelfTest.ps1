#Requires -Version 7.2
param([string]$Executable='src/bin/Release/net10.0-windows/Mobius.exe', [string]$LegacyCore)
$ErrorActionPreference='Stop'
$exe=(Resolve-Path $Executable).Path
$passes = if ($LegacyCore) {1,2,'legacy'} else {1,2}
foreach ($pass in $passes) {
    $lab=[IO.Directory]::CreateDirectory("$PSScriptRoot/../.build/lab/$([guid]::NewGuid().ToString('N'))").FullName
    $target=$exe
    if ($pass -eq 'legacy') {
        Copy-Item -LiteralPath (Split-Path $exe) -Destination "$lab/app" -Recurse
        Copy-Item -LiteralPath $LegacyCore -Destination "$lab/app/Mobius.Core.dll" -Force
        $target="$lab/app/Mobius.exe"
    }
    $start=[Diagnostics.ProcessStartInfo]::new($target,'--self-test')
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $start.WindowStyle='Hidden'
    $vars=$start.Environment
    $vars.Clear()
    foreach($key in 'SystemRoot','WINDIR','SystemDrive','DOTNET_ROOT','DOTNET_ROOT_X64') {
        $vars[$key]=[Environment]::GetEnvironmentVariable($key)
    }
    foreach($key in 'USERPROFILE','HOME','TEMP','TMP','LOCALAPPDATA','APPDATA','XDG_CONFIG_HOME') {$vars[$key]=$lab}
    $vars['PATH']=[Environment]::SystemDirectory
    $vars['MAGPIE_PARTNERS']='off'
    $vars['MAGPIE_NO_ACCOUNTS']='1'
    $vars['HTTP_PROXY']=$vars['HTTPS_PROXY']='http://127.0.0.1:1'
    $vars['NO_PROXY']='localhost,127.0.0.1'
    $vars['WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS']='--disable-background-networking --proxy-server=http://127.0.0.1:1 --proxy-bypass-list=localhost;127.0.0.1'
    $child=[Diagnostics.Process]::Start($start)
    $ports=[Collections.Generic.HashSet[int]]::new()
    try {
        $timer=[Diagnostics.Stopwatch]::StartNew()
        while (!$child.HasExited) {
            if ($timer.Elapsed.TotalSeconds -gt 55) {throw 'Self-test timeout'}
            foreach($line in (netstat.exe -ano)) {
                $fields=$line.Trim() -split '\s+'
                if ($fields[-1] -ne $child.Id -or $fields[3] -ne 'LISTENING') {continue}
                if ($fields[1] -notmatch '^127[.]0[.]0[.]1:(\d+)$') {throw 'Non-loopback listener'}
                [void]$ports.Add([int]$Matches[1])
            }
            [void]$child.WaitForExit(40)
        }
        if ($pass -eq 'legacy') {
            if ($child.ExitCode -ne 14 -or $ports.Count -ne 0) {throw 'Desktop accepted a stale engine'}
            Write-Host 'PASS old engine rejected before opening listeners'
            continue
        }
        $settings=Get-Content "$lab/MobiusCheck-*/.config/mobius/settings.json" -Raw | ConvertFrom-Json
        if ($child.ExitCode -or $ports.Count -ne 2 -or !$ports.Contains($settings.port)) {
            throw "Self-test exit $($child.ExitCode), observed $($ports.Count) listeners"
        }
        foreach($port in $ports) {
            $listener=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,$port)
            try {$listener.Start()} finally {$listener.Stop()}
        }
        Write-Host "PASS self-test $pass, two loopback listeners including the configured gateway, both released"
    } finally {
        if (!$child.HasExited) {$child.Kill()}
        $child.Dispose()
    }
}
