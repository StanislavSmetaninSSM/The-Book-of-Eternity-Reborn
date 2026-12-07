# Exercise the actual maintained script, counting reads at the command boundary.
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot)
$tool = Join-Path $repo 'Tools/Search-GmMemory.ps1'
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('boe-gm-source-' + [guid]::NewGuid().ToString('N'))
$storyReads = [Collections.Generic.List[string]]::new()
$storyListings = [Collections.Generic.List[string]]::new()

function Get-Content {
    param([string]$Path, [string]$Encoding, [switch]$Raw)
    if ([IO.Path]::GetExtension($Path) -eq '.jsonl') {
        $storyReads.Add([IO.Path]::GetFileName($Path))
    }
    Microsoft.PowerShell.Management\Get-Content @PSBoundParameters
}

function Get-ChildItem {
    param([string]$Path, [string]$Filter, [switch]$Recurse)
    if ($Filter -eq '*.jsonl') { $storyListings.Add($Path) }
    Microsoft.PowerShell.Management\Get-ChildItem @PSBoundParameters
}

function Assert-Search {
    param([string]$Source, [string[]]$ExpectedHits, [string[]]$ExpectedReads, [int]$ExpectedListings)

    $storyReads.Clear()
    $storyListings.Clear()
    $raw = & $tool -SessionRoot $fixture -Source $Source -Query 'маяк' -Json
    if ($LASTEXITCODE -ne 0) { throw "Search exited with code $LASTEXITCODE." }
    $hits = @(($raw -join [Environment]::NewLine) | ConvertFrom-Json | ForEach-Object Source)
    if (($hits -join ',') -cne ($ExpectedHits -join ',')) {
        throw "Unexpected hit sources for '${Source}': $hits."
    }
    if (($storyReads -join ',') -cne ($ExpectedReads -join ',') -or $storyListings.Count -ne $ExpectedListings) {
        throw "Unexpected story I/O for '${Source}': reads=$($storyReads -join ','); listings=$($storyListings.Count)."
    }
    Write-Host "PASS '$Source': hits=$($hits.Count), story opens=$($storyReads.Count), listings=$($storyListings.Count)"
}

try {
    $storyDir = Join-Path $fixture 'stories'
    $worldDir = Join-Path $fixture 'game_state/world'
    [void][IO.Directory]::CreateDirectory($storyDir)
    [void][IO.Directory]::CreateDirectory($worldDir)
    [IO.File]::WriteAllText((Join-Path $storyDir 'mortal.jsonl'), '{"turn":10,"narrative":"маяк у дороги"}')
    [IO.File]::WriteAllText((Join-Path $storyDir 'old_journal.jsonl'), '{"turn":11,"narrative":"маяк на карте"}')
    [IO.File]::WriteAllText((Join-Path $worldDir 'world_events.json'), '{"events":[{"turn":12,"title":"маяк зажжён"}]}')
    Assert-Search 'world_events' @('world_events') @() 0
    Assert-Search ' STORIES/MORTAL.JSONL ' @('stories/mortal.jsonl') @('mortal.jsonl') 1
    Assert-Search ' continuity, journals ' @('world_events', 'stories/old_journal.jsonl') @('old_journal.jsonl') 1
    Assert-Search '' @('world_events', 'stories/old_journal.jsonl', 'stories/mortal.jsonl') @('mortal.jsonl','old_journal.jsonl') 1
} finally {
    if ([IO.Directory]::Exists($fixture)) { [IO.Directory]::Delete($fixture, $true) }
}
