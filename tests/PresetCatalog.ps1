#Requires -Version 7.2
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$pin=Get-Content -Raw "$root/pins/cc-switch.json" | ConvertFrom-Json
$file="$root/.build/cc-switch-$($pin.tag).zip"
if((Get-FileHash $file).Hash -ne $pin.sha256){throw 'CC Switch archive digest mismatch'}
$lab=[IO.Directory]::CreateDirectory("$root/.build/lab/$([guid]::NewGuid().ToString('N'))").FullName
foreach($sub in 'cc-switch/src/config','cc-switch/src/utils','src','.build/engine'){
    [void][IO.Directory]::CreateDirectory("$lab/$sub")
}
Copy-Item "$root/src/catalog.mjs" "$lab/src"
$archive=[IO.Compression.ZipFile]::OpenRead($file)
try {
    $prefix="cc-switch-$($pin.revision)/"
    foreach($entry in $archive.Entries){
        if(!$entry.FullName.StartsWith($prefix)){throw 'CC Switch revision mismatch'}
        $relative=$entry.FullName.Substring($prefix.Length)
        if($relative -match '^(LICENSE|src/config/[a-zA-Z0-9_-]+[.]ts|src/utils/grokBuildConfig[.]ts)$'){
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,"$lab/cc-switch/$relative")
        }
    }
} finally { $archive.Dispose() }
function Read-PresetNotice($path){ (Get-Content -Raw $path).Replace([string][char]13,'').Trim() }
if((Read-PresetNotice "$lab/cc-switch/LICENSE") -cne (Read-PresetNotice "$root/licenses/cc-switch.txt")){throw 'CC Switch notice mismatch'}
function Build-CheckedCatalog {
    node --disable-warning=ExperimentalWarning "$lab/src/catalog.mjs" $lab
    if($LASTEXITCODE){throw 'Catalog generation failed'}
}
Build-CheckedCatalog
$output="$lab/.build/engine/presets.json"
if((Get-FileHash $output).Hash -ne (Get-FileHash "$root/.build/engine/presets.json").Hash){throw 'Stale bundled catalog'}
$original=Get-Content -Raw $output | ConvertFrom-Json
if($original.Count -ne 1148){throw 'Review new preset inventory'}
foreach ($item in $original) {
    if(($item.PSObject.Properties.Name -join ',') -cne 'Client,Name,Endpoint,Model,Official,Protocol,RequiresLogin' -or
        $item.Endpoint -match '[@?#]' -or $item.Model -match '[^a-zA-Z0-9_./:@-]' -or
        $item.Name -match '(?i)(bearer |sk-[a-z0-9]{20,}|[?&]key=)'){throw 'Unexpected preset field or value'}
}
Add-Content "$lab/cc-switch/src/config/codexProviderPresets.ts" @"

codexProviderPresets.push({name:'hidden-fixture', hidden:true});
codexProviderPresets.push({name:'visible-fixture', baseUrl:'https://lab.invalid/v1?key=private-fixture', auth:{OPENAI_API_KEY:'private-fixture'}});
"@
Build-CheckedCatalog
$json=Get-Content -Raw $output
if($json -match 'hidden-fixture|private-fixture' -or $json -notmatch 'visible-fixture'){throw 'Hidden or private data filter failure'}
Write-Output 'PASS pinned catalog, license, inventory, hidden entry and credential checks'
