param([ValidatePattern('\Amobius_[0-9a-f]{32}\z')][string]$Suite)
$ErrorActionPreference = 'Stop'
$failed = 0
foreach ($case in @(@(4999,600), @(5000,0), @(5001,0))) {
    $actual = @(& "$PSScriptRoot/shipping.ps1" $case[0])
    if ($actual.Count -ne 1 -or $actual[0] -isnot [int] -or $actual[0] -ne $case[1]) {
        $failed = 1
    }
}
if ($Suite) {
    $failure = if ($failed) { '<failure/>' } else { '' }
    $xml = @"
<testsuites>
  <testsuite name="$Suite" tests="1" errors="0" skipped="0" failures="$failed">
    <testcase classname="checkout" name="shipping_threshold">$failure</testcase>
  </testsuite>
</testsuites>
"@
    $file = [IO.File]::Open("$PSScriptRoot/$Suite.xml", [IO.FileMode]::CreateNew)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($xml)
        $file.Write($bytes, 0, $bytes.Length)
    } finally { $file.Dispose() }
}
if ($failed) { 'FAIL shipping threshold' } else { 'PASS shipping threshold' }
exit $failed
