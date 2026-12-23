param([Parameter(Mandatory=$true)][string]$Repo, [ValidateSet('lost','typed-refused-status-error','no-loss-status-error')][string]$Mode='lost',[Management.Automation.Language.ScriptBlockAst]$DaemonAst)
$ErrorActionPreference='Stop'
$script:scenario=$Mode
$script:GmTrajectoryLedgerPath="/owned/game_session/game_state/control/gm_trajectory.jsonl"
$OutputDir="/owned/game_session/output"
$ast=$DaemonAst
if($null -eq $ast) {
    $parseErrors=$null
    $ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $Repo 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$null,[ref]$parseErrors)
    if($parseErrors.Count){throw $parseErrors[0]}
}
foreach($name in @('Process-TurnCore','Write-GmTrajectoryRecord','Get-GmTrajectoryRollbackEvents')){
  $block=$ast.Find({param($x) $x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $name},$true)
  if($null -eq $block){throw "Missing actual function $name"}
  . ([scriptblock]::Create($block.Extent.Text))
}
. (Join-Path $Repo 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
$GameSessionPath='/owned/game_session'; $ControlDir="$GameSessionPath/game_state/control"; $ReadyDir="$GameSessionPath/ready"
$script:IsProcessing=$false; $script:TurnCount=0; $script:ErrorCount=0
$global:BoeMainOperationContext=@{lost=$false}
$script:visited=[Collections.Generic.List[string]]::new()
$script:original=New-GmDaemonReadFailure 'Original snapshot request or reply unavailable; no replay.' ([IO.IOException]::new('fixture first body read'))
function Start-Sleep {param($Milliseconds)}
function Write-Host {}
function Write-Log {param($Message,$Level,$Color)}
function Read-GmPromptPending {param($Path) @{Request=@{turnNumber=2;requestId='fixture-turn';playerAction='wait'};Hash='exact'}}
function New-GmPromptOperation {
    param($PendingPath,$ExpectedSourceHash,[switch]$LookupFrozen)
    if(!$LookupFrozen -or !$PendingPath -or $ExpectedSourceHash -cne 'exact'){throw 'Unexpected frozen operation lookup.'}
    return $null # This fixture starts with no retained operation; the exercised downstream guard is unchanged.
}
function Get-TurnRequestKey {param($TurnRequest) $TurnRequest.requestId}
function Test-ObservedTerminalRequestKey {param($Key) $false}
function Test-TurnRequestHasPendingSnapshotContext {param($TurnRequest,$RequestPath,$ExpectedSourceHash,$SamplingMismatch) $true}
function Test-GmPromptSourceCurrent {param($Path,$Hash) $true }
function Write-GmExperienceLessons {}
function Get-GmExperiencePromptDigest {''}
function Get-FirstMortalBootstrapPrompt {param($TurnRequest) ''}
function Get-CorrelatedTerminalSignal {param($TurnRequest,$CompletionPath,$ErrorPath) [pscustomobject]@{Kind='success';Path=$CompletionPath}}
function New-GmDispatchDiagnostics {param($Status) [pscustomobject]@{Status=$Status}}
function Wait-CorrelatedValidationRepairRequest {param($TurnRequest,$GraceMilliseconds,$Deferred) $script:visited.Add('repair-deferred'); $Deferred.Value=$true; return }
function Test-GmDaemonPath {
 param($Path)
 if($Path -like '*turn_request.json'){return $true}
 if($Path -ceq "$ControlDir/validation_auto_rollback_report.json"){
  $script:visited.Add('rollback-report-snapshot')
  if($script:scenario -cne 'no-loss-status-error'){
    $global:BoeMainOperationContext.lost=($script:scenario -ceq 'lost')
    throw $script:original
  }
 }
 return $false
}
function Get-GmTrajectoryWorkerEvents { param($SinceUtc) @() }
function Get-GmTrajectoryRealmResolution { param($RequestObject) @{realm='Chaos Sea'} }
function ConvertTo-GmTrajectoryActionSummary { param($RequestObject) 'wait' }
function Get-GmTrajectoryOutputFiles {param($TerminalSignal) @()}
function Ensure-GmCanonicalDirectory {param($SessionPath,$Path)}
function Write-GmCanonicalText {param($SessionPath,$Path,$Value,[switch]$Append);$script:visited.Add('trajectory-write')}
function Update-GmLiveTestNoteRecordLinks {param($RequestId,$RecordId)}
function Add-ObservedTerminalRequestKey {param($Key);$script:visited.Add('terminal-observed')}
function Write-DaemonStatus { param($Status,$Reason) $script:visited.Add('status-write'); throw 'status failure' }
$failure=$null
try { Process-TurnCore -RequestPath "$GameSessionPath/input/turn_request.json" }
catch { $failure=$_ }
if($script:IsProcessing -or $script:TurnCount -ne 1){throw 'Turn entry/exit failed'}
$observed=$script:visited -join ','
[Console]::WriteLine("mode=$Mode; reached=$observed; failure=$($failure.Exception.Message)")
switch ($script:scenario) {
    'lost' {
        if ($observed -cne 'repair-deferred,rollback-report-snapshot' -or
            ![object]::ReferenceEquals($failure.Exception,$script:original)) {
            throw 'A follow-up status write replaced the first snapshot error or reused the lost original operation.'
        }
    }
    'typed-refused-status-error' {
        if ($observed -cne 'repair-deferred,rollback-report-snapshot,status-write' -or
            ![object]::ReferenceEquals($failure.Exception,$script:original) -or
            $failure.Exception.Data['GmTurnStatusFinalizationFailure'].Message -cne 'status failure') {
            throw 'The status failure must be retained separately from the first, typed read refusal.'
        }
    }
    'no-loss-status-error' {
        if ($failure.Exception.Message -cne 'status failure' -or
            $observed -cne 'repair-deferred,rollback-report-snapshot,trajectory-write,terminal-observed,status-write') {
            throw 'A standalone status write failure must remain visible.'
        }
    }
}
