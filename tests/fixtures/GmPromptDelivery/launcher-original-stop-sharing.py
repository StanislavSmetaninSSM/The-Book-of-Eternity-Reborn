"""Actual standalone launcher expectation, physical hold/rename; no IPC or PID stop."""
import fcntl
import json
import os
from pathlib import Path
import select
import subprocess
import sys
import tempfile
import uuid

REPO = Path(__file__).resolve().parents[3]
PROBE = r'''
param($Launcher,$Session,$Mode)
$ErrorActionPreference='Stop'
. (Join-Path (Split-Path -Parent $Launcher) 'gm_main_operation.ps1')
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile($Launcher,[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Launcher parse failure'}
foreach($f in $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]},$true)){
 if($f.Name -in @('Read-BridgeStatusText','Get-OriginalMainStopExpectation')){. ([scriptblock]::Create($f.Extent.Text))}
}
# Observe either the existing actual constructor wait or the new shared
# read-only native helper's original wait pulse. No change to acquisition.
$original=${function:Get-GmNextContentionDelayMilliseconds}
function Get-GmNextContentionDelayMilliseconds {param([long]$Previous) [Console]::Out.WriteLine('actual-wait'); & $original $Previous}
function Write-GmOperationDiagnostic {param($Stage,$ErrorRecord,$Context) if($Stage -ceq 'stop-expectation-original-wait'){[Console]::Out.WriteLine('actual-wait')}}
if($Mode -ceq 'retained'){
 $raw=Get-Content -LiteralPath (Join-Path (Split-Path -Parent $Session) 'retained.json') -Raw|ConvertFrom-Json
 $global:BoeMainOperationContext=[pscustomobject]@{originalClose=[pscustomobject]@{identity=$raw}}
}
try {
 $value=Get-OriginalMainStopExpectation $Session
 [Console]::Out.WriteLine((@{ok=$true;expectation=$value}|ConvertTo-Json -Depth 8 -Compress))
} catch {
 [Console]::Out.WriteLine((@{ok=$false;error=$_.Exception.Message}|ConvertTo-Json -Compress))
}
'''


def record_value(root, epoch=1):
    return {'SchemaVersion': 1, 'Identity': {'RootKey': str(root), 'RunId': uuid.uuid4().hex,
            'GenerationId': uuid.uuid4().hex, 'Epoch': epoch, 'Backend': 'LinuxSupervisor',
            'HostInstanceId': uuid.uuid4().hex, 'BootId': 'fixture-boot'},
            'Disposition': 'Running', 'StopEvidence': None}


def expected_identity(record):
    source = record['Identity']
    return {'rootKey': source['RootKey'], 'runId': source['RunId'], 'generationId': source['GenerationId'],
            'epoch': source['Epoch'], 'backend': 2, 'hostInstanceId': source['HostInstanceId'],
            'bootId': source['BootId']}


def run(mode):
    with tempfile.TemporaryDirectory(prefix='boe-1596-stop-') as d:
        root = Path(d) / 'play'; session = root / 'game_session'; session.mkdir(parents=True)
        path = root / '.boe_runtime/gm-runs/main.json'; path.parent.mkdir(parents=True)
        original = record_value(root); old = json.dumps(original).encode(); path.write_bytes(old)
        (root / 'retained.json').write_text(json.dumps(expected_identity(original)))
        script = Path(d) / 'probe.ps1'; script.write_text(PROBE)
        reader = None
        with path.open('r+b') as holder:
            fcntl.flock(holder, fcntl.LOCK_EX | fcntl.LOCK_NB)
            old_inode = os.fstat(holder.fileno()).st_ino
            with path.open('r+b') as independent:
                try: fcntl.flock(independent, fcntl.LOCK_EX | fcntl.LOCK_NB)
                except BlockingIOError: pass
                else: raise AssertionError('Exact original main record is not held')
            try:
                reader = subprocess.Popen(['pwsh', '-NoProfile', '-File', str(script),
                    str(REPO / 'BookOfEternityClient/Launcher/bookofeternity.ps1'), str(session), mode],
                    stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
                if mode != 'retained':
                    ready = select.select([reader.stdout], [], [], 12)[0]
                    assert ready, 'No actual original sharing observation'
                    line = reader.stdout.readline().strip()
                    assert line == 'actual-wait', line
                    assert reader.poll() is None
                    if mode == 'release':
                        fcntl.flock(holder, fcntl.LOCK_UN)
                    else:
                        displaced = path.with_name('held-original.json'); path.rename(displaced)
                        if mode == 'same-bytes': path.write_bytes(old)
                        elif mode == 'replaced': path.write_text(json.dumps(record_value(root, 2)))
                        assert not path.exists() or path.stat().st_ino != old_inode
                result, error = reader.communicate(timeout=12)
                assert reader.returncode == 0, error
                rows = [x for x in result.splitlines() if x.strip() and x.strip() != 'actual-wait']
                assert len(rows) == 1, rows
                decision = json.loads(rows[0]); holder.seek(0)
                assert holder.read() == old and os.fstat(holder.fileno()).st_ino == old_inode
                if mode in ('release', 'retained'):
                    assert decision['ok'] and decision['expectation'] == {'root': str(root), 'identity': expected_identity(original)}, decision
                else:
                    assert not decision['ok'], ('Occupied original was replaced/removed but read selected a stop target', decision)
                    assert displaced.read_bytes() == old
                    if mode == 'missing': assert not path.exists()
                print(json.dumps({'Case': mode, 'ActualWaitObserved': mode != 'retained', 'OriginalBytesUnchanged': True, 'NoIpcOrStop': True}))
            finally:
                if reader is not None:
                    if reader.poll() is None: reader.kill(); reader.wait(timeout=3)
                    reader.stdout.close(); reader.stderr.close()

if __name__ == '__main__':
    run(sys.argv[1])
