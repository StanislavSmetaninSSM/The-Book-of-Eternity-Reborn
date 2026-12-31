"""One ordinary manual Save of the exact stopped accepted guided turn43; no game action."""
import copy, errno, fcntl, json, os, pathlib, pty, select, struct, subprocess, sys, termios, time
sys.dont_write_bytecode=True
from owned_terminal import OwnedTerminal
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parent.parent))
from fullroute_inputs import AcknowledgedTerminalView, fresh_route_key, complete_save_observation, save_outcome
from client_ui import main_ready, player_ready
import base64, hashlib, stat, io, zipfile
from guided_joint_save_contract import DURABLE, OWNER, ABSENT, ordinary, accepted_scope, owner_semantic_digest, sha, normal_close, verify_client

from pty_probe import PtyWriter

def main():
    node,prefix,client,base,folder,accepted_result,accepted_sha=sys.argv[1:]
    base_path=pathlib.Path(base);session=base_path/"game_session"
    witness=pathlib.Path(accepted_result).read_bytes()
    if hashlib.sha256(witness).hexdigest()!=accepted_sha:raise ValueError("Accepted probe mismatch")
    accepted=json.loads(witness)
    pins=accepted_scope(accepted)
    verify_client(accepted,client)
    stopped=base_path/'.boe_runtime/gm-runs/main.json'
    if json.loads(stopped.read_text(encoding='utf-8-sig'))!=accepted["StoppedRecord"] or accepted["StoppedRecord"]["Disposition"]!="Stopped" or accepted["StoppedRecord"]["Identity"]["RootKey"]!=str(base_path):raise ValueError("Original Main stop mismatch")
    config=json.loads((session/"config.json").read_text(encoding="utf-8-sig"))
    if hashlib.sha256((session/"config.json").read_bytes()).hexdigest()!=accepted["FinalConfigSHA256"]:raise ValueError("Original setting bytes changed")
    cfg={k.casefold():v for k,v in config.items()}
    if len(cfg)!=len(config) or cfg["gmbridgeautostart"] is not False or any(cfg[k] is not False for k in ("musicenabled","soundenabled","generatesceneimages","showimagesinconsole")) or cfg["imageprovider"]!="off":raise ValueError("Auto-start or media unexpectedly enabled")
    protected,owner,absent=DURABLE,OWNER,ABSENT
    original_world={n:ordinary(session/n) for n in (*protected,owner)}
    if any(hashlib.sha256(b).hexdigest()!=pins[n] for n,b in original_world.items()):raise ValueError("Accepted canonical scope changed")
    if any((session/n).exists() or (session/n).is_symlink() for n in absent):raise ValueError("Unexpected pending or living-world state")
    if [json.loads(x)["turn"] for x in original_world["stories/mortal_life_2.jsonl"].splitlines()]!=[42,43]:raise ValueError("Accepted story sequence mismatch")
    saves=session/"saves/manual_saves"
    old_saves={p.name:hashlib.sha256(ordinary(p)).hexdigest() for p in saves.glob("*.zip")}
    if any(n.startswith("s_") for n in old_saves):raise ValueError("Save name already exists; no replay")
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
            if time.monotonic()>=deadline:raise TimeoutError('Original manual Save work deadline')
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
        wait(lambda:main_ready(view,bytes(captured),0,0),'actual main Continue selected')
        cut=send(b'\r','Continue',lambda:main_ready(view,bytes(captured),0,0))
        wait(lambda:player_ready(view,bytes(captured),cut),'actual cooperative player prompt')
        prior=cut;cut=send(b'/options\r','local options command',lambda:player_ready(view,bytes(captured),prior))
        wait(lambda:view.options(cut,'💾 Сохранить',True),'actual complete Options')
        prior=cut;cut=send(b'1','Options select Save',lambda:view.options(prior,'💾 Сохранить',True))
        wait(lambda:view.options(cut,'💾 Сохранить',False),'actual Save selected')
        prior=cut;cut=send(b'\r','Save Enter',lambda:view.options(prior,'💾 Сохранить',False))
        wait(lambda:view.prompt('Название сохранения:',cut),'actual Save name prompt')
        prior=cut;cut=send(b's\r','fresh unique Save name',lambda:view.prompt('Название сохранения:',prior))
        wait(lambda:view.prompt('Описание (необязательно):',cut),'actual Save description prompt')
        prior=cut;save_result_cut=send(b'\r','empty optional Save description',lambda:view.prompt('Описание (необязательно):',prior))
        wait(lambda:complete_save_observation(view,bytes(captured),save_result_cut),'complete exact clean Save outcome')
        observed={p.name:hashlib.sha256(ordinary(p)).hexdigest() for p in saves.glob("*.zip")}
        added=set(observed)-set(old_saves)
        if len(added)!=1 or any(observed.get(n)!=d for n,d in old_saves.items()):raise ValueError("Save archive inventory drift")
        name=next(iter(added));archive=saves/name;archive_bytes=ordinary(archive);archive_sha=hashlib.sha256(archive_bytes).hexdigest()
        with zipfile.ZipFile(io.BytesIO(archive_bytes)) as z:
            names=z.namelist()
            if len(names)!=len(set(n.casefold() for n in names)) or z.testzip() is not None:raise ValueError("Archive duplicate or CRC")
            for i in z.infolist():
                p=pathlib.PurePosixPath(i.filename)
                if not i.filename or chr(92) in i.filename or p.is_absolute() or '..' in p.parts or str(p)!=i.filename.rstrip('/') or stat.S_ISLNK(i.external_attr>>16):raise ValueError("Invalid archive member")
            metadata=json.loads(z.read("save_metadata.json"))
            if metadata["saveName"]!="s" or type(metadata["turnNumber"]) is not int or metadata["turnNumber"]!=43:raise ValueError("Wrong Save metadata")
            for n in protected:
                if z.read(n)!=original_world[n]:raise ValueError("Archived canonical bytes changed: "+n)
            archived_owner=json.loads(z.read(owner))
            if archived_owner!=json.loads(original_world[owner]):raise ValueError("Recomposed owner document differs")
            if any(n in names for n in absent):raise ValueError("Unexpected pending/world history archived")
        cut=send(b'\r','acknowledge actual Save result',lambda:complete_save_observation(view,bytes(captured),save_result_cut))
        wait(lambda:player_ready(view,bytes(captured),cut),'actual player prompt after Save')
        outcome=bytes(captured[save_result_cut:]);first_clear=outcome.find(b'\x1b[2J')
        if first_clear<0 or not save_outcome(outcome[:first_clear]):raise ValueError("Unclean Save return")
        prior=cut;cut=send(b'/options\r','local options command',lambda:player_ready(view,bytes(captured),prior))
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
        if ordinary(archive)!=archive_bytes or {p.name:hashlib.sha256(ordinary(p)).hexdigest() for p in saves.glob("*.zip")}!=observed:raise ValueError("Archive inventory drift after ack/close")
        for n,b in original_world.items():
            if ordinary(session/n)!=b:raise ValueError("Live canonical bytes changed: "+n)
        if any((session/n).exists() or (session/n).is_symlink() for n in absent):raise ValueError("Pending/world history appeared")
        if json.loads(stopped.read_text(encoding="utf-8-sig"))!=accepted["StoppedRecord"]:raise ValueError("Stopped Main record changed")
        saved_proof={"ArchiveName":name,"ArchiveSHA256":archive_sha,"ArchiveBytes":len(archive_bytes),"Metadata":metadata,"ProtectedSHA256":{n:sha(b) for n,b in original_world.items()},"OwnerSemanticSHA256":owner_semantic_digest(original_world[owner]),"OwnerOriginalBase64":base64.b64encode(original_world[owner]).decode("ascii"),"Absent":list(absent),"AcceptedProbeSHA256":accepted_sha,"NoGameAction":True,"MainStopped":True,"PriorSaveUiSuccess":True,"SaveNormalClose":True,"DetachedArchiveReadback":False}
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
    if not normal_close(result):
        raise RuntimeError(result)
    saved_proof["SaveDriverResultSHA256"]=sha(ordinary(root/'result.json'))
    (root/'saved-proof.json').write_text(json.dumps(saved_proof,indent=2)+'\n')
if __name__=='__main__':main()
