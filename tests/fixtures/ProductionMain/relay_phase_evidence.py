"""Stateless phase evidence DATA. Never grants admission or owns a process/lease.

Immutable inventories are passed explicitly per phase; mutable world and terminal
proofs are freshly checked at boundaries. No cross-phase cache.
"""
import base64, hashlib, json, re, stat, sys
from pathlib import Path
PRIOR_STORY_PATH = "stories/mortal_life_1.jsonl"

def prior_fixture_readback(*args, **kwargs):
    # The default legacy routes and detached source loaders do not require this optional module.
    from streamed_live_evidence import prior_fixture_readback as readback
    return readback(*args, **kwargs)

def parse_observed_diagnostic_trace_row(filename, raw, nonce, root, pids, owner):
    """Strict observed artifact DATA, never authority. Caller checks private files and
    groups physical occurrences separately; missing whole events remain unknowable."""
    def require(condition):
        if not condition:raise ValueError('Invalid observed diagnostic artifact')
    def unique(pairs):
        result={};seen=set()
        for key,value in pairs:
            require(key.casefold() not in seen);seen.add(key.casefold());result[key]=value
        return result
    require(type(raw) is bytes and raw.endswith(b'\n') and raw.count(b'\n')==1)
    prefixes={'physical':b'BOE_CANONICAL_LEASE_OBSERVATION ','marker':b'BOE_MAIN_OPERATION_MARKER '}
    kinds=[kind for kind,prefix in prefixes.items() if raw.startswith(prefix)]
    require(len(kinds)==1);kind=kinds[0]
    try:row=json.loads(raw[len(prefixes[kind]):-1].decode('utf-8'),object_pairs_hook=unique)
    except (UnicodeError,json.JSONDecodeError) as error:raise ValueError('Malformed diagnostic JSON') from error
    require(type(row) is dict)
    common={'Nonce','Occurrence','Root','Stage','ProcessId','CaptureMonotonicTimestamp','OriginalPin'}
    require(set(row)==common|({'Purpose','Attempt','CapturedAtUtc'} if kind=='physical' else {'ObservedAtUtc','OriginalClose'}))
    require(row['Nonce']==nonce and row['Root']==root and re.fullmatch('[0-9a-f]{32}',nonce) is not None)
    require(type(row['ProcessId']) is int and row['ProcessId']>0 and (pids is None or row['ProcessId'] in pids))
    require(type(row['Occurrence']) is int and row['Occurrence']>0)
    require(type(row['CaptureMonotonicTimestamp']) is int and row['CaptureMonotonicTimestamp']>0)
    stages={'physical-opened','lease-granted','physical-dispose-completed','contention-exhausted'} if kind=='physical' else {'active-received','helper-before-ready','helper-ready-written','canonical-current-generation-lease-acquired'}
    require(type(row['Stage']) is str and row['Stage'] in stages)
    require(filename==str(row['ProcessId'])+('-marker-' if kind=='marker' else '-')+str(row['Occurrence'])+'-'+row['Stage']+'.json')
    stamp=row['CapturedAtUtc' if kind=='physical' else 'ObservedAtUtc']
    require(type(stamp) is str and re.fullmatch(r'\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,7})?(?:Z|\+00:00)',stamp) is not None)
    def tuple_fields(value):
        require(type(value) is dict)
        identity=value.get('Identity')
        require(type(identity) is dict and set(identity)=={'RootKey','RunId','GenerationId','Epoch','Backend','HostInstanceId','BootId'})
        require(type(identity['Epoch']) is int and identity['Epoch']>0 and type(identity['Backend']) is int)
        require(all(type(identity[key]) is str for key in ('RootKey','RunId','GenerationId','HostInstanceId','BootId')))
        require(identity==owner)
        for key in ('PinId','CloseId','OperationId'):
            require(type(value.get(key)) is str and re.fullmatch('[0-9a-f]{32}',value[key]) is not None)
    pin=row['OriginalPin']
    if pin is not None:
        tuple_fields(pin)
        require(set(pin)=={'Ok','State','PinId','CloseId','OperationId','Identity','Error'})
        require(pin['Ok'] is True and type(pin['State']) is int and pin['State']==1 and pin['Error'] is None)
    if kind=='physical':
        require(type(row['Purpose']) is str and bool(row['Purpose'].strip()))
        require(type(row['Attempt']) is int and row['Attempt']>0)
    else:
        close=row['OriginalClose'];stage=row['Stage']
        if stage=='active-received':require(pin is not None and close is None)
        elif stage=='canonical-current-generation-lease-acquired':require(pin is None and close is None)
        else:
            require(pin is None);tuple_fields(close)
            require(set(close)=={'PinId','CloseId','OperationId','Identity','Outcome','ClosingFailed'})
            require(type(close['Outcome']) is int and close['Outcome']==0 and close['ClosingFailed'] is False)
    return kind,row

def summarize_observed_diagnostic_trace(directory, nonce, root, owner, client_pid):
    """Settle observed DATA only; physical-only PIDs are not OS-owner inventory."""
    def require(value):
        if not value:raise ValueError('Unsettled observed diagnostic trace')
    directory=_restored_plain_path(Path(directory),True)
    require(stat.S_IMODE(directory.stat().st_mode)==0o700)
    require(type(client_pid) is int and client_pid>0)
    files={};physical=[];marker_files=[];bytecount=0
    marker=_restored_plain_path(directory/'owner-nonce')
    require(stat.S_IMODE(marker.stat().st_mode)==0o600 and marker.read_bytes()==nonce.encode('ascii'))
    for path in sorted(directory.iterdir()):
        path=_restored_plain_path(path);require(stat.S_IMODE(path.stat().st_mode)==0o600)
        raw=path.read_bytes();files[path.name]=sha(raw)
        if path.name=='owner-nonce':continue
        bytecount+=len(raw)
        if raw.startswith(b'BOE_MAIN_OPERATION_MARKER '):marker_files.append((path.name,raw));continue
        kind,row=parse_observed_diagnostic_trace_row(path.name,raw,nonce,root,None,owner)
        require(kind=='physical');physical.append(row)
    groups={}
    for row in physical:groups.setdefault((row['ProcessId'],row['Occurrence']),[]).append(row)
    require(bool(groups))
    by_pin={}
    def pin_key(pin):return tuple(pin[k] for k in ('PinId','CloseId','OperationId'))
    for group in groups.values():
        group.sort(key=lambda r:r['CaptureMonotonicTimestamp'])
        require([r['Stage'] for r in group]==['physical-opened','lease-granted','physical-dispose-completed'])
        base=group[0]
        require(all({k:v for k,v in r.items() if k not in ('Stage','CapturedAtUtc','CaptureMonotonicTimestamp')}==
                    {k:v for k,v in base.items() if k not in ('Stage','CapturedAtUtc','CaptureMonotonicTimestamp')} for r in group))
        require(all(group[i]['CaptureMonotonicTimestamp']<=group[i+1]['CaptureMonotonicTimestamp'] for i in range(2)))
        if base['OriginalPin'] is not None:by_pin.setdefault((base['ProcessId'],pin_key(base['OriginalPin'])),[]).append(group)
    allowed={r['ProcessId'] for r in physical}|{client_pid};markers=[]
    for filename,raw in marker_files:
        kind,row=parse_observed_diagnostic_trace_row(filename,raw,nonce,root,allowed,owner)
        require(kind=='marker');markers.append(row)
    require(len({(r['ProcessId'],r['Occurrence']) for r in markers})==len(markers))
    per_pid={}
    for row in markers:per_pid.setdefault(row['ProcessId'],[]).append(row)
    foreground=0;helpers=0;other_active=0
    for pid,rows in per_pid.items():
        rows.sort(key=lambda r:r['CaptureMonotonicTimestamp']);chunks=[]
        for row in rows:
            if row['Stage']=='active-received':chunks.append([row])
            else:
                require(bool(chunks));chunks[-1].append(row)
        for chunk in chunks:
            active=chunk[0];key=(pid,pin_key(active['OriginalPin']));require(key in by_pin)
            leases=by_pin[key];require(all(active['CaptureMonotonicTimestamp']<=g[0]['CaptureMonotonicTimestamp'] for g in leases))
            stages=[r['Stage'] for r in chunk]
            if stages==['active-received']:
                if pid==client_pid:
                    purposes={g[0]['Purpose'] for g in leases}
                    if {'SessionMutation','SessionFinalization'}<=purposes:foreground+=1
                else:other_active+=1
            else:
                require(stages==['active-received','canonical-current-generation-lease-acquired','helper-before-ready','helper-ready-written'])
                require(all(pin_key(r['OriginalClose'])==key[1] for r in chunk[2:]))
                canonical,before,ready=[r['CaptureMonotonicTimestamp'] for r in chunk[1:]]
                require(any(g[1]['CaptureMonotonicTimestamp']<=canonical<=g[2]['CaptureMonotonicTimestamp']<=before for g in leases))
                require(before<ready or (before==ready and chunk[2]['Occurrence']<chunk[3]['Occurrence']))
                helpers+=1
    require(foreground>0)
    return {'PhysicalEvents':len(physical),'PhysicalTriples':len(groups),'HealthyMarkers':len(markers),
        'HelperReadySequences':helpers,'OtherJoinedActiveObservations':other_active,'ForegroundActiveWithMutationAndFinalization':foreground,
        'IndependentForegroundPid':client_pid,'ObservedPhysicalPids':sorted({r['ProcessId'] for r in physical}),
        'ObservedBytes':bytecount,'Files':files,'ExhaustiveCoverage':False,
        'Limits':'Physical-only PIDs are observed DATA, not an independently owned OS inventory. Foreground tuple joins do not identify a specific Save. No timing neutrality or exhaustive observation claim.'}

def load_physical_trace_profile(out, env):
    """Read only the launcher's independently pinned profile; no asset creation."""
    expected=env.get('BOE_TEST_PHYSICAL_TRACE_PROFILE_SHA256')
    if type(expected) is not str or re.fullmatch('[0-9a-f]{64}',expected) is None:
        raise ValueError('Physical trace profile hash required')
    path=_restored_plain_path(Path(out)/'launch-profile.json')
    raw=path.read_bytes()
    if sha(raw)!=expected:raise ValueError('Physical trace profile changed')
    return strict_settings(raw)

def joint_postpublication_diagnostic_profile(profile, seed, route, previous):
    """Explicit test-only reviewer-OFF comparison on a fresh joint predecessor.

    This classification does not admit a package, owner, seed or turn.
    The caller still checks the exact existing module, descriptor and
    deployed source; the ordinary wall budget is never extended.
    """
    flag='JointPostPublicationDiagnostic'
    if flag not in profile:
        return False
    if (profile[flag]!='reviewer-off' or profile.get('ReviewerChoice') is not False
        or profile.get('ExpectedTurn')!=43 or 'DiagnosticBudgetProfile' in profile
        or seed.get('kind')!='linux-test-authored-qte-predecessor'
        or seed.get('setupTurn')!=42 or seed.get('acceptedGmTurn') is not False
        or route.get('Route')!='birth' or previous is not None):
        raise ValueError('Joint post-publication diagnostic requires explicit fresh reviewer-off original')
    return True

def mortal_live_budget(profile, seed, route, previous, *, browser_actual=False):
    """Fixed opt-in diagnostic allowance, not a game/provider limit or authority."""
    if 'DiagnosticBudgetProfile' not in profile:
        return 720,660,680,600
    mode=profile['DiagnosticBudgetProfile']
    if mode in ('guided-joint-held-reentry','guided-joint-held-cancel'):
        if (browser_actual or profile.get('ReviewerChoice') is not True or type(profile.get('ExpectedTurn')) is not int or profile['ExpectedTurn']!=43
            or seed.get('kind')!='linux-test-authored-qte-predecessor' or seed.get('setupTurn')!=42 or seed.get('acceptedGmTurn') is not False
            or route.get('Route')!='birth' or type(previous) is not dict or previous.get('JointHoldCleanupVerified') is not True
            or 'JointPostPublicationDiagnostic' in profile or sys.flags.optimize):
            raise ValueError('Held reentry requires exact selected stopped original')
        return 960,900,920,900
    if mode=='guided-joint-after-held-cancel':
        if (browser_actual or profile.get('ReviewerChoice') is not True or type(profile.get('ExpectedTurn')) is not int
            or profile['ExpectedTurn']!=43 or seed.get('kind')!='linux-test-authored-qte-predecessor'
            or type(seed.get('setupTurn')) is not int or seed['setupTurn']!=42 or seed.get('acceptedGmTurn') is not False
            or route.get('Route')!='birth' or type(previous) is not dict or previous.get('JointHeldCancellationVerified') is not True
            or 'JointPostPublicationDiagnostic' in profile or sys.flags.optimize):
            raise ValueError('Cancelled successor needs exact explicit selected original retirement')
        # Same bounded completion diagnostic as a fresh guided joint. No
        # new runtime/provider allowance or ordinary turn budget change.
        return 1140,1080,1100,1080
    if mode=='selected-browser-repair-completion':
        if (browser_actual is not True or profile.get('ReviewerChoice') is not True
            or type(profile.get('ExpectedTurn')) is not int or profile['ExpectedTurn']!=42
            or seed.get('kind')!='seeded-live-mortal'
            or type(seed.get('setupTurn')) is not int or seed['setupTurn']!=41
            or seed.get('acceptedGmTurn') is not False
            or route.get('Route')!='birth' or previous is not None
            or 'JointPostPublicationDiagnostic' in profile or sys.flags.optimize):
            raise ValueError('Repair completion diagnostic requires exact fresh selected browser fixture')
        # A prior real browser refusal/repair reached the second independent
        # review at 657.655s of the 660s reference, before its verdict and
        # ordinary settlement. Reserve the existing 900s profile to observe
        # the second exchange and closure. This does not qualify 660s or
        # alter any ordinary console/game/provider budget.
        return 960,900,920,900
    if (mode not in ('guided-joint-selected-review','guided-joint-selected-completion','guided-joint-selected-refusal')
        or profile.get('ReviewerChoice') is not True or profile.get('ExpectedTurn')!=43
        or seed.get('kind')!='linux-test-authored-qte-predecessor'
        or seed.get('setupTurn')!=42 or seed.get('acceptedGmTurn') is not False
        or route.get('Route')!='birth' or previous is not None):
        raise ValueError('Diagnostic budget requires a fresh selected guided joint fixture')
    if mode in ('guided-joint-selected-completion','guided-joint-selected-refusal'):
        if (type(profile.get('ExpectedTurn')) is not int or type(seed.get('setupTurn')) is not int
            or 'JointPostPublicationDiagnostic' in profile or sys.flags.optimize):
            raise ValueError('Completion diagnostic requires the exact fresh selected original and enabled assertions')
        if mode=='guided-joint-selected-refusal':
            if browser_actual:raise ValueError('Joint refusal diagnostic requires actual console fixture')
            return 960,900,920,900
        # The 900s reference test includes actual startup and both live roles.
        # It reached verified mechanical publication and closed the first
        # post-publication check. Separate settlement takes 32–35s in the
        # matched typed journey; observed native work is about 4x. Reserve
        # a bounded extra 180s to observe completion, NOT to pass the reference
        # performance benchmark. The test-only guardian cap is 1200s.
        return 1140,1080,1100,1080
    # Prior real run received the reviewer verdict at ~551 s but had only
    # ~109 s remaining for the independent common rebuild/settlement.
    # Use the existing --relay-profile-turn guardian allowance (1020 s).
    # Normal route stays at 660 s and product timers are unchanged.
    return 960,900,920,900

def require_physical_trace_admission(base, out, profile, env):
    """Fresh diagnostic DATA checks, never ownership or canonical admission."""
    if sys.platform!='linux':raise ValueError('External physical trace is Linux-qualified only')
    if type(profile) is not dict or type(profile.get('PhysicalTrace')) is not dict:
        raise ValueError('Physical trace profile required')
    nonce=profile.get('StopNonce');trace=profile['PhysicalTrace']
    if type(nonce) is not str or re.fullmatch('[0-9a-f]{32}',nonce) is None:
        raise ValueError('Physical trace StopNonce required')
    if set(trace)!={'Route','Directory'} or trace.get('Route')!='external':
        raise ValueError('Physical trace external route required')
    raw=trace.get('Directory')
    if type(raw) is not str or not raw or not Path(raw).is_absolute() or str(Path(raw))!=raw or '..' in Path(raw).parts:
        raise ValueError('Physical trace canonical path required')
    base=_restored_plain_path(base,True);out=_restored_plain_path(out,True);directory=Path(raw)
    if directory!=out/'physical-trace' or directory==base or base in directory.parents or directory in base.parents:
        raise ValueError('Physical trace must be outside canonical base/play')
    if (env.get('BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE')!='external'
        or env.get('BOE_TEST_CANONICAL_LEASE_TRACE_DIR')!=raw
        or env.get('BOE_MAIN_STOP_DIAGNOSTIC_NONCE')!=nonce):
        raise ValueError('Physical trace environment differs from pinned profile')
    directory=_restored_plain_path(directory,True)
    if stat.S_IMODE(directory.stat().st_mode)!=0o700:raise ValueError('Physical trace directory must be private')
    marker=_restored_plain_path(directory/'owner-nonce')
    if stat.S_IMODE(marker.stat().st_mode)!=0o600 or marker.stat().st_size!=32:
        raise ValueError('Physical trace marker must be private exact32bytes')
    if marker.read_bytes()!=nonce.encode('ascii'):raise ValueError('Physical trace marker differs')
    return {'Route':'external','Directory':raw,'StopNonce':nonce}

def rpc_helper_closed(result):
    proof=result.get('RpcHelperClosure')
    return isinstance(proof,dict) and type(proof.get('ExitCode')) is int and proof['ExitCode']==0 and proof.get('StdoutEof') is True and proof.get('StderrEof') is True and 'RpcHelperCleanupFailure' not in result

def daemon_consumer_returned(raw, expected):
    """Complete fresh diagnostic DATA only; caller supplies all independent binding."""
    def unique(pairs):
        value={};seen=set()
        for key,item in pairs:
            if key.casefold() in seen:raise ValueError('Duplicate observation field')
            seen.add(key.casefold());value[key]=item
        return value
    try:
        prefix=b'BOE_MAIN_OPERATION_PS ';events=[]
        if raw and not raw.endswith(b'\n'):return None
        for line in raw.splitlines(keepends=True):
            if not line.startswith(prefix):continue
            if not line.endswith(b'\n'):return None
            e=json.loads(line[len(prefix):].decode('utf-8'),object_pairs_hook=unique,
                parse_constant=lambda _:(_ for _ in ()).throw(ValueError('Non-JSON value')))
            if type(e) is not dict:return None
            if e.get('stage') in ('daemon-turn-consumer-returned','daemon-turn-terminal-handoff-returned'):events.append(e)
        if len(events)!=1:return None
        e=events[0]
        for k in ('nonce','processId','daemonGuardOwnerId','turnIdentity'):
            if e.get(k)!=expected[k]:return None
        if type(e['processId']) is not int or e['processId']<=0:return None
        for k in ('nonce','daemonGuardOwnerId'):
            if type(e[k]) is not str or re.fullmatch('[0-9a-f]{32}',e[k]) is None:return None
        if type(e.get('requestSHA256')) is not str or re.fullmatch('[0-9a-fA-F]{64}',e['requestSHA256']) is None:return None
        if e['requestSHA256'].lower()!=expected['requestSHA256'].lower():return None
        if type(e['turnIdentity']) is not dict or set(e['turnIdentity'])!={'sessionId','requestId','turnNumber'}:return None
        if type(e['turnIdentity']['turnNumber']) is not int:return None
        for k in ('requestAdmitted','consumerReturned','closeObserved','replyReadJoined','stderrReadJoined'):
            if e.get(k) is not True:return None
        for k in ('lost','publicationUncertain','handledError'):
            if e.get(k) is not False:return None
        if type(e.get('helperExitCode')) is not int or e['helperExitCode']!=0:return None
        if any(type(e.get(k)) is not int for k in ('errorCountBefore','errorCountAfter')):return None
        if e['errorCountBefore']<0 or e['errorCountBefore']!=e['errorCountAfter']:return None
        handoff=e['stage']=='daemon-turn-terminal-handoff-returned'
        if handoff:
            turn=e['turnIdentity']
            if e.get('terminalHandoff') is not True or e.get('observedTurnKey')!=f"{turn['sessionId']}|{turn['requestId']}|{turn['turnNumber']}":return None
        elif 'terminalHandoff' in e or 'observedTurnKey' in e:return None
        a=e['originalClose'];b=e['terminalClose']
        for close,outcome in ((a,0),(b,1 if handoff else 0)):
            if type(close) is not dict or set(close)!={'identity','pinId','closeId','operationId','outcome','closingFailed'}:return None
            if type(close['outcome']) is not int or close['outcome']!=outcome or close['closingFailed'] is not False:return None
            identity=close['identity']
            if type(identity) is not dict or set(identity)!={'rootKey','runId','generationId','epoch','backend','hostInstanceId','bootId'}:return None
            if any(type(identity[k]) is not int for k in ('epoch','backend')):return None
            if any(type(identity[k]) is not str for k in ('rootKey','runId','generationId','hostInstanceId','bootId')):return None
            if identity!=expected['mainIdentity']:return None
            for k in ('pinId','closeId','operationId'):
                if type(close[k]) is not str or re.fullmatch('[0-9a-f]{32}',close[k]) is None:return None
        if any(a[k]!=b[k] for k in a if k!='outcome'):return None
        return e
    except (KeyError,TypeError,ValueError,UnicodeError):return None


def daemon_pair_decode(evidence, prefix, settled):
    def unique(pairs):
        value={};seen=set()
        for key,item in pairs:
            if key.casefold() in seen:raise ValueError('Duplicate daemon JSON field')
            seen.add(key.casefold());value[key]=item
        return value
    def decode(name):
        key=prefix+name
        raw=bytes.fromhex(evidence[key+'RawHex'])
        if hashlib.sha256(raw).hexdigest()!=evidence[key+'SHA256']:raise ValueError('Daemon evidence hash mismatch')
        result=json.loads(raw.decode('utf-8-sig'),object_pairs_hook=unique,
            parse_constant=lambda value:(_ for _ in ()).throw(ValueError('Non-JSON constant')))
        if type(result) is not dict:raise ValueError('Daemon evidence is not an object')
        return result
    status=decode('Status');guard=decode('Guard');session=evidence['SessionPath']
    if type(session) is not str or not session:raise ValueError('Missing exact daemon session')
    owner=status.get('daemonGuardOwnerId')
    if type(owner) is not str or re.fullmatch('[0-9a-f]{32}',owner) is None:raise ValueError('Invalid daemon owner')
    if (type(status.get('daemonGuardVersion')) is not int or status['daemonGuardVersion']!=1 or
        type(guard.get('version')) is not int or guard['version']!=1):raise ValueError('Invalid daemon version')
    if set(guard)!={'version','sessionPath','ownerId','settled'}:raise ValueError('Invalid guard shape')
    if status.get('sessionPath')!=session or guard.get('sessionPath')!=session or guard.get('ownerId')!=owner:
        raise ValueError('Daemon owner/session mismatch')
    if (status.get('status')!=('stopped' if settled else 'running') or
        status.get('terminalSettled') is not settled or guard.get('settled') is not settled):
        raise ValueError('Daemon lifecycle is not exact')
    return owner

def daemon_settlement_proved(evidence):
    try:
        if daemon_pair_decode(evidence,'Original',False)!=daemon_pair_decode(evidence,'Final',True):return False
        # Both raw status bytes were independently hash/schema/owner checked above.
        before=json.loads(bytes.fromhex(evidence['OriginalStatusRawHex']).decode('utf-8-sig'))['errorCount']
        after=json.loads(bytes.fromhex(evidence['FinalStatusRawHex']).decode('utf-8-sig'))['errorCount']
        return type(before) is int and type(after) is int and before>=0 and before==after
    except (KeyError,TypeError,ValueError,UnicodeError):return False

def relay_phase_cleanup_proved(value):
    try:
        if any(type(value[k]) is not int or value[k]!=1 for k in ('AcceptedGameTurns','GenuineActionsSent')):return False
        return value['InputQualified'] is True and relay_owned_cleanup_proved(value,value['OriginalRunningRecord'],value['OriginalRunningStatus'])
    except (KeyError,TypeError):return False

def relay_owned_cleanup_proved(value, running, started):
    """Mechanical closure of the explicitly supplied original main; no acceptance or adoption."""
    try:
        if any(k.endswith('Failure') for k in value):return False
        if not daemon_settlement_proved(value.get('DaemonSettlement')):return False
        if type(value['ShutdownAttempts']) is not int or value['ShutdownAttempts']!=1:return False
        if any(value[k] is not True for k in ('LogicalLifecycleVerified','RelayExecutionClosed')) or not rpc_helper_closed(value):return False
        terminals=value['Terminals']
        if set(terminals)!={'client','bridge','daemon'}:return False
        if not all(type(v['ExitCode']) is int and v['ExitCode']==0 and v['EOF'] is True and v['TermiosRestored'] is True and type(v['StreamEOF']) is dict and bool(v['StreamEOF']) and all(x is True for x in v['StreamEOF'].values()) for v in terminals.values()):return False
        stopped=value['StoppedRecord'];identity=running['Identity']
        if type(identity.get('Epoch')) is not int or identity['Epoch']<1:return False
        if running['Disposition']!='Running' or stopped['Disposition']!='Stopped' or stopped['Identity']!=identity:return False
        if stopped['StopEvidence']['Identity']!=identity or stopped['StopEvidence']['Kind']!='OwnedScopeEmpty':return False
        ack=value['ShutdownReceipt'];proof=ack['status']['terminalStop']
        return (ack['ok'] is True and started['ok'] is True and started['status']['terminalRunId']==identity['RunId'] and
            ack['status']['terminalRunId']==identity['RunId'] and ack['status']['inputBindingId']==started['status']['inputBindingId'] and
            proof['identity']['runId']==identity['RunId'] and proof['state']=='stopped-within-scope' and
            proof['cleanupComplete'] is True and proof['authorityRetained'] is False)
    except (KeyError,TypeError):return False

def sha(data):return hashlib.sha256(data).hexdigest()

def strict_settings(raw):
    def pairs(items):
        result={};seen=set()
        for key,value in items:
            if key.casefold() in seen:raise ValueError('Duplicate config key')
            seen.add(key.casefold());result[key]=value
        return result
    value=json.loads(raw,object_pairs_hook=pairs,parse_constant=lambda _:(_ for _ in ()).throw(ValueError('Non-JSON constant')))
    if not isinstance(value,dict):raise ValueError('Config must be object')
    return value

def put_setting(settings,key,value):
    existing=next((k for k in settings if k.casefold()==key.casefold()),key)
    settings[existing]=value

def relay_package_preflight(out,ship,driver):
    raw=(out/'relay-phase-package.json').read_bytes();manifest=strict_settings(raw)
    if manifest['RuntimePins']!=relay_inventory(ship) or not manifest['RuntimePins']:raise ValueError('Prepared runtime pins mismatch')
    if manifest['RelayPins']!=relay_inventory(out/'relay') or not manifest['RelayPins']:raise ValueError('Prepared relay pins mismatch')
    if manifest['DriverSHA256']!=sha(Path(driver).read_bytes()):raise ValueError('Prepared driver pin mismatch')
    if manifest.get('EvidenceModuleSHA256')!=sha(Path(__file__).read_bytes()):raise ValueError('Prepared evidence module pin mismatch')
    if manifest.get('ConsoleRouteModuleSHA256')!=sha(Path(__file__).with_name('mortal_console_routes.py').read_bytes()):raise ValueError('Prepared console route module pin mismatch')
    if 'LargePriorStory' in manifest:
        if manifest.get('StreamedEvidenceModuleSHA256')!=sha(Path(__file__).with_name('streamed_live_evidence.py').read_bytes()):
            raise ValueError('Prepared streamed live evidence module pin mismatch')
    return manifest,sha(raw)

TERMINAL_SOURCE_FILES=frozenset({
    'SelectionPrompt/fullroute_inputs.py','ProductionMain/mortal_console_routes.py',
    'SelectionPrompt/terminal/client_session.py','SelectionPrompt/terminal/client_ui.py',
    'SelectionPrompt/terminal/owned_terminal.py','SelectionPrompt/terminal/pty_probe.py',
    'SelectionPrompt/terminal/sidecar.mjs','SelectionPrompt/terminal/policy.mjs',
    'SelectionPrompt/terminal/provenance.json'})
TERMINAL_NODE_SHA256='acbe4b8d9153b841ed0697cbfc4f93e767386620edb745ab9358306c0a6f31aa'
# The separately verified official Linux x64 distribution is the same exact release.
TERMINAL_NODE_SHA256S=frozenset({TERMINAL_NODE_SHA256,'a7ec1b37e6ff9d187e4198c5b6df9a4eb1c74dd31804fb3bac55cc4ceca1ac01'})

def terminal_package_preflight(out,manifest):
    """Exact fixed terminal package DATA. No import, execution, download or authority."""
    def inventory(root):
        if not root.is_dir() or any(p.is_symlink() for p in [root,*root.parents]):raise ValueError('Terminal root/link refused')
        files={};modes={};pending=[root]
        while pending:
            for p in pending.pop().iterdir():
                mode=p.lstat().st_mode
                if stat.S_ISDIR(mode):pending.append(p)
                elif stat.S_ISREG(mode):
                    key=str(p.relative_to(root));files[key]=sha(p.read_bytes());modes[key]=stat.S_IMODE(mode)
                else:raise ValueError('Terminal linked/special entry refused')
        return files,modes
    root=Path(out)/'terminal-fixture';prefix=Path(out)/'terminal-deps'
    sources,source_modes=inventory(root)
    if set(sources)!=TERMINAL_SOURCE_FILES or sources!=manifest.get('TerminalFixturePins') or source_modes!=manifest.get('TerminalFixtureModes'):
        raise ValueError('Terminal source inventory/hash/mode mismatch')
    if sources['ProductionMain/mortal_console_routes.py']!=manifest.get('ConsoleRouteModuleSHA256'):raise ValueError('Terminal and driver route module differ')
    provenance=strict_settings((root/'SelectionPrompt/terminal/provenance.json').read_bytes())
    if set(provenance)!={'@xterm/headless','@xterm/addon-unicode11'} or provenance['@xterm/headless']['version']!='6.0.0' or provenance['@xterm/addon-unicode11']['version']!='0.9.0':raise ValueError('Terminal exact releases mismatch')
    expected={name:digest for package in provenance.values() for name,digest in package['files'].items()}
    dependencies,dependency_modes=inventory(prefix)
    if len(expected)!=17 or dependencies!=expected or dependencies!=manifest.get('TerminalDependencyPins') or dependency_modes!=manifest.get('TerminalDependencyModes'):
        raise ValueError('Terminal dependency inventory/hash/mode mismatch')
    node=Path(manifest['TerminalNodePath'])
    if not node.is_absolute() or any(p.is_symlink() for p in [node,*node.parents]) or not stat.S_ISREG(node.stat().st_mode):raise ValueError('Terminal Node path refused')
    actual_node_sha=sha(node.read_bytes())
    if actual_node_sha not in TERMINAL_NODE_SHA256S or manifest.get('TerminalNodeSHA256')!=actual_node_sha:raise ValueError('Terminal Node pin mismatch')
    return root,node,prefix

def relay_published_owner_join(record,status,pipe,previous):
    identity=record.get('Identity',{})
    run=identity.get('RunId')
    predecessor=previous['StoppedRecord']['Identity']['RunId'] if previous else None
    return (record.get('Disposition')=='Running' and isinstance(run,str) and bool(run) and run!=predecessor and
        status.get('terminalRunId')==run and status.get('pipeName')==pipe and
        isinstance(status.get('transportEndpoint'),dict) and bool(status['transportEndpoint']))

def relay_inventory(root):
    root=Path(root)
    result={}
    for p in sorted(root.rglob('*')):
        if p.is_file() and '__pycache__' not in p.parts:
            with p.open('rb') as source:result[str(p.relative_to(root))]=hashlib.file_digest(source,'sha256').hexdigest()
    return result

def relay_world_inventory(session):
    # Includes exact final status/control/story bytes. No cached authority or semantic reconstruction.
    result={}
    for name in ('game_state','stories','lore','input','output','ready'):
        for relative,digest in relay_inventory(Path(session)/name).items():result[name+'/'+relative]=digest
    return result

def relay_continuation_settings(raw,pipe,command,session):
    value=strict_settings(raw)
    for key,item in [('GmBridgePipeNameOverride',pipe),('GmCliLaunchCommand',command),('GmBridgeShellWorkingDirectory',session)]:put_setting(value,key,item)
    return value

def guardian_proved(value):
    return (type(value) is dict and all(type(value.get(k)) is int and value[k]==0 for k in ('driverExitCode','emergencySignals','failures')) and value.get('echild') is True and value.get('deadline') is False)

def require_joint_hold_predecessor(profile,seed,previous_bytes,guardian_bytes,package,current_max,base,session):
    """Strict separate native held successor admission; never ordinary continuation."""
    previous=strict_settings(previous_bytes); guardian=strict_settings(guardian_bytes)
    if (profile.get('DiagnosticBudgetProfile') not in ('guided-joint-held-reentry','guided-joint-held-cancel') or profile.get('PriorProbeSHA256')!=sha(previous_bytes)
        or profile.get('PriorGuardianSHA256')!=sha(guardian_bytes) or previous.get('Success') is not False
        or previous.get('JointHoldCleanupVerified') is not True or previous.get('DiagnosticBudget',{}).get('Profile')!='guided-joint-selected-refusal'
        or type(previous.get('AcceptedGameTurns')) is not int or previous['AcceptedGameTurns']!=0
        or type(previous.get('GenuineActionsSent')) is not int or previous['GenuineActionsSent']!=1
        or type(current_max) is not int or current_max!=42 or seed['setupTurn']!=42
        or previous['SeedSessionId']!=seed['sessionId'] or previous['BasePath']!=str(base)
        or not guardian_proved(guardian) or not relay_owned_cleanup_proved(previous,previous['OriginalRunningRecord'],previous['OriginalRunningStatus'])):
        raise ValueError('Prior original held owner cleanup not proved')
    proof=previous['JointHoldProof']; closure=previous['JointHoldClosingSourceReadback']
    if (proof['SourceReadback']!=closure or closure['ProtectedSourceCount']!=12
        or proof['ReviewReceipt']['Verdict'] not in ('fail','uncertain') or proof['OriginalQueue']['Kind']!='turn'):
        raise ValueError('Prior exact held state unproved')
    old=previous['PhasePackage'];allowed={'DriverSHA256','EvidenceModuleSHA256'}
    if set(old)!=set(package) or any(old[k]!=package[k] for k in old if k not in allowed):raise ValueError('Retained package changed outside test driver and evidence')
    current=strict_settings(_restored_plain_path(base/'.boe_runtime/gm-runs/main.json').read_bytes())
    if current!=previous['StoppedRecord']:raise ValueError('Prior stopped held owner changed')
    retained_bytes_proved(session,previous)
    original=previous['DaemonSettlement']
    for key,path in (('FinalStatusSHA256',session/'game_state/control/gm_daemon_status.json'),('FinalGuardSHA256',base/'.boe_runtime/locks/gm-daemon-instance.lock')):
        if sha(_restored_plain_path(path).read_bytes())!=original[key]:raise ValueError('Prior retained daemon record changed')
    return previous


_HELD_CANCEL_MANIFEST='game_state/control/pending_turn_snapshot.json'
_HELD_CANCEL_AUTHORITY='game_state/control/pending_turn_snapshot.authority.json'
_HELD_CANCEL_SNAPSHOT='game_state/control/pending_turn_snapshot/'
_HELD_CANCEL_UI='game_state/control/local_ui_session_lock.json'
_HELD_CANCEL_DAEMON='game_state/control/gm_daemon_status.json'
_HELD_CANCEL_RUNTIME={_HELD_CANCEL_DAEMON,'game_state/control/gm_bridge_status.json'}
_HELD_CANCEL_REMOVE={'input/turn_request.json','ready/turn_complete.json','ready/turn_error.json',
    _HELD_CANCEL_MANIFEST,_HELD_CANCEL_AUTHORITY,'game_state/control/pending_wound_resolutions.json',
    'game_state/wounds/wound_commands.json','output/mortal_wound_decisions.json'}
_HELD_CANCEL_EXCLUDED={'game_state/control/'+name for name in (
    'validation_repair_ready.json','validation_repair_request.json','validation_diagnostic_failure_report.json',
    'gm_validation_repair_artifact_stall_report.json','validation_auto_rollback_report.json',
    'gm_worker_audit.jsonl','gm_trajectory_ledger.jsonl','gm_artifact_write_stall_report.json',
    'gm_output_without_terminal_report.json','gm_daemon_fatal_error.json','gm_timeout_bridge_cleanup.json',
    'gm_live_test_notes.jsonl','terminal_protocol_failure_request.json','gm_bridge_status.json')}
_HELD_CANCEL_EXCLUDED.add('game_state/history/chat_log.json')
_HELD_CANCEL_OUTPUT={'output/narrative_response.json','output/interface_updates.json','output/debug_logs.json',
                     'output/mortal_wound_decisions.json','output/qte_offer.json'}

def _held_cancel_path(p):
    return (type(p) is str and bool(p) and '\\' not in p and ':' not in p and
            all(piece not in ('','.','..') for piece in p.split('/')))

def _held_cancel_tracked(path):
    return (path not in _HELD_CANCEL_EXCLUDED and path not in _HELD_CANCEL_RUNTIME and path not in _HELD_CANCEL_REMOVE and
        not path.startswith(_HELD_CANCEL_SNAPSHOT) and not path.startswith('game_state/control/console_local_turn_before_images_v1/') and
        '.rollback.' not in path and (path.startswith(('game_state/','lore/')) or path in _HELD_CANCEL_OUTPUT))

def held_cancellation_readback_plan(manifest_bytes,authority_bytes,prior):
    """Test-only expected DATA from an already admitted stopped original.
    No file mutations, authority reuse, or production cancellation decisions."""
    def require(ok):
        if not ok:raise ValueError('Held cancellation signed source readback differs')
    pins=prior['FinalWorldPins']; closure=prior['JointHoldClosingSourceReadback']
    require(sha(manifest_bytes)==closure['OriginalManifestSHA256']==pins.get(_HELD_CANCEL_MANIFEST))
    require(sha(authority_bytes)==closure['OriginalAuthoritySHA256']==pins.get(_HELD_CANCEL_AUTHORITY))
    manifest=strict_settings(manifest_bytes); authority=strict_settings(authority_bytes)
    require(authority.get('formatVersion')==4 and authority.get('integrityAlgorithm')=='SHA256-PAYLOAD-JSON')
    raw=base64.b64decode(authority['payloadJsonBase64'],validate=True)
    require(sha(raw)==authority['payloadSha256'].lower())
    payload=strict_settings(raw)
    for field in ('sessionId','requestId','turnNumber'):
        require(payload[field]==manifest[field]==prior['ActualRequest'][field])
    for field in ('manifestPayloadHash','files','snapshotFileHashes','clientOwnedValidationHashes','rollbackBackups','rollbackBaselineFiles'):
        require(payload[field]==manifest[field])
    require(payload['snapshotHashMode']=='bytes' and payload['rollbackHashMode']=='bytes')
    backups=payload['rollbackBackups']; hashes=payload['rollbackBackupHashes']; files=payload['files']; snapshots=payload['snapshotFileHashes']
    baseline=payload['rollbackBaselineFiles'];require(type(baseline) is list and len(baseline)==len(set(baseline)) and set(baseline)==set(backups)==set(hashes))
    require(set(files)==set(snapshots) and len(set(files.values()))==len(files) and len(set(backups.values()))==len(backups))
    require(all(_held_cancel_path(p) for p in [*backups,*backups.values(),*files,*files.values(),*pins]))
    require(all(path.startswith(('game_state/','lore/','output/')) and backup.startswith(path+'.rollback.') and
                pins.get(backup)==hashes[path].lower() for path,backup in backups.items()))
    require(all(artifact==_HELD_CANCEL_SNAPSHOT+path and pins.get(artifact)==snapshots[path].lower() for path,artifact in files.items()))
    markers={path for path in files if path.startswith('game_state/control/console_local_turn_before_images_v1/') and path.endswith('/preparation.rollback.marker')}
    require(all(pins.get(path)==snapshots[path].lower() for path in markers))
    # Histories are signed as decoded text by the production reader. Preserve
    # the exact already-read prior raw bytes; no duplicate decode or authority cache.
    histories=payload['clientOwnedValidationHashes']
    require(bool(histories) and all(path in pins and (path.startswith('stories/') or path=='game_state/history/chat_log.json') for path in histories))
    require(all(path in histories for path in pins if path.startswith('stories/')))
    require('game_state/history/chat_log.json' in histories)
    retired=set(backups.values())|set(files.values())|markers|_HELD_CANCEL_REMOVE
    require(all(path in retired for path in pins if path.startswith(_HELD_CANCEL_SNAPSHOT) or '.rollback.' in path and not path.startswith('game_state/control/console_local_turn_before_images_v1/')))
    return {'Baseline':{path:hashes[path].lower() for path in baseline if path not in retired and path!=_HELD_CANCEL_UI and path not in _HELD_CANCEL_RUNTIME},
            'Histories':{path:pins[path] for path in histories},'Retired':sorted(retired),
            'UiAllowed':pins.get(_HELD_CANCEL_UI)}

def held_cancellation_current_daemon(start,observed):
    """Fresh current owner witness, not the signed historical daemon image."""
    before=daemon_pair_decode(start,'Original',False)
    after=daemon_pair_decode(observed,'Original',False)
    first=strict_settings(bytes.fromhex(start['OriginalStatusRawHex']))
    current=strict_settings(bytes.fromhex(observed['OriginalStatusRawHex']))
    if (before!=after or start['SessionPath']!=observed['SessionPath']
        or start['OriginalGuardRawHex']!=observed['OriginalGuardRawHex']
        or type(first.get('pid')) is not int or first['pid']<=1
        or type(current.get('pid')) is not int or current['pid']!=first['pid']
        or any(type(value.get(key)) is not int or value[key]!=0
               for value in (first,current) for key in ('turnCount','errorCount'))):
        raise ValueError('Held cancellation did not preserve the exact current daemon owner')
    return {'OwnerId':after,'Pid':current['pid'],'GuardSHA256':observed['OriginalGuardSHA256'],
            'StatusSHA256':observed['OriginalStatusSHA256']}

def held_cancellation_readback(plan,pins,*,after_owner_shutdown=False):
    """Exact signed before-images, history and retired inventory at fresh boundary."""
    baseline=plan['Baseline']
    for path,digest in baseline.items():
        if pins.get(path)!=digest:raise ValueError('Held cancellation baseline mismatch: '+path)
    if any(pins.get(path)!=digest for path,digest in plan['Histories'].items()):
        raise ValueError('Held cancellation history changed')
    if any(path in pins for path in plan['Retired']):raise ValueError('Held cancellation original artifacts retained')
    if set(path for path in pins if path.startswith('stories/'))!=set(path for path in plan['Histories'] if path.startswith('stories/')):
        raise ValueError('Held cancellation story inventory changed')
    if any(_held_cancel_tracked(path) and path not in baseline and path!=_HELD_CANCEL_UI for path in pins):
        raise ValueError('Held cancellation extra tracked world paths')
    if any(path.startswith(_HELD_CANCEL_SNAPSHOT) or '.rollback.' in path for path in pins):
        raise ValueError('Held cancellation unknown retained artifact')
    if _HELD_CANCEL_UI in pins and pins[_HELD_CANCEL_UI]!=plan['UiAllowed']:
        raise ValueError('Held cancellation UI ownership differs')
    return {'RestoredBaselineCount':len(baseline),'HistoryCount':len(plan['Histories']),
            'RetiredArtifactCount':len(plan['Retired']),'AfterOwnerShutdown':after_owner_shutdown}


def cancelled_successor_original(previous,plan_bytes,request_bytes):
    """Only a strictly qualified earlier cancellation can admit a new action.
    This is immutable observation DATA, not admission of a runtime owner."""
    if (previous.get('Success') is not False or previous.get('JointHeldCancellationVerified') is not True
        or type(previous.get('AcceptedGameTurns')) is not int or previous['AcceptedGameTurns']!=0
        or type(previous.get('GenuineActionsSent')) is not int or previous['GenuineActionsSent']!=0
        or previous.get('DiagnosticBudget',{}).get('Profile')!='guided-joint-held-cancel'):
        raise ValueError('Previous actual cancellation is not qualified')
    proof=previous['JointHeldCancellationProof'];closing=previous['JointHeldCancellationClosingProof']
    if (proof['RetainedOriginalSHA256']!=sha(request_bytes) or proof['RollbackPlanSHA256']!=sha(plan_bytes)
        or proof['GenerationId']!=previous['StoppedRecord']['Identity']['GenerationId']
        or proof['Notice']!='Ход отменён. Состояние перед этим ходом восстановлено.'):
        raise ValueError('Cancelled predecessor witness changed')
    original=strict_settings(request_bytes)
    identity={key:original[key] for key in ('sessionId','requestId','turnNumber')}
    if (identity['sessionId']!=previous['SeedSessionId'] or type(identity['requestId']) is not str
        or not identity['requestId'].strip() or identity['requestId']!=proof['RetainedOriginalRequestId']
        or type(identity['turnNumber']) is not int or identity['turnNumber']!=43):
        raise ValueError('Cancelled predecessor identity changed')
    plan=strict_settings(plan_bytes)
    current=held_cancellation_readback(plan,previous['FinalWorldPins'],after_owner_shutdown=True)
    if closing!=current or any(proof.get(key)!=value for key,value in current.items() if key!='AfterOwnerShutdown') or proof.get('AfterOwnerShutdown') is not False:
        raise ValueError('Cancelled predecessor original restoration not proved')
    if held_cancellation_current_daemon(previous['DaemonSettlement'],proof['CurrentDaemonRaw'])!=proof['CurrentDaemon']:
        raise ValueError('Cancelled predecessor fresh daemon not proved')
    return identity

def require_cancelled_successor_new_request(retired,current):
    if (current.get('sessionId')!=retired['sessionId'] or type(current.get('turnNumber')) is not int
        or current['turnNumber']!=retired['turnNumber'] or type(current.get('requestId')) is not str
        or not current['requestId'].strip() or current['requestId']==retired['requestId']):
        raise ValueError('Successor must issue one genuinely new original, never the cancelled request')
    return True

def require_joint_cancelled_predecessor(profile,seed,previous_bytes,guardian_bytes,plan_bytes,request_bytes,
                                        package,current_max,base,session):
    """Separate stopped cancelled route. Ordinary accepted admission is unchanged."""
    previous=strict_settings(previous_bytes);guardian=strict_settings(guardian_bytes)
    if (profile.get('DiagnosticBudgetProfile')!='guided-joint-after-held-cancel'
        or profile.get('PriorProbeSHA256')!=sha(previous_bytes) or profile.get('PriorGuardianSHA256')!=sha(guardian_bytes)
        or type(current_max) is not int or current_max!=42 or seed['setupTurn']!=42
        or previous['SeedSessionId']!=seed['sessionId'] or previous['BasePath']!=str(base)
        or not guardian_proved(guardian) or not relay_owned_cleanup_proved(previous,previous['OriginalRunningRecord'],previous['OriginalRunningStatus'])):
        raise ValueError('Prior cancelled owner and cleanup are not exact')
    identity=cancelled_successor_original(previous,plan_bytes,request_bytes)
    old=previous['PhasePackage'];allowed={'DriverSHA256','EvidenceModuleSHA256'}
    if set(old)!=set(package) or any(old[k]!=package[k] for k in old if k not in allowed):
        raise ValueError('Cancelled successor immutable package differs')
    if strict_settings(_restored_plain_path(base/'.boe_runtime/gm-runs/main.json').read_bytes())!=previous['StoppedRecord']:
        raise ValueError('Prior stopped cancelled owner changed')
    # Rehash the complete actual retained world/config/runtime once. Exact
    # equality joins the cancellation readback already validated above.
    retained_bytes_proved(session,previous)
    pair=previous['DaemonSettlement']
    if pair.get('SessionPath')!=str(session) or not daemon_settlement_proved(pair):
        raise ValueError('Cancelled predecessor daemon not exactly settled')
    for key,path in (('FinalStatusSHA256',session/'game_state/control/gm_daemon_status.json'),
                     ('FinalGuardSHA256',base/'.boe_runtime/locks/gm-daemon-instance.lock')):
        if sha(_restored_plain_path(path).read_bytes())!=pair[key]:raise ValueError('Prior cancelled daemon record changed')
    return identity

def retained_selected_reviewer_for_held_continue(previous,current_config):
    """Prior observed selection plus fresh persisted read; no Settings save."""
    if (type(previous) is not dict or (previous.get('JointHoldCleanupVerified') is not True and previous.get('JointHeldCancellationVerified') is not True)
        or previous.get('ReviewerChoice',{}).get('After') is not True or type(current_config) is not dict):
        raise ValueError('Prior selected reviewer not proved')
    keys=[k for k in current_config if k.casefold()=='mortalindependentreviewerenabled']
    if len(keys)!=1 or current_config[keys[0]] is not True:raise ValueError('Retained reviewer selection is not enabled')
    return {'Before':True,'After':True,'ActualToggle':False,'RetainedPriorSelectedChoice':True}


def require_fresh_owner(identity,previous):
    if type(identity.get('Epoch')) is not int or identity['Epoch']<1:raise ValueError('Invalid current owner epoch')
    if previous:
        old=previous['StoppedRecord']['Identity']
        if (type(old.get('Epoch')) is not int or identity['Epoch']<=old['Epoch'] or identity['RunId']==old['RunId'] or
            any(identity[k]!=old[k] for k in ('RootKey','GenerationId'))):raise ValueError('Retained phase did not get a fresh same-generation owner')

def retained_bytes_proved(session,previous):
    session=Path(session)
    if relay_inventory(session/'_runtime')!=previous['RuntimePins']:raise ValueError('Retained runtime changed')
    if relay_world_inventory(session)!=previous['FinalWorldPins']:raise ValueError('Retained world changed')
    if sha((session/'config.json').read_bytes())!=previous['FinalConfigSHA256']:raise ValueError('Retained config changed')

def receipt_package_proved(helper,pins):
    helper=Path(helper)
    required={helper.name,helper.stem+'.deps.json',helper.stem+'.runtimeconfig.json'}
    if type(pins) is not dict or not required.issubset(pins) or relay_inventory(helper.parent)!=pins:
        raise ValueError('Full receipt helper dependency package changed')

def execution_closed(value):
    return (type(value) is dict and set(value)=={'Executed','ExitCode','ChildExited','IoDrained'} and
        type(value['ExitCode']) is int and value['ExitCode']==0 and
        all(value[k] is True for k in ('Executed','ChildExited','IoDrained')))


def rejected_restored_for_cleanup(request, keys_before, keys_after, action_text,
                                  story_before, story_after, pending_paths,
                                  relay_observation):
    """Cleanup observation only, never acceptance or canonical restoration authority."""
    try:
        if type(request['turnNumber']) is not int or request['turnNumber'] < 0:return False
        if any(type(request[k]) is not str or not request[k] or '|' in request[k]
               for k in ('sessionId','requestId')):return False
        key=f"{request['sessionId']}|{request['requestId']}|{request['turnNumber']}"
        if (type(keys_before) is not list or type(keys_after) is not list or
            any(type(k) is not str for k in keys_before+keys_after) or
            len(set(keys_before))!=len(keys_before) or len(set(keys_after))!=len(keys_after) or
            key in keys_before or key not in keys_after):return False
        marker='↩ Изменения мира не были приняты; состояние до хода восстановлено.'
        matches=list(re.finditer(r'(?m)^'+re.escape(marker)+r'\r?$',action_text))
        if len(matches)!=1:return False
        end=matches[0].end();heading=action_text.rfind('Ваш ход');prompt=action_text.rfind('\n >  ')
        if heading<=end or prompt<=heading:return False
        if action_text.rfind('Мастер игры размышляет...')>end:return False
        if action_text.rfind('Нажмите любую клавишу для продолжения...')>prompt:return False
        if story_before!=story_after or pending_paths:return False
        identity={k:request[k] for k in ('sessionId','requestId','turnNumber')}
        if relay_observation['RequestIdentity']!=identity or relay_observation['ValidatedOriginalQueue'] is not True:return False
        executions=relay_observation['Executions']
        return bool(executions) and all(execution_closed(x) for x in executions)
    except (KeyError,TypeError,ValueError):return False


def joint_review_refusal_received(*, request, packet_bytes, verdict_bytes, reply, received, expected_owner):
    return _joint_review_received(request=request,packet_bytes=packet_bytes,verdict_bytes=verdict_bytes,
        reply=reply,received=received,expected_owner=expected_owner,require_pass=False)

def joint_review_acceptance_received(*, request, packet_bytes, verdict_bytes, reply, received, expected_owner):
    return _joint_review_received(request=request,packet_bytes=packet_bytes,verdict_bytes=verdict_bytes,
        reply=reply,received=received,expected_owner=expected_owner,require_pass=True)

def _joint_review_received(*, request, packet_bytes, verdict_bytes, reply, received, expected_owner, require_pass):
    """Detached current receipt DATA; not admission, menu or recovery authority.

    The owning driver separately uses the existing relay's bounded original
    request/instruction reader and exact current GM/session/UI proofs. This
    narrow readback never calls the reviewer or alters queue or game files.
    """
    def require(condition):
        if not condition:raise ValueError('Current joint reviewer receipt unproved')
    try:
        require(type(request) is dict and set(request)=={'RequestId','PacketDigest','Owner'})
        require(type(expected_owner) is dict and set(expected_owner)=={'RunId','Generation','Session','Request','Turn','Attempt'})
        require(request['Owner']==expected_owner and type(expected_owner['Turn']) is int and expected_owner['Turn']==43
                and type(expected_owner['Attempt']) is int and expected_owner['Attempt']==1)
        require(all(type(expected_owner[k]) is str and re.fullmatch('[0-9a-f]{32}',expected_owner[k]) for k in ('RunId','Generation'))
                and all(type(expected_owner[k]) is str and bool(expected_owner[k].strip()) for k in ('Session','Request')))
        require(type(request['RequestId']) is str and re.fullmatch('[0-9a-f]{32}',request['RequestId']))
        require(type(packet_bytes) is bytes and type(verdict_bytes) is bytes and request['PacketDigest']==sha(packet_bytes))
        packet=strict_settings(packet_bytes); verdict=strict_settings(verdict_bytes)
        require(type(packet['schemaVersion']) is int and packet['schemaVersion'] in (1,2)
                and all(packet[k]==expected_owner[o] for k,o in (('session','Session'),('generation','Generation'),('request','Request'),('turn','Turn'),('attempt','Attempt')))
                and type(packet['turn']) is int and type(packet['attempt']) is int)
        docs=packet['documents'];require(type(docs) is list and bool(docs))
        ids=[d['id'] for d in docs];require(all(type(i) is str and bool(i) for i in ids) and len(set(ids))==len(ids))
        selected=[d for d in docs if d['id']=='joint.presence'];require(len(selected)==1 and selected[0]['role']=='candidate'
                     and selected[0]['path']=='audit://joint-projected/presence'
                     and strict_settings(selected[0]['text'])['scope']=='joint-projected-common-publication')
        require(set(verdict)=={'schemaVersion','packetDigest','verdict','reviewedDocuments','findings'}
                and type(verdict['schemaVersion']) is int and verdict['schemaVersion']==1 and verdict['packetDigest']==request['PacketDigest']
                and type(verdict['reviewedDocuments']) is list and len(verdict['reviewedDocuments'])==len(ids)
                and set(verdict['reviewedDocuments'])==set(ids) and type(verdict['findings']) is list)
        if require_pass:
            require(verdict['verdict']=='pass' and bool(verdict['findings']) and
                    all(f.get('assessment')=='supported' for f in verdict['findings']))
        else:
            require(verdict['verdict'] in ('fail','uncertain') and
                    any(f.get('assessment') in ('missing','contradicted','uncertain') for f in verdict['findings']))
        join={'RequestId':request['RequestId'],'PacketDigest':request['PacketDigest'],'VerdictSHA256':sha(verdict_bytes)}
        require(type(reply) is dict and set(reply)==set(join)|{'Role','Adapter'} and reply['Role']=='reviewer'
                and type(reply['Adapter']) is str and bool(reply['Adapter'].strip()) and all(reply[k]==v for k,v in join.items()))
        require(type(received) is dict and received==join)
        return {**join,'Verdict':verdict['verdict'],'ReviewedDocumentCount':len(ids)}
    except (KeyError,TypeError,AttributeError,UnicodeError) as error:
        raise ValueError('Current joint reviewer receipt unproved') from error


def joint_hold_menu_warning(action_text):
    """Scoped warning after the actual action; main-screen structure is separate."""
    if type(action_text) is not str:return False
    warning='Совместное исправление смертного хода заблокировано. Текущее состояние оставлено без дальнейшего отката; требуется безопасное восстановление.'
    return ' '.join(action_text.split()).count(warning)==1


JOINT_HOLD_PROTECTED_PATHS=(
    'game_state/player/wounds.json','game_state/npcs/npc_wounds.json','game_state/npcs/npc_core.json',
    'game_state/resources/resource_state.json','game_state/resources/resource_history.json','game_state/wounds/wound_history.json',
    'game_state/history/qte_history.json','game_state/world/world_time.json','game_state/world/current_location.json',
    'game_state/misc/storage_access.json','game_state/control/pending_mortal_wound_occurrences.json','game_state/control/progression_schedule.json')


def joint_hold_source_readback(*, request_bytes,current_request,manifest_bytes,current_manifest,authority_bytes,current_authority,
                               held_bytes,current_pending,source_bytes,story_path,story_before,story_after,generation):
    """Exact scoped current hold DATA; no rollback, authority issuance or owner recovery."""
    def require(condition):
        if not condition:raise ValueError('Current joint hold source differs or is unproved')
    try:
        require(all(type(x) is bytes and bool(x) for x in (request_bytes,manifest_bytes,authority_bytes,held_bytes,current_pending,story_before))
                and current_request==request_bytes and current_manifest==manifest_bytes and current_authority==authority_bytes and story_before==story_after)
        require(type(generation) is str and re.fullmatch('[0-9a-f]{32}',generation))
        req=strict_settings(request_bytes); manifest=strict_settings(manifest_bytes); held=strict_settings(held_bytes); pending=strict_settings(current_pending)
        identity={k:req[k] for k in ('sessionId','requestId','turnNumber')}; token=manifest['manifestPayloadHash']
        require(type(identity['turnNumber']) is int and identity['turnNumber']==43 and all(type(identity[k]) is str and bool(identity[k].strip()) for k in ('sessionId','requestId'))
                and all(manifest[k]==v for k,v in identity.items()) and type(token) is str and re.fullmatch('[0-9A-F]{64}',token))
        require(type(story_path) is str and re.fullmatch(r'stories/mortal_life_[0-9]+\.jsonl',story_path)
                and manifest['clientOwnedValidationHashes'][story_path]==sha(story_before.decode('utf-8-sig').encode('utf-8')).upper())
        require(type(source_bytes) is dict and set(source_bytes)==set(JOINT_HOLD_PROTECTED_PATHS))
        pins={}
        for path in JOINT_HOLD_PROTECTED_PATHS:
            raw=source_bytes[path];require(type(raw) is bytes and bool(raw)); pins[path]=sha(raw)
            require(manifest['snapshotFileHashes'][path]==pins[path].upper())
        require(set(held)=={'schemaVersion','sessionId','requestId','snapshotToken','repairPackets','repairReceipts','guidedTreatmentRequest'}
                and set(pending)==set(held)|{'jointRepairCheckpoint','jointInterfacePublication'}
                and all(pending[k]==v for k,v in held.items()) and type(held['schemaVersion']) is int and held['schemaVersion']==1
                and held['sessionId']==identity['sessionId'] and held['requestId']==identity['requestId'] and held['snapshotToken']==token
                and held['repairPackets']==[] and held['repairReceipts']==[])
        guided=held['guidedTreatmentRequest']; treatment=req['mortalTreatment']; checkpoint=pending['jointRepairCheckpoint']; interface=pending['jointInterfacePublication']; binding=interface['binding']
        require(treatment['kind']=='mortal_guided_treatment_input' and treatment['heldRequestPath']=='game_state/control/pending_wound_resolutions.json'
                and guided['kind']=='guided_treatment_hold' and guided['inputFingerprint']==treatment['inputFingerprint']==checkpoint['guidedInputFingerprint'])
        require(checkpoint['guidedHoldHash']==sha(held_bytes).upper() and base64.b64decode(checkpoint['guidedHoldBase64'],validate=True)==held_bytes
                and checkpoint['originalManifestHash']==sha(manifest_bytes).upper() and checkpoint['originalAuthorityHash']==sha(authority_bytes).upper())
        require(interface['state']=='Published' and interface['reviewRequired'] is True and interface['issues']==[] and binding['realm']=='mortal_world'
                and binding['checkpointFingerprint']==checkpoint['fingerprint'] and type(checkpoint['fingerprint']) is str
                and re.fullmatch('sha256:[0-9a-f]{64}',checkpoint['fingerprint']))
        current_binding={**identity,'snapshotToken':token,'sessionGeneration':generation,
                         **{k:guided[k] for k in ('operationKey','attemptId','requestFingerprint')}}
        require(all(checkpoint[k]==v and binding[k]==v for k,v in current_binding.items())
                and type(checkpoint['turnNumber']) is int and type(binding['turnNumber']) is int)
        return {'ProtectedSourceCount':len(pins),'ProtectedSHA256':pins,'StorySHA256':sha(story_before),
                'OriginalGuidedHoldSHA256':sha(held_bytes),'CurrentPendingSHA256':sha(current_pending),
                'OriginalRequestSHA256':sha(request_bytes),'OriginalManifestSHA256':sha(manifest_bytes),'OriginalAuthoritySHA256':sha(authority_bytes)}
    except (KeyError,TypeError,AttributeError,UnicodeError) as error:
        raise ValueError('Current joint hold source differs or is unproved') from error


TERMINAL_LEDGER_PATH = 'game_state/control/gm_observed_terminal_requests.json'


def _terminal_ledger_keys(raw):
    value=strict_settings(raw)
    if (type(value.get('schemaVersion')) is not int or value['schemaVersion']!=1 or
        type(value.get('keys')) is not list or any(type(k) is not str for k in value['keys']) or
        len(set(value['keys']))!=len(value['keys'])):raise ValueError('Invalid terminal ledger DATA')
    return value['keys']


def capture_terminal_ledger_witness(session):
    # Exactly one pre-action source read. Permission/other I/O errors propagate.
    session=str(Path(session).resolve())
    try:raw=(Path(session)/TERMINAL_LEDGER_PATH).read_bytes()
    except FileNotFoundError:raw=None
    if raw is not None:_terminal_ledger_keys(raw)
    return json.dumps({'SessionPath':session,'RelativePath':TERMINAL_LEDGER_PATH,
        'Present':raw is not None,'RawHex':raw.hex() if raw is not None else None,
        'SHA256':sha(raw) if raw is not None else None},sort_keys=True).encode('utf-8')


def bind_terminal_ledger_witness(witness_bytes, request_bytes):
    if type(witness_bytes) is not bytes or type(request_bytes) is not bytes:raise ValueError('Missing immutable capture bytes')
    request=strict_settings(request_bytes)
    identity={k:request[k] for k in ('sessionId','requestId','turnNumber')}
    if (type(identity['turnNumber']) is not int or identity['turnNumber']<0 or
        any(type(identity[k]) is not str or not identity[k] or '|' in identity[k] for k in ('sessionId','requestId'))):raise ValueError('Invalid original request identity')
    return json.dumps({'WitnessSHA256':sha(witness_bytes),'RequestSHA256':sha(request_bytes),
                       'RequestIdentity':identity},sort_keys=True).encode('utf-8')


def terminal_ledger_witness_keys(witness_bytes, binding_bytes, session, request_bytes):
    # Detached DATA only. Original immutable bytes are retained by the driver;
    # the binding does not prove when an arbitrary caller constructed its data.
    try:
        if any(type(x) is not bytes for x in (witness_bytes,binding_bytes,request_bytes)):return None
        binding=strict_settings(binding_bytes)
        if binding!=strict_settings(bind_terminal_ledger_witness(witness_bytes,request_bytes)):return None
        value=strict_settings(witness_bytes)
        if set(value)!={'SessionPath','RelativePath','Present','RawHex','SHA256'}:return None
        if value['SessionPath']!=str(Path(session).resolve()) or value['RelativePath']!=TERMINAL_LEDGER_PATH:return None
        if value['Present'] is False:
            return [] if value['RawHex'] is None and value['SHA256'] is None else None
        if value['Present'] is not True or type(value['RawHex']) is not str:return None
        raw=bytes.fromhex(value['RawHex'])
        if sha(raw)!=value['SHA256']:return None
        return _terminal_ledger_keys(raw)
    except (ValueError,KeyError,TypeError,UnicodeError):return None

# T022 fixed reviewed gameplay DATA names, never runtime ownership.
RESTORED_MORTAL_DATA_PATHS = (
    'game_state/afterlife/afterlife_active_threats.json',
    'game_state/afterlife/afterlife_chronicles.json',
    'game_state/afterlife/afterlife_global_flags.json',
    'game_state/afterlife/afterlife_story_outline.json',
    'game_state/afterlife/entity_profiles/guardian_mirror.json',
    'game_state/afterlife/entity_profiles/shining_senator_mirel.json',
    'game_state/chaos_sea/guardian_politics.json',
    'game_state/control/pending_dice_state.json',
    'game_state/control/pending_ink_actions.json',
    'game_state/control/progression_schedule.json',
    'game_state/core/game_settings.json',
    'game_state/core/player_status.json',
    'game_state/core/system_mods.json',
    'game_state/factions/faction_chronicles.json',
    'game_state/factions/faction_core.json',
    'game_state/factions/faction_custom.json',
    'game_state/factions/faction_projects.json',
    'game_state/factions/faction_resources.json',
    'game_state/factions/faction_structure.json',
    'game_state/history/chat_log.json',
    'game_state/inventory/item_identity_index.json',
    'game_state/inventory/items.json',
    'game_state/meta/achievements.json',
    'game_state/meta/character_chronicle.json',
    'game_state/meta/guardians.json',
    'game_state/meta/soul_state.json',
    'game_state/misc/characteristics.json',
    'game_state/misc/storage_access.json',
    'game_state/npcs/item_journals.json',
    'game_state/npcs/npc_activities.json',
    'game_state/npcs/npc_core.json',
    'game_state/npcs/npc_journals.json',
    'game_state/player/computed_characteristics.json',
    'game_state/player/experience.json',
    'game_state/player/player_status.json',
    'game_state/player/stat_points.json',
    'game_state/player/transformation.json',
    'game_state/quests/quest_history.json',
    'game_state/resources/resource_definitions.json',
    'game_state/resources/resource_history.json',
    'game_state/resources/resource_owner_authority.json',
    'game_state/resources/resource_state.json',
    'game_state/shining_abode/faction_chronicles.json',
    'game_state/world/current_location.json',
    'game_state/world/location_identity_index.json',
    'game_state/world/mortal_living_world_history.json',
    'game_state/world/world_events.json',
    'game_state/world/world_map.json',
    'game_state/world/world_time.json',
    'lore/codex_entries.json',
    'lore/current_world/cultures.json',
    'lore/current_world/geography.json',
    'lore/current_world/history.json',
    'lore/current_world/threats.json',
    'lore/current_world/world_setting.json',
    'output/debug_logs.json',
    'output/interface_updates.json',
    'output/narrative_response.json',
    'stories/mortal_life_2.jsonl',
)

def _restored_plain_path(path, directory=False):
    path=Path(path)
    if not path.is_absolute() or path!=path.resolve():raise ValueError('Aliased diagnostic path')
    for part in (path,*path.parents):
        if part.is_symlink():raise ValueError('Linked diagnostic path')
    if directory:
        if not path.is_dir():raise ValueError('Missing diagnostic directory')
    elif not path.is_file() or path.stat().st_nlink!=1:raise ValueError('Not one owned regular DATA file')
    return path

def _guided_relay_stable_file(path):
    """Read one published relay member, not its exact temporary hardlink."""
    path=Path(path)
    try: info=path.lstat()
    except FileNotFoundError:return None
    if not stat.S_ISREG(info.st_mode) or any(p.is_symlink() for p in (path,*path.parents)):
        raise ValueError('Linked or special relay request member')
    if info.st_nlink==2:
        companions=[]
        for candidate in path.parent.glob(path.name+'.tmp.*'):
            try:other=candidate.lstat()
            except FileNotFoundError:continue
            if stat.S_ISREG(other.st_mode) and (other.st_dev,other.st_ino)==(info.st_dev,info.st_ino):
                companions.append(candidate)
        if len(companions)==1:return None
        try:info=path.lstat()
        except FileNotFoundError:return None
    if info.st_nlink!=1:raise ValueError('Aliased relay request member')
    return _restored_plain_path(path).read_bytes()


def capture_guided_final_relay_request(initial_raw, queue, session, baseline, seed):
    """Join the final physical request to the fresh joint seed and original relay capture.

    Return None only before complete queue publication, never a loose accepted
    hash. This is detached test DATA, not a game authority or input/replay claim.
    """
    queue=_restored_plain_path(Path(queue),True)
    session=_restored_plain_path(Path(session),True)
    baseline=_restored_plain_path(Path(baseline),True)
    folders=list(queue.glob('request-*'))
    if not folders:return None
    if len(folders)!=1 or re.fullmatch(r'request-1-[0-9a-f]{32}',folders[0].name) is None:
        raise ValueError('Expected one original guided relay request')
    folder=_restored_plain_path(folders[0],True)
    observed=[_guided_relay_stable_file(folder/name) for name in ('request.json','prompt.txt','game-request.json')]
    if any(row is None for row in observed):return None
    header_raw,prompt,final_raw=observed
    path='input/turn_request.json'
    manifest='game_state/control/pending_turn_snapshot.json'
    authority='game_state/control/pending_turn_snapshot.authority.json'
    occurrence_path='game_state/control/pending_mortal_wound_occurrences.json'
    def current(name):return _restored_plain_path(session/name).read_bytes()
    def before(name):return _restored_plain_path(baseline/name).read_bytes()
    def same(left,right):
        # Exact JSON types, ordered arrays and all nested values; Python
        # equality alone conflates bool/int and int/float.
        return json.dumps(left,sort_keys=True,ensure_ascii=False,separators=(',',':'))==json.dumps(right,sort_keys=True,ensure_ascii=False,separators=(',',':'))
    try:
        if current(path)!=final_raw:raise ValueError('Final guided physical request differs from relay')
        header=strict_settings(header_raw);initial=strict_settings(initial_raw);final=strict_settings(final_raw)
        identity={k:initial[k] for k in ('sessionId','requestId','turnNumber')}
        if (type(identity['turnNumber']) is not int or identity['turnNumber']!=43
            or any(type(identity[k]) is not str or not identity[k] for k in ('sessionId','requestId'))
            or not same(identity,header['TurnIdentity'])
            or header['QueueId']!=folder.name or header['Kind']!='turn'
            or header['RequestPath']!=path or header['SessionPath']!=str(session)
            or header['RequestSHA256']!=sha(final_raw) or header['TurnRequestSHA256']!=sha(final_raw)
            or header['PromptSHA256']!=sha(prompt)):
            raise ValueError('Guided relay original metadata mismatch')
        witnesses=header['Witnesses']
        if set(witnesses)!={path,manifest,authority} or witnesses[path]!=sha(final_raw):
            raise ValueError('Guided relay source witnesses differ')
        originals={}
        for name in (manifest,authority):
            original=before(name)
            if current(name)!=original or sha(original)!=witnesses[name]:
                raise ValueError('Guided relay original snapshot witness changed')
            originals[name]=original
        if (seed['kind']!='linux-test-authored-qte-predecessor' or type(seed['setupTurn']) is not int
            or seed['setupTurn']!=42 or seed['acceptedGmTurn'] is not False or seed['sessionId']!=identity['sessionId']):
            raise ValueError('Guided final capture requires exact setup')
        seed_manifest=seed['sourceManifest'];metadata=seed_manifest['metadata'];occurrence_raw=before(occurrence_path)
        pins=[row for row in seed_manifest['files'] if row['path']=='game_session/'+occurrence_path]
        if len(pins)!=1 or pins[0]['length']!=len(occurrence_raw) or pins[0]['sha256'].lower()!=sha(occurrence_raw):
            raise ValueError('Guided baseline occurrence pin changed')
        occurrences=strict_settings(occurrence_raw)['occurrences']
        if not isinstance(occurrences,list) or len(occurrences)!=1:raise ValueError('Guided baseline occurrence count')
        occurrence=occurrences[0];context=occurrence['safeContext']
        if (metadata['sessionId']!=identity['sessionId'] or metadata['turnNumber']!=42
            or occurrence['sourceSessionId']!=metadata['sessionId'] or occurrence['sourceRequestId']!=metadata['requestId']
            or occurrence['sourceSnapshotToken']!=metadata['snapshotToken'] or type(occurrence['sourceTurn']) is not int
            or occurrence['sourceTurn']!=42 or occurrence['opportunityRef']!=metadata['opportunityRef']
            or occurrence['domain']!='physical' or type(occurrence['outcome']['maximumSeverityRank']) is not int
            or occurrence['outcome']['maximumSeverityRank']!=2 or set(context)!={'target','cause','allowedLocationKinds'}):
            raise ValueError('Guided baseline opportunity differs')
        expected=[{'opportunityRef':metadata['opportunityRef'],'domain':'physical','maximumSeverity':'II','safeContext':context}]
        if not same(final['woundOpportunities'],expected):raise ValueError('Final guided opportunity differs')
        if initial_raw!=final_raw:
            if not same(initial['woundOpportunities'],[]):raise ValueError('Provisional guided opportunity already selected')
            old={k:v for k,v in initial.items() if k!='woundOpportunities'}
            new={k:v for k,v in final.items() if k!='woundOpportunities'}
            if not same(old,new):raise ValueError('Guided projection changed non-opportunity request DATA')
        if current(path)!=final_raw:raise ValueError('Final guided physical request changed during capture')
        if any(current(name)!=original or before(name)!=original for name,original in originals.items()):
            raise ValueError('Guided original snapshot changed during capture')
        return {'RequestBytes':final_raw,'QueueId':folder.name,'PromptSHA256':sha(prompt),
                'DispatchContentHash':sha(b'1\n'+prompt).upper()}
    except (KeyError,TypeError,OSError,AttributeError) as error:
        raise ValueError('Incomplete guided final request evidence') from error


def require_guided_final_relay_delivery(observed,dispatch_raw,retained,binding):
    """Join independent actual bridge submission; original strict downstream checks remain."""
    dispatch=strict_settings(dispatch_raw)
    if (not isinstance(retained,dict)
        or json.dumps(dispatch,sort_keys=True,ensure_ascii=False)!=json.dumps(retained,sort_keys=True,ensure_ascii=False)
        or not isinstance(binding,str) or not binding
        or dispatch.get('disposition')!='submission-observed' or dispatch.get('inputBindingId')!=binding
        or dispatch.get('operationKind')!='turn' or dispatch.get('operationRevision')!='live'
        or dispatch.get('contentHash')!=observed['DispatchContentHash']):
        raise ValueError('Guided final request original delivery differs')
    return observed['RequestBytes']


def restored_mortal_diagnostic_admission(descriptor, source_probe_bytes, source_guardian_bytes,
        source_request_bytes, source_config_bytes, data_root, new_base, nonce):
    """Validate detached historical DATA only. Does not acquire or transfer authority."""
    try:
        d=descriptor
        if d.get('kind')!='restored-accepted-data-diagnostic' or d.get('DiagnosticOnly') is not True:return None
        if not re.fullmatch('[0-9a-f]{32}',nonce or ''):return None
        if d.get('RuntimeSource')!='58df9c846eb29606735c2908c38eaf1ceaa8b4ff':return None
        if type(d.get('AcceptedTurn')) is not int or d['AcceptedTurn']!=44 or type(d.get('ExpectedTurn')) is not int or d['ExpectedTurn']!=45:return None
        if not isinstance(d.get('ExcludedRequestId'),str) or not d['ExcludedRequestId']:return None
        if sha(source_probe_bytes)!=d['SourceProbeSHA256'] or sha(source_guardian_bytes)!=d['SourceGuardianSHA256']:return None
        source=strict_settings(source_probe_bytes);guardian=strict_settings(source_guardian_bytes)
        request=strict_settings(source_request_bytes);config=strict_settings(source_config_bytes)
        if type(config) is not dict or source.get('Success') is not True or source.get('RestoredAcceptedDataDiagnostic') is True:return None
        if not relay_phase_cleanup_proved(source) or not guardian_proved(guardian):return None
        old=Path(d['SourceBasePath']);base=_restored_plain_path(new_base,True);data=_restored_plain_path(data_root,True)
        if not old.is_absolute() or old!=old.resolve() or str(base)!=d['BasePath']:return None
        for left,right in [(base,old),(data,old),(base,data)]:
            if left==right or left in right.parents or right in left.parents:return None
        if base.stat().st_mode&0o777!=0o700 or any(base.iterdir()):return None
        identity=source['OriginalRunningRecord']['Identity']
        if identity['RootKey']!=str(old) or source['StoppedRecord']['Identity']!=identity or source['BasePath']!=str(old):return None
        if source['DaemonSettlement']['SessionPath']!=str(old/'game_session'):return None
        if source['SeedSessionId']!=d['SourceSessionId'] or source['ActualRequest']!=request or sha(source_request_bytes)!=source['ActualRequestSHA256']:return None
        if request.get('sessionId')!=d['SourceSessionId'] or type(request.get('turnNumber')) is not int or request['turnNumber']!=44:return None
        if not isinstance(request.get('requestId'),str) or not request['requestId'] or request['requestId']==d['ExcludedRequestId']:return None
        if sha(source_config_bytes)!=source['FinalConfigSHA256']:return None
        pins=d['DataPins'];full=source['FinalWorldPins']
        if set(pins)!=set(RESTORED_MORTAL_DATA_PATHS) or len(full)!=106:return None
        # The source includes historical operational evidence, but none is imported.
        if not set(pins)<set(full):return None
        for name in set(full)-set(pins):
            if not name.startswith('game_state/control/') or '..' in Path(name).parts:return None
        if any(not isinstance(v,str) or not re.fullmatch('[0-9a-f]{64}',v) for v in full.values()):return None
        actual={}
        for path in data.rglob('*'):
            if path.is_symlink():return None
            if path.is_dir():continue
            path=_restored_plain_path(path);actual[str(path.relative_to(data))]=path.read_bytes()
        if set(actual)!=set(pins):return None
        if any(sha(value)!=pins[name] or pins[name]!=full[name] for name,value in actual.items()):return None
        storyname='stories/mortal_life_2.jsonl';historyname='game_state/world/mortal_living_world_history.json'
        if source['StoryPath']!=str(old/'game_session'/storyname) or sha(actual[storyname])!=source['StoryAfterSHA256']:return None
        rows=[strict_settings(line) for line in actual[storyname].decode('utf-8-sig').splitlines() if line.strip()]
        if [x.get('turn') for x in rows]!=[41,42,43,44] or rows[-1]!=source['AcceptedStory']:return None
        if rows[-1].get('realm')!='Mortal World' or rows[-1].get('player')!=request.get('playerAction') or not rows[-1].get('narrative'):return None
        if source['AcceptedTurnNumber']!=44 or sha(actual[historyname])!=source['LivingWorldHistorySHA256']:return None
        history=strict_settings(actual[historyname]);entries=history['entries'];receipt=source['TypedReceiptEvidence']
        if len(entries)!=3 or [x.get('turn') for x in entries]!=[42,43,44]:return None
        if any(x.get('sessionId')!=d['SourceSessionId'] for x in entries):return None
        if receipt.get('valid') is not True or receipt.get('publicationAuthority') is not False:return None
        if type(receipt.get('priorCount')) is not int or receipt['priorCount']!=2 or type(receipt.get('currentCount')) is not int or receipt['currentCount']!=3:return None
        for key,value in [('sessionId',request['sessionId']),('requestId',request['requestId']),('turn',44)]:
            if receipt.get(key)!=value or entries[-1].get(key)!=value:return None
        if not re.fullmatch('[0-9A-F]{64}',receipt.get('snapshotToken','')):return None
        for key in ['snapshotToken','declarationFingerprint','receiptFingerprint']:
            if entries[-1].get(key)!=receipt.get(key):return None
            if key!='snapshotToken' and not re.fullmatch('sha256:[0-9a-f]{64}',receipt.get(key,'')):return None
        clock=strict_settings(actual['game_state/world/world_time.json']);schedule=strict_settings(actual['game_state/control/progression_schedule.json'])
        if type(clock.get('currentTimeInMinutes')) is not int or clock['currentTimeInMinutes']!=1440 or entries[-1].get('toMinute')!=1440:return None
        if schedule.get('currentRealm')!='Mortal World' or schedule.get('currentWorldTimeInMinutes')!=1440 or schedule.get('hasAuthoritativeWorldTimeBaseline') is not True:return None
        chat=strict_settings(actual['game_state/history/chat_log.json'])
        if chat.get('sessionId')!=d['SourceSessionId']:return None
        dice=strict_settings(actual['game_state/control/pending_dice_state.json']);ink=strict_settings(actual['game_state/control/pending_ink_actions.json'])
        if dice.get('isFateLocked') is not False or type(dice.get('preGeneratedDices1d20')) is not list or len(dice['preGeneratedDices1d20'])!=20:return None
        if any(type(x) is not int or not 1<=x<=20 for x in dice['preGeneratedDices1d20']):return None
        if type(dice.get('gachaBaseResult')) is not dict or ink!={'pendingActions':[]}:return None
        return 45
    except (OSError,ValueError,KeyError,TypeError,AttributeError):return None

def restored_diagnostic_request_proved(descriptor, request_bytes):
    try:
        request=strict_settings(request_bytes)
        return (descriptor.get('kind')=='restored-accepted-data-diagnostic' and descriptor.get('DiagnosticOnly') is True and
            request.get('sessionId')==descriptor['SourceSessionId'] and type(request.get('turnNumber')) is int and
            request['turnNumber']==descriptor['ExpectedTurn']==45 and isinstance(request.get('requestId'),str) and
            bool(request['requestId']) and request['requestId']!=descriptor['ExcludedRequestId'])
    except (ValueError,KeyError,TypeError):return False

def require_restored_diagnostic_owner(identity,source,new_base,daemon_owner):
    """Observed new authority join only; accepted source is DATA, not previous admission."""
    require_fresh_owner(identity,None)
    old=source['OriginalRunningRecord']['Identity']
    if identity.get('RootKey')!=str(new_base):raise ValueError('Diagnostic owner root mismatch')
    for key in ('GenerationId','RunId'):
        value=identity.get(key)
        if not isinstance(value,str) or not value.strip() or value==old[key]:raise ValueError('Diagnostic owner identity reused or empty')
    old_daemon=daemon_pair_decode(source['DaemonSettlement'],'Final',True)
    if not isinstance(daemon_owner,str) or not daemon_owner.strip() or daemon_owner==old_daemon:raise ValueError('Diagnostic daemon owner reused or empty')


def _load_durable_identity(value):
    """Comparison-only copy of the existing string-enum durable wire identity.

    DEBUG observation identity uses default numeric enum serialization. Do not
    rewrite either captured record or accept arbitrary enum coercions.
    """
    if type(value) is not dict or type(value.get('Backend')) is not str or value['Backend'] not in ('WindowsJob','LinuxSupervisor'):
        raise ValueError('Invalid durable main backend encoding')
    return dict(value,Backend={'WindowsJob':1,'LinuxSupervisor':2}[value['Backend']])


def validated_load_observation(client_output, action_cut, expected, installed_record):
    """Validate captured Load DATA, not authority. Caller owns fresh output/cut and expected tuple.

    B comes only from the one validated retained-connection client observation;
    status, PID and epoch cannot substitute for that observation.
    """
    def require(condition, message):
        if not condition:raise ValueError(message)
    def guid(value):return type(value) is str and re.fullmatch('[0-9a-f]{32}',value) is not None
    def identity(value):
        require(type(value) is dict and set(value)=={'RootKey','RunId','GenerationId','Epoch','Backend','HostInstanceId','BootId'},'Invalid main identity shape')
        require(all(guid(value[k]) for k in ('RunId','GenerationId','HostInstanceId')) and
            type(value['Epoch']) is int and value['Epoch']>0 and type(value['Backend']) is int and value['Backend'] in (1,2) and
            all(type(value[k]) is str and value[k] for k in ('RootKey','BootId')),'Invalid main identity values')
    def terminal(value):
        require(type(value) is dict and set(value)=={'RunId','Backend','Guarantee','RootPid'} and guid(value['RunId']) and
            all(type(value[k]) is str and value[k] for k in ('Backend','Guarantee')) and
            type(value['RootPid']) is int and value['RootPid']>0,'Invalid terminal identity')
    require(type(client_output) is bytes and type(action_cut) is int and 0<=action_cut<=len(client_output),'Invalid client output cut')
    require(type(expected) is dict and set(expected)=={'Nonce','SourceKey','RootKey','ExpectedGeneration',
        'StartupIdentityA','StartupTerminalA'},'Incomplete expected Load tuple')
    require(all(guid(expected[k]) for k in ('Nonce','ExpectedGeneration')) and
        all(type(expected[k]) is str and expected[k] for k in ('SourceKey','RootKey')),'Invalid expected Load tuple')
    identity(_load_durable_identity(expected['StartupIdentityA']));terminal(expected['StartupTerminalA'])
    fresh=client_output[action_cut:]
    marker=b'boe-load-session-completed'
    require(fresh.count(marker)==1,'Missing or duplicate fresh Load observation')
    position=fresh.index(marker)
    start=fresh.rfind(b'{',0,position)
    require(start>=0 and fresh[start:position]==b'{"kind":"','Partial or malformed Load observation prefix')
    end=fresh.find(b'\n',position)
    require(end>=0,'Incomplete Load observation line')
    document=strict_settings(fresh[start:end].decode('utf-8'))
    require(set(document)=={'kind','nonce','observation'} and document['kind']==marker.decode() and
        document['nonce']==expected['Nonce'],'Foreign Load observation')
    observed=document['observation']
    require(type(observed) is dict and set(observed)=={'OperationId','SourceKey','RootKey','ExpectedGeneration','OriginalStop',
        'ReplacementFinish','Committed','RefreshConfirmed','EstablishedGeneration'},'Invalid Load observation shape')
    require(all(observed[k]==expected[k] for k in ('SourceKey','RootKey','ExpectedGeneration')) and
        guid(observed['OperationId']) and guid(observed['EstablishedGeneration']) and observed['Committed'] is True and observed['RefreshConfirmed'] is True,'Load binding or completion mismatch')
    for key,state in (('OriginalStop','Stopped'),('ReplacementFinish','Running')):
        receipt=observed[key]
        require(type(receipt) is dict and set(receipt)=={'Ok','OperationId','State','MainIdentity','TerminalIdentity','Error'} and
            receipt['Ok'] is True and receipt['OperationId']==observed['OperationId'] and receipt['State']==state and
            receipt['Error'] is None,'Load receipt is not exact successful completion')
        identity(receipt['MainIdentity']);terminal(receipt['TerminalIdentity'])
        require(receipt['TerminalIdentity']['RunId']==receipt['MainIdentity']['RunId'],'Load terminal/main mismatch')
    a=observed['OriginalStop']['MainIdentity'];b=observed['ReplacementFinish']['MainIdentity']
    require(a==_load_durable_identity(expected['StartupIdentityA']) and observed['OriginalStop']['TerminalIdentity']==expected['StartupTerminalA'] and
        a['RootKey']==expected['RootKey'] and a['GenerationId']==expected['ExpectedGeneration'],'Original Load owner mismatch')
    require(b['RootKey']==a['RootKey'] and b['GenerationId']==observed['EstablishedGeneration'] and
        b['GenerationId']!=a['GenerationId'] and b['RunId']!=a['RunId'] and b['Epoch']>a['Epoch'] and
        b['Backend']==a['Backend'],'Replacement Load owner mismatch')
    # Post-action metadata is an independent consistency check, never the source
    # of B or of the internally generated operation ID.
    require(type(installed_record) is dict and installed_record.get('Disposition')=='Running' and
        _load_durable_identity(installed_record.get('Identity'))==b,'Installed replacement consistency mismatch')
    return document


def load_phase_owner_join(value, client_output, action_cut, expected):
    """Exact A→B and retained-daemon DATA join, shared by two fixed routes only."""
    observed=validated_load_observation(client_output,action_cut,expected,value['LoadRunningRecord'])['observation']
    a=observed['OriginalStop']['MainIdentity'];b=observed['ReplacementFinish']['MainIdentity']
    if _load_durable_identity(value['StartupIdentityA'])!=a or value['ShutdownIdentityB']!=b:raise ValueError('Load owner/daemon join refused')
    if _load_durable_identity(value['OriginalRunningRecord']['Identity'])!=a or value['OriginalRunningRecord']['Disposition']!='Running':raise ValueError('Load owner/daemon join refused')
    if value['OriginalRunningStatus']['ok'] is not True or value['OriginalRunningStatus']['status']['terminalRunId']!=a['RunId']:raise ValueError('Load owner/daemon join refused')
    # Load replaces main A with B, not the retained root/session daemon.
    if not retained_daemon_load_continuity_proved(value['DaemonSettlement'],value['PostLoadDaemonContinuity']):raise ValueError('Load owner/daemon join refused')
    terminal=observed['ReplacementFinish']['TerminalIdentity']
    if value['ShutdownReceipt']['status']['terminalStop']['identity']!={
        'runId':terminal['RunId'],'backend':terminal['Backend'],'guarantee':terminal['Guarantee'],'rootPid':terminal['RootPid']}:raise ValueError('Load owner/daemon join refused')
    running=value['LoadRunningRecord'];status=value['LoadRunningStatus']
    if _load_durable_identity(running['Identity'])!=b or running['Disposition']!='Running':raise ValueError('Load owner/daemon join refused')
    if status['ok'] is not True or status['status']['terminalRunId']!=b['RunId']:raise ValueError('Load owner/daemon join refused')
    return running,status


def relay_load_phase_cleanup_proved(value, client_output, action_cut, expected):
    """Separate Load-only cleanup join. Never overwrites startup A or adopts B from status."""
    try:
        running,status=load_phase_owner_join(value,client_output,action_cut,expected)
        if any(type(value[k]) is not int or value[k]!=0 for k in ('AcceptedGameTurns','GenuineActionsSent')):return False
        if not local_load_route_proved(value['LocalRouteProof'],value['FinalQueuePins']):return False
        if value['LocalRouteProof']['SaveArchivePath']!=expected['SourceKey']:return False
        if not history_witness_matches_pins(value['LocalRouteProof']['After']['History'],value['FinalWorldPins']):return False
        return relay_owned_cleanup_proved(value,running,status)
    except (KeyError,TypeError,ValueError,UnicodeError):return False


def relay_self_save_load_turn_cleanup_proved(value, client_output, action_cut, expected):
    """Initial setup's own Save, real A→B, one B-bound GM turn and normal B close."""
    try:
        running,status=load_phase_owner_join(value,client_output,action_cut,expected)
        if value['ConsoleRoute']!={'Route':'self-save-load-turn'} or type(value['AcceptedTurnNumber']) is not int or value['AcceptedTurnNumber']!=42:return False
        if value['LoadObservation']!=validated_load_observation(client_output,action_cut,expected,running):return False
        if value['PostLoadDaemonContinuity']['OriginalGuardRawHex']!=value['PostLoadDaemonContinuity']['PostLoadGuardRawHex']:return False
        if any(type(value[k]) is not int or value[k]!=1 for k in ('AcceptedGameTurns','GenuineActionsSent')):return False
        if value['InputQualified'] is not True or value['TurnRunningRecord']!=running or value['TurnRunningStatus']!=status:return False
        require_self_save_turn_status(value,status,True)
        require_self_save_turn_status(value,value['PostLoadPreActionStatus'],True)
        current=status['status'];binding=current['inputBindingId']
        fresh=value['PostLoadPreActionStatus']
        if (value['PostLoadPreActionRecord']!=running or fresh['ok'] is not True or fresh['status']['terminalRunId']!=current['terminalRunId']
            or fresh['status']['inputBindingId']!=binding or fresh['status']['terminalOwnerRetained'] is not True
            or fresh['status']['terminalUncertain'] is not False or fresh['status']['ready'] is not True):return False
        if (type(binding) is not str or not binding or binding==value['OriginalRunningStatus']['status']['inputBindingId']
            or current['terminalOwnerRetained'] is not True or current['terminalUncertain'] is not False or current['ready'] is not True):return False
        delivery=value['OriginalTurnDelivery']
        if (delivery['inputBindingId']!=binding or delivery['disposition']!='submission-observed'
            or delivery['operationKind']!='turn' or delivery['operationRevision']!='live'):return False
        replies=value['RelayResponseEvidence']
        if type(replies) is not list or len(replies)!=1 or replies[0]['Kind']!='turn' or replies[0]['Dispatch']['inputBindingId']!=binding:return False
        proof=value['SelfSaveLoadProof'];before=proof['Before'];pin=proof['Archive']
        if (before['Turn']!=41 or before['Queue']!={} or before!=proof['AfterSave'] or before!=proof['AfterLoad'] or before!=proof['PreActionReadback']
            or any(proof[k] is not True for k in ('ArchiveVerified','RestoreBytesExact','CleanOutcomeBeforeFirstPlayerClear'))):return False
        if (set(pin)!={'Path','Name','SHA256','Mode'} or type(pin['Mode']) is not int or not 0<=pin['Mode']<=0o777 or pin['Path']!=expected['SourceKey'] or Path(pin['Path']).name!=pin['Name']
            or re.fullmatch('[0-9a-f]{64}',pin['SHA256']) is None or pin['SHA256']!=value['LoadArchiveSHA256']
            or proof['FinalArchiveReadback']!=pin or value['FinalConfigSHA256']!=before['ConfigSHA256']):return False
        content=proof['ArchiveContentProof'];manifest_raw=bytes.fromhex(content['ManifestRawHex'])
        # The old self-save proof remains exactly scoped. Only the
        # explicitly pinned new profile adds this prior-story witness.
        prior=before.get('LargePriorStory')
        if prior is not None:
            if (content.get('LargePriorStoryVerified')!=prior or
                value.get('PhasePackage',{}).get('LargePriorStory')!=prior or
                value['FinalWorldPins'].get(PRIOR_STORY_PATH)!=prior['SHA256'] or
                {p for p in value['FinalWorldPins'] if p.startswith('stories/') and p.endswith('.jsonl')}!={PRIOR_STORY_PATH,before['StoryPath']}):return False
        elif 'LargePriorStoryVerified' in content or (value.get('PhasePackage',{}).get('LargePriorStory') is not None):return False
        if (any(content[k] is not True for k in ('ManifestVerified','ConfigBytesExact','RuntimeAbsent'))
            or content['ConfigSHA256']!=before['ConfigSHA256'] or content['ManifestSHA256']!=sha(manifest_raw)
            or type(content['ManifestLength']) is not int or content['ManifestLength']!=len(manifest_raw)
            or type(content['ManifestEntries']) is not int or content['ManifestEntries']<=0):return False
        request=value['ActualRequest'];request_raw=bytes.fromhex(value['ActualRequestRawHex'])
        if (strict_settings(request_raw)!=request or sha(request_raw)!=value['ActualRequestSHA256']
            or request['sessionId']!=value['SeedSessionId'] or type(request['turnNumber']) is not int or request['turnNumber']!=42):return False
        queue=value['SelfSaveQueue']
        if (type(queue) is not list or len(queue)!=1 or queue!=value['FinalSelfSaveQueue'] or queue[0]['Kind']!='turn'
            or queue[0]['QueueId']!=replies[0]['QueueId'] or queue[0]['TurnRequestSHA256']!=sha(request_raw)):return False
        checked_mortal_outcome(value['TypedReceiptEvidence'],request)
        original=bytes.fromhex(before['Files'][before['StoryPath']]);after=bytes.fromhex(value['AcceptedStoryAfterRawHex'])
        if (checked_mortal_story_append(original,after,request)!=value['AcceptedStory']
            or sha(original)!=value['StoryBeforeSHA256'] or sha(after)!=value['StoryAfterSHA256']
            or value['FinalWorldPins'][before['StoryPath']]!=sha(after)
            or not history_witness_matches_pins(value['TypedReceiptEvidence']['historyAfter'],value['FinalWorldPins'])):return False
        closure=value['ClientTerminalClosure'];helper=value['ReceiptHelper']
        if (any(closure[k] is not True for k in ('ChildRestoredConfiguredBaseline','OwnerRestoredOriginal','TerminalNormalClose','EOF'))
            or type(closure['ExitCode']) is not int or closure['ExitCode']!=0
            or any(helper[k] is not True for k in ('Completed','StdoutEOF','StderrEOF'))
            or type(helper['ExitCode']) is not int or helper['ExitCode']!=0):return False
        return relay_owned_cleanup_proved(value,running,status)
    except (KeyError,TypeError,ValueError,UnicodeError):return False


def retained_daemon_load_continuity_proved(settlement, continuity):
    """Live continuity DATA for the same daemon, not final settlement or authority.

    Only original running evidence is available at this boundary. Final Load
    cleanup separately requires the unchanged full daemon settlement predicate.
    """
    from datetime import datetime
    def timestamp(value):
        if type(value) is not str:raise ValueError('Invalid heartbeat')
        parsed=datetime.fromisoformat(value.replace('Z','+00:00'))
        if parsed.tzinfo is None:raise ValueError('Missing heartbeat timezone')
        return parsed
    def process(value):
        return type(value) is dict and set(value)=={'Pid','StartTicks'} and all(type(value[k]) is int and value[k]>0 for k in value)
    def status(prefix,source):return strict_settings(bytes.fromhex(source[prefix+'StatusRawHex']))
    try:
        if continuity['SessionPath']!=settlement['SessionPath']:return False
        owner=daemon_pair_decode(settlement,'Original',False)
        if any(daemon_pair_decode(continuity,prefix,False)!=owner for prefix in ('Original','PostLoad')):return False
        initial=status('Original',settlement);before=status('Original',continuity);after=status('PostLoad',continuity)
        if any(type(x['pid']) is not int or x['pid']<=0 for x in (initial,before,after)):return False
        if not initial['pid']==before['pid']==after['pid']:return False
        if not initial['startedAtUtc']==before['startedAtUtc']==after['startedAtUtc']:return False
        timestamp(initial['startedAtUtc'])
        if not timestamp(after['heartbeatAtUtc'])>max(timestamp(before['heartbeatAtUtc']),timestamp(continuity['LoadActionUtc'])):return False
        for kind in ('Process','Launcher'):
            old=continuity['Original'+kind+'Identity'];new=continuity['PostLoad'+kind+'Identity']
            if not process(old) or not process(new) or old!=new:return False
        if continuity['OriginalProcessIdentity']['Pid']!=initial['pid']:return False
        return continuity['OriginalLauncherPoll'] is None and continuity['PostLoadLauncherPoll'] is None
    except (KeyError,TypeError,ValueError,UnicodeError):return False


def local_load_route_proved(proof, final_queue_pins):
    """Fixed retrieve/save/deposit/Load DATA, with no GM request or accepted turn."""
    def digest(value):return type(value) is str and re.fullmatch('[0-9a-f]{64}',value) is not None
    def pins(value):return type(value) is dict and all(type(k) is str and digest(v) for k,v in value.items())
    try:
        if proof['Route']!='storage-local-proof' or proof['RestoreBytesExact'] is not True:return False
        target=proof['Target']
        if set(target)!={'LocationId','StorageId','ItemId','StorageLabel','StorageName','ItemLabel','ContentsCount'}:return False
        if any(type(target[k]) is not str or not target[k] for k in target if k!='ContentsCount'):return False
        if type(target['ContentsCount']) is not int or target['ContentsCount']<1:return False
        before=proof['Before'];after=proof['After']
        if before!=after or set(before)!={'StorySHA256','History','QueuePins'}:return False
        if not digest(before['StorySHA256']) or not history_witness_valid(before['History']) or not pins(before['QueuePins']) or not pins(final_queue_pins):return False
        if any('request-' in k for k in list(before['QueuePins'])+list(final_queue_pins)):return False
        # Maintained relay_contract.request_close adds these names; execution lock
        # is coordination DATA, never a GM request. All earlier queue bytes persist.
        added=set(final_queue_pins)-set(before['QueuePins'])
        if not {'close-request.json','closed.json'}.issubset(final_queue_pins):return False
        if not added.issubset({'close-request.json','closed.json','.execution.lock'}):return False
        if any(final_queue_pins.get(k)!=v for k,v in before['QueuePins'].items()):return False
        if type(proof['SaveArchivePath']) is not str or not Path(proof['SaveArchivePath']).is_absolute() or not digest(proof['SaveArchiveSHA256']):return False
        stages=proof['Stages']
        if type(stages) is not list or len(stages)!=4:return False
        for stage,name,position in zip(stages,('Retrieve','Save','Deposit','Load'),('inventory','inventory','storage','inventory')):
            if set(stage)!={'Stage','ItemPosition','LocationSHA256','InventorySHA256'} or stage['Stage']!=name or stage['ItemPosition']!=position:return False
            if not all(digest(stage[k]) for k in ('LocationSHA256','InventorySHA256')):return False
        for key in ('LocationSHA256','InventorySHA256'):
            if not stages[0][key]==stages[1][key]==stages[3][key] or stages[2][key]==stages[1][key]:return False
        return True
    except (KeyError,TypeError,ValueError):return False


def optional_history_witness(raw):
    """Exact detached bytes/presence, never a receipt or publication authority."""
    if raw is not None and not isinstance(raw, bytes):raise ValueError('History must be bytes or physical absence')
    return {'present':raw is not None,'sha256':hashlib.sha256(raw).hexdigest() if raw is not None else None}



def history_witness_at(session):
    """Fresh optional history read: only physical absence is optional; IO/JSON validity is not inferred."""
    path=Path(session)/'game_state/world/mortal_living_world_history.json'
    if path.is_symlink():raise ValueError('Linked history is not captured canonical DATA')
    try:raw=path.read_bytes()
    except FileNotFoundError:raw=None
    return optional_history_witness(raw)


def history_witness_valid(value):
    return (isinstance(value,dict) and set(value)=={'present','sha256'} and type(value['present']) is bool
        and ((value['present'] and isinstance(value['sha256'],str) and re.fullmatch('[0-9a-f]{64}',value['sha256']) is not None)
             or (not value['present'] and value['sha256'] is None)))


def history_witness_matches_pins(value,pins):
    """Joins outcome DATA to independently fresh canonical inventory, including absence."""
    path='game_state/world/mortal_living_world_history.json'
    return history_witness_valid(value) and isinstance(pins,dict) and (pins.get(path)==value['sha256'] if value['present'] else path not in pins)


def checked_mortal_outcome(value,request):
    """Strict union of appended receipt and production-checked nonapplicability; no missing-field fallback."""
    common={'valid','publicationAuthority','kind','sessionId','requestId','turn','snapshotToken','priorCount','currentCount','historyBefore','historyAfter'}
    if not isinstance(value,dict) or value.get('valid') is not True or value.get('publicationAuthority') is not False:
        raise ValueError('Typed outcome validation failed')
    kind=value.get('kind');extra={'declarationFingerprint','receiptFingerprint'} if kind=='ReceiptAppended' else {'applicability'} if kind=='NotRequired' else None
    if extra is None or set(value)!=common|extra:raise ValueError('Unknown or mixed typed outcome fields')
    if not isinstance(request,dict) or type(request.get('turnNumber')) is not int or any(type(request.get(k)) is not str or not request[k] for k in ('sessionId','requestId')):raise ValueError('Invalid explicit request')
    if any(value[k]!=request[k] for k in ('sessionId','requestId')) or type(value['turn']) is not int or value['turn']!=request['turnNumber']:
        raise ValueError('Typed outcome belongs to another request')
    if not isinstance(value['snapshotToken'],str) or not re.fullmatch('[0-9A-F]{64}',value['snapshotToken']):raise ValueError('Missing snapshot token')
    prior=value['priorCount'];current=value['currentCount']
    if type(prior) is not int or prior<0 or type(current) is not int or current<0:raise ValueError('Invalid receipt counts')
    before=value['historyBefore'];after=value['historyAfter']
    if not history_witness_valid(before) or not history_witness_valid(after):raise ValueError('Invalid history presence/hash')
    if not before['present'] and prior!=0:raise ValueError('Absent prior history has receipts')
    if kind=='ReceiptAppended':
        if current!=prior+1 or not after['present'] or any(not isinstance(value[k],str) or not re.fullmatch('sha256:[0-9a-f]{64}',value[k]) for k in extra):
            raise ValueError('Expected exactly one new typed receipt')
    else:
        a=value['applicability'];fields={'originalMinute','resultMinute','lastWorldMinute','lastFactionMinute','worldCycleMinutes','factionCycleMinutes'}
        if current!=prior or before!=after or not isinstance(a,dict) or set(a)!=fields or any(type(a[k]) is not int or a[k]<0 for k in fields):
            raise ValueError('Invalid nonapplicable outcome')
        if (a['worldCycleMinutes']<=0 or a['factionCycleMinutes']<=0 or a['resultMinute']<a['originalMinute']
            or a['lastWorldMinute']>a['originalMinute'] or a['lastFactionMinute']>a['originalMinute']
            or a['resultMinute']-a['lastWorldMinute']>=a['worldCycleMinutes'] or a['resultMinute']-a['lastFactionMinute']>=a['factionCycleMinutes']):
            raise ValueError('Nonapplicable outcome claims due/invalid clock')
    return value


def require_native_bootstrap_path_budget(temp_root):
    # NativeLineageOwner currently checks this before constructing a socket,
    # including the inherited-pipe fallback. Mirror, never weaken, that guard.
    count=len((str(Path(temp_root)/('boe-native-'+'0'*32)/'owner')).encode('utf-8'))
    if count>107:raise ValueError(f'Fixture native bootstrap path is {count} UTF-8 bytes; maximum 107. Choose a fresh shorter phase root.')
    return count

# Finite scenario DATA only; resource_owner_authority is recomposed by Save and
# deliberately not byte-compared. This is not a full-state/ownership manifest.
ORDINARY_SAVE_PATHS = (
    'game_state/meta/soul_state.json', 'game_state/core/player_status.json',
    'game_state/world/world_time.json', 'game_state/control/progression_schedule.json',
    'game_state/world/world_map.json', 'game_state/world/location_identity_index.json',
    'game_state/world/current_location.json', 'game_state/inventory/items.json',
    'game_state/inventory/item_identity_index.json', 'game_state/misc/vehicles.json',
    'game_state/npcs/npc_core.json', 'game_state/npcs/npc_journals.json',
    'game_state/npcs/item_journals.json',
)

def ordinary_save_snapshot(session, story, queue, result, *, storage_retrieve=False):
    """One immutable scoped snapshot per boundary; no ownership or permission."""
    session=_restored_plain_path(Path(session),True)
    story=_restored_plain_path(Path(story));story_name=story.relative_to(session).as_posix()
    if not story_name.startswith('stories/') or len(Path(story_name).parts)!=2:
        raise ValueError('Ordinary Save active story path differs')
    if (type(result.get('AcceptedTurnNumber')) is not int or result['AcceptedTurnNumber']<42
        or any(type(result.get(k)) is not int or result[k]!=1 for k in ('AcceptedGameTurns','GenuineActionsSent'))):
        raise ValueError('Ordinary Save requires one accepted actual action')
    for name in ('input/turn_request.json','game_state/control/pending_turn_snapshot.json',
        'game_state/control/pending_turn_snapshot.authority.json','game_state/control/pending_turn_snapshot',
        'ready/turn_complete.json','ready/turn_error.json'):
        path=session/name
        if path.exists() or path.is_symlink():raise ValueError('Pending turn at Save boundary: '+name)
    storage_paths=('game_state/misc/storage_access.json',) if storage_retrieve else ()
    files={name:_restored_plain_path(session/name).read_bytes().hex()
           for name in (*ORDINARY_SAVE_PATHS,*storage_paths,story_name)}
    if sha(bytes.fromhex(files[story_name]))!=result.get('StoryAfterSHA256'):
        raise ValueError('Accepted story changed before Save')
    optional=('game_state/world/mortal_living_world_history.json',)
    if storage_retrieve:optional+=('game_state/world/location_storage_contents.json',)
    for name in optional:
        p=session/name
        files[name]=_restored_plain_path(p).read_bytes().hex() if p.exists() or p.is_symlink() else None
    queue=_restored_plain_path(Path(queue),True);queue_pins={}
    for p in queue.rglob('*'):
        if p.is_symlink():raise ValueError('Linked Save queue entry')
        if p.is_dir():continue
        queue_pins[p.relative_to(queue).as_posix()]=sha(_restored_plain_path(p).read_bytes())
    return {'Turn':result['AcceptedTurnNumber'],'StoryPath':story_name,'Files':files,'Queue':queue_pins,
        'AcceptedGameTurns':result['AcceptedGameTurns'],'GenuineActionsSent':result['GenuineActionsSent']}

def verify_ordinary_save_archive(raw, snapshot, expected_turn):
    """Verify the scoped accepted DATA, not synthesized/control archive contents."""
    import io,zipfile
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        names=archive.namelist();seen=set()
        for name in names:
            path=Path(name)
            if (not name or '\\' in name or path.is_absolute() or '..' in path.parts
                or path.as_posix()!=name or name.casefold() in seen):
                raise ValueError('Aliased or duplicate Save member')
            seen.add(name.casefold())
        if names.count('save_metadata.json')!=1:raise ValueError('Save metadata ambiguous')
        metadata=strict_settings(archive.read('save_metadata.json'))
        if (metadata.get('saveName')!='s' or type(metadata.get('turnNumber')) is not int
            or metadata['turnNumber']!=expected_turn or snapshot['Turn']!=expected_turn):
            raise ValueError('Save turn differs from accepted turn')
        for name,value in snapshot['Files'].items():
            if value is None:
                if name in names:raise ValueError('Save fabricated absent scoped DATA: '+name)
            elif names.count(name)!=1 or archive.read(name)!=bytes.fromhex(value):
                raise ValueError('Save scoped DATA differs: '+name)
    return True

def verify_living_world_autosave(raw, accepted, restored, expected_turn, *, include_news=False):
    """Read-only fixture oracle; caller supplies actual accepted and normal-Load DATA."""
    import io,zipfile
    scoped=('game_state/factions/faction_core.json','game_state/factions/faction_projects.json')
    if include_news:scoped+=('game_state/world/world_events.json',)
    if type(expected_turn) is not int or expected_turn<1:
        raise ValueError('Expected autosave turn or name is invalid')
    if any(path not in accepted or type(accepted[path]) is not bytes for path in scoped):
        raise ValueError('Missing accepted living-world DATA')
    if any(type(restored.get(path)) is not bytes or restored[path]!=accepted[path] for path in scoped):
        raise ValueError('Living-world DATA differs in restored state')
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        rows={}
        for row in archive.infolist():
            rows.setdefault(row.filename.casefold(),[]).append(row)
        def entry(path, limit, defect):
            found=rows.get(path.casefold(),())
            if len(found)!=1 or found[0].filename!=path or not 0<found[0].file_size<=limit:
                raise ValueError('Living-world '+defect+' entry missing, aliased or oversized: '+path)
            return archive.read(found[0])

        metadata=strict_settings(entry('save_metadata.json',65536,'archive'))
        if (type(metadata.get('turnNumber')) is not int or metadata['turnNumber']!=expected_turn
            or metadata.get('saveName')!=f'autosave_turn{expected_turn}'):
            raise ValueError('Living-world autosave turn or name differs')
        manifest=strict_settings(entry('save_manifest.json',1048576,'manifest'))
        if (type(manifest.get('schemaVersion')) is not int or manifest['schemaVersion']!=1
            or manifest.get('algorithm')!='SHA-256' or type(manifest.get('entries')) is not list):
            raise ValueError('Living-world autosave manifest schema differs')
        verified={}
        for path in scoped:
            data=accepted[path]
            if entry(path,len(data),'archive')!=data:
                raise ValueError('Living-world archive DATA differs: '+path)
            digest=sha(data)
            matches=[row for row in manifest['entries']
                     if type(row) is dict and type(row.get('path')) is str and row['path'].casefold()==path.casefold()]
            if (len(matches)!=1 or matches[0]['path']!=path
                or type(matches[0].get('length')) is not int or matches[0]['length']!=len(data)
                or type(matches[0].get('sha256')) is not str or matches[0]['sha256'].lower()!=digest):
                raise ValueError('Living-world autosave manifest differs: '+path)
            verified[path]=digest
    return verified

def ordinary_save_proved(result):
    try:
        p=result['OrdinarySaveProof'];before=p['Before'];after=p['After'];turn=result['AcceptedTurnNumber']
        if (type(turn) is not int or type(p['Turn']) is not int or p['Turn']!=turn or before['Turn']!=turn
            or any(type(result[k]) is not int or result[k]!=1 for k in ('AcceptedGameTurns','GenuineActionsSent'))
            or before!=after or p['ArchiveVerified'] is not True or p['CleanOutcomeBeforeFirstPlayerClear'] is not True):return False
        if not isinstance(p['ArchiveSHA256'],str) or re.fullmatch('[0-9a-f]{64}',p['ArchiveSHA256']) is None:return False
        story_sha=sha(bytes.fromhex(before['Files'][before['StoryPath']]))
        return story_sha==p['StorySHA256']==result['StoryAfterSHA256']
    except (KeyError,TypeError,ValueError):return False

# Cold Load is accepted DATA plus closure, never a retained original owner.
def require_cold_loaded_namespace(base):
    base=_restored_plain_path(Path(base),True);session=_restored_plain_path(base/'game_session',True)
    for path in (base/'.boe_runtime/gm-runs/main.json',session/'game_state/control/gm_bridge_status.json',
        session/'game_state/control/pending_turn_snapshot.json',session/'game_state/control/pending_turn_snapshot.authority.json',
        session/'game_state/control/pending_turn_snapshot',session/'game_state/control/validation_repair_request.json',
        session/'input/turn_request.json',session/'ready/turn_complete.json',session/'ready/turn_error.json'):
        if path.exists() or path.is_symlink():raise ValueError('Cold host has active/pending state: '+str(path))

def cold_loaded_tree(root):
    root=_restored_plain_path(Path(root),True);files={};directories={'.':stat.S_IMODE(root.stat().st_mode)}
    for path in root.rglob('*'):
        mode=path.lstat();name=path.relative_to(root).as_posix()
        if stat.S_ISDIR(mode.st_mode):directories[name]=stat.S_IMODE(mode.st_mode)
        elif stat.S_ISREG(mode.st_mode) and mode.st_nlink==1:files[name]={'sha256':sha(path.read_bytes()),'mode':stat.S_IMODE(mode.st_mode)}
        else:raise ValueError('Linked/special cold host entry')
    return {'Files':files,'Directories':directories}

def require_cold_loaded_owner(identity,expected):
    keys={'RootKey','GenerationId','RunId','Epoch','Backend','HostInstanceId','BootId'}
    if type(identity) is not dict or set(identity)!=keys:raise ValueError('Incomplete fresh owner identity')
    if (identity['RootKey']!=expected['RootKey'] or identity['GenerationId']!=expected['GenerationId']
        or identity['RunId'] in expected['ForbiddenRunIds'] or type(identity['Epoch']) is not int or identity['Epoch']<1
        or identity['Backend']!='LinuxSupervisor'):raise ValueError('Cold host owner differs')
    for key in ('RunId','GenerationId','HostInstanceId'):
        if type(identity[key]) is not str or re.fullmatch('[0-9a-f]{32}',identity[key]) is None:raise ValueError('Malformed owner identifier')
    if type(identity['BootId']) is not str or re.fullmatch('[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}',identity['BootId']) is None:
        raise ValueError('Malformed owner boot identity')

def require_portable_cold_daemon_witness(base, archive_bytes):
    """Require fresh absence; return the authenticated historical owner as DATA only."""
    import io,zipfile
    base=_restored_plain_path(Path(base),True)
    session=_restored_plain_path(base/'game_session',True)
    relative='game_state/control/gm_daemon_status.json'
    status=session/relative
    guard=base/'.boe_runtime/locks/gm-daemon-instance.lock'
    if any(path.exists() or path!=path.resolve() or any(parent.is_symlink() for parent in (path,*path.parents))
        for path in (status,guard)):
        raise ValueError('Cold host has local daemon status or guard evidence')
    with zipfile.ZipFile(io.BytesIO(archive_bytes)) as archive:
        names=archive.namelist()
        if names.count(relative)!=1 or names.count('save_manifest.json')!=1:
            raise ValueError('Historical daemon archive evidence is ambiguous or absent')
        row=archive.getinfo(relative)
        manifest_row=archive.getinfo('save_manifest.json')
        if not 0<row.file_size<=65536 or not 0<manifest_row.file_size<=1048576:
            raise ValueError('Historical daemon status size differs')
        raw=archive.read(row)
        manifest=strict_settings(archive.read(manifest_row))
        matches=[entry for entry in manifest['entries'] if entry['path']==relative]
        if (len(matches)!=1 or type(matches[0]['length']) is not int
            or matches[0]['length']!=len(raw) or type(matches[0]['sha256']) is not str or matches[0]['sha256'].lower()!=sha(raw)):
            raise ValueError('Historical daemon status manifest differs')
    former=strict_settings(raw)
    owner=former.get('daemonGuardOwnerId')
    if type(former.get('daemonGuardVersion')) is not int or former['daemonGuardVersion']!=1 or not isinstance(owner,str) or re.fullmatch('[0-9a-f]{32}',owner) is None:
        raise ValueError('Historical daemon owner DATA missing')
    return owner

def require_cold_loaded_host(descriptor,out,*,previous,route,current_max):
    """Authenticate closed cold/rebind evidence and current DATA. Does not acquire
    authority, prepare packages, copy state, start a process or update settings.
    The caller separately verifies actual runtime/helper/terminal packages.
    """
    if (descriptor.get('Kind')!='cold-loaded-save43-fresh-host' or previous is not None or route!='ordinary-save'
        or type(current_max) is not int or current_max!=43 or descriptor.get('ExpectedCurrentTurn')!=43 or descriptor.get('ExpectedTurn')!=44):
        raise ValueError('Not the closed cold Save43 fresh-host route')
    base=_restored_plain_path(Path(descriptor['BasePath']),True);root=base.parent;out=_restored_plain_path(Path(out),True)
    if base!=root/'play' or out!=root/'recovered-live' or str(out)!=descriptor['PhasePath']:
        raise ValueError('Cold phase/root differs')
    temp=Path(descriptor['TemporaryRoot'])
    if temp!=root/'rt' or temp!=temp.resolve() or Path(descriptor['RuntimeRoot'])!=root/'host-runtime':raise ValueError('Cold private paths differ')
    require_native_bootstrap_path_budget(temp)
    require_cold_loaded_namespace(base);session=base/'game_session';config=session/'config.json'
    def pinned(value):
        raw=_restored_plain_path(Path(value['Path'])).read_bytes()
        if sha(raw)!=value['SHA256']:raise ValueError('Cold evidence pin differs')
        return raw
    cold=strict_settings(pinned(descriptor['ColdOutcome']));rebound=strict_settings(pinned(descriptor['RebindOutcome']))
    old_config=pinned(descriptor['OriginalConfig'])
    if cold.get('OriginalWrapperExit')!=0 or cold.get('ProbeSuccess') is not True or rebound.get('WrapperExit')!=0:
        raise ValueError('Cold/rebind operation not successful')
    if rebound.get('ColdOutcomeSHA256')!=descriptor['ColdOutcome']['SHA256']:raise ValueError('Rebind not bound to this cold Load')
    for path,digest in cold['Artifacts'].items():
        raw=old_config if path==str(config) else _restored_plain_path(Path(path)).read_bytes()
        if sha(raw)!=digest:raise ValueError('Cold artifact changed: '+path)
    for path,digest in rebound['Artifacts'].items():
        if sha(_restored_plain_path(Path(path)).read_bytes())!=digest:raise ValueError('Rebind artifact changed: '+path)
    # Reuse the actual cold route's strict driver/child/sidecar closure predicate.
    import importlib.util
    source=Path(__file__).resolve().parents[3]/'specs/1515-mortal-transport-storage/manual-mm21/run-cold-load.py'
    spec=importlib.util.spec_from_file_location('cold_host_closure',source);module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)
    guardian=strict_settings((root/'guardian.json').read_bytes());probe=strict_settings((root/'probe/result.json').read_bytes())
    if not module.cold_run_succeeded(int((root/'exit.txt').read_text()),guardian,probe):raise ValueError('Cold closure not proven')
    if cold_loaded_tree(base)!=descriptor['PlayRows'] or cold_loaded_tree(root/'runtime')!=descriptor['ColdRuntimeRows']:
        raise ValueError('Cold retained inventory changed')
    relay=cold_loaded_tree(out/'relay');expected=descriptor['RelayRows']
    if relay['Files']!={name.removeprefix('relay/'):value for name,value in expected['Files'].items()} or relay['Directories']!={'.':0o700}:
        raise ValueError('Rebound relay changed')
    queue=_restored_plain_path(out/'queue',True)
    if any(queue.iterdir()) or stat.S_IMODE(queue.stat().st_mode)!=0o700:raise ValueError('Cold queue not private and empty')
    story=session/'stories/mortal_life_2.jsonl';entries=[strict_settings(line) for line in story.read_text(encoding='utf-8-sig').splitlines() if line.strip()]
    if [row.get('turn') for row in entries]!=[41,42,43]:raise ValueError('Cold accepted story differs')
    all_turns=[row['turn'] for p in (session/'stories').glob('*.jsonl') for row in map(strict_settings,p.read_text(encoding='utf-8-sig').splitlines()) if row]
    if max(all_turns)!=43:raise ValueError('Cold current maximum differs')
    chat=strict_settings((session/'game_state/history/chat_log.json').read_bytes())
    if chat.get('sessionId')!=descriptor['SessionId']:raise ValueError('Cold session differs')
    proof=strict_settings((root/'probe/loaded-proof.json').read_bytes())
    name=descriptor['ArchiveName']
    if Path(name).name!=name or proof['ArchiveName']!=name or proof['ArchiveSHA256']!=descriptor['ArchiveSHA256']:raise ValueError('Cold archive differs')
    archive=_restored_plain_path(session/'saves/manual_saves'/name).read_bytes()
    if sha(archive)!=descriptor['ArchiveSHA256']:raise ValueError('Cold archive digest differs')
    files={p:_restored_plain_path(session/p).read_bytes().hex() for p in (*ORDINARY_SAVE_PATHS,'stories/mortal_life_2.jsonl')}
    history=session/'game_state/world/mortal_living_world_history.json'
    files['game_state/world/mortal_living_world_history.json']=history.read_bytes().hex() if history.exists() else None
    verify_ordinary_save_archive(archive,{'Turn':43,'Files':files},43)
    if {p:sha(bytes.fromhex(v)) for p,v in files.items() if v is not None}!=proof['ScopedSHA256']:raise ValueError('Cold scoped proof differs')
    config_bytes=config.read_bytes();settings=strict_settings(config_bytes)
    quote=lambda value:"'"+str(value).replace("'","''")+"'"
    command="& '/usr/bin/python3' "+quote(out/'relay/relay_cli.py')+' --session '+quote(session)+' --queue '+quote(queue)+' --model dots-finish-relay'
    if settings.get('GmCliLaunchCommand')!=command or settings.get('GmBridgeShellWorkingDirectory')!=str(session):raise ValueError('Cold operational command differs')
    if re.fullmatch('og-[0-9a-f]{12}',settings.get('GmBridgePipeNameOverride','')) is None:raise ValueError('Cold pipe differs')
    generation=strict_settings((base/'.boe_runtime/session-generation/current.json').read_bytes())['GenerationId']
    forbidden=[]
    if type(descriptor.get('SourceOwnerEvidence')) is not list or len(descriptor['SourceOwnerEvidence'])!=2:raise ValueError('Pinned source owners required')
    for evidence in descriptor['SourceOwnerEvidence']:
        old=strict_settings(pinned(evidence))['OriginalRunningRecord']['Identity']
        if old['RootKey']==str(base) or old['GenerationId']==generation or re.fullmatch('[0-9a-f]{32}',old['RunId']) is None:raise ValueError('Not distinct source owner DATA')
        forbidden.append(old['RunId'])
    if len(set(forbidden))!=2:raise ValueError('Ambiguous source owner DATA')
    historical_owner=require_portable_cold_daemon_witness(base,archive)
    return {'ForbiddenRunIds':forbidden,'ArchivedDaemonOwnerId':historical_owner,'ExpectedTurn':44,'SessionId':descriptor['SessionId'],'BasePath':str(base),'RuntimeRoot':descriptor['RuntimeRoot'],
        'TemporaryRoot':str(temp),'ConfigBytes':config_bytes,'Command':command,'Pipe':settings['GmBridgePipeNameOverride'],'GenerationId':generation}


def require_route_load_nonce(route, profile, environment):
    """Opt-in observation only. Default routes cannot accidentally enable active Load."""
    nonce=environment.get('BOE_TEST_LOAD_OBSERVATION_NONCE')
    if route not in ('storage-local-proof','self-save-load-turn'):
        if 'BOE_TEST_LOAD_OBSERVATION_NONCE' in environment or 'LoadObservationNonce' in profile:
            raise ValueError('Unexpected active Load observation nonce')
        return None
    if type(nonce) is not str or re.fullmatch('[0-9a-f]{32}',nonce) is None:
        raise ValueError('Local Load requires a fresh prepared diagnostic nonce')
    if route=='self-save-load-turn' and (profile.get('LoadObservationNonce')!=nonce or profile.get('GMDecisionDeferred') is not True):
        raise ValueError('Self-Save Load nonce/GM decision differs from pinned launch profile')
    return nonce


def require_self_save_initial(session, previous, restored, cold, expected_turn):
    """New setup41 only, no predecessor, restored/cold host or pre-existing ZIP menu."""
    session=_restored_plain_path(Path(session),True)
    if previous is not None or restored is not False or cold is not False or type(expected_turn) is not int or expected_turn!=42:
        raise ValueError('Self-Save route requires fresh initial setup41')
    if any(p for folder in ('manual_saves','autosaves','checkpoint_saves') for p in (session/'saves'/folder).glob('*.zip')):
        raise ValueError('Self-Save route refuses pre-existing ZIP choices')


def self_save_archive_pin(session, archive, raw, *, final=False):
    """Fresh exact sole ZIP readback; never selects by friendly name or latest file."""
    session=_restored_plain_path(Path(session),True);archive=_restored_plain_path(Path(archive))
    if archive.parent!=session/'saves/manual_saves' or type(raw) is not bytes:
        raise ValueError('Self-Save archive path differs')
    folders=('manual_saves',) if final else ('manual_saves','autosaves','checkpoint_saves')
    files=[p for folder in folders for p in (session/'saves'/folder).glob('*.zip')]
    if files!=[archive] or archive.read_bytes()!=raw:raise ValueError('Self-Save exact manual ZIP/menu changed')
    return {'Path':str(archive),'Name':archive.name,'SHA256':sha(raw),'Mode':stat.S_IMODE(archive.stat().st_mode)}


def self_save_load_snapshot(session, story, queue, large_prior=None):
    """Actual initial scoped DATA, never a fabricated accepted-turn result/authority."""
    session=_restored_plain_path(Path(session),True);story=_restored_plain_path(Path(story));queue=_restored_plain_path(Path(queue),True)
    actual_stories=list((session/'stories').glob('*.jsonl'))
    if story!=session/'stories/mortal_life_2.jsonl':
        raise ValueError('Self-Save initial story inventory differs')
    if large_prior is None:
        if actual_stories!=[story]:raise ValueError('Self-Save initial story inventory differs')
    elif set(actual_stories)!={story,session/PRIOR_STORY_PATH}:
        raise ValueError('Large-prior Self-Save story inventory differs')
    raw=story.read_bytes();rows=[strict_settings(line) for line in raw.decode('utf-8-sig').splitlines() if line.strip()]
    if len(rows)!=1 or type(rows[0].get('turn')) is not int or rows[0]['turn']!=41:
        raise ValueError('Self-Save requires only setup41, not accepted gameplay')
    for relative in ('input/turn_request.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json',
        'game_state/control/pending_turn_snapshot','game_state/control/validation_repair_request.json','ready/turn_complete.json','ready/turn_error.json'):
        path=session/relative
        if path.exists() or path.is_symlink():raise ValueError('Pending self-Save boundary: '+relative)
    if any(queue.iterdir()):raise ValueError('Self-Save/Load must precede every GM request')
    files={}
    for relative in ORDINARY_SAVE_PATHS:
        path=session/relative
        files[relative]=_restored_plain_path(path).read_bytes().hex() if path.exists() or path.is_symlink() else None
    history='game_state/world/mortal_living_world_history.json';path=session/history
    files[history]=_restored_plain_path(path).read_bytes().hex() if path.exists() or path.is_symlink() else None
    story_name=story.relative_to(session).as_posix();files[story_name]=raw.hex()
    config=_restored_plain_path(session/'config.json').read_bytes()
    snapshot={'Turn':41,'StoryPath':story_name,'Files':files,'Queue':{},'ConfigSHA256':sha(config),'ConfigRawHex':config.hex()}
    if large_prior is not None:
        snapshot['LargePriorStory']=prior_fixture_readback(session,large_prior)
    return snapshot


def self_save_runtime_root(base):
    """Only the new route's independently packaged sibling survives exact Load replacement."""
    base=_restored_plain_path(Path(base),True);session=_restored_plain_path(base/'game_session',True)
    nested=session/'_runtime'
    if nested.exists() or nested.is_symlink():raise ValueError('Self-Save active Load refuses canonical _runtime')
    return _restored_plain_path(base.parent/'package',True)


def verify_self_save_archive(raw, snapshot):
    """Detached own-archive check reusing scoped ZIP checks plus its full integrity manifest."""
    import io,zipfile
    verify_ordinary_save_archive(raw,snapshot,41)
    config=bytes.fromhex(snapshot['ConfigRawHex'])
    if sha(config)!=snapshot['ConfigSHA256']:raise ValueError('Self-Save config snapshot differs')
    with zipfile.ZipFile(io.BytesIO(raw)) as archive:
        names=archive.namelist()
        control='game_state/control/'
        host_nodes=('_runtime','.boe_runtime',control+'gm_daemon_status.json',control+'gm_bridge_status.json',
                    control+'pending_turn_snapshot',control+'pending_turn_snapshot.json',
                    control+'pending_turn_snapshot.authority.json')
        if any(name.casefold()==node or name.casefold().startswith(node+'/') for name in names for node in host_nodes):
            raise ValueError('Own Save must not contain runtime payload')
        if names.count('save_manifest.json')!=1 or names.count('config.json')!=1 or archive.read('config.json')!=config:
            raise ValueError('Own Save manifest/config absent or changed')
        manifest_raw=archive.read('save_manifest.json');manifest=strict_settings(manifest_raw)
        if (set(manifest)!={'schemaVersion','algorithm','entries'} or type(manifest['schemaVersion']) is not int
            or manifest['schemaVersion']!=1 or manifest['algorithm']!='SHA-256' or type(manifest['entries']) is not list):
            raise ValueError('Own Save full manifest schema differs')
        seen=set()
        for row in manifest['entries']:
            if type(row) is not dict or set(row)!={'path','length','sha256'}:raise ValueError('Own Save manifest entry differs')
            path=row['path']
            if (type(path) is not str or path=='save_manifest.json' or path.casefold() in seen or names.count(path)!=1
                or type(row['length']) is not int or row['length']<0 or type(row['sha256']) is not str
                or re.fullmatch('[0-9a-fA-F]{64}',row['sha256']) is None):raise ValueError('Own Save manifest path/value differs')
            seen.add(path.casefold())
            digest=hashlib.sha256();length=0
            # Read every full member through ZIP EOF/CRC without building
            # a full expanded byte array. The scoped small DATA equality
            # above and full original manifest authority are unchanged.
            with archive.open(path) as payload:
                while True:
                    block=payload.read(256*1024)
                    if not block:break
                    length+=len(block);digest.update(block)
            if length!=row['length'] or digest.hexdigest()!=row['sha256'].lower():raise ValueError('Own Save payload length/hash differs')
            if snapshot.get('LargePriorStory') is not None and path==PRIOR_STORY_PATH:
                prior=snapshot['LargePriorStory']
                if length!=prior['Length'] or digest.hexdigest()!=prior['SHA256']:
                    raise ValueError('Own Save large prior story differs from independent fixture witness')
        if seen!={name.casefold() for name in names if name!='save_manifest.json'}:
            raise ValueError('Own Save manifest coverage differs')
        if snapshot.get('LargePriorStory') is not None and PRIOR_STORY_PATH not in names:
            raise ValueError('Own Save large prior story absent')
    proof={'ManifestVerified':True,'ConfigBytesExact':True,'RuntimeAbsent':True,'ConfigSHA256':sha(config),
        'ManifestRawHex':manifest_raw.hex(),'ManifestLength':len(manifest_raw),'ManifestSHA256':sha(manifest_raw),'ManifestEntries':len(seen)}
    if snapshot.get('LargePriorStory') is not None:proof['LargePriorStoryVerified']=dict(snapshot['LargePriorStory'])
    return proof


def require_self_save_launch(out, seed_path, seed_raw, action_raw, receipt_helper, profile, previous, optimized):
    """Independent binding of the closed initial route before operational side effects."""
    out=_restored_plain_path(Path(out),True);root=out.parent
    if (out.name!='p01' or Path(seed_path)!=root/'seed-manifest.json' or Path(receipt_helper)!=root/'receipt-helper/BookOfEternityClient.TestSupport.dll'
        or previous is not None or type(optimized) is not int or optimized!=0):raise ValueError('Self-Save initial phase/helper/optimization differs')
    if (profile.get('Route')!='self-save-load-turn' or type(profile.get('ExpectedTurn')) is not int or profile['ExpectedTurn']!=42
        or profile.get('PreviousResult','missing') is not None or profile.get('PreviousSHA256','missing') is not None
        or profile.get('SeedSHA256')!=sha(seed_raw) or profile.get('ActionSHA256')!=sha(action_raw)):
        raise ValueError('Self-Save launch profile does not bind this seed/action')
    seed=strict_settings(seed_raw)
    if seed.get('kind')!='seeded-live-mortal' or seed.get('basePath')!=str(root/'play'):
        raise ValueError('Self-Save seed is not this fresh initial root')
    if 'LargePriorStory' in profile:
        package=strict_settings(_restored_plain_path(out/'relay-phase-package.json').read_bytes())
        if (package.get('LargePriorStory')!=profile['LargePriorStory'] or
            package.get('StreamedEvidenceModuleSHA256')!=sha(Path(__file__).with_name('streamed_live_evidence.py').read_bytes())):
            raise ValueError('Large prior story fixture or evidence module not bound')
        return prior_fixture_readback(root/'play/game_session',profile['LargePriorStory'],parse=True)


def require_self_save_turn_status(value, status, require_ready=False):
    """Fresh B main, full terminal tuple and nonempty input binding before any dispatch."""
    expected=value['LoadObservation']['observation']['ReplacementFinish'];terminal=expected['TerminalIdentity']
    current=status.get('status');wanted=value['TurnRunningStatus']['status']
    if (status.get('ok') is not True or type(current) is not dict or current.get('terminalRunId')!=expected['MainIdentity']['RunId']
        or type(current.get('inputBindingId')) is not str or not current['inputBindingId']
        or current['inputBindingId']!=wanted.get('inputBindingId') or current['inputBindingId']==value['OriginalRunningStatus']['status'].get('inputBindingId')
        or type(current.get('backend')) is not str or current['backend']!=terminal['Backend']
        or type(current.get('terminalGuarantee')) is not str or current['terminalGuarantee']!=terminal['Guarantee']
        or type(current.get('shellPid')) is not int or current['shellPid']!=terminal['RootPid']
        or current.get('terminalUncertain') is not False or current.get('terminalOwnerRetained') is not True
        or (require_ready and current.get('ready') is not True)):
        raise ValueError('Fresh self-Save B terminal/input tuple differs')
    delivery=current.get('promptDelivery')
    if delivery is not None and (type(delivery) is not dict or delivery.get('inputBindingId')!=current['inputBindingId']):
        raise ValueError('Self-Save B status carries foreign dispatch binding')


def checked_mortal_story_append(before,after,request):
    if not after.startswith(before):raise ValueError('Prior story bytes changed')
    rows=[json.loads(row) for row in after[len(before):].decode('utf-8-sig').splitlines() if row.strip()]
    if len(rows)!=1:raise ValueError('Expected exactly one appended story row')
    row=rows[0]
    if row.get('turn')!=request['turnNumber'] or row.get('realm')!='Mortal World' or row.get('player')!=request['playerAction'] or not row.get('narrative','').strip():
        raise ValueError('Story does not match actual request')
    if 'requestId' in row and row['requestId']!=request['requestId']:raise ValueError('Conflicting optional story identity')
    return row


def require_self_save_queue(queue, request_bytes, *, complete=False, closed=False):
    """Exactly one original turn queue, never a repair program or extra directory."""
    queue=_restored_plain_path(Path(queue),True);request=strict_settings(request_bytes)
    identity={key:request[key] for key in ('sessionId','requestId','turnNumber')}
    directories=[];allowed={'.execution.lock'}|({'close-request.json','closed.json'} if closed else set())
    for path in queue.iterdir():
        if path.is_symlink():raise ValueError('Linked self-Save queue entry')
        if path.is_dir():
            if re.fullmatch('request-[1-9][0-9]*-[0-9a-f]{32}',path.name) is None:raise ValueError('Unexpected self-Save queue directory')
            directories.append(_restored_plain_path(path,True))
        elif path.name not in allowed:raise ValueError('Unexpected self-Save queue file')
        else:_restored_plain_path(path)
    if len(directories)>1 or (complete and len(directories)!=1):raise ValueError('Self-Save route requires exactly one turn request, no repair')
    rows=[]
    for path in directories:
        metadata=path/'request.json'
        if not metadata.exists() and not metadata.is_symlink():
            if complete:raise ValueError('Self-Save turn metadata incomplete')
            continue
        value=strict_settings(_restored_plain_path(metadata).read_bytes())
        if value.get('Kind')!='turn' or value.get('TurnIdentity')!=identity or value.get('TurnRequestSHA256')!=sha(request_bytes):
            raise ValueError('Self-Save queue is repair/foreign turn')
        rows.append({'QueueId':path.name,'Kind':'turn','TurnRequestSHA256':sha(request_bytes)})
    return rows
