param([string]$RepoRoot)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
# The full native preparing/staged test exercises the actual helper. This
# deterministic policy test only controls the clock and typed helper result.
$script:clock=0L
$script:calls=0
$script:mode='deferred'
$script:failure=[IO.IOException]::new('original idle helper failure')
$script:fresh=[pscustomobject]@{deferred=$false;generation='fresh';hasPending=$true;turnKey='exact'}
function Get-GmContentionClockMilliseconds { return $script:clock }
function Read-GmIdleObservation {
    param([string]$SessionPath)
    if ($SessionPath -cne 'exact session') { throw 'Wrong original session.' }
    $script:calls++
    $script:clock+=20
    if ($script:mode -ceq 'failure') { throw $script:failure }
    if ($script:mode -ceq 'fresh') { return $script:fresh }
    return [pscustomobject]@{deferred=$true}
}
$script:wait=$null
function Observe([long]$At,[bool]$Hint=$false) {
    $script:clock=$At
    Read-GmPacedIdleObservation -SessionPath 'exact session' -DeferredWait ([ref]$script:wait) -WorkHint $Hint
}
function Assert-Deferred($value,[int]$ExpectedCalls) {
    if (!$value.deferred -or @($value.PSObject.Properties).Count -ne 1 -or $script:calls -ne $ExpectedCalls) {
        throw "Not an exact typed deferral, actual helper calls $script:calls expected $ExpectedCalls."
    }
}
Assert-Deferred (Observe 0) 1
if ($script:wait.delay -ne 1000 -or $script:wait.due -ne 1020) { throw 'Clock is not taken after the real helper returns.' }
Assert-Deferred (Observe 100) 1
Assert-Deferred (Observe 101 $true) 2
if (!$script:wait.hintUsed -or $script:wait.delay -ne 2000 -or $script:wait.due -ne 2121) { throw 'Early hint did not advance the same deferred streak.' }
foreach ($tick in @(102,500,1000,2120)) { Assert-Deferred (Observe $tick $true) 2 }
$expected=2
foreach($delay in @(4000L,8000L,16000L,32000L,60000L,60000L)){
    $due=$script:wait.due
    $expected++
    Assert-Deferred (Observe $due) $expected
    if ($script:wait.delay -ne $delay -or $script:wait.due -ne ($due+20+$delay) -or !$script:wait.hintUsed) {
        throw "Wrong progressive deferred schedule: $($script:wait.delay), expected $delay."
    }
    Assert-Deferred (Observe ($script:wait.due-1) $true) $expected
}
$script:mode='fresh'
$expected++
$observed=Observe $script:wait.due
if (![object]::ReferenceEquals($observed,$script:fresh) -or $null -ne $script:wait -or $script:calls -ne $expected) {
    throw 'Fresh successful data must clear wait and be returned unchanged.'
}
# A fresh stream is never cached, and a real failure must remain the original.
$script:mode='deferred'
$expected++
Assert-Deferred (Observe 1000000) $expected
if ($script:wait.delay -ne 1000 -or $script:wait.hintUsed) { throw 'Fresh sequence did not reset.' }
$script:mode='failure'
$expected++
$caught=$null
try { [void](Observe $script:wait.due) } catch { $caught=$_.Exception }
if (![object]::ReferenceEquals($caught,$script:failure) -or $null -ne $script:wait -or $script:calls -ne $expected) {
    throw 'Original error was swallowed, replaced, replayed or old wait retained.'
}
Write-Output "Exact deferred cadence, one early hint, cap, fresh reset and original error passed; calls=$script:calls."
