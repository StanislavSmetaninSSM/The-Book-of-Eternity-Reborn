"""Seeded-live Mortal phase: one real player action through the ordinary CLI and GM relay.

Mortal-specific orchestration shares stateless evidence checks with the general fixture.
Run under --relay-turn guardian (750s). Arguments: phase-root seed-manifest
UTF-8 action-file immutable-evidence-helper-dll [previous-phase-result]. Initial setup is not an accepted GM
turn. Later phases preserve the same canonical world and require complete prior
logical/physical-owner cleanup evidence; no replay or scripted GM output.
"""
import datetime, io, zipfile, copy, base64
import errno, fcntl, signal, stat, hashlib, json, os, pty, re, select, shutil, struct, subprocess, sys, termios, time, uuid
from pathlib import Path
import relay_phase_evidence as phase_evidence
import mortal_console_routes as console_routes
import joint_seed_fixture

class IncrementalEvidence:
    """Each observed chunk survives loss of the driver before finally.

    Flush/close gives process-loss persistence, not a power-loss durability claim.
    No diagnostic quota or final rewrite. Protocol reply bounds stay separate.
    """
    def __init__(self, root): self.root=Path(root)
    def raw(self, name, data):
        with (self.root/(name+'.raw')).open('ab') as stream:
            stream.write(data);stream.flush()
    def event(self, entry):
        with (self.root/'rpc-journal.jsonl').open('a',encoding='utf-8') as stream:
            stream.write(json.dumps(entry,ensure_ascii=False)+'\n');stream.flush()

class EvidenceJournal(list):
    def __init__(self, evidence): super().__init__();self.evidence=evidence
    def append(self, entry):
        self.evidence.event(entry);super().append(entry)

def observed_rpc(journal, payload, invoke, now):
    identity=uuid.uuid4().hex
    entry={'At':now(),'RPC':payload,'Attempted':True,'RequestId':identity};journal.append(entry)
    try:response=invoke(identity)
    except Exception as failure:
        journal.append({'At':now(),'RequestId':identity,'RPCOutcome':'failed-or-unknown',
            'Failure':type(failure).__name__+': '+str(failure)})
        raise
    journal.append({'At':now(),'RequestId':identity,'RPCOutcome':'completed','Response':response})
    return response

class OwnedProcessSnapshots:
    """Read-only sample, never exit/cleanup authority; no argv or environment.

    Roots are Popen identities; descendants must have a freshly checked parent.
    A racing observation is explicitly incomplete, not an exit.
    """
    def __init__(self, proc_root=Path('/proc')): self.proc=Path(proc_root)
    def _read(self, pid):
        text=(self.proc/str(pid)/'stat').read_text()
        fields=text[text.rindex(')')+2:].split()
        if int(text.split(' ',1)[0])!=pid:raise ValueError('PID changed')
        return {'Pid':pid,'ParentPid':int(fields[1]),'StartTicks':int(fields[19]),'State':fields[0]}
    @staticmethod
    def _selected_kib(path, fields):
        # Exact numeric diagnostics only. Never retain names or process arguments.
        try:
            values={}
            for line in path.read_text().splitlines():
                match=re.fullmatch(r'([A-Za-z]+):\s*([0-9]+)\s+kB',line)
                if match and match[1] in fields:values[match[1]]=int(match[2])
            return values or None
        except (OSError, ValueError):return None
    def _system_oom_kills(self):
        # Kernel-wide cumulative observation (not an attribution to any
        # particular process or cgroup). Missing/malformed/duplicate = unknown.
        try:
            counts=[]
            for line in (self.proc/'vmstat').read_text().splitlines():
                if line.split(maxsplit=1)[:1]!=['oom_kill']:continue
                match=re.fullmatch(r'oom_kill[ \t]+([0-9]+)',line)
                if not match:return None
                counts.append(int(match[1]))
            return counts[0] if len(counts)==1 else None
        except (OSError, ValueError):return None

    def _cgroup_memory(self, pid):
        # Optional cgroup-v2 group counters, not process-specific proof of OOM.
        # Use only the current visible mount namespace; never traverse a target root.
        try:
            target=self.proc/str(pid)
            namespace=os.readlink(target/'ns'/'mnt')
            if namespace!=os.readlink(self.proc/'self'/'ns'/'mnt'):return None
            membership=(target/'cgroup').read_text()
            groups=[line[3:] for line in membership.splitlines() if line.startswith('0::')]
            if len(groups)!=1:return None
            group=Path(groups[0])
            if not group.is_absolute() or '..' in group.parts:return None
            def unescape(value):return re.sub(r'\\(040|011|012|134)',lambda m:chr(int(m[1],8)),value)
            mounts=[];visible_mounts=[]
            for line in (self.proc/'self'/'mountinfo').read_text().splitlines():
                before,sep,after=line.partition(' - ')
                fields=before.split();tail=after.split()
                if not sep or len(fields)<5 or not tail:continue
                base=Path(unescape(fields[3]));mount=Path(unescape(fields[4]))
                if not base.is_absolute() or not mount.is_absolute() or '..' in base.parts or '..' in mount.parts:continue
                visible_mounts.append((mount,tail[0]))
                if tail[0]!='cgroup2':continue
                try:relative=group.relative_to(base)
                except ValueError:continue
                mounts.append((len(base.parts),mount,relative))
            if not mounts:return None
            deepest=max(x[0] for x in mounts)
            candidates=[x for x in mounts if x[0]==deepest]
            if len(candidates)!=1:return None
            _,mount,relative=candidates[0]
            directory=mount/relative
            # Nested mounts (including a bind at an individual metric leaf) are
            # not the selected kernel cgroup2 filesystem. Do not read through them.
            if any(other.is_relative_to(mount) and
                    (directory.is_relative_to(other) or other.parent==directory) and
                    (other!=mount or fs!='cgroup2') for other,fs in visible_mounts):return None
            if mount.resolve(strict=True)!=mount or directory.resolve(strict=True)!=directory:return None
            def read_metric(filename):
                with os.fdopen(os.open(directory/filename,os.O_RDONLY|os.O_NOFOLLOW|os.O_CLOEXEC),'r') as source:
                    return source.read()
            result={'Group':groups[0]}
            for filename,key in [('memory.current','CurrentBytes'),('memory.peak','PeakBytes'),('memory.max','MaxBytes')]:
                try:
                    value=read_metric(filename).strip()
                    if re.fullmatch(r'[0-9]+',value):result[key]=int(value)
                    elif filename=='memory.max' and value=='max':result[key]='max'
                except OSError:pass
            try:
                events={}
                for line in read_metric('memory.events').splitlines():
                    match=re.fullmatch(r'(low|high|max|oom|oom_kill|oom_group_kill) ([0-9]+)',line)
                    if match:events[match[1]]=int(match[2])
                if events:result['Events']=events
            except OSError:pass
            if (target/'cgroup').read_text()!=membership or os.readlink(target/'ns'/'mnt')!=namespace:return None
            return result if len(result)>1 else None
        except (OSError,ValueError,RuntimeError):return None
    def register(self, pid):
        try:return {'Pid':pid,'StartTicks':self._read(pid)['StartTicks']}
        except (OSError,ValueError,IndexError):return {'Pid':pid,'StartTicks':None}
    def collect(self, roots):
        result={'Processes':[],'Unavailable':[],'Incomplete':False,
            'SystemMemoryKiB':self._selected_kib(self.proc/'meminfo',{'MemTotal','MemAvailable','SwapFree'}),
            'SystemOOMKills':self._system_oom_kills()}
        pending=list(roots);seen=set()
        def unavailable(identity,reason):
            result['Incomplete']=True;result['Unavailable'].append(dict(identity,Reason=reason))
        while pending:
            identity=pending.pop(0);pid=identity['Pid']
            if pid in seen:continue
            seen.add(pid)
            try:
                current=self._read(pid)
                if identity['StartTicks'] is None:
                    unavailable(identity,'unavailable');continue
                if current['StartTicks']!=identity['StartTicks']:
                    unavailable(identity,'identity-changed');continue
                if 'ExpectedParent' in identity and (current['ParentPid']!=identity['ExpectedParent'] or
                        self._read(identity['ExpectedParent'])['StartTicks']!=identity['ExpectedParentStartTicks']):
                    unavailable(identity,'parent-changed');continue
                try:current['WaitChannel']=(self.proc/str(pid)/'wchan').read_text().strip()
                except OSError:current['WaitChannel']=None
                current['MemoryKiB']=self._selected_kib(self.proc/str(pid)/'status',{'VmRSS','VmHWM','RssAnon','VmSize'})
                current['CgroupMemory']=self._cgroup_memory(pid)
                children=set();children_errors=[]
                try:tasks=sorted((self.proc/str(pid)/'task').iterdir())
                except OSError as error:
                    tasks=[];children_errors.append(dict(identity,Stage='task-enumeration',Errno=error.errno))
                for task in tasks:
                    if not task.name.isdecimal():continue
                    try:children.update(int(c) for c in (task/'children').read_text().split())
                    except (OSError,ValueError) as error:
                        children_errors.append(dict(identity,Stage='task-children',Tid=int(task.name),Errno=getattr(error,'errno',None)))
                final=self._read(pid)
                if final['StartTicks']!=identity['StartTicks']:
                    unavailable(identity,'identity-changed');continue
                if final['ParentPid']!=current['ParentPid'] or ('ExpectedParent' in identity and
                        self._read(identity['ExpectedParent'])['StartTicks']!=identity['ExpectedParentStartTicks']):
                    unavailable(identity,'parent-changed');continue
                result['Processes'].append(current)
                for error in children_errors:unavailable(error,'children-unavailable')
                for child in sorted(children):
                    candidate=self.register(child)
                    candidate['ExpectedParent']=pid;candidate['ExpectedParentStartTicks']=current['StartTicks'];pending.append(candidate)
            except (OSError,ValueError,IndexError):unavailable(identity,'unavailable')
        return result

if len(sys.argv)==2 and sys.argv[1] in ('--check-incremental-evidence','--check-owned-process-snapshots'):
    import tempfile
    with tempfile.TemporaryDirectory(prefix='boe-driver-inert-') as directory:
        root=Path(directory)
        if sys.argv[1]=='--check-incremental-evidence':
            evidence=IncrementalEvidence(root);events=EvidenceJournal(evidence)
            evidence.raw('client',b'first\x00');events.append({'Phase':'first'})
            assert (root/'client.raw').exists(), 'Raw evidence must exist before final cleanup'
            assert (root/'client.raw').read_bytes()==b'first\x00'
            assert json.loads((root/'rpc-journal.jsonl').read_text())=={'Phase':'first'}
            evidence.raw('client',b'next');evidence.raw('client-echo',b'echo')
            events.append({'Phase':'next'})
            assert len(events)==2
            assert (root/'client.raw').read_bytes()==b'first\x00next'
            assert (root/'client-echo.raw').read_bytes()==b'echo'
            assert [json.loads(x)['Phase'] for x in (root/'rpc-journal.jsonl').read_text().splitlines()]==['first','next']
        else:
            def proc(pid,ppid,start,children=''):
                target=root/str(pid);(target/'task'/str(pid)).mkdir(parents=True,exist_ok=True)
                fields=['S',str(ppid)]+['0']*17+[str(start)]
                (target/'stat').write_text(str(pid)+' (name with ) paren) '+' '.join(fields))
                (target/'wchan').write_text('pipe_read')
                (target/'status').write_text('Name:\tprivate-name\nVmRSS:\t42 kB\nVmHWM:\t100 kB\nRssAnon:\t37 kB\nVmSize:\t160 kB\n')
                (target/'task'/str(pid)/'children').write_text(children)
            proc(10,1,100,'11 12');proc(11,10,110,'13');proc(12,99,120);proc(13,11,130)
            (root/'meminfo').write_text('MemTotal: 1000 kB\nMemAvailable: 333 kB\nSwapFree: 0 kB\n')
            (root/'vmstat').write_text('pgfault 123\noom_kill 6\npgmajfault 2\n')
            (root/'11'/'status').unlink()
            (root/'13'/'status').write_text('VmRSS: invalid kB\nVmHWM: 17 kB\n')
            snapshot=OwnedProcessSnapshots(root);identity=snapshot.register(10)
            observed=snapshot.collect([identity])
            assert [r['Pid'] for r in observed['Processes']]==[10,11,13], 'Only original roots and verified descendants'
            assert observed['Processes'][0]['StartTicks']==100
            assert observed['Processes'][0]['WaitChannel']=='pipe_read'
            assert observed['Processes'][0]['MemoryKiB']=={'VmRSS':42,'VmHWM':100,'RssAnon':37,'VmSize':160}
            assert observed['Processes'][1]['MemoryKiB'] is None
            assert observed['Processes'][2]['MemoryKiB']=={'VmHWM':17}
            assert observed['SystemMemoryKiB']=={'MemTotal':1000,'MemAvailable':333,'SwapFree':0}
            assert observed['SystemOOMKills']==6
            (root/'vmstat').write_text('oom_kill 7\n')
            assert snapshot.collect([identity])['SystemOOMKills']==7
            (root/'vmstat').write_text('oom_kill 7\noom_kill 8\n')
            assert snapshot.collect([identity])['SystemOOMKills'] is None
            (root/'vmstat').write_text('oom_kill invalid\n')
            assert snapshot.collect([identity])['SystemOOMKills'] is None
            (root/'vmstat').unlink()
            assert snapshot.collect([identity])['SystemOOMKills'] is None
            assert observed['Processes'][0]['CgroupMemory'] is None
            group_mount=root/'cg';group_mount.mkdir();(group_mount/'game').mkdir()
            group=group_mount/'game'
            (group/'memory.current').write_text('800\n');(group/'memory.peak').write_text('900\n');(group/'memory.max').write_text('1000\n')
            (group/'memory.events').write_text('oom 2\noom_kill 1\nhigh 3\n')
            (root/'self'/'ns').mkdir(parents=True);(root/'10'/'ns').mkdir()
            (root/'self'/'ns'/'mnt').symlink_to('mnt:[123]');(root/'10'/'ns'/'mnt').symlink_to('mnt:[123]')
            (root/'self'/'mountinfo').write_text(f'99 88 0:12 /container {group_mount} rw - cgroup2 cgroup rw\n')
            (root/'10'/'cgroup').write_text('0::/container/game\n')
            qualified=snapshot.collect([identity])['Processes'][0]['CgroupMemory']
            assert qualified=={'Group':'/container/game','CurrentBytes':800,'PeakBytes':900,'MaxBytes':1000,'Events':{'oom':2,'oom_kill':1,'high':3}}
            (root/'numeric-outside').write_text('777\n')
            (group/'memory.current').unlink();(group/'memory.current').symlink_to(root/'numeric-outside')
            assert 'CurrentBytes' not in snapshot.collect([identity])['Processes'][0]['CgroupMemory']
            (group/'memory.current').unlink();(group/'memory.current').write_text('800\n')
            with (root/'self'/'mountinfo').open('a') as overmount:overmount.write(f'100 99 0:13 / {group} rw - tmpfs tmpfs rw\n')
            assert snapshot.collect([identity])['Processes'][0]['CgroupMemory'] is None
            (root/'self'/'mountinfo').write_text(f'99 88 0:12 /container {group_mount} rw - cgroup2 cgroup rw\n')
            (root/'10'/'cgroup').write_text('0::/container/../outside\n')
            assert snapshot.collect([identity])['Processes'][0]['CgroupMemory'] is None
            (root/'10'/'cgroup').write_text('0::/container/game\n');(root/'10'/'ns'/'mnt').unlink();(root/'10'/'ns'/'mnt').symlink_to('mnt:[456]')
            assert snapshot.collect([identity])['Processes'][0]['CgroupMemory'] is None
            assert 'private-name' not in json.dumps(observed)
            (root/'10'/'task'/'99').mkdir()
            siblings=snapshot.collect([identity])
            assert [r['Pid'] for r in siblings['Processes']]==[10,11,13]
            assert siblings['Incomplete'] and siblings['Unavailable'][0]['Tid']==99
            assert siblings['Unavailable'][0]['Stage']=='task-children' and siblings['Unavailable'][0]['Errno']==2
            (root/'10'/'task'/'99').rmdir()
            (root/'10'/'task'/'10'/'children').unlink()
            limited=snapshot.collect([identity])
            assert [r['Pid'] for r in limited['Processes']]==[10], 'Missing children interface must not erase verified root observation'
            assert limited['Incomplete'] and limited['Unavailable'][0]['Reason']=='children-unavailable'
            proc(10,1,999,'11')
            reused=snapshot.collect([identity])
            assert not reused['Processes'] and reused['Incomplete']
            assert reused['Unavailable'][0]['Reason']=='identity-changed'
            (root/'10'/'stat').unlink()
            missing=snapshot.collect([identity])
            assert not missing['Processes'] and missing['Unavailable'][0]['Reason']=='unavailable'
    print(json.dumps({'InertEvidenceChecks':'passed','ProcessesStarted':0,'RuntimeTestsExecuted':0}));sys.exit(0)

if len(sys.argv)==2 and sys.argv[1]=='--check-incremental-rpc':
    import tempfile
    with tempfile.TemporaryDirectory(prefix='boe-rpc-evidence-') as directory:
        events=EvidenceJournal(IncrementalEvidence(directory));seen=[]
        def success(identity):seen.append(identity);return {'ok':True}
        assert observed_rpc(events,{'command':'status'},success,lambda:1)=={'ok':True}
        rows=[json.loads(x) for x in (Path(directory)/'rpc-journal.jsonl').read_text().splitlines()]
        assert len(rows)==2, 'Completed RPC must persist separately before final cleanup'
        assert rows[0]['RequestId']==rows[1]['RequestId']==seen[0]
        assert rows[1]['RPCOutcome']=='completed' and rows[1]['Response']=={'ok':True}
        def failure(identity):seen.append(identity);raise TimeoutError('original reply unknown')
        try:observed_rpc(events,{'command':'shutdown'},failure,lambda:2)
        except TimeoutError as error:assert str(error)=='original reply unknown'
        else:raise AssertionError('Lost response must remain a failure')
        rows=[json.loads(x) for x in (Path(directory)/'rpc-journal.jsonl').read_text().splitlines()]
        assert len(rows)==4 and len(seen)==2, 'No retry or missing failure evidence'
        assert rows[2]['RequestId']==rows[3]['RequestId']==seen[1] and seen[0]!=seen[1]
        assert rows[3]['RPCOutcome']=='failed-or-unknown' and 'Response' not in rows[3]
        assert 'Response' not in rows[0], 'Attempt evidence stays immutable'
    print(json.dumps({'InertRpcEvidenceChecks':'passed','ProcessesStarted':0,'RuntimeTestsExecuted':0}));sys.exit(0)

if len(sys.argv)==2 and sys.argv[1]=='--check-driver-evidence-integration':
    # Execute the real module assignment, real provider artifact loop and real
    # pump in ONE namespace. Actual pipe bytes, no package/game/subprocess.
    import ast, tempfile, types
    tree=ast.parse(Path(__file__).read_text())
    setup=next(n for n in tree.body if isinstance(n,ast.Assign) and isinstance(n.value,ast.Call)
               and isinstance(n.value.func,ast.Name) and n.value.func.id=='IncrementalEvidence')
    artifact_loop=next(n for n in ast.walk(tree) if isinstance(n,ast.For) and isinstance(n.iter,ast.List)
                      and n.iter.elts and isinstance(n.iter.elts[0],ast.Constant) and n.iter.elts[0].value=='error_log.txt')
    actual_pump=next(n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name=='pump')
    with tempfile.TemporaryDirectory(prefix='boe-driver-integration-') as directory:
        root=Path(directory);read_fd,write_fd=os.pipe()
        try:
            peer=types.SimpleNamespace(master=read_fd,streams={read_fd:'output'},closed_streams=set(),
                name='actual-pump',capture=bytearray(),echo=bytearray(),eof=False,console=None)
            scope=dict(globals(),out=root,session=root,peers=[peer],elapsed=lambda:0,last_process_sample=0,
                total_seconds=100,journal=[])
            exec(compile(ast.Module(body=[setup,artifact_loop,actual_pump],type_ignores=[]),__file__,'exec'),scope)
            os.write(write_fd,b'actual pump after artifact loop')
            try:scope['pump'](0)
            except AttributeError as failure:raise AssertionError('Artifact loop must not replace the live evidence sink') from failure
            assert (root/'actual-pump.raw').read_bytes()==b'actual pump after artifact loop'
            assert peer.capture==b'actual pump after artifact loop'
            assert scope['journal'][0]['ByteEnd']==len(peer.capture)
        finally:os.close(read_fd);os.close(write_fd)
    print(json.dumps({'InertActualPumpChecks':'passed','ProcessesStarted':0,'RuntimeTestsExecuted':0}));sys.exit(0)

def rpc_helper_arguments(script, shipped, current_session):
    # All code locations derive from the source fixture and explicit shipped package.
    return ['pwsh','-NoLogo','-NoProfile','-File',str(Path(script).with_name('bridge-request.ps1')),
            '-ClientAssembly',str(Path(shipped)/'BookOfEternityClient/BookOfEternityClient.dll'),
            '-StatusPath',str(Path(current_session)/'game_state/control/gm_bridge_status.json')]

if len(sys.argv)==2 and sys.argv[1]=='--check-shipped-rpc-arguments':
    args=rpc_helper_arguments('/source/with space/live-game-one-turn.py','/shipped/with space','/own/game_session')
    assert args[:4]==['pwsh','-NoLogo','-NoProfile','-File']
    assert args[4]=='/source/with space/bridge-request.ps1'
    assert args[5:7]==['-ClientAssembly','/shipped/with space/BookOfEternityClient/BookOfEternityClient.dll']
    assert args[7:]==['-StatusPath','/own/game_session/game_state/control/gm_bridge_status.json']
    print(json.dumps({'InertRpcArgumentChecks':4,'Passed':4,'ProcessesStarted':0,'RuntimeTestsExecuted':0}));sys.exit(0)

def rpc_helper_closed(result):
    return phase_evidence.rpc_helper_closed(result)

if len(sys.argv)==2 and sys.argv[1]=='--check-shipped-rpc-closure':
    valid={'ExitCode':0,'StdoutEof':True,'StderrEof':True}
    assert rpc_helper_closed({'RpcHelperClosure':valid})
    assert not rpc_helper_closed({'RpcHelperClosure':dict(valid,ExitCode=1)})
    assert not rpc_helper_closed({'RpcHelperClosure':dict(valid,StderrEof=False)})
    assert not rpc_helper_closed({'RpcHelperClosure':valid,'RpcHelperCleanupFailure':'join unknown'})
    print(json.dumps({'InertRpcClosureChecks':4,'Passed':4,'ProcessesStarted':0,'RuntimeTestsExecuted':0}));sys.exit(0)

# Oracle consumes Peer.text() with ANSI CSI already removed.
# BrowserPlayerInput.cs PromptMarkup + TextComposer.cs appended space.
PLAYER_PROMPT_MARKER = '\n >  '
def current_player_prompt_at(text):
    heading=text.rfind('Ваш ход')
    marker=text.rfind(PLAYER_PROMPT_MARKER)
    return marker if heading>=0 and marker>heading else -1

if len(sys.argv)==2 and sys.argv[1]=='--check-player-prompt':
    assert current_player_prompt_at('✦ Ваш ход ✦\nhints\n >  ')>=0, 'Current cooperative prompt must be recognized'
    assert current_player_prompt_at('✦ Ваш ход ✦\r\nhints\r\n >  ')>=0
    assert current_player_prompt_at('✦ Ваш ход ✦\nhints')==-1
    assert current_player_prompt_at('menu\n >  ')==-1
    assert current_player_prompt_at('✦ Ваш ход ✦\n🌊 > ')==-1
    assert current_player_prompt_at('\n >  \n✦ Ваш ход ✦\nhints')==-1
    assert current_player_prompt_at('✦ Ваш ход ✦\nquoted >  text')==-1
    print(json.dumps({'InertPlayerPromptChecks':7,'Passed':7,'ProcessesStarted':0,'RuntimeTestsExecuted':0}));sys.exit(0)

ELYARA_PRESET_NAME = 'Элиара Последней Раны'
def observed_elyara_choice(text):
    # MainMenu PromptGuardianPresetChoice renders numbered exact names with
    # optional parenthesized details, then the ordinary "> " menu prompt.
    heading=text.rfind('Выберите извечного Хранителя:')
    if heading<0:return None
    menu=text[heading:]
    prompt=re.search(r'(?m)^> ',menu)
    if prompt is None:return None
    choices=re.findall(r'(?m)^([1-9][0-9]*)\. '+re.escape(ELYARA_PRESET_NAME)+r'(?: \([^\r\n]*)?\r?$',menu[:prompt.start()])
    if len(choices)>1:raise ValueError('Ambiguous exact Elyara preset in rendered menu')
    return choices[0] if choices else None

if len(sys.argv)==2 and sys.argv[1]=='--check-guardian-preset':
    menu='Выберите извечного Хранителя:\n1. Другой\n3. '+ELYARA_PRESET_NAME+' (домен • тон)\n4. Назад\n/tmp/presets\n> '
    assert observed_elyara_choice(menu)=='3'
    assert observed_elyara_choice(menu.replace('3. ', '12. '))=='12'
    assert observed_elyara_choice(menu.replace('\n> ','')) is None
    assert observed_elyara_choice('3. '+ELYARA_PRESET_NAME+'\n> ') is None
    assert observed_elyara_choice(menu.replace(ELYARA_PRESET_NAME,ELYARA_PRESET_NAME+' чужая')) is None
    try:observed_elyara_choice(menu.replace('4. Назад','4. '+ELYARA_PRESET_NAME))
    except ValueError:pass
    else:raise AssertionError('Ambiguous exact names must be rejected')
    print(json.dumps({'InertGuardianPresetChecks':6,'Passed':6,'ProcessesStarted':0,'RuntimeTestsExecuted':0}));sys.exit(0)

def current_client_failure(text):
    return any(marker in text for marker in ['Мир не смог безопасно завершить действие.', 'Ход прервался', 'Ход не принят', '❌ Ошибка:'])

class PhaseWait:
    """Progress can renew an idle bound, never the original work deadline."""
    def __init__(self, now, total_deadline, idle_seconds=45):
        self.total_deadline=total_deadline;self.idle_seconds=idle_seconds
        self.last_progress=now;self.signature=None
    def observe(self, now, signature):
        changed=signature!=self.signature
        if changed:self.signature=signature;self.last_progress=now
        if now>=self.total_deadline:raise TimeoutError('Original overall work bound')
        if now-self.last_progress>=self.idle_seconds:raise TimeoutError('No observable phase progress for45s')
        return changed

def retain_turn_delivery(result,delivery,binding):
    if not delivery or delivery.get('disposition')!='submission-observed' or delivery.get('inputBindingId')!=binding:return False
    if delivery.get('operationKind')=='turn' and delivery.get('operationRevision')=='live':
        if 'OriginalTurnDelivery' not in result:result['OriginalTurnDelivery']=dict(delivery)
        return result['OriginalTurnDelivery']==delivery
    if delivery.get('operationKind')=='repair':
        repairs=result.setdefault('RepairDeliveries',[])
        if not any(p['operationId']==delivery['operationId'] for p in repairs):repairs.append(dict(delivery))
    return False

def close_relay_execution(queue,seconds):
    # Maintained gated API, not legacy direct close-request publication.
    from relay_contract import request_close, read_close
    request_close(queue)
    deadline=time.monotonic()+seconds
    while time.monotonic()<deadline:
        if read_close(queue) is not None:return True
        pump(.02)
    return False

class OriginalStatusObservation:
    """Diagnostic-only cadence; no retry/replay of an unknown RPC."""
    def __init__(self):
        self.due=0.0;self.delay=0;self.signature=None;self.hints=set();self.fresh_hint=False
    def should_observe(self,now,queue_hints):
        new=set(queue_hints)-self.hints
        if new:
            self.hints.update(new);self.fresh_hint=True
            return True
        return now>=self.due
    def observed(self,now,status):
        delivery=status.get('promptDelivery') or {}
        signature=(status.get('state'),status.get('ready'),status.get('terminalUncertain'),
            status.get('terminalOwnerRetained'),status.get('inputBindingId'),
            *(delivery.get(key) for key in ('operationId','operationKind','operationRevision','disposition','phase','reason')))
        if self.fresh_hint or signature!=self.signature:self.delay=1
        else:self.delay=min(60,max(1,self.delay*2))
        self.signature=signature;self.fresh_hint=False;self.due=now+self.delay

def original_status_budget(deadline,now):
    remaining=deadline-now
    if remaining<=0:raise TimeoutError('Original status observation work bound exhausted')
    return min(60,remaining)

def story_suffix_candidates(path,prior_size):
    # Same bounded observation as the ordinary relay fixture. The final
    # successful acceptance still joins the full exact original prefix.
    try:
        if path.stat().st_size<=prior_size:return []
        with path.open('rb') as stream:
            stream.seek(prior_size);tail=stream.read()
    except FileNotFoundError:return []
    if not tail.endswith(b'\n'):return []
    try:return [json.loads(row) for row in tail.decode('utf-8-sig').splitlines() if row.strip()]
    except (ValueError,UnicodeError):return []

if len(sys.argv)==2 and sys.argv[1]=='--check-mortal-live-observation-cadence':
    import tempfile
    cadence=OriginalStatusObservation();status={'state':'Ready','ready':True}
    now=0
    for delay in (1,2,4,8,16,32,60,60):
        assert cadence.should_observe(now,[])
        cadence.observed(now,dict(status,heartbeatAtUtc=str(now)))
        assert cadence.delay==delay and not cadence.should_observe(now+delay-.01,[])
        now+=delay
    assert cadence.should_observe(now-30,['new-request'])
    cadence.observed(now-30,status)
    assert cadence.delay==1 and not cadence.should_observe(now-30,['new-request'])
    assert original_status_budget(300,100)==60 and original_status_budget(300,298)==2
    try:original_status_budget(300,300)
    except TimeoutError:pass
    else:raise AssertionError('Status extended original work bound')
    with tempfile.TemporaryDirectory() as tmp:
        story=Path(tmp)/'story.jsonl';old=b'{"turn":41}\n';story.write_bytes(old)
        assert story_suffix_candidates(story,len(old))==[]
        story.write_bytes(old+b'{"turn":42}')
        assert story_suffix_candidates(story,len(old))==[]
        story.write_bytes(old+b'{"turn":42}\n')
        assert story_suffix_candidates(story,len(old))==[{'turn':42}]
    print('PASS adaptive original status cadence, bounded same-call response and exact story suffix observation')
    sys.exit(0)

def original_terminal_settlement_budget(deadline,now):
    # A new story row is an intermediate observable, not a completed player
    # turn. Allow its original cleanup/receipt to finish within the already
    # admitted overall work deadline; never start a second turn or extend it.
    remaining=deadline-now
    if remaining<=0:raise TimeoutError('Original terminal settlement work bound exhausted')
    return remaining

if len(sys.argv)==2 and sys.argv[1]=='--check-phase-wait':
    # Inert driver checks; no package, processes, clipboard, CLI or game data.
    w=PhaseWait(0,210);w.observe(0,'preparing');w.observe(44,'snapshot');w.observe(88,'request')
    for now in range(100,210):w.observe(now,now)
    try:w.observe(210,'more progress')
    except TimeoutError as e:assert str(e)=='Original overall work bound'
    else:raise AssertionError('Progress extended the original total bound')
    w=PhaseWait(0,210);w.observe(0,'preparing');w.observe(44,'preparing')
    try:w.observe(45,'preparing')
    except TimeoutError as e:assert 'No observable phase progress' in str(e)
    else:raise AssertionError('Idle phase had no bound')
    w=PhaseWait(0,210);w.observe(0,'preparing');w.observe(9,'snapshot');w.observe(20,'request')
    assert current_client_failure('❌ Ошибка: Main run metadata or original owner admission is unavailable.'), 'Current main-menu error must stop preparation before a timeout'
    assert current_client_failure('╭ Ход не принят ╮'), 'Pre-request rejection must fail promptly'
    assert original_terminal_settlement_budget(600,310)==290 # No artificial 10-second post-story cap.
    assert original_terminal_settlement_budget(600,599)==1
    try:original_terminal_settlement_budget(600,600)
    except TimeoutError:pass
    else:raise AssertionError('Terminal observation extended the original total bound')
    print(json.dumps({'InertDriverChecks':8,'Passed':8,'ProcessesStarted':0,'RuntimeTestsExecuted':0}));sys.exit(0)
def daemon_pair_capture(session, evidence, prefix):
    paths={'Status':Path(session)/'game_state/control/gm_daemon_status.json',
           'Guard':Path(session).parent/'.boe_runtime/locks/gm-daemon-instance.lock'}
    evidence['SessionPath']=str(session)
    for name,path in paths.items():
        key=prefix+name
        try:
            raw=path.read_bytes()
            evidence[key+'RawHex']=raw.hex()
            evidence[key+'SHA256']=hashlib.sha256(raw).hexdigest()
        except OSError as failure:
            evidence[key+'ReadError']=type(failure).__name__+': '+str(failure)
    return evidence

def daemon_pair_decode(evidence,prefix,settled):
    return phase_evidence.daemon_pair_decode(evidence,prefix,settled)

def guarded_process_identity(pid, launcher):
    if type(pid) is not int or pid <= 1 or launcher.poll() is not None:
        raise RuntimeError('Original daemon process unavailable')
    def stat(pid):
        raw=(Path('/proc')/str(pid)/'stat').read_text()
        if int(raw.split(' ',1)[0])!=pid:
            raise RuntimeError('Original daemon process identity drift')
        values=raw.rsplit(')',1)[1].split()
        return (int(values[1]),int(values[2]),int(values[3]),int(values[19]))
    original=stat(pid)
    cursor=pid; seen=set()
    while cursor!=launcher.pid:
        if cursor<=1 or cursor in seen:
            raise RuntimeError('Target is not a descendant of the retained daemon launcher')
        seen.add(cursor); cursor=stat(cursor)[0]
    if original[1:3]!=(launcher.pid,launcher.pid) or stat(pid)!=original or launcher.poll() is not None:
        raise RuntimeError('Original daemon group, session or identity drift')
    return original

def daemon_settlement_proved(evidence):
    return phase_evidence.daemon_settlement_proved(evidence)

def phase_cleanup_proved(value):
    return phase_evidence.relay_phase_cleanup_proved(value)

def phase_admission(seed, previous, current_max, guardian=None):
    if previous and previous.get('RestoredAcceptedDataDiagnostic') is True:
        raise ValueError('Diagnostic restored result is not ordinary continuation')
    joint=seed.get('kind')==joint_seed_fixture.KIND
    expected_setup=42 if joint else 41
    if seed.get('kind') not in ('seeded-live-mortal',joint_seed_fixture.KIND) or seed.get('acceptedGmTurn') is not False or seed.get('setupTurn') != expected_setup:
        raise ValueError('Not an explicit setup-only Mortal seed')
    if previous is None:
        if current_max != expected_setup:raise ValueError('First phase requires unchanged setup turn')
    else:
        if previous.get('Success') is not True or not phase_cleanup_proved(previous):raise ValueError('Prior phase outcome/cleanup incomplete')
        if not phase_evidence.guardian_proved(guardian):
            raise ValueError('Prior independent guardian cleanup is not complete')
        if previous.get('SeedSessionId') != seed['sessionId'] or previous.get('BasePath') != seed['basePath']:
            raise ValueError('Prior phase belongs to a different seeded world')
        if previous.get('AcceptedTurnNumber') != current_max:raise ValueError('Prior story turn does not match current world')
        phase_evidence.retained_bytes_proved(Path(seed['basePath'])/'game_session',previous)
        prior=previous['DaemonSettlement']
        session=str(Path(seed['basePath'])/'game_session')
        if prior.get('SessionPath')!=session:raise ValueError('Prior daemon belongs to another exact session')
        current=daemon_pair_capture(session,{},'Final')
        for name in ('Status','Guard'):
            for suffix in ('RawHex','SHA256'):
                key='Final'+name+suffix
                if current.get(key)!=prior.get(key):raise ValueError('Current daemon pair changed since accepted phase')
        current.update({k:v for k,v in prior.items() if k.startswith('Original')})
        if not daemon_settlement_proved(current):raise ValueError('Current daemon pair is not settled')
    return current_max + 1

def load_relay_contract(folder):
    sys.path.insert(0,str(Path(folder).resolve()))
    import relay_contract
    if Path(relay_contract.__file__).resolve()!=Path(folder).resolve()/'relay_contract.py':raise RuntimeError('Wrong maintained relay module')
    return relay_contract

if len(sys.argv)==2 and sys.argv[1]=='--check-mortal-phase-admission':
    seed={'kind':'seeded-live-mortal','acceptedGmTurn':False,'setupTurn':41,'sessionId':'s','basePath':'b'}
    assert phase_admission(seed,None,41)==42
    for prior in [{},{'Success':True},{'Success':True,'LogicalLifecycleVerified':True}]:
        try:phase_admission(seed,prior,42,{})
        except ValueError:pass
        else:raise AssertionError('Incomplete continuation admitted')
    print(json.dumps({'InertMortalAdmissionCases':4,'Passed':4,'GameProcesses':0}));sys.exit(0)
if len(sys.argv)==3 and sys.argv[1]=='--check-mortal-relay-import':
    module=load_relay_contract(sys.argv[2])
    assert callable(module.request_close) and callable(module.read_close)
    print(json.dumps({'MaintainedRelayImported':True,'GameProcesses':0}));sys.exit(0)

def sha(data):
    return phase_evidence.sha(data)

def checked_action(raw):
    value=raw.decode('utf-8')
    if any(ord(c)<32 or ord(c)==127 for c in value):raise ValueError('Control character in player action')
    if not value.strip() or value.startswith('/'):raise ValueError('One ordinary player action required')
    return value

def strict_settings(raw):
    return phase_evidence.strict_settings(raw)

def put_setting(settings,key,value):
    return phase_evidence.put_setting(settings,key,value)

def checked_story_append(before,after,request):
    return phase_evidence.checked_mortal_story_append(before,after,request)


def checked_birth_confirmation_lines(lines):
    """Opt-in test expectation, never learned from the observed story, queue or runtime."""
    if not isinstance(lines, (list, tuple)) or len(lines)>16:
        raise ValueError('Invalid expected birth confirmation lines')
    prefixes=('Теперь вам принадлежит транспорт «','Вам доступно хранилище «')
    if any(type(line) is not str or not 1<=len(line)<=220 or
           any(not ch.isprintable() for ch in line) or
           not any(line.startswith(prefix) and line.endswith('».') and len(line)>len(prefix)+2 for prefix in prefixes)
           for line in lines) or len(set(lines))!=len(lines):
        raise ValueError('Invalid expected birth confirmation lines')
    return tuple(lines)


def relay_response_evidence(queue,request_bytes,binding,session_path,narrative,baseline=None, *, expected_birth_lines=()):
    request=json.loads(request_bytes);identity={k:request[k] for k in ('sessionId','requestId','turnNumber')}
    rows=[];narratives=[]
    for folder in sorted(queue.glob('request-*'),key=lambda p:int(p.name.split('-')[1])):
        def read(name):return strict_settings((folder/name).read_bytes().decode('utf-8-sig'))
        meta=read('request.json')
        if meta['TurnIdentity']!=identity or meta['TurnRequestSHA256']!=sha(request_bytes) or meta['SessionPath']!=str(session_path):raise ValueError('Foreign relay request')
        source_bytes=(folder/'game-request.json').read_bytes()
        source_path='input/turn_request.json' if meta['Kind']=='turn' else 'game_state/control/validation_repair_request.json'
        if meta['RequestPath']!=source_path or sha(source_bytes)!=meta['RequestSHA256'] or meta['Witnesses'][source_path]!=sha(source_bytes) or meta['Witnesses']['input/turn_request.json']!=sha(request_bytes):raise ValueError('Relay raw source mismatch')
        if meta['Kind']=='turn' and source_bytes!=request_bytes:raise ValueError('Relay raw turn request changed')
        if meta['Kind']=='turn' and baseline is not None:
            for name in ('pending_turn_snapshot.json','pending_turn_snapshot.authority.json'):
                path='game_state/control/'+name
                if sha((baseline/path).read_bytes())!=meta['Witnesses'].get(path):raise ValueError('Captured original snapshot differs from relay witness')
        prompt=(folder/'prompt.txt').read_bytes();dispatch=read('dispatch.json')
        if meta['QueueId']!=folder.name or meta['PromptSHA256']!=sha(prompt):raise ValueError('Relay prompt mismatch')
        if dispatch['disposition']!='submission-observed' or dispatch['inputBindingId']!=binding or dispatch['contentHash']!=sha(b'1\n'+prompt).upper():raise ValueError('Relay original submission mismatch')
        revision='live' if meta['Kind']=='turn' else str(json.loads(source_bytes).get('revalidationAttempt') or 1)
        if dispatch.get('operationKind')!=meta['Kind'] or dispatch.get('operationRevision')!=revision:raise ValueError('Relay operation kind/revision mismatch')
        response=(folder/'executing-response.json').read_bytes();reply=read('reply.json');started=read('started.json');execution=read('execution.json')
        if reply['QueueId']!=folder.name or reply['PromptSHA256']!=meta['PromptSHA256'] or reply['RequestSHA256']!=meta['RequestSHA256'] or reply['TurnRequestSHA256']!=sha(request_bytes):raise ValueError('Relay reply correlation mismatch')
        if reply['ResponseSHA256']!=sha(response) or started['ResponseSHA256']!=sha(response):raise ValueError('Executed response hash mismatch')
        if not phase_evidence.execution_closed(execution):raise ValueError('Relay consumer not settled')
        packet=json.loads(response)
        for write in packet['Writes']:
            if write['Path']=='output/narrative_response.json':narratives.append(write['Data']['response'])
        rows.append({'QueueId':folder.name,'Kind':meta['Kind'],'RequestSHA256':meta['RequestSHA256'],'ResponseSHA256':sha(response),'Dispatch':dispatch,'Execution':execution})
    if not rows or rows[0]['Kind']!='turn' or any(r['Kind'] not in ('turn','repair') for r in rows) or sum(r['Kind']=='turn' for r in rows)!=1:raise ValueError('Unexpected relay operation sequence')
    lines=checked_birth_confirmation_lines(expected_birth_lines)
    if narrative is not None:
        if not narratives:raise ValueError('Missing actual final GM narrative')
        expected=narratives[-1]+('\n\n'+'\n'.join(lines) if lines else '')
        if narrative!=expected:raise ValueError('Story differs from actual final GM narrative and exact expected client confirmations')
    return rows


if len(sys.argv)==2 and sys.argv[1]=='--check-mortal-relay-evidence':
    import tempfile
    with tempfile.TemporaryDirectory(prefix='mortal-relay-evidence-') as tmp:
        queue=Path(tmp);session_path=queue/'session'
        original={'sessionId':'s','requestId':'r','turnNumber':42,'playerAction':'a'}
        raw=json.dumps(original).encode();identity={k:original[k] for k in ('sessionId','requestId','turnNumber')}
        for ordinal,kind in enumerate(('turn','repair'),1):
            folder=queue/f'request-{ordinal}-inert';folder.mkdir()
            source=raw if kind=='turn' else json.dumps(dict(identity,revalidationAttempt=2,issues=['correct output'])).encode()
            source_path='input/turn_request.json' if kind=='turn' else 'game_state/control/validation_repair_request.json'
            prompt=(kind+' prompt').encode();response=json.dumps({'Writes':[{'Path':'output/narrative_response.json','Data':{'response':kind+' GM'}}]}).encode()
            meta=dict(QueueId=folder.name,Kind=kind,SessionPath=str(session_path),TurnIdentity=identity,TurnRequestSHA256=sha(raw),RequestSHA256=sha(source),PromptSHA256=sha(prompt),RequestPath=source_path,Witnesses={source_path:sha(source),'input/turn_request.json':sha(raw)})
            for name,data in [('game-request.json',source),('prompt.txt',prompt),('executing-response.json',response)]: (folder/name).write_bytes(data)
            dispatch=dict(disposition='submission-observed',inputBindingId='binding',contentHash=sha(b'1\n'+prompt).upper(),operationKind=kind,operationRevision='live' if kind=='turn' else '2')
            for name,data in [('request.json',meta),('dispatch.json',dispatch),('reply.json',dict(QueueId=folder.name,PromptSHA256=sha(prompt),RequestSHA256=sha(source),TurnRequestSHA256=sha(raw),ResponseSHA256=sha(response))),('started.json',dict(ResponseSHA256=sha(response))),('execution.json',dict(Executed=True,ExitCode=0,ChildExited=True,IoDrained=True))]: (folder/name).write_text(json.dumps(data))
        assert len(relay_response_evidence(queue,raw,'binding',session_path,'repair GM'))==2
        captions=('Теперь вам принадлежит транспорт «Повозка».','Вам доступно хранилище «Кладовая».')
        exact='repair GM'+'\n\n'+'\n'.join(captions)
        assert len(relay_response_evidence(queue,raw,'binding',session_path,exact,expected_birth_lines=captions))==2
        for bad_value,bad_lines in (
                (exact,()), ('turn GM'+'\n\n'+'\n'.join(captions),captions),
                (exact+'\n'+captions[0],captions), ('repair GM',captions),
                (exact,tuple(reversed(captions))),
                ('repair GM\n\nНепроверенное сообщение.',('Непроверенное сообщение.',))):
            try:relay_response_evidence(queue,raw,'binding',session_path,bad_value,expected_birth_lines=bad_lines)
            except ValueError:pass
            else:raise AssertionError('Unqualified story or final suffix accepted')

        baseline=queue/'baseline';(baseline/'game_state/control').mkdir(parents=True)
        first=queue/'request-1-inert';first_meta=json.loads((first/'request.json').read_bytes())
        for name in ('pending_turn_snapshot.json','pending_turn_snapshot.authority.json'):
            path='game_state/control/'+name;(baseline/path).write_bytes(name.encode())
            first_meta['Witnesses'][path]=sha(name.encode())
        (first/'request.json').write_text(json.dumps(first_meta))
        assert len(relay_response_evidence(queue,raw,'binding',session_path,'repair GM',baseline))==2
        target=baseline/'game_state/control/pending_turn_snapshot.json';target.write_bytes(b'changed')
        try:relay_response_evidence(queue,raw,'binding',session_path,'repair GM',baseline)
        except ValueError:pass
        else:raise AssertionError('Tampered captured original accepted')
        target.write_bytes(b'pending_turn_snapshot.json')
        dispatch['operationRevision']='3';(folder/'dispatch.json').write_text(json.dumps(dispatch))
        try:relay_response_evidence(queue,raw,'binding',session_path,'repair GM')
        except ValueError:pass
        else:raise AssertionError('Wrong repair revision admitted')
        dispatch['operationRevision']='2';(folder/'dispatch.json').write_text(json.dumps(dispatch))
        (folder/'execution.json').unlink()
        assert not all((q/'execution.json').exists() for q in queue.glob('request-*'))
    print(json.dumps({'InertTurnAndDifferentRepairEvidence':True,'WrongRevisionRefused':True,'PendingDrainNotReady':True,'GameProcesses':0}));sys.exit(0)

def observed_rejected_cleanup(request_bytes, queue, binding, session, baseline, action_text, story_before, story, ledger_witness, ledger_binding):
    # The same actual raw queue validator checks bytes, dispatch, identities,
    # hashes and drained execution. No ledger/boolean alone certifies rejection.
    def terminal_keys(path):
        value=strict_settings(path.read_bytes())
        if type(value.get('schemaVersion')) is not int or value['schemaVersion']!=1:raise ValueError('Terminal key schema')
        return value['keys']
    pending=['input/turn_request.json','game_state/control/pending_turn_snapshot.json',
        'game_state/control/pending_turn_snapshot.authority.json','game_state/control/pending_turn_snapshot',
        'ready/turn_complete.json','ready/turn_error.json',
        'game_state/control/validation_repair_request.json','output/validation_repair_request.json',
        'game_state/control/validation_repair_ready.json']
    keys_before=phase_evidence.terminal_ledger_witness_keys(ledger_witness,ledger_binding,session,request_bytes)
    if keys_before is None:return False
    rows=relay_response_evidence(queue,request_bytes,binding,session,None,baseline)
    request=json.loads(request_bytes)
    observation={'RequestIdentity':{k:request[k] for k in ('sessionId','requestId','turnNumber')},
                 'ValidatedOriginalQueue':True,'Executions':[row['Execution'] for row in rows]}
    relative='game_state/control/gm_observed_terminal_requests.json'
    return phase_evidence.rejected_restored_for_cleanup(request,keys_before,
        terminal_keys(session/relative),action_text,story_before,story.read_bytes(),
        [p for p in pending if (session/p).exists()],observation)


def observed_joint_hold_sources(request_bytes,session,baseline,held_bytes,story_before,story,generation):
    def read(path):return phase_evidence._restored_plain_path(path).read_bytes()
    manifest='game_state/control/pending_turn_snapshot.json';authority='game_state/control/pending_turn_snapshot.authority.json'
    return phase_evidence.joint_hold_source_readback(request_bytes=request_bytes,current_request=read(session/'input/turn_request.json'),
        manifest_bytes=read(baseline/manifest),current_manifest=read(session/manifest),authority_bytes=read(baseline/authority),current_authority=read(session/authority),
        held_bytes=held_bytes,current_pending=read(session/'game_state/control/pending_wound_resolutions.json'),
        source_bytes={path:read(session/path) for path in phase_evidence.JOINT_HOLD_PROTECTED_PATHS},
        story_path=story.relative_to(session).as_posix(),story_before=story_before,story_after=read(story),generation=generation)


def observed_joint_hold_cleanup(request_bytes,queue,binding,session,baseline,held_bytes,story_before,story,ledger_witness,ledger_binding,original_record):
    # The caller proves the fresh foreground main menu and specific warning separately.
    rows=relay_response_evidence(queue,request_bytes,binding,session,None,baseline)
    if len(rows)!=1 or rows[0]['Kind']!='turn':raise ValueError('Joint refusal requires just one executed GM original')
    req=strict_settings(request_bytes);keys_before=phase_evidence.terminal_ledger_witness_keys(ledger_witness,ledger_binding,session,request_bytes)
    keys_after=phase_evidence._terminal_ledger_keys(phase_evidence._restored_plain_path(session/phase_evidence.TERMINAL_LEDGER_PATH).read_bytes())
    key=f"{req['sessionId']}|{req['requestId']}|{req['turnNumber']}"
    if keys_before is None or key in keys_before or set(keys_after)!=set(keys_before)|{key} or len(keys_after)!=len(keys_before)+1:
        raise ValueError('Joint refusal terminal ledger is not the original completion')
    receipt=observed_joint_review_receipt(req,queue,original_record)
    return {'OriginalQueue':rows[0],'ReviewReceipt':receipt,'SourceReadback':observed_joint_hold_sources(request_bytes,session,baseline,held_bytes,story_before,story,original_record['GenerationId'])}

def observed_joint_review_receipt(req,queue,original_record,*,require_pass=False):
    import relay_review
    if Path(relay_review.__file__).resolve()!=queue.parent/'relay'/'relay_review.py':
        raise RuntimeError('Wrong maintained reviewer module')
    reviews=list(queue.glob('review-*'))
    if len(reviews)!=1:raise ValueError('Joint original requires exactly one detached review')
    review=relay_review.read_review(queue,reviews[0]);expected={'RunId':original_record['RunId'],'Generation':original_record['GenerationId'],
        'Session':req['sessionId'],'Request':req['requestId'],'Turn':req['turnNumber'],'Attempt':1}
    def read_review_file(name,limit):return relay_contract.read_bounded(review.directory/name,limit=limit,label=name)
    validate=phase_evidence.joint_review_acceptance_received if require_pass else phase_evidence.joint_review_refusal_received
    receipt=validate(request={'RequestId':review.request_id,'PacketDigest':review.digest,'Owner':review.owner.fields()},
        packet_bytes=review.packet,verdict_bytes=read_review_file('review-verdict.json',review.verdict_bytes),
        reply=strict_settings(read_review_file('review-reply.json',relay_contract.HEADER_BYTES)),
        received=strict_settings(read_review_file('review-received.json',relay_contract.HEADER_BYTES)),expected_owner=expected)
    return receipt


def receipt_check_budget(deadline,now):
    remaining=deadline-now
    if remaining<=0:raise TimeoutError('Original evidence work bound exhausted; preserve cleanup reserve')
    return min(30,remaining)

if len(sys.argv)==2 and sys.argv[1]=='--check-mortal-receipt-budget':
    assert receipt_check_budget(100,50)==30 and receipt_check_budget(100,90)==10
    for now in (100,101):
        try:receipt_check_budget(100,now)
        except TimeoutError:pass
        else:raise AssertionError('Cleanup reserve consumed')
    print('PASS receipt verifier bounded by original work deadline; cleanup reserve unchanged')
    sys.exit(0)

def checked_typed_receipt(value,request):
    return phase_evidence.checked_mortal_outcome(value,request)

if len(sys.argv)==2 and sys.argv[1]=='--check-mortal-cleanup-observation':
    # Source-order regression, not a runtime/ownership qualification.
    import ast
    tree=ast.parse(Path(__file__).read_text())
    branch=next(n for n in ast.walk(tree) if isinstance(n,ast.If) and isinstance(n.test,ast.Name) and n.test.id=='accepted')
    lines={}
    for n in branch.body:
        if isinstance(n,ast.Assign):
            for target in n.targets:
                if isinstance(target,ast.Name) and target.id in ('client_wait','client_prompt','helper'):lines[target.id]=n.lineno
                if isinstance(target,ast.Subscript) and isinstance(target.slice,ast.Constant) and target.slice.value=='AcceptedGameTurns':lines['accepted']=n.lineno
    assert lines['client_wait']<lines['helper'] and lines['client_prompt']<lines['helper']<lines['accepted']
    print('PASS observed UI cleanup state precedes fallible verifier; accepted evidence remains later')
    sys.exit(0)

if len(sys.argv)==2 and sys.argv[1]=='--check-mortal-story-contract':
    request={'sessionId':'s','requestId':'r','turnNumber':42,'playerAction':'a'}
    before=b'{"turn":41}\n'
    row={'turn':42,'realm':'Mortal World','player':'a','narrative':'GM'}
    after=before+json.dumps(row).encode()+b'\n'
    assert checked_story_append(before,after,request)==row
    try:checked_story_append(before,before+json.dumps(dict(row,requestId='foreign')).encode()+b'\n',request)
    except ValueError:pass
    else:raise AssertionError('Conflicting story identity accepted')
    receipt=dict(kind='ReceiptAppended',historyBefore=dict(present=False,sha256=None),historyAfter=dict(present=True,sha256='d'*64),valid=True,publicationAuthority=False,sessionId='s',requestId='r',turn=42,priorCount=0,currentCount=1,snapshotToken='A'*64,declarationFingerprint='sha256:'+'b'*64,receiptFingerprint='sha256:'+'c'*64)
    assert checked_typed_receipt(receipt,request)==receipt
    for key,value in [('requestId','other'),('sessionId','other'),('turn',43),('valid',False),('publicationAuthority',True),('currentCount',2),('snapshotToken',''),('receiptFingerprint','')]:
        try:checked_typed_receipt(dict(receipt,**{key:value}),request)
        except ValueError:pass
        else:raise AssertionError('Bad typed receipt admitted: '+key)
    print('PASS actual Mortal story + separate exact typed receipt; 8 negative correlations')
    sys.exit(0)

if len(sys.argv)==2 and sys.argv[1]=='--check-mortal-evidence':
    assert checked_action('Осматриваю берег'.encode())=='Осматриваю берег'
    for code in list(range(32))+[127]:
        try:checked_action(('a'+chr(code)+'b').encode())
        except ValueError:pass
        else:raise AssertionError('Control admitted')
    request={'turnNumber':42,'requestId':'r','playerAction':'a'}
    prefix=b'{"turn":41}\n';row={'turn':42,'realm':'Mortal World','player':'a','narrative':'GM'}
    suffix=json.dumps(row).encode()+b'\n'
    assert checked_story_append(prefix,prefix+suffix,request)==row
    for invalid in [b'changed'+suffix,prefix+suffix+suffix,prefix]:
        try:checked_story_append(prefix,invalid,request)
        except ValueError:pass
        else:raise AssertionError('Wrong story append admitted')
    settings=strict_settings(b'{"language":"en","GmWorkerBridgeProfiles":[1],"Other":true}')
    put_setting(settings,'Language','ru');assert settings['language']=='ru' and settings['GmWorkerBridgeProfiles']==[1] and settings['Other']
    try:strict_settings(b'{"Language":"en","language":"ru"}')
    except ValueError:pass
    else:raise AssertionError('Config duplicate admitted')
    print(json.dumps({'InertMortalEvidenceChecks':40,'ProcessesStarted':0}));sys.exit(0)

from relay_phase_evidence import require_native_bootstrap_path_budget

if len(sys.argv)==2 and sys.argv[1]=='--check-mortal-native-path-budget':
    suffix=len(('/boe-native-'+'0'*32+'/owner').encode('utf-8'))
    for root in ['/'+('a'*(107-suffix-1)), '/'+('é'*20)+('a'*(107-suffix-41))]:
        assert require_native_bootstrap_path_budget(root)==107
        try:require_native_bootstrap_path_budget(root+'a')
        except ValueError:pass
        else:raise AssertionError('108-byte native bootstrap path was accepted')
    print('PASS native bootstrap path budget: ASCII and UTF-8 107/108 boundaries')
    sys.exit(0)

def prepare_restored_diagnostic(descriptor,out,receipt_helper,driver,nonce):
    """One isolated import of proven DATA; no owner/status/pending authority copied."""
    def exact_file(path):return phase_evidence._restored_plain_path(path).read_bytes()
    source_paths=descriptor['SourceEvidence']
    if set(source_paths)!={'Probe','Guardian','Request','Config'}:raise ValueError('Incomplete restored source evidence')
    source={key:exact_file(path) for key,path in source_paths.items()}
    base=phase_evidence._restored_plain_path(descriptor['BasePath'],True)
    data=phase_evidence._restored_plain_path(descriptor['DataPath'],True)
    runtime=phase_evidence._restored_plain_path(descriptor['RuntimePath'],True)
    for path in [out,data,runtime,*[Path(x) for x in source_paths.values()]]:
        if path==base or base in path.parents or path in base.parents:raise ValueError('Overlapping diagnostic preparation')
    expected=phase_evidence.restored_mortal_diagnostic_admission(descriptor,source['Probe'],source['Guardian'],source['Request'],source['Config'],data,base,nonce)
    if expected!=45:raise ValueError('Restored accepted DATA provenance refused')
    package,package_sha=phase_evidence.relay_package_preflight(out,runtime,driver)
    phase_evidence.receipt_package_proved(receipt_helper,package['ReceiptHelperPins'])
    original=strict_settings(source['Probe'])['PhasePackage']
    for key in ['RuntimePins','RelayPins','ReceiptHelperPins']:
        if package[key]!=original[key]:raise ValueError('Diagnostic runtime changed from accepted source')
    for path in runtime.rglob('*'):
        if path.is_symlink():raise ValueError('Linked runtime')
        if path.is_file():phase_evidence._restored_plain_path(path)
    # Read/corroborate every byte before creating the destination. Historical
    # outputs remain DATA, with no ready marker, pending request or dispatch.
    retained={name:exact_file(data/name) for name in phase_evidence.RESTORED_MORTAL_DATA_PATHS}
    if any(sha(value)!=descriptor['DataPins'][name] for name,value in retained.items()):raise ValueError('Restored DATA changed before import')
    runtime_bytes={};runtime_modes={}
    for name,digest in package['RuntimePins'].items():
        relative=Path(name)
        if relative.is_absolute() or '..' in relative.parts or str(relative)!=name:raise ValueError('Invalid pinned runtime path')
        value=exact_file(runtime/relative)
        if sha(value)!=digest:raise ValueError('Pinned runtime changed before import')
        runtime_bytes[name]=value
        # Preserve only owner execution needed by native/apphost binaries.
        # Never copy privileged/group/other permissions or source ACL metadata.
        runtime_modes[name]=0o700 if phase_evidence._restored_plain_path(runtime/relative).stat().st_mode & 0o100 else 0o600
    session=base/'game_session';session.mkdir()
    for name,value in retained.items():
        target=session/name;target.parent.mkdir(parents=True,exist_ok=True)
        with target.open('xb') as stream:stream.write(value)
    with (session/'config.json').open('xb') as stream:stream.write(source['Config'])
    for name,value in runtime_bytes.items():
        target=session/'_runtime'/name;target.parent.mkdir(parents=True,exist_ok=True)
        with target.open('xb') as stream:stream.write(value)
        target.chmod(runtime_modes[name])
        if target.stat().st_mode & 0o7777 != runtime_modes[name]:raise ValueError('Imported runtime mode differs')
    if phase_evidence.relay_inventory(session/'_runtime')!=package['RuntimePins']:raise ValueError('Imported runtime differs')
    # A retained one-use descriptor is not a seed or an original stopped owner.
    return base,session,session/'_runtime',expected,package,package_sha

def prepare_cold_loaded_phase(descriptor,out,receipt_helper,driver,previous,route,current_max):
    admitted=phase_evidence.require_cold_loaded_host(descriptor,out,previous=previous,route=route,current_max=current_max)
    ship=Path(admitted['RuntimeRoot'])
    package,package_sha=phase_evidence.relay_package_preflight(out,ship,driver)
    phase_evidence.receipt_package_proved(receipt_helper,package['ReceiptHelperPins'])
    return admitted,package,package_sha

def cold_loaded_operational_context(admitted,out,session):
    if (session/'config.json').read_bytes()!=admitted['ConfigBytes']:
        raise ValueError('Cold operational config changed after admission')
    queue=phase_evidence._restored_plain_path(out/'queue',True)
    if any(queue.iterdir()):raise ValueError('Cold precreated queue is not empty')
    temp=Path(admitted['TemporaryRoot'])
    if temp.exists() or temp.is_symlink():raise ValueError('Cold short temp must be fresh')
    return admitted['Pipe'],admitted['Command'],queue,temp

assert len(sys.argv) in (5,6), 'phase-root seed-manifest action-file evidence-helper-dll [previous-result]'
receipt_helper=Path(sys.argv[4]).resolve();assert receipt_helper.is_file()
receipt_helper_sha=sha(receipt_helper.read_bytes())
out=Path(sys.argv[1]).resolve();seed_path=Path(sys.argv[2]).resolve()
trace_profile=phase_evidence.load_physical_trace_profile(out,os.environ)
reviewer_choice=trace_profile.get('ReviewerChoice')
if 'ReviewerChoice' in trace_profile and type(reviewer_choice) is not bool:raise ValueError('Explicit Boolean reviewer choice required')
seed_bytes=seed_path.read_bytes();seed=strict_settings(seed_bytes)
restored_diagnostic=seed.get('kind')=='restored-accepted-data-diagnostic'
cold_loaded=seed.get('Kind')=='cold-loaded-save43-fresh-host'
temporary_root=Path(seed['TemporaryRoot']) if cold_loaded else out/'tmp'
require_native_bootstrap_path_budget(temporary_root) # Before processes, directories or operational writes.
trace_base=Path(seed['BasePath'] if restored_diagnostic or cold_loaded else seed['basePath'])
phase_evidence.require_physical_trace_admission(trace_base,out,trace_profile,os.environ)
assert out.is_dir() and not (out/'probe-result.json').exists() and (cold_loaded or not (out/'queue').exists())
assert os.environ.get('TERM')=='dumb'
route_path=out/'console-route.json'
route_bytes=route_path.read_bytes() if route_path.exists() else None
route=console_routes.checked_route(strict_settings(route_bytes) if route_bytes is not None else None)
expected_birth_lines=checked_birth_confirmation_lines(trace_profile.get('ExpectedBirthConfirmationLines', ()))
if expected_birth_lines and (route['Route']!='birth' or restored_diagnostic or cold_loaded or len(sys.argv)!=5 or trace_profile.get('ExpectedTurn')!=42):
    raise ValueError('Birth confirmations require a fresh original birth test profile')
action_bytes=Path(sys.argv[3]).read_bytes();action=checked_action(action_bytes)
previous_bytes=Path(sys.argv[5]).read_bytes() if len(sys.argv)==6 else None
previous=strict_settings(previous_bytes) if previous_bytes is not None else None
if route['Route']=='ordinary-save-with-storage-retrieve':
    if sys.flags.optimize:raise ValueError('Retrieve-save requires normal assertion-enabled fixture execution')
    console_routes.require_storage_retrieve_profile(trace_profile,action_bytes,route_bytes,seed_bytes,previous_bytes)
large_prior_launch=None
if route['Route']=='self-save-load-turn':
    large_prior_launch=phase_evidence.require_self_save_launch(out,seed_path,seed_bytes,action_bytes,receipt_helper,trace_profile,previous,sys.flags.optimize)
if restored_diagnostic and route['Route']!='birth':raise ValueError('Diagnostic import cannot run local storage routes')
if cold_loaded:
    if trace_profile.get('SeedSHA256')!=sha(seed_bytes) or trace_profile.get('ActionSHA256')!=sha(Path(sys.argv[3]).read_bytes()):raise ValueError('Cold descriptor/action profile pin differs')
    cold_admission,package_manifest,package_sha=prepare_cold_loaded_phase(seed,out,receipt_helper,__file__,previous,route['Route'],43)
    base=Path(cold_admission['BasePath']);session=base/'game_session';ship=Path(cold_admission['RuntimeRoot'])
    expected_turn=cold_admission['ExpectedTurn'];historical_session=cold_admission['SessionId']
elif restored_diagnostic:
    if previous is not None:raise ValueError('Diagnostic import cannot use prior owner continuation')
    base,session,ship,expected_turn,package_manifest,package_sha=prepare_restored_diagnostic(
        seed,out,receipt_helper,__file__,os.environ.get('BOE_TEST_GAME_LOOP_FAILURE_NONCE'))
    historical_session=seed['SourceSessionId']
else:
    base=Path(seed['basePath']).resolve();session=base/'game_session'
    ship=phase_evidence.self_save_runtime_root(base) if route['Route']=='self-save-load-turn' else session/'_runtime'
    assert str(base)==seed['basePath'] and session.is_dir() and ship.is_dir()
    package_manifest,package_sha=phase_evidence.relay_package_preflight(out,ship,__file__)
    phase_evidence.receipt_package_proved(receipt_helper,package_manifest['ReceiptHelperPins'])
    historical_session=seed['sessionId']
if package_manifest.get('LargePriorStory')!=trace_profile.get('LargePriorStory'):
    raise ValueError('Large prior history package/profile differs')
# This distinct fixture route observes the ordinary post-publication refusal
# without a selected-review preview. It grants no authority and leaves all
# exact package/descriptor/deployed and original lifecycle checks mandatory.
joint_postpublication_diagnostic=phase_evidence.joint_postpublication_diagnostic_profile(
    trace_profile,seed,route,previous)
if seed.get('kind')==joint_seed_fixture.KIND and previous is None:
    if ((reviewer_choice is not True and not joint_postpublication_diagnostic) or package_manifest.get('JointSeedModuleSHA256')!=sha(Path(joint_seed_fixture.__file__).read_bytes())
            or package_manifest.get('JointSeedDescriptorSHA256')!=sha(seed_bytes)):
        raise ValueError('Joint fixture requires explicit configured reviewer and matching module')
    joint_seed_fixture.validate_deployed(seed,base)
if package_manifest.get('ConsoleRouteModuleSHA256')!=sha(Path(console_routes.__file__).read_bytes()):
    raise ValueError('Finite console module differs from prepared package')
if route['Route'] not in ('birth','self-save-load-turn') and not cold_loaded and (previous is None or restored_diagnostic):
    raise ValueError('Finite storage routes require an ordinary accepted predecessor')
load_nonce=phase_evidence.require_route_load_nonce(route['Route'],trace_profile,os.environ)
story=session/'stories/mortal_life_2.jsonl'
story_before=story.read_bytes()
setup_line=story_before.splitlines()[0]
if not restored_diagnostic and not cold_loaded:
    assert hashlib.sha256(setup_line).hexdigest()==seed['setupStoryEntrySha256'], 'Setup marker changed'
if 'LargePriorStory' in trace_profile:
    if route['Route']!='self-save-load-turn' or previous is not None or restored_diagnostic or cold_loaded:
        raise ValueError('Large prior story restricted to explicit fresh self-Save/Load profile')
    prior=phase_evidence.prior_fixture_readback(session,trace_profile['LargePriorStory'])
    if prior!=large_prior_launch:raise ValueError('Prior story launch witness changed')
    # The independent fixture parser just checked every prior row, none
    # with requestId. Only these turn/identity projections are consumed
    # below. Keep the small actual setup story exact.
    all_entries=[json.loads(line) for line in story_before.decode('utf-8-sig').splitlines() if line.strip()]
    all_entries.append({'turn':prior['MaximumTurn']})
else:
    all_entries=[json.loads(line) for path in (session/'stories').glob('*.jsonl') for line in path.read_text(encoding='utf-8-sig').splitlines() if line.strip()]
guardian_bytes=Path(sys.argv[5]).with_name('guardian.json').read_bytes() if previous else None
guardian=strict_settings(guardian_bytes) if previous else None
joint_held_reentry=trace_profile.get('DiagnosticBudgetProfile')=='guided-joint-held-reentry'
joint_held_cancel=trace_profile.get('DiagnosticBudgetProfile')=='guided-joint-held-cancel'
joint_held_original=joint_held_reentry or joint_held_cancel
joint_cancelled_successor=trace_profile.get('DiagnosticBudgetProfile')=='guided-joint-after-held-cancel'
if joint_held_original:
    if not previous or restored_diagnostic or cold_loaded or reviewer_choice is not True:raise ValueError('Cold held route needs prior exact selected original')
    phase_evidence.require_joint_hold_predecessor(trace_profile,seed,previous_bytes,guardian_bytes,package_manifest,max(row['turn'] for row in all_entries),base,session)
    expected_turn=43
    prior_request_bytes=phase_evidence._restored_plain_path(Path(sys.argv[5]).with_name('actual-turn-request.json')).read_bytes()
    if sha(prior_request_bytes)!=previous['ActualRequestSHA256'] or strict_settings(prior_request_bytes)!=previous['ActualRequest']:
        raise ValueError('Prior exact held request witness differs')
    if sha(seed_bytes)!=previous['SeedManifestSha256']:raise ValueError('Prior held seed descriptor changed')
    held_root=strict_settings(phase_evidence._restored_plain_path(session/'game_state/control/pending_wound_resolutions.json').read_bytes())
    joint_original_held=base64.b64decode(held_root['jointRepairCheckpoint']['guidedHoldBase64'],validate=True)
    if sha(joint_original_held)!=previous['JointHoldClosingSourceReadback']['OriginalGuidedHoldSHA256']:raise ValueError('Prior frozen original guided hold differs')
    joint_prior_ledger=phase_evidence._restored_plain_path(session/phase_evidence.TERMINAL_LEDGER_PATH).read_bytes()
    if not (session/'ready/turn_complete.json').is_file() or (session/'ready/turn_error.json').exists():raise ValueError('Original held completion signal absent or contradictory')
    if joint_held_cancel:
        cancel_plan=phase_evidence.held_cancellation_readback_plan(
            phase_evidence._restored_plain_path(session/phase_evidence._HELD_CANCEL_MANIFEST).read_bytes(),
            phase_evidence._restored_plain_path(session/phase_evidence._HELD_CANCEL_AUTHORITY).read_bytes(),previous)
        cancel_plan_bytes=json.dumps(cancel_plan,sort_keys=True,separators=(',',':')).encode('utf-8')
        with (out/'held-cancel-plan.json').open('xb') as target:target.write(cancel_plan_bytes)
        with (out/'cancelled-original-request.json').open('xb') as target:target.write(prior_request_bytes)
elif joint_cancelled_successor:
    if not previous or restored_diagnostic or cold_loaded or reviewer_choice is not True:
        raise ValueError('Cancelled successor requires its exact selected retained base')
    source=Path(sys.argv[5])
    cancelled_plan_bytes=phase_evidence._restored_plain_path(source.with_name('held-cancel-plan.json')).read_bytes()
    cancelled_request_bytes=phase_evidence._restored_plain_path(source.with_name('cancelled-original-request.json')).read_bytes()
    retired_original=phase_evidence.require_joint_cancelled_predecessor(trace_profile,seed,previous_bytes,guardian_bytes,
        cancelled_plan_bytes,cancelled_request_bytes,package_manifest,max(row['turn'] for row in all_entries),base,session)
    if sha(seed_bytes)!=previous['SeedManifestSha256']:raise ValueError('Cancelled successor seed changed')
    expected_turn=43
elif not restored_diagnostic and not cold_loaded:expected_turn=phase_admission(seed,previous,max(row['turn'] for row in all_entries),guardian)
if previous and not joint_held_original and not joint_cancelled_successor:
    assert package_manifest==previous['PhasePackage'], 'Immutable phase package changed'
    assert previous['ReceiptHelperPins']==package_manifest['ReceiptHelperPins'], 'Receipt helper changed between phases'
    assert previous['SeedManifestSha256']==hashlib.sha256(seed_bytes).hexdigest()
    assert previous['StoryPath']==str(story) and previous['StoryAfterSHA256']==sha(story_before), 'Prior exact story file changed'
    prior_request_bytes=Path(sys.argv[5]).with_name('actual-turn-request.json').read_bytes()
    assert sha(prior_request_bytes)==previous['ActualRequestSHA256'] and json.loads(prior_request_bytes)==previous['ActualRequest']
    old=previous['AcceptedStory'];prior_rows=[json.loads(row) for row in story_before.decode('utf-8-sig').splitlines() if row.strip()]
    assert prior_rows[-1]==old and old['turn']==previous['ActualRequest']['turnNumber'] and old['player']==previous['ActualRequest']['playerAction']
    checked_typed_receipt(previous['TypedReceiptEvidence'],previous['ActualRequest'])
    assert phase_evidence.history_witness_matches_pins(previous['TypedReceiptEvidence']['historyAfter'],phase_evidence.relay_world_inventory(session)), 'Prior accepted history changed'
    current_owner=strict_settings((base/'.boe_runtime/gm-runs/main.json').read_bytes())
    assert current_owner==previous['StoppedRecord'], 'Previous complete stopped owner evidence changed'
elif not joint_held_original and not joint_cancelled_successor:
    assert not (base/'.boe_runtime/gm-runs/main.json').exists(), 'Initial export unexpectedly contains main authority'
for pending in ['input/turn_request.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json','game_state/control/pending_turn_snapshot','ready/turn_complete.json','ready/turn_error.json']:
    if not joint_held_original:assert not (session/pending).exists(), 'Pending state is not a new phase: '+pending
controlled_refusal=False;relay_mode=True
total_seconds,work_seconds,client_cleanup_seconds,provider_seconds=phase_evidence.mortal_live_budget(trace_profile,seed,route,previous)
relay_contract=load_relay_contract(out/'relay')
if cold_loaded:
    pipe,command,relay_queue,temporary_root=cold_loaded_operational_context(cold_admission,out,session)
else:
    relay_queue=out/'queue';relay_queue.mkdir()
baseline=out/'original-baseline';baseline.mkdir()
if route['Route']!='self-save-load-turn':
    shutil.copytree(session/'game_state',baseline/'game_state') # One pre-action DATA capture; no live authority reuse.
if joint_held_original:
    if observed_joint_hold_sources(prior_request_bytes,session,baseline,joint_original_held,story_before,story,previous['StoppedRecord']['Identity']['GenerationId'])!=previous['JointHoldClosingSourceReadback']:
        raise ValueError('Prior held source readback differs before new owner')
if not cold_loaded:pipe='og-'+uuid.uuid4().hex[:12]
quote=lambda v:"'"+str(v).replace("'","''")+"'"
if not cold_loaded:command='& '+quote('/usr/bin/python3')+' '+quote(out/'relay/relay_cli.py')+' --session '+quote(session)+' --queue '+quote(relay_queue)+' --model dots-finish-relay'
env = {k:v for k,v in os.environ.items() if not k.upper().startswith('OPENCODE_')}
for key, folder in [('XDG_CONFIG_HOME','config'),('XDG_DATA_HOME','data'),('XDG_STATE_HOME','state'),('XDG_CACHE_HOME','cache'),('TMPDIR','tmp')]:
    path=temporary_root if key=='TMPDIR' else out/folder
    if cold_loaded:path.mkdir(mode=0o700)
    else:path.mkdir()
    env[key]=str(path)
if cold_loaded:env['TMP']=env['TEMP']=str(temporary_root)
for key in ['OPENCODE_DISABLE_PROJECT_CONFIG','OPENCODE_DISABLE_AUTOUPDATE','OPENCODE_DISABLE_EXTERNAL_SKILLS','OPENCODE_DISABLE_CLAUDE_CODE']:env[key]='1'
install = out
env.update(NPM_CONFIG_USERCONFIG=str(install/'empty-user.npmrc'),NPM_CONFIG_GLOBALCONFIG=str(install/'empty-global.npmrc'),NPM_CONFIG_CACHE=str(out/'npm-cache'),NPM_CONFIG_IGNORE_SCRIPTS='true')
config_path=session/'config.json'
# State-only exporter intentionally has no operational config. First phase
# starts with normal GameSettings defaults plus this explicit local test profile.
# A continuation must retain its existing profile rather than recreate defaults.
if previous and not config_path.exists():raise ValueError('Continuation config disappeared')
config_before=config_path.read_bytes() if config_path.exists() else b'{}'
phase_settings=strict_settings(config_before)
if not previous and not restored_diagnostic and not cold_loaded:
    profile_key=next((k for k in phase_settings if k.casefold()=='gmcliinputprofile'),'GmCliInputProfile')
    profile=dict(phase_settings.get(profile_key) or {})
    for key,value in {'IdleMarker':'NEUTRAL READY','PromptPrefix':'RELAY> ','WorkingMarker':'NEUTRAL WORKING','BlockedMarkers':['RELAY ERROR'],'ObservationTimeoutMilliseconds':15000}.items():put_setting(profile,key,value)
    for key,value in {'Language':'ru','MusicEnabled':False,'SoundEnabled':False,'GenerateSceneImages':False,'ShowImagesInConsole':False,'ImageProvider':'off',
        'GmBridgeEnabled':True,'GmBridgeBackend':'OwnedTerminal','GmMainOwnerBackend':'NativeLineage','GmBridgeAutoStart':False,
        'GmCliInputProfile':profile}.items():put_setting(phase_settings,key,value)
if cold_loaded:
    if config_before!=cold_admission['ConfigBytes']:raise ValueError('Cold settings changed before launch')
    config_next=config_before
else:
    for key,value in {'GmBridgePipeNameOverride':pipe,'GmCliLaunchCommand':command,'GmBridgeShellWorkingDirectory':str(session)}.items():put_setting(phase_settings,key,value)
    config_next=json.dumps(phase_settings,indent=2,ensure_ascii=False).encode()+b'\n'
    config_temp=config_path.with_name('config.phase-'+uuid.uuid4().hex+'.tmp')
    with config_temp.open('xb') as target:target.write(config_next);target.flush();os.fsync(target.fileno())
    os.replace(config_temp,config_path)
evidence=IncrementalEvidence(out);process_observer=OwnedProcessSnapshots();observed_processes=[];last_process_sample=-5.0
daemon_return_cut=None
start=time.monotonic(); peers=[]; journal=EvidenceJournal(evidence); original=None; original_record=None; shutdown_attempts=0;cleaning=False;client_exit_attempted=False;client_failure_offset=None;active_phase_deadline=None
offset=0 # Defined even when the first client startup observation fails.
result={'AcceptedGameTurns':0,'GenuineActionsSent':0,'GateAnswers':0,'QueryAnswers':0,'ConfiguredModel':'opencode/ling-3.1-flash-free',
        'ConfiguredCommand':command,'ConfiguredCwd':str(session),'NoReadyOverride':True,'OrdinaryNewGame':False,'LogicalLifecycleVerified':False}
result.update(ConsoleRoute=route,ConsoleRouteSHA256=sha(route_bytes) if route_bytes is not None else None,ClientTERM='xterm-256color')
if 'DiagnosticBudgetProfile' in trace_profile:
    result['DiagnosticBudget']={'Profile':trace_profile['DiagnosticBudgetProfile'],'TotalSeconds':total_seconds,
        'WorkSeconds':work_seconds,'ClientCleanupSeconds':client_cleanup_seconds,'ProviderObservationSeconds':provider_seconds}

result.update(RuntimePins=package_manifest['RuntimePins'],PhasePackage=package_manifest,PhasePackageSHA256=package_sha,ReceiptHelperPins=package_manifest['ReceiptHelperPins'])
if relay_mode:result.update(ConfiguredModel='dots-finish-relay',TestRelay=True,OpenCodeProviderCalls=0,RelayQueue=str(relay_queue))
if controlled_refusal:result.update(ConfiguredModel='fixed-inert-no-provider',ControlledRefusal=True,ProviderCalls=0)
result.update(SeededLiveMortal=not restored_diagnostic and not cold_loaded,SeedSessionId=historical_session,BasePath=str(base),SeedManifestSha256=hashlib.sha256(seed_bytes).hexdigest(),ExpectedTurnNumber=expected_turn,SetupMarkerIsAcceptedGmTurn=False)
if seed.get('kind')==joint_seed_fixture.KIND:result.update(TestAuthoredJointPredecessor=True,SourceTestResultSHA256=seed['sourceResultSha256'])
if joint_postpublication_diagnostic:result.update(JointPostPublicationDiagnostic='reviewer-off',SelectedReviewerQualified=False)
if restored_diagnostic:result.update(RestoredAcceptedDataDiagnostic=True,DiagnosticSourceProbeSHA256=seed['SourceProbeSHA256'],RuntimeSource=seed['RuntimeSource'],NotT021Qualification=True)
if cold_loaded:result.update(ColdLoadedFreshHosted=True,ColdOutcomeSHA256=seed['ColdOutcome']['SHA256'],ColdRebindOutcomeSHA256=seed['RebindOutcome']['SHA256'],ColdArchiveSHA256=seed['ArchiveSHA256'],ColdInitialGeneration=cold_admission['GenerationId'])
def terminal_fixture_admission():
    # Shared pure preflight, before imports and again at closing; no checkout fallback.
    return phase_evidence.terminal_package_preflight(out,package_manifest)

class Terminal:
    def __init__(self,name,args,captured_output=False):
        self.console=None;self.process=None;self.master=None;self.slave=None;self.initial=None
        try:
            child_env=dict(console_routes.client_environment(env),NO_COLOR='1') if name=='client' else dict(env)
            phase_evidence.require_physical_trace_admission(base,out,trace_profile,child_env)
            if name=='client':captured_output=False
            self.name=name;self.master,self.slave=pty.openpty();self.capture=bytearray();self.echo=bytearray();self.eof=False;self.captured_output=captured_output
            fcntl.ioctl(self.slave,termios.TIOCSWINSZ,struct.pack('HHHH',25,100,0,0));self.initial=termios.tcgetattr(self.slave)
            self.configured=copy.deepcopy(self.initial)
            if name=='client':
                self.configured[3]&=~(termios.ECHO|termios.ECHONL)
                termios.tcsetattr(self.slave,termios.TCSANOW,self.configured)
                if termios.tcgetattr(self.slave)!=self.configured:raise ValueError('Client noecho baseline mismatch')
                os.set_blocking(self.master,False)
                module_root,node,prefix=terminal_fixture_admission()
                sys.dont_write_bytecode=True
                sys.path.insert(0,str(module_root/'SelectionPrompt/terminal'))
                from client_session import ClientSession
                (out/'client-terminal').mkdir(exist_ok=False)
                self.console=ClientSession(self.master,self.capture,out/'client-terminal',str(node),str(prefix),start+work_seconds,start+client_cleanup_seconds,lambda:drain_client(self))
            def own():
                os.setsid();fcntl.ioctl(self.slave,termios.TIOCSCTTY,0);os.tcsetpgrp(self.slave,os.getpid())
            phase_evidence.require_physical_trace_admission(base,out,trace_profile,child_env)
            self.process=subprocess.Popen(args,cwd=ship,env=child_env,stdin=self.slave,
                stdout=subprocess.PIPE if captured_output else self.slave,
                stderr=subprocess.STDOUT if captured_output else self.slave,preexec_fn=own)
            evidence.raw(name,b'')
            if captured_output:evidence.raw(name+'-echo',b'')
            observed_processes.append((name,self.process,process_observer.register(self.process.pid)))
            self.streams={self.master:'echo' if captured_output else 'output'}
            if captured_output:self.streams[self.process.stdout.fileno()]='output'
            self.closed_streams=set()
            peers.append(self);journal.append({'At':elapsed(),'Entrypoint':name,'Argv':args,'OriginalPid':self.process.pid,
                'OutputMode':'captured-pipe' if captured_output else 'original-pty','StdinMode':'original-controlling-pty'})
        except BaseException as primary:
            # The caller cannot register this object until __init__ returns.
            # Roll back every locally acquired resource, preserving the first error.
            failures=[]
            def collect(label,action):
                try:action()
                except BaseException as error:failures.append(label+': '+repr(error))
            if self.process is not None:
                def stop_child():
                    if self.process.poll() is None:
                        self.process.terminate()
                        try:self.process.wait(timeout=1)
                        except subprocess.TimeoutExpired:
                            self.process.kill();self.process.wait(timeout=1)
                collect('owned child settlement',stop_child)
                if captured_output and self.process.stdout is not None:collect('owned output close',self.process.stdout.close)
            abort_proof=None
            if self.console is not None:
                def abort_sidecar():
                    nonlocal abort_proof
                    abort_proof=self.console.abort()
                    if (not isinstance(abort_proof,dict) or abort_proof.get('Joined') is not True
                        or abort_proof.get('EOF') is not True or abort_proof.get('Errors')!=[]):
                        raise RuntimeError('Sidecar abort did not prove joined/drained error-free closure')
                collect('sidecar abort',abort_sidecar)
            if self.slave is not None and self.initial is not None:
                collect('original termios restore',lambda:termios.tcsetattr(self.slave,termios.TCSANOW,self.initial))
            for label,fd in (('slave',self.slave),('master',self.master)):
                if fd is not None:collect(label+' close',lambda fd=fd:os.close(fd))
            if self in peers:peers.remove(self)
            detail={'Name':name,'PrimaryFailure':type(primary).__name__+': '+str(primary),
                    'SidecarAbort':abort_proof,'CleanupFailures':failures,'NormalExit':False}
            result.setdefault('TerminalInitializationFailures',[]).append(detail)
            if failures:primary.add_note('Terminal initialization cleanup failures: '+'; '.join(failures))
            raise
    def send(self,data,phase,predicate=None,*,cleanup=False):
        assert elapsed()<(total_seconds if cleaning else work_seconds) and self.process.poll() is None
        assert active_phase_deadline is None or time.monotonic()<active_phase_deadline
        if self.console is not None:
            if predicate is None:raise RuntimeError('Client write lacks exact current predicate')
            cut=self.console.send(data,phase,predicate,cleanup=cleanup)
            journal.append({'At':elapsed(),'Terminal':self.name,'Phase':phase,'ActionCut':cut,'TerminalSeq':self.console.view.seq,'Kind':'route-key'})
            return cut
        journal.append({'At':elapsed(),'Terminal':self.name,'Phase':phase,'Input':data.decode('utf-8')})
        assert os.write(self.master,data)==len(data), 'Ambiguous partial foreground write; never replay'
    def text(self,offset=0):
        return re.sub(r'\x1b\[[0-9;? ]*[A-Za-z~]','',self.capture[offset:].decode('utf-8',errors='replace'))
def elapsed():return round(time.monotonic()-start,3)
def pump(delay=.02):
    global last_process_sample
    if elapsed()-last_process_sample>=5:
        last_process_sample=elapsed()
        sample=process_observer.collect([identity for _,_,identity in observed_processes])
        journal.append({'At':elapsed(),'OwnedProcessSnapshot':sample,'OriginalProcessPolls':[
            {'Name':name,'Identity':identity,'ExitCode':process.poll()} for name,process,identity in observed_processes]})
    fds=[fd for p in peers for fd in p.streams if fd not in p.closed_streams]
    readable=select.select(fds,[],[],delay)[0] if fds else []
    for p in peers:
        for fd,kind in p.streams.items():
            if fd not in readable:continue
            try:b=os.read(fd,65536)
            except OSError as ex:
                if fd!=p.master or ex.errno!=errno.EIO:raise
                b=b''
            if not b:p.closed_streams.add(fd)
            target=p.echo if kind=='echo' else p.capture
            if b:
                evidence.raw(p.name+('-echo' if kind=='echo' else ''),b)
                journal.append({'At':elapsed(),'Terminal':p.name,'ObservedStream':kind,'ByteStart':len(target),'ByteEnd':len(target)+len(b)})
            target.extend(b)
            if b and p.console is not None:p.console.feed(b)
        p.eof=len(p.closed_streams)==len(p.streams)
    if elapsed()>total_seconds:raise TimeoutError('Driver total bound')
def drain_client(peer):
    while select.select([f for f in peer.streams if f not in peer.closed_streams],[],[],0)[0]:
        peer.console.terminal._time();pump(0)
def until(test,seconds,label):
    deadline=min(start+(total_seconds if cleaning else work_seconds),time.monotonic()+seconds)
    if active_phase_deadline is not None:deadline=min(deadline,active_phase_deadline)
    while not test():
        if time.monotonic()>deadline:raise TimeoutError(label)
        pump()
def wait_daemon_consumer_returned(requested_deadline=None):
    if joint_held_cancel:
        if not result.get('JointHeldCancellationProof') or list(relay_queue.glob('request-*')) or list(relay_queue.glob('review-*')) or result['GenuineActionsSent']!=0:
            raise RuntimeError('Held cancellation unexpectedly invoked relay or lacked exact readback')
        fresh=daemon_pair_capture(session,{},'Original')
        status=strict_settings(bytes.fromhex(fresh['OriginalStatusRawHex']))
        if daemon_pair_decode(fresh,'Original',False)!=daemon_owner or status['turnCount']!=0 or status['errorCount']!=0:
            raise RuntimeError('Held cancellation daemon no-command lifetime not proved')
        result['JointHeldCancellationDaemonIdle']=True
        return
    if joint_held_reentry:
        if not result.get('JointHeldReentryProof') or list(relay_queue.glob('request-*')) or result['GenuineActionsSent']!=0:
            raise RuntimeError('Cold held review unexpectedly invoked GM consumer; no shutdown shortcut')
        fresh=daemon_pair_capture(session,{},'Original')
        status=strict_settings(bytes.fromhex(fresh['OriginalStatusRawHex']))
        if daemon_pair_decode(fresh,'Original',False)!=daemon_owner or status['turnCount']!=0 or status['errorCount']!=0:
            raise RuntimeError('Cold held daemon no-command lifetime not proved')
        result['JointHeldReentryDaemonIdle']=True
        return
    if route['Route']=='storage-local-proof':
        if 'ActualRequest' in result or type(result.get('GenuineActionsSent')) is not int or result['GenuineActionsSent']!=0:
            raise RuntimeError('Unexpected turn in no-turn route; shutdown unqualified')
        return # no ordinary request/action actually observed
    request=result.get('ActualRequest')
    if not request or daemon_return_cut is None:raise RuntimeError('Consumer return binding unavailable; no shutdown')
    status=json.loads(bytes.fromhex(result['DaemonSettlement']['OriginalStatusRawHex']).decode('utf-8-sig'))
    expected={'nonce':env.get('BOE_MAIN_STOP_DIAGNOSTIC_NONCE'),'processId':status['pid'],
        'daemonGuardOwnerId':daemon_owner,'requestSHA256':result['ActualRequestSHA256'],
        'turnIdentity':{k:request[k] for k in ('sessionId','requestId','turnNumber')},'mainIdentity':original}
    deadline=start+client_cleanup_seconds
    if requested_deadline is not None:deadline=min(deadline,requested_deadline)
    while time.monotonic()<deadline:
        proof=phase_evidence.daemon_consumer_returned(bytes(daemon.capture[daemon_return_cut:]),expected)
        if proof is not None:
            if time.monotonic()>=deadline:raise TimeoutError('Consumer return observed after original cleanup deadline')
            result['DaemonConsumerReturned']=proof
            return
        if daemon.process.poll() is not None:raise RuntimeError('Daemon exited before qualified consumer return')
        pump()
    raise TimeoutError('Original consumer return unconfirmed; no shutdown')

def fresh(p,marker,offset,seconds=12):
    def observed():
        if marker in p.text(offset):return True
        if p.process.poll() is not None:raise RuntimeError(p.name+' exited before '+marker)
        return False
    until(observed,seconds,p.name+': '+marker)
def answer(p,marker,text,offset):
    fresh(p,marker,offset);offset=len(p.capture);p.send((text+'\r').encode(),'answer '+marker);return offset
class ShippedRpc:
    """One fixture process; each request uses a fresh shipped connector stream."""
    def __init__(self):
        phase_evidence.require_physical_trace_admission(base,out,trace_profile,env)
        args=rpc_helper_arguments(__file__,ship,session)
        self.logs={}
        try:
            for kind in ['stdout','stderr']:self.logs[kind]=(out/('rpc-helper.'+kind+'.log')).open('wb')
            rpc_env={**env,'BOE_TEST_SHIPPED_RPC_PHASES':'1'}
            self.process=subprocess.Popen(args,cwd=ship,env=rpc_env,stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
        except BaseException:
            for log in self.logs.values():log.close()
            raise
        observed_processes.append(('shipped-rpc-fixture',self.process,process_observer.register(self.process.pid)))
        self.pending=bytearray();self.closed=set()
        journal.append({'At':elapsed(),'Entrypoint':'shipped-rpc-fixture','Argv':args,'OriginalPid':self.process.pid})
        try:
            ready=self.frame(5)
            if ready!={'fixtureReady':True}:raise RuntimeError('Shipped RPC helper readiness failed')
        except BaseException:
            try:self.close()
            except Exception as failure:journal.append({'At':elapsed(),'RpcHelperStartupCleanupFailure':str(failure)})
            raise
    def collect(self,delay):
        streams=[(self.process.stdout,'stdout'),(self.process.stderr,'stderr')]
        fds=[p.fileno() for p,kind in streams if kind not in self.closed]
        readable=select.select(fds,[],[],delay)[0] if fds else []
        for stream,kind in streams:
            if kind in self.closed or stream.fileno() not in readable:continue
            data=os.read(stream.fileno(),65536)
            if not data:self.closed.add(kind)
            # Raw diagnostics stream directly to disk without a cumulative quota.
            self.logs[kind].write(data);self.logs[kind].flush()
            if kind=='stdout':self.pending.extend(data)
        if len(self.pending)>1048576:
            raise RuntimeError('Shipped RPC outstanding frame bound')
    def frame(self,seconds):
        deadline=min(start+total_seconds,time.monotonic()+seconds)
        while time.monotonic()<deadline:
            if b'\n' in self.pending:
                line,_,remaining=self.pending.partition(b'\n');self.pending=bytearray(remaining)
                return json.loads(line)
            if 'stdout' in self.closed:raise EOFError('Shipped RPC helper response lost; never replay')
            pump(0);self.collect(.01)
        raise TimeoutError('Original shipped RPC response unknown; never replay')
    def request(self,payload,seconds,identity):
        frame={'id':identity,'payload':json.dumps(payload),'timeoutMilliseconds':int(seconds*1000)}
        self.process.stdin.write((json.dumps(frame)+'\n').encode());self.process.stdin.flush()
        reply=self.frame(seconds+.5)
        if reply.get('id')!=identity or not reply.get('ok'):
            raise RuntimeError('Shipped RPC original operation failed: '+str(reply))
        if len(reply['response'].encode('utf8'))>524288:raise RuntimeError('RPC bound')
        return json.loads(reply['response'])
    def close(self):
        try:
            if self.process.stdin and not self.process.stdin.closed:self.process.stdin.close()
            deadline=time.monotonic()+5
            while time.monotonic()<deadline and (self.process.poll() is None or len(self.closed)!=2):
                pump(0);self.collect(.01)
            if self.process.poll() is None or len(self.closed)!=2:
                raise RuntimeError('Shipped RPC helper exit/I-O unconfirmed; guardian retains physical cleanup')
            self.process.wait()
            self.process.stdout.close();self.process.stderr.close()
            if self.process.returncode!=0:raise RuntimeError('Shipped RPC helper failed')
            return {'ExitCode':self.process.returncode,'StdoutEof':True,'StderrEof':True}
        finally:
            for log in self.logs.values():log.close()

rpc_peer=None
def rpc(payload,seconds=None):
    global rpc_peer
    assert payload['command'] in ['status','diagnostics','shutdown']
    if seconds is None:
        if payload['command']=='shutdown':raise ValueError('Shutdown requires its declared original command budget')
        seconds=original_status_budget(start+(client_cleanup_seconds if cleaning else work_seconds),time.monotonic())
    def send_original(identity):
        global rpc_peer
        if rpc_peer is None:rpc_peer=ShippedRpc()
        return rpc_peer.request(payload,seconds,identity)
    return observed_rpc(journal,payload,send_original,elapsed)

def read_json(p):return strict_settings(p.read_text(encoding='utf-8-sig'))
def staging_signature():
    # Metadata only in this disposable game's staging namespace. Exclude live
    # daemon/bridge health files and all CLI XDG/auth/session state.
    paths=list((session/'game_state').rglob('*.rollback.*'))
    pending=session/'game_state/control/pending_turn_snapshot'
    if pending.exists():paths+=list(pending.rglob('*'))
    paths += [session/'game_state/control/pending_turn_snapshot.json',
        session/'game_state/control/pending_turn_snapshot.authority.json']
    rows=[]
    for p in paths:
        try:
            s=p.stat()
            if p.is_file():rows.append((str(p.relative_to(session)),s.st_size,s.st_mtime_ns))
        except FileNotFoundError:pass # An observed staging cleanup/replacement.
    return tuple(sorted(rows))
def bootstrap_signature():
    paths=[session/'game_state/control/gm_turn_helper.bootstrap.ps1']
    pack=session/'game_state/control/gm_context_pack'
    if pack.exists():paths+=list(pack.rglob('*'))
    rows=[]
    for p in paths:
        try:
            s=p.stat()
            if p.is_file():rows.append((str(p.relative_to(session)),s.st_size,s.st_mtime_ns))
        except FileNotFoundError:pass
    return tuple(sorted(rows))
def preparation_phase(test,label,peer,bootstrap=False,offset=0):
    global client_failure_offset
    phase=PhaseWait(time.monotonic(),start+work_seconds)
    while True:
        if time.monotonic()>=phase.total_deadline:raise TimeoutError('Original overall work bound: '+label)
        if peer.process.poll() is not None:raise RuntimeError(peer.name+' exited during '+label)
        if bootstrap and any(marker in peer.text() for marker in ['Participating canonical mutation refused.',
            'Original participating admission unavailable','Original operation established a result but continuation is unconfirmed']):
            journal.append({'At':elapsed(),'ObservedPhase':'daemon failure before cleanup'})
            raise RuntimeError('Actual daemon bootstrap failure observed before cleanup')
        if peer.name=='client' and current_client_failure(peer.text(offset)):
            client_failure_offset=offset
            journal.append({'At':elapsed(),'ObservedPhase':'current client failure during '+label})
            raise RuntimeError('Actual current client preparation failure')
        if test():
            journal.append({'At':elapsed(),'ObservedPhase':label+' completed'});return
        signature=(len(peer.capture),bootstrap_signature() if bootstrap else staging_signature())
        if phase.observe(time.monotonic(),signature):
            journal.append({'At':elapsed(),'ObservedPhase':label+' progress','CapturedBytes':len(peer.capture),
                'PreparationFiles':len(signature[1]),'PreparationBytes':sum(r[1] for r in signature[1])})
        pump(.1)
def current_request(offset):
    global client_failure_offset
    phase=PhaseWait(time.monotonic(),start+work_seconds)
    waiting=False
    while True:
        text=client.text(offset)
        if client.process.poll() is not None:raise RuntimeError('Client exited during current preparation')
        if current_client_failure(text):
            client_failure_offset=offset
            journal.append({'At':elapsed(),'ObservedPhase':'client-failure-before-captured-request'})
            raise RuntimeError('Current client reported a real failure before captured request')
        if time.monotonic()>=phase.total_deadline:raise TimeoutError('Original overall work bound')
        request_path=session/'input/turn_request.json'
        if request_path.exists():
            journal.append({'At':elapsed(),'ObservedPhase':'current-request-present'})
            return
        if 'Мастер игры размышляет...' in text and not waiting:
            journal.append({'At':elapsed(),'ObservedPhase':'waiting-ui-without-captured-request'})
            waiting=True # Observation only: never authority to submit/replay.
        signature=(len(client.capture),staging_signature())
        if phase.observe(time.monotonic(),signature):
            journal.append({'At':elapsed(),'ObservedPhase':'preparation-progress','ClientBytes':len(client.capture),
                'StagingFiles':len(signature[1]),'StagingBytes':sum(r[1] for r in signature[1])})
        pump(.1)
def fresh_main(client,offset):
    until(lambda:client.console.main(offset,0),8,'fresh complete main menu')
def fresh_player(client,offset,seconds=12):
    until(lambda:client.console.player(offset),seconds,'fresh cooperative player prompt')
def current_client_load_profile():
    if client is None or client.console is None or client.process.poll() is not None:
        raise RuntimeError('Current foreground client unavailable')
    size=struct.unpack('HHHH',fcntl.ioctl(client.master,termios.TIOCGWINSZ,b'\0'*8))[:2]
    if size!=(25,100) or termios.tcgetattr(client.master)[3]&(termios.ECHO|termios.ECHONL):
        raise RuntimeError('Current owned PTY Load geometry/noecho mismatch')
    slave=os.fstat(client.slave)
    for fd in (0,1,2):
        actual=os.stat('/proc/'+str(client.process.pid)+'/fd/'+str(fd))
        if not stat.S_ISCHR(actual.st_mode) or (actual.st_dev,actual.st_ino,actual.st_rdev)!=(slave.st_dev,slave.st_ino,slave.st_rdev):
            raise RuntimeError('Client stdio no longer joined to original owned PTY')
    if os.tcgetpgrp(client.master)!=client.process.pid or os.getsid(client.process.pid)!=client.process.pid:
        raise RuntimeError('Current original foreground owner mismatch')
    return console_routes.OWNED_PTY_LOAD_PROFILE

def clean_save_player_interval(raw):
    from fullroute_inputs import save_outcome
    first_clear=raw.find(b'\x1b[2J')
    return first_clear>=0 and save_outcome(raw[:first_clear])

def options_choice(number,label,*,cleanup=False):
    cut=client.send(b'/options\r','current player: Options',lambda:client.console.player(0),cleanup=cleanup)
    until(lambda:client.console.view.options(cut,'💾 Сохранить',True),8,'actual complete Options')
    prior=cut;cut=client.send(str(number).encode(),'Options numeric selection',lambda:client.console.view.options(prior,'💾 Сохранить',True),cleanup=cleanup)
    until(lambda:client.console.view.options(cut,label,False),8,'actual selected Options row')
    prior=cut
    return client.send(b'\r','Options Enter',lambda:client.console.view.options(prior,label,False),cleanup=cleanup)
def configure_reviewer_choice(client,desired):
    """Use the ordinary visible main/Options menus, not a configuration injection."""
    if desired is None:return 0
    cut=client.send(b'6','main select Options',lambda:client.console.main(0,0))
    until(lambda:client.console.main(cut,5),8,'actual selected main Options')
    prior=cut;cut=client.send(b'\r','main Options Enter',lambda:client.console.main(prior,5))
    labels=('Сложность','Режим манипуляции истории','Показывать мысли ГМ','Независимый проверяющий ГМа (мир смертных)')
    until(lambda:client.console.settings(cut,labels[0]),8,'actual initial Settings row')
    for index in range(1,len(labels)):
        prior=cut;previous=labels[index-1];current=labels[index]
        cut=client.send(b's','Settings next '+current,lambda:client.console.settings(prior,previous))
        until(lambda:client.console.settings(cut,current),8,'actual selected '+current)
    label=labels[-1]
    def shown(value):return client.console.settings(cut,label,'Включено' if value else 'Выключено')
    if shown(True):before=True
    elif shown(False):before=False
    else:raise ValueError('Reviewer choice row has no exact current Boolean')
    if before!=desired:
        prior=cut;cut=client.send(b'\r','toggle independent Mortal reviewer',lambda:client.console.settings(prior,label,'Включено' if before else 'Выключено'))
        until(lambda:shown(desired),8,'actual toggled independent reviewer')
    prior=cut;cut=client.send(b'\x1b','save Settings and return',lambda:client.console.settings(prior,label,'Включено' if desired else 'Выключено'))
    until(lambda:client.console.main(cut,5),12,'actual main after committing Settings')
    settings=strict_settings(config_path.read_bytes())
    key=next((key for key in settings if key.casefold()=='mortalindependentreviewerenabled'),None)
    persisted=settings.get(key,False)
    if type(persisted) is not bool or persisted!=desired:raise ValueError('Reviewer menu choice did not commit locally')
    result['ReviewerChoice']={'Before':before,'After':persisted,'ActualToggle':before!=desired,'ConfigSHA256':sha(config_path.read_bytes())}
    prior=cut;cut=client.send(b'1','main select Continue after Settings',lambda:client.console.main(prior,5))
    until(lambda:client.console.main(cut,0),8,'actual selected Continue after Settings')
    return cut

def exit_client(client):
    global client_exit_attempted
    assert not client_exit_attempted,'Do not replay ambiguous UI close'
    client_exit_attempted=True
    cut=options_choice(4,'🏠 Выйти в главное меню',cleanup=True);fresh_main(client,cut)
    exit_client_main_tail(client,cut)

def exit_client_main_tail(client,cut,*,held=False):
    predicate=client.console.held_main if held else client.console.main
    prior=cut;cut=client.send(b'8','main select Exit',lambda:predicate(prior,0),cleanup=True)
    until(lambda:predicate(cut,7),8,'actual selected main Exit')
    prior=cut;client.send(b'\r','main Exit Enter',lambda:predicate(prior,7),cleanup=True)
    until(lambda:client.process.poll() is not None,8,'client normal exit');assert client.process.returncode==0

def finite_select(menu,label,cut,maximum_rows,commit=True,*,cleanup=False):
    # One input per observed ordered transition. A duplicate redraw is not a move.
    global inventory_context
    context=globals().get('inventory_context')
    context=context if context is not None and context['menu'] is menu else None
    if context is not None and not context['send_confirmed']:raise RuntimeError('Inventory input outcome unknown')
    selected=None;prior=(context['selected'] if context['pending_next'] is not None else context.get('tail_prior')) if context is not None else None
    # A prior-menu close admits the first destination frame, not its
    # later redraws. Keep the boundary proof until the first arrow is
    # authorized; subsequent cuts start in the already admitted menu.
    redraw_menu={k:menu[k] for k in ('header','choices','page_size','profile') if k in menu}
    for _ in range(maximum_rows):
        frame_menu=menu if prior is None else redraw_menu
        def transitioned():
            nonlocal selected
            frames=console_routes.selected_frames(bytes(client.capture),cut,frame_menu)
            if not frames:return False  # Includes incomplete newest frame; never fallback.
            if prior is None:
                if any(row!=frames[0] for row in frames):raise RuntimeError('Unrequested menu transition')
                selected=frames[0];return True
            choices=menu['choices'];index=choices.index(prior)
            if index+1>=len(choices):raise RuntimeError('Menu cycle before exact target')
            expected=choices[index+1];moved=False
            for row in frames:
                if row==prior and not moved:continue
                if row!=expected:raise RuntimeError('Unexpected menu transition; no guessing or pagination')
                moved=True
            if moved:selected=expected
            return moved
        # One unchanged deadline covers any number of same-selection redraws.
        until(transitioned,5,'fresh fixed menu ordered transition')
        if context is not None:context.update(selected=selected,pending_next=None,cut=cut,tail_prior=prior)
        from fullroute_inputs import retained_selection,selection_proof
        proof=selection_proof(bytes(client.capture),cut,frame_menu,selected,client.console.view)
        if selected==label:
            selected_cut=cut;after=len(client.capture)
            if commit and context is not None:inventory_context=None  # Enter may leave inventory; never infer return.
            if commit:
                after=client.send(b'\r','fixed menu exact selected row: '+label,lambda:retained_selection(bytes(client.capture),proof)==selected,cleanup=cleanup)
            return after,selected_cut
        if menu['choices'].index(selected)+1>=len(menu['choices']):raise RuntimeError('Menu cycle before exact target')
        prior=selected;cut=len(client.capture)
        if context is not None:context.update(cut=cut,pending_next=menu['choices'][menu['choices'].index(selected)+1],send_confirmed=False)
        cut=client.send(lambda:client.console.view.arrow(),'fixed menu observed next row',lambda:retained_selection(bytes(client.capture),proof)==selected,cleanup=cleanup)
        if context is not None:context.update(cut=cut,send_confirmed=True)
    raise RuntimeError('Fixed menu exceeds visible bounded rows; no pagination')

def guided_joint_action(player_cut):
    # A plain story sentence cannot create a client-owned treatment selection.
    # Only this fixture's exact public actor/route, selected through /лечить.
    expected_action='Выполнить отдельно подтверждённое лечение физической раны выбранным известным способом у выбранного участника, соблюдая заявленные условия и расходы.'
    if action!=expected_action:raise ValueError('Guided fixture action text mismatch')
    cut=client.send('/лечить\r'.encode(),'open actual treatment menu',lambda:client.console.player(player_cut))

    def selected_row(after, heading, needle):
        view=client.console.view
        if view.pending or view.cut!=len(client.capture) or view.cut<=after:return None
        lines=[line.strip() for line in view.lines if line.strip()]
        positions=[i for i,line in enumerate(lines) if line==heading]
        if len(positions)!=1:return None
        rows=lines[positions[0]+1:]
        # No navigation of an incomplete or wrapped list; explicit cancel row required.
        if not rows or rows[-1].removeprefix('> ')!='Отмена':return None
        selected=[row for row in rows if row.startswith('> ')]
        matches=[row for row in rows if needle(row.removeprefix('> '))]
        if len(selected)!=1 or len(matches)!=1:return None
        return selected[0],matches[0],rows

    def select(after,heading,needle):
        nonlocal cut
        for _ in range(8):
            value=None
            def observe():
                nonlocal value
                value=selected_row(after,heading,needle)
                return value is not None
            until(observe,10,'actual guided selection '+heading)
            selected,target,rows=value
            if selected.removeprefix('> ')==target.removeprefix('> '):
                return client.send(b'\r','confirmed observed row '+target.removeprefix('> '),
                    lambda:selected_row(after,heading,needle)==value)
            index=rows.index(selected);target_index=rows.index(target)
            if index>=target_index:raise ValueError('Guided selection refuses guessing or wrap')
            cut=client.send(lambda:client.console.view.arrow(),'guided exact next row',
                lambda:selected_row(after,heading,needle)==value)
            expected=rows[index+1].removeprefix('> ')
            until(lambda:(v:=selected_row(cut,heading,needle)) is not None and v[0].removeprefix('> ')==expected,
                  8,'actual guided selection transition')
            after=cut
        raise ValueError('Guided selection exceeds visible rows')

    target_heading='Кому требуется помощь?'
    treatment_headings=('Какую рану лечить?','Какую рану осмотреть или лечить?')
    until(lambda:any(client.console.view.prompt(h,cut) for h in (target_heading,*treatment_headings)),
          12,'real treatment target or treatment prompt')
    if client.console.view.prompt(target_heading,cut):
        cut=select(cut,target_heading,lambda row:row=='1. Себя')
    until(lambda:any(client.console.view.prompt(h,cut) for h in treatment_headings),12,'real current treatment choices')
    heading=next(h for h in treatment_headings if client.console.view.prompt(h,cut))
    cut=select(cut,heading,lambda row:bool(re.fullmatch(
        r'[1-9][0-9]*\. Guaranteed resource stabilization — Рваная рана левого бока — с помощью «Field medic» — II',row)))
    def confirmation():
        view=client.console.view
        visible=' '.join(line.strip() for line in view.lines if line.strip())
        return (not view.pending and view.cut==len(client.capture) and view.cut>cut and
                'Подтвердить выбранное лечение физической раны с указанными условиями и расходами?' in visible and
                'Будет выполнена одна попытка или текущий этап курса.' in visible and
                bool(re.search(r'\[(?:y/N|Y/n|y/n)\]',visible,re.I)))
    until(confirmation,10,'actual physical treatment one-attempt confirmation')
    return client.send(b'y\r','one confirmed guided treatment action',confirmation)

def register_inventory_cleanup(menu,cut):
    global inventory_context,inventory_cleanup_required
    if not menu['header'].startswith('🎒 📦 Инвентарь') or menu['choices'][-1]!='← Назад':raise RuntimeError('Only exact inventory cleanup is supported')
    inventory_cleanup_required=True
    inventory_context={'menu':menu,'cut':cut,'selected':None,'pending_next':None,'send_confirmed':True}

def settle_inventory_cleanup():
    global client_prompt,inventory_cleanup_required
    context=inventory_context
    if context is None or not context['send_confirmed']:raise RuntimeError('Inventory cleanup state unknown')
    if context['pending_next'] is not None:
        choices=context['menu']['choices'];index=choices.index(context['selected'])
        if index+1>=len(choices) or choices[index+1]!=context['pending_next']:raise RuntimeError('Inventory pending transition unknown')
    after,_=finite_select(context['menu'],'← Назад',context['cut'],20,cleanup=True)
    # Context was invalidated BEFORE Enter; timeout cannot replay it.
    fresh_player(client,after,10)
    client_prompt=True;inventory_cleanup_required=False
    return True

def local_observation():
    return {'StorySHA256':sha(story.read_bytes()),
        'History':phase_evidence.history_witness_at(session),
        'QueuePins':phase_evidence.relay_inventory(relay_queue)}

def current_inventory_menu():
    return console_routes.inventory_menu(strict_settings((session/'game_state/inventory/items.json').read_bytes()),
        strict_settings((session/'game_state/world/current_location.json').read_bytes()),
        strict_settings((session/'game_state/core/player_status.json').read_bytes()))

def denied_storage_route():
    global client_prompt,inventory_cleanup_required
    current_path=session/'game_state/world/current_location.json'
    current=current_path.read_bytes()
    target=console_routes.storage_target(strict_settings(current),route['StorageId'],route['ItemId'],False)
    before=local_observation();inventory_path=session/'game_state/inventory/items.json'
    inventory=inventory_path.read_bytes()
    menu=console_routes.entry_menu(current_inventory_menu(),command='/storage_move')
    cut=len(client.capture);client_prompt=False
    register_inventory_cleanup(menu,cut)
    inventory_context['send_confirmed']=False
    cut=client.send(b'/storage_move\r','fixed denied storage route',lambda:client.console.player(0))
    inventory_context.update(cut=cut,send_confirmed=True)
    cut,selected_cut=finite_select(menu,target['StorageLabel'],cut,20)
    # Locked selection loops back to the same menu; it is not a denial exception.
    menu=console_routes.after_menu(current_inventory_menu(),menu,target['StorageLabel'])
    register_inventory_cleanup(menu,cut)
    until(lambda:console_routes.selected_frame(bytes(client.capture),cut,menu) is not None,
          5,'fresh inventory after locked storage selection')
    after,_=finite_select(menu,'← Назад',cut,20)
    fresh_player(client,after,10);client_prompt=True;inventory_cleanup_required=False
    console_routes.require_local_unchanged(before,local_observation())
    if current_path.read_bytes()!=current or inventory_path.read_bytes()!=inventory:
        raise RuntimeError('Denied storage selection changed exact canonical bytes')
    result['DeniedStorageProof']={'Target':target,'SelectionCut':selected_cut,
        'ReturnedPromptCut':after,'Before':before,'After':local_observation(),
        'CurrentLocationSHA256':sha(current),'InventorySHA256':sha(inventory)}

def save_current_turn(expected_saved_turn):
    global client_prompt,inventory_cleanup_required
    save_name='s' # One new archive in this phase; existing archives must remain unchanged.
    saves=session/'saves/manual_saves';old_saves=set(saves.glob('*.zip'))
    if any(p.is_symlink() or not p.is_file() for p in old_saves):raise ValueError('Prior Save archive is not ordinary')
    old_hashes={p:sha(p.read_bytes()) for p in old_saves}
    from fullroute_inputs import complete_save_observation
    client_prompt=False;cut=options_choice(1,'💾 Сохранить')
    until(lambda:client.console.view.prompt('Название сохранения:',cut),8,'actual Save name prompt')
    prior=cut;cut=client.send((save_name+'\r').encode(),'fresh unique Save name',lambda:client.console.view.prompt('Название сохранения:',prior))
    until(lambda:client.console.view.prompt('Описание (необязательно):',cut),8,'actual Save description prompt')
    prior=cut;save_result_cut=client.send(b'\r','empty optional Save description',lambda:client.console.view.prompt('Описание (необязательно):',prior))
    until(lambda:complete_save_observation(client.console.view,bytes(client.capture),save_result_cut),120 if 'LargePriorStory' in trace_profile else 10,'complete exact clean Save outcome')
    new_saves=set(saves.glob('*.zip'))-old_saves
    if len(new_saves)!=1:raise RuntimeError('Actual Save did not produce one distinct archive')
    if any(not p.is_file() or p.is_symlink() or sha(p.read_bytes())!=digest for p,digest in old_hashes.items()):raise ValueError('Prior Save archive changed')
    archive=new_saves.pop()
    if archive.is_symlink() or not archive.is_file():raise RuntimeError('Save archive is not ordinary file')
    archive_bytes=archive.read_bytes()
    with zipfile.ZipFile(io.BytesIO(archive_bytes)) as saved:
        if saved.namelist().count('save_metadata.json')!=1:raise RuntimeError('Save metadata ambiguous')
        metadata=strict_settings(saved.read('save_metadata.json'))
    if metadata['saveName']!=save_name or type(metadata['turnNumber']) is not int or metadata['turnNumber']!=expected_saved_turn:raise RuntimeError('Save metadata differs from expected saved turn')
    cut=client.send(b'\r','acknowledge actual Save result',lambda:complete_save_observation(client.console.view,bytes(client.capture),save_result_cut))
    fresh_player(client,cut,10);client_prompt=True;inventory_cleanup_required=False
    # GameInterface.RenderGameScreen begins with Clear. Preserve the entire outcome
    # through that first actual clear, rather than trusting warning-erased cells.
    outcome=bytes(client.capture[save_result_cut:])
    clean=clean_save_player_interval(outcome)
    if not clean:raise RuntimeError('Save return outcome unknown/warning; no subsequent move or replay')
    if set(saves.glob('*.zip'))!=old_saves|{archive} or any(not p.is_file() or p.is_symlink() or sha(p.read_bytes())!=digest for p,digest in old_hashes.items()):raise ValueError('Save archive set changed after ACK')
    if archive.is_symlink() or archive.read_bytes()!=archive_bytes:raise ValueError('New Save archive changed after ACK')
    return {'ArchivePath':str(archive),'ArchiveBytes':archive_bytes,'Metadata':metadata,
        'RawHex':outcome.hex(),'CleanOutcomeBeforeFirstPlayerClear':clean}

def storage_ui_move(target,retrieve):
    location_path=session/'game_state/world/current_location.json'
    inventory_path=session/'game_state/inventory/items.json'
    global client_prompt,inventory_cleanup_required
    current=strict_settings(location_path.read_bytes());items=strict_settings(inventory_path.read_bytes())
    expected='storage' if retrieve else 'inventory'
    if console_routes.item_position(current,items,target['StorageId'],target['ItemId'])!=expected:
        raise RuntimeError('Current item position changed before local move')
    storage=[s for s in current['locationStorages'] if s.get('storageId')==target['StorageId']]
    if len(storage)!=1 or storage[0]['name']!=target['StorageName']:raise RuntimeError('Current exact storage changed')
    if sum(s.get('name')==target['StorageName'] for s in current['locationStorages'])!=1:raise RuntimeError('Current storage label ambiguous')
    contents=[i for i in storage[0]['contents'] if type(i) is dict and i.get('itemId')]
    inventory_items=[i for i in items['items'] if type(i) is dict and i.get('itemId')]
    label=f"📦 {target['StorageName']} ({len(contents)} пр.) → управление"
    inventory_menu=console_routes.entry_menu(current_inventory_menu(),command='/storage_move')
    actions=[]
    if inventory_items:actions.append(f'📥 Положить предмет в хранилище ({len(inventory_items)} в инвентаре)')
    if contents:actions.append(f'📤 Забрать предмет из хранилища ({len(contents)} внутри)')
    action_menu=console_routes.fixed_menu('📦 '+target['StorageName']+'\n  Предметов внутри: '+str(len(contents)),actions+['← Назад к инвентарю'],10)
    title='Выберите предмет для извлечения из хранилища:' if retrieve else 'Выберите предмет для перемещения в хранилище:'
    options=contents if retrieve else inventory_items
    labels=[str(i.get('name',i.get('itemName','')))+((' ×'+str(i.get('quantity',i.get('count',1)))) if str(i.get('quantity',i.get('count',1)))!='1' else '') for i in options]
    if labels.count(target['ItemLabel'])!=1:raise RuntimeError('Current exact item label unavailable/ambiguous')
    picker_menu=console_routes.fixed_menu(title,labels+['← Отмена'],20)
    cut=len(client.capture);client_prompt=False
    register_inventory_cleanup(inventory_menu,cut)
    inventory_context['send_confirmed']=False
    cut=client.send(b'/storage_move\r','fixed local storage move',lambda:client.console.player(0))
    inventory_context.update(cut=cut,send_confirmed=True)
    cut,_=finite_select(inventory_menu,label,cut,20)
    action_label=(f'📤 Забрать предмет из хранилища ({len(contents)} внутри)' if retrieve else
                  f'📥 Положить предмет в хранилище ({len(inventory_items)} в инвентаре)')
    cut,_=finite_select(console_routes.after_menu(action_menu,inventory_menu,label),action_label,cut,10)
    cut,_=finite_select(console_routes.after_menu(picker_menu,action_menu,action_label),target['ItemLabel'],cut,20)
    until(lambda:'✅ ' in client.text(cut),10,'actual local move result')
    if '❌' in client.text(cut):raise RuntimeError('Actual local move refused')
    post_location=strict_settings(location_path.read_bytes());post_items=strict_settings(inventory_path.read_bytes())
    post_storage=next(st for st in post_location['locationStorages'] if st['storageId']==target['StorageId'])
    post_actions=[]
    if post_items['items']:post_actions.append(f"📥 Положить предмет в хранилище ({len(post_items['items'])} в инвентаре)")
    if post_storage['contents']:post_actions.append(f"📤 Забрать предмет из хранилища ({len(post_storage['contents'])} внутри)")
    post_menu=console_routes.fixed_menu('📦 '+target['StorageName']+'\n  Предметов внутри: '+str(len(post_storage['contents'])),post_actions+['← Назад к инвентарю'],10)
    cut,_=finite_select(console_routes.after_menu(post_menu,picker_menu,target['ItemLabel']),'← Назад к инвентарю',cut,10)
    returned_inventory=console_routes.after_menu(current_inventory_menu(),post_menu,'← Назад к инвентарю')
    register_inventory_cleanup(returned_inventory,cut)
    cut,_=finite_select(returned_inventory,'← Назад',cut,20)
    fresh_player(client,cut,10);client_prompt=True;inventory_cleanup_required=False

def storage_local_route():
    global client_prompt,original,original_record,load_cut,load_expected
    # This fixed local proof creates its sole Save; refuse a broader Load menu before any local action.
    if any(p for directory in ('manual_saves','autosaves','checkpoint_saves') for p in (session/'saves'/directory).glob('*.zip')):
        raise RuntimeError('Finite local proof requires no pre-existing Save choices')
    location_path=session/'game_state/world/current_location.json'
    inventory_path=session/'game_state/inventory/items.json'
    location=location_path.read_bytes();inventory=inventory_path.read_bytes()
    target=console_routes.storage_target(strict_settings(location),route['StorageId'],route['ItemId'],True)
    before=local_observation();stages=[]
    def stage(name,expected):
        current=location_path.read_bytes();items=inventory_path.read_bytes()
        if console_routes.item_position(strict_settings(current),strict_settings(items),route['StorageId'],route['ItemId'])!=expected:
            raise RuntimeError('Actual local item position mismatch: '+name)
        stages.append({'Stage':name,'ItemPosition':expected,'LocationSHA256':sha(current),'InventorySHA256':sha(items)})
        console_routes.require_local_unchanged(before,local_observation())
        return current,items
    def move(retrieve):return storage_ui_move(target,retrieve)
    move(True);saved_location,saved_inventory=stage('Retrieve','inventory')
    saved=save_current_turn(expected_turn-1)
    archive=Path(saved['ArchivePath']);archive_bytes=saved['ArchiveBytes'];metadata=saved['Metadata']
    result['LocalSaveResult']={k:saved[k] for k in ('RawHex','CleanOutcomeBeforeFirstPlayerClear')}
    save_location,save_inventory=stage('Save','inventory')
    if (save_location,save_inventory)!=(saved_location,saved_inventory):raise RuntimeError('Save changed local item bytes')
    move(False);stage('Deposit','storage')
    load_created_save(saved)
    restored_location,restored_inventory=stage('Load','inventory')
    if (restored_location,restored_inventory)!=(save_location,save_inventory):raise RuntimeError('Load did not restore exact Save item bytes')
    result['LocalRouteProof']={'Route':'storage-local-proof','Target':target,'Stages':stages,
        'Before':before,'After':local_observation(),'SaveArchivePath':str(archive.resolve()),
        'SaveArchiveSHA256':sha(archive_bytes),'RestoreBytesExact':True}

def load_created_save(saved):
    global client_prompt,original,original_record,load_cut,load_expected
    archive=Path(saved['ArchivePath']);archive_bytes=saved['ArchiveBytes'];metadata=saved['Metadata']
    # The same live daemon is retained; nested daemon PID is not its pwsh launcher PID.
    continuity=daemon_pair_capture(session,{},'Original')
    status_raw=strict_settings(bytes.fromhex(continuity['OriginalStatusRawHex']))
    continuity.update(OriginalProcessIdentity=process_observer.register(status_raw['pid']),
        OriginalLauncherIdentity=process_observer.register(daemon.process.pid),OriginalLauncherPoll=daemon.process.poll())
    startup=result['OriginalRunningStatus']['status'];identity=result['OriginalRunningRecord']['Identity']
    load_expected={'Nonce':load_nonce,'SourceKey':str(archive.resolve()),'RootKey':str(base),
        'ExpectedGeneration':identity['GenerationId'],'StartupIdentityA':identity,
        'StartupTerminalA':{'RunId':startup['terminalRunId'],'Backend':startup['backend'],
                           'Guarantee':startup['terminalGuarantee'],'RootPid':startup['shellPid']}}
    result['StartupIdentityA']=identity;result['LoadExpected']=load_expected
    result['LoadArchiveSHA256']=sha(archive_bytes)
    all_save_files=[p for directory in ('manual_saves','autosaves','checkpoint_saves') for p in (session/'saves'/directory).glob('*.zip')]
    if all_save_files!=[archive]:raise RuntimeError('Finite Load fixture requires the one exact observed archive; unsupported additional saves')
    timestamp=datetime.datetime.fromisoformat(metadata['timestamp'].replace('Z','+00:00')).strftime('%d.%m.%Y %H:%M')
    load_label=f"{metadata['saveName']} | Ход {metadata['turnNumber']} | {metadata['currentLocation']} | {timestamp} | {len(archive_bytes)//1024}KB"
    load_menu=console_routes.local_load_menu(metadata['currentLocation'],metadata['turnNumber'],len(archive_bytes)//1024,timestamp,profile=current_client_load_profile())
    if load_menu['choices'][0]!=load_label:raise RuntimeError('Actual Load metadata label differs from preflight contract')
    client_prompt=False;cut=options_choice(2,'📂 Загрузить')
    # Select the exact archive row without activating it yet; its receipt SourceKey must match.
    load_cut,load_selection_cut=finite_select(console_routes.entry_menu(load_menu,load_clear=True),load_label,cut,15,commit=False)
    if archive.read_bytes()!=archive_bytes:raise RuntimeError('Original Save archive changed before Load')
    continuity['LoadActionUtc']=datetime.datetime.now(datetime.timezone.utc).isoformat()
    original=None;original_record=None # An unconfirmed replacement is not permission to stop A or adopt status B.
    from fullroute_inputs import retained_selection,selection_proof
    load_proof=selection_proof(bytes(client.capture),load_selection_cut,console_routes.entry_menu(load_menu,load_clear=True),load_label,client.console.view)
    load_cut=client.send(b'\r','one actual Load of original unique archive',lambda:current_client_load_profile()==load_menu['profile'] and retained_selection(bytes(client.capture),load_proof)==load_label)
    result['LoadActionCut']=load_cut
    until(lambda:b'boe-load-session-completed' in bytes(client.capture[load_cut:]),240 if 'LargePriorStory' in trace_profile else 30,'actual completed Load observation')
    fresh_player(client,load_cut,15);client_prompt=True
    installed=read_json(record_path)
    observed=phase_evidence.validated_load_observation(bytes(client.capture),load_cut,load_expected,installed)
    b=observed['observation']['ReplacementFinish']['MainIdentity']
    result['LoadObservation']=observed;result['LoadRunningRecord']=installed;result['ShutdownIdentityB']=b
    original_record=installed['Identity'];original={k[0].lower()+k[1:]:v for k,v in b.items()};original['backend']=2
    loaded_status=rpc({'command':'status'});result['LoadRunningStatus']=loaded_status
    if not loaded_status['ok'] or loaded_status['status']['terminalRunId']!=b['RunId'] or loaded_status['status']['terminalUncertain'] or not loaded_status['status']['terminalOwnerRetained']:
        raise RuntimeError('Validated B has inconsistent current status')
    def retained_heartbeat():
        daemon_pair_capture(session,continuity,'PostLoad')
        post=strict_settings(bytes.fromhex(continuity['PostLoadStatusRawHex']))
        continuity.update(PostLoadProcessIdentity=process_observer.register(post['pid']),
            PostLoadLauncherIdentity=process_observer.register(daemon.process.pid),PostLoadLauncherPoll=daemon.process.poll())
        return phase_evidence.retained_daemon_load_continuity_proved(result['DaemonSettlement'],continuity)
    until(retained_heartbeat,15,'same original daemon fresh post-Load heartbeat')
    result['PostLoadDaemonContinuity']=continuity


def self_save_load_before_turn():
    global self_save_load_context
    phase_evidence.require_self_save_initial(session,previous,restored_diagnostic,cold_loaded,expected_turn)
    before=phase_evidence.self_save_load_snapshot(session,story,relay_queue,trace_profile.get('LargePriorStory'))
    saved=save_current_turn(41)
    content_proof=phase_evidence.verify_self_save_archive(saved['ArchiveBytes'],before)
    after_save=phase_evidence.self_save_load_snapshot(session,story,relay_queue,trace_profile.get('LargePriorStory'))
    if before!=after_save:raise ValueError('Own Save changed setup story/scoped DATA/settings/queue')
    pin=phase_evidence.self_save_archive_pin(session,Path(saved['ArchivePath']),saved['ArchiveBytes'])
    self_save_load_context=saved
    load_created_save(saved)
    after_load=phase_evidence.self_save_load_snapshot(session,story,relay_queue,trace_profile.get('LargePriorStory'))
    if before!=after_load:raise ValueError('Own Load did not restore exact setup scoped DATA/settings')
    if phase_evidence.self_save_archive_pin(session,Path(saved['ArchivePath']),saved['ArchiveBytes'])!=pin:raise ValueError('Own Save mode/path changed across Load')
    if result['PostLoadDaemonContinuity']['OriginalGuardRawHex']!=result['PostLoadDaemonContinuity']['PostLoadGuardRawHex']:
        raise ValueError('Own Load changed retained daemon guard bytes')
    result['SelfSaveLoadProof']={'Before':before,'AfterSave':after_save,'AfterLoad':after_load,
        'Archive':pin,'ArchiveVerified':True,'RestoreBytesExact':True,'ArchiveContentProof':content_proof,
        'CleanOutcomeBeforeFirstPlayerClear':saved['CleanOutcomeBeforeFirstPlayerClear']}
    def ready_b():
        current=rpc({'command':'status'})
        if (current.get('ok') is not True or current['status']['terminalRunId']!=result['ShutdownIdentityB']['RunId']
            or current['status']['terminalUncertain'] or not current['status']['terminalOwnerRetained']):
            raise ValueError('Authenticated replacement B no longer retained')
        result['LoadRunningStatus']=current
        return current['status']['ready']
    until(ready_b,15,'authenticated replacement B ready for sole turn')
    result['TurnRunningRecord']=result['LoadRunningRecord'];result['TurnRunningStatus']=result['LoadRunningStatus']
    phase_evidence.require_self_save_turn_status(result,result['TurnRunningStatus'],True)


def self_save_load_pre_action():
    global baseline
    # Fresh source/runtime/physical admission, exact story/ZIP/settings and B ownership.
    saved=self_save_load_context
    closing,_=phase_evidence.relay_package_preflight(out,ship,__file__)
    if closing!=package_manifest:raise ValueError('Self-Save package changed before B action')
    phase_evidence.receipt_package_proved(receipt_helper,package_manifest['ReceiptHelperPins'])
    phase_evidence.require_physical_trace_admission(base,out,trace_profile,env)
    current_record=read_json(record_path);current_status=rpc({'command':'status'})
    if current_record!=result['TurnRunningRecord']:raise ValueError('Fresh B main record inconsistent before sole action')
    phase_evidence.require_self_save_turn_status(result,current_status,True)
    readback=phase_evidence.self_save_load_snapshot(session,story,relay_queue,trace_profile.get('LargePriorStory'))
    if readback!=result['SelfSaveLoadProof']['Before']:raise ValueError('Setup DATA/story/settings changed before B action')
    if phase_evidence.self_save_archive_pin(session,Path(saved['ArchivePath']),saved['ArchiveBytes'])!=result['SelfSaveLoadProof']['Archive']:raise ValueError('Own Save path/hash/mode changed before B action')
    if result['PostLoadDaemonContinuity']['OriginalGuardRawHex']!=result['PostLoadDaemonContinuity']['PostLoadGuardRawHex']:
        raise ValueError('Own Load changed retained daemon guard bytes')
    result['SelfSaveLoadProof']['PreActionReadback']=readback
    result['PostLoadPreActionRecord']=current_record;result['PostLoadPreActionStatus']=current_status
    # Do not reuse pre-Load owner/control bytes as the accepted turn's original.
    baseline=out/'post-load-baseline';baseline.mkdir()
    shutil.copytree(session/'game_state',baseline/'game_state')
    journal.append({'At':elapsed(),'Phase':'StandaloneLoadReady','LoadObservation':result['LoadObservation'],
        'Archive':dict(result['SelfSaveLoadProof']['Archive']),'BCurrentRecord':current_record,
        'BInputBindingId':current_status['status']['inputBindingId']})


STORAGE_RETRIEVE_ROUTE='ordinary-save-with-storage-retrieve'
STORAGE_RETRIEVE_PATHS={
    'current':'game_state/world/current_location.json',
    'map':'game_state/world/world_map.json',
    'contents':'game_state/world/location_storage_contents.json',
    'access':'game_state/misc/storage_access.json',
    'location_index':'game_state/world/location_identity_index.json',
    'inventory':'game_state/inventory/items.json',
    'item_index':'game_state/inventory/item_identity_index.json',
    'soul':'game_state/meta/soul_state.json',
}

def storage_retrieve_data(root):
    result={}
    for key,relative in STORAGE_RETRIEVE_PATHS.items():
        path=root/relative
        # Production distinguishes an absent off-screen companion from a present empty tree.
        result[key]=None if key=='contents' and not (path.exists() or path.is_symlink()) else strict_settings(
            phase_evidence._restored_plain_path(path).read_bytes())
    return result

def storage_access_row(data):
    rows=[row for row in data['access']['entries']
          if row.get('locationId')==route['LocationId'] and row.get('storageId')==route['StorageId']]
    if len(rows)!=1:raise ValueError('Exact storage access row absent or ambiguous')
    return rows[0]

def prepare_storage_retrieve():
    if expected_turn!=43 or not previous or previous.get('AcceptedTurnNumber')!=42:
        raise ValueError('Retrieve-save requires the fresh same-world accepted birth42 predecessor')
    path=out/'gm-storage-decision.json'
    decision_paths=(path,out/'gm-storage-decision-before-reply.json',out/'gm-storage-decision-observed.json')
    if any(p.exists() or p.is_symlink() for p in decision_paths):
        raise ValueError('Pre-existing GM decision is not current-turn evidence')
    data=storage_retrieve_data(baseline)
    birth=console_routes.require_storage_retrieve_predecessor(route,previous,data['location_index'],data['current'],data['item_index'])
    if storage_access_row(data).get('hasFullAccess') is not False:
        raise ValueError('Initial exact courtyard/locker is not canonically locked')
    pin_paths=(*STORAGE_RETRIEVE_PATHS.values(),
               'game_state/npcs/npc_core.json','game_state/factions/faction_core.json')
    pins={relative:(sha(phase_evidence._restored_plain_path(baseline/relative).read_bytes())
          if (baseline/relative).exists() or (baseline/relative).is_symlink() else None) for relative in pin_paths}
    return data,birth,pins

def storage_reply_visible(phase,queue):
    """Decline late evidence even when packet staging was interrupted before reply."""
    def exists(path):return path.exists() or path.is_symlink()
    return (any(exists(phase/name) for name in ('submission-attempt.json','submission-packet.json','submission-result.json')) or
        any(any(exists(folder/name) for name in ('response.json','reply.json','started.json','executing-response.json','execution.json'))
            for folder in queue.glob('request-*')))

def observe_initial_storage_decision(provider_deadline):
    if 'StorageDecisionObserved' in result:return
    candidate=out/'gm-storage-decision-before-reply.json'
    if not (candidate.exists() or candidate.is_symlink()):return
    candidate=phase_evidence._restored_plain_path(candidate)
    raw=candidate.read_bytes();note=strict_settings(raw)
    replied=storage_reply_visible(out,relay_queue)
    console_routes.require_initial_storage_decision(note,result['ActualRequest'],result['ActualRequestSHA256'],
        storage_retrieve_preflight[2],replied)
    remaining=provider_deadline-time.monotonic()
    if remaining<60:raise TimeoutError('GM decision outside original 60s reply reserve')
    witness={'DecisionSHA256':sha(raw),'RequestSHA256':result['ActualRequestSHA256'],'RemainingSeconds':remaining,
        'ObservedAtUtc':datetime.datetime.now(datetime.timezone.utc).isoformat()}
    with (out/'gm-storage-decision-observed.json').open('x',encoding='utf-8') as stream:
        json.dump(witness,stream)
    result['StorageDecisionObserved']=witness

def accepted_storage_retrieve(deadline):
    original_data,birth,pins=storage_retrieve_preflight
    request=result['ActualRequest']
    responses=result['RelayResponseEvidence']
    if len(responses)!=1 or responses[0]['Kind']!='turn':
        raise ValueError('Retrieve-save requires exactly one verified original GM reply, without repair')
    row=responses[0]
    response=phase_evidence._restored_plain_path(relay_queue/row['QueueId']/'executing-response.json').read_bytes()
    path=phase_evidence._restored_plain_path(out/'gm-storage-decision.json')
    decision_raw=path.read_bytes()
    decision=strict_settings(decision_raw)
    original_path=phase_evidence._restored_plain_path(out/'gm-storage-decision-before-reply.json')
    original_raw=original_path.read_bytes()
    original_note=strict_settings(original_raw)
    witnessed=result.get('StorageDecisionObserved',{})
    expected_decision={k:v for k,v in original_note.items() if k!='CanonicalPins'}
    expected_decision.update(DecisionRecordSHA256=sha(original_raw),ResponseSHA256=row['ResponseSHA256'])
    if (decision!=expected_decision or witnessed.get('DecisionSHA256')!=expected_decision['DecisionRecordSHA256'] or
        witnessed.get('RequestSHA256')!=result['ActualRequestSHA256']):
        raise ValueError('Independent pre-reply GM decision does not match the actual request and consumed reply')
    console_routes.require_initial_storage_decision(original_note,request,result['ActualRequestSHA256'],pins,False)
    accepted={key:request[key] for key in ('sessionId','requestId','turnNumber')}
    if result['AcceptedTurnNumber']!=request['turnNumber']:
        raise ValueError('Client accepted another turn')
    accepted.update(AcceptedGameTurns=result['AcceptedGameTurns'],ResponseSHA256=row['ResponseSHA256'])
    live=storage_retrieve_data(session)
    target=console_routes.after_grant(route,request,accepted,decision,response,storage_access_row(original_data),
        live['current'],live['access'],live['inventory'],original_data['soul']['soulName'],verified_birth=birth)
    result['StorageDecision']=decision['Decision']
    result['StorageDecisionSHA256']=sha(decision_raw)
    if target is None:
        console_routes.require_storage_no_grant(route,original_data,live)
        return False
    if time.monotonic()>=deadline:raise TimeoutError('Original work budget exhausted before Retrieve')
    if path.read_bytes()!=decision_raw or original_path.read_bytes()!=original_raw:
        raise ValueError('Independent decision changed before Retrieve')
    console_routes.require_grant_chalk_continuity(route,original_data,live)
    # Validate accepted map/birth/carrier before any inventory key; a post-check alone could act on a wrong target.
    console_routes.require_retrieve_start(route,live['map'],live['contents'],original_data['location_index'],
        live['location_index'],live['current'],live['inventory'],live['item_index'])
    before=local_observation()
    storage_ui_move(target,True)
    after=storage_retrieve_data(session)
    if (live['map']!=after['map'] or live['contents']!=after['contents'] or
        storage_access_row(live)!=storage_access_row(after)):
        raise ValueError('Accepted map/access changed during local Retrieve')
    console_routes.require_scoped_chalk_occurrence(route,after)
    proof=console_routes.require_retrieve_evidence(route,after['map'],live['contents'],after['contents'],
        original_data['location_index'],after['location_index'],live['current'],after['current'],
        live['inventory'],after['inventory'],live['item_index'],after['item_index'])
    console_routes.require_local_unchanged(before,local_observation())
    result['StorageRetrieveProof']={**proof,'Retrieved':True}
    return True


def ordinary_save_after_acceptance():
    retrieve=route['Route']=='ordinary-save-with-storage-retrieve'
    if route['Route']!='ordinary-save' and not retrieve:return
    deadline=start+work_seconds
    wait_daemon_consumer_returned(deadline)
    if time.monotonic()>=deadline:raise TimeoutError('Original work bound exhausted before Save')
    if retrieve and not accepted_storage_retrieve(deadline):return
    if time.monotonic()>=deadline:raise TimeoutError('Original work bound exhausted before Save')
    snapshot_options={'storage_retrieve':True} if retrieve else {}
    before=phase_evidence.ordinary_save_snapshot(session,story,relay_queue,result,**snapshot_options)
    saved=save_current_turn(expected_turn)
    phase_evidence.verify_ordinary_save_archive(saved['ArchiveBytes'],before,expected_turn)
    after=phase_evidence.ordinary_save_snapshot(session,story,relay_queue,result,**snapshot_options)
    if before!=after:raise ValueError('Save changed accepted scoped DATA or queue')
    if time.monotonic()>=deadline:raise TimeoutError('Original work bound exhausted during Save')
    result['OrdinarySaveProof']={'Turn':expected_turn,'Before':before,'After':after,
        'ArchiveSHA256':sha(saved['ArchiveBytes']),'ArchiveVerified':True,
        'CleanOutcomeBeforeFirstPlayerClear':saved['CleanOutcomeBeforeFirstPlayerClear'],
        'StorySHA256':sha(bytes.fromhex(before['Files'][before['StoryPath']]))}

load_cut=None;load_expected=None;self_save_load_context=None
if route['Route']=='self-save-load-turn':
    phase_evidence.require_self_save_initial(session,previous,restored_diagnostic,cold_loaded,expected_turn)
    pre_location=strict_settings((session/'game_state/world/current_location.json').read_bytes())
    console_routes.local_load_menu(pre_location['name'],41,99999,profile=console_routes.OWNED_PTY_LOAD_PROFILE)
# Reject unsupported fixed UI layout before starting any owned process; refresh again at each action.
if route['Route'] in ('permission-with-denial','storage-local-proof'):
    current_inventory_menu()
    if route['Route']=='storage-local-proof':
        pre_location=strict_settings((session/'game_state/world/current_location.json').read_bytes())
        # Worst supported size-display width, NOT a claim about future compression/diagnostic growth.
        console_routes.preflight_local_route(strict_settings((session/'game_state/inventory/items.json').read_bytes()),
            pre_location,strict_settings((session/'game_state/core/player_status.json').read_bytes()),
            route['StorageId'],route['ItemId'],expected_turn-1,profile=console_routes.OWNED_PTY_LOAD_PROFILE)
    if route['Route']=='storage-local-proof' and any(p for directory in ('manual_saves','autosaves','checkpoint_saves') for p in (session/'saves'/directory).glob('*.zip')):
        raise RuntimeError('Finite local proof requires no pre-existing Save choices')
storage_retrieve_preflight=prepare_storage_retrieve() if route['Route']==STORAGE_RETRIEVE_ROUTE else None
inventory_context=None;inventory_cleanup_required=False
client=bridge=daemon=None;client_wait=False;client_prompt=False
daemon_signal_pin=None
# In already qualified profiles, stop the retained daemon cooperatively
# while its original Main is still Running; bridge-first retirement is a
# separate explicit diagnostic control, never the default clean live run.
cooperative_daemon_stop=(env.get('BOE_FIXTURE_COOPERATIVE_DAEMON_STOP','1')=='1' and
                         route['Route'] in ('birth',STORAGE_RETRIEVE_ROUTE))
ledger_witness=ledger_binding=None
try:
    if cold_loaded:
        phase_evidence.require_cold_loaded_namespace(base)
        if config_path.read_bytes()!=cold_admission['ConfigBytes']:raise ValueError('Cold config changed before first child')
    client=Terminal('client',['dotnet',str(ship/'BookOfEternityClient/BookOfEternityClient.dll'),str(base),'--plain-output'],captured_output=True)
    startup_main=client.console.held_main if joint_held_original else client.console.main
    until(lambda:startup_main(0,0),60 if large_prior_launch is not None else 12,'actual startup Continue menu')
    launcher=str(ship/'BookOfEternityClient/Launcher/bookofeternity.ps1')
    bridge=Terminal('bridge',['pwsh','-NoLogo','-NoProfile','-File',launcher,'start-bridge','visible','-SessionPath',str(session)])
    record_path=base/'.boe_runtime/gm-runs/main.json';status_path=session/'game_state/control/gm_bridge_status.json'
    until(lambda:record_path.exists() and status_path.exists() and phase_evidence.relay_published_owner_join(read_json(record_path),read_json(status_path),pipe,previous),10,'original Running and published transport')
    record=read_json(record_path);status=rpc({'command':'status'})
    assert status['ok'] and status['status']['terminalOwnerRetained'] and status['status']['terminalRunId']==record['Identity']['RunId']
    phase_evidence.require_fresh_owner(record['Identity'],previous)
    if cold_loaded:
        phase_evidence.require_cold_loaded_owner(record['Identity'],{'RootKey':str(base),'GenerationId':cold_admission['GenerationId'],'ForbiddenRunIds':cold_admission['ForbiddenRunIds']})
        if record['Identity']['BootId']!=Path('/proc/sys/kernel/random/boot_id').read_text().strip():raise ValueError('Cold owner current boot differs')
    original_record=record['Identity'];original={k[0].lower()+k[1:]:v for k,v in original_record.items()};original['backend']=2
    result['ObservedStartupRecord']=record;result['OriginalRunningStatus']=status
    if record['Disposition']!='Running' or status['status']['terminalUncertain']:
        raise RuntimeError('Current original bootstrap failed; no model submission or replay')
    result['OriginalRunningRecord']=record
    result['TurnRunningRecord']=record;result['TurnRunningStatus']=status
    assert status['status']['cliLaunchCommand']==command and status['status']['shellWorkingDirectory']==str(session)
    def ready():
        status=rpc({'command':'status'})['status'];result['LastStartupStatus']=status
        if status['terminalUncertain'] or not status['terminalOwnerRetained']:raise RuntimeError('Original owner lost')
        return status['ready']
    until(ready,15,'original derived Ready; no gate/query answers')
    result['ReadinessQualified']=True
    daemon=Terminal('daemon',['pwsh','-NoLogo','-NoProfile','-File',launcher,'start-daemon','visible','--timeout',str(600 if relay_mode else 180),'--log',str(out/'daemon.log'),'-SessionPath',str(session)])
    preparation_phase(lambda:'Waiting for turns...' in daemon.text(),'daemon bootstrap',daemon,bootstrap=True)
    result['DaemonSettlement']=daemon_pair_capture(session,{},'Original')
    journal.append({'At':elapsed(),'OriginalDaemonEvidence':dict(result['DaemonSettlement'])})
    daemon_owner=daemon_pair_decode(result['DaemonSettlement'],'Original',False)
    if cooperative_daemon_stop:
        status=json.loads(bytes.fromhex(result['DaemonSettlement']['OriginalStatusRawHex']).decode('utf-8-sig'))
        daemon_pid=status['pid']
        daemon_identity=guarded_process_identity(daemon_pid,daemon.process)
        fd=os.pidfd_open(daemon_pid)
        try:
            if guarded_process_identity(daemon_pid,daemon.process)!=daemon_identity:
                raise RuntimeError('Daemon identity changed during PIDFD admission')
        except BaseException:
            os.close(fd);raise
        daemon_signal_pin=(fd,daemon_pid,daemon_identity)
    if previous and daemon_owner==daemon_pair_decode(previous['DaemonSettlement'],'Final',True):
        raise RuntimeError('Daemon startup reused predecessor owner')
    if cold_loaded and daemon_owner==cold_admission['ArchivedDaemonOwnerId']:
        raise RuntimeError('Cold fresh daemon reused archived passive identity')
    if restored_diagnostic:
        accepted_raw=phase_evidence._restored_plain_path(seed['SourceEvidence']['Probe']).read_bytes()
        if sha(accepted_raw)!=seed['SourceProbeSHA256']:raise ValueError('Diagnostic accepted source changed before owner join')
        phase_evidence.require_restored_diagnostic_owner(record['Identity'],strict_settings(accepted_raw),base,daemon_owner)
        result['DiagnosticFreshOwnerQualified']=True
    if joint_held_original or joint_cancelled_successor:
        # An already persisted selected reviewer must stay enabled. Opening
        # Options just to save an unchanged draft is forbidden by the active
        # pending-turn snapshot guard; it is not part of ordinary Continue.
        persisted=strict_settings(config_path.read_bytes())
        result['ReviewerChoice']=phase_evidence.retained_selected_reviewer_for_held_continue(previous,persisted)
        observed_menu=client.console.held_main if joint_held_original else client.console.main
        if not observed_menu(0,0):raise RuntimeError('Fresh actual retained Continue menu unavailable')
        main_cut=0
        if joint_cancelled_successor:
            result['CancelledSuccessorAdmission']={'RetiredOriginal':retired_original,
                'RetiredRequestSHA256':sha(cancelled_request_bytes),'PriorCancellationProbeSHA256':sha(previous_bytes),
                'CurrentGenerationId':original_record['GenerationId']}
    else:
        main_cut=configure_reviewer_choice(client,reviewer_choice)
    if joint_held_cancel:
        selected=client.send(b'9','select exact held cancellation',lambda:client.console.held_main(main_cut,0))
        until(lambda:client.console.held_main(selected,8),8,'actual selected held cancellation')
        offset=client.send(b'\r','confirm exact held cancellation',lambda:client.console.held_main(selected,8))
        preparation_phase(lambda:client.console.main(offset,0),'ordinary main after explicit held cancellation',client,offset=offset)
        notice='Ход отменён. Состояние перед этим ходом восстановлено.'
        if ' '.join(client.text(offset).split()).count(notice)!=1:
            raise ValueError('Fresh exact cancellation notice missing or ambiguous')
        if list(relay_queue.glob('request-*')) or list(relay_queue.glob('review-*')):
            raise ValueError('Held cancellation invoked a new GM or review')
        fresh_pins=phase_evidence.relay_world_inventory(session)
        proof=phase_evidence.held_cancellation_readback(cancel_plan,fresh_pins)
        observed_daemon=daemon_pair_capture(session,{},'Original')
        proof['CurrentDaemon']=phase_evidence.held_cancellation_current_daemon(
            result['DaemonSettlement'],observed_daemon)
        proof['CurrentDaemonRaw']=observed_daemon
        proof['RetainedOriginalSHA256']=sha(prior_request_bytes)
        proof['RetainedOriginalRequestId']=previous['ActualRequest']['requestId']
        proof['RollbackPlanSHA256']=sha(cancel_plan_bytes)
        proof['GenerationId']=original_record['GenerationId']
        proof['Notice']=notice
        result['JointHeldCancellationProof']=proof
        cancel_cut=offset
    else:
        offset=client.send(b'\r','observed Continue selected',lambda:startup_main(main_cut,0))
    if joint_held_cancel:
        pass # The explicit cancellation is not a new gameplay action.
    elif joint_held_reentry:
        action_cut=offset;client_wait=True;client_prompt=False;request_bytes=prior_request_bytes
        result['RetainedOriginalRequestSHA256']=sha(request_bytes)
        req=strict_settings(request_bytes)
        while time.monotonic()<start+work_seconds:
            pump()
            if list(relay_queue.glob('request-*')):raise RuntimeError('Unexpected second GM exchange during cold held Continue')
            if client.console.player(offset):raise RuntimeError('Cold held Continue exposed a gameplay prompt before approved recovery')
            # A second complete original menu must be fresh after Continue, and
            # there must be a NEW consumed detached refusal for this Main owner.
            if client.console.held_main(offset,0):
                reviews=list(relay_queue.glob('review-*'))
                if len(reviews)!=1 or not (reviews[0]/'review-received.json').is_file():raise RuntimeError('Cold held Continue returned without fresh consumed review')
                receipt=observed_joint_review_receipt(req,relay_queue,original_record)
                if receipt['RequestId']==previous['JointHoldProof']['ReviewReceipt']['RequestId']:raise ValueError('Prior detached review exchange reused')
                sources=observed_joint_hold_sources(request_bytes,session,baseline,joint_original_held,story_before,story,original_record['GenerationId'])
                if sources!=previous['JointHoldClosingSourceReadback'] or phase_evidence._restored_plain_path(session/phase_evidence.TERMINAL_LEDGER_PATH).read_bytes()!=joint_prior_ledger:
                    raise ValueError('Cold held Continue changed retained original sources/terminal ledger')
                result['JointHeldReentryProof']={'ReviewReceipt':receipt,'SourceReadback':sources,'PriorReviewReceipt':previous['JointHoldProof']['ReviewReceipt']}
                joint_hold_cut=offset;client_wait=False;client_prompt=False;break
            if any(peer.process.poll() is not None for peer in (client,bridge,daemon)):raise RuntimeError('Cold held original peer exited before evidence')
        if not result.get('JointHeldReentryProof'):raise TimeoutError('Cold selected held reentry not observed')
    else:
        preparation_phase(lambda:client.console.player(offset),'ordinary Continue current player prompt',client,offset=offset);client_prompt=True
        if route['Route']=='permission-with-denial':denied_storage_route()
        if route['Route']=='storage-local-proof':
            storage_local_route()
        else:
            if route['Route']=='self-save-load-turn':self_save_load_before_turn()
            provider_bridge_offset=len(bridge.capture)
            ledger_witness=phase_evidence.capture_terminal_ledger_witness(session)
            (out/'pre-action-terminal-ledger-witness.json').write_bytes(ledger_witness)
            daemon_return_cut=len(daemon.capture)
            if route['Route']=='self-save-load-turn':self_save_load_pre_action()
            if seed.get('kind')==joint_seed_fixture.KIND:
                offset=guided_joint_action(offset)
            else:
                offset=client.send((action+'\r').encode(),'one genuine game action',lambda:client.console.player(0))
            action_cut=offset;result['GenuineActionsSent']=1;client_prompt=False;client_wait=True
            current_request(offset)
            request_bytes=(session/'input/turn_request.json').read_bytes();request=json.loads(request_bytes)
            guided_final_required=(seed.get('kind')==joint_seed_fixture.KIND and (previous is None or joint_cancelled_successor)
                                   and route['Route']=='birth' and expected_turn==43 and not controlled_refusal)
            guided_capture=None;final_request_bound=not guided_final_required
            joint_refusal_profile=trace_profile.get('DiagnosticBudgetProfile')=='guided-joint-selected-refusal'
            joint_original_held=None; joint_hold_cut=None
            if guided_final_required:
                # The actual ordinary client may publish a provisional empty
                # wound opportunity list before its private exact final CAS.
                # Retain this observation independently, not as GM-ready evidence.
                (out/'observed-initial-turn-request.json').write_bytes(request_bytes)
                result['ObservedInitialRequestSHA256']=sha(request_bytes)
            else:
                result['ActualRequest']=request;result['ActualRequestSHA256']=sha(request_bytes)
            assert request['playerAction']==action and request['turnNumber']==expected_turn
            if seed.get('kind')==joint_seed_fixture.KIND:
                if not isinstance(request.get('mortalTreatment'),dict):raise ValueError('Guided treatment original not staged')
            if route['Route']=='self-save-load-turn':result['ActualRequestRawHex']=request_bytes.hex()
            assert request['sessionId']==historical_session
            if joint_cancelled_successor:phase_evidence.require_cancelled_successor_new_request(retired_original,request)
            if restored_diagnostic and not phase_evidence.restored_diagnostic_request_proved(seed,request_bytes):raise ValueError('Diagnostic request identity refused')
            assert not any(row.get('requestId')==request['requestId'] for row in all_entries)
            ledger_binding=phase_evidence.bind_terminal_ledger_witness(ledger_witness,request_bytes)
            if guided_final_required:
                (out/'observed-initial-terminal-ledger-binding.json').write_bytes(ledger_binding)
                ledger_binding=None
            else:
                (out/'terminal-ledger-request-binding.json').write_bytes(ledger_binding)
                (out/'actual-turn-request.json').write_bytes(request_bytes)
            for name in ('pending_turn_snapshot.json','pending_turn_snapshot.authority.json','pending_turn_snapshot'):
                source=session/'game_state/control'/name;target=baseline/'game_state/control'/name
                assert not target.exists(), 'Pre-action baseline unexpectedly had pending state'
                if source.is_dir():shutil.copytree(source,target)
                else:shutil.copy2(source,target)
            if controlled_refusal:
                # Own fixed fixture emits only a denial, never an accepted GM response.
                (session/'.inert-provider-denial-trigger').write_text('one controlled denial\n')
            provider_deadline=min(start+work_seconds,time.monotonic()+provider_seconds)
            status_observation=OriginalStatusObservation()
            while time.monotonic()<provider_deadline:
                pump()
                # Complete named queue publication can lag the provisional file.
                # Capture current physical final data while present, independently
                # of bridge status delivery, without blocking the existing pump.
                if guided_final_required and guided_capture is None:
                    guided_capture=phase_evidence.capture_guided_final_relay_request(
                        request_bytes,relay_queue,session,baseline,seed)
                if route['Route']==STORAGE_RETRIEVE_ROUTE:
                    observe_initial_storage_decision(provider_deadline)
                # Capture transient client rejection evidence before a later rollback can
                # delete it; each artifact is copied once, at first observation.
                for artifact_name in ['error_log.txt','output/validation_repair_request.json',
                    'game_state/control/validation_diagnostic_failure_report.json']:
                    source_path=session/artifact_name
                    if source_path.exists() and not (out/('captured-'+artifact_name.replace('/','__'))).exists():
                        (out/('captured-'+artifact_name.replace('/','__'))).write_bytes(source_path.read_bytes())
                # Observe current output before another status RPC can obscure the causal
                # failure. Old startup/turn output is outside this original action's cut.
                provider_text=bridge.text(provider_bridge_offset)
                if re.search(r'(?m)^\s*Forbidden: Domain forbidden[ \r]*$',provider_text):
                    result['ObservedProviderFailure']={'Text':'Forbidden: Domain forbidden','At':elapsed(),'BridgeCut':provider_bridge_offset}
                    raise RuntimeError('Actual current provider refusal; no automatic retry')
                if final_request_bound and current_player_prompt_at(client.text(action_cut))>=0:
                    try:
                        rejected=observed_rejected_cleanup(request_bytes,relay_queue,
                            result['TurnRunningStatus']['status']['inputBindingId'],session,baseline,
                            client.text(action_cut),story_before,story,ledger_witness,ledger_binding)
                    except (OSError,ValueError,KeyError,TypeError):rejected=False
                    if rejected:
                        result['RejectedRestoredForCleanup']=True
                        client_wait=False;client_prompt=True
                        raise RuntimeError('Original turn rejected; completed rollback observed for cleanup only')
                if current_client_failure(client.text(offset)):
                    client_failure_offset=offset
                    result['ObservedCurrentClientFailureAt']=elapsed()
                    raise RuntimeError('Actual current client failure during provider wait')
                for peer in [client,bridge,daemon]:
                    if peer is not None and peer.process.poll() is not None:
                        raise RuntimeError(peer.name+' exited during current provider wait')
                queue_hints=[q.name for q in relay_queue.glob('request-*')
                    if (q/'request.json').is_file() and (q/'prompt.txt').is_file() and not (q/'dispatch.json').exists()] if relay_mode else []
                if status_observation.should_observe(time.monotonic(),queue_hints):
                    current_response=rpc({'command':'status'},original_status_budget(provider_deadline,time.monotonic()))
                    if route['Route']=='self-save-load-turn':
                        phase_evidence.require_self_save_turn_status(result,current_response)
                        phase_evidence.require_self_save_queue(relay_queue,request_bytes)
                    current=current_response['status'];result['LastBridgeStatus']=current
                    status_observation.observed(time.monotonic(),current)
                    if current['terminalUncertain'] or not current['terminalOwnerRetained']:raise RuntimeError('Original owner uncertainty; acceptance remains blocked')
                    refused=current.get('promptDelivery')
                    retain_turn_delivery(result,refused,result['TurnRunningStatus']['status']['inputBindingId'])
                    if relay_mode:
                        for queued in relay_queue.glob('request-*'):
                            if not (queued/'request.json').exists() or not (queued/'prompt.txt').exists():continue
                            prompt=(queued/'prompt.txt').read_bytes()
                            expected=hashlib.sha256(b'1\n'+prompt).hexdigest().upper()
                            if refused and refused.get('disposition')=='submission-observed' and refused.get('contentHash')==expected and not (queued/'dispatch.json').exists():
                                (queued/'dispatch.json').write_text(json.dumps(refused,indent=2)+'\n')
                    if refused and (refused.get('disposition')=='draft-uncertain' or
                        (refused.get('disposition')=='not-written' and refused.get('reason')=='unsupported-draft-shape')):
                        result['OriginalPromptDelivery']=refused
                        raise RuntimeError('Actual original automatic input refused; no manual reconstruction or replay')
                if guided_final_required and guided_capture is not None and not final_request_bound:
                    dispatch_path=relay_queue/guided_capture['QueueId']/'dispatch.json'
                    retained_delivery=result.get('OriginalTurnDelivery')
                    if dispatch_path.is_file() and retained_delivery is not None:
                        request_bytes=phase_evidence.require_guided_final_relay_delivery(guided_capture,
                            phase_evidence._restored_plain_path(dispatch_path).read_bytes(),retained_delivery,
                            result['TurnRunningStatus']['status']['inputBindingId'])
                        request=strict_settings(request_bytes)
                        if joint_cancelled_successor:
                            phase_evidence.require_cancelled_successor_new_request(retired_original,request)
                            result['CancelledSuccessorAdmission']['NewRequestId']=request['requestId']
                            result['CancelledSuccessorAdmission']['NewRequestSHA256']=sha(request_bytes)
                        ledger_binding=phase_evidence.bind_terminal_ledger_witness(ledger_witness,request_bytes)
                        (out/'terminal-ledger-request-binding.json').write_bytes(ledger_binding)
                        (out/'actual-turn-request.json').write_bytes(request_bytes)
                        result['ActualRequest']=request;result['ActualRequestSHA256']=sha(request_bytes)
                        result['GuidedFinalRequestCapture']={'QueueId':guided_capture['QueueId'],
                            'PromptSHA256':guided_capture['PromptSHA256'],
                            'InitialRequestSHA256':result['ObservedInitialRequestSHA256'],
                            'FinalRequestSHA256':result['ActualRequestSHA256'],
                            'CurrentPhysicalAndOriginalWitnessesMatched':True,'OriginalDeliveryMatched':True}
                        if joint_refusal_profile:
                            folder=relay_queue/guided_capture['QueueId']
                            def already_started():return any((folder/name).exists() for name in ('started.json','executing-response.json','execution.json'))
                            if already_started():raise ValueError('Original GM execution began before guided hold capture')
                            joint_original_held=phase_evidence._restored_plain_path(session/'game_state/control/pending_wound_resolutions.json').read_bytes()
                            initial_held=strict_settings(joint_original_held)
                            if (already_started() or 'jointRepairCheckpoint' in initial_held or 'jointInterfacePublication' in initial_held
                                or initial_held.get('requestId')!=request['requestId'] or initial_held.get('sessionId')!=request['sessionId']):
                                raise ValueError('Original guided hold capture is not pre-execution')
                            result['JointOriginalHeldSHA256']=sha(joint_original_held)
                            (out/'joint-original-held-witness.json').write_text(json.dumps({'QueueId':guided_capture['QueueId'],'RequestSHA256':sha(request_bytes),'HeldSHA256':result['JointOriginalHeldSHA256']})+'\n')
                        final_request_bound=True
                if joint_refusal_profile and final_request_bound and phase_evidence.joint_hold_menu_warning(client.text(action_cut)) and client.console.held_main(action_cut,0):
                    if joint_original_held is None:raise ValueError('Original held source not captured')
                    result['JointHoldProof']=observed_joint_hold_cleanup(request_bytes,relay_queue,result['TurnRunningStatus']['status']['inputBindingId'],session,
                        baseline,joint_original_held,story_before,story,ledger_witness,ledger_binding,original_record)
                    joint_hold_cut=action_cut
                    client_wait=False;client_prompt=False
                    break
                if relay_mode and ((relay_queue/'failure.json').exists() or 'RELAY ERROR' in provider_text):
                    raise RuntimeError('Actual relay consumer/transport failure; no retry')
                if story.exists():
                    entries=story_suffix_candidates(story,len(story_before))
                    accepted=[e for e in entries if e.get('turn')==expected_turn and e.get('realm')=='Mortal World' and e.get('player')==action and e.get('narrative','').strip()]
                    if accepted:
                        if not final_request_bound:raise ValueError('Actual guided final request and original delivery were not observed before acceptance')
                        fresh_player(client,offset,original_terminal_settlement_budget(provider_deadline,time.monotonic()))
                        assert not (session/'input/pending_player_action.json').exists()
                        assert not (session/'input/turn_request.json').exists()
                        assert not (session/'game_state/control/pending_turn_snapshot.json').exists()
                        assert not (session/'game_state/control/pending_turn_snapshot.authority.json').exists()
                        assert not (session/'ready/turn_complete.json').exists() and not (session/'ready/turn_error.json').exists()
                        # Observed UI state is cleanup DATA, not accepted-game evidence.
                        client_wait=False;client_prompt=True
                        assert len(accepted)==1
                        story_after=story.read_bytes();accepted_row=checked_story_append(story_before,story_after,request)
                        assert accepted_row==accepted[0]
                        until(lambda:all((q/'execution.json').exists() for q in relay_queue.glob('request-*')),10,'relay consumer settled evidence')
                        if route['Route']=='self-save-load-turn':
                            phase_evidence.require_self_save_turn_status(result,rpc({'command':'status'}))
                            result['SelfSaveQueue']=phase_evidence.require_self_save_queue(relay_queue,request_bytes,complete=True)
                        result['RelayResponseEvidence']=relay_response_evidence(relay_queue,request_bytes,result['TurnRunningStatus']['status']['inputBindingId'],session,accepted_row['narrative'],baseline,expected_birth_lines=expected_birth_lines)
                        if expected_birth_lines:result['ExpectedBirthConfirmationLines']=list(expected_birth_lines)
                        if joint_cancelled_successor:
                            if len(result['RelayResponseEvidence'])!=1 or result['RelayResponseEvidence'][0]['Kind']!='turn':
                                raise ValueError('Cancelled successor requires exactly one new executed GM original')
                            result['CancelledSuccessorAdmission']['ReviewReceipt']=observed_joint_review_receipt(
                                request,relay_queue,original_record,require_pass=True)
                        phase_evidence.receipt_package_proved(receipt_helper,package_manifest['ReceiptHelperPins'])
                        phase_evidence.require_physical_trace_admission(base,out,trace_profile,env)
                        helper=subprocess.run(['dotnet',str(receipt_helper),'mortal-live-evidence',str(baseline),str(session),str(out/'actual-turn-request.json')],capture_output=True,timeout=receipt_check_budget(start+work_seconds,time.monotonic()),env=env)
                        (out/'typed-receipt.stdout').write_bytes(helper.stdout);(out/'typed-receipt.stderr').write_bytes(helper.stderr)
                        phase_evidence.receipt_package_proved(receipt_helper,package_manifest['ReceiptHelperPins'])
                        result['ReceiptHelper']={'Path':str(receipt_helper),'SHA256':receipt_helper_sha,'ExitCode':helper.returncode,'Completed':True,'StdoutEOF':True,'StderrEOF':True}
                        if helper.returncode!=0:raise ValueError('Production-typed Mortal receipt verification refused')
                        result['TypedReceiptEvidence']=checked_typed_receipt(json.loads(helper.stdout),request)
                        result['LivingWorldHistory']=phase_evidence.history_witness_at(session)
                        assert result['LivingWorldHistory']==result['TypedReceiptEvidence']['historyAfter'], 'Typed outcome differs from current history bytes'
                        result.update(StoryPath=str(story),StoryBeforeSHA256=sha(story_before),StoryAfterSHA256=sha(story_after))
                        result['AcceptedTurnNumber']=expected_turn
                        result['AcceptedGameTurns']=1;result['AcceptedStory']=accepted[0]
                        if trace_profile.get('DiagnosticBudgetProfile') in ('guided-joint-selected-completion','guided-joint-after-held-cancel'):
                            accepted_elapsed=time.monotonic()-start
                            result['DiagnosticBudget'].update(ReferenceWorkSeconds=900,
                                AcceptedEvidenceElapsedSeconds=round(accepted_elapsed,3),
                                AcceptedEvidenceWithinReferenceWorkBudget=accepted_elapsed<900)
                        if route['Route']=='self-save-load-turn':result['AcceptedStoryAfterRawHex']=story_after.hex()
                        delivery=result.get('OriginalTurnDelivery');result['OriginalPromptDelivery']=delivery
                        result['InputQualified']=bool(delivery and delivery.get('disposition')=='submission-observed' and
                            delivery.get('inputBindingId')==result['TurnRunningStatus']['status']['inputBindingId'] and
                            delivery.get('operationKind')=='turn' and delivery.get('operationRevision')=='live')
                        break
                if any(marker in bridge.text()[-4000:].lower() for marker in ['permission required','allow this','trust this','sign in','authorize access']):
                    raise RuntimeError('Unexpected CLI access/auth gate; no answer supplied')
                if (session/'ready/turn_error.json').exists():
                    result['ActualTerminalError']=read_json(session/'ready/turn_error.json');raise RuntimeError('Actual game terminal error; no automatic replay')
            if not (joint_refusal_profile and result.get('JointHoldProof')):
                if result['AcceptedGameTurns']!=1:raise TimeoutError('One-turn phase ended without actual game acceptance')
                if joint_refusal_profile:raise ValueError('Joint refusal diagnostic unexpectedly accepted')
                ordinary_save_after_acceptance()
    # The shared finally performs client exit under its reserved cleanup bound.
except Exception as ex:
    result['Failure']=type(ex).__name__+': '+str(ex)
finally:
    cleaning=True
    if client is not None and client.console is not None:
        try:client.console.enter_cleanup()
        except Exception as ex:result['ClientCleanupFailure']='Terminal phase handoff: '+str(ex)
    # Settle participating client wait before original owner stop; never replay its action.
    relay_closed=True
    if relay_mode:
        if route['Route']=='self-save-load-turn' and load_cut is not None and original is None:
            relay_closed=False
            result['RelayCloseFailure']='Active Load A/B unresolved; no relay close publication, guardian physical containment only'
        else:
            try:relay_closed=close_relay_execution(relay_queue,6)
            except Exception as ex:relay_closed=False;result['RelayCloseFailure']=type(ex).__name__+': '+str(ex)
        result['RelayExecutionClosed']=relay_closed
        if route['Route'] in ('storage-local-proof','self-save-load-turn'):
            result['FinalQueuePins']=phase_evidence.relay_inventory(relay_queue)
        if not relay_closed and 'RelayCloseFailure' not in result:
            result['RelayCloseFailure']='Execution/child/I-O closure unconfirmed; skip client cancellation/rollback'
    if client is not None and client.process.poll() is None and relay_closed:
        # Reserve bounded cleanup room within the relay720s cap for the sole original shutdown12s,
        # bridge exit8s, daemon exit16s, EOF8s and connection/disposal margin.
        active_phase_deadline=start+client_cleanup_seconds
        try:
            if result.get('ActualRequest') and result['AcceptedGameTurns']==0 and current_player_prompt_at(client.text(action_cut))>=0:
                try:
                    rejected=observed_rejected_cleanup(request_bytes,relay_queue,
                        result['TurnRunningStatus']['status']['inputBindingId'],session,baseline,
                        client.text(action_cut),story_before,story,ledger_witness,ledger_binding)
                except (OSError,ValueError,KeyError,TypeError):rejected=False
                if rejected:
                    result['RejectedRestoredForCleanup']=True
                    client_wait=False;client_prompt=True
            # Unqualified error-pause/provider-wait shapes are not input authority.
            # In particular, never replay Escape/Enter or force Ctrl+C on uncertain UI.
            if result.get('JointHeldCancellationProof'):
                if client_exit_attempted or not client.console.main(cancel_cut,0):raise RuntimeError('Ordinary cancellation menu changed before cleanup')
                client_exit_attempted=True
                exit_client_main_tail(client,cancel_cut)
            elif result.get('JointHoldProof') or result.get('JointHeldReentryProof'):
                if client_exit_attempted or not client.console.held_main(joint_hold_cut,0):raise RuntimeError('Original joint hold menu changed before cleanup')
                client_exit_attempted=True
                exit_client_main_tail(client,joint_hold_cut,held=True)
            elif not inventory_cleanup_required and not client.console.player(0):
                raise RuntimeError('Client cleanup state UNKNOWN; no blind input or owner shutdown')
            if not (result.get('JointHoldProof') or result.get('JointHeldReentryProof') or result.get('JointHeldCancellationProof')):
                client_prompt=client.console.player(0)
                if inventory_cleanup_required and not client_prompt:settle_inventory_cleanup()
                if client_prompt and not client_exit_attempted:exit_client(client)
                elif client.process.poll() is None:
                    if inventory_cleanup_required:raise RuntimeError('Inventory cleanup unconfirmed; no forced input')
                    raise RuntimeError('Client did not reach qualified exit; original owner UNKNOWN')
        except Exception as ex:result['ClientCleanupFailure']=type(ex).__name__+': '+str(ex)
        finally:active_phase_deadline=None
    if client is not None and client.console is not None and not result.get('ClientCleanupFailure'):
        try:
            if client.process.poll()!=0:raise RuntimeError('Original client normal exit not proved')
            child_restored=termios.tcgetattr(client.master)==client.configured
            if not child_restored:raise RuntimeError('Client did not restore configured noecho baseline')
            if client.slave>=0:os.close(client.slave);client.slave=-1
            until(lambda:client.eof,5,'original client output EOF')
            client.console.close()
            termios.tcsetattr(client.master,termios.TCSANOW,client.initial)
            owner_restored=termios.tcgetattr(client.master)==client.initial
            if not owner_restored:raise RuntimeError('Owner original termios restore unproved')
            result['ClientTerminalClosure']={'ChildRestoredConfiguredBaseline':child_restored,
                'OwnerRestoredOriginal':owner_restored,'TerminalNormalClose':client.console.terminal.closed,
                'EOF':client.eof,'ExitCode':client.process.returncode}
        except Exception as ex:result['ClientCleanupFailure']='Terminal closure: '+str(ex)
    if original is not None:
        try:
            if inventory_cleanup_required or result.get('ClientCleanupFailure'):raise RuntimeError('Client cleanup unconfirmed; shutdown skipped, owner UNKNOWN')
            wait_daemon_consumer_returned()
            if cooperative_daemon_stop:
                if daemon_signal_pin is None or not result.get('ClientTerminalClosure',{}).get('TerminalNormalClose'):
                    raise RuntimeError('Missing original daemon or client closure; no signal')
                same_main=read_json(record_path)
                if same_main['Disposition']!='Running' or same_main['Identity']!=original_record:
                    raise RuntimeError('Original Running Main changed; no signal')
                fd,pid,identity=daemon_signal_pin
                current=daemon_pair_capture(session,{},'Original')
                current_status=json.loads(bytes.fromhex(current['OriginalStatusRawHex']).decode('utf-8-sig'))
                if (daemon_pair_decode(current,'Original',False)!=daemon_owner or current_status['pid']!=pid
                        or guarded_process_identity(pid,daemon.process)!=identity):
                    raise RuntimeError('Original daemon guard or process changed; no signal')
                journal.append({'At':elapsed(),'Phase':'cooperative SIGTERM to retained daemon','Pid':pid,'StartTicks':identity[-1]})
                signal.pidfd_send_signal(fd,signal.SIGTERM)
                result['CooperativeDaemonStopRequested']=True
                until(lambda:daemon.process.poll() is not None,16,'original cooperative daemon exit')
                if daemon.slave>=0:os.close(daemon.slave);daemon.slave=-1
                until(lambda:daemon.eof,5,'original cooperative daemon EOF')
                settled_daemon=daemon_pair_capture(session,dict(result['DaemonSettlement']),'Final')
                if (daemon.process.returncode!=0 or termios.tcgetattr(daemon.master)!=daemon.initial
                        or not daemon_settlement_proved(settled_daemon)):
                    raise RuntimeError('Original daemon cooperative settlement unconfirmed; no Main shutdown')
                result['CooperativeDaemonStopSettled']=True
                journal.append({'At':elapsed(),'CooperativeDaemonSettlement':settled_daemon})
            shutdown_attempts+=1
            stop=rpc({'command':'shutdown','rootKey':original['rootKey'],'expectedMainIdentity':original},12)
            result['ShutdownReceipt']=stop;assert stop['ok'];proof=stop['status']['terminalStop']
            assert proof['identity']['runId']==original['runId'] and proof['state']=='stopped-within-scope' and proof['cleanupComplete'] and not proof['authorityRetained']
            until(lambda:bridge.process.poll() is not None,8,'original bridge exit');assert bridge.process.returncode==0
            settled=read_json(record_path);result['StoppedRecord']=settled
            assert settled['Disposition']=='Stopped' and settled['Identity']==original_record
            result['LogicalLifecycleVerified']=True
        except Exception as ex:result['CleanupFailure']=type(ex).__name__+': '+str(ex)
    elif bridge is not None:result['CleanupFailure']='Original Running identity unavailable; guardian cannot logical-success'
    # Keep participating admission transport alive until original fenced settlement.
    # Lost/unknown ACK retains logical uncertainty; never force a success or replay.
    if not cooperative_daemon_stop and daemon is not None and daemon.process.poll() is None and result['LogicalLifecycleVerified']:
        try:
            daemon.send(b'\x03','stop daemon only after original Stopped ACK');until(lambda:daemon.process.poll() is not None,16,'daemon original stop')
        except Exception as ex:result['DaemonCleanupFailure']=type(ex).__name__+': '+str(ex)
    if daemon_signal_pin is not None:os.close(daemon_signal_pin[0])
    result['ShutdownAttempts']=shutdown_attempts
    if rpc_peer is not None:
        try:result['RpcHelperClosure']=rpc_peer.close()
        except Exception as ex:result['RpcHelperCleanupFailure']=type(ex).__name__+': '+str(ex)
    for p in peers:
        if p.process.poll() is not None and p.slave>=0:os.close(p.slave);p.slave=-1
    try:until(lambda:all(p.eof for p in peers),8,'actual foreground EOF')
    except Exception as ex:result['IoCleanupFailure']=type(ex).__name__+': '+str(ex)
    if client is not None and client.console is not None and not client.console.terminal.closed:
        result['ClientTerminalAbort']=client.console.abort()
    result['Terminals']={}
    for p in peers:
        try:restored=termios.tcgetattr(p.master)==p.initial
        except OSError:restored=False
        result['Terminals'][p.name]={'ExitCode':p.process.poll(),'EOF':p.eof,'StreamEOF':{kind:fd in p.closed_streams for fd,kind in p.streams.items()},
            'TermiosRestored':restored,'CapturedBytes':len(p.capture),'EchoBytes':len(p.echo),
            'OutputMode':'captured-pipe' if p.captured_output else 'original-pty'}
        if p.captured_output:
            p.process.stdout.close()
        for fd in [p.master,p.slave]:
            if fd>=0:os.close(fd)
    daemon_evidence=result.setdefault('DaemonSettlement',{})
    daemon_pair_capture(session,daemon_evidence,'Final')
    journal.append({'At':elapsed(),'FinalDaemonEvidence':dict(daemon_evidence)})
    if not daemon_settlement_proved(daemon_evidence):result['DaemonSettlementFailure']='Original daemon terminal settlement unconfirmed'
    try:
        terminal_fixture_admission()
        if phase_evidence.load_physical_trace_profile(out,os.environ)!=trace_profile:
            raise ValueError('Original launch profile changed')
        closing_package,_=phase_evidence.relay_package_preflight(out,ship,__file__)
        if closing_package!=package_manifest:raise ValueError('Phase package manifest changed')
        if (route_path.read_bytes() if route_path.exists() else None)!=route_bytes:
            raise ValueError('Original finite route descriptor changed')
        phase_evidence.receipt_package_proved(receipt_helper,package_manifest['ReceiptHelperPins'])
        result['FinalWorldPins']=phase_evidence.relay_world_inventory(session)
        if result.get('AcceptedGameTurns')==1:assert phase_evidence.history_witness_matches_pins(result['TypedReceiptEvidence']['historyAfter'],result['FinalWorldPins']), 'History changed after typed outcome'
        result['FinalConfigSHA256']=sha((session/'config.json').read_bytes())
        if result.get('JointHoldProof'):
            result['JointHoldClosingSourceReadback']=observed_joint_hold_sources(request_bytes,session,baseline,joint_original_held,story_before,story,original_record['GenerationId'])
            if result['JointHoldClosingSourceReadback']!=result['JointHoldProof']['SourceReadback']:raise ValueError('Joint hold source changed during owner cleanup')
        if result.get('JointHeldCancellationProof'):
            if ((out/'held-cancel-plan.json').read_bytes()!=cancel_plan_bytes or
                (out/'cancelled-original-request.json').read_bytes()!=prior_request_bytes):
                raise ValueError('Cancelled original diagnostic witness changed during closure')
            result['JointHeldCancellationClosingProof']=phase_evidence.held_cancellation_readback(cancel_plan,result['FinalWorldPins'],after_owner_shutdown=True)
            if list(relay_queue.glob('request-*')) or list(relay_queue.glob('review-*')):
                raise ValueError('Held cancellation produced a relay exchange')
        if result.get('JointHeldReentryProof'):
            result['JointHeldReentryClosingSources']=observed_joint_hold_sources(request_bytes,session,baseline,joint_original_held,story_before,story,original_record['GenerationId'])
            if (result['JointHeldReentryClosingSources']!=result['JointHeldReentryProof']['SourceReadback'] or list(relay_queue.glob('request-*'))
                or phase_evidence._restored_plain_path(session/phase_evidence.TERMINAL_LEDGER_PATH).read_bytes()!=joint_prior_ledger):raise ValueError('Cold held closing original changed')
        if route['Route']=='self-save-load-turn' and self_save_load_context is not None:
            saved=self_save_load_context
            result['SelfSaveLoadProof']['FinalArchiveReadback']=phase_evidence.self_save_archive_pin(session,Path(saved['ArchivePath']),saved['ArchiveBytes'],final=True)
            if result.get('ActualRequest'):
                result['FinalSelfSaveQueue']=phase_evidence.require_self_save_queue(relay_queue,bytes.fromhex(result['ActualRequestRawHex']),complete=True,closed=True)
    except Exception as ex:result['PackageIntegrityFailure']=type(ex).__name__+': '+str(ex)
    result['ElapsedSeconds']=elapsed()
    if route['Route'] in ('storage-local-proof','self-save-load-turn'):
        joined=(phase_evidence.relay_self_save_load_turn_cleanup_proved if route['Route']=='self-save-load-turn' else phase_evidence.relay_load_phase_cleanup_proved)
        result['Success']=bool(client is not None and load_cut is not None and load_expected is not None and joined(result,bytes(client.capture),load_cut,load_expected))
    else:
        route_name=route['Route']
        result['Success']=phase_cleanup_proved(result) and (
            route_name not in ('ordinary-save','ordinary-save-with-storage-retrieve') or
            phase_evidence.ordinary_save_proved(result) and
            (route_name=='ordinary-save' or console_routes.storage_retrieve_save_proved(result)))
        if route_name=='ordinary-save-with-storage-retrieve':
            result['StorageDecisionSettled']=(result.get('StorageDecision') in ('Deny','Defer') and
                'StorageRetrieveProof' not in result and 'OrdinarySaveProof' not in result and phase_cleanup_proved(result))
    if result.get('JointHoldProof'):
        result['JointHoldCleanupVerified']=(result['AcceptedGameTurns']==0 and result['GenuineActionsSent']==1 and
            result.get('JointHoldClosingSourceReadback')==result['JointHoldProof']['SourceReadback'] and
            phase_evidence.relay_owned_cleanup_proved(result,result['OriginalRunningRecord'],result['OriginalRunningStatus']))
    if result.get('JointHeldReentryProof'):
        result['JointHeldReentryVerified']=(result['AcceptedGameTurns']==0 and result['GenuineActionsSent']==0 and result.get('JointHeldReentryDaemonIdle') is True and
            result.get('JointHeldReentryClosingSources')==result['JointHeldReentryProof']['SourceReadback'] and
            phase_evidence.relay_owned_cleanup_proved(result,result['OriginalRunningRecord'],result['OriginalRunningStatus']) and
            strict_settings(bytes.fromhex(result['DaemonSettlement']['FinalStatusRawHex']))['turnCount']==0)
    if result.get('JointHeldCancellationProof'):
        result['JointHeldCancellationVerified']=(result['AcceptedGameTurns']==0 and result['GenuineActionsSent']==0
            and result.get('JointHeldCancellationDaemonIdle') is True and 'JointHeldCancellationClosingProof' in result
            and phase_evidence.relay_owned_cleanup_proved(result,result['OriginalRunningRecord'],result['OriginalRunningStatus'])
            and strict_settings(bytes.fromhex(result['DaemonSettlement']['FinalStatusRawHex']))['turnCount']==0)
    if controlled_refusal:
        result['ControlledCleanupVerified']=daemon_settlement_proved(result.get('DaemonSettlement')) and rpc_helper_closed(result) and bool(result.get('ObservedProviderFailure')) and result['LogicalLifecycleVerified'] and result['ShutdownAttempts']==1 and result.get('ClientSettlement')=='actual cancellation and fresh screen with request absent' and not any(k in result for k in ['ClientCleanupFailure','CleanupFailure','DaemonCleanupFailure','IoCleanupFailure']) and all(v['ExitCode']==0 and v['EOF'] and v['TermiosRestored'] for v in result['Terminals'].values())
    (out/'rpc-journal.json').write_text(json.dumps(journal,indent=2,ensure_ascii=False)+'\n')
    (out/'probe-result.json').write_text(json.dumps(result,indent=2,ensure_ascii=False)+'\n')
    print(json.dumps({k:result.get(k) for k in ['Success','AcceptedGameTurns','GenuineActionsSent','Failure','CleanupFailure','ElapsedSeconds','StorageDecision','StorageDecisionSettled']}))
sys.exit(0 if result['Success'] or result.get('StorageDecisionSettled') is True or result.get('ControlledCleanupVerified',False) or result.get('JointHoldCleanupVerified',False) or result.get('JointHeldReentryVerified',False) or result.get('JointHeldCancellationVerified',False) else 1)
