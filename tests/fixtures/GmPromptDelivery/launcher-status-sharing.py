"""Actual Linux PowerShell launcher status readers with a separate file holder; no IPC sent."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import time

REPO = Path(__file__).resolve().parents[3]
HOLDER = """
import fcntl,json,os,sys
with open(sys.argv[1], 'w+') as stream:
    json.dump({'helperPid': os.getpid(), 'ready': True, 'GmBridgeEnabled': False}, stream)
    stream.flush()
    fcntl.flock(stream, fcntl.LOCK_EX)
    print('held', flush=True)
    assert sys.stdin.readline().strip() == 'release'
    fcntl.flock(stream, fcntl.LOCK_UN)
    print('released', flush=True)
    sys.stdin.readline()
"""
READER = r"""
param([string]$Launcher,[string]$Session,[string]$Mode)
$ErrorActionPreference = 'Stop'
. (Join-Path (Split-Path -Parent $Launcher) 'gm_main_operation.ps1')
$tokens=$null; $errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($Launcher,[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Launcher source did not parse.'}
$names=@('Read-GameConfig','Get-BridgeStatusPath','Read-BridgeStatusText','Read-BridgeStatus','Test-BridgeHelperAlive','Invoke-BridgeRequest','Invoke-BridgePromptDeliveryCore','Get-BridgePromptContentHash','Invoke-BridgeShutdown','New-BridgeShutdownResult')
foreach($f in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$true)){
    if($f.Name -in $names){. ([scriptblock]::Create($f.Extent.Text))}
}
function Get-ClientRoot { throw 'fixture-before-transport' }
function New-DefaultGmWorkerBridgeProfiles { @() }
function Convert-RetiredCodexLaunchDefaults { param($Config) $Config }
if($Mode -eq 'schedule'){
    function Start-Sleep {
        param([int]$Milliseconds)
        [Console]::WriteLine("wait=$Milliseconds")
        Microsoft.PowerShell.Utility\Start-Sleep -Milliseconds $Milliseconds
    }
}
[Console]::WriteLine('reader-entered')
if($Mode -eq 'config'){
    $result=Read-GameConfig $Session
    @{enabled=$result.GmBridgeEnabled} | ConvertTo-Json -Compress
} elseif($Mode -in @('lookup','schedule')){
    $result=Read-BridgeStatus $Session
    @{statusPresent=$null -ne $result; helperPid=$result.helperPid} | ConvertTo-Json -Compress
} elseif($Mode -eq 'dispatch') {
    Invoke-BridgePromptDeliveryCore -ResolvedSessionPath $Session -Payload @{
        command='DispatchPrompt'; operationId='original-operation'; operationKind='turn'; operationRevision='live';
        inputBindingId='original-binding'; text='Кириллица'; appendEnter=$true
    } | ConvertTo-Json -Depth 6 -Compress
} elseif($Mode -eq 'shutdown') {
    # Exact simulated lookup/open interleaving of the legacy (unbound) path.
    # The RPC reader still opens the real locked file; no process stop is allowed.
    function Read-BridgeStatus { param($Ignored) @{helperPid=1; terminalRunId=$null} }
    function Get-OriginalMainStopExpectation { param($Ignored) $null }
    function Stop-SessionLocalBridgeProcesses { throw 'Unexpected PID fallback' }
    Invoke-BridgeShutdown $Session | ConvertTo-Json -Depth 6 -Compress
} else {
    try { Invoke-BridgeRequest -ResolvedSessionPath $Session -Payload @{command=$(if ($Mode -eq 'unbound') {'sendEnter'} else {'status'})} }
    catch { @{error=$_.Exception.Message} | ConvertTo-Json -Compress }
}
"""


def hold_and_probe(root, mode):
    session = root / mode / 'game_session'
    status = session / ('config.json' if mode == 'config' else 'game_state/control/gm_bridge_status.json')
    status.parent.mkdir(parents=True)
    holder = subprocess.Popen([sys.executable, '-B', '-c', HOLDER, str(status)],
                              stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
    reader = None
    try:
        assert holder.stdout.readline().strip() == 'held'
        reader = subprocess.Popen(['pwsh', '-NoProfile', '-File', str(root / 'probe.ps1'),
                                   str(REPO / 'BookOfEternityClient/Launcher/bookofeternity.ps1'), str(session), mode],
                                  stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
        assert reader.stdout.readline().strip() == 'reader-entered'
        if mode == 'shutdown':
            result, error = reader.communicate(timeout=3)
            assert reader.returncode == 0, error
            result = json.loads(result)
            assert not result['ok'] and result['status'] == 'status-busy' and not result['fallbackUsed']
            print('legacy shutdown: busy pre-IPC refuses without PID fallback or status deletion')
            return
        if mode == 'unbound':
            result, error = reader.communicate(timeout=3)
            assert reader.returncode == 0, error
            assert json.loads(result) == {'error': 'Original bridge status is busy before IPC.'}
            assert holder.poll() is None
            print('unbound mutation: busy refusal before any possible IPC')
            return
        if mode == 'dispatch':
            result, error = reader.communicate(timeout=3)
            assert reader.returncode == 0, error
            delivery = json.loads(result)['promptDelivery']
            assert (delivery['operationId'], delivery['inputBindingId'], delivery['disposition'], delivery['reason']) == (
                'original-operation', 'original-binding', 'not-written', 'busy'), delivery
            assert delivery['contentHash'] == hashlib.sha256('1\nКириллица'.encode('utf-8')).hexdigest().upper()
            assert holder.poll() is None
            print('dispatch: proved busy before any IPC; original identity is retained for source recheck')
            return
        if mode == 'schedule':
            assert reader.stdout.readline().strip() == 'wait=1000', 'First exact busy wait must be one second'
            assert reader.stdout.readline().strip() == 'wait=2000', 'Second exact busy wait must be two seconds'
            assert reader.stdout.readline().strip() == 'wait=4000', 'Third exact busy wait must be four seconds'
        time.sleep(.35)
        assert reader.poll() is None, 'Launcher returned while its original status file was still held'
        holder.stdin.write('release\n')
        holder.stdin.flush()
        assert holder.stdout.readline().strip() == 'released'
        result, error = reader.communicate(timeout=8)
        assert reader.returncode == 0, error
        result = json.loads(result)
        if mode in ('lookup', 'schedule'):
            assert result == {'statusPresent': True, 'helperPid': holder.pid}, result
        elif mode == 'config':
            assert result == {'enabled': False}, result
        else:
            assert result == {'error': 'fixture-before-transport'}, result
        holder.communicate('done\n', timeout=3)
        assert holder.returncode == 0
        print(mode + ': waited for the original status and resumed at the expected boundary')
    finally:
        for process in (reader, holder):
            if process is None:
                continue
            if process.poll() is None:
                process.kill()
                process.wait(timeout=3)
            for stream in (process.stdin, process.stdout, process.stderr):
                if stream is not None:
                    stream.close()


if __name__ == '__main__':
    with tempfile.TemporaryDirectory(prefix='boe-1593-launcher-status-') as temporary:
        root = Path(temporary)
        (root / 'probe.ps1').write_text(READER, encoding='utf-8')
        for mode in (sys.argv[1:] or ('schedule', 'config', 'lookup', 'request', 'dispatch', 'unbound', 'shutdown')):
            hold_and_probe(root, mode)
