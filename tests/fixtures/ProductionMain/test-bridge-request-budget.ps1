# Pure fixture budget test: no assembly, connect, game command or process launch.
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot 'bridge-request.ps1'
$tokens = $null; $errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($source,[ref]$tokens,[ref]$errors)
if ($errors.Count) { throw 'Adapter parse errors.' }
$function = @($ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq 'Resolve-FixtureRequestTimeout'}, $true))
if ($function.Count -ne 1) { throw 'Missing exact budget function.' }
. ([scriptblock]::Create($function[0].Extent.Text))
foreach ($test in @(
    @('status',60000,$true), @('diagnostics',60000,$true), @('status',60001,$false),
    @('shutdown',12000,$true), @('shutdown',12001,$false), @('unknown',60000,$false),
    @('status',0,$false), @('status','12000',$false))) {
    $frame = @{ id='original'; payload=(@{command=$test[0]}|ConvertTo-Json -Compress); timeoutMilliseconds=$test[1] }
    $accepted=$false
    try { $result=Resolve-FixtureRequestTimeout $frame; $accepted=$result -eq $test[1] } catch {}
    if ($accepted -ne $test[2]) { throw "Wrong request budget: $($test[0]) / $($test[1])" }
}
Write-Host 'PASS: exact diagnostic budget up to 60s; unchanged 12s mutation bound.'
