param([string]$RepoRoot,[string]$Scenario)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
$t=$null;$e=$null
$ast=[Management.Automation.Language.Parser]::ParseFile(
    (Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),[ref]$t,[ref]$e)
if($e.Count){throw $e[0]}
if ($Scenario -ceq 'valid') {
    & (Join-Path $PSScriptRoot 'daemon-idle-observation-routing.ps1') -DaemonAst $ast
    foreach ($mode in @('matched','wrong-action','wrong-generation','changed-owner','unconfirmed','ready-matched','ready-wrong-action','cohort-matched','cohort-wrong-generation','cohort-before-dispatch','cohort-source','cohort-post-signal','cohort-ready-error','cohort-close-failed','trajectory-matched','trajectory-wrong-generation','trajectory-close-failed','trajectory-after-write','selected-reentry','watchdog-matched','watchdog-wrong-generation','watchdog-close-failed','watchdog-idle','watchdog-artifact','watchdog-post-effect')) {
        & (Join-Path $PSScriptRoot 'daemon-terminal-handoff.ps1') -RepoRoot $RepoRoot -Scenario $mode -DaemonAst $ast
    }
    foreach ($mode in @('preparing','terminalProcessing','wrong-action','wrong-generation','wrong-phase','unconfirmed','changed-owner','after-read')) {
        & (Join-Path $PSScriptRoot 'daemon-initial-owner-wait.ps1') -RepoRoot $RepoRoot -Scenario $mode
    }
    foreach ($mode in @('deferred','present','absent','lost')) {
        & (Join-Path $PSScriptRoot 'daemon-repair-marker-grace.ps1') -Repo $RepoRoot -Mode $mode -DaemonAst $ast
    }
    foreach ($mode in @('duplicate','absent','entered')) {
        & (Join-Path $PSScriptRoot 'daemon-turn-noop-status.ps1') -Mode $mode -DaemonAst $ast
    }
    foreach ($mode in @('lost','typed-refused-status-error','no-loss-status-error')) {
        & (Join-Path $PSScriptRoot 'daemon-post-ready-first-failure.ps1') -Repo $RepoRoot -Mode $mode -DaemonAst $ast
    }
}
foreach($name in @('Test-GmTerminalPayloadCandidatePath','Get-GmTerminalPayloadFileSnapshot',
    'New-GmOutputWithoutTerminalWatchState','Test-GmOutputWithoutTerminalSignal')){
    $node=$ast.Find({param($n)$n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name},$true)
    . ([scriptblock]::Create($node.Extent.Text))
}

$GameSessionPath='/owned/game/game_session'
$script:row=[pscustomobject]@{path='lore/scaled.bin';length=1073741825L;lastWriteUtcTicks=639284700000000000L}
$script:requestCount=0
function Invoke-GmParticipatingConsumer {
    param($SessionPath,$Body)
    if($SessionPath -cne $GameSessionPath){throw 'Wrong session.'}
    & $Body
}
function Invoke-GmDaemonStorageRequest {
    param($Request)
    $expectedCount=if($Scenario -ceq 'scoped'){2}else{1}
    if($Request.Count -ne $expectedCount -or $Request.action -cne 'terminal-progress'){throw 'The watcher used a payload-bearing or non-original request.'}
    if($Scenario -ceq 'scoped' -and (!$Request.terminalWait -or $Request.terminalWait.actionId -cne $gmTerminalWaitIdentity.actionId -or
        $Request.terminalWait.generation -cne $gmTerminalWaitIdentity.generation)){throw 'Fixed progress read dropped its exact original terminal wait identity.'}
    $script:requestCount++
    if($Scenario -ceq 'lost'){throw 'Connection lost; no replay.'}
    $rows=@($script:row)
    if($Scenario -ceq 'duplicate'){$rows+=@($script:row)}
    return [pscustomobject]@{matches=$true;generation='51991a122662438794e0ece790a3faba';files=$rows}
}
function Get-GmBridgeDiagnosticsSnapshot { return $null }

if($Scenario -ceq 'scoped'){
    $gmTerminalWaitIdentity=@{actionId='1bc935c29a674170a17ac395ebe74a2a';generation='51991a122662438794e0ece790a3faba'}
    $snapshot=Get-GmTerminalPayloadFileSnapshot
    if($snapshot[$script:row.path] -cne '639284700000000000:1073741825' -or $script:requestCount -ne 1){throw 'Scoped progress observation changed DATA or retried.'}
    exit 0
}
if($Scenario -ceq 'valid'){
    $watch=New-GmOutputWithoutTerminalWatchState
    if($watch.baseline[$script:row.path] -cne '639284700000000000:1073741825'){throw 'Original timestamp/length signature changed.'}
    $unchanged=Test-GmOutputWithoutTerminalSignal -ElapsedSeconds 50 -WatchState $watch -MinimumElapsedSeconds 5 -NoProgressSeconds 9
    if($unchanged.isStalled -or $unchanged.changedFileCount -ne 0){throw 'Unchanged file appeared as progress.'}
    $script:row.lastWriteUtcTicks++
    $changed=Test-GmOutputWithoutTerminalSignal -ElapsedSeconds 51 -WatchState $watch -MinimumElapsedSeconds 5 -NoProgressSeconds 9
    if($changed.isStalled -or $changed.changedFileCount -ne 1){throw 'Same-length timestamp change was not observed.'}
    $stalled=Test-GmOutputWithoutTerminalSignal -ElapsedSeconds 61 -WatchState $watch -MinimumElapsedSeconds 5 -NoProgressSeconds 9
    if(-not $stalled.isStalled -or $stalled.changedFiles[0] -cne $script:row.path -or $script:requestCount -ne 4){throw 'Original stall outcome was not retained.'}
    exit 0
}

switch($Scenario) {
    'control' {$script:row.path='game_state/control/hidden.bin'}
    'length' {$script:row.length='1073741825'}
    'temp' {$script:row.path='output/payload.tmp'}
    'escape' {$script:row.path='/other/game/output/file'}
}
$failure=$null
try {$null=Get-GmTerminalPayloadFileSnapshot} catch {$failure=$_}
if($null -eq $failure -or -not (Test-GmDaemonReadFailure $failure) -or $script:requestCount -ne 1){
    throw "Malformed or lost observation was not rejected safely: $Scenario."
}
