param([string]$RepoRoot,[string]$Scenario)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
$t=$null;$e=$null
$ast=[Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$t,[ref]$e)
if($e.Count){throw $e[0]}
if ($Scenario -ceq 'idle-record-wait-progress') {
    # The real consumer reader sees actual stdout frames, not a mocked return.
    # Only exact sequence-zero progress on the original idle-observe reader
    # extends the per-frame observation; malformed data remains ordinary reply.
    function Invoke-IdleRecordWaitFrames {
        param([string]$Progress,[string]$LastAction)
        $start=[Diagnostics.ProcessStartInfo]::new('pwsh')
        $start.UseShellExecute=$false
        $start.RedirectStandardOutput=$true
        $start.RedirectStandardError=$true
        $command='[Console]::WriteLine(''' + $Progress + '''); [Console]::WriteLine(''{"ok":true,"state":"idle-observed"}'')'
        foreach($arg in @('-NoProfile','-Command',$command)){[void]$start.ArgumentList.Add($arg)}
        $process=[Diagnostics.Process]::Start($start)
        $context=[pscustomobject]@{process=$process;pendingRead=$null;sequence=0L;lastAction=$LastAction;lost=$false}
        try {
            $reply=Read-GmOperationReply $context
            if(!$process.WaitForExit(5000)){throw 'Owned stdout fixture did not exit.'}
            if($process.ExitCode -ne 0){throw 'Owned stdout fixture failed.'}
            return $reply
        } finally {
            if(!$process.HasExited){$process.Kill();$process.WaitForExit()}
            $process.Dispose()
        }
    }
    $exact='{"sequence":0,"state":"current-generation-wait"}'
    if ((Invoke-IdleRecordWaitFrames $exact 'idle-observe').state -cne 'idle-observed') {
        throw 'An exact original idle wait frame hid its terminal observation.'
    }
    if ((Invoke-IdleRecordWaitFrames '{"sequence":1,"state":"current-generation-wait"}' 'idle-observe').state -cne 'current-generation-wait' -or
        (Invoke-IdleRecordWaitFrames $exact 'close').state -cne 'current-generation-wait') {
        throw 'Unrelated or malformed frame was accepted as idle wait progress.'
    }
    exit 0
}
if ($Scenario -ceq 'active-status-prebody-deferral') {
    . (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_daemon_instance.ps1')
    $GameSessionPath='/owned/game/game_session'
    $script:LinuxDaemonGuard=[pscustomobject]@{SessionPath=$GameSessionPath;OwnerId='51991a122662438794e0ece790a3faba'}
    $script:LinuxDaemonGuard | Add-Member -MemberType ScriptMethod -Name Validate -Value { }
    $script:opens=0; $script:dispatches=0; $script:failurePoint='bootstrap'
    function Throw-GmControl { param($Message) $e=[IO.IOException]::new($Message); $e.Data['GmIdleHeartbeatDeferred']=$true; throw $e }
    function Invoke-GmParticipatingConsumer {
        param($SessionPath,[scriptblock]$Body,[switch]$IdleHeartbeat)
        $script:opens++
        if ($script:failurePoint -ceq 'bootstrap') {
            if (!$IdleHeartbeat) { throw 'Normal outer admission would block on the held canonical lock.' }
            Throw-GmControl 'Confirmed pre-body cancellation.'
        }
        if ($IdleHeartbeat -and $global:BoeMainOperationContext) { throw 'Nested diagnostics cannot own a new idle admission.' }
        & $Body
    }
    function Write-GmActiveDaemonStatus { param($Json) $script:dispatches++; Throw-GmControl 'Original diagnostic body failure.' }
    $active=[ordered]@{status='running';pid=$PID;sessionPath=$GameSessionPath}
    if ((Write-LinuxGmDaemonStatus $active -OptionalActive) -ne $false -or $script:opens -ne 1 -or $script:dispatches -ne 0) {
        throw 'An optional diagnostic must defer before its original body opens.'
    }
    $foreign=[ordered]@{status='running';pid=$PID;sessionPath='/different/game_session'}
    $failure=$null
    try { Write-LinuxGmDaemonStatus $foreign -OptionalActive } catch { $failure=$_ }
    if (!$failure -or $script:opens -ne 1 -or $script:dispatches -ne 0) { throw 'Malformed active status reached an allegedly benign admission.' }
    $script:failurePoint='body'
    $global:BoeMainOperationContext=[pscustomobject]@{session=$GameSessionPath}
    try {
        $failure=$null
        try { Write-LinuxGmDaemonStatus $active -OptionalActive } catch { $failure=$_ }
        if ($failure.Exception.Message -cne 'Original diagnostic body failure.' -or $script:dispatches -ne 1) {
            throw 'An admitted diagnostic body failure was masked as pre-admission contention.'
        }
    } finally { $global:BoeMainOperationContext=$null }
    exit 0
}
if ($Scenario -ceq 'held-active-status') {
    . (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_daemon_instance.ps1')
    $node=$ast.Find({param($x) $x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq 'Write-DaemonStatus'},$true)
    . ([scriptblock]::Create($node.Extent.Text))
    $owned=[IO.Directory]::CreateTempSubdirectory('boe-active-daemon-status-').FullName
    try {
        $GameSessionPath=Join-Path $owned 'game_session'
        $ControlDir=Join-Path $GameSessionPath 'game_state/control'
        $DaemonStatusFile=Join-Path $ControlDir 'gm_daemon_status.json'
        [void][IO.Directory]::CreateDirectory($ControlDir)
        $script:StartTime=[datetime]::UtcNow; $script:TurnCount=0; $script:ErrorCount=0; $TurnTimeout=8
        Start-LinuxGmDaemonInstance
        $before=[IO.File]::ReadAllText($DaemonStatusFile)
        $initial=$before | ConvertFrom-Json
        $owner=$script:LinuxDaemonGuard.OwnerId
        if ($initial.status -cne 'running' -or $initial.daemonGuardOwnerId -cne $owner) { throw 'Strict bootstrap did not publish live original status.' }
        $pending=Join-Path $GameSessionPath 'input/turn_request.json'
        [void][IO.Directory]::CreateDirectory((Split-Path $pending -Parent))
        $sessionId=[guid]::NewGuid().ToString('N'); $requestId=[guid]::NewGuid().ToString('N')
        [IO.File]::WriteAllText($pending,(@{sessionId=$sessionId;requestId=$requestId;turnNumber=42} | ConvertTo-Json -Compress))
        $holder=[IO.File]::Open($DaemonStatusFile,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
        try {
            $idle = & dotnet (Get-GmParticipatingAssembly) --gm-main-operation --root $owned --idle-observe | ConvertFrom-Json
            if ($LASTEXITCODE -ne 0 -or !$idle.ok -or !$idle.localScopeCompleted -or $idle.closeObserved -or
                $idle.state -cne 'idle-observed' -or !$idle.observation.statusExists -or !$idle.observation.hasPending -or
                $idle.observation.turnKey -cne "$sessionId|$requestId|42") {
                throw 'Held diagnostic status blocked unrelated idle pending-turn observation.'
            }
            Write-DaemonStatus -Status 'processing' -Reason 'held-active-status' -CurrentTurnNumber 42 -TurnElapsedSeconds 61
            $observed=[byte[]]::new([int]$holder.Length); $holder.ReadExactly($observed)
            if ([Text.Encoding]::UTF8.GetString($observed) -cne $before) { throw 'An exact held status file changed on diagnostic deferral.' }
        } finally { $holder.Dispose() }
        Write-DaemonStatus -Status 'processing' -Reason 'available-active-status' -CurrentTurnNumber 42 -TurnElapsedSeconds 62
        $processed=[IO.File]::ReadAllText($DaemonStatusFile) | ConvertFrom-Json
        if ($processed.status -cne 'processing' -or $processed.daemonGuardOwnerId -cne $owner -or $processed.turnElapsedSeconds -ne 62) { throw 'Released status did not publish current processing for the same owner.' }
        Write-DaemonStatus -Status 'running' -Reason 'processing-finished'
        $available=[IO.File]::ReadAllText($DaemonStatusFile)
        if (($available | ConvertFrom-Json).status -cne 'running') { throw 'Same-owner processing could not return to running.' }
        $other=$available.Replace($owner,[guid]::NewGuid().ToString('N'))
        [IO.File]::WriteAllText($DaemonStatusFile,$other)
        $failure=$null
        try { Write-DaemonStatus -Status 'running' -Reason 'foreign-status' } catch { $failure=$_ }
        if (!$failure -or [IO.File]::ReadAllText($DaemonStatusFile) -cne $other) { throw 'A foreign status was reclassified as an optional diagnostic refusal.' }
        [IO.File]::WriteAllText($DaemonStatusFile,$available)
        $script:DaemonTerminalSettled=$true
        # Required settlement waits for a real independent holder. The old
        # same-thread refusal oracle could never release its own file while
        # the now-waiting required operation was running.
        $holdReady=Join-Path $owned 'stopped-holder.ready'
        $holdReleased=Join-Path $owned 'stopped-holder.released'
        $job=Start-ThreadJob -ArgumentList $DaemonStatusFile,$holdReady,$holdReleased -ScriptBlock {
            param($path,$ready,$released)
            $ErrorActionPreference='Stop'
            $holder=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
            try {
                $before=[byte[]]::new([int]$holder.Length); $holder.ReadExactly($before)
                [IO.File]::WriteAllText($ready,[Convert]::ToBase64String($before))
                Start-Sleep -Seconds 3
                $holder.Position=0; $after=[byte[]]::new([int]$holder.Length); $holder.ReadExactly($after)
                if ([Convert]::ToBase64String($after) -cne [Convert]::ToBase64String($before)) {
                    throw 'Required status wrote while the exact original was held.'
                }
                [IO.File]::WriteAllText($released,'release authorized')
            } finally { $holder.Dispose() }
        }
        try {
            $readyLimit=[DateTime]::UtcNow.AddSeconds(5)
            while (!(Test-Path -LiteralPath $holdReady)) {
                if ($job.State -in @('Failed','Completed','Stopped') -or [DateTime]::UtcNow -ge $readyLimit) {
                    throw 'Independent required status holder did not establish.'
                }
                Start-Sleep -Milliseconds 25
            }
            if ([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String([IO.File]::ReadAllText($holdReady))) -cne $available) {
                throw 'Independent status holder did not retain the exact original.'
            }
            if (Test-Path -LiteralPath $holdReleased) { throw 'Required stopped write must start during physical sharing.' }
            Write-DaemonStatus -Status 'stopped'
            if (!(Test-Path -LiteralPath $holdReleased)) { throw 'Required stopped status returned without waiting for release.' }
            Wait-Job -Job $job -Timeout 5 | Out-Null
            Receive-Job -Job $job -ErrorAction Stop | Out-Null
            if ($job.State -cne 'Completed') { throw 'Independent holder did not finish cleanly.' }
        } finally {
            Stop-Job -Job $job -ErrorAction SilentlyContinue
            Remove-Job -Job $job -Force -ErrorAction SilentlyContinue
        }
        $closed=[IO.File]::ReadAllText($DaemonStatusFile) | ConvertFrom-Json
        if ($closed.status -cne 'stopped' -or !$closed.terminalSettled -or $closed.daemonGuardOwnerId -cne $owner) { throw 'Original terminal settlement was not confirmed.' }
    } finally {
        if ($script:LinuxDaemonGuard) { $script:LinuxDaemonGuard.Dispose() }
        [IO.Directory]::Delete($owned,$true)
        if ([IO.Directory]::Exists($owned)) { throw 'Owned test root was not removed.' }
    }
    exit 0
}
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
