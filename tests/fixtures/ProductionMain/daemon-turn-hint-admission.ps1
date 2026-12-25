param(
    [string]$RepoRoot,
    [ValidateSet('busy','lost','body-failure','normal','unguarded','guard-refused')]
    [string]$Scenario,
    [Management.Automation.Language.ScriptBlockAst]$DaemonAst
)
$ErrorActionPreference = 'Stop'
if (!$DaemonAst) {
    $tokens = $null; $parseErrors = $null
    $DaemonAst = [Management.Automation.Language.Parser]::ParseFile(
        (Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'),
        [ref]$tokens, [ref]$parseErrors)
    if ($parseErrors.Count) { throw $parseErrors[0] }
}
$node = $DaemonAst.Find({ param($x)
    $x -is [Management.Automation.Language.FunctionDefinitionAst] -and $x.Name -ceq 'Process-Turn'
}, $true)
. ([scriptblock]::Create($node.Extent.Text))

$GameSessionPath = '/owned/game/game_session'
$request = "$GameSessionPath/input/turn_request.json"
$script:counts = @{ Validate = 0; Open = 0; Body = 0 }
$script:LinuxDaemonGuard = if ($Scenario -ceq 'unguarded') { $null } else {
    $guard = [pscustomobject]@{}
    $guard | Add-Member -MemberType ScriptMethod -Name Validate -Value {
        $script:counts.Validate++
        if ($Scenario -ceq 'guard-refused') { throw 'Guard refused.' }
    }
    $guard
}

function New-DeferredError([string]$Message) {
    $errorValue = [IO.IOException]::new($Message)
    $errorValue.Data['GmIdleHeartbeatDeferred'] = $true
    return $errorValue
}
function Invoke-GmParticipatingConsumer {
    param($SessionPath, $Body, [switch]$IdleHeartbeat)
    if ($SessionPath -cne $GameSessionPath) { throw 'Wrong game session.' }
    $script:counts.Open++
    if ($IdleHeartbeat.IsPresent -ne ($Scenario -cne 'unguarded')) { throw 'Wrong bootstrap admission.' }
    if ($Scenario -ceq 'busy') { throw (New-DeferredError 'Original no-effect bootstrap cancellation.') }
    if ($Scenario -ceq 'lost') { throw 'Original bootstrap outcome unconfirmed.' }
    & $Body
}
function Process-TurnCore {
    param([string]$RequestPath)
    $script:counts.Body++
    if ($RequestPath -cne $request) { throw 'Wrong original turn path.' }
    if ($Scenario -ceq 'body-failure') { throw (New-DeferredError 'Failure after observation began.') }
}
$failure = $null
try { Process-Turn -RequestPath $request } catch {
    $failure = $_.Exception.Message
    if ($Scenario -ceq 'guard-refused' -and $_.Exception.InnerException) {
        $failure = $_.Exception.InnerException.Message
    }
}
$expectedFailure = switch ($Scenario) {
    'lost' { 'Original bootstrap outcome unconfirmed.' }
    'body-failure' { 'Failure after observation began.' }
    'guard-refused' { 'Guard refused.' }
}
$expectedBody = if ($Scenario -cin @('normal','unguarded','body-failure')) { 1 } else { 0 }
$expectedOpen = if ($Scenario -ceq 'guard-refused') { 0 } else { 1 }
$expectedGuard = if ($Scenario -ceq 'unguarded') { 0 } else { 1 }
if ($failure -cne $expectedFailure -or $script:counts.Body -ne $expectedBody -or
    $script:counts.Open -ne $expectedOpen -or $script:counts.Validate -ne $expectedGuard) {
    throw "Unexpected outcome for ${Scenario}: failure='$failure', open=$($script:counts.Open), body=$($script:counts.Body), guard=$($script:counts.Validate)."
}
