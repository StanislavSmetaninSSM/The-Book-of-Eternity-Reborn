param([string]$RepoRoot,[ValidateSet('preparing','terminalProcessing','wrong-action','wrong-generation','wrong-phase','unconfirmed','changed-owner','after-read')][string]$Scenario)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
$t=$null;$e=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$t,[ref]$e)
if($e.Count){throw $e[0]}
foreach($name in @('Process-Turn','Process-TurnCore','Test-GmTerminalProcessingHandoff')){
    $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name},$true)
    . ([scriptblock]::Create($node.Extent.Text))
}
$GameSessionPath='/owned/game/game_session'
$action='1bc935c29a674170a17ac395ebe74a2a'
$generation='51991a122662438794e0ece790a3faba'
$wrong='9884b9a1a95948c1ad050adaa82bdd729'
$script:Identity=[pscustomobject]@{rootKey='/owned/game';backend=2;epoch=1;generationId=$generation;runId='c82cd273724746b0acf7bbfb7dd0f98a';hostInstanceId='084099cb37f04a499d1aa29dd2d02ded';bootId='test-boot'}
$script:Projection=[pscustomobject]@{pinId='feda0f16b4ef4abda21a84d473a048c3';closeId='7ff5b8ce4f2446b09c2f05fb5c3a7f24';operationId='79f6d995c9584032ab5617f7fe055292';identity=$script:Identity}
$script:LinuxDaemonGuard=[pscustomobject]@{}
$script:LinuxDaemonGuard | Add-Member -MemberType ScriptMethod Validate -Value {}
$script:ObservedTerminalRequestKeys=[Collections.Generic.HashSet[string]]::new()
$script:ObservedTerminalGeneration=$generation
$script:attempts=0
$script:opens=0
$script:closes=0
$script:clock=100000
$script:released=$false
$script:IsProcessing=$false
$script:TurnCount=0
function Get-GmContentionClockMilliseconds {return $script:clock}
function Start-Sleep {}
function Test-GmDaemonPath {return $true}
function Read-GmPromptPending {
    $script:attempts++
    if($Scenario -ceq 'after-read'){return [pscustomobject]@{Request=[pscustomobject]@{sessionId=$wrong;requestId=$action;turnNumber=2};Hash='exact'}}
    if($script:released){return [pscustomobject]@{Request=[pscustomobject]@{sessionId=$wrong;requestId=$action;turnNumber=3}}}
    Throw-InitialOwnerContention
}
function Throw-InitialOwnerContention {
    $failure=New-GmDaemonReadFailure 'Original admitted daemon read refused.' $null
    $failure.Data['GmInitialOwnerContention']=[pscustomobject]@{
        actionId=$(if($Scenario -ceq 'wrong-action'){$wrong}else{$action})
        generation=$(if($Scenario -ceq 'wrong-generation'){$wrong}else{$generation})
        phase=$(if($Scenario -ceq 'wrong-phase'){'staged'}elseif($Scenario -ceq 'terminalProcessing'){'terminalProcessing'}else{'preparing'})
        memberPath='input/turn_request.json'
    }
    throw $failure
}
function Get-TurnRequestKey {param($TurnRequest) return "$($TurnRequest.sessionId)|$($TurnRequest.requestId)|$($TurnRequest.turnNumber)"}
function New-GmPromptOperation {
    if($Scenario -ceq 'after-read'){Throw-InitialOwnerContention}
    throw 'An unconfirmed original may not enter dispatch.'
}
function Write-DaemonStatus {throw 'Contention must not publish status.'}
function Write-GmTrajectoryRecord {throw 'Contention must not publish a trajectory.'}
function Invoke-GmParticipatingConsumer {
    param($SessionPath,$Body,[switch]$IdleHeartbeat)
    if($IdleHeartbeat){throw 'Selected original must keep its ordinary admission.'}
    $script:opens++
    $global:BoeMainOperationContext=[pscustomobject]@{lost=$false;publicationUncertain=$false;originalClose=$script:Projection}
    try{ & $Body }
    catch{
        $close=$script:Projection.PSObject.Copy()
        if($Scenario -ceq 'changed-owner'){$close.identity=$script:Identity.PSObject.Copy();$close.identity.runId=$wrong}
        $close | Add-Member -NotePropertyName outcome -NotePropertyValue 1
        $close | Add-Member -NotePropertyName closingFailed -NotePropertyValue $false
        $_.Exception.Data['OriginalOperationClose']=$close
        $_.Exception.Data['OriginalOperationCloseObserved']=($Scenario -cne 'unconfirmed')
        $_.Exception.Data['OriginalOperationTransportLost']=$false
        $_.Exception.Data['EstablishedOperationOutcome']=1
        throw
    }finally{
        $script:closes++
        $global:BoeMainOperationContext=$null
    }
}
$idle=[pscustomobject]@{deferred=$false;hasPending=$true;turnKey="$wrong|$action|2";generation=$generation;ownerIdentity=$script:Identity}
$path="$GameSessionPath/input/turn_request.json"
$failure=$null
try{Process-Turn -RequestPath $path -IdleObservation $idle}catch{$failure=$_}
if($script:attempts -ne 1 -or $script:closes -ne 1 -or $script:IsProcessing){throw 'Original body did not close once.'}
if($Scenario -notin @('preparing','terminalProcessing')){
    if(!$failure -or !(Test-GmDaemonReadFailure $failure)){throw 'Unverified refusal was hidden.'}
    return
}
if($failure){throw "Exact pre-effect owner wait was not deferred: $failure"}
foreach($delay in @(1000,2000,4000,8000,16000,32000,60000,60000)){
    $before=$script:opens
    $script:clock+=$delay-1
    Process-Turn -RequestPath $path -IdleObservation $idle
    if($script:opens -ne $before){throw "Retried before releasing the original wait: $delay"}
    $script:clock++
    Process-Turn -RequestPath $path -IdleObservation $idle
    if($script:opens -ne ($before+1) -or $script:closes -ne $script:opens){throw "Did not yield and re-admit the same original: $delay"}
}
$script:released=$true
$script:clock+=60000
Process-Turn -RequestPath $path -IdleObservation $idle
if($script:opens -ne 10 -or $script:closes -ne 10 -or $script:ObservedTerminalRequestKeys.Count -ne 0 -or $script:TurnCount -ne 0){throw 'Deferral became a processed or observed turn.'}
