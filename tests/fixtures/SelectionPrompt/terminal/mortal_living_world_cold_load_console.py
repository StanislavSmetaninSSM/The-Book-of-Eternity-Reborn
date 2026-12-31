"""One cold actual #1516 autosave Load; exact settled prior probe, no bridge/daemon/game action."""
import copy, errno, fcntl, json, os, pathlib, pty, select, struct, subprocess, sys, termios, time
sys.dont_write_bytecode=True
from owned_terminal import OwnedTerminal
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent))
from fullroute_inputs import AcknowledgedTerminalView, fresh_route_key
from client_ui import main_ready, player_ready
from cold_load_navigation import cold_main_ready, clean_cold_load_message
from fullroute_inputs import routes
import io, zipfile, unicodedata
import datetime, hashlib, stat

from pty_probe import PtyWriter


PROTECTED=(
 'game_state/world/mortal_living_world_history.json','game_state/control/progression_schedule.json',
 'game_state/world/world_time.json','game_state/npcs/npc_core.json','game_state/npcs/npc_journals.json',
 'game_state/world/world_map.json','game_state/world/current_location.json','game_state/world/location_identity_index.json',
 'game_state/factions/faction_core.json','game_state/factions/faction_projects.json','game_state/factions/faction_chronicles.json',
 'stories/mortal_life_2.jsonl')
OPTIONAL=('game_state/misc/storage_access.json','game_state/inventory/items.json','game_state/inventory/item_identity_index.json',
          'game_state/npcs/item_journals.json','game_state/misc/vehicles.json','game_state/world/location_storage_contents.json')
PENDING=('input/turn_request.json','ready/turn_complete.json','ready/turn_error.json',
         'game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json',
         'game_state/control/pending_turn_snapshot','game_state/control/validation_repair_request.json')
def digest(b): return hashlib.sha256(b).hexdigest()
def exact_file(path,expected_sha):
    path=pathlib.Path(path)
    if any(p.is_symlink() for p in (path,*path.parents)) or not stat.S_ISREG(path.lstat().st_mode) or path.stat().st_nlink!=1:
        raise ValueError('Exact regular input file required')
    b=path.read_bytes()
    if digest(b)!=expected_sha:raise ValueError('Input SHA differ: '+str(path))
    return b
def read_prior(probe_path,probe_sha,guardian_path,guardian_sha):
    prior=json.loads(exact_file(probe_path,probe_sha));g=json.loads(exact_file(guardian_path,guardian_sha))
    if not (prior.get('Success') is True and prior.get('LogicalLifecycleVerified') is True
        and prior.get('AcceptedGameTurns')==prior.get('GenuineActionsSent')==1
        and prior.get('AcceptedTurnNumber')==43
        and prior.get('StoppedRecord',{}).get('Disposition')=='Stopped'
        and g.get('echild') is True and g.get('driverExitCode')==g.get('emergencySignals')==g.get('failures')==0
        and g.get('deadline') is False):
        raise ValueError('Exact accepted settled turn43 required')
    return prior
def read_cold_archive(path,expected_name,expected_sha,prior):
    path=pathlib.Path(path)
    if path.name!=expected_name or not path.name.startswith('autosave_turn43_') or path.suffix!='.zip':
        raise ValueError('Exact turn43 autosave name required')
    data=exact_file(path,expected_sha)
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        names=z.namelist()
        if len(names)!=len(set(n.casefold() for n in names)):raise ValueError('Duplicate archive member')
        for i in z.infolist():
            n=pathlib.PurePosixPath(i.filename)
            if not i.filename or chr(92) in i.filename or n.is_absolute() or '..' in n.parts or str(n)!=i.filename.rstrip('/') or stat.S_ISLNK(i.external_attr>>16):
                raise ValueError('Archive member path invalid')
        if z.testzip() is not None:raise ValueError('Archive CRC failed')
        members={n:z.read(n) for n in names if not n.endswith('/')}
    meta=json.loads(members['save_metadata.json']);config=json.loads(members['config.json'])
    cfg={k.casefold():v for k,v in config.items()}
    if len(cfg)!=len(config) or meta.get('turnNumber')!=43 or meta.get('saveName')!='autosave_turn43' or any(cfg.get(k) is not False for k in ('musicenabled','soundenabled','generatesceneimages','showimagesinconsole','gmbridgeautostart')) or cfg.get('imageprovider')!='off':
        raise ValueError('Exact turn43 autosave metadata/muted settings missing')
    if any(n in members or any(m.startswith(n+'/') for m in members) for n in PENDING):
        raise ValueError('Pending turn artifact archived')
    pins=prior['FinalWorldPins']
    protected=list(PROTECTED)
    for name in OPTIONAL:
        if (name in members)!=(name in pins):raise ValueError('Optional scoped archive presence differs: '+name)
        if name in members:protected.append(name)
    for name in protected:
        if name not in members or digest(members[name])!=pins.get(name):raise ValueError('Accepted archive member mismatch: '+name)
    story=members['stories/mortal_life_2.jsonl']
    rows=[json.loads(l) for l in story.decode('utf-8-sig').splitlines() if l.strip()]
    if [r['turn'] for r in rows]!=[41,42,43] or digest(story)!=prior['StoryAfterSHA256']:raise ValueError('Actual accepted story continuity differs')
    return {'Metadata':meta,'Members':members,'Config':config,'SizeBytes':len(data),'Protected':protected}

def autosave_menu(meta,size_bytes):
    stamp=datetime.datetime.fromisoformat(meta['timestamp'].replace('Z','+00:00')).strftime('%d.%m.%Y %H:%M')
    row=f"{meta['saveName']} | Ход 43 | {meta['currentLocation']} | {stamp} | {size_bytes//1024}KB"
    if any(ord(c)<32 or ord(c)==127 or unicodedata.category(c)=='Cf' for c in row):
        raise ValueError('Unsafe autosave menu label')
    width=sum(2 if unicodedata.east_asian_width(c) in 'WF' else 1 for c in row)
    if width>95 or not row.startswith('autosave_turn43 | Ход 43 | '):raise ValueError('Autosave label out of exact 100-column profile')
    return {'header':'Выберите сохранение:','choices':(row,'↩️ Назад'),'page_size':15,'load_clear':True}
def autosave_selected_frames(raw,cut,menu):
    return routes.decode_menu_frames(raw,cut,menu,menu)
def cold_load_completed(raw,cut,menu,view):
    height=len(menu['header'].split('\n'))+len(menu['choices'])
    close=b'\r'+b'\x1b[2K\x1b[1A'*height+b'\x1b[2K\x1b[?25h'
    clear=b'\x1b[2J\x1b[3J\x1b[1;1H'
    tail=raw[cut:];at=tail.find(close)
    if at<0:return False
    if at:
        frames=autosave_selected_frames(tail[:at],0,menu)
        if not frames or any(row!=menu['choices'][0] for row in frames):return False
    end=tail.find(clear,at+len(close))
    if end<0:return False
    try:message=tail[at+len(close):end].decode('utf-8')
    except UnicodeError:return False
    return clean_cold_load_message(message) and player_ready(view,raw,cut+end)

def main():
    node,prefix,client,base,folder,archive_name,archive_sha,prior_path,prior_sha,guardian_path,guardian_sha=sys.argv[1:]
    accepted_prior=read_prior(prior_path,prior_sha,guardian_path,guardian_sha)
    exact_file(client,accepted_prior['RuntimePins']['BookOfEternityClient/BookOfEternityClient.dll'])
    session=pathlib.Path(base)/"game_session"
    archive_path=session/"saves/autosaves"/archive_name
    expected_dirs={'.','game_session','game_session/saves','game_session/saves/autosaves'}
    expected_files={'game_session/config.json','game_session/saves/autosaves/'+archive_name}
    found_dirs={'.'};found_files=set();base_path=pathlib.Path(base)
    if any(p.is_symlink() for p in (base_path,*base_path.parents)):raise ValueError('Linked cold root')
    for p in base_path.rglob('*'):
        mode=p.lstat();name=p.relative_to(base_path).as_posix()
        if stat.S_ISDIR(mode.st_mode):found_dirs.add(name)
        elif stat.S_ISREG(mode.st_mode) and mode.st_nlink==1:found_files.add(name)
        else:raise ValueError('Linked/special cold input')
    if found_dirs!=expected_dirs or found_files!=expected_files:raise ValueError('Unexpected cold input topology')
    admitted=read_cold_archive(archive_path,archive_name,archive_sha,accepted_prior)
    initial=json.loads((session/"config.json").read_bytes())
    if initial.get("GmBridgeEnabled") is not False or initial.get("GmBridgeAutoStart") is not False or any(initial.get(k) is not False for k in ("MusicEnabled","SoundEnabled","GenerateSceneImages","ShowImagesInConsole")) or initial.get('ImageProvider')!='off' or any(initial.get(k)!='' for k in ('GmCliLaunchCommand','GmBridgeShellWorkingDirectory','GmBridgePipeNameOverride')):raise ValueError("Cold bootstrap must be muted and without operational command")
    root=pathlib.Path(folder);root.mkdir(exist_ok=False)
    start=time.monotonic();deadline=start+45;cleanup_deadline=start+55;master,slave=pty.openpty();original=termios.tcgetattr(slave)
    configured=copy.deepcopy(original);configured[3]&=~(termios.ECHO|termios.ECHONL)
    terminal=None;child=None;failure=None;cleanup=[];eof=False;child_restored=False;owner_restored=False;foreground=None
    writer=PtyWriter(master,master,deadline);raw=open(root/'pty.raw','xb');captured=bytearray();stages=[]
    try:
        termios.tcsetattr(slave,termios.TCSANOW,configured)
        if termios.tcgetattr(slave)!=configured:raise ValueError('Noecho readback')
        fcntl.ioctl(slave,termios.TIOCSWINSZ,struct.pack('HHHH',25,100,0,0));os.set_blocking(master,False)
        if struct.unpack('HHHH',fcntl.ioctl(slave,termios.TIOCGWINSZ,b'\0'*8))[:2]!=(25,100):raise ValueError('Initial PTY geometry readback')
        terminal=OwnedTerminal(node,prefix,root,deadline,writer,cleanup_deadline=cleanup_deadline)
        env=os.environ.copy();env.update(TERM='xterm-256color',NO_COLOR='1')
        def own():
            os.setsid();fcntl.ioctl(slave,termios.TIOCSCTTY,0);os.tcsetpgrp(slave,os.getpid())
        child=subprocess.Popen(['dotnet',client,base,'--plain-output'],stdin=slave,stdout=slave,stderr=slave,env=env,preexec_fn=own)
        foreground={'Pid':child.pid,'SessionId':os.getsid(child.pid),'ProcessGroupId':os.getpgid(child.pid),'TtyForegroundGroup':os.tcgetpgrp(master)}
        if any(value!=child.pid for value in foreground.values()):raise ValueError('Original foreground controlling PTY identity mismatch')
        view=AcknowledgedTerminalView(terminal,captured)
        def pump():
            if time.monotonic()>=deadline:raise TimeoutError('Original cold-load work deadline')
            if select.select([master],[],[],.01)[0]:
                try:data=os.read(master,65536)
                except BlockingIOError:return
                raw.write(data);raw.flush();captured.extend(data);view.observe(data)
        def wait(predicate,label):
            while True:
                if time.monotonic()>=deadline:raise TimeoutError(label)
                if predicate():stages.append(label);return
                if child.poll() is not None:raise ValueError('Child exited before '+label)
                pump()
        def drain():
            while select.select([master],[],[],0)[0]:pump()
        def send(data,label,predicate):
            fresh_route_key(terminal,view,drain,data,label,predicate,deadline)
            return len(captured)
        wait(lambda:cold_main_ready(view,bytes(captured),0,0),'actual cold New Game selected')
        cut=send(b'2','cold select Load',lambda:cold_main_ready(view,bytes(captured),0,0))
        wait(lambda:cold_main_ready(view,bytes(captured),cut,1),'actual cold Load selected')
        prior=cut;cut=send(b'\r','cold Load Enter',lambda:cold_main_ready(view,bytes(captured),prior,1))
        meta=admitted['Metadata']
        menu=autosave_menu(meta,admitted['SizeBytes'])
        label=menu['choices'][0]
        def selected():
            frames=autosave_selected_frames(bytes(captured),cut,menu)
            return bool(frames and all(row==label for row in frames) and not view.pending and view.cut==len(captured) and any(label in line for line in view.lines))
        wait(selected,'actual sole exact Autosave43 selected')
        if struct.unpack('HHHH',fcntl.ioctl(slave,termios.TIOCGWINSZ,b'\0'*8))[:2]!=(25,100) or termios.tcgetattr(slave)[3]&(termios.ECHO|termios.ECHONL):raise ValueError('Load geometry/mode drift')
        load_cut=send(b'\r','exact Autosave43 Load',selected)
        def loaded():return cold_load_completed(bytes(captured),load_cut,menu,view)
        wait(loaded,'exact clean cold Load and fresh actual player prompt')
        cut=len(captured)
        # Keep the validated player window, not an empty post-observation cut.
        player_cut=load_cut
        cut=send(b'/options\r','local options command',lambda:player_ready(view,bytes(captured),player_cut))
        wait(lambda:view.options(cut,'💾 Сохранить',True),'actual Options grid')
        prior=cut;cut=send(b'4','Options select main exit',lambda:view.options(prior,'💾 Сохранить',True))
        wait(lambda:view.options(cut,'🏠 Выйти в главное меню',False),'actual selected main exit')
        prior=cut;cut=send(b'\r','Options Enter',lambda:view.options(prior,'🏠 Выйти в главное меню',False))
        wait(lambda:main_ready(view,bytes(captured),cut,0),'actual returned main menu')
        prior=cut;cut=send(b'8','main select Exit',lambda:main_ready(view,bytes(captured),prior,0))
        wait(lambda:main_ready(view,bytes(captured),cut,7),'actual Exit selected')
        prior=cut;send(b'\r','main Exit Enter',lambda:main_ready(view,bytes(captured),prior,7))
        while child.poll() is None:pump()
        while select.select([master],[],[],0)[0]:pump()
        child_restored=termios.tcgetattr(slave)==configured
        os.close(slave);slave=None
        while time.monotonic()<deadline:
            if not select.select([master],[],[],.01)[0]:continue
            try:data=os.read(master,65536)
            except OSError as error:
                if error.errno==errno.EIO:eof=True;break
                raise
            if not data:eof=True;break
            raw.write(data);raw.flush();captured.extend(data);view.observe(data)
        child.wait(timeout=max(.001,deadline-time.monotonic()))
        if child.returncode!=0:raise ValueError('Actual .NET probe failed')
        terminal.close()
        closing=read_cold_archive(archive_path,archive_name,archive_sha,accepted_prior)
        if closing['Members']!=admitted['Members']:raise ValueError('Archive changed during cold Load')
        protected=admitted['Protected']
        for name in protected:
            path=session/name
            if path.is_symlink() or path.read_bytes()!=admitted['Members'][name]:raise ValueError('Loaded scoped bytes mismatch: '+name)
        history='game_state/world/mortal_living_world_history.json';hp=session/history
        if history in admitted['Members']:
            if hp.is_symlink() or hp.read_bytes()!=admitted['Members'][history]:raise ValueError('Loaded history mismatch')
        elif hp.exists() or hp.is_symlink():raise ValueError('Loaded absent history fabricated')
        loaded_config=json.loads((session/'config.json').read_bytes())
        expected_config=dict(admitted['Config'])
        # The game deliberately preserves the current local opt-in on Load.
        # Only this exact setting may differ from archived settings.
        reviewer_keys=[k for k in expected_config if k.casefold()=='mortalindependentreviewerenabled']
        if len(reviewer_keys)!=1 or type(initial.get('MortalIndependentReviewerEnabled')) is not bool:
            raise ValueError('Explicit current reviewer preference required')
        expected_config[reviewer_keys[0]]=initial['MortalIndependentReviewerEnabled']
        if loaded_config!=expected_config:raise ValueError('Loaded config differs beyond current reviewer preference')
        if any((session/name).exists() for name in OPTIONAL if name not in admitted['Members']):raise ValueError('Loaded previously absent optional canonical data')
        if (pathlib.Path(base)/'.boe_runtime/gm-runs').exists():raise ValueError('Cold Load unexpectedly created main authority')
        for name in ('input/turn_request.json','ready/turn_complete.json','ready/turn_error.json','game_state/control/gm_bridge_status.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json','game_state/control/pending_turn_snapshot','game_state/control/validation_repair_request.json'):
            if (session/name).exists() or (session/name).is_symlink():raise ValueError('Unexpected active cold runtime artifact: '+name)
        (root/'loaded-proof.json').write_text(json.dumps({'ArchiveName':archive_name,'ArchiveSHA256':archive_sha,'ScopedPaths':protected,'ScopedSHA256':{n:hashlib.sha256((session/n).read_bytes()).hexdigest() for n in protected},'History':{'Present':history in admitted['Members'],'SHA256':hashlib.sha256(admitted['Members'][history]).hexdigest() if history in admitted['Members'] else None},'HostedReplacementClaimed':False,'ColdNoActiveSourceBoundary':True,'CurrentReviewerPreferencePreserved':loaded_config[reviewer_keys[0]]==initial['MortalIndependentReviewerEnabled']},indent=2)+'\n')
        if not child_restored or not eof:raise ValueError('Child baseline/EOF not proved')
        read_prior(prior_path,prior_sha,guardian_path,guardian_sha)
        exact_file(client,accepted_prior['RuntimePins']['BookOfEternityClient/BookOfEternityClient.dll'])
    except BaseException as error:failure=repr(error)
    finally:
        deadline=cleanup_deadline;writer.deadline=cleanup_deadline
        if terminal is not None and not terminal.closed:
            try:terminal.enter_cleanup()
            except BaseException as error:cleanup.append('Cleanup admission: '+repr(error))
        if child is not None and child.poll() is None:
            try:child.terminate();child.wait(timeout=1)
            except subprocess.TimeoutExpired:
                try:child.kill();child.wait(timeout=1)
                except BaseException as error:cleanup.append(repr(error))
            except BaseException as error:cleanup.append(repr(error))
        if terminal is not None and not terminal.closed:
            try:
                proof=terminal.abort()
                if not proof['Joined'] or not proof['EOF'] or proof['Errors']:cleanup.append(proof)
            except BaseException as error:cleanup.append('Terminal abort: '+repr(error))
        try:
            # PTY master retains termios access after slave close; this is owner restoration only.
            termios.tcsetattr(master,termios.TCSANOW,original);owner_restored=termios.tcgetattr(master)==original
        except BaseException as error:cleanup.append(repr(error))
        if slave is not None:os.close(slave)
        os.close(master);raw.close()
        result={'Success':failure is None and not cleanup and owner_restored,'Failure':failure,'CleanupFailures':cleanup,'EOF':eof,'ChildRestoredConfiguredBaseline':child_restored,'OwnerRestoredOriginal':owner_restored,'TerminalNormalClose':terminal is not None and terminal.closed,'TerminalExitCode':None if terminal is None or terminal.process is None else terminal.process.returncode,'ChildExitCode':None if child is None else child.returncode,'ForegroundIdentity':foreground,'Inputs':writer.audit,'Stages':stages,'NoScriptedInput':True,'GameplayInputSent':False,'HostedReplacementClaimed':False,'OriginalTermios':repr(original),'ConfiguredTermios':repr(configured),'ElapsedSeconds':time.monotonic()-start}
        (root/'result.json').write_text(json.dumps(result,indent=2)+'\n')
    if not result['Success']:raise RuntimeError(result)
if __name__=='__main__':main()
