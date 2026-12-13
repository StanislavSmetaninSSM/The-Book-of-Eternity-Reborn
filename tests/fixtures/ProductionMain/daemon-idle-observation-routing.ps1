param([Management.Automation.Language.ScriptBlockAst]$DaemonAst)
$ErrorActionPreference='Stop'
foreach ($name in @('Process-Turn','Update-DaemonHeartbeat')) {
    $node=$DaemonAst.Find({param($x) $x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq $name},$true)
    . ([scriptblock]::Create($node.Extent.Text))
}
$script:validations=0; $script:opens=0; $script:entered=0; $script:statusCalls=0
$script:LinuxDaemonGuard=[pscustomobject]@{}
$script:LinuxDaemonGuard | Add-Member -MemberType ScriptMethod Validate -Value { $script:validations++ }
$one='51991a122662438794e0ece790a3faba'
$two='1bc935c29a674170a17ac395ebe74a2a'
$script:ObservedTerminalGeneration=$one
$script:ObservedTerminalRequestKeys=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
[void]$script:ObservedTerminalRequestKeys.Add('world|volatile-only|2')
$GameSessionPath='/owned/game/game_session'
$path="$GameSessionPath/input/turn_request.json"
function Invoke-GmParticipatingConsumer {
    param($SessionPath,$Body,[switch]$IdleHeartbeat)
    if (!$IdleHeartbeat -or $SessionPath -cne $GameSessionPath) { throw 'Fresh original admission was not used.' }
    $script:opens++
    & $Body
}
function Process-TurnCore {
    param($RequestPath)
    if ($RequestPath -cne $path) { throw 'Wrong candidate path.' }
    $script:entered++
}
function Write-DaemonStatus {
    param($Status,$Reason,$IdleGeneration)
    if ($Status -cne 'running' -or $IdleGeneration -cne $one) { throw 'Wrong status or missing original observed generation.' }
    $script:statusCalls++
    return -not $script:deferWrite
}
function Test-GmDaemonPath { throw 'A shared idle observation must not take another presence snapshot.' }

$deferred=[pscustomobject]@{deferred=$true}
$empty=[pscustomobject]@{deferred=$false;generation=$one;hasPending=$false;turnKey=$null;statusExists=$true}
$duplicate=[pscustomobject]@{deferred=$false;generation=$one;hasPending=$true;turnKey='world|volatile-only|2';statusExists=$true}
foreach ($skip in @($deferred,$empty,$duplicate)) { Process-Turn $path $skip }
if ($script:validations -ne 3 -or $script:opens -ne 0 -or $script:entered -ne 0) {
    throw 'Deferred, absent or same-generation volatile duplicate opened a new turn scope.'
}
$duplicate.generation=$two
Process-Turn $path $duplicate
$duplicate.generation=$one; $duplicate.turnKey='world|new-key|2'
Process-Turn $path $duplicate
$duplicate.turnKey=$null
Process-Turn $path $duplicate
if ($script:validations -ne 6 -or $script:opens -ne 3 -or $script:entered -ne 3) {
    throw 'New generation, new request or uncertain key bypassed the original turn checks.'
}

$script:DaemonLastHeartbeatUtc=[DateTime]::UtcNow.AddMinutes(-1)
$before=$script:DaemonLastHeartbeatUtc
Update-DaemonHeartbeat -IdleObservation $deferred
if ($script:statusCalls -ne 0 -or $script:DaemonLastHeartbeatUtc -ne $before) {
    throw 'A deferred heartbeat looked normal.'
}
$script:deferWrite=$true
Update-DaemonHeartbeat -IdleObservation $empty
if ($script:statusCalls -ne 1 -or $script:DaemonLastHeartbeatUtc -ne $before) {
    throw 'An uncommitted status refresh advanced its heartbeat clock.'
}
$script:deferWrite=$false
Update-DaemonHeartbeat -IdleObservation $empty
Update-DaemonHeartbeat -IdleObservation $empty
if ($script:statusCalls -ne 2 -or $script:DaemonLastHeartbeatUtc -le $before -or $script:opens -ne 3) {
    throw 'Existing heartbeat scheduling changed or presence was re-read.'
}
