param([string]$RepoRoot,[ValidateSet('matched','wrong-action','wrong-generation','changed-owner','unconfirmed','ready-matched','ready-wrong-action','cohort-matched','cohort-wrong-generation','cohort-before-dispatch','cohort-source','cohort-post-signal','cohort-ready-error','cohort-close-failed','selected-reentry')][string]$Scenario,[Management.Automation.Language.ScriptBlockAst]$DaemonAst)
$ErrorActionPreference = 'Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
$ast=$DaemonAst
if($null -eq $ast) {
    $tokens=$null; $errors=$null
    $ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$tokens,[ref]$errors)
    if($errors.Count){throw $errors[0]}
}
foreach($name in @('Test-GmTerminalProcessingHandoff','Process-Turn','Process-TurnCore')){
    $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name},$true)
    if($node){. ([scriptblock]::Create($node.Extent.Text))}
}
$GameSessionPath='/owned/game/game_session'
$ReadyDir="$GameSessionPath/ready"
$generation='51991a122662438794e0ece790a3faba'
$action='1bc935c29a674170a17ac395ebe74a2a'
$wrong='9884b9a1a95948c1ad050adaa82bdd729'
$script:TurnCount=0
$script:statusWrites=0
$script:attempts=0
$script:ObservedTerminalRequestKeys=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
$script:ObservedTerminalGeneration=$generation
$script:consumerCalls=0
$script:reentry=$false
$script:terminalPolls=0
$script:ReadyRace=$Scenario.StartsWith('ready-')
$script:CohortRace=$Scenario.StartsWith('cohort-')
$script:cohortObservations=0
$TurnTimeout=300
$script:Identity=[pscustomobject]@{
    rootKey='/owned/game';backend=2;epoch=1;generationId=$generation
    runId='c82cd273724746b0acf7bbfb7dd0f98a';hostInstanceId='084099cb37f04a499d1aa29dd2d02ded';bootId='test-boot'
}
$script:Projection=[pscustomobject]@{
    pinId='feda0f16b4ef4abda21a84d473a048c3';closeId='7ff5b8ce4f2446b09c2f05fb5c3a7f24';operationId='79f6d995c9584032ab5617f7fe055292';identity=$script:Identity
}
$script:LinuxDaemonGuard=[pscustomobject]@{}
$script:LinuxDaemonGuard | Add-Member -MemberType ScriptMethod Validate -Value {}
function Start-Sleep {}
function Write-Log {}
function Test-GmDaemonPath { return $true }
function Read-GmPromptPending {
    if($script:reentry){throw 'Already handed-off request was re-entered'}
    return [pscustomobject]@{
        Request=[pscustomobject]@{requestId=$action;sessionId='world';turnNumber=2;playerAction='test the handoff'}
        Observation=[pscustomobject]@{generation=$generation};Hash='current'
    }
}
function Get-TurnRequestKey { return 'world|action|2' }
function New-GmPromptOperation {
    param($PendingPath,$ExpectedSourceHash,[switch]$LookupFrozen)
    if(!$LookupFrozen -or !$PendingPath -or $ExpectedSourceHash -cne 'current'){throw 'Unexpected frozen operation lookup.'}
    return $null # This fixture starts with no retained operation; the exercised downstream guard is unchanged.
}
function Test-ObservedTerminalRequestKey { return $false }
function Test-TurnRequestHasPendingSnapshotContext {
    $script:cohortObservations++
    if($script:cohortObservations -eq 1 -and $Scenario -ceq 'cohort-before-dispatch'){
        if ($gmTerminalWaitIdentity) {throw 'Scope opened before dispatch.'}
        Throw-EligibleHandoff 'pending-context-cohort'
    }
    if($script:cohortObservations -eq 2 -and $Scenario -in @('cohort-matched','cohort-wrong-generation','cohort-close-failed')){
        if (!$gmTerminalWaitIdentity) {throw 'Missing dispatch-bound scope.'}
        Throw-EligibleHandoff 'pending-context-cohort'
    }
    return $true
}
function Write-GmExperienceLessons {}
function Get-GmExperiencePromptDigest {}
function Get-FirstMortalBootstrapPrompt {}
function New-GmDispatchDiagnostics { param($Status) return [pscustomobject]@{Status=$Status} }
function Dispatch-WithRetry { return [pscustomobject]@{Status='sent'} }
function Test-GmPromptDispatchPaused { return $false }
function New-GmOutputWithoutTerminalWatchState { return @{} }
function Throw-EligibleHandoff([string]$MemberPath) {
    $script:attempts++
    $failure=New-GmDaemonReadFailure 'Original admitted daemon read refused.' $null
    $failure.Data['GmTerminalProcessingHandoff']=[pscustomobject]@{
        actionId=$(if($Scenario -in @('wrong-action','ready-wrong-action')){$wrong}else{$action})
        generation=$(if($Scenario -cin @('wrong-generation','cohort-wrong-generation')){$wrong}else{$generation})
        memberPath=$MemberPath
    }
    if($script:CohortRace){
        $failure.Data['GmTerminalProcessingHandoff'].PSObject.Properties.Remove('memberPath')
        $failure.Data['GmTerminalProcessingHandoff'] | Add-Member -NotePropertyName scope -NotePropertyValue 'post-dispatch-snapshot'
    }
    throw $failure
}
function Get-CorrelatedTerminalSignal {
    if($script:ReadyRace -or $script:CohortRace){
        $script:terminalPolls++
        if($script:terminalPolls -eq 1){return $null}
        if ($Scenario -ceq 'cohort-post-signal') {
            return [pscustomobject]@{Kind='success';Signal=[pscustomobject]@{status='success';requestId=$action;sessionId='world';turnNumber=2}}
        }
        if ($Scenario -ceq 'cohort-ready-error') {
            if (!$gmTerminalWaitIdentity) {throw 'Missing dispatch-bound scope.'}
            Throw-EligibleHandoff 'ready/turn_error.json'
        }
        Throw-EligibleHandoff 'ready/turn_complete.json'
    }
    return [pscustomobject]@{Kind='success';Signal=[pscustomobject]@{status='success';requestId=$action;sessionId='world';turnNumber=2}}
}
function Test-GmPromptSourceCurrent {
    if ($Scenario -ceq 'cohort-source' -or ($Scenario -ceq 'cohort-post-signal' -and $script:terminalPolls -eq 2)) {
        if (!$gmTerminalWaitIdentity) {throw 'Missing dispatch-bound scope.'}
        Throw-EligibleHandoff 'input/turn_request.json'
    }
    if($script:ReadyRace -or $script:CohortRace){return $true}
    Throw-EligibleHandoff 'input/turn_request.json'
}
function Write-DaemonStatus { $script:statusWrites++ }
function Write-GmTrajectoryRecord { throw 'No accepted trajectory may be manufactured.' }
function Add-ObservedTerminalRequestKey { throw 'No request may be marked accepted or replayed.' }
function Invoke-GmParticipatingConsumer {
    param($SessionPath,$Body,[switch]$IdleHeartbeat)
    $script:consumerCalls++
    if($script:reentry){throw 'Already handed-off request opened another participant'}
    if(!$IdleHeartbeat){throw 'The original operation was not used.'}
    $global:BoeMainOperationContext=[pscustomobject]@{lost=$false;publicationUncertain=$false;originalClose=$script:Projection}
    try { & $Body }
    catch {
        $close=$script:Projection.PSObject.Copy()
        if($Scenario -ceq 'changed-owner'){
            $close.identity=$script:Identity.PSObject.Copy()
            $close.identity.runId=$wrong
        }
        $close | Add-Member -NotePropertyName outcome -NotePropertyValue 1
        $close | Add-Member -NotePropertyName closingFailed -NotePropertyValue $false
        $_.Exception.Data['OriginalOperationClose']=$close
        $_.Exception.Data['OriginalOperationCloseObserved']=($Scenario -cne 'unconfirmed')
        $_.Exception.Data['OriginalOperationTransportLost']=$false
        $_.Exception.Data['EstablishedOperationOutcome']=1
        if($Scenario -ceq 'cohort-close-failed'){$_.Exception.Data['MainOperationCloseFailure']=[IO.IOException]::new('Original continuation refused.')}
        throw
    } finally { $global:BoeMainOperationContext=$null }
}
$failure=$null
try { Process-Turn -RequestPath "$GameSessionPath/input/turn_request.json" }
catch { $failure=$_ }
if($script:attempts -ne 1 -or $script:IsProcessing){throw "Controlled handoff was not reached exactly once: $failure"}
if($Scenario -in @('matched','ready-matched','cohort-matched','cohort-source','cohort-post-signal','cohort-ready-error','selected-reentry')) {
    if($failure -or $script:statusWrites -ne 0){throw "Same-action positively closed handoff did not yield: $failure; status writes $script:statusWrites"}
} elseif(!$failure -or !(Test-GmDaemonReadFailure $failure)) {
    throw "Wrong or unconfirmed ownership was consumed as a known handoff: $Scenario"
}

if($Scenario -ceq 'selected-reentry'){
    # A later idle poll can still see the same request, while the client
    # has terminalProcessing custody. It must not retry the already sent
    # GM operation or acquire another competing read.
    $script:reentry=$true
    $idle=[pscustomobject]@{deferred=$false;hasPending=$true;turnKey='world|action|2';generation=$generation;ownerIdentity=$script:Identity}
    Process-Turn -RequestPath "$GameSessionPath/input/turn_request.json" -IdleObservation $idle
    if($script:consumerCalls -ne 1 -or $script:attempts -ne 1){throw 'Same original was processed twice.'}
    $newIdentity=$script:Identity.PSObject.Copy();$newIdentity.generationId=$wrong
    $idle.generation=$wrong;$idle.ownerIdentity=$newIdentity
    $notSuppressed=$false
    try {Process-Turn -RequestPath "$GameSessionPath/input/turn_request.json" -IdleObservation $idle}
    catch { $notSuppressed=$_.Exception.Message -ceq 'Already handed-off request opened another participant' }
    if(!$notSuppressed -or $script:consumerCalls -ne 2){throw 'Replacement generation inherited an old handoff key.'}
}
if($Scenario -in @('wrong-action','wrong-generation','changed-owner','unconfirmed','ready-wrong-action','cohort-wrong-generation','cohort-before-dispatch','cohort-close-failed') -and $script:ObservedTerminalRequestKeys.Count -ne 0){throw 'Unconfirmed handoff registered a volatile observed key.'}
