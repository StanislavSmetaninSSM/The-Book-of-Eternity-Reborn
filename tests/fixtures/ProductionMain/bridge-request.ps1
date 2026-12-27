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
        $status = [IO.File]::ReadAllText([IO.Path]::GetFullPath($StatusPath))
        $response = [BookOfEternityClient.Services.GmRuntime.BridgeTransportConnector]::RequestAsync(
            $status, [string]$frame.payload, $timeout, [Threading.CancellationToken]::None
        ).GetAwaiter().GetResult()
        $reply = @{ id = $id; ok = $true; response = $response }
    }
    catch { $reply = @{ id = $id; ok = $false; error = $_.Exception.ToString() } }
    [Console]::Out.WriteLine(($reply | ConvertTo-Json -Depth 5 -Compress))
    [Console]::Out.Flush()
}
