param([string]$SessionPath,[string]$EvidencePath)
$ErrorActionPreference='Stop'
$GameSessionPath=$SessionPath
. (Join-Path $PSScriptRoot 'Launcher/gm_main_operation.ps1')
# Only function definitions from the actual shipped daemon; no top-level daemon,
# watcher, provider or game turn startup. Missing requests execute real early-return
# cores under the real original participating connection, not a fake mutation API.
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'game_master_daemon.ps1'),[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Shipped daemon parse failed.'}
$names=@('Quote-PowerShellSingleQuotedString','Write-GmTurnHelperBootstrap','Write-DaemonJsonFileBestEffort','Write-DaemonStatus','Process-Turn','Process-TurnCore','Process-QteEffectResolutionRequest','Process-QteEffectResolutionRequestCore','Read-QteDaemonEligibility','Test-QteEffectResolutionReadyMatchesRequest','Process-RepairRequest','Process-RepairRequestCore','Get-GameConfig','Convert-RetiredCodexLaunchDefaults','New-DefaultGmWorkerBridgeProfiles','Get-GmBridgeStatus','Ensure-GmBridgeStarted','Send-ToCliWindow','Send-ToGmBridge','Dispatch-WithRetry','New-GmDispatchDiagnostics','Read-GmPromptPending','Test-GmPromptSourceCurrent','Get-GmPromptContentHash','New-GmPromptOperation','New-GmPromptDelivery','Test-GmPromptDeliveryIdentity','Invoke-GmPromptControl','Complete-GmPromptDispatch','Test-GmPromptDispatchPaused')
$definitions=@($ast.FindAll({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst]},$true) | Where-Object Name -in $names | ForEach-Object {$_.Extent.Text})
$definitionPath=Join-Path $PSScriptRoot 'm1-real-function-definitions.ps1'
[IO.File]::WriteAllText($definitionPath,($definitions -join [Environment]::NewLine))
# Dot-source exact definitions in the same installed directory so PSScriptRoot
# has the same value as the original daemon, without executing its top level.
. $definitionPath
$script:FixtureErrors=[Collections.Generic.List[string]]::new()
function Write-Log {
 param($Message,$Level,$Color)
 if($Level -eq 'ERROR'){
  $script:FixtureErrors.Add([string]$Message)
  [Console]::Error.WriteLine([string]$Message)
 }
}
$script:ObservedConnections=[Collections.Generic.List[object]]::new()
Set-Item Function:Open-OriginalFixtureOperation (Get-Command Open-GmParticipatingOperation).ScriptBlock
function Open-GmParticipatingOperation {
 param([string]$SessionPath)
 $context=Open-OriginalFixtureOperation $SessionPath
 $script:ObservedConnections.Add($context)
 return $context
}
$ControlDir=Join-Path $SessionPath 'game_state/control'
$BridgeStatusFile=Join-Path $ControlDir 'gm_bridge_status.json'
$BridgeControlScript=Join-Path $PSScriptRoot 'Launcher/bookofeternity.ps1'
$script:GmTurnHelperBootstrapPath=Join-Path $ControlDir 'm1_gm_turn_helper_bootstrap.ps1'
$DaemonStatusFile=Join-Path $ControlDir 'm1_daemon_status.json'
$QteEffectResolutionReadyFile=Join-Path $SessionPath 'ready/qte_effect_resolution_complete.json'
$script:StartTime=Get-Date;$script:DaemonCommandLine='inert M1 actual functions';$TurnTimeout=20
$script:TurnCount=0;$script:ErrorCount=0;$script:IsProcessing=$false
Write-GmTurnHelperBootstrap
Write-DaemonStatus -Status 'running' -Reason 'isolated M1 consumer qualification'
if(!(Test-Path $script:GmTurnHelperBootstrapPath) -or !(Test-Path $DaemonStatusFile)){throw 'Actual participating publication missing.'}
# Exact real absent request names; no artificial request or false eligibility.
$turn=Join-Path $SessionPath 'input/turn_request.json'
$qte=Join-Path $SessionPath 'input/qte_effect_resolution_request.json'
$repair=Join-Path $ControlDir 'validation_repair_request.json'
foreach($path in @($turn,$qte,$repair,$QteEffectResolutionReadyFile)){
 if(Test-Path -LiteralPath $path){throw 'Expected real request/ready member to be absent.'}
}
Process-Turn -RequestPath $turn
Process-QteEffectResolutionRequest -RequestPath $qte
Process-RepairRequest -RepairPath $repair
if($script:ObservedConnections.Count -ne 5){throw 'Actual consumer boundaries failed to acquire five distinct original connections.'}
if($script:ErrorCount -ne 0 -or $script:TurnCount -ne 0 -or $script:IsProcessing -or $script:FixtureErrors.Count -ne 0 -or $null -ne $script:LastUnpublishedDaemonDiagnostic){
 throw 'Absent real consumer path did not settle without error or diagnostic debt.'
}
$status=[IO.File]::ReadAllText($DaemonStatusFile)|ConvertFrom-Json
if($status.status -cne 'running' -or $status.reason -cne 'qte_effect_resolution_processing_finished' -or $status.errorCount -ne 0 -or $status.turnCount -ne 0){
 throw 'Actual QTE absent request did not settle its own status.'
}
function Get-FixtureClose($items) {
 foreach($context in $items){
  $close=$context.terminalClose
  if(-not $context.closed -or -not $context.closeObserved -or -not $context.disposed -or $context.lost -or $context.exitCode -ne 0 -or
      $null -eq $close -or $close.outcome -ne 0 -or $close.closingFailed -ne $false -or
      !$close.pinId -or !$close.closeId -or !$close.operationId){throw 'Actual original consumer close/disposal not confirmed.'}
  [ordered]@{close=$close;closeObserved=$context.closeObserved;disposed=$context.disposed;exitCode=$context.exitCode;sequence=$context.sequence}
 }
}
$connections=@(Get-FixtureClose $script:ObservedConnections)
# Actual OwnedTerminal transport -> actual shipped launcher -> actual pipe/T042;
# the configured CLI treats these as inert text. Retained duplicate is not replay.
$dispatch=Invoke-GmParticipatingConsumer $GameSessionPath { Dispatch-WithRetry -Message 'consumer Ж😀' -OperationKind 'turn' -OperationRevision 'M1' -ReturnDetails }
if($dispatch.Status -ne 'sent' -or $dispatch.PromptDelivery.disposition -ne 'submission-observed'){throw ('Actual dispatch unconfirmed: '+($dispatch|ConvertTo-Json -Depth 10 -Compress))}
$again=Invoke-GmParticipatingConsumer $GameSessionPath { Dispatch-WithRetry -Message 'consumer Ж😀' -OperationKind 'turn' -OperationRevision 'M1' -ReturnDetails }
if($again.PromptDelivery.operationId -cne $dispatch.PromptDelivery.operationId -or $again.PromptDelivery.disposition -ne 'submission-observed'){throw 'Original delivery identity changed on retained observation.'}
# Inert ambiguous lower launcher response: real dispatcher must absorb it once,
# pause and never reach clipboard/window fallback or replay. No model/input sent.
$counter=Join-Path (Split-Path $EvidencePath -Parent) 'ambiguous-launcher-calls.txt'
$ambiguous=Join-Path (Split-Path $EvidencePath -Parent) 'ambiguous-launcher.ps1'
$env:BOE_M1_AMBIGUOUS_CALLS=$counter
[IO.File]::WriteAllText($ambiguous,@'
param([string]$Action,[Parameter(ValueFromRemainingArguments=$true)]$Arguments,[string]$SessionPath)
[IO.File]::AppendAllText($env:BOE_M1_AMBIGUOUS_CALLS,$Action+"`n")
throw 'Controlled original response unavailable.'
'@)
$BridgeControlScript=$ambiguous
function Set-Clipboard {param($Value) throw 'OwnedTerminal fell through to clipboard.'}
$unknown=Invoke-GmParticipatingConsumer $GameSessionPath { Dispatch-WithRetry -Message 'inert ambiguous' -OperationKind 'repair' -OperationRevision 'M1-unknown' -ReturnDetails }
$paused=Invoke-GmParticipatingConsumer $GameSessionPath { Dispatch-WithRetry -Message 'inert ambiguous' -OperationKind 'repair' -OperationRevision 'M1-unknown' -ReturnDetails }
if($unknown.Status -ne 'bridge-unknown-outcome' -or $unknown.PromptDelivery.disposition -ne 'unknown-outcome' -or
 $unknown.Attempts -ne 1 -or $paused.Status -ne 'bridge-unknown-outcome' -or $paused.PromptDelivery.operationId -cne $unknown.PromptDelivery.operationId -or $paused.PromptDelivery.inputBindingId -cne $unknown.PromptDelivery.inputBindingId -or -not $script:GmPromptInputPaused -or
 [IO.File]::ReadAllLines($counter).Count -ne 1){throw 'OwnedTerminal ambiguity replayed or failed to pause.'}
if($script:ObservedConnections.Count -ne 9){throw 'Dispatch observations did not use four distinct original participating connections.'}
$dispatchConnections=@(Get-FixtureClose @($script:ObservedConnections | Select-Object -Skip 5))
$allConnections=@($connections)+@($dispatchConnections)
foreach($field in @('pinId','closeId','operationId')){
 if(@($allConnections | ForEach-Object {$_.close.$field} | Sort-Object -Unique).Count -ne 9){throw 'Consumer original close identities were reused.'}
}
if($script:FixtureErrors.Count -ne 0 -or $script:ErrorCount -ne 0 -or $script:IsProcessing){throw 'Unexpected daemon consumer error.'}
[IO.File]::WriteAllText($EvidencePath,([ordered]@{connections=$connections;dispatchConnections=$dispatchConnections;absentStatus=$status;dispatch=$dispatch;retained=$again;unknown=$unknown;paused=$paused;ambiguousLauncherCalls=1;realFunctions=$names;gameRequests=0;modelRequests=0}|ConvertTo-Json -Depth 20))
