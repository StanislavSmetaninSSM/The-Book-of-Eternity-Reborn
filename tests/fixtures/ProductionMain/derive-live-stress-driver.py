"""Generate the isolated 5-turn #1595 test driver from the reviewed exact baseline.
Usage: python3 derive-live-stress-driver.py <fresh output directory>.
No provider API or production edits; do not point at a user save.
"""
from pathlib import Path
import hashlib, sys, shutil
fixture=Path(__file__).resolve().parent
repo=fixture.parents[2]
out=Path(sys.argv[1]).resolve()
assert len(sys.argv)==2 and out.is_dir() and not any(out.iterdir()), 'Explicit fresh empty scratch output directory required'
source=fixture/'live-game-one-turn.py'
assert hashlib.sha256(source.read_bytes()).hexdigest()=='97153dca452bb3705064abab3df5a342154daf8eadf2b760adb3c4619a4577ea', 'Exact baseline changed; review the generator before use'
s=source.read_text()
s=s.replace('import errno, fcntl, hashlib, json, os, pty, re, select, struct, subprocess, sys, termios, time, uuid','import errno, fcntl, hashlib, json, os, pty, re, select, struct, subprocess, sys, termios, time, uuid, zipfile')
s=s.replace("if any(type(value[k]) is not int or value[k]!=1 for k in ('AcceptedGameTurns','GenuineActionsSent','ShutdownAttempts')):return False","if any(type(value[k]) is not int or value[k]!=5 for k in ('AcceptedGameTurns','GenuineActionsSent')) or value.get('ShutdownAttempts')!=1:return False\n        if len(value.get('CompletedTurns',[]))!=5 or len({t['ActualRequest']['requestId'] for t in value['CompletedTurns']})!=5:return False")
s=s.replace("assert len(sys.argv)==2 or controlled_refusal or relay_mode, 'Only explicit supported fixture arguments admitted'", "assert relay_mode and len(sys.argv)==3, 'Fresh explicit five-turn relay only'")
s=s.replace('def relay_response_evidence(queue,request_bytes,binding,session_path,narrative,baseline=None):','def relay_response_evidence(queue,request_bytes,binding,session_path,narrative,baseline=None,prior_folders=()):')
s=s.replace("for folder in sorted(queue.glob('request-*'),key=lambda p:int(p.name.split('-')[1])):","for folder in sorted(set(queue.glob('request-*'))-set(prior_folders),key=lambda p:int(p.name.split('-')[1])):",1)
s=s.replace('(720,660,680,600) if relay_mode','(2700,2600,2640,950) if relay_mode')
s=s.replace("str(600 if relay_mode else 180)","str(1200 if relay_mode else 180)")
s=s.replace('def current_request(offset):\n    global client_failure_offset\n    phase=PhaseWait(time.monotonic(),start+work_seconds)','def current_request(offset,stress=False):\n    global client_failure_offset\n    phase=PhaseWait(time.monotonic(),start+work_seconds,idle_seconds=180 if stress else 45)')
s=s.replace("client=bridge=daemon=None;client_wait=False;client_prompt=False","""holders=[]
def launch_holder(path,index,label,seconds):
    folder=out/f'holder-{index}-{label}';folder.mkdir()
    process=subprocess.Popen(['/usr/bin/python3',str(out/'hold-lock.py'),str(path),str(folder),str(seconds)],cwd=out)
    holders.append((process,folder))
    observed_processes.append(('contention-'+label,process,process_observer.register(process.pid)))
    until(lambda:(folder/'ready.json').exists() or process.poll() is not None,5,'actual holder entry')
    assert process.poll() is None
    proof=read_json(folder/'ready.json')
    assert proof['Inode']==path.stat().st_ino and proof['Pid']==process.pid
    with path.open('r+b') as probe:
        try:fcntl.flock(probe,fcntl.LOCK_EX|fcntl.LOCK_NB)
        except BlockingIOError:pass
        else:raise RuntimeError('Exact target was not physically held')
    journal.append({'At':elapsed(),'ContentionEstablished':label,'Holder':proof})
    return process,folder
def settled_holder(holder):
    process,folder=holder
    until(lambda:process.poll() is not None,90,'original contention holder exit')
    assert process.returncode==0
    record=read_json(folder/'result.json');assert record['SameInode'] and record['SameBytes']
    assert record['HeldSeconds']>=read_json(folder/'ready.json')['Duration']-.5
    journal.append({'At':elapsed(),'ContentionSettled':folder.name,'Proof':record})
    return record
client=bridge=daemon=None;client_wait=False;client_prompt=False""")
start=s.index("    story=session/'stories/chaos_sea.jsonl';story_before=story.read_bytes()")
end=s.index('    # The shared finally performs client exit',start)
block=s[start:end]
# Per-turn original queue/snapshot, and current delivery only.
block=block.replace("    provider_bridge_offset=len(bridge.capture)","    provider_bridge_offset=len(bridge.capture)\n    prior_folders=set(relay_queue.glob('request-*'))\n    result.pop('OriginalTurnDelivery',None);result.pop('RepairDeliveries',None)\n    turn_holders=[]\n    for label,path,seconds in contention.get(expected_turn,[]):\n        turn_holders.append(launch_holder(path,expected_turn,label,seconds))")
block=block.replace("result['GenuineActionsSent']=1","result['GenuineActionsSent']+=1")
block=block.replace("current_request(offset)","current_request(offset,bool(turn_holders))")
block=block.replace("prior_request=previous['ActualRequest'] if previous else result['InitialBootstrapRequest']","prior_request=result['CompletedTurns'][-1]['ActualRequest'] if result['CompletedTurns'] else result['InitialBootstrapRequest']")
block=block.replace("(out/'actual-turn-request.json')","(out/f'actual-turn-request-{expected_turn}.json')")
block=block.replace("baseline=out/'original-baseline'","baseline=out/f'original-baseline-{expected_turn}'")
block=block.replace("    next_status_at=0.0","    next_status_at=0.0;post_holder_started=False")
block=block.replace("        pump(.2)","        pump(.2)\n        if expected_turn==4 and not post_holder_started and (out/f'gm-authored-turn-{expected_turn}.json').exists():\n            turn_holders.append(launch_holder(session/'game_state/meta/guardian_thought_journal.json',expected_turn,'target',75))\n            post_holder_started=True",1)
block=block.replace("next_status_at=time.monotonic()+1.0","next_status_at=time.monotonic()+(60.0 if (result.get('OriginalTurnDelivery') and any((q/'started.json').exists() for q in set(relay_queue.glob('request-*'))-prior_folders)) else 1.0)")
block=block.replace("        retain_turn_delivery(result,refused,result['OriginalRunningStatus']['status']['inputBindingId'])\n","")
block=block.replace("            for queued in relay_queue.glob('request-*'):","            for queued in set(relay_queue.glob('request-*'))-prior_folders:")
block=block.replace("                if refused and refused.get('disposition')=='submission-observed' and refused.get('contentHash')==expected and not (queued/'dispatch.json').exists():\n                    (queued/'dispatch.json').write_text(json.dumps(refused,indent=2)+'\\n')","                if refused and refused.get('disposition')=='submission-observed' and refused.get('contentHash')==expected:\n                    retain_turn_delivery(result,refused,result['OriginalRunningStatus']['status']['inputBindingId'])\n                    if not (queued/'dispatch.json').exists():(queued/'dispatch.json').write_text(json.dumps(refused,indent=2)+'\\n')")
block=block.replace("fresh_player(client,offset,10)","fresh_player(client,offset,120)")
block=block.replace("for q in relay_queue.glob('request-*')","for q in set(relay_queue.glob('request-*'))-prior_folders")
block=block.replace("accepted[0]['narrative'],baseline)","accepted[0]['narrative'],baseline,prior_folders)")
block=block.replace("result['AcceptedGameTurns']=1","result['AcceptedGameTurns']+=1")
block=block.replace("    if result['AcceptedGameTurns']!=1:raise TimeoutError('One-turn phase ended without actual game acceptance')","""    if result['AcceptedGameTurns']!=expected_turn:raise TimeoutError('Stress phase ended without actual game acceptance')
    assert result['InputQualified'] and len(result['RelayResponseEvidence'])>=1
    save_dir=session/'saves/autosaves'
    archives=list(save_dir.glob(f'autosave_turn{expected_turn}_*.zip'))
    assert len(archives)==1, f'Expected one current autosave, found {len(archives)}'
    with zipfile.ZipFile(archives[0]) as archive:
        saved_story=archive.read('stories/chaos_sea.jsonl')
        saved_journal=archive.read('game_state/meta/guardian_thought_journal.json')
    assert saved_story==story_after
    journal_after=json.loads(saved_journal.decode('utf-8-sig'))['entries']
    assert len(journal_after)==len(journal_before)+1 and journal_after[:-1]==journal_before
    assert len({e['entryId'] for e in journal_after})==len(journal_after)
    assert saved_journal==(session/'game_state/meta/guardian_thought_journal.json').read_bytes()
    turned={k:result[k] for k in ('ActualRequest','ActualRequestSHA256','RelayResponseEvidence','StoryBeforeSHA256','StoryAfterSHA256','AcceptedStory','InputQualified')}
    turned.update(AutosaveArchiveSHA256=sha(archives[0].read_bytes()),AutosaveStorySHA256=sha(saved_story),JournalSHA256=sha(saved_journal),JournalEntries=len(journal_after),Contention=[settled_holder(h) for h in turn_holders],ElapsedSeconds=elapsed())
    result['CompletedTurns'].append(turned)
    (out/'completed-turns.json').write_text(json.dumps(result['CompletedTurns'],ensure_ascii=False,indent=2))
    print(f'Accepted genuine turn {expected_turn}; elapsed {elapsed()}',flush=True)""")
block=block.replace("    story=session/'stories/chaos_sea.jsonl';story_before=story.read_bytes() if story.exists() else b''","    story=session/'stories/chaos_sea.jsonl';story_before=story.read_bytes() if story.exists() else b''\n    jp=session/'game_state/meta/guardian_thought_journal.json';journal_before=read_json(jp)['entries'] if jp.exists() else []")
prefix="""    result['CompletedTurns']=[]
    actions=[
        'Я осторожно осматриваю берег Моря Хаоса и спрашиваю моего Хранителя, где я оказался.',
        'Я благодарю Элиару и прошу рассказать, какой смысл имеет название её обители.',
        'Я остаюсь на берегу и спрашиваю о воде памяти в Лазарете.',
        'Я спрашиваю, что для Элиары означает милость к раненому.',
        'Я прошу объяснить, в чём разница между уважением к прошлому и желанием его изменить.'
    ]
    canonical=base/'.boe_runtime/locks/canonical-write.lock'
    contention={2:[('main',record_path,75)],3:[('canonical',canonical,40)],4:[('main',record_path,55),('canonical',canonical,75)]}
    for expected_turn,action in enumerate(actions,1):
"""
s=s[:start]+prefix+''.join('    '+line if line.strip() else line for line in block.splitlines(True))+s[end:]
# Stop owned fixture holders on failed run; game command itself is never replayed.
s=s.replace('finally:\n    cleaning=True\n','finally:\n    cleaning=True\n    for holder,folder in holders:\n        if holder.poll() is None:\n            holder.terminate();holder.wait(timeout=5)\n            result.setdefault("FixtureHolderInterruption",[]).append(folder.name)\n',1)
(out/'live-stress-driver.py').write_text(s)
print(len(s))

native=repo/'tests/fixtures/LinuxHost/host-guardian.c'
assert hashlib.sha256(native.read_bytes()).hexdigest()=='f13df154a93195fd4837f33eb45a6e7e8a8fba703bd5d8608e833be619a5b6a5'
c=native.read_text()
c=c.replace('bool relay_turn = argc >= 6 && !strcmp(argv[1], "--relay-turn");','bool relay_turn = argc >= 6 && !strcmp(argv[1], "--relay-turn");\n    bool relay_stress = argc >= 6 && !strcmp(argv[1], "--relay-stress");')
c=c.replace('if (live_turn || relay_turn) { argc--; argv++; }','if (live_turn || relay_turn || relay_stress) { argc--; argv++; }')
c=c.replace('(relay_turn ? 750000 : live_turn ? 300000 : 30000)','(relay_stress ? 2730000 : relay_turn ? 750000 : live_turn ? 300000 : 30000)')
(out/'host-guardian-stress.c').write_text(c)

for source_name,dest_name in (('bridge-request.ps1','bridge-request.ps1'),
    ('live-stress-hold-lock.py','hold-lock.py'),('live-stress-compose-gm.py','compose-current-gm.py')):
    shutil.copy2(fixture/source_name,out/dest_name)
shutil.copytree(repo/'tools/gm-relay',out/'relay',ignore=shutil.ignore_patterns('__pycache__'))
