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
function Observe([long]$At,[bool]$Hint=$false,[bool]$PendingPathHint=$false) {
    $script:clock=$At
    Read-GmPacedIdleObservation -SessionPath 'exact session' -DeferredWait ([ref]$script:wait) -WorkHint $Hint -PendingPathHint $PendingPathHint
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
# Generic watcher hint was already spent while client was preparing.
# A single visible new pending path may reset background cadence; noisy
# repeated presence edges cannot repeatedly bypass the same streak.
$script:mode='deferred'
$expected++
Assert-Deferred (Observe 0) $expected
$expected++
Assert-Deferred (Observe 100 $true) $expected
$expected++
Assert-Deferred (Observe 150 $false $true) $expected
if (!$script:wait.pendingRiseUsed -or !$script:wait.hintUsed -or $script:wait.delay -ne 1000 -or $script:wait.due -ne 1170) {
    throw 'Fresh pending path did not request one early original observation and reset background cadence.'
}
foreach ($tick in @(151,200,1000,1169)) { Assert-Deferred (Observe $tick $true $true) $expected }
$expected++
Assert-Deferred (Observe 1170 $false $true) $expected
if (!$script:wait.pendingRiseUsed -or $script:wait.delay -ne 2000) { throw 'Repeated path hints reset an ongoing deferral.' }
$script:mode='fresh'
$expected++
$observed=Observe $script:wait.due
if (![object]::ReferenceEquals($observed,$script:fresh) -or $null -ne $script:wait -or $script:calls -ne $expected) {
    throw 'Fresh exact data after a presence hint did not clear advisory state.'
}
Write-Output "Exact deferred cadence, one early generic hint, one pending edge, cap, fresh reset and original error passed; calls=$script:calls."
