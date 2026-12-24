"""Real fixed relay consumer: occupied exact target/witness, no model or game replay."""
import fcntl,hashlib,json,os,subprocess,sys,time,uuid,datetime
from pathlib import Path
repo=Path(__file__).resolve().parents[3]; mode=sys.argv[1]; root=Path(sys.argv[2]);session=root/'game_session'
assert mode in ('target','witness','target-drift','target-malformed')
control=session/'game_state/control'; target=session/'game_state/meta/guardian_thought_journal.json'
sha=lambda b:hashlib.sha256(b).hexdigest()
turn=dict(sessionId='fixture-session',requestId='fixture-request',turnNumber=1)
paths=['input/turn_request.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json','game_state/control/validation_repair_request.json']
for path,value in zip(paths,[turn,turn,{},dict(turn,attempt=1,metadataDiagnosticOnly=False,fullTurnResubmissionRequired=False,errors=['isolated contention'])]):
    p=session/path;p.parent.mkdir(parents=True,exist_ok=True);p.write_text(json.dumps(value))
(session/'game_state/meta/soul_state.json').write_text('{"currentRealm":"Chaos Sea"}')
helper=repo/'BookOfEternityClient/Launcher/GM_Turn_Helper.ps1'
(control/'gm_turn_helper.bootstrap.ps1').write_text(". '"+str(helper)+"'\nInitialize-BoeGmTurnHelper -GameSessionPath '"+str(session)+"'\n")
before=b'{"entries":[' if mode=='target-malformed' else b'{"entries":[]}'; target.write_bytes(before)
target_rel=str(target.relative_to(session))
data={'guardianThoughtJournalUpdates':[{'entryId':'one-fixed-fixture'}]}
packet=dict(Completion='repair',Writes=[dict(Path=target_rel,ExpectedSHA256=sha(before),Data=data)],FilesModified=[target_rel])
request=root/'request.json';response=root/'response.json'
request.write_text(json.dumps(dict(Kind='repair',Witnesses={p:sha((session/p).read_bytes()) for p in paths})))
response.write_text(json.dumps(packet))
held=session/paths[0] if mode=='witness' else target
ready=control/'validation_repair_ready.json';terminal=session/'ready/turn_complete.json'
duration=13 if mode in ('target-drift','target-malformed') else 75
nonce=uuid.uuid4().hex
with held.open('r+b') as handle:
    fcntl.flock(handle,fcntl.LOCK_EX|fcntl.LOCK_NB)
    inode=os.fstat(handle.fileno()).st_ino;start=time.monotonic()
    with held.open('r+b') as probe:
        try:fcntl.flock(probe,fcntl.LOCK_EX|fcntl.LOCK_NB)
        except BlockingIOError:pass
        else:raise AssertionError('Exact original input not physically busy')
    log=root/'consumer.log'
    with log.open('wb') as raw:
        process=subprocess.Popen(['pwsh','-NoProfile','-File',str(repo/'tools/gm-relay/relay-apply-response.ps1'),'-SessionPath',str(session),'-RequestPath',str(request),'-ResponsePath',str(response)],stdout=raw,stderr=subprocess.STDOUT,env={**os.environ,'BOE_MAIN_STOP_DIAGNOSTIC_NONCE':nonce})
        early=False
        try:
            while time.monotonic()-start<duration:
                if process.poll() is not None:early=True;break
                assert not ready.exists() and not terminal.exists()
                assert target.read_bytes()==before
                time.sleep(.25)
            if not early and mode=='target-drift':
                handle.seek(0);handle.truncate();handle.write(b'{"entries":[{"entryId":"changed"}]}');handle.flush();os.fsync(handle.fileno())
            held_seconds=time.monotonic()-start
            assert held.stat().st_ino==inode
        finally:
            fcntl.flock(handle,fcntl.LOCK_UN)
        try:process.wait(timeout=110)
        except subprocess.TimeoutExpired:
            process.kill();process.wait();raise
text=log.read_text(encoding='utf8',errors='replace')
# Preserve causal early direct FileStream failure in RED. This script
# never sends another packet, and does not claim actual game acceptance.
assert not early and held_seconds>=duration-.5,(held_seconds,process.returncode,text[-10000:])
frames=[]
for line in text.splitlines():
    if line.startswith('BOE_MAIN_OPERATION_PS '):
        row=json.loads(line.split(' ',1)[1])
        if row.get('stage')=='dedicated-command-sharing-wait' and row.get('nonce')==nonce:frames.append(row)
assert len(frames)>=2,('Actual dedicated sharing progress missing',text[-10000:])
times=[datetime.datetime.fromisoformat(r['observedAtUtc'].replace('Z','+00:00')) for r in frames]
if duration==75:
    assert (max(times)-min(times)).total_seconds()>=50,'Long actual waiting not witnessed'
if mode=='target-drift':
    assert process.returncode!=0 and not ready.exists() and not terminal.exists()
    assert target.read_bytes()==b'{"entries":[{"entryId":"changed"}]}'
    assert 'GM read witness changed:' in text, text[-10000:]
else:
    assert process.returncode==0, text[-10000:]
    assert json.loads(target.read_bytes())==data and not terminal.exists()
    assert json.loads(ready.read_text())['requestId']==turn['requestId']
print(json.dumps(dict(Mode=mode,HeldSeconds=held_seconds,OriginalConsumerExit=process.returncode,ActualSharingFrames=len(frames),SameInode=True,NoGameModelCalls=True)))
