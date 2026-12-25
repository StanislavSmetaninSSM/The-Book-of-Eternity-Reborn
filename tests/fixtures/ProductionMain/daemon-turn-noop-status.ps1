param(
    [Management.Automation.Language.ScriptBlockAst]$DaemonAst,
    [ValidateSet('duplicate','absent','entered')]
    [string]$Mode
)
$ErrorActionPreference='Stop'
$n=$DaemonAst.Find({param($x) $x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq 'Process-TurnCore'},$true)
. ([scriptblock]::Create($n.Extent.Text))
function Start-Sleep {param($Milliseconds)}
function Test-GmDaemonPath { param($Path) $Mode -cne 'absent' }
# The actual daemon now selects from the admitted pending read, not a namespace hint.
function Read-GmPromptPending { param($Path,[switch]$AllowMissing) if($Mode -ceq 'absent'){return $null}; @{Request=@{turnNumber=2;requestId='fixture';playerAction='wait'};Hash='exact'} }
function New-GmPromptOperation {
    param($PendingPath,$ExpectedSourceHash,[switch]$LookupFrozen)
    if(!$LookupFrozen -or !$PendingPath -or $ExpectedSourceHash -cne 'exact'){throw 'Unexpected frozen operation lookup.'}
    return $null # This fixture starts with no retained operation; the exercised downstream guard is unchanged.
}
function Get-TurnRequestKey { param($TurnRequest) $TurnRequest.requestId }
function Test-ObservedTerminalRequestKey { param($Key) $Mode -ceq 'duplicate' }
function Test-TurnRequestHasPendingSnapshotContext { param($TurnRequest,$RequestPath,$ExpectedSourceHash,$SamplingMismatch) $true }
function Write-Log { param($Message,$Level,$Color) }
function Write-GmExperienceLessons { throw 'Actual turn body entered.' }
$script:statusCalls=0
$script:IsProcessing=$false
$script:TurnCount=0
function Write-DaemonStatus {
    param($Status,$Reason)
    if ($Status -cne 'running' -or $Reason -cne 'turn_processing_finished') { throw 'Unexpected turn status.' }
    $script:statusCalls++
}
function Assert-GmNotDaemonReadFailure { param($Failure) throw $Failure }
$failure=$null
try { Process-TurnCore -RequestPath '/owned/input/turn_request.json' }
catch { $failure=$_.Exception.Message }
$expectedCount = if($Mode -ceq 'entered'){1}else{0}
$expectedFailure = if($Mode -ceq 'entered'){'Actual turn body entered.'}
if ($script:IsProcessing -or $script:TurnCount -ne $expectedCount -or $script:statusCalls -ne $expectedCount -or $failure -cne $expectedFailure) {
    throw "Unexpected turn lifecycle ($Mode): count=$script:TurnCount status=$script:statusCalls failure=$failure"
}
