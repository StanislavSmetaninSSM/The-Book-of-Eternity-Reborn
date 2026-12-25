"""Exact cold menu Load, isolated fixture; no gameplay and no ordinary-exit claim."""
import pathlib,subprocess,os,pty,select,termios,fcntl,struct,time,re,json,hashlib,zipfile,sys
out=pathlib.Path(sys.argv[1]).resolve(); base=out/'play'; session=base/'game_session'
client=pathlib.Path(sys.argv[2]).resolve(); turn=int(sys.argv[3])
archives=list((session/'saves/autosaves').glob('*.zip'));assert len(archives)==1
archive=archives[0];assert archive.name.startswith(f'autosave_turn{turn}_')
def digest(p):
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
archive_hash=digest(archive)
with zipfile.ZipFile(archive) as z:
    with z.open('stories/chaos_sea.jsonl') as f: expected=hashlib.file_digest(f,'sha256').hexdigest()
    journal_expected=hashlib.sha256(z.read('game_state/meta/guardian_thought_journal.json')).hexdigest()
    soul_expected=json.loads(z.read('game_state/meta/soul_state.json'))
    story_rows=[json.loads(line) for line in z.read('stories/chaos_sea.jsonl').decode('utf-8-sig').splitlines() if line.strip()]
    assert story_rows[-1]['turn']==turn
master,slave=pty.openpty();fcntl.ioctl(slave,termios.TIOCSWINSZ,struct.pack('HHHH',45,100,0,0));original=termios.tcgetattr(slave)
def own():
    os.setsid();fcntl.ioctl(slave,termios.TIOCSCTTY,0);os.tcsetpgrp(slave,os.getpid())
p=subprocess.Popen(['dotnet',str(client),str(base)],stdin=slave,stdout=slave,stderr=slave,cwd=base,preexec_fn=own)
os.set_blocking(master,False)
capture=bytearray();events=[];started=time.monotonic()
result={'BasePath':str(base),'Turn':turn,'RuntimeClientSHA256':digest(client),'ExpectedJournalSHA256':journal_expected,'ArchiveSHA256':archive_hash,'ExpectedStorySHA256':expected,'SourceArchive':archive.name,'Success':False}
def pump():
    ready,_,_=select.select([master],[],[],.1)
    for fd in ready:
        try:b=os.read(fd,65536)
        except (OSError,BlockingIOError):continue
        if b:
            capture.extend(b)
            with (out/'client.raw').open('ab') as log:log.write(b)
def text(offset=0):
    return re.sub(r'\x1b\[[0-9;?]*[A-Za-z]','',capture[offset:].decode('utf-8',errors='replace')).replace('\r\n','\n')
def wait(pred,budget,label,offset=0):
    end=time.monotonic()+budget
    while True:
        pump();v=text(offset)
        if pred(v):events.append({'At':time.monotonic()-started,'Observed':label});return v
        if p.poll() is not None:raise RuntimeError(f'Client ended before {label}: {p.returncode}')
        if time.monotonic()>end:raise TimeoutError(label)
def send(v,label):
    events.append({'At':time.monotonic()-started,'Sent':label});assert os.write(master,v)==len(v)
try:
    menu=wait(lambda t:'Загрузить профиль' in t and 'Выход' in t,35,'cold main menu')
    m=re.search(r'(\d+)\.\s*[^\r\n]*Загрузить профиль',menu);assert m
    off=len(capture);send((m.group(1)+'\r').encode(),'select observed Load menu index')
    wait(lambda t:'Выберите сохранение:' in t and f'Ход {turn}' in t,45,'exact loaded archive menu row',off)
    end=time.monotonic()+.5
    while time.monotonic()<end:pump()
    off=len(capture);send(b'\r',f'select sole displayed autosave turn{turn}')
    game=wait(lambda t:'Ваш ход' in t and '\n >  ' in t,230,'ordinary cold Load returns current player prompt',off)
    story=session/'stories/chaos_sea.jsonl'
    assert story.exists() and digest(story)==expected and digest(archive)==archive_hash
    soul=json.loads((session/'game_state/meta/soul_state.json').read_bytes())
    assert soul['soulName']==soul_expected['soulName'] and soul['currentRealm']==soul_expected['currentRealm']
    journal=session/'game_state/meta/guardian_thought_journal.json';assert digest(journal)==journal_expected
    result.update(LoadedJournalSHA256=digest(journal),LoadedStorySHA256=digest(story),LoadedStoryBytes=story.stat().st_size,ArchiveUnchanged=True,ExactSoulAndRealm=True,CurrentPlayerPrompt=True)
    assert not any((session/x).exists() for x in ('input/turn_request.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json','ready/turn_complete.json','ready/turn_error.json'))
    result.update(ColdLoadQualified=True,NoFurtherPlayerAction=True,CleanupMode='controlled fixture stop after exact restored player prompt',Success=True)
except Exception as e:result['Failure']=type(e).__name__+': '+str(e)
finally:
    if p.poll() is None:
        p.terminate()
        try:p.wait(5)
        except subprocess.TimeoutExpired:p.kill();p.wait()
    result['ClientExitCode']=p.returncode;result['NormalClientExit']=p.returncode==0
    if result['Success']:
        story=session/'stories/chaos_sea.jsonl'
        result['StoryAndArchiveUnchangedAfterFixtureStop']=digest(story)==expected and digest(archive)==archive_hash and digest(session/'game_state/meta/guardian_thought_journal.json')==journal_expected and not any((session/x).exists() for x in ('input/turn_request.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json','ready/turn_complete.json','ready/turn_error.json'))
        result['Success']=result['StoryAndArchiveUnchangedAfterFixtureStop']
    result['TermiosRestored']=termios.tcgetattr(slave)==original
    os.close(master);os.close(slave)
    (out/'result.json').write_text(json.dumps(result,indent=2,ensure_ascii=False)+'\n')
    (out/'events.json').write_text(json.dumps(events,indent=2,ensure_ascii=False)+'\n')
    print(json.dumps(result,ensure_ascii=False));sys.exit(0 if result['Success'] else 1)
