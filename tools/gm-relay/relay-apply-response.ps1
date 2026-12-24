param([Parameter(Mandatory)][string]$SessionPath,[Parameter(Mandatory)][string]$RequestPath,[Parameter(Mandatory)][string]$ResponsePath)
$ErrorActionPreference = 'Stop'
trap {
    $relayOriginalFailure = $_
    try {
        # Retain the existing causal exception; diagnostics cannot replace it.
        [Console]::Error.WriteLine($relayOriginalFailure.Exception.ToString())
        [Console]::Error.WriteLine($relayOriginalFailure.ScriptStackTrace)
    } catch {}
    break
}
# Fixed developer packet consumer, no dynamic script evaluation, jobs or spawned commands.
. (Join-Path $SessionPath 'game_state/control/gm_turn_helper.bootstrap.ps1')
$request = Get-Content -LiteralPath $RequestPath -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
$packet = Get-Content -LiteralPath $ResponsePath -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
$maxWrites = 256
if ($request.Contains('Limits') -and $null -ne $request.Limits -and $request.Limits.Contains('ResponseWrites')) { $maxWrites = [int]$request.Limits['ResponseWrites'] }
if ($maxWrites -lt 1 -or $maxWrites -gt 4096) { throw "Invalid response write limit: $maxWrites." }
if ($packet.Completion -cne $request.Kind -or $packet.Writes.Count -gt $maxWrites) { throw "Response kind/count mismatch. Maximum writes: $maxWrites." }
function Assert-RelayWitnesses {
    Invoke-BoeHelperScope -Mode 'read' -Body {
        foreach ($entry in $request.Witnesses.GetEnumerator()) {
            $path = Resolve-BoeSessionPath -RelativePath $entry.Key
            $digest = Get-BoeFileSha256 -Path $path
            $actual = if ([string]::IsNullOrEmpty($digest)) { 'missing' } else { $digest.ToLowerInvariant() }
            if ($actual -cne $entry.Value) { throw "Original request/pending changed: $($entry.Key)" }
        }
    }
}
# Validate the entire packet before the first mutation using the already
# negotiated original helper's canonical read scope and sharing wait.
# Read-BoeJson records the exact bytes' read hash; do not open each target
# again just to calculate the same fingerprint. The actual writer below
# still gets and revalidates every explicit original witness.
Invoke-BoeHelperScope -Mode 'read' -Body {
    Assert-RelayWitnesses
    $paths = @{}
    foreach ($write in $packet.Writes) {
        $path = [string]$write.Path
        if ($paths.ContainsKey($path)) { throw 'Duplicate output target.' }
        $paths[$path] = $true
        $full = Resolve-BoeSessionPath -RelativePath $path
        $actual = 'missing'
        if (Test-BoePath -LiteralPath $full) {
            $null = Read-BoeJson -RelativePath $path
            if (!$script:BoeReadBaselines.ContainsKey($full)) { throw 'Original helper target read witness absent.' }
            $actual = $script:BoeReadBaselines[$full]
        }
        if ($actual -cne $write.ExpectedSHA256) { throw "GM read witness changed: $path" }
    }
}
foreach ($write in $packet.Writes) {
    # The writer's original lease rechecks these exact witnesses before
    # publication. A separate preliminary raw hash would be redundant.
    $witnesses = @{} + $request.Witnesses
    $witnesses[[string]$write.Path] = [string]$write.ExpectedSHA256
    Write-BoeJson -RelativePath $write.Path -Data $write.Data -ExpectedReadWitnesses $witnesses
}
Assert-RelayWitnesses
if ($request.Kind -ceq 'turn') { Complete-BoeTurn -FilesModified @($packet.FilesModified) }
else { Complete-BoeValidationRepair }
