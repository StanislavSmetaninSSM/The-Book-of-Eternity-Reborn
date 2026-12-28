param([string]$RepoRoot,[ValidateSet('late-idle','late-effectful','eof','bad-late-idle')][string]$Scenario)
$ErrorActionPreference='Stop'
. (Join-Path $RepoRoot 'BookOfEternityClient/Launcher/gm_main_operation.ps1')
# Actual stdout timing, no game-state read, no replay or mocked reply.
$start=[Diagnostics.ProcessStartInfo]::new('pwsh')
$start.UseShellExecute=$false
$start.RedirectStandardInput=$true
$start.RedirectStandardOutput=$true
$start.RedirectStandardError=$true
$late='Start-Sleep -Milliseconds 11500; '
$line='{"ok":true,"state":"idle-deferred-before-admission"}'
$command=switch($Scenario){
 'late-idle' {$late+'[Console]::WriteLine('''+$line+''')'}
 'late-effectful' {$late+'[Console]::WriteLine('''+$line+''')'}
 'eof' {'exit 0'}
 'bad-late-idle' {$late+'[Console]::WriteLine(''{broken-json'')'}
}
foreach($arg in @('-NoProfile','-Command',$command)){[void]$start.ArgumentList.Add($arg)}
$child=[Diagnostics.Process]::Start($start)
$readContext=[pscustomobject]@{process=$child;errorRead=$child.StandardError.ReadToEndAsync();pendingRead=$null;
    sequence=0L;lastAction=$(if($Scenario -ceq 'late-effectful'){'command'}else{'idle-observe'});disposed=$false;lost=$false}
$clock=[Diagnostics.Stopwatch]::StartNew()
$answer=$null;$failure=$null
try {
    try{$answer=Read-GmOperationReply $readContext}
    catch{$failure=$_}
    if($Scenario -ceq 'late-idle'){
        if($failure){throw $failure}
        if($answer.state -cne 'idle-deferred-before-admission' -or !$answer.ok -or
           $readContext.lost -or $clock.Elapsed.TotalSeconds -lt 10 -or
           !$readContext.pendingRead.IsCompleted -or $child.Id -le 0){
            throw 'Original late idle reply was not retained exactly once.'
        }
        if(!$child.WaitForExit(5000) -or $child.ExitCode -ne 0){throw 'Original helper did not close normally.'}
    }elseif($Scenario -ceq 'late-effectful'){
        if(!$failure -or !$readContext.lost -or $failure.Exception.Message -notlike '*reply unavailable; no replay*'){
            throw 'Effectful original timeout semantics were changed.'
        }
    }elseif($Scenario -ceq 'eof'){
        if(!$failure -or !$readContext.lost -or $failure.Exception.Message -notlike '*connection lost; no replay*'){
            throw 'Original EOF became a successful idle observation.'
        }
    }else{
        if(!$failure -or $null -ne $answer -or $clock.Elapsed.TotalSeconds -lt 10){
            throw 'Malformed original late data was accepted or never observed.'
        }
    }
}finally{
    Dispose-GmOperationTransport $readContext
}
