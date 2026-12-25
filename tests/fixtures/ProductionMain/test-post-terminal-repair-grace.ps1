param([Parameter(Mandatory)][string]$Daemon)
$ErrorActionPreference='Stop'
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($Daemon,[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Source parse failed'}
$wanted='Wait-CorrelatedValidationRepairRequest'
foreach($name in $wanted){
 $m=@($ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -ceq $name},$false))
 if($m.Count -ne 1){throw "Unexpected function count: $name"}
 . ([scriptblock]::Create($m[0].Extent.Text))
}
$turn=[pscustomobject]@{sessionId='session-control';requestId='request-control';turnNumber=42}
$script:CorrelatedRepairPollMilliseconds=70
function New-GmDaemonReadFailure {param($message,$inner) [IO.IOException]::new($message,$inner)}
function Read-CorrelatedValidationRepairRequest {param($TurnRequest,[ref]$Deferred)
 if($TurnRequest.requestId -cne $turn.requestId){throw 'Wrong turn'}
 $script:calls++
 if(!$script:samples.Count){throw 'Unexpected additional original observation'}
 $sample=$script:samples.Dequeue();$Deferred.Value=$false
 switch($sample){
  'missing' {return $null}
  'busy' {$Deferred.Value=$true;return $null}
  'repair' {return $turn}
  'loss' {throw (New-GmDaemonReadFailure 'Original wire loss' ([IO.EndOfStreamException]::new()))}
  default {throw 'Unknown test sample'}
 }
}
function Run-Row([string]$Name,[object[]]$Rows,[string]$Expect,[int]$Grace=120){
 $script:samples=[Collections.Generic.Queue[string]]::new();foreach($row in $Rows){$script:samples.Enqueue([string]$row)}
 $script:calls=0;$deferred=$false;$wall=[Diagnostics.Stopwatch]::StartNew();$actual=$null
 try{$r=Wait-CorrelatedValidationRepairRequest -TurnRequest $turn -GraceMilliseconds $Grace -Deferred ([ref]$deferred);$actual=if($r){if($r.requestId -cne $turn.requestId){throw 'Wrong repair'};'repair'}elseif($deferred){'deferred'}else{'absent'}}
 catch{if($_.Exception.Message -ceq 'Original wire loss'){$actual='loss'}else{throw}}
 if($actual -cne $Expect -or $script:calls -ne $Rows.Count -or $script:samples.Count){throw "$Name unexpected $actual x$script:calls"}
 if($Expect -ceq 'absent' -and $Grace -gt 0 -and $wall.ElapsedMilliseconds -lt $Grace){throw 'False early grace completion'}
 [ordered]@{name=$Name;outcome=$actual;calls=$script:calls;ms=$wall.ElapsedMilliseconds}
}
@(
 (Run-Row 'first busy yields unknown without another open' @('busy') 'deferred'),
 (Run-Row 'admitted absence followed by busy is still unknown' @('missing','busy') 'deferred'),
 (Run-Row 'a real matching repair has priority' @('missing','repair') 'repair'),
 (Run-Row 'wire loss cannot become absence or optional deferral' @('missing','loss') 'loss'),
 (Run-Row 'two grace intervals require a fresh admitted final read' @('missing','missing','missing') 'absent'),
 (Run-Row 'first matching repair is immediate' @('repair') 'repair'),
 (Run-Row 'zero grace busy is still unknown' @('busy') 'deferred' 0)
)|ConvertTo-Json -Depth 5
$script:samples=[Collections.Generic.Queue[string]]::new();$script:samples.Enqueue('busy');$script:calls=0
try{
 $null=Wait-CorrelatedValidationRepairRequest -TurnRequest $turn -GraceMilliseconds 120
 throw 'Busy observation falsely yielded absence without the deferral channel'
}catch{
 if($_.Exception.Message -cne 'Original repair marker observation deferred; no absence or replay.'){throw}
}
if($script:calls -ne 1 -or $script:samples.Count){throw 'Busy refusal retried the original optional observation'}
[ordered]@{name='missing deferral channel refuses without retry';outcome='refusal';calls=$script:calls}|ConvertTo-Json
