"""Maintained persistent developer CLI transport for separately generated GM data.

No model/network call, canned answer, terminal capability override or run authority.
This process and its fixed helper child are owned by the original M1 terminal.
"""
import argparse,hashlib,json,os,signal,subprocess,sys,time,uuid
from pathlib import Path
from relay_contract import RelayLimits, atomic_write_once, execution_gate, RelayClosed, RelayError, RelayGateCancelled, RelayGateUnavailable, read_request, read_bounded as read_contract_bounded, read_original_witness_bounded
from relay_platform import Terminal, poll_child_output
from relay_review_link import ReviewerLink
from relay_gm_pages import GmPageLink, bind_original_gm_history
def sha(data):return hashlib.sha256(data).hexdigest()
def write_once(path,data):
    atomic_write_once(path,data)
def save(path,value):write_once(path,(json.dumps(value,ensure_ascii=False,indent=2)+'\n').encode())
def read_bounded(path,limit,*,original=False,cancelled=None,on_busy=None):
    if original:return read_original_witness_bounded(path,limit=limit,cancelled=cancelled,on_busy=on_busy)
    return read_contract_bounded(path,limit=limit)
def main():
    defaults=RelayLimits()
    parser=argparse.ArgumentParser();parser.add_argument('--session',required=True);parser.add_argument('--queue',required=True);parser.add_argument('--model',default='gpt-6.1-sol')
    parser.add_argument('--max-paste-bytes',type=int,default=defaults.PasteBytes)
    parser.add_argument('--max-packet-bytes',type=int,default=defaults.PacketBytes)
    parser.add_argument('--max-consumer-output-bytes',type=int,default=defaults.ConsumerOutputBytes)
    parser.add_argument('--max-response-writes',type=int,default=defaults.ResponseWrites)
    args=parser.parse_args();limits=RelayLimits(args.max_paste_bytes,args.max_packet_bytes,args.max_consumer_output_bytes,args.max_response_writes)
    session=Path(args.session).resolve();queue=Path(args.queue).resolve();queue.mkdir(exist_ok=True)
    if any(queue.iterdir()):raise ValueError('Relay requires its original fresh queue; no replay')
    # Only the original bridge launch may opt into this independent role link.
    # A normal CLI/GM run without this complete capability is unchanged.
    link_values=[os.environ.get(name) for name in ('BOE_REVIEWER_LINK_ROOT','BOE_REVIEWER_LINK_RUN','BOE_REVIEWER_LINK_GENERATION','BOE_REVIEWER_LINK_NONCE')]
    if any(link_values) and not all(link_values):raise ValueError('Incomplete original reviewer link')
    reviewer=ReviewerLink(link_values[0],queue,*link_values[1:]) if all(link_values) else None
    reviewer_due=time.monotonic();gm_page_due=reviewer_due;gm_pages=None
    terminal=Terminal(sys.stdin.fileno(),sys.stdout.fileno())
    stop=False;closing=False;active=None;child=None;output=bytearray();draft=bytearray();paste=None;escape=bytearray();ordinal=0;metadata_error=None
    def stopped(*unused):
        nonlocal stop;stop=True
    signal.signal(signal.SIGTERM,stopped);signal.signal(signal.SIGINT,stopped)
    def render(state='NEUTRAL READY',text=b''):
        terminal.write(b'\x1b[2J\x1b[H'+state.encode()+b'\r\nRELAY> '+text.replace(b'\n',b'\r\n')+b'\r\n')
    def close_ack():
        if not (queue/'closed.json').exists():save(queue/'closed.json',dict(ExecutionDisabled=True,ChildExited=True,IoDrained=True,RelayPid=os.getpid()))
    def retire_gm_pages():
        nonlocal gm_pages
        if gm_pages is not None:gm_pages.close();gm_pages=None
    def record_execution(value):
        nonlocal active
        retire_gm_pages()
        save(active/'execution.json',value);active=None
    def closing_requested():
        return stop or (queue/'close-request.json').exists() or (queue/'closed.json').exists()
    def capture_request():
        nonlocal ordinal,active,draft
        if not draft or closing or active is not None or child is not None:return
        text=bytes(draft).decode('utf8');kind='repair' if text.startswith('REPAIR MODE for rejected turn #') else 'turn'
        source='game_state/control/validation_repair_request.json' if kind=='repair' else 'input/turn_request.json'
        paths=[source,'input/turn_request.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json']
        # Enter has consumed this exact draft even if its source is busy;
        # keep the original submission visible without publishing a queue
        # or treating a wait as a second Enter/accepted response.
        # Enter consumption is observed independently of either source
        # acquisition OR the queue gate. The bridge's original submit frame
        # must not remain ambiguous merely because publication waits.
        render('NEUTRAL WORKING')
        witnesses={};turn=pending=None;game_request=None
        for path in dict.fromkeys(paths):
            data=read_bounded(session/path,limits.PacketBytes,original=True,cancelled=closing_requested)
            witnesses[path]=sha(data)
            if path==source:game_request=data
            if path=='input/turn_request.json':turn=json.loads(data)
            elif path=='game_state/control/pending_turn_snapshot.json':pending=json.loads(data)
        identity={k:turn[k] for k in ['sessionId','requestId','turnNumber']}
        if any(pending.get(k)!=v for k,v in identity.items()):raise ValueError('Current pending identity mismatch')
        # No actual game-source wait may hold the stable queue gate. Once
        # all snapshots are read, serialize this one publication with close.
        with execution_gate(queue,cancelled=lambda: stop):
            if closing_requested():raise RelayGateCancelled('Original capture cancelled before publication')
            ordinal+=1
            active=queue/('request-'+str(ordinal)+'-'+uuid.uuid4().hex);active.mkdir()
            save(active/'request.json',dict(QueueId=active.name,Kind=kind,Model=args.model,SessionPath=str(session),RequestPath=source,
                PromptSHA256=sha(bytes(draft)),RequestSHA256=witnesses[source],TurnRequestSHA256=witnesses['input/turn_request.json'],
                TurnIdentity=identity,Witnesses=witnesses,Limits=limits.to_json(),OriginalRelayPid=os.getpid(),SubmittedMonotonic=time.monotonic()))
            write_once(active/'prompt.txt',bytes(draft));write_once(active/'game-request.json',game_request)
        draft.clear()
    try:
        render()
        while not stop:
            if (queue/'close-request.json').exists():closing=True
            if child is not None:
                part=poll_child_output(child.stdout)
                if part is not None:
                    output.extend(part)
                    if len(output)>limits.ConsumerOutputBytes:raise ValueError(f'Response child output exceeded {limits.ConsumerOutputBytes} bytes')
                    if not part and child.poll() is not None:
                        child.stdout.close();code=child.returncode;child=None
                        write_once(active/'consumer.log',bytes(output))
                        settled=dict(Executed=True,ExitCode=code,ChildExited=True,IoDrained=True)
                        if metadata_error:settled['MetadataFailure']=metadata_error
                        record_execution(settled);output.clear()
                        if code or metadata_error:render('RELAY ERROR')
                        elif not closing:render()
            if closing and child is None:
                retire_gm_pages()
                if reviewer is not None:reviewer.close(cancelled=lambda:stop)
                close_ack();render('RELAY CLOSED')
                # Execution disabled permanently; a late response stays inert.
                while not stop:time.sleep(.02)
                break
            if active is not None and child is None and (active/'reply.json').exists():
                retire_gm_pages()
                try:
                    req=json.loads(read_bounded(active/'request.json',limits.PacketBytes));reply=json.loads(read_bounded(active/'reply.json',limits.PacketBytes));packet=read_bounded(active/'response.json',limits.PacketBytes)
                    for key in ['QueueId','PromptSHA256','RequestSHA256','TurnRequestSHA256']:
                        if reply.get(key)!=req[key]:raise ValueError('Response identity mismatch: '+key)
                    if reply.get('Model')!=args.model or not reply.get('AgentTask'):raise ValueError('Response model/task mismatch')
                    if reply.get('ResponseSHA256')!=sha(packet):raise ValueError('Response bytes mismatch')
                    for path,witness in req['Witnesses'].items():
                        if sha(read_bounded(session/path,limits.PacketBytes,original=True,cancelled=closing_requested))!=witness:raise ValueError('Original request/pending changed')
                    # Shared API close and this reservation serialize on the same stable inode.
                    # Release after snapshot: an already-authorized original child may settle.
                    with execution_gate(queue, cancelled=lambda: stop):
                        if (queue/'close-request.json').exists() or (queue/'closed.json').exists():
                            closing=True
                            continue
                        write_once(active/'executing-response.json',packet)
                    consumer=Path(__file__).with_name('relay-apply-response.ps1')
                    child=subprocess.Popen(['pwsh','-NoLogo','-NoProfile','-File',str(consumer),'-SessionPath',str(session),'-RequestPath',str(active/'request.json'),'-ResponsePath',str(active/'executing-response.json')],
                        cwd=session,stdin=subprocess.DEVNULL,stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
                    save(active/'started.json',dict(ChildPid=child.pid,ResponseSHA256=sha(packet),AgentTask=reply['AgentTask'],Model=reply['Model']))
                except RelayGateCancelled:
                    if stop:break # Original termination before reservation.
                    closing=True;continue # Prior close cancels this original read.
                except RelayGateUnavailable:
                    raise # Serialization uncertainty cannot mint execution or a close ACK.
                except Exception as ex:
                    failure=type(ex).__name__+': '+str(ex)
                    if child is None:record_execution(dict(Executed=False,Failure=failure))
                    else:metadata_error=failure # Popen succeeded; retain active/child until actual exit/I-O.
                    render('RELAY ERROR')
            # Bind only on an explicit read command for the active original
            # GM request. No history scan for GM turns that do not need it.
            if (active is not None and child is None and not closing and
                    (active/'gm-page-commands').exists() and not (active/'gm-page-closed.json').exists()
                    and time.monotonic()>=gm_page_due):
                try:
                    if gm_pages is None:
                        request=read_request(queue,active)
                        gm_pages=GmPageLink(request,lambda req:bind_original_gm_history(
                            req,session,ordinal,cancelled=closing_requested))
                    gm_pages.pump(cancelled=closing_requested)
                except (RelayClosed,RelayGateCancelled):
                    retire_gm_pages()
                except RelayGateUnavailable:
                    raise
                except (RelayError,OSError,UnicodeError) as failure:
                    # Retire this read role without pretending source absence
                    # or creating a GM response. The ordinary response path
                    # retains its own exact original witness validation.
                    retire_gm_pages()
                    if not (active/'gm-page-closed.json').exists():
                        try:
                            with execution_gate(queue,cancelled=closing_requested):
                                save(active/'gm-page-closed.json',dict(Failure=type(failure).__name__))
                        except RelayGateCancelled:pass
                gm_page_due=time.monotonic()+1.0
            # Read the separate role inbox only while the original GM consumer
            # is settled. Backoff/closure retain the original queue gate, and
            # review never uses terminal paste or the GM applier.
            if reviewer is not None and child is None and active is None and time.monotonic()>=reviewer_due:
                reviewer.pump(cancelled=lambda:stop or (queue/'close-request.json').exists())
                reviewer_due=time.monotonic()+1.0
            data=terminal.read(.02)
            if data is None:continue
            if not data:break
            for b in data:
                if closing or child is not None or active is not None:continue
                if paste is not None:
                    # ConPTY maps incoming LF to console CR, even in raw mode.
                    # Only paste content maps back to LF; actual CR still submits.
                    if os.name=='nt' and b==13:b=10
                    paste.append(b)
                    if paste.endswith(b'\x1b[201~'):
                        draft.extend(paste[:-6]);paste=None
                        text=bytes(draft).decode('utf8')
                        if any(ord(c)<32 and c!='\n' for c in text):raise ValueError('Unsupported neutral draft control character')
                        render(text=bytes(draft))
                    elif len(paste)>limits.PasteBytes:raise ValueError(f'Paste exceeded {limits.PasteBytes} bytes')
                elif escape:
                    escape.append(b)
                    if escape==b'\x1b[200~':escape.clear();paste=bytearray()
                    elif not b'\x1b[200~'.startswith(escape):raise ValueError('Unknown terminal input sequence')
                elif b==27:escape.append(b)
                elif b==13:
                    try:capture_request()
                    except RelayGateCancelled:
                        if stop:break
                        closing=True
                elif b in [3,4]:stop=True
                else:raise ValueError('Only neutral bracketed-paste/submit gestures admitted')
    except Exception as ex:
        if not (queue/'failure.json').exists():save(queue/'failure.json',dict(Failure=type(ex).__name__+': '+str(ex)))
        render('RELAY ERROR')
        while not stop:time.sleep(.02)
    finally:
        # The original supervisor has independent cleanup authority. No close ACK
        # is minted on an unresolved child; its physical cleanup cannot prove stop.
        if child is not None:
            try:
                child.terminate();child.wait(timeout=2)
                child.stdout.close()
            except subprocess.TimeoutExpired:pass
        try:
            retire_gm_pages()
            if reviewer is not None:reviewer.close(cancelled=lambda:stop)
        finally:terminal.close()
    return 0
if __name__=='__main__':sys.exit(main())
