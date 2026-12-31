"""Isolated real relay PTY transport. Generated GM acceptance is not claimed."""
import fcntl,hashlib,json,os,pty,select,signal,subprocess,sys,termios,time
from pathlib import Path
repo=Path(__file__).resolve().parents[3];mode=sys.argv[1];own=Path(sys.argv[2]);guardian=sys.argv[3]
relay=repo/'tests/fixtures/ProductionMain/codex-gm-relay.py'
if mode=='close-before-snapshot':
 # Run the actual shared core; pause its last witness read before the real snapshot.
 # No host substitution, response generation, fake execution or network calls.
 wrapper=own/'read-barrier.py'
 wrapper.write_text('''import fcntl,sys,time
from pathlib import Path
sys.path.insert(0,sys.argv.pop(1))
import relay_cli
original=relay_cli.read_bounded
queue=Path(sys.argv[sys.argv.index('--queue')+1])
def read(path,limit=16*1024*1024,**kwargs):
    data=original(path,limit,**kwargs)
    if path.name=='pending_turn_snapshot.authority.json' and list(queue.glob('request-*/reply.json')):
        (queue/'before-snapshot').write_text('paused')
        deadline=time.monotonic()+4
        while not (queue/'release-read').exists():
            if time.monotonic()>deadline:raise TimeoutError('Own read barrier deadline')
            time.sleep(.01)
    return data
relay_cli.read_bounded=read
original_flock=fcntl.flock
def observed_flock(fd, operation):
    try:
        return original_flock(fd, operation)
    except BlockingIOError:
        (queue/'gate-busy-observed').touch()
        raise
fcntl.flock=observed_flock
sys.exit(relay_cli.main())
''')
elif mode=='started-metadata-failure':
 wrapper=own/'started-fault.py'
 wrapper.write_text('''import sys
sys.path.insert(0,sys.argv.pop(1))
import relay_cli
original=relay_cli.save
def save(path,value):
    if path.name=='started.json':raise OSError('Controlled started metadata publication failure')
    original(path,value)
relay_cli.save=save
sys.exit(relay_cli.main())
''')
if mode=='guardian-budgets':
    cases=[([],30000,0),([],30001,64),(['--live-turn'],300000,0),(['--live-turn'],300001,64),
           (['--relay-turn'],750000,0),(['--relay-turn'],750001,64),
           (['--relay-profile-turn'],1020000,0),(['--relay-profile-turn'],1020001,64),
           (['--relay-completion-profile-turn'],1200000,0),(['--relay-completion-profile-turn'],1200001,64)]
    for index,(prefix,limit,expected) in enumerate(cases):
        report=own/('g-'+str(index)+'-'+str(limit)+'.json')
        assert not report.exists()
        p=subprocess.run([guardian,*prefix,str(report),str(limit),'/usr/bin/true','owned-budget-probe'],capture_output=True,timeout=3)
        assert p.returncode==expected,(prefix,limit,p.returncode,p.stderr)
        if expected==0:
            proof=json.loads(report.read_bytes())
            assert proof['echild'] is True and proof['driverExitCode']==0 and proof['emergencySignals']==0 and proof['failures']==0 and proof['deadline'] is False,proof
        else:
            assert not report.exists(),report
    print('budget boundaries passed');sys.exit(0)
assert relay.exists(),'Missing real persistent relay; immutable submit queue/closure not implemented'
session=own/'game_session';queue=own/'queue';(session/'input').mkdir(parents=True);(session/'game_state/control').mkdir(parents=True);queue.mkdir()
turn={'sessionId':'own-test-session','requestId':'own-request','turnNumber':1}
(session/'input/turn_request.json').write_text(json.dumps(turn));(session/'game_state/control/pending_turn_snapshot.json').write_text(json.dumps(turn))
(session/'game_state/control/pending_turn_snapshot.authority.json').write_text('{}')
bootstrap=session/'game_state/control/gm_turn_helper.bootstrap.ps1'
# Inert helper functions only: they never constitute a model response/gameplay.
bootstrap.write_text('''function Read-BoeJson { param($RelativePath) @{} }
# This PTY fixture uses inert helper writes; keep the actual current fixed
# consumer's read-scope/hash calls working without simulating game acceptance.
function Invoke-BoeHelperScope { param($Mode,[scriptblock]$Body) & $Body }
function Get-BoeFileSha256 { param($Path)
 if (-not [IO.File]::Exists($Path)) { return $null }
 return [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([IO.File]::ReadAllBytes($Path))) }
function Resolve-BoeSessionPath { param($RelativePath) Join-Path $env:RELAY_TEST_SESSION $RelativePath }
function Write-BoeJson { param($RelativePath,$Data,$ExpectedReadWitnesses)
 [IO.File]::WriteAllText((Join-Path $env:RELAY_TEST_SESSION 'child-entered'), 'entered')
 if ($env:RELAY_TEST_HOLD -eq '1') { Start-Sleep -Seconds 2 }
 if (-not [string]::IsNullOrEmpty($env:RELAY_TEST_FAIL_PATH) -and $RelativePath -eq $env:RELAY_TEST_FAIL_PATH) { throw "Controlled apply failure: $RelativePath" }
 if ($env:RELAY_TEST_PHYSICAL -eq '1') {
  $target = Join-Path $env:RELAY_TEST_SESSION $RelativePath
  [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
  [IO.File]::WriteAllText($target, ($Data | ConvertTo-Json -Depth 8 -Compress)) }
 [IO.File]::AppendAllText((Join-Path $env:RELAY_TEST_SESSION 'applied'), 'once') }
function Complete-BoeTurn { param($FilesModified) }
function Complete-BoeValidationRepair { param($FilesModified) }
''')
env=dict(os.environ,RELAY_TEST_SESSION=str(session),RELAY_TEST_HOLD='1' if mode=='close-held-child' else '0')
if mode=='partial-apply':env.update(RELAY_TEST_PHYSICAL='1',RELAY_TEST_FAIL_PATH='output/partial-second.json')
master,slave=pty.openpty();initial=termios.tcgetattr(slave);p=None;capture=bytearray()
def pump():
 if select.select([master],[],[],.02)[0]:
  try:capture.extend(os.read(master,65536))
  except OSError:pass
def until(test,label,seconds=5):
 stop=time.monotonic()+seconds
 while not test():
  assert p.poll() is None,(label,p.returncode,bytes(capture))
  assert time.monotonic()<stop,(label,bytes(capture));pump()
def public_close():
 sys.path.insert(0,str(repo/'tools/gm-relay'))
 from relay_contract import request_close
 request_close(queue)

def hold_original(path):
 stream=path.open('r+b');fcntl.flock(stream,fcntl.LOCK_EX|fcntl.LOCK_NB)
 with path.open('r+b') as independent:
  try:fcntl.flock(independent,fcntl.LOCK_EX|fcntl.LOCK_NB)
  except BlockingIOError:pass
  else:raise AssertionError('Original witness not physically held')
 return stream

def assert_wait_while_held(path,holder,forbidden,label):
 original=path.read_bytes();inode=os.fstat(holder.fileno()).st_ino;start=time.monotonic()
 while time.monotonic()-start<1.4:
  assert p.poll() is None and not (queue/'failure.json').exists(),label+' aborted instead of waiting'
  assert not forbidden(),label+' advanced before physical witness released'
  assert path.stat().st_ino==inode and path.read_bytes()==original
  pump()
 return original,inode

try:
 entry=[str(wrapper),str(repo/'tools/gm-relay')] if mode in ['close-before-snapshot','started-metadata-failure'] else [str(relay)]
 configured=['--max-paste-bytes','524288','--max-packet-bytes','2097152','--max-consumer-output-bytes','1048576','--max-response-writes','40'] if mode=='long-session' else []
 p=subprocess.Popen(['/usr/bin/python3',*entry,'--session',str(session),'--queue',str(queue),'--model','inert-transport-no-model',*configured],stdin=slave,stdout=slave,stderr=slave,env=env)
 until(lambda:b'NEUTRAL READY' in capture,'real initial presentation')
 if mode=='long-session':
  for index in range(1,6):
   identity={'sessionId':'own-test-session','requestId':'own-request-'+str(index),'turnNumber':index}
   (session/'input/turn_request.json').write_text(json.dumps(identity))
   (session/'game_state/control/pending_turn_snapshot.json').write_text(json.dumps(identity))
   repair=index in (2,4)
   if repair:
    (session/'game_state/control/validation_repair_request.json').write_text(json.dumps(dict(identity,attempt=1)))
    prompt=('REPAIR MODE for rejected turn #'+str(index)+' (requestId='+identity['requestId']+', attempt=1). Controlled long-session repair.').encode()
   else:prompt=('controlled long-session turn '+str(index)).encode()
   os.write(master,b'\x1b[200~'+prompt+b'\x1b[201~');until(lambda:prompt in capture,'long-session pasted view '+str(index))
   os.write(master,b'\r');until(lambda:len(list(queue.glob('request-*')))>=index,'long-session submit '+str(index))
   q=next(queue.glob('request-'+str(index)+'-*'));until(lambda:(q/'request.json').is_file() and (q/'prompt.txt').is_file() and (q/'game-request.json').is_file(),'complete long-session request')
   req=json.loads((q/'request.json').read_text());assert req['TurnIdentity']==identity and req['Kind']==('repair' if repair else 'turn')
   assert req['Limits']['PacketBytes']==2*1024*1024 and req['Limits']['ResponseWrites']==40
   writes=[{'Path':'output/response-'+str(index)+'-'+str(write)+'.json','ExpectedSHA256':'missing','Data':{'turn':index,'write':write}} for write in range(40)]
   completion=req['Kind'];packet={'Completion':completion,'Writes':writes,'FilesModified':[write['Path'] for write in writes]}
   packet_bytes=json.dumps(packet).encode()
   if mode not in ('worker-witness-held','worker-witness-close'):(q/'response.json').write_bytes(packet_bytes)
   reply={k:req[k] for k in ['QueueId','PromptSHA256','RequestSHA256','TurnRequestSHA256']};reply.update(ResponseSHA256=hashlib.sha256(packet_bytes).hexdigest(),Model='inert-transport-no-model',AgentTask='long-session')
   (q/'reply.json').write_text(json.dumps(reply));until(lambda:(q/'execution.json').exists(),'long-session execution '+str(index))
   execution=json.loads((q/'execution.json').read_text());assert execution['Executed'] and execution['ExitCode']==0,execution
   until(lambda:capture.count(b'NEUTRAL READY')>=index+1,'long-session ready '+str(index))
  (queue/'close-request.json').write_text('{}');until(lambda:(queue/'closed.json').exists(),'long-session close')
  assert len(list(queue.glob('request-*')))==5 and (session/'applied').read_text()=='once'*200
 elif mode=='large-prompt':
  prompt=('\n'.join('large prompt line '+str(i)+' '+('x'*1800) for i in range(150))).encode()
  assert len(prompt)>262144 and len(prompt.decode().split('\n'))>120
  os.write(master,b'\x1b[200~'+prompt+b'\x1b[201~');until(lambda:prompt.replace(b'\n',b'\r\n') in capture,'large pasted view',20);assert not list(queue.glob('request-*'))
  os.write(master,b'\r');until(lambda:bool(list(queue.glob('request-*/request.json'))),'large prompt submit',10)
  q=next(queue.glob('request-*'));until(lambda:(q/'request.json').is_file() and (q/'prompt.txt').is_file() and (q/'game-request.json').is_file(),'complete large request')
  req=json.loads((q/'request.json').read_text());assert (q/'prompt.txt').read_bytes()==prompt and req['Limits']['PasteBytes']==4*1024*1024
  (queue/'close-request.json').write_text('{}');until(lambda:(queue/'closed.json').exists(),'large prompt close')
 elif mode=='partial-apply':
  prompt=b'controlled partial-apply turn'
  packet={'Completion':'turn','Writes':[{'Path':'output/partial-first.json','ExpectedSHA256':'missing','Data':{'part':'first'}},{'Path':'output/partial-second.json','ExpectedSHA256':'missing','Data':{'part':'second'}}],'FilesModified':['output/partial-first.json','output/partial-second.json']}
  packet_bytes=json.dumps(packet).encode()
  def answer(target,header):
   (target/'response.json').write_bytes(packet_bytes)
   rep={k:header[k] for k in ['QueueId','PromptSHA256','RequestSHA256','TurnRequestSHA256']};rep.update(ResponseSHA256=hashlib.sha256(packet_bytes).hexdigest(),Model='inert-transport-no-model',AgentTask='partial-apply')
   (target/'reply.json').write_text(json.dumps(rep))
  def submit(label,seen):
   os.write(master,b'\x1b[200~'+prompt+b'\x1b[201~');until(lambda:capture.count(prompt)>=seen,label+' pasted view')
   os.write(master,b'\r');until(lambda:len(list(queue.glob('request-*')))>=seen,label+' submit')
   qx=sorted(queue.glob('request-*'))[-1];until(lambda:(qx/'request.json').is_file() and (qx/'prompt.txt').is_file() and (qx/'game-request.json').is_file(),'complete '+label+' request')
   return qx,json.loads((qx/'request.json').read_text())
  q,req=submit('partial-apply',1);answer(q,req)
  until(lambda:(q/'execution.json').exists(),'partial-apply first execution')
  execution=json.loads((q/'execution.json').read_text());assert execution['Executed'] and execution['ExitCode']!=0,execution
  until(lambda:b'RELAY ERROR' in capture,'partial-apply error rendered')
  assert (session/'output/partial-first.json').is_file(),'First write must physically land'
  assert not (session/'output/partial-second.json').exists(),'Failed write must never land'
  assert (session/'applied').read_text()=='once'
  # A retry of the same packet on a fresh request must refuse before any write:
  # the first target no longer matches the read witness the GM authored against.
  q2,req2=submit('partial-apply retry',2);answer(q2,req2)
  until(lambda:(q2/'execution.json').exists(),'partial-apply retry execution')
  retry=json.loads((q2/'execution.json').read_text());assert retry['Executed'] and retry['ExitCode']!=0,retry
  until(lambda:(q2/'consumer.log').exists(),'partial-apply retry consumer log')
  consumer_log=(q2/'consumer.log').read_bytes();assert b'GM read witness changed: output/partial-first.json' in consumer_log,consumer_log
  assert not (session/'output/partial-second.json').exists(),'Retry must never reach the second write'
  assert (session/'applied').read_text()=='once','Retry re-applied an already landed write'
  (queue/'close-request.json').write_text('{}');until(lambda:(queue/'closed.json').exists(),'partial-apply close')
 elif mode in ('capture-gate-held','capture-gate-close'):
  sys.path.insert(0,str(repo/'tools/gm-relay'))
  from relay_contract import atomic_write_once, execution_gate, request_close
  prompt=b'original valid Enter before queue gate';os.write(master,b'\x1b[200~'+prompt+b'\x1b[201~')
  until(lambda:prompt in capture,'exact pasted view');offset=len(capture)
  with execution_gate(queue):
   start=time.monotonic();os.write(master,b'\r')
   marker=b'NEUTRAL WORKING\r\nRELAY> \r\n'
   until(lambda:marker in capture[offset:],'fresh Working and empty composer while capture gate busy',seconds=3)
   hold=16.25 if mode=='capture-gate-held' else 1.4
   while time.monotonic()-start<hold:
    assert p.poll() is None and not list(queue.glob('request-*')) and not (queue/'failure.json').exists()
    pump()
   if mode=='capture-gate-close':atomic_write_once(queue/'close-request.json',b'{}\n')
  if mode=='capture-gate-close':
   until(lambda:(queue/'closed.json').exists(),'prior serialized close ACK',seconds=10)
   assert not list(queue.glob('request-*')) and not (session/'applied').exists()
  else:
   until(lambda:bool(list(queue.glob('request-*/game-request.json'))),'one original capture after gate release',seconds=25)
   q=next(queue.glob('request-*'));req=json.loads((q/'request.json').read_text())
   assert (q/'prompt.txt').read_bytes()==prompt and req['TurnIdentity']==turn
   packet={'Completion':'turn','Writes':[{'Path':'output/response.json','ExpectedSHA256':'missing','Data':{'text':'transport only'}}],'FilesModified':['output/response.json']}
   body=json.dumps(packet).encode();(q/'response.json').write_bytes(body)
   reply={k:req[k] for k in ('QueueId','PromptSHA256','RequestSHA256','TurnRequestSHA256')};reply.update(ResponseSHA256=hashlib.sha256(body).hexdigest(),Model='inert-transport-no-model',AgentTask='none');(q/'reply.json').write_text(json.dumps(reply))
   until(lambda:(q/'execution.json').exists(),'one original execution after capture wait')
   assert json.loads((q/'execution.json').read_text())['ExitCode']==0 and (session/'applied').read_text()=='once'
   assert len(list(queue.glob('request-*')))==1
   request_close(queue);until(lambda:(queue/'closed.json').exists(),'actual close receipt')
  assert json.loads((queue/'closed.json').read_text())['ExecutionDisabled']
 elif mode=='capture-witness-close':
  prompt=b'actual original draft before closure'
  os.write(master,b'\x1b[200~'+prompt+b'\x1b[201~');until(lambda:prompt in capture,'exact pasted view')
  target=session/'input/turn_request.json'
  with hold_original(target) as holder:
   os.write(master,b'\r')
   assert_wait_while_held(target,holder,lambda:bool(list(queue.glob('request-*'))),'capture before close')
   public_close()
   until(lambda:(queue/'closed.json').exists(),'close cancels original capture while held')
   assert not list(queue.glob('request-*')) and not (session/'applied').exists()
  assert json.loads((queue/'closed.json').read_text())['ExecutionDisabled']
 else:
  prompt=('real draft Ж🙂 update > \nsecond line '+('x'*9000)).encode()
  os.write(master,b'\x1b[200~'+prompt+b'\x1b[201~')
  until(lambda:prompt.replace(b'\n',b'\r\n') in capture,'exact pasted view');assert not list(queue.glob('request-*')),'Paste alone submitted'
  if mode=='capture-witness-held':
   target=session/'input/turn_request.json'
   with hold_original(target) as holder:
    os.write(master,b'\r')
    assert_wait_while_held(target,holder,lambda:bool(list(queue.glob('request-*'))),'capture')
    assert b'NEUTRAL WORKING' in capture,'Submitted original draft must be visibly consumed while witness waits'
   until(lambda:bool(list(queue.glob('request-*/request.json'))),'original capture after unlock')
  else:
   os.write(master,b'\r');until(lambda:bool(list(queue.glob('request-*/request.json'))),'actual submit')
  q=next(queue.glob('request-*'));until(lambda:(q/'request.json').is_file() and (q/'prompt.txt').is_file() and (q/'game-request.json').is_file(),'complete request publication')
  req=json.loads((q/'request.json').read_text());assert (q/'prompt.txt').read_bytes()==prompt
  assert req['PromptSHA256']==hashlib.sha256(prompt).hexdigest() and req['TurnIdentity']==turn
  if mode=='paste':
   (queue/'close-request.json').write_text('{}');until(lambda:(queue/'closed.json').exists(),'close idle queue');assert not (session/'applied').exists()
  else:
   packet={'Completion':'turn','Writes':[{'Path':'output/response.json','ExpectedSHA256':'missing','Data':{'text':'synthetic transport only'}}],'FilesModified':['output/response.json']}
   packet_bytes=json.dumps(packet).encode()
   if mode not in ('worker-witness-held','worker-witness-close'):(q/'response.json').write_bytes(packet_bytes)
   reply={k:req[k] for k in ['QueueId','PromptSHA256','RequestSHA256','TurnRequestSHA256']};reply.update(ResponseSHA256=hashlib.sha256(packet_bytes).hexdigest(),Model='inert-transport-no-model',AgentTask='none')
   if mode=='wrong-reply':reply['QueueId']='foreign'
   if mode=='stale':(session/'input/turn_request.json').write_text(json.dumps(dict(turn,requestId='replacement')))
   if mode in ('worker-witness-held','worker-witness-close'):
    packet_path=own/'worker-packet.json';packet_path.write_bytes(packet_bytes)
    target=session/'game_state/control/pending_turn_snapshot.authority.json'
    worker=None
    try:
     with hold_original(target) as holder:
      worker=subprocess.Popen(['/usr/bin/python3','-B',str(repo/'tools/gm-relay/relay_worker.py'),'answer',str(q),str(packet_path),'--adapter','none'],stdout=subprocess.PIPE,stderr=subprocess.PIPE)
      assert_wait_while_held(target,holder,lambda:worker.poll() is not None or any((q/x).exists() for x in ('response.json','reply.json','executing-response.json')),'worker pre-publication')
      if mode=='worker-witness-close':
       public_close()
       _,err=worker.communicate(timeout=5);assert worker.returncode==2 and b'RelayClosed' in err,err
       until(lambda:(queue/'closed.json').exists(),'close cancels actual worker before publication')
       assert not (q/'response.json').exists() and not (q/'reply.json').exists() and not (q/'started.json').exists()
     if mode=='worker-witness-held':
      status,err=worker.communicate(timeout=5);assert worker.returncode==0 and json.loads(status)['Published'],err
    finally:
     if worker is not None and worker.poll() is None:worker.kill();worker.wait(timeout=3)
   elif mode in ('reply-witness-held','reply-witness-replaced','reply-witness-close'):
    target=session/'game_state/control/pending_turn_snapshot.authority.json'
    with hold_original(target) as holder:
     (q/'reply.json').write_text(json.dumps(reply))
     original,inode=assert_wait_while_held(target,holder,lambda:any((q/x).exists() for x in ('executing-response.json','started.json','execution.json')),'pre-reservation')
     if mode=='reply-witness-replaced':
      target.rename(target.with_suffix('.held-original'));target.write_bytes(original)
      assert target.stat().st_ino!=inode and os.fstat(holder.fileno()).st_ino==inode
      until(lambda:(q/'execution.json').exists(),'replacement rejected while original held')
      result=json.loads((q/'execution.json').read_text());assert not result['Executed'] and not (q/'started.json').exists() and not (session/'applied').exists(),result
     elif mode=='reply-witness-close':
      public_close()
      until(lambda:(queue/'closed.json').exists(),'close cancels original witness wait while held')
      assert not (q/'executing-response.json').exists() and not (q/'started.json').exists() and not (session/'applied').exists()
   else:
    (q/'reply.json').write_text(json.dumps(reply))
   if mode in ('reply-witness-close','worker-witness-close'):
    assert json.loads((queue/'closed.json').read_text())['ExecutionDisabled']
   elif mode=='close-before-snapshot':
    until(lambda:(queue/'before-snapshot').exists(),'real last witness read paused')
    sys.path.insert(0,str(repo/'tools/gm-relay'))
    from relay_contract import atomic_write_once, execution_gate
    with execution_gate(queue):
     (queue/'release-read').write_text('release')
     until(lambda:(queue/'gate-busy-observed').is_file(),'real reservation lock contention')
     start = time.monotonic()
     while time.monotonic()-start < 1.25:
      assert p.poll() is None and not (queue/'failure.json').exists()
      assert not (q/'executing-response.json').exists() and not (queue/'closed.json').exists()
      pump()
     # The holder publishes the original close marker before unblocking the real contender.
     atomic_write_once(queue/'close-request.json',b'{}\n')
    until(lambda:(queue/'closed.json').exists(),'closed ACK after refused later start')
    assert not (q/'executing-response.json').exists() and not (q/'started.json').exists() and not (session/'applied').exists(),'Close preceded snapshot but real consumer started'
   elif mode=='close-held-child':
    until(lambda:(session/'child-entered').exists(),'actual child entered')
    sys.path.insert(0,str(repo/'tools/gm-relay'))
    from relay_contract import request_close
    request_close(queue)
    for _ in range(6):pump()
    assert not (queue/'closed.json').exists(),'Close ACK before held consumer exit'
    until(lambda:(queue/'closed.json').exists(),'actual child exited/drained');assert (session/'applied').read_text()=='once'
   else:
    until(lambda:(q/'execution.json').exists(),'response execution/refusal')
    execution=json.loads((q/'execution.json').read_text())
    if mode in ['wrong-reply','stale','reply-witness-replaced']:assert not execution['Executed'] and not (session/'applied').exists(),execution
    else:
     assert execution['Executed'] and execution['ExitCode']==0,execution
     if mode=='started-metadata-failure':
      assert execution['MetadataFailure'] and execution['ChildExited'] and execution['IoDrained'],execution
      until(lambda:capture.count(b'RELAY ERROR')>=2,'metadata error remains blocked after actual EOF')
      for _ in range(6):pump()
      assert capture.rsplit(b'\x1b[2J\x1b[H',1)[-1].startswith(b'RELAY ERROR'),'Metadata error falsely restored readiness'
     os.write(master,b'\r');pump();assert len(list(queue.glob('request-*')))==1 and (session/'applied').read_text()=='once'
    (queue/'close-request.json').write_text('{}');until(lambda:(queue/'closed.json').exists(),'close receipt')
   # A late reply after closure must never execute again.
   (q/'reply.json').write_text(json.dumps(reply));pump()
  assert json.loads((queue/'closed.json').read_text())['ExecutionDisabled']
finally:
 if p is not None:
  p.send_signal(signal.SIGTERM);p.wait(timeout=3);assert p.returncode==0
 assert termios.tcgetattr(slave)==initial,'Relay did not restore original terminal mode'
 os.close(master);os.close(slave)
print(json.dumps({'Case':mode,'TransportOnly':True,'ModelRequests':0,'Passed':True}))
