param([Parameter(Mandatory)][string]$RepoRoot,
      [ValidateSet('pending','ready','conflict','stale','source-drift','source-absent','post-signal-drift','malformed-retry','ready-between','consumed-after-signal','paced60','paced17')]
      [string]$Scenario)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')

$tokens=$null; $errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$tokens,[ref]$errors)
if($errors.Count){throw $errors[0]}
foreach($name in @('Get-JsonObjectProperties','Get-JsonPropertyValue','Get-JsonIntValue',
    'Test-GmPromptSourceCurrent','Test-TurnRequestHasPendingSnapshotContext',
    'Read-ReadySignal','Get-CorrelatedTerminalSignal')){
    $fn=$ast.Find({param($x)$x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $name},$true)
    if(!$fn){throw "Missing actual production function $name"}
    . ([scriptblock]::Create($fn.Extent.Text))
}

# Actual prefix of one Process-TurnCore terminal-wait iteration through its
# fresh post-terminal source check; independent watchdogs are unchanged.
$core=$ast.Find({param($x)$x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq 'Process-TurnCore'},$true)
$loop=$core.Find({param($x)$x -is [Management.Automation.Language.WhileStatementAst] -and $x.Condition.Extent.Text.Contains('$null -eq $terminalSignal')},$true)
if(!$loop){throw 'Actual terminal wait loop absent'}
$prefix=[Collections.Generic.List[string]]::new()
foreach($statement in $loop.Body.Statements){
    if($statement.Extent.Text.Trim() -ceq '$gmTerminalWaitIdentity = $null'){break}
    $prefix.Add($statement.Extent.Text)
}
if(!$prefix.Count -or !$prefix[-1].Contains('$checkingPostTerminalSource = $false')){throw 'Unexpected terminal-wait prefix endpoint'}
$nl=[Environment]::NewLine
$iteration=[scriptblock]::Create('do {' + $nl + ($prefix -join $nl) + $nl + '} while($false)' + $nl + 'return $terminalSignal')

$GameSessionPath=if($IsWindows){'C:/owned/game_session'}else{'/owned/game/game_session'}
$RequestPath=Join-Path $GameSessionPath 'input/turn_request.json'
$TurnRequestFile=$RequestPath
$PendingTurnSnapshotManifestFile=Join-Path $GameSessionPath 'game_state/control/pending_turn_snapshot.json'
$PendingTurnSnapshotAuthorityFile=Join-Path $GameSessionPath 'game_state/control/pending_turn_snapshot.authority.json'
$completionPath=Join-Path $GameSessionPath 'ready/turn_complete.json'
$errorPath=Join-Path $GameSessionPath 'ready/turn_error.json'
$script:FixtureGeneration='11111111111111111111111111111111'
$requestId='22222222222222222222222222222222'
$turnRequest=[pscustomobject]@{sessionId='world';requestId=$requestId;turnNumber=42}
$turnRequestKey='world|'+$requestId+'|42'
$sentWaitIdentity=@{actionId=$requestId;generation=$script:FixtureGeneration}
$dispatchDiagnostics=[pscustomobject]@{Status='sent'}
$terminalSignal=$null; $elapsed=0; $gmTerminalWaitIdentity=$null
$script:Calls=[Collections.Generic.List[object]]::new()
$script:Mutations=0; $script:Observed=0; $script:CoreChecks=0; $script:Witnessed=$false
$script:Files=New-GmDaemonPathMap
function Set-TestFile {param($Path,$Text)
    $relative=ConvertTo-GmDaemonRelativePath $Path
    $script:Files[$relative]=[Text.Encoding]::UTF8.GetBytes([string]$Text)
}
Set-TestFile $RequestPath ($turnRequest|ConvertTo-Json -Compress)
$pendingSnapshot=[pscustomobject]@{Hash=(Get-GmDaemonBytesHash $script:Files['input/turn_request.json']).ToUpperInvariant()}
$snapshotPath='game_state/control/original/example.json'
$rollbackPath='game_state/world/example.json.rollback.owned'
Set-TestFile $snapshotPath '{"snapshot":1}'
Set-TestFile $rollbackPath '{"rollback":2}'
$manifest=[ordered]@{sessionId='world';requestId=$requestId;turnNumber=42;files=@{logical=$snapshotPath};rollbackBackups=@{logical=$rollbackPath}}
Set-TestFile $PendingTurnSnapshotManifestFile ($manifest|ConvertTo-Json -Depth 8 -Compress)
$payload=@{files=$manifest.files;rollbackBackups=$manifest.rollbackBackups}|ConvertTo-Json -Depth 8 -Compress
Set-TestFile $PendingTurnSnapshotAuthorityFile (@{formatVersion=4;payloadJsonBase64=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($payload))}|ConvertTo-Json -Compress)
$ready=@{sessionId='world';requestId=$requestId;turnNumber=42;status='success'}|ConvertTo-Json -Compress
if($Scenario -cin @('ready','conflict','post-signal-drift','consumed-after-signal')){Set-TestFile $completionPath $ready}
if($Scenario -ceq 'conflict'){Set-TestFile $errorPath (@{sessionId='world';requestId=$requestId;turnNumber=42;status='error'}|ConvertTo-Json -Compress)}
if($Scenario -ceq 'stale'){Set-TestFile $completionPath (@{sessionId='world';requestId='stale';turnNumber=41;status='success'}|ConvertTo-Json -Compress)}
if($Scenario -ceq 'malformed-retry'){Set-TestFile $completionPath '{'}
if($Scenario -ceq 'source-absent'){[void]$script:Files.Remove('input/turn_request.json')}

# Stand-in for authenticated transport snapshot. This tests real PowerShell
# orchestration and freshness, not signature correctness (native tests own it).
function Get-GmDaemonSnapshot {
    param([string[]]$Paths=@(),[string[]]$Trees=@(),$Expected=$null,[string]$Generation=$null,[string[]]$DigestPaths=@())
    $full=@($Paths|ForEach-Object{ConvertTo-GmDaemonRelativePath $_})
    $digests=@($DigestPaths|ForEach-Object{ConvertTo-GmDaemonRelativePath $_})
    $isWitnessed=$null -ne $Expected -and $Expected.Count -gt 0
    $script:Calls.Add([pscustomobject]@{paths=$full;digests=$digests;witnessed=$isWitnessed})
    if($Trees.Count){throw 'Unexpected tree observation in terminal poll'}
    if($isWitnessed -and $Scenario -ceq 'source-drift'){Set-TestFile $RequestPath '{"drift":1}'}
    if($isWitnessed -and $Scenario -ceq 'ready-between'){
        if($Expected.ContainsKey('ready/turn_complete.json')){throw 'Terminal changed legitimately after initial declaration; it must not be a frozen witness'}
        Set-TestFile $completionPath $ready
    }
    if($script:Witnessed -and !$isWitnessed -and $full.Count -eq 1){
        if($Scenario -ceq 'post-signal-drift' -and $full[0] -ceq 'input/turn_request.json'){Set-TestFile $RequestPath '{"changed":1}'}
        if($Scenario -ceq 'consumed-after-signal' -and $full[0] -ceq 'input/turn_request.json'){[void]$script:Files.Remove('input/turn_request.json')}
        if($Scenario -ceq 'malformed-retry' -and $full[0] -ceq 'ready/turn_complete.json'){Set-TestFile $completionPath $ready}
    }
    if($isWitnessed){
        if($Generation -cne $script:FixtureGeneration){return [pscustomobject]@{matches=$false}}
        foreach($entry in $Expected.GetEnumerator()){
            $actual=if($script:Files.ContainsKey([string]$entry.Key)){Get-GmDaemonBytesHash $script:Files[[string]$entry.Key]}else{$null}
            if($actual -cne $entry.Value){return [pscustomobject]@{matches=$false}}
        }
        $script:Witnessed=$true
    }
    $rows=foreach($path in @($full)+@($digests)){
        if($script:Files.ContainsKey($path)){
            $bytes=$script:Files[$path];$digestOnly=$path -cin $digests
            [pscustomobject]@{path=$path;kind='File';hash=(Get-GmDaemonBytesHash $bytes);digestOnly=$digestOnly;
                bytes=$(if(!$digestOnly){[Convert]::ToBase64String($bytes)}else{$null});lastWriteTimeUtc=$(if(!$digestOnly){'2026-12-28T00:00:00Z'}else{$null})}
        }else{[pscustomobject]@{path=$path;kind='Missing';hash=$null;digestOnly=($path -cin $digests);bytes=$null;lastWriteTimeUtc=$null}}
    }
    return [pscustomobject]@{matches=$true;generation=$script:FixtureGeneration;files=@($rows);trees=@()}
}
function Test-TurnRequestHasPendingSnapshotContextCore {
    param($TurnRequest)
    $script:CoreChecks++
    if(!$script:Witnessed -or $TurnRequest.requestId -cne $requestId){throw 'No witnessed original in semantic guard'}
    if(!(Test-GmDaemonPath $PendingTurnSnapshotManifestFile) -or !(Test-GmDaemonPath $PendingTurnSnapshotAuthorityFile)){throw 'Pending proof missing from admitted cohort'}
    foreach($path in @($snapshotPath,$rollbackPath)){
        $o=Get-GmDaemonFileObservation $path
        if(!$o.digestOnly -or !$o.hash){throw 'Witnessed signed digest projection omitted'}
    }
    return $true
}
function Resolve-DaemonTimeoutTerminalConflict {param($MatchedSignals) return $null}
function Remove-GmDaemonObservedFile {
    param($Observation)
    $script:Mutations++
    if($Observation.generation -cne $script:FixtureGeneration -or $Observation.hash -cne (Get-GmDaemonBytesHash $script:Files[$Observation.path])){throw 'Stale deletion lost its exact witness'}
    return $script:Files.Remove($Observation.path)
}
function Add-ObservedTerminalRequestKey {param($Key) $script:Observed++}
function Write-Log {param($Message,$Level,$Color)}
$script:SleepSeconds=[Collections.Generic.List[int]]::new()
function Start-Sleep {param([int]$Seconds) $script:SleepSeconds.Add($Seconds)}
if($Scenario -cin @('paced60','paced17')){
    # Execute the actual prefix of each ordinary wait iteration without wall-clock
    # sleeping. The exact source/terminal signed cohort must be fresh on every
    # poll, while no poll marks, deletes or accepts the still-pending request.
    $TurnTimeout=if($Scenario -ceq 'paced60'){60}else{17}
    $samples=[Collections.Generic.List[int]]::new()
    while($elapsed -lt $TurnTimeout){
        $oldElapsed=$elapsed
        $script:Witnessed=$false
        $result=. $iteration
        if($null -ne $result -or $elapsed -le $oldElapsed){throw 'Pending poll did not advance its original wait'}
        $samples.Add($elapsed)
    }
    $expected=if($Scenario -ceq 'paced60'){@(1,3,7,15,23,30,38,45,53,60)}else{@(1,3,7,15,17)}
    Write-Output "scenario=$Scenario sampled=$($samples -join ',') readBatches=$($script:Calls.Count) core=$($script:CoreChecks) delaySeconds=$($script:SleepSeconds -join ',')"
    if(($samples -join ',') -cne ($expected -join ',')){throw 'Repeated full canonical polling or missed exact watchdog/turn boundary'}
    if(($script:SleepSeconds | Measure-Object -Sum).Sum -ne $TurnTimeout){throw 'Original sleep budget changed'}
    if($script:Calls.Count -ne 3*$expected.Count -or $script:CoreChecks -ne $expected.Count -or $script:Observed -ne 0 -or $script:Mutations -ne 0){throw 'Each paced poll must freshly validate and leave the pending turn unchanged'}
    return
}
$result=& $iteration
$expectedCalls=switch($Scenario){
    'pending'{3};'ready'{3};'conflict'{3};'stale'{3};'source-drift'{2};'source-absent'{1};'post-signal-drift'{4};'malformed-retry'{4};'ready-between'{3};'consumed-after-signal'{4}
}
Write-Output "scenario=$Scenario readBatches=$($script:Calls.Count) core=$($script:CoreChecks) mutations=$($script:Mutations) result=$($result.Kind)"
if($script:Calls.Count -ne $expectedCalls){throw "Repeated or missing terminal-wait batches: actual=$($script:Calls.Count), expected=$expectedCalls"}
if($script:Observed -ne 0){throw 'A poll must not mark a request accepted'}
if($script:CoreChecks -ne $(if($Scenario -cin @('source-drift','source-absent')){0}else{1})){throw 'Original context guard count mismatch'}
if($script:Mutations -ne $(if($Scenario -ceq 'stale'){1}else{0})){throw 'Unexpected terminal artifact mutation'}
if($Scenario -cin @('ready','malformed-retry','ready-between','consumed-after-signal')){
    if($result.Kind -cne 'success' -or $result.Signal.requestId -cne $requestId){throw 'Fresh terminal identity not preserved'}
}elseif($Scenario -ceq 'conflict'){
    if($result.Kind -cne 'conflict' -or @($result.Signals).Count -ne 2){throw 'Conflicting Ready not preserved'}
}elseif($null -ne $result){throw 'Unexpected terminal acceptance'}
