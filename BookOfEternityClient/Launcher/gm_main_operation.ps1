# Shared by launcher and daemon in the same PowerShell process. This helper owns
# no canonical file handles. The original C# operation is the sole writer.
$global:BoeMainOperationCodeRoot = Split-Path $PSScriptRoot -Parent

# Shared read-only acquisition for PowerShell callers. Match the C#/Python
# OrdinaryContentionWait policy; the old desktop shell cannot load .NET 8.
# Only the actual constructor may classify sharing. No read body, command,
# owner admission, or publication is replayed here. Missing remains distinct.
function Get-GmNextContentionDelayMilliseconds {
    param([long]$Previous)
    if ($Previous -lt 1000) { return 1000L }
    return [Math]::Min(60000L,$Previous*2)
}
function Get-GmContentionClockMilliseconds {
    return [long]([Diagnostics.Stopwatch]::GetTimestamp()*1000.0/[Diagnostics.Stopwatch]::Frequency)
}
# A wait is advisory and scoped only to the exact original idle hint.
# Neither the hint nor this record authorizes the next participant.
function Test-GmSameContentionOwner {
    param($Wait,$Idle)
    if (!$Wait -or !$Idle -or $Wait.turnKey -cne $Idle.turnKey -or $Wait.generation -cne $Idle.generation) { return $false }
    foreach($key in @('rootKey','runId','epoch','hostInstanceId','backend','bootId','generationId')){
        if($Wait.ownerIdentity.$key -cne $Idle.ownerIdentity.$key){return $false}
    }
    return $true
}
function Open-GmOrdinaryReadFile {
    param([string]$Path,[IO.FileShare]$Sharing,[switch]$DeferSharing)
    $delay=1000
    while ($true) {
        try {
            return [IO.File]::Open($Path,[IO.FileMode]::Open,[IO.FileAccess]::Read,$Sharing)
        }
        catch {
            $failure=$_.Exception
            if ($failure -is [Management.Automation.MethodInvocationException]) { $failure=$failure.InnerException }
            if ($failure -is [IO.FileNotFoundException] -or $failure -is [IO.DirectoryNotFoundException]) { return $null }
            $busy=$false
            if ($failure -is [IO.IOException]) {
                if ($PSVersionTable.PSEdition -eq 'Core' -and $IsLinux) { $busy=$failure.HResult -eq 11 }
                elseif ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) { $busy=($failure.HResult -band 0xffff) -in @(32,33) }
            }
            if (-not $busy) { throw }
            if ($DeferSharing) {
                $deferred=[IO.IOException]::new('Original ordinary read is busy before opening a file.', $failure)
                $deferred.Data['BoeOrdinaryReadSharingBeforeOpen']=$true
                throw $deferred
            }
        }
        # Do not charge the later IPC response budget. Start-Sleep is
        # interruptible; each invocation owns one independent schedule.
        Start-Sleep -Milliseconds $delay
        $delay=Get-GmNextContentionDelayMilliseconds $delay
    }
}

# Diagnostics are stderr-only observations, not authority or a reconnect mechanism.
$script:BoeOperationDiagnosticNonce=$env:BOE_MAIN_STOP_DIAGNOSTIC_NONCE
function Write-GmOperationDiagnostic {
    param([string]$Stage,$ErrorRecord=$null,$Context=$null)
    try {
        $nonce=$script:BoeOperationDiagnosticNonce;$parsed=[guid]::Empty
        if(-not [guid]::TryParseExact($nonce,'N',[ref]$parsed) -or $nonce -cne $env:BOE_MAIN_STOP_DIAGNOSTIC_NONCE){return}
        $data=[ordered]@{nonce=$nonce;stage=$Stage;processId=$PID;observedAtUtc=[DateTime]::UtcNow.ToString('O');consistency='Non-atomic observations of original caller context'}
        if($null -ne $Context){
            foreach($name in @('originalClose','terminalClose','sequence','lastAction','closed','lost','closeObserved','exitCode','diagnostic','cancellationCleanupFailures','cancellationReadCleanup','requestSHA256','turnIdentity','requestAdmitted','consumerReturned','terminalHandoff','observedTurnKey','daemonGuardOwnerId','helperExitCode','replyReadJoined','stderrReadJoined','publicationUncertain','handledError','errorCountBefore','errorCountAfter')){
                if($null -ne $Context.PSObject.Properties[$name]){$data[$name]=$Context.$name}
            }
        }
        if($null -ne $ErrorRecord){
            $data.exception=$ErrorRecord.Exception.ToString();$data.scriptStackTrace=$ErrorRecord.ScriptStackTrace
            foreach($key in @('OriginalOperationClose','OriginalOperationCloseObserved','OriginalOperationTransportLost','EstablishedOperationOutcome')){
                if($ErrorRecord.Exception.Data.Contains($key)){$data[$key]=$ErrorRecord.Exception.Data[$key]}
            }
        }
        [Console]::Error.WriteLine('BOE_MAIN_OPERATION_PS '+($data|ConvertTo-Json -Depth 20 -Compress))
    }catch { } # A diagnostic failure never replaces the original ErrorRecord.
}
function Get-GmOperationFailureKind {
    param([string]$Raw)
    $found=@()
    foreach($line in ($Raw -split '\r?\n')) {
        if($line -match '^Original participating operation refused or continuation unconfirmed \(([A-Za-z0-9]+; (original-connection|local-admission|read-record|read-endpoint); (Validate|AcquireAsync|EnsureMainBeforeRecovery|Read|ReadBounded|unspecified))\)\.\s*$'){$found += $Matches[1]}
    }
    if($found.Count -eq 1){return $found[0]}
    return 'Unspecified'
}

function Test-GmPreAdmissionWaitProgress {
    param($Reply)
    return ($Reply -is [pscustomobject] -and @($Reply.PSObject.Properties).Count -eq 2 -and
        $Reply.state -is [string] -and $Reply.state -ceq 'pre-admission-wait' -and
        ($Reply.sequence -is [int] -or $Reply.sequence -is [long]) -and $Reply.sequence -eq 0)
}

function Test-GmCurrentGenerationWaitProgress {
    param($Reply)
    return ($Reply -is [pscustomobject] -and @($Reply.PSObject.Properties).Count -eq 2 -and
        $Reply.state -is [string] -and $Reply.state -ceq 'current-generation-wait' -and
        ($Reply.sequence -is [int] -or $Reply.sequence -is [long]) -and $Reply.sequence -eq 0)
}

function Read-GmOperationReply {
    param($Context)
    while ($true) {
        $read = $Context.process.StandardOutput.ReadLineAsync(); $Context.pendingRead=$read
        # An idle observation is a fixed, read-only original operation. A
        # slow but still running helper is not a lost reply; wait on the SAME
        # pending read, never launch another helper or repeat admission.
        # Keep the quiet failure policy for effectful/Ready/close callers.
        $idleOriginal = $Context.sequence -eq 0 -and $Context.PSObject.Properties['lastAction'] -and $Context.lastAction -ceq 'idle-observe'
        $delay = if($idleOriginal){1000L}else{10000L}
        while (-not $read.Wait([int]$delay)) {
            if($idleOriginal -and $read.IsCompleted){break}
            if($idleOriginal -and !$Context.process.HasExited){
                Write-GmOperationDiagnostic 'idle-original-reply-pending' $null $Context
                $delay=Get-GmNextContentionDelayMilliseconds $delay
                continue
            }
            $Context.lost = $true
            # Optional observation metadata must never replace the transport failure.
            try {
                if($Context.sequence -eq 0 -and $Context.PSObject.Properties['lastAction'] -and $Context.lastAction -ceq 'helper-ready'){
                    $Context | Add-Member -NotePropertyName readyTimedOut -NotePropertyValue $true -Force -ErrorAction Stop
                }
            } catch { }
            Write-GmOperationDiagnostic 'reply-timeout' $null $Context; throw 'Original operation reply unavailable; no replay.' }
        $line = $read.Result
        if ($null -eq $line -or [Text.Encoding]::UTF8.GetByteCount($line) -gt 65536) { $Context.lost = $true; throw 'Original operation connection lost; no replay.' }
        if ($Context.sequence -eq 0 -and $Context.lastAction -ceq 'helper-ready' -and
            [string]::Equals($line, '{"ok":false,"state":"browser-phase-deferred","sequence":0}', [StringComparison]::Ordinal)) {
            $Context.browserPhaseDeferredFrame = $true
        }
        $reply=$line | ConvertFrom-Json -ErrorAction Stop
        if ((Test-GmPreAdmissionWaitProgress $reply) -and $Context.sequence -eq 0 -and
            $Context.PSObject.Properties['lastAction'] -and $Context.lastAction -cin @('helper-ready','idle-observe')) { continue }
        if ((Test-GmCurrentGenerationWaitProgress $reply) -and $Context.sequence -eq 0 -and
            $Context.PSObject.Properties['lastAction'] -and $Context.lastAction -cin @('helper-ready','idle-observe')) {
            Write-GmOperationDiagnostic $(if($Context.lastAction -ceq 'idle-observe'){'idle-original-record-wait'}else{'current-generation-wait'}) $null $Context
            continue
        }
        return $reply
    }
}

function Test-GmIdleHeartbeatDeferredReceipt {
    param($Reply,[string]$Root)
    if($null -eq $Reply -or @($Reply.PSObject.Properties).Count -ne 5 -or
        $Reply.ok -isnot [bool] -or $Reply.ok -or $Reply.state -cne 'idle-deferred' -or
        ($Reply.sequence -isnot [long] -and $Reply.sequence -isnot [int]) -or $Reply.sequence -ne 0 -or
        $Reply.closeObserved -isnot [bool] -or -not $Reply.closeObserved){return $false}
    return Test-GmIdleOriginalClose -Close $Reply.terminalClose -Root $Root -Outcome 2
}

function Test-GmIdleOriginalClose {
    param($Close,[string]$Root,[int]$Outcome)
    if($null -eq $Close -or $Close.closingFailed -isnot [bool] -or $Close.closingFailed -or
        ($Close.outcome -isnot [long] -and $Close.outcome -isnot [int]) -or $Close.outcome -ne $Outcome){return $false}
    foreach($name in @('pinId','closeId','operationId')){
        $id=[guid]::Empty
        if($close.$name -isnot [string] -or -not [guid]::TryParseExact($close.$name,'N',[ref]$id)){return $false}
    }
    $identity=$close.identity
    if($null -eq $identity -or $identity.rootKey -isnot [string] -or $identity.rootKey -cne $Root -or
        ($identity.epoch -isnot [long] -and $identity.epoch -isnot [int]) -or $identity.epoch -lt 1 -or
        ($identity.backend -isnot [long] -and $identity.backend -isnot [int]) -or $identity.backend -ne 2 -or
        $identity.bootId -isnot [string] -or [string]::IsNullOrWhiteSpace($identity.bootId)){return $false}
    foreach($name in @('runId','generationId','hostInstanceId')){
        $id=[guid]::Empty
        if($identity.$name -isnot [string] -or -not [guid]::TryParseExact($identity.$name,'N',[ref]$id)){return $false}
    }
    return $true
}

# A typed temporary owner refusal may be deferred only after the exact
# original participant has positively closed. Never use this for an
# uncertain/committed publication or to replay a command body.
function Test-GmClosedOriginalDeferral {
    param($FailureData,$Original,[string]$SessionPath,[int]$Outcome=1)
    $close=$FailureData['OriginalOperationClose']
    $root=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($SessionPath).TrimEnd([IO.Path]::DirectorySeparatorChar))
    if (!$Original -or !$close -or
        $FailureData['OriginalOperationCloseObserved'] -ne $true -or
        $FailureData['OriginalOperationTransportLost'] -ne $false -or
        $null -ne $FailureData['MainOperationCloseFailure'] -or
        $FailureData['EstablishedOperationOutcome'] -ne $Outcome -or
        !(Test-GmIdleOriginalClose -Close $close -Root $root -Outcome $Outcome) -or
        $close.pinId -cne $Original.pinId -or $close.operationId -cne $Original.operationId -or $close.closeId -cne $Original.closeId) {return $false}
    foreach($key in @('rootKey','runId','epoch','hostInstanceId','backend','bootId','generationId')){
        if($close.identity.$key -cne $Original.identity.$key){return $false}
    }
    return $true
}

function Get-GmParticipatingAssembly {
    $candidates = @(Join-Path $global:BoeMainOperationCodeRoot 'BookOfEternityClient.dll') + @(@('Debug','Release') | ForEach-Object { Join-Path $global:BoeMainOperationCodeRoot "bin/$_/net8.0/BookOfEternityClient.dll" })
    $assembly = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $assembly) { throw 'Built participating client is unavailable.' }
    return $assembly
}

function Read-GmOriginalMainStopIdentity {
    param([string]$Root)
    # A local read-only helper, not an IPC command. The existing compiled
    # identity witness observes the actual original sharing and preserves it.
    # Stream only typed progress and one final frame; native invocation also
    # works from Windows PowerShell without ProcessStartInfo.ArgumentList.
    $frames=@(& dotnet (Get-GmParticipatingAssembly) '--gm-main-operation' '--root' $Root '--stop-expectation' | ForEach-Object {
        $value=$_ | ConvertFrom-Json -ErrorAction Stop
        if(Test-GmPreAdmissionWaitProgress $value){
            Write-GmOperationDiagnostic 'stop-expectation-original-wait' $null $null
        }else{$value}
    })
    if($LASTEXITCODE -ne 0 -or $frames.Count -ne 1 -or $frames[0].ok -ne $true -or
        $frames[0].state -cne 'original-stop-expectation' -or $frames[0].sequence -ne 0 -or !$frames[0].identity){
        throw 'Original main record unavailable.'
    }
    return $frames[0].identity
}

function Read-GmIdleObservation {
    param([string]$SessionPath)
    if ($global:BoeMainOperationContext) { throw 'Idle observation requires its own original scope.' }
    $session=[IO.Path]::GetFullPath($SessionPath).TrimEnd([IO.Path]::DirectorySeparatorChar)
    if ([IO.Path]::GetFileName($session) -cne 'game_session') { throw 'An explicit game_session root is required.' }
    $root=[IO.Path]::GetDirectoryName($session)
    $start=[Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.UseShellExecute=$false
    $start.RedirectStandardInput=$true; $start.RedirectStandardOutput=$true; $start.RedirectStandardError=$true
    foreach ($arg in @((Get-GmParticipatingAssembly),'--gm-main-operation','--root',$root,'--idle-observe')) {
        [void]$start.ArgumentList.Add($arg)
    }
    $process=[Diagnostics.Process]::Start($start)
    $context=[pscustomobject]@{process=$process;errorRead=$process.StandardError.ReadToEndAsync();pendingRead=$null;
        sequence=0L;lastAction='idle-observe';disposed=$false;lost=$false}
    $replyFailure=$null
    try { $reply=Read-GmOperationReply $context }
    catch { $replyFailure=$_ }
    finally { Dispose-GmOperationTransport $context }
    if ($replyFailure) {
        Write-GmOperationDiagnostic 'idle-observation-reply-failure' $replyFailure $context
        throw $replyFailure
    }

    if ($context.exitCode -eq 0 -and $reply.ok -is [bool] -and $reply.ok -and
        $reply.state -ceq 'idle-deferred-before-admission' -and @($reply.PSObject.Properties).Count -eq 2) {
        Write-GmOperationDiagnostic 'idle-observation-deferred-before-main' $null $context
        return [pscustomobject]@{deferred=$true}
    }

    if ($context.exitCode -ne 0 -or $reply.ok -isnot [bool] -or !$reply.ok -or
        $reply.completionKind -cne 'original-main' -or $reply.localScopeCompleted -isnot [bool] -or
        $reply.localScopeCompleted -or $reply.closeObserved -isnot [bool] -or !$reply.closeObserved) {
        throw 'Original idle observation did not close with confirmation.'
    }

    if ($reply.state -ceq 'idle-deferred') {
        if ($null -ne $reply.observation -or !(Test-GmIdleOriginalClose $reply.terminalClose $root 2)) {
            throw 'Invalid deferred idle observation.'
        }
        Write-GmOperationDiagnostic 'idle-observation-deferred-after-main' $null $context
        return [pscustomobject]@{deferred=$true}
    }

    $data=$reply.observation
    if ($reply.state -cne 'idle-observed' -or !(Test-GmIdleOriginalClose $reply.terminalClose $root 0) -or
        $data.generation -cne $reply.terminalClose.identity.generationId -or
        $data.hasPending -isnot [bool] -or $data.statusExists -isnot [bool] -or
        ($null -ne $data.turnKey -and (!$data.hasPending -or $data.turnKey -isnot [string] -or
            $data.turnKey -cnotmatch '^[^|]+\|[^|]+\|[1-9][0-9]*$'))) {
        throw 'Invalid original idle observation.'
    }
    Write-GmOperationDiagnostic $(if($data.hasPending){'idle-observation-pending'}else{'idle-observation-empty'}) $null $context
    # This immutable original identity is an observation, not an admission.
    # A later selected pending turn must authenticate its own new scope.
    return [pscustomobject]@{deferred=$false;generation=$data.generation;hasPending=$data.hasPending;
        turnKey=$data.turnKey;statusExists=$data.statusExists;ownerIdentity=$reply.terminalClose.identity}
}


# Advisory cadence for the serial daemon's repeated typed idle deferrals.
# This does not hold an admission, infer an owner, or cache a successful
# observation. Other daemon work and the ordinary polling/stop loop continue.
function Read-GmPacedIdleObservation {
    param([string]$SessionPath,[ref]$DeferredWait,[bool]$WorkHint=$false,[bool]$PendingPathHint=$false)
    $prior=$DeferredWait.Value
    $hintUsed=$null -ne $prior -and $prior.hintUsed
    $pendingRiseUsed=$null -ne $prior -and $prior.pendingRiseUsed
    # A new visible request is only a scheduling hint, not a selection.
    # A latch prevents transient absence/replacement from repeatedly
    # resetting the same deferred streak.
    $newPendingHint=$PendingPathHint -and !$pendingRiseUsed
    if($newPendingHint){$pendingRiseUsed=$true}
    if (!$newPendingHint -and $null -ne $prior -and (Get-GmContentionClockMilliseconds) -lt $prior.due) {
        # The watcher coalesces several sources. At most one hint can request
        # a fresh early observation in a continuous deferred streak; repeated
        # or unrelated notifications cannot turn it back into a busy loop.
        if (!$WorkHint -or $hintUsed) { return [pscustomobject]@{deferred=$true} }
        $hintUsed=$true
    }
    try {
        $observation=Read-GmIdleObservation -SessionPath $SessionPath
        if ($null -eq $observation -or $observation.deferred -isnot [bool]) {
            throw 'Original idle observation could not establish a typed result.'
        }
        if ($observation.deferred) {
            $previous=if($null -ne $prior -and !$newPendingHint){$prior.delay}else{0L}
            $delay=Get-GmNextContentionDelayMilliseconds $previous
            $DeferredWait.Value=[pscustomobject]@{delay=$delay;due=((Get-GmContentionClockMilliseconds)+$delay);hintUsed=$hintUsed;pendingRiseUsed=$pendingRiseUsed}
        } else { $DeferredWait.Value=$null }
        return $observation
    } catch {
        # Do not classify or hide a real original helper failure as a deferral,
        # and never retain an old advisory state across that failure.
        $DeferredWait.Value=$null
        throw
    }
}

function Open-GmParticipatingOperation {
    param([string]$SessionPath,[switch]$IdleHeartbeat,[switch]$LegacyReadiness,[switch]$RepairWait)
    $session = [IO.Path]::GetFullPath($SessionPath).TrimEnd([IO.Path]::DirectorySeparatorChar)
    if ([IO.Path]::GetFileName($session) -cne 'game_session') { throw 'An explicit game_session root is required.' }
    $root = [IO.Path]::GetDirectoryName($session)
    if (-not [IO.Directory]::Exists($root)) { throw 'Participating root must already exist.' }
    $assembly = Get-GmParticipatingAssembly
    $start = [Diagnostics.ProcessStartInfo]::new('dotnet')
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true; $start.RedirectStandardOutput = $true; $start.RedirectStandardError = $true
    foreach ($arg in @($assembly,'--gm-main-operation','--root',$root)) { [void]$start.ArgumentList.Add($arg) }
    if($IdleHeartbeat){[void]$start.ArgumentList.Add('--idle-heartbeat')}
    elseif($RepairWait){[void]$start.ArgumentList.Add('--repair-wait')}
    elseif(!$LegacyReadiness){[void]$start.ArgumentList.Add('--ready-wait')}
    $process = [Diagnostics.Process]::Start($start)
    $context = [pscustomobject]@{ process=$process; errorRead=$process.StandardError.ReadToEndAsync(); session=$session; sequence=0L; lastAction='helper-ready'; browserPhaseDeferredFrame=$false; closed=$false; lost=$false; disposed=$false; pendingRead=$null; originalClose=$null; closeObserved=$false; closeOutcome=0; terminalClose=$null; lastCommandReply=$null; publicationUncertain=$false; uncertainCommandReply=$null; localScopeCompleted=$false }
    $browserPhaseDeferred = $false
    try {
        $ready = Read-GmOperationReply $context
        if ($context.browserPhaseDeferredFrame) {
            $browserPhaseDeferred = $true
            throw 'Original browser phase deferred before any participating command.'
        }
        if($IdleHeartbeat -and (Test-GmIdleHeartbeatDeferredReceipt $ready $root)){
            $context.terminalClose=$ready.terminalClose
            $context.closeObserved=$true
            $context.closed=$true
            Dispose-GmOperationTransport $context
            if($context.exitCode -ne 0){throw 'Idle heartbeat helper exit was not confirmed.'}
            Write-GmOperationDiagnostic 'idle-heartbeat-deferred' $null $context
            $failure=[IO.IOException]::new('Idle heartbeat deferred: original canonical lock was busy before Ready.')
            $failure.Data['GmIdleHeartbeatDeferred']=$true
            throw $failure
        }
        if (-not $ready.ok -or $ready.state -cne 'active' -or $ready.sequence -ne 0) { throw 'Participating admission refused.' }
        $context.originalClose=$ready.originalClose
        return $context
    } catch {
        $originalOpenFailure=$_
        if($context.disposed -and $_.Exception.Data['GmIdleHeartbeatDeferred'] -eq $true){throw}
        Write-GmOperationDiagnostic 'helper-open-failure-before-dispose' $originalOpenFailure $context
        if($context.PSObject.Properties['readyTimedOut'] -and $context.readyTimedOut){Stop-GmTimedOutReadiness $context}
        if($context.PSObject.Properties['readinessCleanupClock']){
            try {Dispose-GmOperationTransport $context}catch {Write-GmOperationDiagnostic 'readiness-cancel-dispose-failure' $_ $context}
        }else {Dispose-GmOperationTransport $context}
        $code=$context.exitCode
        $diagnostic=$context.diagnostic
        Write-GmOperationDiagnostic 'helper-open-completion-after-dispose' $originalOpenFailure $context
        if ($browserPhaseDeferred -and $code -eq 0) {
            $failure = [IO.IOException]::new('Original browser phase deferred before any participating command.')
            $failure.Data['GmBrowserPhaseDeferredBeforeCommand'] = $true
            throw $failure
        }
        $kind=Get-GmOperationFailureKind $diagnostic
        throw "Original participating admission unavailable (helper exit $code, $kind)."
    }
}

function Test-GmBrowserPhaseDeferral {
    param($Failure)
    $current=if($Failure -is [Management.Automation.ErrorRecord]){$Failure.Exception}else{$Failure}
    while ($current) {
        if ($current.Data['GmBrowserPhaseDeferredBeforeCommand'] -is [bool] -and $current.Data['GmBrowserPhaseDeferredBeforeCommand']) { return $true }
        $current=$current.InnerException
    }
    return $false
}

function Send-GmOperationCommand {
    param($Context,[hashtable]$Command,$ExpectedTerminalWait=$null)
    if ($Context.closed -or $Context.lost) { throw 'Original operation is closed or lost; no reconnect.' }
    if ($Context.publicationUncertain -and $Command.action -cne 'close') { throw 'Original command publication is uncertain; later mutation refused before admission.' }
    # Shared callers may omit or reject this optional diagnostic slot.
    try { $Context.lastAction=$Command.action } catch { }
    $nextSequence = $Context.sequence + 1
    $Command.sequence = $nextSequence
    # Ordinary original mutations and the explicit immutable close negotiate
    # evidence-based wait progress for their exact command.
    $allowSharingProgress = $Command.action -cin @('write','append','delete','directory','close','daemon-request-end')
    if($allowSharingProgress){$Command.contentionProgress=$true}
    $frame = $Command | ConvertTo-Json -Depth 8 -Compress
    if ([Text.Encoding]::UTF8.GetByteCount($frame) -gt 4194304) { throw 'Participating control frame exceeds its bound.' }
    try {
        $Context.sequence = $nextSequence
        $Context.process.StandardInput.WriteLine($frame); $Context.process.StandardInput.Flush()
        $allowDigestProgress = $Command.action -ceq 'daemon-request-end' -and $Command.digestProgress -is [bool] -and $Command.digestProgress
        $digestBytes = 0L
        do {
            $reply = Read-GmOperationReply $Context
            if ($reply.sequence -ne $Context.sequence) { throw 'Original operation response identity mismatch.' }
            if($reply.state -ceq 'command-sharing-wait') {
                if(!$allowSharingProgress -or @($reply.PSObject.Properties).Count -ne 3 -or
                    ($reply.sequence -isnot [int] -and $reply.sequence -isnot [long]) -or
                    $reply.action -isnot [string] -or $reply.action -cne $Command.action) {
                    throw 'Invalid original command sharing progress.'
                }
                $progress=$true
                continue
            }
            $progress = $null -ne $reply.PSObject.Properties['digestBytes']
            if ($progress) {
                if (!$allowDigestProgress -or
                    @($reply.PSObject.Properties).Count -ne 3 -or
                    $reply.sequence -isnot [long] -or
                    $reply.transfer -isnot [string] -or $reply.transfer -cne $Command.transfer -or
                    $reply.digestBytes -isnot [long] -or $reply.digestBytes -le $digestBytes) {
                    throw 'Invalid original daemon digest progress.'
                }
                $digestBytes = $reply.digestBytes
            }
        } while ($progress)
    } catch { $Context.lost=$true; throw }
    # A valid negative reply is a command result, not transport loss. Preserve
    # its first actual unknown decision even if a surrounding body catches it.
    $Context.lastCommandReply=$reply
    if($reply.publicationDisposition -ceq 'Uncertain') {
        $Context.publicationUncertain=$true
        if(-not $Context.uncertainCommandReply){$Context.uncertainCommandReply=$reply}
    }
    if($Command.action -ceq 'close') {
        Set-GmOperationCloseReceipt $Context $reply
    }
    if (-not $reply.ok) {
        if($reply.daemonReadRefused -eq $true){
            $failure=New-GmDaemonReadFailure 'Original admitted daemon read refused.' $null
            $owner=$reply.initialOwnerContention
            if($Command.action -ceq 'daemon-request-end' -and !$ExpectedTerminalWait -and !$Context.publicationUncertain -and
                $null -eq $reply.publicationDisposition -and $reply.blockedByPriorUncertainty -is [bool] -and
                !$reply.blockedByPriorUncertainty -and $null -ne $Context.originalClose -and
                $owner -is [pscustomobject] -and @($owner.PSObject.Properties).Count -eq 4 -and
                $owner.memberPath -is [string] -and $owner.memberPath -ceq 'input/turn_request.json' -and
                $owner.phase -is [string] -and $owner.phase -cin @('preparing','terminalProcessing') -and
                $owner.actionId -is [string] -and $owner.actionId -cmatch '^[0-9a-f]{32}$' -and
                $owner.generation -is [string] -and $owner.generation -cmatch '^[0-9a-f]{32}$' -and
                $owner.generation -ceq $Context.originalClose.identity.generationId) {
                $failure.Data['GmInitialOwnerContention']=$owner
            }
            $handoff=$reply.terminalProcessingHandoff
            if($Command.action -ceq 'daemon-request-end' -and !$Context.publicationUncertain -and
                $null -eq $reply.publicationDisposition -and $reply.blockedByPriorUncertainty -is [bool] -and
                !$reply.blockedByPriorUncertainty -and $null -ne $Context.originalClose -and
                $handoff -is [pscustomobject] -and @($handoff.PSObject.Properties).Count -eq 3 -and
                (($handoff.memberPath -is [string] -and
                    $handoff.memberPath -cin @('input/turn_request.json','ready/turn_complete.json','ready/turn_error.json')) -or
                 ($handoff.scope -is [string] -and $handoff.scope -ceq 'post-dispatch-snapshot' -and
                    $null -ne $ExpectedTerminalWait -and $handoff.actionId -ceq $ExpectedTerminalWait.actionId -and
                    $handoff.generation -ceq $ExpectedTerminalWait.generation)) -and
                $handoff.actionId -is [string] -and $handoff.actionId -cmatch '^[0-9a-f]{32}$' -and
                $handoff.generation -is [string] -and $handoff.generation -cmatch '^[0-9a-f]{32}$' -and
                $handoff.generation -ceq $Context.originalClose.identity.generationId) {
                $failure.Data['GmTerminalProcessingHandoff']=$handoff
            }
            throw $failure
        }
        throw 'Participating canonical mutation or original close refused.'
    }
    return $reply
}

function Set-GmOperationCloseReceipt {
    param($Context,$reply)
        # Only the original C# closing boundary supplies this attempted close.
        # The active originalClose remains the retained grant used by Stop.
        if($reply.completionKind -ceq 'local') {
            if($Context.originalClose -or $reply.terminalClose -or $reply.closeObserved -ne $false -or
                $reply.localScopeCompleted -ne $true -or $reply.localScopeCompleted -isnot [bool] -or
                $null -eq $reply.PSObject.Properties['effectiveOutcome'] -or [int]$reply.effectiveOutcome -notin 0,1,2,3,4,5,6) {
                throw 'Local participating scope completion is invalid.'
            }
            $Context.localScopeCompleted=$true
            $Context.closeOutcome=[int]$reply.effectiveOutcome
        } elseif($reply.completionKind -ceq 'original-main' -and $reply.terminalClose) {
            $close=$reply.terminalClose
            if($close.pinId -cne $Context.originalClose.pinId -or $close.closeId -cne $Context.originalClose.closeId -or
                $close.operationId -cne $Context.originalClose.operationId -or
                $null -eq $close.PSObject.Properties['closingFailed'] -or $close.closingFailed -isnot [bool] -or
                $null -eq $close.PSObject.Properties['outcome'] -or [int]$close.outcome -notin 0,1,2,3,4,5,6 -or
                $reply.closeObserved -isnot [bool]) { throw 'Original terminal close projection is invalid.' }
            foreach($name in @('rootKey','runId','epoch','hostInstanceId','backend','bootId','generationId')) {
                if($close.identity.$name -cne $Context.originalClose.identity.$name){throw 'Original terminal close identity changed.'}
            }
            $Context.terminalClose=$close
            $Context.closeOutcome=[int]$close.outcome
            $Context.closeObserved=$reply.closeObserved
        }
}

function Wait-GmReadinessCleanupTask {
    param($Context,$Task,[switch]$FinalJoin)
    # One total 10s cancellation+teardown budget; reserve 1s for owned joins.
    $limit=10000
    if(-not $FinalJoin){$limit=9000}
    if($FinalJoin -and $Task.IsCompleted){return $Task.GetAwaiter().GetResult()}
    $remaining=$limit-[int]$Context.readinessCleanupClock.ElapsedMilliseconds
    if($remaining -le 0 -or -not $Task.Wait($remaining)){throw 'Original readiness cancellation cleanup deadline expired.'}
    $Task.GetAwaiter().GetResult()
}

function Stop-GmTimedOutReadiness {
    param($Context)
    # Cleanup only: never clear lost, install a usable context, or replay an action.
    $Context | Add-Member -NotePropertyName readinessCleanupClock -NotePropertyValue ([Diagnostics.Stopwatch]::StartNew()) -Force
    if(-not $Context.lost -or $Context.sequence -ne 0 -or $Context.lastAction -cne 'helper-ready' -or
        $null -eq $Context.pendingRead -or $Context.pendingRead.IsFaulted -or $Context.pendingRead.IsCanceled){return}
    try {
        $Context.sequence=1L;$Context.lastAction='readiness-cancel'
        $frame=@{sequence=1L;action='close';outcome=2}|ConvertTo-Json -Compress
        $null=Wait-GmReadinessCleanupTask $Context ($Context.process.StandardInput.WriteLineAsync($frame))
        $null=Wait-GmReadinessCleanupTask $Context ($Context.process.StandardInput.FlushAsync())
        Write-GmOperationDiagnostic 'readiness-cancel-sent' $null $Context
        # Consume the original ready reader exactly once. No second read while pending.
        while ($true) {
            $line=Wait-GmReadinessCleanupTask $Context $Context.pendingRead
            if($null -eq $line -or [Text.Encoding]::UTF8.GetByteCount($line) -gt 65536){throw 'Original late ready unavailable.'}
            $ready=$line|ConvertFrom-Json -ErrorAction Stop
            if (!(Test-GmPreAdmissionWaitProgress $ready) -and !(Test-GmCurrentGenerationWaitProgress $ready)) { break }
            $Context.pendingRead=$Context.process.StandardOutput.ReadLineAsync()
        }
        if($ready.ok -isnot [bool] -or -not $ready.ok -or $ready.state -cne 'active' -or ($ready.sequence -isnot [long] -and $ready.sequence -isnot [int]) -or $ready.sequence -ne 0 -or
            $null -eq $ready.PSObject.Properties['originalClose']){throw 'Original late ready refused.'}
        $projection=$ready.originalClose
        if($null -ne $projection){
            foreach($name in @('pinId','closeId','operationId')){
                $parsed=[guid]::Empty
                if(-not [guid]::TryParseExact($projection.$name,'N',[ref]$parsed)){throw 'Original late ready pin invalid.'}
            }
            foreach($name in @('rootKey','runId','generationId','hostInstanceId','bootId')){
                if($projection.identity.$name -isnot [string] -or [string]::IsNullOrWhiteSpace($projection.identity.$name)){throw 'Original late ready owner invalid.'}
            }
            foreach($name in @('runId','generationId','hostInstanceId')){
                $parsed=[guid]::Empty
                if(-not [guid]::TryParseExact($projection.identity.$name,'N',[ref]$parsed)){throw 'Original late ready owner token invalid.'}
            }
            foreach($name in @('epoch','backend')){if($projection.identity.$name -isnot [long] -and $projection.identity.$name -isnot [int]){throw 'Original late ready owner incomplete.'}}
            if($projection.identity.epoch -lt 1 -or $projection.closingFailed -isnot [bool] -or $projection.closingFailed -or
                ($projection.outcome -isnot [int] -and $projection.outcome -isnot [long]) -or $projection.outcome -ne 0){throw 'Original late ready projection invalid.'}
        }
        $Context.originalClose=$projection
        $Context.pendingRead=$Context.process.StandardOutput.ReadLineAsync()
        $line=Wait-GmReadinessCleanupTask $Context $Context.pendingRead
        if($null -eq $line -or [Text.Encoding]::UTF8.GetByteCount($line) -gt 65536){throw 'Original cancellation receipt unavailable.'}
        $reply=$line|ConvertFrom-Json -ErrorAction Stop
        if(($reply.sequence -isnot [long] -and $reply.sequence -isnot [int]) -or $reply.sequence -ne 1 -or $reply.ok -isnot [bool] -or -not $reply.ok -or $reply.state -cne 'closed-observed' -or
            $reply.continuationFailed -isnot [bool] -or $reply.continuationFailed -or
            ($reply.effectiveOutcome -isnot [int] -and $reply.effectiveOutcome -isnot [long]) -or $reply.effectiveOutcome -ne 2){throw 'Original cancellation receipt refused.'}
        if($null -ne $projection){
            if(($reply.terminalClose.outcome -isnot [int] -and $reply.terminalClose.outcome -isnot [long]) -or
                $reply.completionKind -cne 'original-main' -or $reply.closeObserved -isnot [bool] -or -not $reply.closeObserved -or
                $null -eq $reply.terminalClose -or $reply.terminalClose.outcome -ne 2 -or $reply.terminalClose.closingFailed -ne $false){throw 'Original cancellation close unconfirmed.'}
        }elseif($reply.completionKind -cne 'local'){throw 'Local cancellation scope changed.'}
        if($null -ne $projection){
            foreach($name in @('epoch','backend')){
                if($reply.terminalClose.identity.$name -isnot [long] -and $reply.terminalClose.identity.$name -isnot [int]){throw 'Original cancellation owner numeric type invalid.'}
            }
        }
        Set-GmOperationCloseReceipt $Context $reply
        if(-not ($Context.closeObserved -or $Context.localScopeCompleted)){throw 'Original cancellation has no observed settlement.'}
        $Context.closed=$true
        Write-GmOperationDiagnostic 'readiness-cancel-observed' $null $Context
    }catch {Write-GmOperationDiagnostic 'readiness-cancel-unconfirmed' $_ $Context}
}

function Dispose-GmReadinessCancellationTransport {
    param($Context)
    $Context.disposed=$true
    $errors=@()
    try {
        $null=Wait-GmReadinessCleanupTask $Context ($Context.process.StandardInput.DisposeAsync().AsTask()) -FinalJoin
        Write-GmOperationDiagnostic 'helper-stdin-closed' $null $Context
    }catch {$errors += $_.Exception.ToString()}
    $exit=$Context.process.WaitForExitAsync()
    try {$null=Wait-GmReadinessCleanupTask $Context $exit}catch {
        $errors += $_.Exception.ToString()
        try {if(-not $Context.process.HasExited){Write-GmOperationDiagnostic 'helper-before-kill' $null $Context;$Context.process.Kill()}}catch {$errors += $_.Exception.ToString()}
    }
    foreach($task in @($exit,$Context.pendingRead,$Context.errorRead)){
        if($null -ne $task){try {$null=Wait-GmReadinessCleanupTask $Context $task -FinalJoin}catch {$errors += $_.Exception.ToString()}}
    }
    $code=$null;$raw=$null
    if($exit.IsCompletedSuccessfully){$code=$Context.process.ExitCode}
    if($Context.errorRead.IsCompletedSuccessfully){$raw=$Context.errorRead.GetAwaiter().GetResult()}
    $Context | Add-Member -NotePropertyName exitCode -NotePropertyValue $code -Force
    $Context | Add-Member -NotePropertyName diagnostic -NotePropertyValue $raw -Force
    # Process.Dispose does not own the redirected readers already handed to us.
    # Dispose only settled readers; never race an unfinished asynchronous read.
    $stdoutDisposed=$false;$stderrDisposed=$false
    if($null -eq $Context.pendingRead -or $Context.pendingRead.IsCompleted){
        try {$Context.process.StandardOutput.Dispose();$stdoutDisposed=$true}catch {$errors += $_.Exception.ToString()}
    }
    if($Context.errorRead.IsCompleted){
        try {$Context.process.StandardError.Dispose();$stderrDisposed=$true}catch {$errors += $_.Exception.ToString()}
    }
    $Context | Add-Member -NotePropertyName cancellationReadCleanup -NotePropertyValue @{
        stdoutReadSettled=($null -eq $Context.pendingRead -or $Context.pendingRead.IsCompleted)
        stderrReadSettled=$Context.errorRead.IsCompleted
        stdoutDisposed=$stdoutDisposed;stderrDisposed=$stderrDisposed
        exitObserved=$exit.IsCompletedSuccessfully
    } -Force
    try {$Context.process.Dispose()}catch {$errors += $_.Exception.ToString()}
    $Context | Add-Member -NotePropertyName cancellationCleanupFailures -NotePropertyValue $errors -Force
    if($errors.Count -gt 0){Write-GmOperationDiagnostic 'readiness-cancel-cleanup-incomplete' $null $Context}
    # Incomplete joins remain explicitly unconfirmed; no unbounded reader join.
}

function Close-GmParticipatingOperation {
    param($Context,[int]$Outcome=0)
    if ($Context.closed -or $Context.lost) { throw 'Original operation cannot be closed with confirmed receipt.' }
    if($Context.publicationUncertain){$Outcome=5}
    $Context.closeOutcome=$Outcome
    try {
        $reply = Send-GmOperationCommand $Context @{action='close';outcome=$Outcome}
        if ($reply.state -cne 'closed-observed' -or -not ($Context.localScopeCompleted -or ($Context.closeObserved -and $Context.terminalClose))) { throw 'Original terminal close or local completion is unconfirmed.' }
        if ($reply.continuationFailed) { throw 'Original operation finalization failed after its established result.' }
    } finally { $Context.closed=$true; $Context.process.StandardInput.Dispose() }
}

function Dispose-GmOperationTransport {
    param($Context)
    if($Context.disposed){return}
    if($Context.PSObject.Properties['readinessCleanupClock']){Dispose-GmReadinessCancellationTransport $Context;return}
    $Context.disposed=$true
    try {$Context.process.StandardInput.Dispose(); Write-GmOperationDiagnostic 'helper-stdin-closed' $null $Context}catch{}
    if (-not $Context.process.WaitForExit(4000)) { Write-GmOperationDiagnostic 'helper-before-kill' $null $Context; $Context.process.Kill(); $Context.process.WaitForExit() }
    # Join actual stdout/stderr tasks before disposing the owned helper process.
    if($Context.pendingRead){try {
        [void]$Context.pendingRead.GetAwaiter().GetResult()
        $Context | Add-Member -NotePropertyName replyReadJoined -NotePropertyValue $true -Force
    }catch{}}
    $Context | Add-Member -NotePropertyName exitCode -NotePropertyValue $Context.process.ExitCode -Force
    $Context | Add-Member -NotePropertyName diagnostic -NotePropertyValue $Context.errorRead.GetAwaiter().GetResult() -Force
    $Context | Add-Member -NotePropertyName stderrReadJoined -NotePropertyValue $true -Force
    $Context.process.Dispose()
}

function Invoke-GmParticipatingConsumer {
    param([string]$SessionPath,[scriptblock]$Body,[switch]$IdleHeartbeat,[switch]$LegacyReadiness,[ref]$Observation,[switch]$RepairWait,
        [ref]$BrowserDispatchWait,[string]$BrowserDispatchPath,[string]$BrowserDispatchStage)
    if($null -ne $Observation){$Observation.Value=$null}
    $session = [IO.Path]::GetFullPath($SessionPath).TrimEnd([IO.Path]::DirectorySeparatorChar)
    if ($global:BoeMainOperationContext) {
        if ($global:BoeMainOperationContext.session -cne $session -or $global:BoeMainOperationContext.closed -or $global:BoeMainOperationContext.lost) { throw 'Enclosing original operation is unavailable; no reconnect.' }
        return (& $Body)
    }
    # Advisory wait for optional, owning Linux browser request dispatch.
    # It is never an admitted result, source snapshot or generation authority;
    # a fresh due attempt executes the original open and its full checks.
    # Nested consumers above always use their enclosing original.
    $prior = $null
    if ($null -ne $BrowserDispatchWait) {
        if ([string]::IsNullOrWhiteSpace($BrowserDispatchPath) -or [string]::IsNullOrWhiteSpace($BrowserDispatchStage)) {
            throw 'Browser dispatch advisory pacing requires its original path and diagnostic stage.'
        }
        $prior = $BrowserDispatchWait.Value
        if ($prior -and ($prior.session -cne $session -or $prior.path -cne $BrowserDispatchPath -or $prior.stage -cne $BrowserDispatchStage)) {
            $prior = $null
            $BrowserDispatchWait.Value = $null
        }
        if ($prior -and (Get-GmContentionClockMilliseconds) -lt $prior.due) { return }
    }
    try {
        $context = if($IdleHeartbeat){Open-GmParticipatingOperation $session -IdleHeartbeat}else{Open-GmParticipatingOperation $session -LegacyReadiness:$LegacyReadiness -RepairWait:$RepairWait}
    } catch {
        if ($null -ne $BrowserDispatchWait) {
            # This catch encloses only admission, not the body or completion.
            # The original helper supplied the typed no-command refusal and
            # its own confirmed exit. A body/close failure never enters it.
            if (Test-GmBrowserPhaseDeferral $_) {
                $previous = if ($prior) { $prior.delay } else { 0L }
                $delay = Get-GmNextContentionDelayMilliseconds $previous
                $BrowserDispatchWait.Value = [pscustomobject]@{session=$session;path=$BrowserDispatchPath;stage=$BrowserDispatchStage;
                    delay=$delay;due=((Get-GmContentionClockMilliseconds)+$delay)}
                Write-GmOperationDiagnostic $BrowserDispatchStage $_
                return
            }
            $BrowserDispatchWait.Value = $null
        }
        throw
    }
    if ($null -ne $BrowserDispatchWait) { $BrowserDispatchWait.Value = $null }
    $global:BoeMainOperationContext = $context
    $failure = $null; $result = $null
    try { $result = & $Body }
    catch { $failure=$_; Write-GmOperationDiagnostic 'consumer-body-failure' $failure $context }
    finally {
        try {
            if (-not $context.closed -and -not $context.lost) { Close-GmParticipatingOperation $context $(if($failure){1}else{0}) }
        } catch {
            Write-GmOperationDiagnostic 'consumer-close-failure' $_ $context
            if (-not $failure) {
                $message=if($context.closeObserved){'Original operation established a result, but finalization requires follow-up; no replay.'}else{'Original operation established a result but continuation is unconfirmed; no replay.'}
                $continuation=[IO.IOException]::new($message,$_.Exception)
                $continuation.Data['EstablishedOperationResult']=$result
                $continuation.Data['EstablishedOperationOutcome']=$context.closeOutcome
                $continuation.Data['OriginalOperationClose']=$context.terminalClose
                $continuation.Data['OriginalOperationCloseObserved']=$context.closeObserved
                $failure=[Management.Automation.ErrorRecord]::new($continuation,'OriginalOperationContinuationUnconfirmed',[Management.Automation.ErrorCategory]::OperationStopped,$null)
            } else {$failure.Exception.Data['MainOperationCloseFailure']=$_.Exception}
        }
        finally {
            Dispose-GmOperationTransport $context
            $global:BoeMainOperationContext = $null
        }
    }
    if($context.publicationUncertain) {
        if(-not $failure) {
            $unknown=[IO.IOException]::new('Original command publication is uncertain; operation requires follow-up and must not be replayed.')
            $unknown.Data['EstablishedOperationResult']=$result
            $failure=[Management.Automation.ErrorRecord]::new($unknown,'OriginalPublicationUncertain',[Management.Automation.ErrorCategory]::OperationStopped,$null)
        }
        # Preserve an existing body cause rather than replacing it; uncertainty is
        # absorbing but neither a rollback claim nor lost-close transport state.
        $failure.Exception.Data['EstablishedOperationOutcome']=5
        $failure.Exception.Data['OriginalPublicationDecision']=$context.uncertainCommandReply
        $failure.Exception.Data['OriginalOperationClose']=$context.terminalClose
        $failure.Exception.Data['OriginalOperationCloseObserved']=$context.closeObserved
    }
    if(-not $failure -and -not $context.closeObserved -and -not $context.localScopeCompleted) {
        $continuation=[IO.IOException]::new('Original operation established a result but continuation is unconfirmed; no replay.')
        $continuation.Data['EstablishedOperationResult']=$result
        $continuation.Data['EstablishedOperationOutcome']=$context.closeOutcome
        $continuation.Data['OriginalOperationClose']=$context.terminalClose
        $continuation.Data['OriginalOperationCloseObserved']=$context.closeObserved
        $failure=[Management.Automation.ErrorRecord]::new($continuation,'OriginalOperationContinuationUnconfirmed',[Management.Automation.ErrorCategory]::OperationStopped,$null)
    }
    if($failure -and (Test-GmDaemonReadFailure $failure.Exception)) {
        # Preserve the first body cause and the actual immutable closing receipt.
        # An earlier own publication Unknown still overrides the effective body.
        if($context.publicationUncertain){$failure.Exception.Data['EstablishedOperationOutcome']=5}
        elseif($null -ne $context.terminalClose){$failure.Exception.Data['EstablishedOperationOutcome']=$context.terminalClose.outcome}
        elseif($context.localScopeCompleted){$failure.Exception.Data['EstablishedOperationOutcome']=$context.closeOutcome}
        else{$failure.Exception.Data.Remove('EstablishedOperationOutcome')}
        $failure.Exception.Data['OriginalOperationClose']=$context.terminalClose
        $failure.Exception.Data['OriginalOperationCloseObserved']=$context.closeObserved
        $failure.Exception.Data['OriginalOperationTransportLost']=$context.lost
    }
    # A closed failed read can be the authenticated terminal handoff. Retain
    # its actual Outcome=1 observation before throwing; only the typed
    # Process-Turn catch may characterize it as the original consumer return.
    # Otherwise this remains failure DATA, never acceptance or authority.
    if($null -ne $Observation){try {
        if($context.closeObserved -eq $true -and $context.lost -eq $false -and
           $context.publicationUncertain -eq $false -and $context.disposed -eq $true -and
           $context.exitCode -eq 0 -and $context.replyReadJoined -eq $true -and $context.stderrReadJoined -eq $true -and
           $null -ne $context.originalClose -and $null -ne $context.terminalClose -and
           (($context.terminalClose.outcome -eq 0 -and !$failure) -or
            ($context.terminalClose.outcome -eq 1 -and $failure)) -and $context.terminalClose.closingFailed -eq $false){
            $Observation.Value=[pscustomobject]@{originalClose=$context.originalClose;terminalClose=$context.terminalClose;
                closeObserved=$true;lost=$false;publicationUncertain=$false;helperExitCode=$context.exitCode;
                replyReadJoined=$true;stderrReadJoined=$true}
        }
    }catch{ }}
    if ($failure) { Write-GmOperationDiagnostic 'consumer-original-failure' $failure $context; throw $failure }
    return $result
}

function Close-GmParticipatingBeforeStop {
    # Closing is absorbing until the enclosing consumer unwinds. Shutdown must
    # never wait on a pin still held by its own caller.
    if ($global:BoeMainOperationContext) {
        $context=$global:BoeMainOperationContext
        try {
            if(-not $context.closed -and -not $context.lost){Close-GmParticipatingOperation $context -Outcome 1}
        } catch {$script:GmMainClosingDiagnostic=$_.Exception.GetType().Name}
        finally {
            $context.closed=$true
            if(-not $context.closeObserved -and -not $context.localScopeCompleted){$context.lost=$true}
            Dispose-GmOperationTransport $context
        }
    }
}

function Invoke-GmCanonicalControl {
    param([string]$SessionPath,[string]$Action,[string]$Path,[byte[]]$Bytes)
    Invoke-GmParticipatingConsumer $SessionPath {
        $session = $global:BoeMainOperationContext.session
        $relative = [IO.Path]::GetRelativePath($session,[IO.Path]::GetFullPath($Path)).Replace('\','/')
        $command = @{action=$Action;path=$relative}
        if ($null -ne $Bytes) { $command.bytes=[Convert]::ToBase64String($Bytes) }
        [void](Send-GmOperationCommand $global:BoeMainOperationContext $command)
    }
}

function Write-GmCanonicalText {
    param([string]$SessionPath,[string]$Path,[object]$Value,[switch]$Append)
    $text = (@($Value) -join [Environment]::NewLine) + [Environment]::NewLine
    Invoke-GmCanonicalControl $SessionPath $(if($Append){'append'}else{'write'}) $Path ([Text.UTF8Encoding]::new($false).GetBytes($text))
}
function Write-GmActiveDaemonStatus {
    param([string]$Json)
    $context = $global:BoeMainOperationContext
    if (!$context -or $context.closed -or $context.lost) { throw 'Active daemon status requires its original participating scope.' }
    $command = @{action='write-active-daemon-status';path='game_state/control/gm_daemon_status.json'
        bytes=[Convert]::ToBase64String([Text.UTF8Encoding]::new($false).GetBytes($Json + [Environment]::NewLine))}
    $reply = Send-GmOperationCommand $context $command
    if ($reply.ok -isnot [bool] -or !$reply.ok -or $reply.daemonStatusDeferred -isnot [bool] -or
        $reply.blockedByPriorUncertainty -isnot [bool] -or $reply.blockedByPriorUncertainty -or
        $reply.cleanupPending -isnot [bool] -or $reply.cleanupPending -or
        $reply.commandFollowUpRequired -isnot [bool] -or $reply.commandFollowUpRequired) {
        throw 'Active daemon diagnostic result is not confirmed.'
    }
    if ($reply.daemonStatusDeferred -and $null -eq $reply.publicationDisposition) { return $false }
    if (!$reply.daemonStatusDeferred -and $reply.publicationDisposition -ceq 'Committed') { return $true }
    throw 'Active daemon diagnostic result is inconsistent.'
}
function Remove-GmCanonicalFile {
    param([string]$SessionPath,[string]$Path)
    Invoke-GmCanonicalControl $SessionPath 'delete' $Path $null
}
function Ensure-GmCanonicalDirectory {
    param([string]$SessionPath,[string]$Path)
    Invoke-GmCanonicalControl $SessionPath 'directory' $Path $null
}
function Copy-GmCanonicalFile {
    param([string]$SessionPath,[string]$Source,[string]$Destination)
    # Admission precedes source reading and every destination effect.
    Invoke-GmParticipatingConsumer $SessionPath {
        Invoke-GmCanonicalControl $SessionPath 'write' $Destination ([IO.File]::ReadAllBytes($Source))
    }
}

# Daemon observations share the existing original connection, not helper-role
# authority. Every completed request acquires/releases its own canonical lease.
function New-GmDaemonReadFailure {
    param([string]$Message,[Exception]$Cause)
    $failure=[IO.IOException]::new($Message,$Cause)
    $failure.Data['GmDaemonReadRefused']=$true
    return $failure
}
function Test-GmDaemonReadFailure {
    param($Failure)
    $current=if($Failure -is [Management.Automation.ErrorRecord]){$Failure.Exception}else{$Failure}
    while($current){if($current.Data -and $current.Data.Contains('GmDaemonReadRefused')){return $true};$current=$current.InnerException}
    return $false
}
function Assert-GmNotDaemonReadFailure {
    param($Failure)
    if(Test-GmDaemonReadFailure $Failure){throw $Failure}
}
function Get-GmDaemonBytesHash {
    param([AllowNull()][byte[]]$Bytes)
    if($null -eq $Bytes){return $null}
    $sha=[Security.Cryptography.SHA256]::Create()
    try{return ([BitConverter]::ToString($sha.ComputeHash($Bytes))).Replace('-','').ToLowerInvariant()}
    finally{$sha.Dispose()}
}
function New-GmDaemonPathMap {
    $comparer=if([IO.Path]::DirectorySeparatorChar -eq '\'){[StringComparer]::OrdinalIgnoreCase}else{[StringComparer]::Ordinal}
    return [Collections.Generic.Dictionary[string,object]]::new($comparer)
}
function Invoke-GmDaemonStorageRequest {
    param([hashtable]$Request)
    $context=$global:BoeMainOperationContext
    if(-not $context){throw (New-GmDaemonReadFailure 'An original daemon operation is required.' $null)}
    $bytes=[Text.UTF8Encoding]::new($false,$true).GetBytes((ConvertTo-Json -InputObject $Request -Depth 100 -Compress))
    $transfer=[guid]::NewGuid().ToString('N')
    try {
    [void](Send-GmOperationCommand $context @{action='daemon-request-begin';transfer=$transfer;length=[long]$bytes.LongLength;hash=(Get-GmDaemonBytesHash $bytes)})
    for($offset=0L;$offset -lt $bytes.LongLength;$offset+=$count){
        $count=[int][Math]::Min(32768,$bytes.LongLength-$offset)
        [void](Send-GmOperationCommand $context @{action='daemon-request-chunk';transfer=$transfer;offset=$offset;bytes=[Convert]::ToBase64String($bytes,[int]$offset,$count)})
    }
    # Valid negative storage/decision replies stay outside malformed-wire handling.
    $end=@{action='daemon-request-end';transfer=$transfer}
    if($Request.action -ceq 'snapshot' -and $Request.digestPaths.Count -gt 0){$end.digestProgress=$true}
    $header=Send-GmOperationCommand $context $end -ExpectedTerminalWait $Request.terminalWait
    } catch {
        # Fixed operation family only, no request contents, paths or payload.
        if($Request.action -cin @('snapshot','terminal-progress','repair-marker','write-if-current','delete-if-current')){
            Write-GmOperationDiagnostic ('daemon-request-failure-'+$Request.action) $_ $context
        }
        if(Test-GmDaemonReadFailure $_){throw}
        if($context.lost -or $Request.action -cin @('snapshot','terminal-progress','repair-marker')){throw (New-GmDaemonReadFailure 'Original daemon request or reply unavailable; no replay.' $_.Exception)}
        throw
    }
    $buffer=[IO.MemoryStream]::new()
    try {
        if($header.transfer -cne $transfer -or $header.length -le 0 -or $header.hash -cnotmatch '^[0-9a-f]{64}$'){throw 'Invalid daemon response header.'}
        while($buffer.Length -lt [long]$header.length){
            $reply=Send-GmOperationCommand $context @{action='daemon-response-chunk';transfer=$transfer;offset=$buffer.Length}
            if($reply.transfer -cne $transfer -or $reply.offset -ne $buffer.Length){throw 'Invalid daemon response identity.'}
            $chunk=[Convert]::FromBase64String($reply.bytes)
            if($chunk.Length -lt 1 -or $chunk.Length -gt 32768 -or $buffer.Length+$chunk.Length -gt [long]$header.length){throw 'Invalid daemon response chunk.'}
            $buffer.Write($chunk,0,$chunk.Length)
            if([bool]$reply.complete -ne ($buffer.Length -eq [long]$header.length)){throw 'Invalid daemon response completion.'}
        }
        $result=$buffer.ToArray()
        if((Get-GmDaemonBytesHash $result) -cne $header.hash){throw 'Daemon response hash changed.'}
        $json=[Text.UTF8Encoding]::new($false,$true).GetString($result)
        $payload=ConvertFrom-Json -InputObject $json -ErrorAction Stop
        if($null -eq $payload -or $payload -isnot [pscustomobject] -or $payload.matches -isnot [bool]){throw 'Invalid daemon response object.'}
        if($Request.action -cin @('snapshot','repair-marker') -and $payload.matches){
            if($payload.generation -cnotmatch '^[0-9a-f]{32}$' -or $payload.files -isnot [array] -or $payload.trees -isnot [array]){throw 'Invalid daemon snapshot shape.'}
            $seen=New-GmDaemonPathMap
            $digestPaths=New-GmDaemonPathMap
            foreach($path in $Request.digestPaths){$digestPaths.Add((ConvertTo-GmDaemonRelativePath $path),$true)}
            $requested=$null
            if($digestPaths.Count -gt 0){
                $requested=New-GmDaemonPathMap
                foreach($path in $Request.paths){$requested[(ConvertTo-GmDaemonRelativePath $path)]=$false}
                foreach($path in $digestPaths.Keys){$requested.Add($path,$true)}
                if($payload.generation -cne $Request.generation -or $payload.files.Count -ne $requested.Count -or $payload.trees.Count -ne 0){throw 'Invalid witnessed digest cohort.'}
            }
            foreach($file in $payload.files){
                if([string]::IsNullOrWhiteSpace([string]$file.path) -or $file.kind -cnotin @('File','Directory','Missing')){throw 'Invalid daemon file observation.'}
                $seen.Add([string]$file.path,$true)
                if($null -ne $requested -and -not $requested.ContainsKey([string]$file.path)){throw 'Unrequested daemon snapshot member.'}
                if($null -ne $file.digestOnly -and $file.digestOnly -isnot [bool]){throw 'Invalid daemon digest representation.'}
                if($digestPaths.ContainsKey([string]$file.path) -ne ($file.digestOnly -eq $true)){throw 'Unexpected daemon digest representation.'}
                if($file.digestOnly){
                    if($null -ne $file.bytes -or $null -ne $file.lastWriteTimeUtc -or
                        ($file.kind -ceq 'File' -and $file.hash -cnotmatch '^[0-9a-f]{64}$') -or
                        ($file.kind -cne 'File' -and $null -ne $file.hash)){throw 'Invalid daemon digest observation.'}
                } elseif($file.kind -ceq 'File'){
                    $content=[Convert]::FromBase64String([string]$file.bytes)
                    if((Get-GmDaemonBytesHash $content) -cne $file.hash -or -not $file.lastWriteTimeUtc){throw 'Invalid daemon file bytes/hash.'}
                    [void][datetime]::Parse([string]$file.lastWriteTimeUtc,[Globalization.CultureInfo]::InvariantCulture,[Globalization.DateTimeStyles]::RoundtripKind)
                } elseif($null -ne $file.bytes -or $null -ne $file.hash -or $null -ne $file.lastWriteTimeUtc){throw 'Invalid absent/directory observation.'}
            }
        }
        return $payload
    } catch {
        if(Test-GmDaemonReadFailure $_){throw}
        $context.lost=$true
        throw (New-GmDaemonReadFailure 'Original daemon response unavailable; no replay.' $_.Exception)
    } finally {$buffer.Dispose()}
}
function Get-GmDaemonSnapshot {
    param([string[]]$Paths=@(),[string[]]$Trees=@(),$Expected=$null,[string]$Generation=$null,[string[]]$DigestPaths=@())
    if($null -eq $Expected){$Expected=New-GmDaemonPathMap}
    $request=@{action='snapshot';paths=$Paths;digestPaths=$DigestPaths;trees=$Trees;expected=$Expected;generation=$(if([string]::IsNullOrEmpty($Generation)){$null}else{$Generation})}
    if($gmTerminalWaitIdentity -and $Trees.Length -eq 0){$request.terminalWait=$gmTerminalWaitIdentity}
    try {return Invoke-GmParticipatingConsumer $GameSessionPath {Invoke-GmDaemonStorageRequest $request}}
    catch {
        if(Test-GmDaemonReadFailure $_){throw}
        throw (New-GmDaemonReadFailure 'Original daemon read admission or completion was refused.' $_.Exception)
    }
}
function Get-GmDaemonRepairMarkerProbe {
    try {
        $payload = Invoke-GmParticipatingConsumer $GameSessionPath {
            Invoke-GmDaemonStorageRequest @{action='repair-marker'}
        }
        if (!$payload.matches) {
            if (@($payload.PSObject.Properties).Count -ne 2 -or $payload.deferred -isnot [bool] -or !$payload.deferred) {
                throw 'Invalid deferred repair-marker observation.'
            }
        } elseif ($payload.PSObject.Properties['deferred'] -or $payload.files.Count -ne 1 -or
            $payload.trees.Count -ne 0 -or
            $payload.files[0].path -cne 'game_state/control/validation_repair_request.json') {
            throw 'Invalid fixed repair-marker observation.'
        }
        return $payload
    } catch {
        if(Test-GmDaemonReadFailure $_){throw}
        throw (New-GmDaemonReadFailure 'Original repair-marker observation was refused.' $_.Exception)
    }
}
function Get-GmDaemonTerminalProgress {
    try {
        $request=@{action='terminal-progress'}
        if($gmTerminalWaitIdentity){$request.terminalWait=$gmTerminalWaitIdentity}
        $payload=Invoke-GmParticipatingConsumer $GameSessionPath {Invoke-GmDaemonStorageRequest $request}
        if($payload.matches -isnot [bool] -or -not $payload.matches -or
            $payload.generation -cnotmatch '^[0-9a-f]{32}$' -or $payload.files -isnot [array]){
            throw 'Invalid terminal progress snapshot.'
        }
        return $payload
    } catch {
        if(Test-GmDaemonReadFailure $_){throw}
        throw (New-GmDaemonReadFailure 'Original terminal progress observation was refused.' $_.Exception)
    }
}
function Invoke-GmDaemonConditionalMutation {
    param([string]$Path,[AllowNull()][byte[]]$Bytes,$Expected,[string]$Generation,[switch]$Delete)
    $action=if($Delete){'delete-if-current'}else{'write-if-current'}
    return Invoke-GmParticipatingConsumer $GameSessionPath {Invoke-GmDaemonStorageRequest @{action=$action;path=$Path;bytes=$(if($Delete){$null}else{[Convert]::ToBase64String($Bytes)});expected=$Expected;generation=$Generation}}
}
function ConvertTo-GmDaemonRelativePath {
    param([string]$Path)
    $root=[IO.Path]::GetFullPath($GameSessionPath).TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar
    $absolute=[IO.Path]::GetFullPath($(if([IO.Path]::IsPathRooted($Path)){$Path}else{[IO.Path]::Combine($root,$Path)}))
    $comparison=if([IO.Path]::DirectorySeparatorChar -eq '\'){[StringComparison]::OrdinalIgnoreCase}else{[StringComparison]::Ordinal}
    if(-not $absolute.StartsWith($root,$comparison)){throw (New-GmDaemonReadFailure 'Daemon target is outside the original session.' $null)}
    $relative=$absolute.Substring($root.Length)
    if([IO.Path]::DirectorySeparatorChar -eq '\'){$relative=$relative.Replace('\','/')}
    return $relative
}
function Invoke-GmDaemonSnapshotView {
    param($Snapshot,[scriptblock]$Body)
    if(-not $Snapshot.matches){throw (New-GmDaemonReadFailure 'Daemon snapshot witness changed.' $null)}
    $old=$script:GmDaemonSnapshotView;$map=New-GmDaemonPathMap
    foreach($item in $Snapshot.files){$item|Add-Member -NotePropertyName generation -NotePropertyValue $Snapshot.generation -Force;$map.Add([string]$item.path,$item)}
    try{$script:GmDaemonSnapshotView=$map;return (& $Body)}
    finally{$script:GmDaemonSnapshotView=$old}
}
function Get-GmDaemonFileObservation {
    param([string]$Path)
    $relative=ConvertTo-GmDaemonRelativePath $Path
    if($null -ne $script:GmDaemonSnapshotView){
        if(-not $script:GmDaemonSnapshotView.ContainsKey($relative)){throw (New-GmDaemonReadFailure 'File was not part of the admitted daemon cohort.' $null)}
        return $script:GmDaemonSnapshotView[$relative]
    }
    $snapshot=Get-GmDaemonSnapshot -Paths @($relative)
    if(-not $snapshot.matches -or @($snapshot.files).Count -ne 1){throw (New-GmDaemonReadFailure 'Daemon snapshot is incomplete.' $null)}
    $snapshot.files[0]|Add-Member -NotePropertyName generation -NotePropertyValue $snapshot.generation -Force
    return $snapshot.files[0]
}
function Test-GmDaemonPath {
    param([string]$Path)
    return (Get-GmDaemonFileObservation $Path).kind -cne 'Missing'
}
function Get-GmDaemonFileBytes {
    param([string]$Path)
    $file=Get-GmDaemonFileObservation $Path
    if($file.kind -ceq 'Missing'){return $null}
    if($file.kind -cne 'File' -or $file.digestOnly){throw (New-GmDaemonReadFailure 'Daemon file bytes are unavailable for this observation.' $null)}
    return ,([Convert]::FromBase64String([string]$file.bytes))
}
function Get-GmDaemonText {
    param([string]$Path)
    $bytes=Get-GmDaemonFileBytes $Path
    if($null -eq $bytes){return $null}
    return [Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF)
}
function Get-GmDaemonLines {
    param([string]$Path)
    $text=Get-GmDaemonText $Path
    if($null -eq $text){return}
    $reader=[IO.StringReader]::new($text)
    try{while($null -ne ($line=$reader.ReadLine())){$line}}finally{$reader.Dispose()}
}
function Get-GmDaemonFileInfo {
    param([string]$Path)
    $file=Get-GmDaemonFileObservation $Path
    if($file.kind -ceq 'Missing'){return $null}
    if($file.kind -cne 'File'){throw (New-GmDaemonReadFailure 'Daemon metadata target has the wrong kind.' $null)}
    return [pscustomobject]@{FullName=[IO.Path]::Combine($GameSessionPath,([string]$file.path).Replace('/',[IO.Path]::DirectorySeparatorChar));Length=[Convert]::FromBase64String([string]$file.bytes).LongLength;LastWriteTimeUtc=[datetime]$file.lastWriteTimeUtc;LastWriteTime=([datetime]$file.lastWriteTimeUtc).ToLocalTime();Observation=$file}
}
function Get-GmDaemonTreeFiles {
    param([string]$Path)
    $snapshot=Get-GmDaemonSnapshot -Trees @((ConvertTo-GmDaemonRelativePath $Path))
    if(-not $snapshot.matches){throw (New-GmDaemonReadFailure 'Daemon tree observation changed.' $null)}
    Invoke-GmDaemonSnapshotView $snapshot {foreach($file in $snapshot.files){Get-GmDaemonFileInfo $file.path}}
}

function Remove-GmDaemonObservedFile {
    param($Observation)
    $expected=New-GmDaemonPathMap;$expected.Add([string]$Observation.path,$Observation.hash)
    $result=Invoke-GmDaemonConditionalMutation -Path $Observation.path -Expected $expected -Generation $Observation.generation -Delete
    return [bool]$result.matches
}
