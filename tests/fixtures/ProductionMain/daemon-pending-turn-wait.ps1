param([string]$RepoRoot,[ValidateSet('selected','replacement','unkeyed','deferred','unknown','source-drift','source-absent')][string]$Scenario)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
$tokens=$null; $errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$tokens,[ref]$errors)
if($errors.Count){throw $errors[0]}
if($Scenario -cin @('source-drift','source-absent')){
    foreach($name in @('Process-TurnCore','Get-TurnRequestKey')){
        $fn=$ast.Find({param($x)$x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $name},$true)
        . ([scriptblock]::Create($fn.Extent.Text))
    }
    $script:IsProcessing=$false; $script:ErrorCount=0; $script:TurnCount=0
    $script:reads=0; $script:frozen=0
    $request='/owned/game/game_session/input/turn_request.json'
    $expected='aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa|bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb|42'
    function Test-GmDaemonPath {param($Path) return $Scenario -ceq 'source-drift'}
    function Read-GmPromptPending {
        param($Path,[switch]$AllowMissing)
        if (!$AllowMissing) { throw 'Pending absence must be sampled through the admitted read.' }
        $script:reads++
        if ($Scenario -ceq 'source-absent') { return $null }
        return [pscustomobject]@{Hash='unused';Request=[pscustomobject]@{sessionId='aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa';requestId='cccccccccccccccccccccccccccccccc';turnNumber=42}}
    }
    function New-GmPromptOperation {
        param($PendingPath,$ExpectedSourceHash,[switch]$LookupFrozen)
        $script:frozen++
        throw 'Changed pending identity entered frozen dispatch lookup.'
    }
    function Test-GmDaemonReadFailure {param($Failure) return $false}
    function Assert-GmNotDaemonReadFailure {param($Failure)}
    function Write-Log {param($Message,$Level,$Color)}
    Process-TurnCore -RequestPath $request -ExpectedIdleTurnKey $expected
    if($script:IsProcessing -or $script:ErrorCount -ne 0 -or $script:TurnCount -ne 0 -or $script:frozen -ne 0 -or
       $script:reads -ne 1){
        throw "Original pending identity/absence refusal failed: reads=$script:reads, frozen=$script:frozen, errors=$script:ErrorCount"
    }
    exit 0
}
$node=$ast.Find({param($x)$x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq 'Process-Turn'},$true)
. ([scriptblock]::Create($node.Extent.Text))
$GameSessionPath='/owned/game/game_session'
$request="$GameSessionPath/input/turn_request.json"
$script:LinuxDaemonGuard=[pscustomobject]@{}
$script:LinuxDaemonGuard | Add-Member -MemberType ScriptMethod -Name Validate -Value {}
$script:ObservedTerminalGeneration='11111111111111111111111111111111'
$script:ObservedTerminalRequestKeys=[Collections.Generic.HashSet[string]]::new()
$identity=[pscustomobject]@{rootKey='/owned/game';runId='22222222222222222222222222222222';generationId=$script:ObservedTerminalGeneration;epoch=1;hostInstanceId='33333333333333333333333333333333';backend=2;bootId='boot'}
$key='aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa|bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb|42'
$observation=[pscustomobject]@{deferred=$Scenario -ceq 'deferred';hasPending=$true;turnKey=$(if($Scenario -cne 'unkeyed'){$key}else{$null});generation=$identity.generationId;ownerIdentity=$identity}
$script:opens=0; $script:bodyRuns=0; $script:waitRoute=$false
function Invoke-GmParticipatingConsumer {
    param($SessionPath,[scriptblock]$Body,[switch]$IdleHeartbeat)
    if($SessionPath -cne $GameSessionPath){throw 'Wrong original session.'}
    $script:opens++
    $script:waitRoute=!$IdleHeartbeat.IsPresent
    if($Scenario -ceq 'unkeyed') {
        if(!$IdleHeartbeat){throw 'Unkeyed observation must not become a new wait route.'}
        $deferred=[IO.IOException]::new('Confirmed pre-body idle deferral')
        $deferred.Data['GmIdleHeartbeatDeferred']=$true
        throw $deferred
    }
    if($IdleHeartbeat){throw 'Selected exact pending turn still uses optional try-once bootstrap.'}
    if($Scenario -ceq 'unknown'){throw 'Original admission outcome unconfirmed.'}
    $observed=$identity | ConvertTo-Json -Depth 3 | ConvertFrom-Json
    if($Scenario -ceq 'replacement'){$observed.runId='44444444444444444444444444444444'}
    $global:BoeMainOperationContext=[pscustomobject]@{session=$SessionPath;originalClose=[pscustomobject]@{identity=$observed}}
    try { & $Body } finally {$global:BoeMainOperationContext=$null}
}
function Process-TurnCore {
    param([string]$RequestPath,[string]$ExpectedIdleTurnKey)
    $script:bodyRuns++
    if($RequestPath -cne $request -or $ExpectedIdleTurnKey -cne $key){throw 'Pending request identity was not carried into the body.'}
}
$failure=$null
try { Process-Turn -RequestPath $request -IdleObservation $observation } catch {$failure=$_.Exception.Message}
$expectedFailure=if($Scenario -ceq 'unknown'){'Original admission outcome unconfirmed.'}
$expectedOpens=if($Scenario -ceq 'deferred'){0}else{1}
$expectedBody=if($Scenario -ceq 'selected'){1}else{0}
if($failure -cne $expectedFailure -or $script:opens -ne $expectedOpens -or $script:bodyRuns -ne $expectedBody -or
    $script:waitRoute -ne ($Scenario -cin @('selected','replacement','unknown'))) {
    throw "Scenario ${Scenario}: failure='$failure', opens=$script:opens, bodies=$script:bodyRuns, wait=$script:waitRoute"
}
