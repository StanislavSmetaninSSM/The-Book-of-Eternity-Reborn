param([string]$RepoRoot, [string]$Scenario, [string]$OwnedRoot = '', [string]$SessionRoot = '')
$ErrorActionPreference = 'Stop'
$fixtureRoot = if ($OwnedRoot) { $OwnedRoot } else { Join-Path ([IO.Path]::GetTempPath()) ('boe-prompt-ps-' + [guid]::NewGuid().ToString('N')) }
[void][IO.Directory]::CreateDirectory($fixtureRoot)
try {
    $source = Join-Path $RepoRoot 'BookOfEternityClient/game_master_daemon.ps1'
    $tokens = $null; $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile($source, [ref]$tokens, [ref]$errors)
    if ($errors.Count) { throw 'Daemon source parsing failed.' }
    $names = @('Dispatch-WithRetry', 'Send-ToGmBridge', 'Read-GmPromptPending', 'Test-GmPromptSourceCurrent', 'Get-GmPromptContentHash', 'New-GmPromptOperation', 'New-GmPromptDelivery', 'Test-GmPromptDeliveryIdentity', 'Invoke-GmPromptControl', 'Complete-GmPromptDispatch', 'Test-GmPromptDispatchPaused', 'Send-ToCliWindow', 'Process-Turn', 'Process-QteEffectResolutionRequest', 'Process-RepairRequest', 'Process-TerminalProtocolFailureRequest', 'Process-TurnCore', 'Read-QteDaemonEligibility', 'Process-QteEffectResolutionRequestCore', 'Process-RepairRequestCore', 'Process-TerminalProtocolFailureRequestCore')
    foreach ($function in $ast.FindAll({ param($node) $node -is [Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
        if ($function.Name -in $names) { . ([scriptblock]::Create($function.Extent.Text)) }
    }
    # This fixture verifies unchanged T042 delivery identity only. It does not
    # qualify main pins; its controlled file effects remain in fixtureRoot.
    function Invoke-GmParticipatingConsumer {
        param($SessionPath,[scriptblock]$Body)
        $result = & $Body
        if ($result -is [hashtable] -and
            (($Scenario -eq 'terminal-close-unconfirmed' -and $result.TerminalRepairDeferred) -or
             ($Scenario -eq 'ordinary-close-unconfirmed' -and $result.OrdinaryDeferredOperation) -or
             ($Scenario -in @('repair-close-unconfirmed','qte-close-unconfirmed') -and $result.DeferredInputOperation))) {
            throw 'Controlled original consumer close unconfirmed.'
        }
        return $result
    }
    # Delivery-only collaborator: these inert fixture files do not claim storage
    # admission. The real admitted daemon scenarios own that separate evidence.
    function Test-GmDaemonPath {param($Path) Test-Path -LiteralPath $Path}
    function Test-GmDaemonReadFailure {param($Failure) $Failure.Exception.Data.Contains('GmDaemonReadRefused')}
    function Assert-GmNotDaemonReadFailure {param($Failure) if($Failure.Exception.Data.Contains('GmDaemonReadRefused')){throw $Failure}}
    function Write-GmOperationDiagnostic {param($Stage,$Failure,$Context)}
    function Get-GmDaemonFileObservation {
        param($Path)
        if(-not [IO.File]::Exists($Path)){return [pscustomobject]@{kind='Missing';bytes=$null;hash=$null;lastWriteTimeUtc=$null}}
        $bytes=[IO.File]::ReadAllBytes($Path)
        return [pscustomobject]@{kind='File';bytes=[Convert]::ToBase64String($bytes);hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant();lastWriteTimeUtc=[IO.File]::GetLastWriteTimeUtc($Path)}
    }
    function Get-GmDaemonFileBytes {param($Path) if([IO.File]::Exists($Path)){return ,([IO.File]::ReadAllBytes($Path))}}
    function Get-GmDaemonSnapshot {param($Paths) $Paths}
    function Invoke-GmDaemonSnapshotView {param($Snapshot,[scriptblock]$Body) & $Body}

    function Write-GmCanonicalText {param($SessionPath,$Path,$Value,[switch]$Append) if($Append){Add-Content -LiteralPath $Path -Value $Value -Encoding utf8}else{Set-Content -LiteralPath $Path -Value $Value -Encoding utf8}}
    function Remove-GmCanonicalFile {param($SessionPath,$Path) Remove-Item -LiteralPath $Path -ErrorAction SilentlyContinue}
    $script:FixtureErrors = @()
    function Write-Log { param($Message, $Level, $Color) if ($Level -eq 'ERROR') { $script:FixtureErrors += $Message } }
    function Start-Sleep { param($Seconds, $Milliseconds) }
    function New-GmDispatchDiagnostics { param($Status, $Attempts, $BusyRetries, [switch]$Timeout) [pscustomobject]@{ Status=$Status; Attempts=$Attempts; Timeout=[bool]$Timeout } }
    function Get-GameConfig { [pscustomobject]@{ GmBridgeEnabled=$true; GmBridgeBackend='ConPTYBridge' } }
    function Get-GmBridgeStatus { [pscustomobject]@{ ready=$false; inputBindingId='controlled-binding' } }
    if ($Scenario -eq 'terminal-launcher-path') {
        $launcher = Join-Path $RepoRoot 'BookOfEternityClient/Launcher/bookofeternity.ps1'
        $ast = [Management.Automation.Language.Parser]::ParseFile($launcher, [ref]$tokens, [ref]$errors)
        if ($errors.Count) { throw 'Launcher source parsing failed.' }
        $function = $ast.Find({ param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Start-Bridge' }, $true)
        . ([scriptblock]::Create($function.Extent.Text))
        $script:TerminalRepo = Join-Path $fixtureRoot 'inert-repo'
        $project = Join-Path $script:TerminalRepo 'BookOfEternityGMBridge/BookOfEternityGMBridge.csproj'
        $exe = Join-Path $script:TerminalRepo 'BookOfEternityGMBridge/bin/Debug/net8.0/BookOfEternityGMBridge.exe'
        [void][IO.Directory]::CreateDirectory((Split-Path $exe -Parent))
        [IO.File]::WriteAllText($project, '')
        [IO.File]::WriteAllText($exe, '')
        $script:TerminalCommands = @()
        function Read-BridgeStatus { param($Path) $null }
        function Read-GameConfig { param($Path) [pscustomobject]@{ GmBridgePipeNameOverride='inert-pipe' } }
        function Get-RepoRoot { $script:TerminalRepo }
        function Write-Host { param($Object, $ForegroundColor) }
        function Start-Process {
            param($FilePath, $ArgumentList, $WorkingDirectory, $WindowStyle)
            if ($FilePath -ne 'powershell.exe' -or $WorkingDirectory -ne $script:TerminalRepo) { throw 'Unexpected inert launcher invocation.' }
            $index = [array]::IndexOf($ArgumentList, '-EncodedCommand')
            $script:TerminalCommands += [Text.Encoding]::Unicode.GetString([Convert]::FromBase64String($ArgumentList[$index+1]))
        }
        Start-Bridge -ResolvedSessionPath $fixtureRoot
        Remove-Item -LiteralPath $exe
        Start-Bridge -ResolvedSessionPath $fixtureRoot
        [ordered]@{ commands=$script:TerminalCommands } | ConvertTo-Json -Compress
    }
    elseif ($Scenario -eq 'transport-ambiguity') {
        function Ensure-GmBridgeStarted { }
        $script:Calls = 0
        function Send-ToCliWindow {
            param($Message)
            $script:Calls++
            if ($script:Calls -eq 1) { return 'bridge-failed' }
            return 'sent'
        }
        $reply = Dispatch-WithRetry -Message 'controlled prompt' -ReturnDetails
        [ordered]@{ calls=$script:Calls; status=[string]$reply.Status } | ConvertTo-Json -Compress
    }
    elseif ($Scenario -eq 'allow-not-ready') {
        $BridgeControlScript = Join-Path $fixtureRoot 'controlled-launcher.ps1'
        $GameSessionPath = $fixtureRoot
        $env:BOE_PROMPT_FIXTURE_COMMANDS = Join-Path $fixtureRoot 'commands.txt'
        @'
param([string]$Action, [Parameter(ValueFromRemainingArguments=$true)]$Arguments, [string]$SessionPath)
[IO.File]::AppendAllText($env:BOE_PROMPT_FIXTURE_COMMANDS, $Action + "`n")
$payload = ($Arguments -join ' ') | ConvertFrom-Json
[ordered]@{ ok=$true; promptDelivery=[ordered]@{ operationId=$payload.operationId; operationKind=$payload.operationKind;
operationRevision=$payload.operationRevision; inputBindingId=$payload.inputBindingId; contentHash=([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("1`n"+[string]$payload.text)))); disposition='submission-observed' } } | ConvertTo-Json -Compress
'@ | Set-Content -LiteralPath $BridgeControlScript
        function Get-GameConfig { [pscustomobject]@{ GmBridgeEnabled=$true; GmBridgeBackend='ConPTYBridge' } }
        function Ensure-GmBridgeStarted { }
        function Get-GmBridgeStatus { [pscustomobject]@{ ready=$false; inputBindingId='controlled-binding' } }
        function Refresh-GmBridgeReadiness { Get-GmBridgeStatus }
        $null = Send-ToGmBridge -Message 'controlled bootstrap' -AllowNotReady
        [ordered]@{ commands=@([IO.File]::ReadAllLines($env:BOE_PROMPT_FIXTURE_COMMANDS)) } | ConvertTo-Json -Compress
    }
    elseif ($Scenario -like 'late-*' -or $Scenario -in @('normal-complete','normal-timeout','consumed-preexisting','consumed-after-dispatch','typed-retry','repair-revisions','source-replaced','callback-replaced','turn-packet-replaced','autostart-binding','consumer-turn','consumer-qte','consumer-repair','consumer-terminal','terminal-busy','terminal-deferral','terminal-close-unconfirmed','ordinary-busy','ordinary-close-unconfirmed','bridge-disabled-during-dispatch','retained-route-change','repair-busy','qte-busy','repair-close-unconfirmed','qte-close-unconfirmed','qte-status-fault','qte-read-and-status-fault','qte-retained-route-change','qte-malformed-busy','qte-malformed-busy-replaced','qte-idle','connected-pipe','connected-held-pipe','launcher-lost-response')) {
        $BridgeControlScript = Join-Path $fixtureRoot 'controlled-launcher.ps1'
        $GameSessionPath = $fixtureRoot
        $env:BOE_PROMPT_FIXTURE_COMMANDS = Join-Path $fixtureRoot 'commands.txt'
        $env:BOE_PROMPT_FIXTURE_SCENARIO = $Scenario
        $Pending = Join-Path $fixtureRoot 'pending.json'
        $env:BOE_PROMPT_FIXTURE_PENDING = $Pending
        @'
param([string]$Action, [Parameter(ValueFromRemainingArguments=$true)]$Arguments, [string]$SessionPath)
$payload = ($Arguments -join ' ') | ConvertFrom-Json
[IO.File]::AppendAllText($env:BOE_PROMPT_FIXTURE_COMMANDS, ($payload | ConvertTo-Json -Compress) + "`n")
$count = [IO.File]::ReadAllLines($env:BOE_PROMPT_FIXTURE_COMMANDS).Count
$d = if ($env:BOE_PROMPT_FIXTURE_SCENARIO -like 'consumer-*' -or $env:BOE_PROMPT_FIXTURE_SCENARIO -eq 'turn-packet-replaced') { 'unknown-outcome' } else { 'submission-observed' }
$r = 'controlled'
$phase = 'terminal'
if ($env:BOE_PROMPT_FIXTURE_SCENARIO -in @('terminal-busy','terminal-deferral','terminal-close-unconfirmed','ordinary-busy','ordinary-close-unconfirmed','repair-busy','qte-busy','repair-close-unconfirmed','qte-close-unconfirmed','qte-malformed-busy','qte-malformed-busy-replaced') -and $count -eq 1) {
    $d='not-written'; $r='busy'
}
if ($env:BOE_PROMPT_FIXTURE_SCENARIO -like 'qte-malformed-busy*' -and $count -eq 1) { $phase='awaiting-paste' }
if ($env:BOE_PROMPT_FIXTURE_SCENARIO -in @('typed-retry','source-replaced') -and $count -eq 1) { $d='not-written'; $r='busy' }
if ($env:BOE_PROMPT_FIXTURE_SCENARIO -in @('source-replaced','callback-replaced','qte-malformed-busy-replaced') -and $count -eq 1) { [IO.File]::WriteAllText($env:BOE_PROMPT_FIXTURE_PENDING, '{"replaced":true}') }
[ordered]@{ ok=$true; promptDelivery=[ordered]@{ operationId=$payload.operationId; operationKind=$payload.operationKind;
operationRevision=$payload.operationRevision; inputBindingId=$payload.inputBindingId; contentHash=([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes("1`n"+[string]$payload.text)))); disposition=$d; reason=$r; phase=$phase } } | ConvertTo-Json -Compress
'@ | Set-Content -LiteralPath $BridgeControlScript
        function Ensure-GmBridgeStarted { $script:FixtureStarted=$true }
        if ($Scenario -eq 'bridge-disabled-during-dispatch') {
            $script:FixtureBridgeConfigReads=0
            function Get-GameConfig {
                $script:FixtureBridgeConfigReads++
                [pscustomobject]@{GmBridgeEnabled=($script:FixtureBridgeConfigReads -eq 1);GmBridgeBackend='OwnedTerminal'}
            }
        }
        if ($Scenario -in @('retained-route-change','qte-retained-route-change')) {
            $script:FixtureBridgeEnabled=$true
            function Get-GameConfig { [pscustomobject]@{GmBridgeEnabled=$script:FixtureBridgeEnabled;GmBridgeBackend='OwnedTerminal'} }
        }
        if ($Scenario -eq 'autostart-binding') {
            function Get-GmBridgeStatus { if ($script:FixtureStarted) { [pscustomobject]@{ready=$true; inputBindingId='started-binding'} } }
        }
        function Get-TurnRequestKey { param($TurnRequest) if ($Scenario -like 'ordinary-*') { [string]$TurnRequest.requestId } else { 'controlled-turn' } }
        function Test-ObservedTerminalRequestKey { param($Key) ($Scenario -like 'ordinary-*' -and $script:FixtureObserved -ccontains $Key) }
        function Test-TurnRequestHasPendingSnapshotContext { param($TurnRequest) $true }
        function Write-GmExperienceLessons { $script:LessonCalls++ }
        function Get-GmExperiencePromptDigest { '' }
        function Get-FirstMortalBootstrapPrompt { param($TurnRequest) if ($Scenario -eq 'turn-packet-replaced') { [IO.File]::WriteAllText($Pending,'{"replaced":true}') }; '' }
        function Get-CorrelatedTerminalSignal { param($TurnRequest,$CompletionPath,$ErrorPath) $null }
        function Write-GmTrajectoryRecord { param($Dispatch,$ValidationStatus) $script:FixtureTrajectory = $Dispatch.Status; $script:FixtureValidation=$ValidationStatus }
        function Write-DaemonStatus { param($Status,$Reason) }
        function New-GmValidationRepairArtifactWatchState { param($RepairRequest,$DispatchStatus) [pscustomobject]@{ controlled=$true } }
        function Get-GmTrajectoryIssueKinds { param($RequestObject) @() }
        function Get-GmTrajectoryRepairPacketRefs { param($RequestObject) @() }
        function Get-GmTrajectoryValidationDiagnostics { param($RequestObject) '' }
        function Get-GmTrajectoryRepairPacketDiagnostics { param($RequestObject) '' }
        function Test-ProtocolRequestUsesDiagnosticOnlyMetadata { param($RequestObject) $false }
        function Get-QteEffectResolutionRequestKey { param($Request) 'wave-1' }
        function Test-QteEffectResolutionReadyMatchesRequest { param($Request,$ReadyPath) $false }
        function Test-QteEffectResolutionRequestStillCurrent { param($RequestPath,$ExpectedRequestKey) $true }
        function Build-QteEffectResolutionDispatchMessage { param($Request) 'controlled QTE' }
        function Test-GmBridgeReturnedIdleWithoutTerminalSignal { param($ElapsedSeconds) $true }
        $TurnTimeout = 20; $script:BridgeDispatchMaxWaitSeconds=20
        $script:IsProcessing=$false; $script:ErrorCount=0; $script:TurnCount=0
        $script:LastRepairRequestWrite=[datetime]::MinValue; $script:LastTerminalProtocolFailureWrite=[datetime]::MinValue
        $ReadyDir = Join-Path $fixtureRoot 'ready'; [void][IO.Directory]::CreateDirectory($ReadyDir)
        $QteEffectResolutionReadyFile=Join-Path $ReadyDir 'qte.json'
        [IO.File]::WriteAllText($Pending, '{"requestKind":"qte_deferred_effect_resolution","safePacket":{},"sessionId":"fixture","requestId":"request","turnNumber":1,"playerAction":"controlled","waveOrdinal":1,"acceptedSourceTurn":1}')
        $script:FixtureStops=0; $script:FixtureObserved=@(); $script:LessonCalls=0
    if ($Scenario -in @('terminal-deferral','terminal-close-unconfirmed','ordinary-busy','ordinary-close-unconfirmed','repair-busy','qte-busy','repair-close-unconfirmed','qte-close-unconfirmed','qte-malformed-busy')) {
        $TurnTimeout=1; $script:FixtureClock=[datetime]'2026-01-01T00:00:00Z'
        function Get-Date { $script:FixtureClock }
        function Send-ToCliWindow {
            param($Message,$Operation)
            $reply = Send-ToGmBridge -Message $Message -Operation $Operation
            $script:FixtureClock = $script:FixtureClock.AddSeconds(2)
            return $reply
        }
    }
        if ($Scenario -like 'repair-*' -or $Scenario -like 'qte-*') {
            $ValidationRepairArtifactStallReportFile=Join-Path $fixtureRoot 'repair-stall.json'
            function Write-DaemonJsonFileBestEffort { param($Path,$Payload,$Depth) [IO.File]::WriteAllText($Path,($Payload|ConvertTo-Json -Compress)); $true }
        }
        if ($Scenario -in @('qte-busy','qte-close-unconfirmed','qte-malformed-busy','qte-status-fault','qte-read-and-status-fault','qte-retained-route-change')) {
            function Build-QteEffectResolutionDispatchMessage { param($Request) $script:QteMessageBuilds++; "controlled QTE for $($Request.requestId)" }
        }
        if ($Scenario -in @('qte-status-fault','qte-read-and-status-fault')) {
            $script:HoldStatus=$true
            function Test-QteEffectResolutionReadyMatchesRequest {
                if (-not [IO.File]::Exists($env:BOE_PROMPT_FIXTURE_COMMANDS)) { return $false }
                if ($script:HoldStatus -and $Scenario -eq 'qte-read-and-status-fault') {
                    $failure = [IO.IOException]::new('Controlled original QTE read was refused.')
                    $failure.Data['GmDaemonReadRefused']=$true
                    throw $failure
                }
                return $true
            }
            function Write-DaemonStatus {
                param($Status,$Reason)
                if ($script:HoldStatus -and $Reason -eq 'qte_effect_resolution_processing_finished') {
                    throw [IO.IOException]::new('Controlled QTE status publication was refused.')
                }
            }
            function Get-CorrelatedTerminalSignal {
                param($TurnRequest,$CompletionPath,$ErrorPath)
                if ($script:FixtureTerminalReads++ -eq 0) { return $null }
                return [pscustomobject]@{ Path=$CompletionPath; Kind='success'; Signal=[pscustomobject]@{
                    sessionId=$TurnRequest.sessionId; requestId=$TurnRequest.requestId; turnNumber=$TurnRequest.turnNumber; status='success' } }
            }
            function New-GmOutputWithoutTerminalWatchState { @{} }
            function Add-ObservedTerminalRequestKey { param($Key) $script:FixtureObserved += $Key }
            function Wait-CorrelatedValidationRepairRequest { param($TurnRequest,$GraceMilliseconds) $null }
        }
        if ($Scenario -in @('normal-complete','normal-timeout','consumed-preexisting','consumed-after-dispatch')) {
            $TurnTimeout=2; $script:FixtureTerminalReads=0
            function New-GmOutputWithoutTerminalWatchState { @{} }
            function Add-ObservedTerminalRequestKey { param($Key) $script:FixtureObserved += $Key }
            function Wait-CorrelatedValidationRepairRequest { param($TurnRequest,$GraceMilliseconds) $null }
            function Test-GmBridgeReturnedIdleWithoutTerminalSignal { param($ElapsedSeconds) $false }
            function Stop-GmBridgeAfterTurnTimeout { param($TurnRequest,$ElapsedSeconds,$Reason) $script:FixtureStops++; [pscustomobject]@{controlled=$true} }
            function Get-CorrelatedTerminalSignal {
                param($TurnRequest,$CompletionPath,$ErrorPath)
                $script:FixtureTerminalReads++
                if ($Scenario -ne 'normal-timeout' -and ($Scenario -eq 'consumed-preexisting' -or $script:FixtureTerminalReads -gt 1)) {
                    $signal=[pscustomobject]@{sessionId=$TurnRequest.sessionId; requestId=$TurnRequest.requestId; turnNumber=$TurnRequest.turnNumber; status='success'}
                    [IO.File]::WriteAllText($CompletionPath,($signal | ConvertTo-Json -Compress))
                    if ($Scenario -like 'consumed-*') { [IO.File]::Delete($Pending) }
                    return [pscustomobject]@{Path=$CompletionPath; Kind='success'; Signal=$signal}
                }
                return $null
            }
        }
        if ($Scenario -like 'ordinary-*') {
            function New-GmOutputWithoutTerminalWatchState { @{} }
            function Add-ObservedTerminalRequestKey { param($Key) $script:FixtureObserved += $Key }
            function Wait-CorrelatedValidationRepairRequest { param($TurnRequest,$GraceMilliseconds) $null }
            function Get-CorrelatedTerminalSignal {
                param($TurnRequest,$CompletionPath,$ErrorPath)
                if (![IO.File]::Exists($env:BOE_PROMPT_FIXTURE_COMMANDS) -or [IO.File]::ReadAllLines($env:BOE_PROMPT_FIXTURE_COMMANDS).Count -lt 2) { return $null }
                $signal=[pscustomobject]@{sessionId=$TurnRequest.sessionId; requestId=$TurnRequest.requestId; turnNumber=$TurnRequest.turnNumber; status='success'}
                [IO.File]::WriteAllText($CompletionPath,($signal | ConvertTo-Json -Compress))
                return [pscustomobject]@{Path=$CompletionPath; Kind='success'; Signal=$signal}
            }
        }
        if ($Scenario -like 'late-*') {
            function New-GmOutputWithoutTerminalWatchState { @{} }
            function Add-ObservedTerminalRequestKey { param($Key) $script:FixtureObserved += $Key }
            function Start-Sleep { param($Seconds,$Milliseconds) if ($Seconds -eq 1 -and $Scenario -eq 'late-wait') { [IO.File]::WriteAllText($Pending,'{"replaced":true}') } }
            function Test-GmBridgeReturnedIdleWithoutTerminalSignal {
                param($ElapsedSeconds)
                if ($Scenario -eq 'late-idle') { [IO.File]::WriteAllText($Pending,'{"replaced":true}'); return $true }
                return $false
            }
            function Test-GmOutputWithoutTerminalSignal {
                param($ElapsedSeconds,$WatchState)
                if ($Scenario -eq 'late-payload') { [IO.File]::WriteAllText($Pending,'{"replaced":true}') }
                if ($Scenario -in @('late-payload','late-stop-payload')) { return [pscustomobject]@{isStalled=$true; changedFiles=@()} }
                return $null
            }
            function Test-GmBridgeArtifactWritingStall {
                param($ElapsedSeconds,$WatchState)
                if ($Scenario -eq 'late-artifact') { [IO.File]::WriteAllText($Pending,'{"replaced":true}') }
                if ($Scenario -in @('late-artifact','late-stop-artifact')) { return [pscustomobject]@{isStalled=$true} }
                return $null
            }
            function Stop-GmBridgeAfterTurnTimeout {
                param($TurnRequest,$ElapsedSeconds,$Reason)
                $script:FixtureStops++
                if ($Scenario -like 'late-stop-*') { [IO.File]::WriteAllText($Pending,'{"replaced":true}') }
                [pscustomobject]@{ controlled=$true }
            }
            function Write-DaemonJsonFileBestEffort { param($Path,$Payload,$Depth) [IO.File]::WriteAllText($Path,'{}'); $true }
            $OutputWithoutTerminalReportFile=Join-Path $ReadyDir 'payload-report.json'
            $ArtifactWriteStallReportFile=Join-Path $ReadyDir 'artifact-report.json'
            if ($Scenario -eq 'late-stop-timeout') { $TurnTimeout=2 }
        }
        if ($Scenario -in @('connected-pipe','connected-held-pipe','launcher-lost-response')) {
            # Extract real launcher functions; the shim executes no launcher/main startup statements.
            $launcher = Join-Path $RepoRoot 'BookOfEternityClient/Launcher/bookofeternity.ps1'
            # Extract only the ordinary read helper; preserve the controlled consumer.
            $helperPath=Join-Path (Split-Path -Parent $launcher) 'gm_main_operation.ps1'
            $helperAst=[Management.Automation.Language.Parser]::ParseFile($helperPath,[ref]$tokens,[ref]$errors)
            if ($errors.Count) { throw 'Shared read helper source parsing failed.' }
            $open=$helperAst.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Open-GmOrdinaryReadFile'},$true)
            . ([scriptblock]::Create($open.Extent.Text))
            $launcherAst = [Management.Automation.Language.Parser]::ParseFile($launcher, [ref]$tokens, [ref]$errors)
            if ($errors.Count) { throw 'Launcher source parsing failed.' }
            $lnames = @('Get-BridgeStatusPath','Test-BridgeHelperAlive','Read-BridgeStatus','Read-BridgeStatusText','Invoke-BridgeRequest','Invoke-BridgePromptDelivery','Invoke-BridgePromptDeliveryCore','Get-BridgePromptContentHash')
            $defs = $launcherAst.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -in $lnames}, $true)
            foreach ($f in $defs) { . ([scriptblock]::Create($f.Extent.Text)) }
            if ($Scenario -eq 'launcher-lost-response') {
                $script:LauncherCommands=@()
                function Invoke-BridgeRequest {
                    param($ResolvedSessionPath,$Payload)
                    $script:LauncherCommands += $Payload.command
                    if ($Payload.command -eq 'dispatchPrompt') { throw 'Controlled lost response after submit.' }
                    [pscustomobject]@{ ok=$true; promptDelivery=[pscustomobject]@{ operationId=$Payload.operationId; operationKind=$Payload.operationKind;
                        operationRevision=$Payload.operationRevision; inputBindingId=$Payload.inputBindingId; contentHash=(Get-BridgePromptContentHash $Payload); disposition='submission-observed' } }
                }
                $payload = @{command='dispatchPrompt'; text='text'; operationId='lost'; operationKind='turn'; operationRevision='one'; inputBindingId='binding'}
                $reply = Invoke-BridgePromptDelivery -ResolvedSessionPath $fixtureRoot -Payload $payload
                [ordered]@{ commands=$script:LauncherCommands; disposition=$reply.promptDelivery.disposition } | ConvertTo-Json -Compress
            }
            else {
                $GameSessionPath=$SessionRoot
                function Get-GmBridgeStatus { Read-BridgeStatus $GameSessionPath }
                # The real launcher resolves its trusted build root from its
                # installed source path. This function-only shim is relocated;
                # provide that original fixture repository root, never a path
                # taken from the bridge status or the request.
                function Get-ClientRoot { Join-Path $RepoRoot 'BookOfEternityClient' }
                # Function-backed launcher shim still executes the real Send-ToGmBridge invocation and real RPC helpers.
                $shim = "param([string]`$Action,[Parameter(ValueFromRemainingArguments=`$true)]`$Arguments,[string]`$SessionPath)`n"
                $shim += ($defs.Extent.Text -join "`n") + "`n"
                $shim += 'Invoke-BridgePromptDelivery -ResolvedSessionPath $SessionPath -Payload (($Arguments -join " ") | ConvertFrom-Json -AsHashtable) | ConvertTo-Json -Depth 8'
                # Preserve actual newlines; no executable launcher startup copied.
                [IO.File]::WriteAllText($BridgeControlScript,$shim)
                $first=Dispatch-WithRetry -Message 'connected prompt' -PendingPath $Pending -ReturnDetails -MaxWaitSeconds 2
                $second=Dispatch-WithRetry -Message 'connected prompt' -PendingPath $Pending -ReturnDetails -MaxWaitSeconds 2
                [ordered]@{ first=$first.Status; second=$second.Status; firstId=$first.PromptDelivery.operationId; secondId=$second.PromptDelivery.operationId } | ConvertTo-Json -Compress
            }
        }
        else {
            switch ($Scenario) {
                'consumer-turn' { Process-Turn $Pending }
                'turn-packet-replaced' { Process-Turn $Pending }
                'consumer-qte' { Process-QteEffectResolutionRequest $Pending }
                'consumer-repair' { Process-RepairRequest $Pending }
                'consumer-terminal' { Process-TerminalProtocolFailureRequest $Pending; Process-TerminalProtocolFailureRequest $Pending }
                'terminal-busy' {
                    Process-TerminalProtocolFailureRequest $Pending
                    Process-TerminalProtocolFailureRequest $Pending
                }
                'terminal-deferral' {
                    Process-TerminalProtocolFailureRequest $Pending
                    $script:DeferredFirstTick = @([IO.File]::ReadAllLines($env:BOE_PROMPT_FIXTURE_COMMANDS)).Count
                    Process-TerminalProtocolFailureRequest $Pending
                    Process-TerminalProtocolFailureRequest $Pending
                }
                'terminal-close-unconfirmed' {
                    try { Process-TerminalProtocolFailureRequest $Pending }
                    catch { $script:TerminalCloseFailure = $_.Exception.Message }
                    Process-TerminalProtocolFailureRequest $Pending
                }
                'ordinary-busy' {
                    Process-Turn $Pending
                    $script:DeferredFirstTick=@([IO.File]::ReadAllLines($env:BOE_PROMPT_FIXTURE_COMMANDS)).Count
                    $script:FirstBusyReadyFiles=@([IO.Directory]::GetFiles($ReadyDir)).Count
                    $script:FirstBusyErrors=$script:ErrorCount
                    $script:FirstBusyObserved=@($script:FixtureObserved).Count
                    Process-Turn $Pending
                    Process-Turn $Pending
                }
                'ordinary-close-unconfirmed' {
                    try { Process-Turn $Pending }
                    catch { $script:TerminalCloseFailure=$_.Exception.Message }
                    $saved = [IO.File]::ReadAllText($Pending)
                    Process-Turn $Pending
                    $script:DeferredFirstTick=@([IO.File]::ReadAllLines($env:BOE_PROMPT_FIXTURE_COMMANDS)).Count
                    $script:FirstBusyReadyFiles=@([IO.Directory]::GetFiles($ReadyDir)).Count
                    [IO.File]::WriteAllText($Pending,($saved.Replace('"request","turnNumber":1','"new-request","turnNumber":2')))
                    Process-Turn $Pending
                    [IO.File]::WriteAllText($Pending,$saved)
                    Process-Turn $Pending
                }
                'retained-route-change' {
                    $frozen=New-GmPromptOperation -Message 'controlled' -PendingPath $Pending
                    $first=Dispatch-WithRetry -Message 'controlled' -PendingPath $Pending -Operation $frozen -ReturnDetails
                    $script:FixtureBridgeEnabled=$false
                    $second=Dispatch-WithRetry -Message 'controlled' -PendingPath $Pending -Operation $frozen -ReturnDetails
                    $script:FixtureBridgeEnabled=$true
                    $reply=Dispatch-WithRetry -Message 'controlled' -PendingPath $Pending -Operation $frozen -ReturnDetails
                    $script:RouteChangeStatuses=@($first.Status,$second.Status,$reply.Status)
                }
                { $_ -in @('repair-busy','repair-close-unconfirmed','qte-busy','qte-close-unconfirmed','qte-malformed-busy') } {
                    $handle = if ($Scenario -like 'repair-*') { ${function:Process-RepairRequest} } else { ${function:Process-QteEffectResolutionRequest} }
                    $saved = [IO.File]::ReadAllText($Pending)
                    $mtime = [datetime]'2026-01-01T00:00:01Z'
                    [IO.File]::SetLastWriteTimeUtc($Pending,$mtime)
                    try { & $handle $Pending } catch { $script:TerminalCloseFailure=$_.Exception.Message }
                    $script:DeferredFirstTick=@([IO.File]::ReadAllLines($env:BOE_PROMPT_FIXTURE_COMMANDS)).Count
                    $script:FirstBusyErrors=$script:ErrorCount
                    $script:FirstBusyStall=[IO.File]::Exists($ValidationRepairArtifactStallReportFile)
                    $script:FirstBusyWatch=[bool]$script:ActiveValidationRepairWatch
                    & $handle $Pending
                    if ($Scenario -like '*-close-unconfirmed') {
                        $script:AfterOldSource=@([IO.File]::ReadAllLines($env:BOE_PROMPT_FIXTURE_COMMANDS)).Count
                        [IO.File]::WriteAllText($Pending,$saved.Replace('"requestId":"request"','"requestId":"new-request"'))
                        [IO.File]::SetLastWriteTimeUtc($Pending,$mtime)
                        & $handle $Pending
                        [IO.File]::WriteAllText($Pending,$saved)
                        [IO.File]::SetLastWriteTimeUtc($Pending,$mtime)
                        & $handle $Pending
                    }
                    elseif ($Scenario -eq 'repair-busy') { & $handle $Pending }
                }
                'qte-retained-route-change' {
                    $TurnTimeout=1
                    function Set-Clipboard { throw 'A retained QTE may not cross into the clipboard.' }
                    Process-QteEffectResolutionRequest $Pending
                    $script:FixtureBridgeEnabled=$false
                    Process-QteEffectResolutionRequest $Pending
                    $script:FixtureBridgeEnabled=$true
                    Process-QteEffectResolutionRequest $Pending
                }
                'qte-malformed-busy-replaced' {
                    $TurnTimeout=1
                    $saved = [IO.File]::ReadAllText($Pending)
                    Process-QteEffectResolutionRequest $Pending
                    [IO.File]::WriteAllText($Pending,$saved)
                    Process-QteEffectResolutionRequest $Pending
                }
                { $_ -in @('qte-status-fault','qte-read-and-status-fault') } {
                    try { Process-QteEffectResolutionRequest $Pending }
                    catch {
                        $script:StatusFailure=$_.Exception.Message
                        $script:SecondaryStatusFailure=$_.Exception.Data['GmQteStatusFinalizationFailure'].Message
                    }
                    $script:HoldStatus=$false
                    [IO.File]::WriteAllText($Pending,'{"sessionId":"fixture","requestId":"new-ordinary","turnNumber":2,"playerAction":"controlled"}')
                    Process-Turn $Pending
                }
                'qte-idle' { Process-QteEffectResolutionRequest $Pending }
                'repair-revisions' {
                    Process-RepairRequest $Pending
                    [IO.File]::WriteAllText($Pending,'{"requestId":"request","turnNumber":1,"revalidationAttempt":2}')
                    [IO.File]::SetLastWriteTimeUtc($Pending,[datetime]::UtcNow.AddSeconds(1))
                    Process-RepairRequest $Pending
                }
                default { if ($Scenario -like 'late-*' -or $Scenario -in @('normal-complete','normal-timeout','consumed-preexisting','consumed-after-dispatch')) { Process-Turn $Pending } else { $reply=Dispatch-WithRetry -Message 'controlled packet' -PendingPath $Pending -ReturnDetails -MaxWaitSeconds 10 } }
            }
            $commands = if (Test-Path $env:BOE_PROMPT_FIXTURE_COMMANDS) { @([IO.File]::ReadAllLines($env:BOE_PROMPT_FIXTURE_COMMANDS) | ForEach-Object { $_ | ConvertFrom-Json }) } else { @() }
            [ordered]@{ commands=@($commands); status=$reply.Status; pending=[IO.File]::Exists($Pending);
                readyFiles=@([IO.Directory]::GetFiles($ReadyDir)).Count; errors=$script:FixtureErrors; stops=$script:FixtureStops; observed=@($script:FixtureObserved); validation=$script:FixtureValidation;
                terminal=$(if ($Scenario -in @('normal-complete','normal-timeout','consumed-preexisting','consumed-after-dispatch')) { [IO.File]::ReadAllText(@([IO.Directory]::GetFiles($ReadyDir))[0]) | ConvertFrom-Json } else { $null });
                firstBusyReadyFiles=$script:FirstBusyReadyFiles; firstBusyErrors=$script:FirstBusyErrors; firstBusyObserved=$script:FirstBusyObserved;
                firstBusyStall=$script:FirstBusyStall; firstBusyWatch=$script:FirstBusyWatch; afterOldSource=$script:AfterOldSource;
                statusFailure=$script:StatusFailure; secondaryStatusFailure=$script:SecondaryStatusFailure; qteMessageBuilds=[int]$script:QteMessageBuilds;
                routeChangeStatuses=@($script:RouteChangeStatuses); lessonCalls=$script:LessonCalls; turnCount=$script:TurnCount; errorCount=$script:ErrorCount; trajectory=$script:FixtureTrajectory; deferredFirstTick=$script:DeferredFirstTick; terminalCloseFailure=$script:TerminalCloseFailure; processing=$script:IsProcessing; paused=[bool]$script:GmPromptInputPaused } | ConvertTo-Json -Depth 8 -Compress
        }
    }
    else { throw 'Unknown isolated scenario.' }
}
finally {
    [IO.Directory]::Delete($fixtureRoot, $true)
    if ([IO.Directory]::Exists($fixtureRoot)) { throw 'Owned fixture cleanup failed.' }
}
