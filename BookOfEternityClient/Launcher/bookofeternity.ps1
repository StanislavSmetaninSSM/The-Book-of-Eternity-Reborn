param(
    [Parameter(Position = 0)]
    [string]$Command = "",
    [Parameter(Position = 1, ValueFromRemainingArguments = $true)]
    [string[]]$Arguments = @(),
    [string]$SessionPath = ""
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "gm_main_operation.ps1")
. (Join-Path $PSScriptRoot "gm_bridge_request_transport.ps1")

function Get-ClientRoot {
    return (Split-Path $PSScriptRoot -Parent)
}

function Get-RepoRoot {
    return (Split-Path (Get-ClientRoot) -Parent)
}

function Resolve-SessionPath {
    param([string]$RawSessionPath)

    $clientRoot = Get-ClientRoot
    if (-not [string]::IsNullOrWhiteSpace($RawSessionPath)) {
        return (Resolve-Path $RawSessionPath).Path
    }

    $defaultPath = Join-Path $clientRoot "game_session"
    if (Test-Path $defaultPath) {
        return (Resolve-Path $defaultPath).Path
    }

    return $defaultPath
}

function New-DefaultGmWorkerBridgeProfiles {
    $runner = 'BookOfEternityClient/Launcher/gm_worker_cli_runner.ps1'
    $codexWorker = 'codex exec -m gpt-5.6-terra -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox --skip-git-repo-check -'

    return @(
        [ordered]@{
            workerId = "validation_repair_codex"
            displayName = "Codex validation repair"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 180"
            role = "validation-repair"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 210
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("validation-repair")
                readPaths = @("game_state/**", "lore/**", "input/**", "ready/**")
                proposalWritePaths = @("game_state/**", "lore/**", "ready/**")
                proposalOnly = $false
                requiresValidation = $true
            }
        },
        [ordered]@{
            workerId = "narrative_draft_codex"
            displayName = "Codex narrative drafter"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "narrative-draft"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("narrative-draft")
                readPaths = @("game_state/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "analysis_codex"
            displayName = "Codex analysis worker"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "analysis"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("analysis")
                readPaths = @("game_state/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "guardian_abode_content_codex"
            displayName = "Codex Guardian/Abode content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "guardian-abode-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("guardian-abode-content")
                readPaths = @("game_state/meta/guardians.json", "game_state/meta/guardian_projects.json", "game_state/meta/guardian_abode_residents.json", "game_state/meta/abode_power_journal.json", "game_state/meta/chaos_sea_guardian_politics.json", "game_state/meta/afterlife_chronicles.json", "game_state/control/system_guardian_attraction.json", "game_state/control/afterlife_return_guard.json", "game_state/control/progression_schedule.json", "OtherGuides/Afterlife_Contract_Matrix.md", "Examples/E_CLI_Afterlife_Turns.txt")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "soul_content_codex"
            displayName = "Codex soul content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "soul-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("soul-content")
                readPaths = @("game_state/meta/soul_state.json", "game_state/meta/afterlife_chronicles.json", "game_state/meta/afterlife_global_flags.json", "game_state/control/progression_schedule.json", "game_state/control/pending_dice_state.json", "OtherGuides/Afterlife_Contract_Matrix.md", "Examples/E_CLI_Afterlife_Turns.txt")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "inventory_content_codex"
            displayName = "Codex inventory content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "inventory-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("inventory-content")
                readPaths = @("game_state/core/**", "game_state/inventory/**", "game_state/world/**", "game_state/skills/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "skill_content_codex"
            displayName = "Codex skill content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "skill-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("skill-content")
                readPaths = @("game_state/core/**", "game_state/player/**", "game_state/skills/**", "game_state/combat/**", "game_state/world/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        },
        [ordered]@{
            workerId = "npc_content_codex"
            displayName = "Codex NPC content author"
            launchCommand = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$codexWorker`" -TimeoutSeconds 120"
            role = "npc-content"
            enabled = $false
            launchVisibility = "hidden"
            timeoutSeconds = 150
            maxConcurrentTasks = 1
            permissions = [ordered]@{
                taskTypes = @("npc-content")
                readPaths = @("game_state/core/**", "game_state/npcs/**", "game_state/factions/**", "game_state/quests/**", "game_state/world/**", "lore/**", "Rules/**", "TaskGuides/**")
                proposalWritePaths = @()
                proposalOnly = $true
                requiresValidation = $false
            }
        }
    )
}

function Convert-RetiredCodexLaunchDefaults {
    param([object]$Config)

    $retiredModel = 'gpt-5' + '.5'
    $currentMain = 'codex -m gpt-5.6-terra -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox'
    $retiredMainQuoted = "codex -m $retiredModel -c model_reasoning_effort=`"high`" --dangerously-bypass-approvals-and-sandbox"
    $retiredMainUnquoted = "codex -m $retiredModel -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox"

    if ($Config.GmCliLaunchCommand -ceq $retiredMainQuoted -or $Config.GmCliLaunchCommand -ceq $retiredMainUnquoted) {
        $Config.GmCliLaunchCommand = $currentMain
    }

    $currentWorker = 'codex exec -m gpt-5.6-terra -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox --skip-git-repo-check -'
    $retiredWorkerQuoted = "codex exec -m $retiredModel -c model_reasoning_effort=`"high`" --dangerously-bypass-approvals-and-sandbox --skip-git-repo-check -"
    $retiredWorkerEscapedQuoted = $retiredWorkerQuoted.Replace('"', '\"')
    $retiredWorkerUnquoted = "codex exec -m $retiredModel -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox --skip-git-repo-check -"

    $runner = 'BookOfEternityClient/Launcher/gm_worker_cli_runner.ps1'
    $standardWorkerIds = @(
        'analysis_codex',
        'guardian_abode_content_codex',
        'inventory_content_codex',
        'narrative_draft_codex',
        'npc_content_codex',
        'skill_content_codex',
        'soul_content_codex'
    )

    foreach ($profile in @($Config.GmWorkerBridgeProfiles)) {
        if ($null -eq $profile -or [string]::IsNullOrWhiteSpace([string]$profile.LaunchCommand)) {
            continue
        }

        $workerId = [string]$profile.WorkerId
        $runnerTimeout = if ($workerId -ceq 'validation_repair_codex') {
            180
        } elseif ($standardWorkerIds -ccontains $workerId) {
            120
        } else {
            $null
        }
        if ($null -eq $runnerTimeout) {
            continue
        }

        $currentLaunch = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$currentWorker`" -TimeoutSeconds $runnerTimeout"
        $retiredQuotedLaunch = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$retiredWorkerEscapedQuoted`" -TimeoutSeconds $runnerTimeout"
        $retiredUnquotedLaunch = "powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File `"$runner`" -AgentCommand `"$retiredWorkerUnquoted`" -TimeoutSeconds $runnerTimeout"
        if ($profile.LaunchCommand -ceq $retiredQuotedLaunch -or $profile.LaunchCommand -ceq $retiredUnquotedLaunch) {
            $profile.LaunchCommand = $currentLaunch
        }
    }

    return $Config
}

function Read-GameConfig {
    param([string]$ResolvedSessionPath)

    $configPath = Join-Path $ResolvedSessionPath "config.json"
    $defaults = [ordered]@{
        GmBridgeEnabled = $true
        GmBridgeBackend = "ConPTYBridge"
        GmCliLaunchCommand = 'codex -m gpt-5.6-terra -c model_reasoning_effort=high --dangerously-bypass-approvals-and-sandbox'
        GmBridgeShellWorkingDirectory = ""
        GmBridgeAutoStart = $false
        GmBridgePipeNameOverride = ""
        GmWorkerBridgeProfiles = New-DefaultGmWorkerBridgeProfiles
    }

    if (!(Test-Path $configPath)) {
        return [pscustomobject]$defaults
    }

    try {
        $loaded = Get-Content -Path $configPath -Raw -Encoding UTF8 | ConvertFrom-Json
        foreach ($key in @($defaults.Keys)) {
            if ($null -eq $loaded.$key) {
                $loaded | Add-Member -NotePropertyName $key -NotePropertyValue $defaults[$key] -Force
            }
        }
        return (Convert-RetiredCodexLaunchDefaults -Config $loaded)
    }
    catch {
        return [pscustomobject]$defaults
    }
}

function Get-BridgeStatusPath {
    param([string]$ResolvedSessionPath)
    return (Join-Path $ResolvedSessionPath "game_state\control\gm_bridge_status.json")
}

function Test-BridgeHelperAlive {
    param([object]$Status)

    if ($null -eq $Status -or $null -eq $Status.helperPid) {
        return $false
    }

    try {
        $null = Get-Process -Id ([int]$Status.helperPid) -ErrorAction Stop
        return $true
    }
    catch {
        return $false
    }
}

function Read-BridgeStatusText {
    param([string]$StatusPath, [switch]$DeferSharing,[int]$MaximumBytes=0)
    $sharing = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    while ($true) {
        try {
            $stream = [IO.File]::Open($StatusPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, $sharing)
            break
        }
        catch {
            $failure = $_.Exception
            if ($failure -is [Management.Automation.MethodInvocationException]) { $failure = $failure.InnerException }
            if ($failure -is [IO.FileNotFoundException] -or $failure -is [IO.DirectoryNotFoundException]) { return $null }
            $busy = $false
            if ($failure -is [IO.IOException]) {
                if ($PSVersionTable.PSEdition -eq 'Core' -and $IsLinux) {
                    $busy = $failure.HResult -eq 11
                } elseif ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) {
                    $busy = ($failure.HResult -band 0xffff) -in @(32,33)
                }
            }
            if (-not $busy) { throw }
            if ($DeferSharing) {
                $notSent = [IO.IOException]::new('Original bridge status is busy before IPC.', $failure)
                $notSent.Data['BoeBridgeStatusSharingBeforeRequest'] = $true
                throw $notSent
            }
            # An exact sharing failure before opening input is not absence. Stay
            # interruptible, and do not spend the subsequent IPC response budget.
            Start-Sleep -Milliseconds 50
        }
    }

    try {
        if ($MaximumBytes -gt 0) {
            $buffer=[byte[]]::new($MaximumBytes+1);$count=0
            while($count -lt $buffer.Length){$read=$stream.Read($buffer,$count,$buffer.Length-$count);if($read -eq 0){break};$count+=$read}
            if($count -eq 0 -or $count -gt $MaximumBytes){throw 'Original bridge metadata is absent or exceeds its bound.'}
            return [Text.UTF8Encoding]::new($false,$true).GetString($buffer,0,$count)
        }
        $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8, $true, 4096, $true)
        try { return $reader.ReadToEnd() }
        finally { $reader.Dispose() }
    }
    finally { $stream.Dispose() }
}

function Read-BridgeStatus {
    param([string]$ResolvedSessionPath)
    $statusJson = Read-BridgeStatusText (Get-BridgeStatusPath $ResolvedSessionPath)
    if ($null -eq $statusJson) { return $null }

    try {
        $status = $statusJson | ConvertFrom-Json
        if (-not (Test-BridgeHelperAlive $status)) {
            # Stale PID is diagnostic only; retain the file.
            return $null
        }
        return $status
    }
    catch {
        return $null
    }
}

function Invoke-BridgeRequest {
    param(
        [string]$ResolvedSessionPath,
        [hashtable]$Payload,
        [int]$ResponseTimeoutMilliseconds = 5000
    )

    # Retain raw JSON until the shared codec checks duplicate/ambiguous fields.
    # Waiting across endpoint replacement is safe for observations and for an
    # explicitly bound stop/cancel, not for unbound terminal mutations.
    $mayWaitForStatus = $Payload.command -in @('status','diagnostics','promptStatus','cancelPrompt') -or
        ($Payload.command -in @('shutdown','restartShell','restartCli') -and $null -ne $Payload.expectedMainIdentity)
    $statusJson = Read-BridgeStatusText (Get-BridgeStatusPath $ResolvedSessionPath) -DeferSharing:(-not $mayWaitForStatus)
    if ($null -eq $statusJson) { throw "GM bridge status file not found." }
    $status = $statusJson | ConvertFrom-Json -ErrorAction Stop
    if (-not (Test-BridgeHelperAlive $status)) { throw "GM bridge helper is unavailable." }

    $json = $Payload | ConvertTo-Json -Depth 8 -Compress
    if ($PSVersionTable.PSEdition -eq 'Desktop') {
        $receipt = Invoke-BoeBridgeRequestProcess -CodeRoot (Get-ClientRoot) -StatusJson $statusJson -RequestJson $json -TimeoutMilliseconds $ResponseTimeoutMilliseconds
        return $receipt.ResponseJson | ConvertFrom-Json -ErrorAction Stop
    }
    if (-not ('BookOfEternityClient.Services.GmRuntime.BridgeTransportConnector' -as [type])) {
        # Only trusted shipped/build locations, never a path supplied by status.
        $codeRoot = Get-ClientRoot
        $candidates = @(Join-Path $codeRoot 'BookOfEternityClient.dll') + @(@('Debug','Release') | ForEach-Object { Join-Path $codeRoot "bin/$_/net8.0/BookOfEternityClient.dll" })
        $assembly = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if (-not $assembly) { throw 'Built bridge transport client is unavailable.' }
        Add-Type -Path $assembly
    }
    $operation = [BookOfEternityClient.Services.GmRuntime.BridgeTransportConnector]::RequestAsync(
        $statusJson, $json, $ResponseTimeoutMilliseconds, [Threading.CancellationToken]::None)
    # RequestAsync applies actual cancellation to every I/O and closes the one
    # original stream before completing. No pending task survives this call.
    $responseJson = $operation.GetAwaiter().GetResult()
    return $responseJson | ConvertFrom-Json -ErrorAction Stop
}

function Get-BridgePromptContentHash {
    param([object]$Payload)
    $prefix = if ($Payload.appendEnter) { "1`n" } else { "0`n" }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($prefix + [string]$Payload.text))).Replace('-', '') }
    finally { $sha.Dispose() }
}

function Invoke-BridgePromptDelivery {
    param([string]$ResolvedSessionPath, [hashtable]$Payload)
    Invoke-GmParticipatingConsumer $ResolvedSessionPath { Invoke-BridgePromptDeliveryCore -ResolvedSessionPath $ResolvedSessionPath -Payload $Payload }
}

function Invoke-BridgePromptDeliveryCore {
    param([string]$ResolvedSessionPath, [hashtable]$Payload)
    $original = $Payload.Clone()
    function New-LocalDelivery([string]$disposition,[string]$reason) {
        [pscustomobject]@{ ok=$true; promptDelivery=[pscustomobject]@{
            operationId=[string]$original.operationId; operationKind=[string]$original.operationKind;
            operationRevision=[string]$original.operationRevision; inputBindingId=[string]$original.inputBindingId;
            contentHash=(Get-BridgePromptContentHash $original); disposition=$disposition; phase='terminal'; reason=$reason } }
    }
    function Test-ReplyIdentity($response) {
        $d = $response.promptDelivery
        return $d -and $d.operationId -ceq $original.operationId -and $d.operationKind -ceq $original.operationKind -and
            $d.operationRevision -ceq $original.operationRevision -and $d.inputBindingId -ceq $original.inputBindingId -and
            $d.contentHash -ceq (Get-BridgePromptContentHash $original)
    }
    try {
        $response = Invoke-BridgeRequest -ResolvedSessionPath $ResolvedSessionPath -Payload $original
        if ((Test-ReplyIdentity $response) -and $response.promptDelivery.disposition) { return $response }
    } catch {
        # Restore the daemon's opportunity to check the pending hash before the
        # next send instead of hiding a potentially stale prompt behind a wait.
        if ($original.command -ieq 'dispatchPrompt' -and $_.Exception.Data['BoeBridgeStatusSharingBeforeRequest'] -eq $true) {
            return (New-LocalDelivery 'not-written' 'busy')
        }
    }
    # A lost response may only query the original live identity. This never sends another paste/submit.
    if ($original.command -eq 'dispatchPrompt') {
        try {
            $query = $original.Clone(); $query.command = 'promptStatus'
            $response = Invoke-BridgeRequest -ResolvedSessionPath $ResolvedSessionPath -Payload $query
            if ((Test-ReplyIdentity $response) -and $response.promptDelivery.disposition) { return $response }
        } catch { }
    }
    return (New-LocalDelivery 'unknown-outcome' 'transport-or-response-ambiguous')
}

function Assert-BridgeResponseOk {
    param(
        [object]$Response
    )

    if ($null -ne $Response.ok -and -not [bool]$Response.ok) {
        $message = if (-not [string]::IsNullOrWhiteSpace($Response.error)) {
            [string]$Response.error
        } elseif ($null -ne $Response.status -and -not [string]::IsNullOrWhiteSpace($Response.status.lastError)) {
            [string]$Response.status.lastError
        } else {
            "Bridge returned ok=false without an error message."
        }

        throw "GM bridge request failed: $message"
    }
}

function Invoke-BridgeRequestChecked {
    param(
        [string]$ResolvedSessionPath,
        [hashtable]$Payload
    )

    $response = Invoke-BridgeRequest -ResolvedSessionPath $ResolvedSessionPath -Payload $Payload
    Assert-BridgeResponseOk -Response $response
    return $response
}

function Test-ProcessAliveById {
    param([int]$ProcessId)

    try {
        $null = Get-Process -Id $ProcessId -ErrorAction Stop
        return $true
    }
    catch {
        return $false
    }
}

function Get-ProcessDescendantIds {
    param([int[]]$RootProcessIds)

    if ($null -eq $RootProcessIds -or $RootProcessIds.Count -eq 0) {
        return @()
    }

    $allProcesses = @()
    try {
        $allProcesses = @(Get-CimInstance Win32_Process -ErrorAction Stop | Select-Object ProcessId, ParentProcessId)
    }
    catch {
        return @()
    }

    $remainingParents = New-Object System.Collections.Generic.Queue[int]
    $seen = New-Object System.Collections.Generic.HashSet[int]
    foreach ($rootProcessId in $RootProcessIds) {
        if ($rootProcessId -gt 0 -and $seen.Add($rootProcessId)) {
            $remainingParents.Enqueue($rootProcessId)
        }
    }

    $descendants = New-Object System.Collections.Generic.List[int]
    while ($remainingParents.Count -gt 0) {
        $parentId = $remainingParents.Dequeue()
        foreach ($process in $allProcesses) {
            if ([int]$process.ParentProcessId -ne $parentId) {
                continue
            }

            $childId = [int]$process.ProcessId
            if ($childId -le 0 -or -not $seen.Add($childId)) {
                continue
            }

            $descendants.Add($childId)
            $remainingParents.Enqueue($childId)
        }
    }

    return @($descendants)
}

function Get-BridgeTrackedProcessIds {
    param([object]$Status)

    if ($null -eq $Status) {
        return @()
    }

    $rootIds = New-Object System.Collections.Generic.List[int]
    foreach ($name in @("helperPid", "shellPid", "cliProcessId")) {
        $value = $Status.$name
        $processId = 0
        if ($null -ne $value -and [int]::TryParse([string]$value, [ref]$processId) -and $processId -gt 0) {
            $rootIds.Add($processId)
        }
    }

    $descendantIds = @(Get-ProcessDescendantIds -RootProcessIds @($rootIds))
    $combined = @($descendantIds) + @($rootIds)
    return @($combined | Where-Object { $_ -gt 0 -and $_ -ne $PID } | Select-Object -Unique)
}

function Wait-TrackedProcessesExit {
    param(
        [int[]]$ProcessIds,
        [int]$TimeoutMilliseconds = 5000
    )

    $deadline = [DateTimeOffset]::UtcNow.AddMilliseconds($TimeoutMilliseconds)
    do {
        $remaining = @($ProcessIds | Where-Object { Test-ProcessAliveById -ProcessId $_ })
        if ($remaining.Count -eq 0) {
            return @()
        }

        Start-Sleep -Milliseconds 200
    } while ([DateTimeOffset]::UtcNow -lt $deadline)

    return @($ProcessIds | Where-Object { Test-ProcessAliveById -ProcessId $_ })
}

function Stop-SessionLocalBridgeProcesses {
    param([object]$Status)

    $processIds = @(Get-BridgeTrackedProcessIds -Status $Status)
    $stoppedProcessIds = New-Object System.Collections.Generic.List[int]
    foreach ($processId in $processIds) {
        if (-not (Test-ProcessAliveById -ProcessId $processId)) {
            continue
        }

        try {
            Stop-Process -Id $processId -Force -ErrorAction Stop
            $stoppedProcessIds.Add($processId)
        }
        catch {
            # Keep going so the report can include every remaining process.
        }
    }

    $remainingProcessIds = @(Wait-TrackedProcessesExit -ProcessIds $processIds -TimeoutMilliseconds 2000)
    return [pscustomobject][ordered]@{
        processIds = @($processIds)
        stoppedProcessIds = @($stoppedProcessIds)
        remainingProcessIds = @($remainingProcessIds)
    }
}

function Remove-BridgeStatusFileIfStopped {
    param([string]$ResolvedSessionPath)

    $statusPath = Get-BridgeStatusPath $ResolvedSessionPath
    Remove-GmCanonicalFile -SessionPath $ResolvedSessionPath -Path $statusPath
}

function New-BridgeShutdownResult {
    param(
        [string]$ResolvedSessionPath,
        [bool]$Ok,
        [string]$Status,
        [bool]$FallbackUsed,
        [object]$BridgeResponse,
        [object]$ProcessReport,
        [string]$ErrorMessage = ""
    )

    $processIds = if ($null -ne $ProcessReport) { @($ProcessReport.processIds) } else { @() }
    $stoppedProcessIds = if ($null -ne $ProcessReport) { @($ProcessReport.stoppedProcessIds) } else { @() }
    $remainingProcessIds = if ($null -ne $ProcessReport) { @($ProcessReport.remainingProcessIds) } else { @() }

    return [pscustomobject][ordered]@{
        ok = $Ok
        command = "shutdown"
        status = $Status
        sessionPath = $ResolvedSessionPath
        fallbackUsed = $FallbackUsed
        error = $ErrorMessage
        processIds = @($processIds)
        stoppedProcessIds = @($stoppedProcessIds)
        remainingProcessIds = @($remainingProcessIds)
        bridgeResponse = $BridgeResponse
    }
}

function Get-OriginalMainStopExpectation {
    param([string]$SessionPath)
    $root=[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($SessionPath).TrimEnd([IO.Path]::DirectorySeparatorChar))
    $record=Join-Path $root '.boe_runtime/gm-runs/main.json'
    $retained=$global:BoeMainOperationContext.originalClose
    if(-not (Test-Path -LiteralPath $record) -and -not $retained){return $null}
    $identity=if($retained){$retained.identity}else{
        $raw=Read-BridgeStatusText $record -MaximumBytes 65536
        if($null -eq $raw){throw 'Original main record unavailable.'}
        $decoded=$raw | ConvertFrom-Json -ErrorAction Stop
        if($decoded.SchemaVersion -ne 1 -or -not $decoded.Identity){throw 'Original main record unavailable.'}
        $id=$decoded.Identity
        $backend=switch -CaseSensitive ($id.Backend){'WindowsJob'{1};'LinuxSupervisor'{2};default{throw 'Original main backend unavailable.'}}
        [pscustomobject]@{rootKey=$id.RootKey;runId=$id.RunId;generationId=$id.GenerationId;epoch=$id.Epoch;backend=$backend;hostInstanceId=$id.HostInstanceId;bootId=$id.BootId}
    }
    $comparison=if(([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)){[StringComparison]::OrdinalIgnoreCase}else{[StringComparison]::Ordinal}
    if(-not [string]::Equals($identity.rootKey,$root,$comparison)){throw 'Original main root expectation does not match requested session.'}
    return [pscustomobject]@{root=$root;identity=$identity}
}

function Invoke-BridgeShutdown {
    param([string]$ResolvedSessionPath)

    try {$expected=Get-OriginalMainStopExpectation $ResolvedSessionPath}
    catch {return New-BridgeShutdownResult $ResolvedSessionPath $false 'original-stop-unconfirmed' $false $null $null 'Original main expectation unavailable; no PID fallback.'}
    if($expected) {
        try {
            $response=Invoke-BridgeRequest $ResolvedSessionPath @{command='shutdown';rootKey=$expected.root;expectedMainIdentity=$expected.identity;operationId=[guid]::NewGuid().ToString('N');waitForContention=$true}
            Assert-BridgeResponseOk $response
            return New-BridgeShutdownResult $ResolvedSessionPath $true 'original-scoped-stopped' $false $response $null
        } catch {return New-BridgeShutdownResult $ResolvedSessionPath $false 'original-stop-unconfirmed' $false $null $null 'Original scoped stop is unconfirmed; no PID fallback or replay.'}
    }
    $statusBefore = Read-BridgeStatus $ResolvedSessionPath
    if($statusBefore -and $statusBefore.terminalRunId) {
        return New-BridgeShutdownResult $ResolvedSessionPath $false 'original-stop-unconfirmed' $false $null $null 'Owned terminal expectation unavailable; no PID fallback.'
    }
    if ($null -eq $statusBefore) {
        return New-BridgeShutdownResult `
            -ResolvedSessionPath $ResolvedSessionPath `
            -Ok $true `
            -Status "already-stopped" `
            -FallbackUsed $false `
            -BridgeResponse $null `
            -ProcessReport $null
    }

    try {
        $response = Invoke-BridgeRequest -ResolvedSessionPath $ResolvedSessionPath -Payload @{
            command = "shutdown"
        }
        Assert-BridgeResponseOk -Response $response

        $trackedStatus = if ($null -ne $response.status) { $response.status } else { $statusBefore }
        $processIds = @(Get-BridgeTrackedProcessIds -Status $trackedStatus)
        $remainingProcessIds = @(Wait-TrackedProcessesExit -ProcessIds $processIds -TimeoutMilliseconds 5000)
        if ($remainingProcessIds.Count -eq 0) {
            Remove-BridgeStatusFileIfStopped -ResolvedSessionPath $ResolvedSessionPath
            return New-BridgeShutdownResult `
                -ResolvedSessionPath $ResolvedSessionPath `
                -Ok $true `
                -Status "graceful-stopped" `
                -FallbackUsed $false `
                -BridgeResponse $response `
                -ProcessReport ([pscustomobject][ordered]@{
                    processIds = @($processIds)
                    stoppedProcessIds = @()
                    remainingProcessIds = @()
                })
        }

        $fallback = Stop-SessionLocalBridgeProcesses -Status $trackedStatus
        $ok = @($fallback.remainingProcessIds).Count -eq 0
        if ($ok) {
            Remove-BridgeStatusFileIfStopped -ResolvedSessionPath $ResolvedSessionPath
        }

        return New-BridgeShutdownResult `
            -ResolvedSessionPath $ResolvedSessionPath `
            -Ok $ok `
            -Status $(if ($ok) { "fallback-stopped" } else { "fallback-failed" }) `
            -FallbackUsed $true `
            -BridgeResponse $response `
            -ProcessReport $fallback `
            -ErrorMessage "Graceful shutdown did not stop all tracked session-local processes within timeout."
    }
    catch {
        if ($_.Exception.Data['BoeBridgeStatusSharingBeforeRequest'] -eq $true) {
            return New-BridgeShutdownResult $ResolvedSessionPath $false 'status-busy' $false $null $null 'Status is busy; no shutdown request or PID fallback was attempted.'
        }
        $fallback = Stop-SessionLocalBridgeProcesses -Status $statusBefore
        $ok = @($fallback.remainingProcessIds).Count -eq 0
        if ($ok) {
            Remove-BridgeStatusFileIfStopped -ResolvedSessionPath $ResolvedSessionPath
        }

        return New-BridgeShutdownResult `
            -ResolvedSessionPath $ResolvedSessionPath `
            -Ok $ok `
            -Status $(if ($ok) { "fallback-stopped" } else { "fallback-failed" }) `
            -FallbackUsed $true `
            -BridgeResponse $null `
            -ProcessReport $fallback `
            -ErrorMessage $_.Exception.Message
    }
}

function Start-Bridge {
    param(
        [string]$ResolvedSessionPath,
        [bool]$VisibleBridge = $false
    )

    # Linux production admission is decided by the retained main-owner guard
    # and its durable record, never a PID from a different command namespace.
    # Preserve the existing advisory PID path and ordering on other platforms.
    if (-not ($PSVersionTable.PSEdition -eq 'Core' -and $IsLinux)) {
        $status = Read-BridgeStatus $ResolvedSessionPath
        if ($status -and $status.helperPid) {
            try {
                $proc = Get-Process -Id ([int]$status.helperPid) -ErrorAction Stop
                Write-Host "GM bridge already running (pid=$($proc.Id))." -ForegroundColor Yellow
                return
            }
            catch {
                # stale status file, continue
            }
        }
    }

    $config = Read-GameConfig $ResolvedSessionPath
    $pipeName = if (-not [string]::IsNullOrWhiteSpace($config.GmBridgePipeNameOverride)) {
        $config.GmBridgePipeNameOverride
    } else {
        "boe-gmbridge-" + [guid]::NewGuid().ToString("N")
    }

    $repoRoot = Get-RepoRoot
    if (-not ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)) {
        if (-not $VisibleBridge -or [Console]::IsInputRedirected) { throw 'Linux owned main requires start-bridge visible in a caller-supplied foreground terminal.' }
        $assembly = Join-Path $repoRoot 'BookOfEternityGMBridge/BookOfEternityGMBridge.dll'
        if (-not (Test-Path -LiteralPath $assembly)) { throw 'Packaged bridge is unavailable; player startup does not compile it.' }
        & dotnet $assembly --host --sessionPath $ResolvedSessionPath --pipeName $pipeName
        if ($LASTEXITCODE -ne 0) { throw "Packaged bridge exited with code $LASTEXITCODE." }
        return
    }
    $projectPath = Join-Path $repoRoot "BookOfEternityGMBridge\BookOfEternityGMBridge.csproj"
    if (!(Test-Path $projectPath)) {
        throw "Bridge project not found: $projectPath"
    }

    $bridgeExe = Join-Path $repoRoot "BookOfEternityGMBridge\bin\Debug\net8.0\BookOfEternityGMBridge.exe"
    $bridgeCommand = if (Test-Path $bridgeExe) {
        'Set-Location "{0}"; & "{1}" --host --sessionPath "{2}" --pipeName "{3}"' -f $repoRoot, $bridgeExe, $ResolvedSessionPath, $pipeName
    }
    else {
        'Set-Location "{0}"; dotnet run --project "{1}" -- --host --sessionPath "{2}" --pipeName "{3}"' -f $repoRoot, $projectPath, $ResolvedSessionPath, $pipeName
    }
    $hostScriptTemplate = @'
$ErrorActionPreference = 'Stop'
try {{
    {0}
}}
catch {{
    Write-Host ''
    Write-Host 'Bridge startup failed:' -ForegroundColor Red
    Write-Host $_ -ForegroundColor Red
}}
'@
    $hostScript = $hostScriptTemplate -f $bridgeCommand
    $encodedHostScript = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($hostScript))

    $windowStyle = if ($VisibleBridge) { "Normal" } else { "Hidden" }
    $bridgeHostArguments = @()
    if ($VisibleBridge) {
        $bridgeHostArguments += "-NoExit"
    }
    $bridgeHostArguments += @("-ExecutionPolicy", "Bypass", "-EncodedCommand", $encodedHostScript)

    Start-Process -FilePath "powershell.exe" `
        -ArgumentList $bridgeHostArguments `
        -WorkingDirectory $repoRoot `
        -WindowStyle $windowStyle | Out-Null

    if ($VisibleBridge) {
        Write-Host "GM bridge starting in a visible console window..." -ForegroundColor Green
    }
    else {
        Write-Host "GM bridge starting in a hidden console window. Use status/diagnostics to inspect it." -ForegroundColor Green
    }
}

function ConvertTo-PowerShellSingleQuotedLiteral {
    param([string]$Value)
    return "'" + ($Value -replace "'", "''") + "'"
}

function Start-Daemon {
    param(
        [string]$ResolvedSessionPath,
        [string[]]$DaemonArguments
    )

    $visibleDaemon = $false
    $autoPaste = $true
    $turnTimeout = 900
    $pasteMode = "RightClick"
    $basePath = Split-Path $ResolvedSessionPath -Parent
    $logFile = Join-Path $basePath "daemon.log"

    for ($index = 0; $index -lt $DaemonArguments.Count; $index++) {
        $arg = $DaemonArguments[$index]
        if ([string]::Equals($arg, "visible", [System.StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals($arg, "-visible", [System.StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals($arg, "--visible", [System.StringComparison]::OrdinalIgnoreCase)) {
            $visibleDaemon = $true
            continue
        }

        if ([string]::Equals($arg, "--no-autopaste", [System.StringComparison]::OrdinalIgnoreCase)) {
            $autoPaste = $false
            continue
        }

        if ([string]::Equals($arg, "--timeout", [System.StringComparison]::OrdinalIgnoreCase)) {
            if ($index + 1 -ge $DaemonArguments.Count) {
                throw "Missing value for --timeout."
            }
            $turnTimeout = [int]$DaemonArguments[++$index]
            continue
        }

        if ([string]::Equals($arg, "--log", [System.StringComparison]::OrdinalIgnoreCase)) {
            if ($index + 1 -ge $DaemonArguments.Count) {
                throw "Missing value for --log."
            }
            $logFile = $DaemonArguments[++$index]
            continue
        }

        if ([string]::Equals($arg, "--paste-mode", [System.StringComparison]::OrdinalIgnoreCase)) {
            if ($index + 1 -ge $DaemonArguments.Count) {
                throw "Missing value for --paste-mode."
            }
            $pasteMode = $DaemonArguments[++$index]
            if (@("RightClick", "ShiftInsert", "CtrlV") -notcontains $pasteMode) {
                throw "Unsupported --paste-mode '$pasteMode'."
            }
            continue
        }

        throw "Unknown start-daemon argument: $arg"
    }

    $daemonScript = Join-Path (Get-ClientRoot) "game_master_daemon.ps1"
    if (!(Test-Path $daemonScript)) {
        throw "GM daemon script not found: $daemonScript"
    }

    if (-not ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT)) {
        if (-not $visibleDaemon -or [Console]::IsInputRedirected) { throw 'Linux daemon requires start-daemon visible in its own caller-supplied terminal.' }
        # Foreground in this separate terminal; never share the bridge keyboard.
        $daemonArgs = @('-NoLogo','-NoProfile','-File',$daemonScript,'-GameSessionPath',$ResolvedSessionPath,'-PasteMode',$pasteMode,'-TurnTimeout',[string]$turnTimeout,'-LogFile',$logFile)
        if ($autoPaste) { $daemonArgs += '-AutoPaste' }
        & pwsh @daemonArgs
        if ($LASTEXITCODE -ne 0) { throw "Daemon exited with code $LASTEXITCODE." }
        return
    }

    $daemonInvocation = "& {0} -GameSessionPath {1} -PasteMode {2} -TurnTimeout {3} -LogFile {4}" -f `
        (ConvertTo-PowerShellSingleQuotedLiteral $daemonScript),
        (ConvertTo-PowerShellSingleQuotedLiteral $ResolvedSessionPath),
        (ConvertTo-PowerShellSingleQuotedLiteral $pasteMode),
        $turnTimeout,
        (ConvertTo-PowerShellSingleQuotedLiteral $logFile)

    if ($autoPaste) {
        $daemonInvocation += " -AutoPaste"
    }

    $hostScript = @"
`$ErrorActionPreference = 'Stop'
$daemonInvocation
"@
    $encodedHostScript = [Convert]::ToBase64String([System.Text.Encoding]::Unicode.GetBytes($hostScript))
    $windowStyle = if ($visibleDaemon) { "Normal" } else { "Hidden" }

    $process = Start-Process -FilePath "powershell.exe" `
        -ArgumentList @("-NoLogo", "-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand", $encodedHostScript) `
        -WorkingDirectory (Get-RepoRoot) `
        -WindowStyle $windowStyle `
        -PassThru

    [pscustomobject]@{
        ok = $true
        daemonPid = $process.Id
        sessionPath = $ResolvedSessionPath
        logFile = $logFile
        visible = $visibleDaemon
        autoPaste = $autoPaste
        turnTimeout = $turnTimeout
    } | ConvertTo-Json -Depth 4
}

function Invoke-PrepareTurn {
    param(
        [string]$ResolvedSessionPath,
        [string[]]$PrepareArguments
    )

    if ($PSVersionTable.PSVersion.Major -lt 7) {
        throw 'prepare-turn requires PowerShell 7; player startup does not install it.'
    }
    $clientRoot = Get-ClientRoot
    foreach ($name in @('BookOfEternityClient.dll', 'BookOfEternityClient.deps.json', 'BookOfEternityClient.runtimeconfig.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $clientRoot $name) -PathType Leaf)) {
            throw "prepare-turn package resource unavailable: $name. Player startup does not compile or download it."
        }
    }
    $dotnet = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $dotnet) { throw 'prepare-turn dotnet executable is unavailable; requires the .NET 8 runtime.' }
    $runtimes = @(& $dotnet.Source --list-runtimes)
    if ($LASTEXITCODE -ne 0) { throw "prepare-turn runtime discovery failed with exit code $LASTEXITCODE." }
    foreach ($framework in @('Microsoft.NETCore.App', 'Microsoft.AspNetCore.App')) {
        $pattern = '^' + [regex]::Escape($framework) + ' 8\.'
        if (-not ($runtimes | Where-Object { $_ -match $pattern })) {
            throw "prepare-turn requires $framework 8; the existing packaged client runtime is unavailable."
        }
    }
    $basePath = Split-Path $ResolvedSessionPath -Parent
    $assembly = Join-Path $clientRoot 'BookOfEternityClient.dll'
    $clientArguments = @($assembly, $basePath, '--prepare-live-turn') + $PrepareArguments
    & $dotnet.Source @clientArguments
    if ($LASTEXITCODE -ne 0) {
        throw "prepare-turn failed with exit code $LASTEXITCODE; no automatic retry."
    }
}

$resolvedSessionPath = Resolve-SessionPath $SessionPath

switch ($Command.ToLowerInvariant()) {
    "prepare-turn" {
        Invoke-PrepareTurn -ResolvedSessionPath $resolvedSessionPath -PrepareArguments $Arguments
        break
    }
    "start-bridge" {
        $visibleBridge = @($Arguments | Where-Object {
            [string]::Equals($_, "visible", [System.StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals($_, "-visible", [System.StringComparison]::OrdinalIgnoreCase) -or
            [string]::Equals($_, "--visible", [System.StringComparison]::OrdinalIgnoreCase)
        }).Count -gt 0
        Start-Bridge -ResolvedSessionPath $resolvedSessionPath -VisibleBridge $visibleBridge
        break
    }
    "start-daemon" {
        Start-Daemon -ResolvedSessionPath $resolvedSessionPath -DaemonArguments $Arguments
        break
    }
    "status" {
        $status = Read-BridgeStatus $resolvedSessionPath
        if ($null -eq $status) {
            throw "GM bridge status file not found."
        }
        $status | ConvertTo-Json -Depth 8
        break
    }
    "diagnostics" {
        Invoke-BridgeRequestChecked -ResolvedSessionPath $resolvedSessionPath -Payload @{
            command = "diagnostics"
        } | ConvertTo-Json -Depth 8
        break
    }
    "addtext" {
        $text = ($Arguments -join " ")
        Invoke-BridgeRequestChecked -ResolvedSessionPath $resolvedSessionPath -Payload @{
            command = "addText"
            text = $text
        } | ConvertTo-Json -Depth 8
        break
    }
    "sendenter" {
        Invoke-BridgeRequestChecked -ResolvedSessionPath $resolvedSessionPath -Payload @{
            command = "sendEnter"
        } | ConvertTo-Json -Depth 8
        break
    }
    "dispatch-operation" {
        $operation = ($Arguments -join " ") | ConvertFrom-Json -AsHashtable
        Invoke-BridgePromptDelivery -ResolvedSessionPath $resolvedSessionPath -Payload $operation | ConvertTo-Json -Depth 8
        break
    }
    "dispatchprompt" {
        $status = Read-BridgeStatus $resolvedSessionPath
        Invoke-BridgePromptDelivery -ResolvedSessionPath $resolvedSessionPath -Payload @{
            command='dispatchPrompt'; text=($Arguments -join " "); appendEnter=$true;
            operationId=[guid]::NewGuid().ToString('N'); operationKind='automatic'; operationRevision='live';
            inputBindingId=[string]$status.inputBindingId
        } | ConvertTo-Json -Depth 8
        break
    }
    "ready" {
        Invoke-BridgeRequestChecked -ResolvedSessionPath $resolvedSessionPath -Payload @{
            command = "setReady"
            ready = $true
        } | ConvertTo-Json -Depth 8
        break
    }
    "not-ready" {
        Invoke-BridgeRequestChecked -ResolvedSessionPath $resolvedSessionPath -Payload @{
            command = "setReady"
            ready = $false
        } | ConvertTo-Json -Depth 8
        break
    }
    "restart-shell" {
        $expected=Get-OriginalMainStopExpectation $resolvedSessionPath
        if(!$expected){throw 'Original Main expectation is unavailable; restart not sent.'}
        Invoke-BridgeRequestChecked -ResolvedSessionPath $resolvedSessionPath -Payload @{
            command='restartShell'; rootKey=$expected.root; expectedMainIdentity=$expected.identity;
            operationId=[guid]::NewGuid().ToString('N'); waitForContention=$true
        } | ConvertTo-Json -Depth 8
        break
    }
    "shutdown-bridge" {
        Invoke-BridgeShutdown -ResolvedSessionPath $resolvedSessionPath | ConvertTo-Json -Depth 8
        break
    }
    default {
        Write-Host "Usage:" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 -SessionPath <game_session path> prepare-turn --action <text> [--session-id <id>] [--request-id <id>] [--turn-number <n>] [--dice `"1,2,3`"]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 start-bridge [visible] [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 start-daemon [visible] [--timeout <seconds>] [--log <path>] [--paste-mode RightClick|ShiftInsert|CtrlV] [--no-autopaste] [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 status [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 diagnostics [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 addText <text> [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 sendEnter [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 dispatchPrompt <text> [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 ready [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 not-ready [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 restart-shell [-SessionPath <path>]" -ForegroundColor Yellow
        Write-Host "  .\bookofeternity.ps1 shutdown-bridge [-SessionPath <path>]" -ForegroundColor Yellow
        exit 1
    }
}
