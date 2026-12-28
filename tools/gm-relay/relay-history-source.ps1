param([Parameter(Mandatory)][string]$SessionPath)
$ErrorActionPreference = 'Stop'
# Use the original participating helper, not a raw mutable game read.
. (Join-Path $SessionPath 'game_state/control/gm_turn_helper.bootstrap.ps1')
$source = Get-BoeMortalHistorySource
[Console]::Out.WriteLine((ConvertTo-Json -InputObject $source -Depth 6 -Compress))
