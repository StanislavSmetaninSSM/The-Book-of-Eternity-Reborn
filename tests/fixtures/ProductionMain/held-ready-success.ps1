param([Parameter(Mandatory=$true)][string]$GameSessionPath,[Parameter(Mandatory=$true)][string]$Helper)
$ErrorActionPreference='Stop'
. $Helper
$script:bodyInvocations=0
$script:originalContext=$null
Invoke-GmParticipatingConsumer $GameSessionPath {
    $script:bodyInvocations++
    $script:originalContext=$global:BoeMainOperationContext
    Write-GmCanonicalText $GameSessionPath (Join-Path $GameSessionPath 'game_state/control/ready_wait_probe.txt') 'original-ready-once' -Append
} | Out-Null
if($script:bodyInvocations -ne 1 -or $null -eq $script:originalContext.originalClose -or
    !$script:originalContext.closeObserved -or $script:originalContext.closeOutcome -ne 0) {
    throw 'Original waited helper did not establish one body and exact observed close.'
}
@{bodyInvocations=$script:bodyInvocations;originalClose=$script:originalContext.originalClose;
  terminalClose=$script:originalContext.terminalClose;closeObserved=$script:originalContext.closeObserved;
  managedDiagnostic=$script:originalContext.diagnostic}|ConvertTo-Json -Depth 12 -Compress
