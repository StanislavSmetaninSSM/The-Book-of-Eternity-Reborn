param([Parameter(Mandatory)][string]$RepoRoot)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
function Require($Condition,[string]$Message){if(-not $Condition){throw $Message}}
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$tokens,[ref]$errors)
Require (!$errors.Count) 'Daemon parse failure.'
foreach($name in @('Get-GmValidationRepairWatchCorrelation','Test-GmValidationRepairWatchStillCurrent','Test-GmValidationRepairArtifactWritingStall','Watch-ActiveValidationRepairProgress','Watch-ActiveValidationRepairProgressCore')){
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
$script:clock=0L;$script:opens=0;$script:closes=0;$script:reads=0;$script:effects=0
$script:ValidationRepairArtifactStallMinimumSeconds=30
$script:ValidationRepairArtifactStallNoProgressSeconds=20
function Get-GmContentionClockMilliseconds {return $script:clock}
function Write-GmOperationDiagnostic {param($Stage,$ErrorRecord=$null,$Context=$null)}
function Write-Log {param($Message,$Level,$Color)}
function Open-GmParticipatingOperation {
    param($Session,[switch]$IdleHeartbeat,[switch]$LegacyReadiness,[switch]$RepairWait)
    Require $RepairWait 'Watcher lost the repair participation role.'
    $script:opens++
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
    if($script:mode -cin @('exact','wrong-action','wrong-gen','close-failure','wrong-close','uncertain','generic') -and $script:reads -gt 1){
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
    return [pscustomobject]@{matches=$true;generation=$gen;files=$files;trees=@()}
}
function Get-GmValidationRepairTargetSnapshot {param($TargetFiles);return @{'output/narrative_response.json'='unchanged'}}
function Get-GmBridgeDiagnosticsSnapshot {return [pscustomobject]@{diagnostics=[pscustomobject]@{outputVersion=0}}}
function Write-DaemonJsonFileBestEffort {param($Path,$Payload,$Depth);$script:effects++;throw 'Unexpected stall publication.'}
function Stop-GmBridgeAfterTurnTimeout {param($TurnRequest,$ElapsedSeconds,$Reason);$script:effects++;throw 'Unexpected bridge stop.'}
function Reset-Watch {
    param([string]$Mode)
    $script:mode=$Mode;$script:clock=0L;$script:opens=0;$script:closes=0;$script:reads=0;$script:effects=0
    $now=[datetime]::UtcNow
    $script:ActiveValidationRepairWatch=@{request=$repair;dispatchStatus='sent';startedAtUtc=$now;lastProgressUtc=$now;targetFiles=@('output/narrative_response.json');lastSnapshotSignature='unchanged';lastBridgeOutputVersion=0;terminalWaitIdentity=@{actionId=$action;generation=$gen}}
}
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
$script:clock=1000L;$script:mode='gone';Watch-ActiveValidationRepairProgress
Require ($null -eq $script:ActiveValidationRepairWatch -and $script:opens -eq 2 -and $script:effects -eq 0) 'Fresh true absence did not retire watch.'
foreach($mode in @('wrong-action','wrong-gen','close-failure','wrong-close','uncertain','generic')){
    Reset-Watch $mode;$original=$script:ActiveValidationRepairWatch
    $caught=$null;try{Watch-ActiveValidationRepairProgress}catch{$caught=$_}
    Require ($null -ne $caught) "Nonqualified failure was swallowed: $mode"
    Require ([object]::ReferenceEquals($original,$script:ActiveValidationRepairWatch) -and $script:effects -eq 0) "Nonqualified failure changed state: $mode"
}
Reset-Watch 'ready';Watch-ActiveValidationRepairProgress
Require ($null -eq $script:ActiveValidationRepairWatch -and $script:effects -eq 0) 'Fresh ready observation did not retire normally.'
Write-Output 'PASS exact closed repair-watch deferral, pacing, fresh absence/ready and six unsafe refusals.'
