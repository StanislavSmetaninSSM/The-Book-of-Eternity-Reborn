# Qualification-only stdio adapter to the shipped public transport client.
# It owns no game authority and implements no named-pipe/FIFO protocol.
param(
    [Parameter(Mandatory = $true)][string]$ClientAssembly,
    [Parameter(Mandatory = $true)][string]$StatusPath
)
$ErrorActionPreference = 'Stop'
# Only read-only diagnostic requests may use the wider observation bound;
# the original mutation/shutdown command budget is unchanged.
function Resolve-FixtureRequestTimeout {
    param($Frame)
    $id = [string]$Frame.id
    $value = $Frame.timeoutMilliseconds
    $payload = ([string]$Frame.payload | ConvertFrom-Json -ErrorAction Stop)
    $maximum = if ($payload.command -cin @('status', 'diagnostics')) { 60000 } else { 12000 }
    if ([string]::IsNullOrEmpty($id) -or ($value -isnot [int] -and $value -isnot [long]) -or
        $value -lt 1 -or $value -gt $maximum) {
        throw 'Invalid fixture request correlation or deadline.'
    }
    return [int]$value
}
# The owning live driver captures this stderr independently. No payload,
# status bytes, paths or provider data are emitted; disabled outside that fixture.
function Write-FixtureRpcPhase {
    param([string]$Id,[string]$Phase)
    $parsed = [Guid]::Empty
    if ($env:BOE_TEST_SHIPPED_RPC_PHASES -cne '1' -or
        -not [Guid]::TryParseExact($Id,'N',[ref]$parsed)) { return }
    try {
        [Console]::Error.WriteLine("BOE_RPC_PHASE $Id $Phase $([Diagnostics.Stopwatch]::GetTimestamp())")
        [Console]::Error.Flush()
    } catch { }
}
$assembly = [IO.Path]::GetFullPath($ClientAssembly)
if ([IO.Path]::GetFileName($assembly) -cne 'BookOfEternityClient.dll' -or -not [IO.File]::Exists($assembly)) {
    throw 'Explicit shipped client assembly is unavailable.'
}
# The driver supplies this package path. Diagnostic status never chooses code.
Add-Type -Path $assembly
[Console]::Out.WriteLine('{"fixtureReady":true}')
[Console]::Out.Flush()
while ($null -ne ($line = [Console]::In.ReadLine())) {
    $id = $null
    try {
        if ([Text.Encoding]::UTF8.GetByteCount($line) -gt 1048576) { throw 'Fixture request bound exceeded.' }
        $frame = $line | ConvertFrom-Json -ErrorAction Stop
        $id = [string]$frame.id
        $timeout = Resolve-FixtureRequestTimeout $frame
        Write-FixtureRpcPhase $id 'status-read-begun'
        $status = [IO.File]::ReadAllText([IO.Path]::GetFullPath($StatusPath))
        Write-FixtureRpcPhase $id 'status-read-finished'
        if ($env:BOE_TEST_SHIPPED_RPC_PHASES -ceq '1') {
            $env:BOE_TEST_SHIPPED_RPC_PHASE_ID = $id
        }
        Write-FixtureRpcPhase $id 'connector-begun'
        $response = [BookOfEternityClient.Services.GmRuntime.BridgeTransportConnector]::RequestAsync(
            $status, [string]$frame.payload, $timeout, [Threading.CancellationToken]::None
        ).GetAwaiter().GetResult()
        Write-FixtureRpcPhase $id 'connector-finished'
        $reply = @{ id = $id; ok = $true; response = $response }
    }
    catch {
        Write-FixtureRpcPhase $id 'original-failure'
        $reply = @{ id = $id; ok = $false; error = $_.Exception.ToString() }
    }
    finally {
        if ($env:BOE_TEST_SHIPPED_RPC_PHASES -ceq '1') {
            $env:BOE_TEST_SHIPPED_RPC_PHASE_ID = $null
        }
    }
    [Console]::Out.WriteLine(($reply | ConvertTo-Json -Depth 5 -Compress))
    [Console]::Out.Flush()
    Write-FixtureRpcPhase $id 'reply-flushed'
}
