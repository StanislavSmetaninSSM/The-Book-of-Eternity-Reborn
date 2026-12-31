"""One cold actual main-menu Load of the exact accepted guided-joint manual Save."""
import copy, errno, fcntl, json, os, pathlib, pty, select, struct, subprocess, sys, termios, time
sys.dont_write_bytecode=True
from owned_terminal import OwnedTerminal
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent))
from fullroute_inputs import AcknowledgedTerminalView, fresh_route_key
from client_ui import main_ready, player_ready
from cold_load_navigation import cold_main_ready, cold_load_completed
from fullroute_inputs import routes
import io, zipfile
import datetime, hashlib, stat
from guided_joint_save_contract import OWNER, checked_json, validate_proof, owner_semantic_digest, verify_client

from pty_probe import PtyWriter

def main():
    node,prefix,client,base,folder,save_proof_path,save_proof_sha,accepted_path,accepted_sha,save_result_path,save_result_sha,save_guardian_path,save_guardian_sha=sys.argv[1:]
    accepted=checked_json(accepted_path,accepted_sha)
    save_proof=validate_proof(checked_json(save_proof_path,save_proof_sha),
        accepted,checked_json(save_result_path,save_result_sha),checked_json(save_guardian_path,save_guardian_sha),
        accepted_sha,save_result_sha)
    verify_client(accepted,client)
    archive_name=save_proof['ArchiveName'];archive_sha=save_proof['ArchiveSHA256']
    session=pathlib.Path(base)/"game_session"
    archive_path=session/"saves/manual_saves"/archive_name
    expected_dirs={'.','game_session','game_session/saves','game_session/saves/manual_saves'}
    expected_files={'game_session/config.json','game_session/saves/manual_saves/'+archive_name}
    found_dirs={'.'};found_files=set();base_path=pathlib.Path(base)
    if any(p.is_symlink() for p in (base_path,*base_path.parents)):raise ValueError('Linked cold root')
    for p in base_path.rglob('*'):
        mode=p.lstat();name=p.relative_to(base_path).as_posix()
        if stat.S_ISDIR(mode.st_mode):found_dirs.add(name)
        elif stat.S_ISREG(mode.st_mode) and mode.st_nlink==1:found_files.add(name)
        else:raise ValueError('Linked/special cold input')
    if found_dirs!=expected_dirs or found_files!=expected_files:raise ValueError('Unexpected cold input topology')
    def read_archive():
        data=archive_path.read_bytes()
        if len(data)!=save_proof['ArchiveBytes'] or hashlib.sha256(data).hexdigest()!=archive_sha:raise ValueError("Archive identity mismatch")
        with zipfile.ZipFile(io.BytesIO(data)) as z:
            names=z.namelist()
            if len(names)!=len(set(n.casefold() for n in names)) or z.testzip() is not None:raise ValueError("Archive duplicate or CRC")
            for i in z.infolist():
                p=pathlib.PurePosixPath(i.filename)
                if not i.filename or chr(92) in i.filename or p.is_absolute() or '..' in p.parts or str(p)!=i.filename.rstrip('/') or stat.S_ISLNK(i.external_attr>>16):raise ValueError("Unsafe archive member")
            members={n:z.read(n) for n in names if not n.endswith('/')}
        metadata=json.loads(members['save_metadata.json'])
        config=json.loads(members['config.json'])
        def folded(data):
            result={k.casefold():v for k,v in data.items()}
            if len(result)!=len(data):raise ValueError("Duplicate configuration key")
            return result
        cfg=folded(config)
        if metadata!=save_proof['Metadata'] or cfg['gmbridgeautostart'] is not False or any(cfg[k] is not False for k in ('musicenabled','soundenabled','generatesceneimages','showimagesinconsole')) or cfg['imageprovider']!='off':raise ValueError("Archive metadata or muted settings drift")
        for name,digest in save_proof['ProtectedSHA256'].items():
            if name==OWNER:
                if owner_semantic_digest(members[name])!=save_proof['OwnerSemanticSHA256']:raise ValueError('Archive owner semantics mismatch')
                continue
            if hashlib.sha256(members[name]).hexdigest()!=digest:raise ValueError("Accepted canonical archive mismatch: "+name)
        if any(n in members for n in save_proof['Absent']):raise ValueError("Unexpected absent member archived")
        return {'Metadata':metadata,'Members':members,'Config':config,'SizeBytes':len(data)}
    admitted=read_archive()
    initial=json.loads((session/"config.json").read_text(encoding='utf-8-sig'))
    cfg={k.casefold():v for k,v in initial.items()}
    if len(cfg)!=len(initial) or cfg.get("gmbridgeenabled") is not False or cfg.get("gmbridgeautostart") is not False or any(cfg.get(k) is not False for k in ("musicenabled","soundenabled","generatesceneimages","showimagesinconsole")) or cfg.get('imageprovider')!='off' or any(cfg.get(k)!='' for k in ('gmclilaunchcommand','gmbridgeshellworkingdirectory','gmbridgepipenameoverride')):raise ValueError("Cold bootstrap must be muted and without operational command")
    root=pathlib.Path(folder);root.mkdir(exist_ok=False)
    start=time.monotonic();deadline=start+180;cleanup_deadline=start+200;master,slave=pty.openpty();original=termios.tcgetattr(slave)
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
        date=datetime.datetime.fromisoformat(meta['timestamp'].replace('Z','+00:00')).strftime('%d.%m.%Y %H:%M')
        menu=routes.entry_menu(routes.local_load_menu(meta['currentLocation'],43,admitted['SizeBytes']//1024,date),load_clear=True)
        label=menu['choices'][0]
        def selected():
            frames=routes.selected_frames(bytes(captured),cut,menu)
            return bool(frames and all(row==label for row in frames) and not view.pending and view.cut==len(captured) and any(label in line for line in view.lines))
        wait(selected,'actual sole exact Save43 selected')
        if struct.unpack('HHHH',fcntl.ioctl(slave,termios.TIOCGWINSZ,b'\0'*8))[:2]!=(25,100) or termios.tcgetattr(slave)[3]&(termios.ECHO|termios.ECHONL):raise ValueError('Load geometry/mode drift')
        load_cut=send(b'\r','exact Save43 Load',selected)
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
        closing=read_archive()
        if closing['Members']!=admitted['Members']:raise ValueError('Archive changed during cold Load')
        protected=list(save_proof['ProtectedSHA256'])
        for name in protected:
            path=session/name
            if any(p.is_symlink() for p in (path,*path.parents)) or not stat.S_ISREG(path.lstat().st_mode):raise ValueError('Loaded path is not ordinary: '+name)
            if name=='game_state/resources/resource_owner_authority.json':
                if json.loads(path.read_bytes())!=json.loads(admitted['Members'][name]):raise ValueError('Loaded resource owner semantics mismatch')
            elif path.read_bytes()!=admitted['Members'][name]:raise ValueError('Loaded exact scoped bytes mismatch: '+name)
        if json.loads((session/'config.json').read_text(encoding='utf-8-sig'))!=admitted['Config']:raise ValueError('Loaded config semantic drift; no repair attempted')
        if (pathlib.Path(base)/'.boe_runtime/gm-runs').exists():raise ValueError('Cold Load unexpectedly created main authority')
        for name in list(save_proof['Absent'])+['game_state/control/gm_bridge_status.json']:
            if (session/name).exists() or (session/name).is_symlink():raise ValueError('Unexpected active cold artifact: '+name)
        (root/'loaded-proof.json').write_text(json.dumps({'ArchiveName':archive_name,'ArchiveSHA256':archive_sha,'ScopedPaths':protected,'ScopedSHA256':{n:hashlib.sha256((session/n).read_bytes()).hexdigest() for n in protected},'Absent':save_proof['Absent'],'ColdNoActiveSourceBoundary':True,'GameplayInputSent':False},indent=2)+'\n')
        if not child_restored or not eof:raise ValueError('Child baseline/EOF not proved')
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
