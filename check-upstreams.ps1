#Requires -Version 7.2
# Read-only release report. A tag change requires a compatibility review.
$ErrorActionPreference='Stop'
foreach ($file in Get-ChildItem -LiteralPath "$PSScriptRoot/pins" -Filter '*.json') {
    $pin=Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json
    if ($pin.repo -notmatch '^[\w.-]+/[\w.-]+$') { throw 'Invalid repository name' }
    try {
        $latest=Invoke-RestMethod -Uri "https://api.github.com/repos/$($pin.repo)/releases/latest" -TimeoutSec 15 -Headers @{Accept='application/vnd.github+json'}
        [pscustomobject]@{
            Repository=$pin.repo
            Pinned=$pin.tag
            Latest=$latest.tag_name
            Status=if ($pin.tag -eq $latest.tag_name) {'一致'} else {'需核对'}
            Release=$latest.html_url
        }
    } catch { Write-Warning "无法查询 $($pin.repo) 的发布信息" }
}
