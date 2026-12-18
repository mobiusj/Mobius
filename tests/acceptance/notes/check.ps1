$ErrorActionPreference = 'Stop'
$source = @(Get-Content -LiteralPath "$PSScriptRoot/bulletin.md" -Encoding UTF8)
$quote = @(Get-Content -LiteralPath "$PSScriptRoot/quote.md" -Encoding UTF8)
if ($quote.Count -ne 1 -or $source.Count -ne 4 -or
    -not $source[2].StartsWith('The north pier ') -or
    -not [string]::Equals($quote[0], $source[2], [StringComparison]::Ordinal)) {
    'FAIL bulletin quote'
    exit 1
}
'PASS bulletin quote'
exit 0
