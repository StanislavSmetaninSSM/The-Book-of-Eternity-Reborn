"""Shared worker protocol on isolated synthetic bytes; no terminal/model/network."""
import hashlib, importlib, json, subprocess, sys, time
from pathlib import Path

repo=Path(__file__).resolve().parents[3];mode=sys.argv[1];own=Path(sys.argv[2])
tools=repo/'tools/gm-relay'
assert (tools/'relay_contract.py').is_file(), 'Missing shared relay worker contract'
sys.path.insert(0,str(tools));c=importlib.import_module('relay_contract')
session=own/'session';queue=own/'queue';session.mkdir();queue.mkdir();q=queue/'request-1-own';q.mkdir()
turn=dict(sessionId='own-session',requestId='own-request',turnNumber=1)
paths=['input/turn_request.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json']
for p,value in zip(paths,[turn,turn,{}]):
    f=session/p;f.parent.mkdir(parents=True,exist_ok=True);f.write_bytes(json.dumps(value).encode())
sha=lambda b:hashlib.sha256(b).hexdigest()
prompt='exact Ж🙂\nline two'.encode();request_bytes=(session/paths[0]).read_bytes()
header=dict(QueueId=q.name,Kind='turn',Model='inert-worker',SessionPath=str(session),RequestPath=paths[0],PromptSHA256=sha(prompt),RequestSHA256=sha(request_bytes),TurnRequestSHA256=sha(request_bytes),TurnIdentity=turn,Witnesses={p:sha((session/p).read_bytes()) for p in paths},OriginalRelayPid=1,SubmittedMonotonic=0)
(q/'request.json').write_text(json.dumps(header));(q/'prompt.txt').write_bytes(prompt);(q/'game-request.json').write_bytes(request_bytes)
if mode=='repair-read':
    source='game_state/control/validation_repair_request.json';data=json.dumps(dict(turn,attempt=1)).encode();(session/source).write_bytes(data)
    header.update(Kind='repair',RequestPath=source,RequestSHA256=sha(data));header['Witnesses'][source]=sha(data)
    (q/'request.json').write_text(json.dumps(header));(q/'game-request.json').write_bytes(data);request_bytes=data
packet=b'{"Completion":"turn","Writes":[],"FilesModified":[]}'
def raises(kind,operation):
    try:operation()
    except kind:return
    raise AssertionError('Expected '+kind.__name__)
if mode=='incomplete':
    (q/'prompt.txt').unlink();raises(c.RelayPending,lambda:c.read_request(queue,q))
elif mode=='changed-prompt':
    (q/'prompt.txt').write_bytes(b'foreign');raises(c.RelayMismatch,lambda:c.read_request(queue,q))
elif mode=='wrong-queue':
    header['QueueId']='foreign';(q/'request.json').write_text(json.dumps(header));raises(c.RelayMismatch,lambda:c.read_request(queue,q))
elif mode=='wrong-turn':
    header['TurnIdentity']['requestId']='foreign';(q/'request.json').write_text(json.dumps(header));raises(c.RelayMismatch,lambda:c.read_request(queue,q))
else:
    request=c.read_request(queue,q);assert request.prompt==prompt and request.game_request==request_bytes
    if mode in ['read','repair-read']:
        assert request.model=='inert-worker' and request.turn_identity==turn
        if mode=='repair-read':
            c.publish_response(request,b'{"Completion":"repair","Writes":[]}',adapter_id='inert-repair')
            assert json.loads((q/'reply.json').read_bytes())['RequestSHA256']==sha(request_bytes)
    elif mode=='malformed-packet':
        raises(c.RelayMismatch,lambda:c.publish_response(request,b'{invalid',adapter_id='inert'))
        assert not (q/'response.json').exists()
    elif mode=='changed-authority':
        (session/paths[2]).write_bytes(b'{"changed":true}')
        raises(c.RelayMismatch,lambda:c.publish_response(request,packet,adapter_id='inert'))
        assert not (q/'response.json').exists()
    elif mode=='close-gate-waits':
        # Actual worker process; a signal before entering its gate establishes the
        # contender is running rather than mistaking startup latency for waiting.
        contender = """
import sys
from pathlib import Path
sys.path.insert(0, sys.argv[1])
from relay_contract import request_close
print('starting', flush=True)
request_close(Path(sys.argv[2]))
"""
        waiter = None
        try:
            with c.execution_gate(queue):
                waiter = subprocess.Popen([sys.executable, '-B', '-c', contender, str(tools), str(queue)],
                                          stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True)
                assert waiter.stdout.readline().strip() == 'starting'
                time.sleep(3.25)
                assert waiter.poll() is None, waiter.stderr.read()
                assert not (queue/'close-request.json').exists() and c.read_close(queue) is None
            _, error = waiter.communicate(timeout=8)
            assert waiter.returncode == 0, error
        finally:
            if waiter is not None:
                if waiter.poll() is None:
                    waiter.kill()
                    waiter.wait(timeout=3)
                waiter.stdout.close()
                waiter.stderr.close()
        assert (queue/'close-request.json').read_bytes() == b'{}\n'
        assert c.read_close(queue) is None
    elif mode=='gate-backoff':
        wait=c.ContentionWait()
        assert [wait.next_delay() for _ in range(8)] == [1.0,2.0,4.0,8.0,16.0,32.0,60.0,60.0]
        assert c.ContentionWait().next_delay()==1.0
        assert not (queue/'close-request.json').exists()
    elif mode=='close-gate-cancel':
        attempts = 0
        def cancel_after_collision():
            global attempts
            attempts += 1
            return attempts > 1
        with c.execution_gate(queue):
            def attempt():
                with c.execution_gate(queue, cancelled=cancel_after_collision):
                    raise AssertionError('Cancelled acquisition entered the gate')
            raises(c.RelayGateCancelled, attempt)
            assert attempts == 2
            assert not (queue/'close-request.json').exists() and c.read_close(queue) is None
        c.request_close(queue)
        assert (queue/'close-request.json').is_file() and c.read_close(queue) is None
    elif mode=='changed-request':
        (session/paths[0]).write_bytes(b'{}');raises(c.RelayMismatch,lambda:c.publish_response(request,packet,adapter_id='inert'))
        assert not (q/'response.json').exists()
    elif mode=='closed':
        c.request_close(queue);raises(c.RelayClosed,lambda:c.publish_response(request,packet,adapter_id='inert'))
        assert not (q/'response.json').exists() and c.read_close(queue) is None
    elif mode=='duplicate':
        c.publish_response(request,packet,adapter_id='inert')
        raises(c.RelayAnswered,lambda:c.publish_response(request,packet+b' ',adapter_id='second'))
        assert (q/'response.json').read_bytes()==packet
        reply=json.loads((q/'reply.json').read_bytes());assert reply['ResponseSHA256']==sha(packet) and reply['AgentTask']=='inert'
    elif mode=='packet-bound':
        oversized=packet+b' '*request.limits.PacketBytes
        raises(c.RelayMismatch,lambda:c.publish_response(request,oversized,adapter_id='inert'))
        assert not (q/'response.json').exists()
    elif mode=='large-packet':
        large=packet+b' '*(2*1024*1024)
        c.publish_response(request,large,adapter_id='large-packet')
        assert json.loads((q/'reply.json').read_bytes())['ResponseSHA256']==sha(large)
    elif mode=='missing-adapter':
        raises(c.RelayMismatch,lambda:c.publish_response(request,packet,adapter_id=''))
        assert not (q/'response.json').exists()
    elif mode=='atomic-no-replace':
        target=own/'one.json';c.atomic_write_once(target,b'original')
        raises(FileExistsError,lambda:c.atomic_write_once(target,b'replacement'))
        assert target.read_bytes()==b'original' and not list(own.glob('*.tmp.*'))
    elif mode=='partial-publication':
        real=c.atomic_write_once
        def fail_reply(path,data):
            if path.name=='reply.json':raise OSError('Controlled publication interruption')
            real(path,data)
        c.atomic_write_once=fail_reply
        raises(OSError,lambda:c.publish_response(request,packet,adapter_id='inert'));c.atomic_write_once=real
        assert (q/'response.json').read_bytes()==packet and not (q/'reply.json').exists()
        raises(c.RelayAnswered,lambda:c.publish_response(request,packet,adapter_id='never-repeat'))
    elif mode=='close-unconfirmed':
        c.request_close(queue);c.request_close(queue);assert c.read_close(queue) is None
        (queue/'closed.json').write_text(json.dumps(dict(ExecutionDisabled=True,ChildExited=True,IoDrained=False)))
        raises(c.RelayMismatch,lambda:c.read_close(queue))
        (queue/'closed.json').write_text(json.dumps(dict(ExecutionDisabled=True,ChildExited=True,IoDrained=True)))
        assert c.read_close(queue)['IoDrained'] and not (q/'execution.json').exists()
    else:raise AssertionError(mode)
print(json.dumps(dict(Case=mode,Passed=True,ModelRequests=0)))
