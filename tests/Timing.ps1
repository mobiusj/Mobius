param([Parameter(Mandatory)][string]$Csv)
$ErrorActionPreference = 'Stop'
$rows = @(Import-Csv -LiteralPath $Csv)
if ($rows.Count -ne 960) { throw "Expected 960 records, got $($rows.Count)" }
$series = $rows | Group-Object width,dark,scale,network,path
if ($series.Count -ne 32) { throw 'Expected 32 combinations' }
function Summarize($label, $items) {
    $valid = @($items | Where-Object status -eq ok)
    $n = $valid.Count
    $stats = [ordered]@{series=$label; total=$items.Count; incomplete=$items.Count-$n}
    if ($n -gt 0) {
        foreach ($metric in 'feedback','ready','response','task','page','filter','theme') {
            $samples = @($valid | ForEach-Object {
                if ([string]::IsNullOrWhiteSpace($_.$metric)) { throw "Missing $metric" }
                [double]$_.$metric
            } | Sort-Object)
            $mid = [Math]::Floor($n/2)
            $median = if ($n%2) { $samples[$mid] } else { ($samples[$mid-1] + $samples[$mid])/2 }
            $stats[$metric+'Median'] = [Math]::Round($median,4)
            $stats[$metric+'P95'] = $samples[[Math]::Ceiling(0.95*$n)-1]
        }
    }
    [pscustomobject]$stats
}
Summarize 'all' $rows
foreach ($set in $series) {
    if ($set.Count -ne 30 -or ($set.Group.round | Sort-Object -Unique).Count -ne 30) { throw "Invalid rounds for $($set.Name)" }
    Summarize $set.Name $set.Group
}
