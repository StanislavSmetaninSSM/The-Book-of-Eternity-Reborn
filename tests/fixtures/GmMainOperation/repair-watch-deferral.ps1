param([Parameter(Mandatory)][string]$RepoRoot)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
function Require($Condition,[string]$Message){if(-not $Condition){throw $Message}}
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$tokens,[ref]$errors)
Require (!$errors.Count) 'Daemon parse failure.'
foreach($name in @('Read-GmPromptPending','New-GmValidationRepairArtifactWatchState','ConvertTo-GmValidationRepairSnapshotSignature','Get-GmValidationRepairWatchCorrelation','Test-GmValidationRepairWatchStillCurrent','Test-GmValidationRepairArtifactWritingStall','Set-GmRepairWatchHandoffProof','Test-GmRepairWatchClosedHandoff','Set-GmRepairWatchPacedDeferral','Watch-ActiveValidationRepairProgress','Watch-ActiveValidationRepairProgressCore','Process-RepairRequest','Process-QteEffectResolutionRequest','Process-TerminalProtocolFailureRequest')){
    $fn=@($ast.FindAll({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name},$true))
    Require ($fn.Count -eq 1) "Missing exact daemon function: $name"
    . ([scriptblock]::Create($fn[0].Extent.Text))
}
# Controlled source-only wire leaves: the production consumer lifecycle and
# typed close matcher remain real; no native owner/actual-read claim here.
$root=[IO.Path]::GetFullPath((Join-Path $RepoRoot 'source-only-repair-watch'))
$GameSessionPath=Join-Path $root 'game_session'
$ControlDir=Join-Path $GameSessionPath 'game_state/control'
$RepairRequestFile=Join-Path $ControlDir 'validation_repair_request.json'
$gen='2'*32;$action='7'*32
$repair=[pscustomobject]@{sessionId='test_mortal';requestId=$action;turnNumber=45;revalidationAttempt=1}
$identity=[pscustomobject]@{rootKey=$root;runId='1'*32;generationId=$gen;epoch=4;backend=2;hostInstanceId='3'*32;bootId='current-test-boot'}
$projection=[pscustomobject]@{pinId='4'*32;closeId='5'*32;operationId='6'*32;identity=$identity;outcome=0;closingFailed=$false}
$script:LinuxDaemonGuard=[pscustomobject]@{OwnerId='8'*32}
$script:GmRepairDispatchDeferredWait=$null;$script:GmQteDispatchDeferredWait=$null;$script:GmTerminalDispatchDeferredWait=$null
$script:clock=0L;$script:opens=0;$script:closes=0;$script:reads=0;$script:effects=0
$script:ValidationRepairArtifactStallMinimumSeconds=30
$script:ValidationRepairArtifactStallNoProgressSeconds=20
function Get-GmContentionClockMilliseconds {return $script:clock}
function Write-GmOperationDiagnostic {param($Stage,$ErrorRecord=$null,$Context=$null)}
function Write-Log {param($Message,$Level,$Color)}
function Open-GmParticipatingOperation {
    param($Session,[switch]$IdleHeartbeat,[switch]$LegacyReadiness,[switch]$RepairWait)
    if($script:expectOrdinaryDispatch){Require (!$RepairWait) 'Nonrepair dispatch acquired repair role.'}
    else{Require $RepairWait 'Watcher lost the repair participation role.'}
    $script:opens++
    if($script:mode -ceq 'hard-open'){throw 'Controlled permanent admission failure.'}
    if($script:mode -ceq 'before-body'){
        $failure=[IO.IOException]::new('Controlled browser phase deferred before any participating command.')
        $failure.Data['GmBrowserPhaseDeferredBeforeCommand']=$true
        throw $failure
    }
    return [pscustomobject]@{session=$GameSessionPath;closed=$false;lost=$false;disposed=$false;closeObserved=$false;publicationUncertain=($script:mode -ceq 'uncertain');uncertainCommandReply=$null;localScopeCompleted=$false;closeOutcome=0;originalClose=$projection;terminalClose=$null;exitCode=$null;replyReadJoined=$false;stderrReadJoined=$false}
}
function Close-GmParticipatingOperation {
    param($Context,$Outcome)
    $script:closes++
    if($script:mode -ceq 'close-failure'){throw 'Controlled close loss.'}
    $Context.closed=$true;$Context.closeObserved=$true;$Context.closeOutcome=$Outcome
    $Context.terminalClose=$Context.originalClose.PSObject.Copy();$Context.terminalClose.outcome=$Outcome
    if($script:mode -ceq 'wrong-close'){$Context.terminalClose.pinId='9'*32}
}
function Dispose-GmOperationTransport {
    param($Context)
    $Context.disposed=$true;$Context.exitCode=0;$Context.replyReadJoined=$true;$Context.stderrReadJoined=$true
}
function Get-GmDaemonSnapshot {
    param([string[]]$Paths=@(),[string[]]$Trees=@(),$Expected=$null,[string]$Generation=$null,[string[]]$DigestPaths=@())
    $script:reads++
    # An existing admitted marker is read at the first cut. At the next
    # read client terminalProcessing wins. Annotate only when the caller
    # actually supplied the exact sent identity, as the C# wire does.
    if(($script:mode -cin @('exact','wrong-action','wrong-gen','close-failure','wrong-close','uncertain','generic') -and $script:reads -gt 1) -or
        ($script:mode -ceq 'late-target' -and $script:reads -gt 2)){
        $failure=New-GmDaemonReadFailure 'Controlled original admitted daemon read refused.' $null
        if($gmTerminalWaitIdentity -and $gmTerminalWaitIdentity.actionId -ceq $action -and $gmTerminalWaitIdentity.generation -ceq $gen -and $script:mode -cne 'generic'){
            $failure.Data['GmTerminalProcessingHandoff']=[pscustomobject]@{scope='post-dispatch-snapshot';actionId=$(if($script:mode -ceq 'wrong-action'){'9'*32}else{$action});generation=$(if($script:mode -ceq 'wrong-gen'){'9'*32}else{$gen})}
        }
        throw $failure
    }
    $files=@(foreach($path in $Paths){
        if($path -ceq 'game_state/control/validation_repair_request.json' -and $script:mode -cne 'gone'){
            $text=$repair | ConvertTo-Json -Compress
            $bytes=[Text.Encoding]::UTF8.GetBytes($text)
            [pscustomobject]@{path=$path;kind='File';bytes=[Convert]::ToBase64String($bytes);hash=(Get-GmDaemonBytesHash $bytes);lastWriteTimeUtc=[datetime]::UtcNow}
        } elseif($path -ceq 'game_state/control/validation_repair_ready.json' -and $script:mode -ceq 'ready'){
            [pscustomobject]@{path=$path;kind='File';bytes='e30=';hash=('A'*64);lastWriteTimeUtc=[datetime]::UtcNow}
        } else {[pscustomobject]@{path=$path;kind='Missing';bytes=$null;hash=$null;lastWriteTimeUtc=$null}}
    })
    return [pscustomobject]@{matches=$true;generation=$(if($script:mode -ceq 'new-generation'){'A'*32}else{$gen});files=$files;trees=@()}
}
function Get-GmValidationRepairTargetFiles {param($RepairRequest);return @('output/narrative_response.json')}
function Get-GmValidationRepairTargetSnapshot {
    param($TargetFiles)
    if($script:mode -ceq 'initial-baseline'){throw 'No admitted target read may occur while creating an identified sent watch.'}
    if($script:mode -ceq 'late-target'){[void](Get-GmDaemonSnapshot -Paths $TargetFiles);throw 'Expected typed target refusal.'}
    return @{'output/narrative_response.json'='unchanged'}
}
function Get-GmBridgeDiagnosticsSnapshot {return [pscustomobject]@{diagnostics=[pscustomobject]@{outputVersion=0}}}
function Write-DaemonJsonFileBestEffort {param($Path,$Payload,$Depth);$script:effects++;throw 'Unexpected stall publication.'}
function Stop-GmBridgeAfterTurnTimeout {param($TurnRequest,$ElapsedSeconds,$Reason);$script:effects++;throw 'Unexpected bridge stop.'}
function Reset-Watch {
    param([string]$Mode)
    $script:mode=$Mode;$script:clock=0L;$script:opens=0;$script:closes=0;$script:reads=0;$script:effects=0
    $now=[datetime]::UtcNow
    $script:ActiveValidationRepairWatch=@{request=$repair;dispatchStatus='sent';startedAtUtc=$now;lastProgressUtc=$now;targetFiles=@('output/narrative_response.json');lastSnapshotSignature='unchanged';lastBridgeOutputVersion=0;terminalWaitIdentity=@{actionId=$action;generation=$gen}}
}
Reset-Watch 'initial-baseline'
$created=New-GmValidationRepairArtifactWatchState -RepairRequest $repair -DispatchStatus 'sent' -TerminalWaitIdentity @{actionId=$action;generation=$gen}
Require ($created.terminalWaitIdentity.generation -ceq $gen -and $null -eq $created.lastSnapshotSignature -and $script:reads -eq 0) 'Creating sent watch performed a pre-admission baseline read.'
Reset-Watch 'quiet'
$legacy=New-GmValidationRepairArtifactWatchState -RepairRequest $repair -DispatchStatus 'clipboard'
Require ($null -eq $legacy.terminalWaitIdentity -and $legacy.lastSnapshotSignature -ceq 'output/narrative_response.json=unchanged') 'Unqualified baseline contract changed.'
Reset-Watch 'late-target'
$watch=$script:ActiveValidationRepairWatch
Watch-ActiveValidationRepairProgress
Require ([object]::ReferenceEquals($watch,$script:ActiveValidationRepairWatch) -and $script:reads -eq 3 -and $script:effects -eq 0 -and $watch.deferredDue -eq 1000L) 'Late target sample did not preserve pre-effect watch.'
Reset-Watch 'exact'
$watch=$script:ActiveValidationRepairWatch
$caught=$null
try{Watch-ActiveValidationRepairProgress}catch{$caught=$_}
Require ($null -eq $caught) "Exact pre-effect repair-watch handoff escaped: $caught"
Require ([object]::ReferenceEquals($watch,$script:ActiveValidationRepairWatch)) 'Deferred watch was cleared/replaced.'
Require ($script:opens -eq 1 -and $script:closes -eq 1 -and $script:effects -eq 0) 'Original was replayed or effects emitted.'
Require ($script:reads -eq 2) 'Wrong actual read sequence.'
Watch-ActiveValidationRepairProgress
Require ($script:opens -eq 1 -and $script:reads -eq 2) 'Immediate tick reentered held operation.'
$script:clock=999L;Watch-ActiveValidationRepairProgress
Require ($script:opens -eq 1) 'Retried before common one-second delay.'
$expectedDue=1000L;$expectedOpens=1
foreach($nextDelay in @(2000L,4000L,8000L,16000L,32000L,60000L,60000L)){
    $script:clock=$expectedDue-1
    Watch-ActiveValidationRepairProgress
    Require ($script:opens -eq $expectedOpens) 'Retried before the paced deadline.'
    $script:clock=$expectedDue
    Watch-ActiveValidationRepairProgress
    $expectedOpens++;$expectedDue+=$nextDelay
    Require ($watch.deferredDelay -eq $nextDelay -and $watch.deferredDue -eq $expectedDue -and $script:opens -eq $expectedOpens -and $script:effects -eq 0) 'Common 1..60 second pacing changed.'
}
$script:clock=$expectedDue;$script:mode='gone';Watch-ActiveValidationRepairProgress
Require ($null -eq $script:ActiveValidationRepairWatch -and $script:opens -eq ($expectedOpens+1) -and $script:effects -eq 0) 'Fresh true absence did not retire watch.'
Reset-Watch 'before-body'
$watch=$script:ActiveValidationRepairWatch
Watch-ActiveValidationRepairProgress
Require ($script:opens -eq 1 -and $script:closes -eq 0 -and $script:reads -eq 0 -and $watch.deferredDue -eq 1000L) 'Typed pre-body deferral incorrectly entered or closed the watch.'
$script:clock=999L;Watch-ActiveValidationRepairProgress
Require ($script:opens -eq 1) 'Pre-body deferral was not paced.'
$script:clock=1000L;$script:mode='quiet';$watch.startedAtUtc=[datetime]::UtcNow.AddMinutes(-5);$watch.lastProgressUtc=$watch.startedAtUtc;$watch.lastSnapshotSignature='output/narrative_response.json=unchanged'
Watch-ActiveValidationRepairProgress
Require ([object]::ReferenceEquals($watch,$script:ActiveValidationRepairWatch) -and !$watch.ContainsKey('deferredDue') -and $script:effects -eq 0 -and $watch.lastProgressUtc -gt [datetime]::UtcNow.AddSeconds(-2)) 'Denied interval falsely counted as a stall.'

foreach($mode in @('wrong-action','wrong-gen','close-failure','wrong-close','uncertain','generic')){
    Reset-Watch $mode;$original=$script:ActiveValidationRepairWatch
    $caught=$null;try{Watch-ActiveValidationRepairProgress}catch{$caught=$_}
    Require ($null -ne $caught) "Nonqualified failure was swallowed: $mode"
    Require ([object]::ReferenceEquals($original,$script:ActiveValidationRepairWatch) -and $script:effects -eq 0) "Nonqualified failure changed state: $mode"
}
Reset-Watch 'exact'
$outer=Open-GmParticipatingOperation $GameSessionPath -RepairWait
$global:BoeMainOperationContext=$outer
$caught=$null;try{Watch-ActiveValidationRepairProgress}catch{$caught=$_}finally{$global:BoeMainOperationContext=$null}
Require ($null -ne $caught -and !$outer.closed -and $script:closes -eq 0 -and $script:effects -eq 0) 'Nested watcher incorrectly consumed outer close or deferral.'
Reset-Watch 'quiet'
$stalled=$script:ActiveValidationRepairWatch;$stalled.startedAtUtc=[datetime]::UtcNow.AddMinutes(-5);$stalled.lastProgressUtc=$stalled.startedAtUtc;$stalled.lastSnapshotSignature='output/narrative_response.json=unchanged'
$caught=$null;try{Watch-ActiveValidationRepairProgress}catch{$caught=$_}
Require ($null -ne $caught -and $script:effects -eq 1) 'Fresh, proven stall no longer reaches its existing action.'
# Test another pre-effect consumer of the same helper after dispatch.
# Its actual production wrapper is loaded; core wire leaf is controlled.
function Process-RepairRequestCore {
    param($RepairPath)
    $watch=$script:ActiveValidationRepairWatch
    if($script:mode -ceq 'body-typed'){
        $failure=[IO.IOException]::new('Controlled typed failure after participating body started.')
        $failure.Data['GmBrowserPhaseDeferredBeforeCommand']=$true
        throw $failure
    }
    $gmTerminalWaitIdentity=$watch.terminalWaitIdentity
    try{[void](Get-GmDaemonSnapshot -Paths @('game_state/control/validation_repair_request.json'));[void](Get-GmDaemonSnapshot -Paths @('game_state/control/gm_worker_audit.jsonl'))}
    catch{Set-GmRepairWatchHandoffProof $_ $watch $gmTerminalWaitIdentity;throw}
}
$script:LinuxDaemonGuard|Add-Member ScriptMethod Validate {}
Reset-Watch 'exact';$watch=$script:ActiveValidationRepairWatch
Process-RepairRequest -RepairPath $RepairRequestFile
Require ([object]::ReferenceEquals($watch,$script:ActiveValidationRepairWatch) -and $watch.deferredDue -eq 1000L -and $script:opens -eq 1 -and $script:closes -eq 1 -and $script:effects -eq 0) 'Repair dispatch wrapper lost watch on exact closed optional diagnostic refusal.'
Reset-Watch 'wrong-close';$caught=$null;try{Process-RepairRequest -RepairPath $RepairRequestFile}catch{$caught=$_}
Require ($null -ne $caught -and $script:effects -eq 0) 'Repair dispatch wrapper suppressed unproved original close.'
Reset-Watch 'ready';Watch-ActiveValidationRepairProgress
Require ($null -eq $script:ActiveValidationRepairWatch -and $script:effects -eq 0) 'Fresh ready observation did not retire normally.'
Reset-Watch 'new-generation';Watch-ActiveValidationRepairProgress
Require ($null -eq $script:ActiveValidationRepairWatch -and $script:reads -eq 1 -and $script:effects -eq 0) 'Fresh replacement with same correlation retained old watcher authority.'
Write-Output 'PASS first admitted baseline, late target deferral, exact closed and pre-body repair-watch deferral, full 1..60 pacing, fresh absence/ready/replacement, resumed watch, true stall, nested scope and six unsafe refusals.'

# A pending repair request remains visible while the browser client owns
# terminal processing. Unlike the post-dispatch watcher, the dispatch
# wrapper itself must not reopen the participant every daemon tick.
Reset-Watch 'before-body'
$watch=$script:ActiveValidationRepairWatch
$script:GmRepairDispatchDeferredWait=$null
$caught=$null
try{Process-RepairRequest -RepairPath $RepairRequestFile}catch{$caught=$_}
Require ($null -eq $caught) 'Repair dispatch escaped a typed clean before-body deferral instead of pacing the next attempt.'
Require ($script:opens -eq 1 -and $script:closes -eq 0 -and $script:reads -eq 0 -and $script:effects -eq 0) 'Refused repair dispatch crossed the body boundary.'
$due=1000L;$attempts=1
foreach($delay in @(2000L,4000L,8000L,16000L,32000L,60000L,60000L)){
    $script:clock=$due-1
    Process-RepairRequest -RepairPath $RepairRequestFile
    Require ($script:opens -eq $attempts) 'Repair dispatch reopened before its shared paced deadline.'
    $script:clock=$due
    Process-RepairRequest -RepairPath $RepairRequestFile
    $attempts++;$due+=$delay
    Require ($script:opens -eq $attempts -and $script:reads -eq 0 -and $script:closes -eq 0 -and $script:effects -eq 0) 'Repair dispatch did not make exactly one fresh pre-body attempt at its deadline.'
}
$script:clock=$due;$script:mode='quiet'
Process-RepairRequest -RepairPath $RepairRequestFile
Require ($script:opens -eq ($attempts+1) -and $script:reads -eq 2 -and $script:closes -eq 1 -and $script:effects -eq 0 -and [object]::ReferenceEquals($watch,$script:ActiveValidationRepairWatch)) 'Fresh admitted repair dispatch did not resume without modifying the existing watch.'
$script:mode='before-body'
Process-RepairRequest -RepairPath $RepairRequestFile
$script:clock=$due+999L;Process-RepairRequest -RepairPath $RepairRequestFile
Require ($script:opens -eq ($attempts+2)) 'New deferral did not restart the initial cadence.'
$script:clock=$due+1000L;Process-RepairRequest -RepairPath $RepairRequestFile
Require ($script:opens -eq ($attempts+3)) 'New deferral inherited the old minute delay.'
Write-Output 'PASS direct repair dispatch pre-body contention, all shared backoff intervals and fresh admission.'
# Unproved admission and an admitted body must retain their real failure.
$script:clock=$due+3000L;$script:mode='hard-open';$caught=$null
try{Process-RepairRequest -RepairPath $RepairRequestFile}catch{$caught=$_}
Require ($caught.Exception.Message -ceq 'Controlled permanent admission failure.' -and $null -eq $script:GmRepairDispatchDeferredWait) 'Hard admission error was suppressed or retained an advisory wait.'
$script:mode='before-body';$script:ActiveValidationRepairWatch=$null
Process-RepairRequest -RepairPath $RepairRequestFile
Require ($script:GmRepairDispatchDeferredWait.delay -eq 1000L) 'A pending repair without an admitted watch did not start independent pacing.'
$script:clock+=1000L;$script:mode='body-typed';$caught=$null
try{Process-RepairRequest -RepairPath $RepairRequestFile}catch{$caught=$_}
Require ($null -ne $caught -and $null -eq $script:GmRepairDispatchDeferredWait -and $script:closes -eq 2) 'A tagged admitted-body error was incorrectly retried or swallowed.'
# Unrelated enclosing owner must never be intercepted by the dispatch wait.
$script:mode='before-body';Process-RepairRequest -RepairPath $RepairRequestFile
$prior=$script:GmRepairDispatchDeferredWait
$script:mode='body-typed';$outer=Open-GmParticipatingOperation $GameSessionPath -RepairWait
$global:BoeMainOperationContext=$outer
$caught=$null;try{Process-RepairRequest -RepairPath $RepairRequestFile}catch{$caught=$_}finally{$global:BoeMainOperationContext=$null}
Require ($null -ne $caught -and !$outer.closed -and [object]::ReferenceEquals($prior,$script:GmRepairDispatchDeferredWait)) 'Nested repair dispatch was blocked by or consumed the outer-independent wait.'
Write-Output 'PASS direct dispatch hard failure, no-watch deferral, admitted tagged failure and nested owner controls.'
# A distinct route cannot inherit the previous route's wait.
$script:mode='before-body';$before=$script:opens
$otherPath=Join-Path $ControlDir 'distinct-controlled-repair.json'
Process-RepairRequest -RepairPath $otherPath
Require ($script:opens -eq ($before+1) -and $script:GmRepairDispatchDeferredWait.path -ceq $otherPath -and $script:GmRepairDispatchDeferredWait.delay -eq 1000L) 'Different pending path inherited advisory wait.'
$before=$script:opens;$GameSessionPath=Join-Path $root 'second/game_session'
Process-RepairRequest -RepairPath $otherPath
Require ($script:opens -eq ($before+1) -and $script:GmRepairDispatchDeferredWait.session -ceq $GameSessionPath -and $script:GmRepairDispatchDeferredWait.delay -eq 1000L) 'Different session inherited advisory wait.'
Write-Output 'PASS distinct dispatch route scope.'


# Adjacent request dispatches can encounter the same clean typed browser
# refusal. They use ordinary ready-wait, never the repair participation role.
# A control wire runs production outer consumers while the core effects remain
# unentered on refusal. Check both independently before aggregating failures.
$script:expectOrdinaryDispatch=$true
$GameSessionPath=Join-Path $root 'game_session'
$script:qteBodies=0;$script:terminalBodies=0
function Process-QteEffectResolutionRequestCore {param($RequestPath);$script:qteBodies++}
function Process-TerminalProtocolFailureRequestCore {param($FailurePath);$script:terminalBodies++}
$failures=[Collections.Generic.List[string]]::new()
foreach($route in @('qte','terminal')){
    Reset-Watch 'before-body'
    $routePath=Join-Path $ControlDir $(if($route -ceq 'qte'){'pending_qte_effect_resolution_request.json'}else{'terminal_protocol_failure_request.json'})
    $call=if($route -ceq 'qte'){{Process-QteEffectResolutionRequest -RequestPath $routePath}}else{{Process-TerminalProtocolFailureRequest -FailurePath $routePath}}
    $priorQte=$script:qteBodies;$priorTerminal=$script:terminalBodies
    try{& $call}catch{Require (Test-GmBrowserPhaseDeferral $_) "$route failed for a different reason: $_";$failures.Add("$route escaped typed clean before-body deferral");continue}
    Require ($script:opens -eq 1 -and $script:closes -eq 0 -and $script:qteBodies -eq $priorQte -and $script:terminalBodies -eq $priorTerminal) "$route refusal reached an admitted core."
    $due=1000L;$attempts=1
    foreach($delay in @(2000L,4000L,8000L,16000L,32000L,60000L,60000L)){
        $script:clock=$due-1;& $call
        Require ($script:opens -eq $attempts) "$route reopened before due."
        $script:clock=$due;& $call
        $attempts++;$due+=$delay
        Require ($script:opens -eq $attempts -and $script:closes -eq 0) "$route did not use one fresh opening at due."
    }
    $script:clock=$due;$script:mode='quiet';& $call
    Require ($script:opens -eq ($attempts+1) -and $script:closes -eq 1) "$route did not resume its admitted core."
    if($route -ceq 'qte'){Require ($script:qteBodies -eq 1 -and $script:terminalBodies -eq 0) 'QTE core did not run exactly once.'}
    else{Require ($script:qteBodies -eq 1 -and $script:terminalBodies -eq 1) 'Terminal core did not run exactly once.'}
}
Require ($failures.Count -eq 0) ($failures -join '; ')
Write-Output 'PASS adjacent QTE and terminal-protocol before-body common pacing.'

# Both control requests may coexist. Each gets its own wait and a fresh due
# admission; a failed or nested unrelated caller cannot change another wait.
Reset-Watch 'before-body'
$script:GmQteDispatchDeferredWait=$null
$script:GmTerminalDispatchDeferredWait=$null
$qtePath=Join-Path $ControlDir 'pending_qte_effect_resolution_request.json'
$terminalPath=Join-Path $ControlDir 'terminal_protocol_failure_request.json'
Process-QteEffectResolutionRequest -RequestPath $qtePath
Process-TerminalProtocolFailureRequest -FailurePath $terminalPath
Require ($script:opens -eq 2 -and $script:GmQteDispatchDeferredWait.due -eq 1000L -and $script:GmTerminalDispatchDeferredWait.due -eq 1000L) 'Concurrent visible routes shared one wait.'
$script:clock=999L
Process-QteEffectResolutionRequest -RequestPath $qtePath
Process-TerminalProtocolFailureRequest -FailurePath $terminalPath
Require ($script:opens -eq 2) 'Separate routes did not each honor due.'
$script:clock=1000L;$script:mode='hard-open'
$caught=$null;try{Process-QteEffectResolutionRequest -RequestPath $qtePath}catch{$caught=$_}
Require ($caught.Exception.Message -ceq 'Controlled permanent admission failure.' -and $null -eq $script:GmQteDispatchDeferredWait -and $script:GmTerminalDispatchDeferredWait.due -eq 1000L) 'QTE refusal reset another route or swallowed hard failure.'
$script:mode='before-body';Process-TerminalProtocolFailureRequest -FailurePath $terminalPath
Require ($script:opens -eq 4 -and $script:GmTerminalDispatchDeferredWait.due -eq 3000L) 'Terminal due admission starved behind QTE.'
$script:clock=3000L;$script:mode='hard-open'
$caught=$null;try{Process-TerminalProtocolFailureRequest -FailurePath $terminalPath}catch{$caught=$_}
Require ($caught.Exception.Message -ceq 'Controlled permanent admission failure.' -and $null -eq $script:GmTerminalDispatchDeferredWait) 'Terminal hard refusal was converted to a wait.'
function Process-QteEffectResolutionRequestCore {
    param($RequestPath)
    $failure=[IO.IOException]::new('Controlled QTE tagged body error.')
    $failure.Data['GmBrowserPhaseDeferredBeforeCommand']=$true
    throw $failure
}
function Process-TerminalProtocolFailureRequestCore {
    param($FailurePath)
    $failure=[IO.IOException]::new('Controlled terminal tagged body error.')
    $failure.Data['GmBrowserPhaseDeferredBeforeCommand']=$true
    throw $failure
}
foreach($route in @('qte','terminal')){
    $call=if($route -ceq 'qte'){{Process-QteEffectResolutionRequest -RequestPath $qtePath}}else{{Process-TerminalProtocolFailureRequest -FailurePath $terminalPath}}
    $script:mode='before-body';& $call
    $wait=if($route -ceq 'qte'){$script:GmQteDispatchDeferredWait}else{$script:GmTerminalDispatchDeferredWait}
    $script:mode='quiet';$outer=Open-GmParticipatingOperation $GameSessionPath
    $global:BoeMainOperationContext=$outer
    $caught=$null;try{& $call}catch{$caught=$_}finally{$global:BoeMainOperationContext=$null}
    $current=if($route -ceq 'qte'){$script:GmQteDispatchDeferredWait}else{$script:GmTerminalDispatchDeferredWait}
    Require ($null -ne $caught -and (Test-GmBrowserPhaseDeferral $caught) -and !$outer.closed -and [object]::ReferenceEquals($current,$wait)) "$route nested tagged body error was swallowed or touched independent wait."
    $script:clock=$wait.due;$caught=$null;$closesBefore=$script:closes
    try{& $call}catch{$caught=$_}
    $current=if($route -ceq 'qte'){$script:GmQteDispatchDeferredWait}else{$script:GmTerminalDispatchDeferredWait}
    Require ($null -ne $caught -and (Test-GmBrowserPhaseDeferral $caught) -and $null -eq $current -and $script:closes -eq ($closesBefore+1)) "$route admitted tagged body failure was turned into a retry."
}
Write-Output 'PASS independent route scope, hard admission failures, and nested/admitted tagged body refusal.'
