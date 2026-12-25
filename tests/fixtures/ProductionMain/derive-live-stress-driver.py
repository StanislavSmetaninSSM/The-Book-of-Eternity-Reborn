"""Generate the isolated 5-turn #1595 test driver from the reviewed exact baseline.
Usage: python3 derive-live-stress-driver.py <fresh output directory> [--final-two-turn-resume].
No provider API or production edits; do not point at a user save.
"""
from pathlib import Path
import hashlib, sys, shutil
fixture=Path(__file__).resolve().parent
repo=fixture.parents[2]
out=Path(sys.argv[1]).resolve()
final_two_turn_resume=len(sys.argv)==3 and sys.argv[2]=='--final-two-turn-resume'
assert (len(sys.argv)==2 or final_two_turn_resume) and out.is_dir() and not any(out.iterdir()), 'Explicit fresh empty scratch output directory required'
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
# Resume only from an actual independently verified cold menu Load of a
# settled prior accepted checkpoint, not from fabricated or edited state.
s=s.replace("relay_mode = len(sys.argv) in (3,4) and sys.argv[2]=='--codex-relay'\nassert relay_mode and len(sys.argv)==3, 'Fresh explicit five-turn relay only'",
"""resume_mode=len(sys.argv)==5 and sys.argv[2]=='--codex-relay-resume'
relay_mode=(len(sys.argv)==3 and sys.argv[2]=='--codex-relay') or resume_mode
assert relay_mode, 'Explicit fresh or exact cold-resume relay only'
resume_previous=json.loads(Path(sys.argv[3]).read_bytes()) if resume_mode else None
cold=json.loads(Path(sys.argv[4]).read_bytes()) if resume_mode else None""")
s=s.replace("base = Path(previous['BasePath']).resolve() if previous else out / 'play'","base = Path(cold['BasePath']).resolve() if resume_mode else out / 'play'")
s=s.replace("else:\n    assert not (session/'config.json').exists() and not (session/'game_state').exists()\nif relay_mode:",
"""elif resume_mode:
    prior=resume_previous['CompletedTurns'][-1]
    assert resume_previous['AcceptedGameTurns']==resume_previous['GenuineActionsSent']==len(resume_previous['CompletedTurns']) and resume_previous['AcceptedGameTurns']>0
    assert resume_previous['LogicalLifecycleVerified'] and resume_previous['RelayExecutionClosed'] and resume_previous['ShutdownAttempts']==1
    assert not any(k.endswith('CleanupFailure') for k in resume_previous)
    assert all(t['ExitCode']==0 and t['EOF'] and t['TermiosRestored'] for t in resume_previous['Terminals'].values())
    original_identity=resume_previous['OriginalRunningRecord']['Identity'];stopped=resume_previous['StoppedRecord']
    assert stopped['Identity']==original_identity and stopped['Disposition']=='Stopped' and stopped['StopEvidence']['Kind']=='OwnedScopeEmpty'
    prior_guard=json.loads((Path(sys.argv[3]).parent/'guardian.json').read_bytes())
    assert prior_guard['echild'] and prior_guard['emergencySignals']==0 and prior_guard['failures']==0 and not prior_guard['deadline']
    cold_guard=json.loads((Path(sys.argv[4]).parent/'guardian.json').read_bytes())
    assert cold_guard['echild'] and cold_guard['driverExitCode']==0 and cold_guard['emergencySignals']==0 and cold_guard['failures']==0 and not cold_guard['deadline']
    assert cold['Success'] and cold['ColdLoadQualified'] and cold['NoFurtherPlayerAction'] and cold['StoryAndArchiveUnchangedAfterFixtureStop']
    assert cold['Turn']==prior['ActualRequest']['turnNumber'] and cold['ArchiveSHA256']==prior['AutosaveArchiveSHA256']
    assert cold['LoadedStorySHA256']==prior['StoryAfterSHA256'] and cold['LoadedJournalSHA256']==prior['JournalSHA256']
    assert sha((session/'stories/chaos_sea.jsonl').read_bytes())==cold['LoadedStorySHA256']
    assert sha((session/'game_state/meta/guardian_thought_journal.json').read_bytes())==cold['LoadedJournalSHA256']
    assert not any((session/x).exists() for x in ('input/turn_request.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json','ready/turn_complete.json','ready/turn_error.json'))
    expected_turn=cold['Turn']+1
    (out/'resume-base.json').write_text(json.dumps({'BasePath':str(base),'ExactColdResultSHA256':sha(Path(sys.argv[4]).read_bytes())}))
else:
    assert not (session/'config.json').exists() and not (session/'game_state').exists()
if relay_mode:""")
s=s.replace("if previous:assert package_manifest==previous['PhasePackage'], 'Immutable relay package changed across phases'","if resume_mode:\n        assert package_manifest['RuntimePins']['BookOfEternityClient/BookOfEternityClient.dll']==cold['RuntimeClientSHA256']==package_manifest['RuntimePins']['BookOfEternityGMBridge/BookOfEternityClient.dll'], 'Exact cold-tested client/bridge changed'\n        old_relay=resume_previous['PhasePackage']['RelayPins']; new_relay=package_manifest['RelayPins']\n        assert set(old_relay)==set(new_relay) and all(new_relay[k]==v for k,v in old_relay.items() if k!='relay-apply-response.ps1'), 'Unrelated maintained relay source changed'")
s=s.replace("if relay_mode and not previous:","if relay_mode and not previous and not resume_mode:",1)
s=s.replace("elif previous:\n    relay_atomic_settings", "elif previous or resume_mode:\n    relay_atomic_settings",1)
s=s.replace("if previous:\n        fresh_main(client,0)","if previous or resume_mode:\n        fresh_main(client,0)",1)
s=s.replace("if previous:\n        old=previous['StoppedRecord']['Identity'];now=record['Identity']","if resume_mode:\n        assert record['Identity']['RunId']!=resume_previous['StoppedRecord']['Identity']['RunId']\n    if previous:\n        old=previous['StoppedRecord']['Identity'];now=record['Identity']",1)
s=s.replace("result['InitialBootstrapRequest']\n", "(resume_previous['CompletedTurns'][-1]['ActualRequest'] if resume_mode else result['InitialBootstrapRequest'])\n",1)
s=s.replace("if result['AcceptedGameTurns']!=expected_turn:","if result['AcceptedGameTurns']!=phase_index:",1)
s=s.replace("    canonical=base/'.boe_runtime/locks/canonical-write.lock'\n    contention={2:[('main',record_path,75)],3:[('canonical',canonical,40)],4:[('main',record_path,55),('canonical',canonical,75)]}\n    for expected_turn,action in enumerate(actions,1):",
"""    canonical=base/'.boe_runtime/locks/canonical-write.lock'
    if resume_mode:
        actions=[
            'Я спрашиваю, что для Элиары означает милость к раненому.',
            'Я прошу объяснить, в чём разница между уважением к прошлому и желанием его изменить.',
            'Я интересуюсь, почему нельзя исцелять другого против его воли.',
            'Я спрашиваю, что Хранительница считает терпением при исцелении.',
            'Я благодарю Элиару и прошу пояснить, зачем человеку оставляют выбор.'
        ]
        first_turn=expected_turn
        contention={first_turn:[('pair',[(canonical,75),(record_path,55)],0)],first_turn+2:[('canonical',canonical,55)],first_turn+3:[('main',record_path,75)]}
        result.update(RetainedWorldContinuation=True,PreviousProbeSHA256=sha(Path(sys.argv[3]).read_bytes()),ExactColdLoadSHA256=sha(Path(sys.argv[4]).read_bytes()))
    else:
        first_turn=1
        contention={2:[('main',record_path,75)],3:[('canonical',canonical,40)],4:[('pair',[(canonical,75),(record_path,55)],0)]}
    for phase_index,action in enumerate(actions,1):
        expected_turn=first_turn+phase_index-1""")
# One complete lock set, with no partial retention while waiting for another
# process. Independent probes now verify every member before action.
a=s.index('def launch_holder(path,index,label,seconds):')
b=s.index('client=bridge=daemon=None;client_wait=False;client_prompt=False',a)
s=s[:a]+"""def launch_holder(path,index,label,seconds):
    folder=out/f'holder-{index}-{label}';folder.mkdir()
    targets=path if isinstance(path,list) else [(path,seconds)]
    args=['/usr/bin/python3',str(out/'hold-lock.py'),'--set',str(folder),json.dumps([(str(p),d) for p,d in targets])]
    process=subprocess.Popen(args,cwd=out)
    holders.append((process,folder))
    observed_processes.append(('contention-'+label,process,process_observer.register(process.pid)))
    until(lambda:(folder/'ready.json').exists() or process.poll() is not None,190,'actual holder set entry')
    if process.poll() is not None:raise RuntimeError('Fixture lock set failed before gameplay action')
    proof=read_json(folder/'ready.json')
    assert proof['Pid']==process.pid and len(proof['Targets'])==len(targets)
    for target,(p,duration) in zip(proof['Targets'],targets):
        assert target['Inode']==p.stat().st_ino and target['Path']==str(p) and target['Duration']==duration
        with p.open('r+b') as probe:
            try:fcntl.flock(probe,fcntl.LOCK_EX|fcntl.LOCK_NB)
            except BlockingIOError:pass
            else:raise RuntimeError('Exact target was not physically held')
    journal.append({'At':elapsed(),'ContentionEstablished':label,'Holder':proof})
    return process,folder
def settled_holder(holder):
    process,folder=holder
    until(lambda:process.poll() is not None,130,'original contention holder exit')
    assert process.returncode==0
    record=read_json(folder/'result.json');expected={t['Path']:t for t in read_json(folder/'ready.json')['Targets']}
    assert len(record['Targets'])==len(expected)
    for t in record['Targets']:
        assert t['SameInode'] and t['SameBytes'] and t['HeldSeconds']>=expected.pop(t['Path'])['Duration']-.5
    assert not expected
    journal.append({'At':elapsed(),'ContentionSettled':folder.name,'Proof':record})
    return record
"""+s[b:]
s=s.replace("if expected_turn==4 and not post_holder_started", "if (expected_turn==4 or (resume_mode and phase_index==3)) and not post_holder_started")
s=s.replace("expected_turn,'target',75))", "expected_turn,'target',75 if phase_index==1 or not resume_mode else 45))")
if final_two_turn_resume:
    # Independent exact cold continuation on a new narrow relay candidate:
    # one staggered pair plus physical journal hold, one clean next move.
    replacements={
        "value[k]!=5 for k in ('AcceptedGameTurns','GenuineActionsSent')":"value[k]!=2 for k in ('AcceptedGameTurns','GenuineActionsSent')",
        "len(value.get('CompletedTurns',[]))!=5 or len({t['ActualRequest']['requestId'] for t in value['CompletedTurns']})!=5":"len(value.get('CompletedTurns',[]))!=2 or len({t['ActualRequest']['requestId'] for t in value['CompletedTurns']})!=2",
        "assert relay_mode, 'Explicit fresh or exact cold-resume relay only'":"assert resume_mode, 'Final follow-up requires exact cold resume only'",
        "'Я спрашиваю, что для Элиары означает милость к раненому.',\n            'Я прошу объяснить, в чём разница между уважением к прошлому и желанием его изменить.',\n            'Я интересуюсь, почему нельзя исцелять другого против его воли.',\n            'Я спрашиваю, что Хранительница считает терпением при исцелении.',\n            'Я благодарю Элиару и прошу пояснить, зачем человеку оставляют выбор.'":"'Я прошу Элиару объяснить, как быть рядом с тем, кто пока не просит помощи.',\n            'Я благодарю за беседу и спрашиваю, почему свидетельство о пережитом важно.'",
        "(expected_turn==4 or (resume_mode and phase_index==3))":"(resume_mode and phase_index==1)",
        "'timeoutMilliseconds':int(seconds*1000)":"'timeoutMilliseconds':int(min(seconds,12)*1000)",
        "fresh(client,'Продолжить',offset)":"fresh(client,'Продолжить',offset,45)",
        "if relay_mode:\n        try:relay_closed=close_relay_execution(relay_queue,6)":"if relay_mode and bridge is not None:\n        try:relay_closed=close_relay_execution(relay_queue,6)",
        "stop=rpc({'command':'shutdown','rootKey':original['rootKey'],'expectedMainIdentity':original},12)":"stop=rpc({'command':'shutdown','rootKey':original['rootKey'],'expectedMainIdentity':original,'operationId':uuid.uuid4().hex,'waitForContention':True},180)",
    }
    for old,new in replacements.items():
        assert s.count(old)==1,('Final follow-up baseline changed',old)
        s=s.replace(old,new)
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
    ('live-stress-hold-lock.py','hold-lock.py'),('live-stress-compose-gm.py','compose-current-gm.py'),('live-stress-cold-load.py','cold-load.py')):
    shutil.copy2(fixture/source_name,out/dest_name)
shutil.copytree(repo/'tools/gm-relay',out/'relay',ignore=shutil.ignore_patterns('__pycache__'))
