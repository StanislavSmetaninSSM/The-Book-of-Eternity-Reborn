param([string]$Repo,[string]$Mode,[Management.Automation.Language.ScriptBlockAst]$DaemonAst)
$ErrorActionPreference='Stop'
if (!$DaemonAst) { $DaemonAst=[Management.Automation.Language.Parser]::ParseFile((Join-Path $Repo 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$null,[ref]$null) }
foreach($name in @('Read-CorrelatedValidationRepairRequest','Wait-CorrelatedValidationRepairRequest')){
    $n=$DaemonAst.Find({param($x) $x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $name},$true)
    . ([scriptblock]::Create($n.Extent.Text))
}
$script:LinuxDaemonGuard=$true
$global:BoeMainOperationContext=@{active=$true}
$script:CorrelatedRepairPollMilliseconds=1
$script:probes=0
$script:probeClock=[Diagnostics.Stopwatch]::StartNew()
$script:firstProbeAt=$null
$script:lastProbeAt=$null
$graceMs=20
$RepairRequestFile='/fixture/game_state/control/validation_repair_request.json'
function Get-GmDaemonRepairMarkerProbe {
    $script:probes++
    $script:lastProbeAt=$script:probeClock.ElapsedMilliseconds
    if($null -eq $script:firstProbeAt){$script:firstProbeAt=$script:lastProbeAt}
    if($Mode -ceq 'lost'){throw 'Original response unconfirmed.'}
    if($Mode -ceq 'deferred'){return [pscustomobject]@{matches=$false;deferred=$true}}
    return [pscustomobject]@{matches=$true;files=@()}
}
function Invoke-GmDaemonSnapshotView {param($Snapshot,$Body) & $Body}
function Test-GmDaemonPath { param($Path) if($script:probes -eq 0){throw 'Unexpected production fallback.'}; return $Mode -ceq 'present' }
function Get-GmDaemonText {param($Path) '{"requestId":"expected"}'}
function Test-GmRequestCorrelation {param($ExpectedRequest,$CandidateRequest) $ExpectedRequest.requestId -ceq $CandidateRequest.requestId}
function Assert-GmNotDaemonReadFailure {param($ErrorRecord) throw $ErrorRecord}
$d=$false
try {
    $record=Wait-CorrelatedValidationRepairRequest -TurnRequest @{requestId='expected'} -GraceMilliseconds $graceMs -Deferred ([ref]$d)
} catch {
    if ($Mode -ceq 'lost' -and $_.Exception.Message -ceq 'Original response unconfirmed.' -and $script:probes -eq 1) { return }
    throw
}
if ($Mode -ceq 'lost') { throw 'An unconfirmed original read was suppressed or retried.' }
if($Mode -ceq 'deferred' -and (!$d -or $null -ne $record -or $script:probes -ne 1)){throw 'An unobserved repair was treated as absence or retried.'}
if($Mode -ceq 'present' -and ($d -or $record.requestId -cne 'expected' -or $script:probes -ne 1)){throw 'A current correlated repair was lost.'}
# The production grace is elapsed time, not an exact number of polls. Scheduler
# granularity can change the count; require a second admitted observation after
# the full interval (one millisecond allowance for separate stopwatch rounding).
if($Mode -ceq 'absent' -and ($d -or $null -ne $record -or $script:probes -lt 2 -or
    ($script:lastProbeAt-$script:firstProbeAt) -lt ($graceMs-1))){throw 'Ordinary bounded grace was changed.'}
