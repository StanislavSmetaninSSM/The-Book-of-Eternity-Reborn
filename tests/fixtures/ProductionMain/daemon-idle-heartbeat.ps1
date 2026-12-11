param([string]$RepoRoot,[string]$Scenario)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
$t=$null;$e=$null
$ast=[Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$t,[ref]$e)
if($e.Count){throw $e[0]}
# Share the actual source AST across receipt and turn-poll contracts.
$turnHintScenario = @{
    busy='busy'; lost='lost'; missing='body-failure'
    recent='normal'; due='unguarded'; receipt='guard-refused'
}[$Scenario]
if ($turnHintScenario) {
    & (Join-Path $PSScriptRoot 'daemon-turn-hint-admission.ps1') -RepoRoot $RepoRoot -Scenario $turnHintScenario -DaemonAst $ast
}
$node=$ast.Find({param($x) $x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq 'Update-DaemonHeartbeat'},$true)
. ([scriptblock]::Create($node.Extent.Text))

if($Scenario -ceq 'receipt') {
    $root='/owned/game'
    $id='51991a122662438794e0ece790a3faba'
    $frame=[pscustomobject]@{ok=$false;state='idle-deferred';sequence=0L;closeObserved=$true;terminalClose=[pscustomobject]@{
        pinId=$id;closeId=$id;operationId=$id;outcome=2;closingFailed=$false;identity=[pscustomobject]@{
            rootKey=$root;runId=$id;generationId=$id;hostInstanceId=$id;bootId=$id;backend=2;epoch=1
        }
    }}
    if(-not (Test-GmIdleHeartbeatDeferredReceipt $frame $root)){throw 'Exact original cancellation refused.'}
    foreach($edit in @(
        {param($r)$r.closeObserved=$false},
        {param($r)$r.sequence='0'},
        {param($r)$r.terminalClose.outcome=0},
        {param($r)$r.terminalClose.closingFailed=$true},
        {param($r)$r.terminalClose.identity.rootKey='/wrong/game'},
        {param($r)$r.terminalClose.identity.generationId=''},
        {param($r)$r.terminalClose=$null}
    )){
        $copy=$frame | ConvertTo-Json -Depth 5 | ConvertFrom-Json
        & $edit $copy
        if(Test-GmIdleHeartbeatDeferredReceipt $copy $root){throw 'Unconfirmed idle deferral was accepted.'}
    }
    exit 0
}

$script:LinuxDaemonGuard=$true
$script:DaemonLastHeartbeatUtc=[DateTime]::UtcNow
if($Scenario -ceq 'due'){$script:DaemonLastHeartbeatUtc=$script:DaemonLastHeartbeatUtc.AddSeconds(-6)}
$before=$script:DaemonLastHeartbeatUtc
$GameSessionPath='/owned/game/game_session';$DaemonStatusFile="$GameSessionPath/game_state/control/gm_daemon_status.json"
$script:opens=0;$script:reads=0;$script:writes=@()
function Invoke-GmParticipatingConsumer {
    param($SessionPath,$Body,[switch]$IdleHeartbeat)
    if(-not $IdleHeartbeat -or $SessionPath -cne $GameSessionPath){throw 'Wrong original idle admission.'}
    $script:opens++
    if($Scenario -ceq 'busy'){
        $deferred=[IO.IOException]::new('Observed pre-body cancellation.')
        $deferred.Data['GmIdleHeartbeatDeferred']=$true
        throw $deferred
    }
    if($Scenario -ceq 'lost'){throw 'Unconfirmed original reply.'}
    & $Body
}
function Test-GmDaemonPath {
    param($Path)
    if($Path -cne $DaemonStatusFile){throw 'Wrong status file.'}
    if($script:opens -ne 1){throw 'No bounded idle admission.'}
    $script:reads++
    return $Scenario -cne 'missing'
}
function Write-DaemonStatus {
    param($Status,$Reason)
    if($Status -cne 'running'){throw 'Wrong status.'}
    $script:writes+=@([string]$Reason)
}

$failure=$null
try{Update-DaemonHeartbeat}catch{$failure=$_.Exception.Message}
if($script:opens -ne 1){throw "Expected one original idle admission; got $script:opens. Failure: $failure"}
if($Scenario -ceq 'lost'){
    if($failure -cne 'Unconfirmed original reply.' -or $script:writes.Count -ne 0){throw 'Unknown reply was suppressed.'}
    exit 0
}
if($failure){throw $failure}
if($Scenario -ceq 'missing' -or $Scenario -ceq 'due'){
    $reason=if($Scenario -ceq 'missing'){'status_file_missing'}else{''}
    if($script:reads -ne 1 -or $script:writes.Count -ne 1 -or $script:writes[0] -cne $reason -or
        $script:DaemonLastHeartbeatUtc -le $before){throw 'Existing status refresh decision changed.'}
}else{
    $reads=if($Scenario -ceq 'busy'){0}else{1}
    if($script:reads -ne $reads -or $script:writes.Count -ne 0 -or
        $script:DaemonLastHeartbeatUtc -ne $before){throw 'Skipped observation advanced status.'}
}
