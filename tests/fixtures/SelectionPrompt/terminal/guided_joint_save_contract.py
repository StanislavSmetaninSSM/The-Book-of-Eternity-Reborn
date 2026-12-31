"""Finite guided joint Save/Load proof admission, read-only DATA."""
import base64, binascii, hashlib, json, pathlib, re, stat

DURABLE = ('game_state/player/wounds.json',
 'game_state/npcs/npc_wounds.json',
 'game_state/wounds/wound_identity_index.json',
 'game_state/wounds/wound_history.json',
 'game_state/wounds/wound_opportunity_receipts.json',
 'game_state/wounds/mortal_qte_decision_publication.json',
 'game_state/player/effects.json',
 'game_state/effects/effect_identity_index.json',
 'game_state/resources/resource_definitions.json',
 'game_state/resources/resource_state.json',
 'game_state/resources/resource_history.json',
 'game_state/player/player_status.json',
 'game_state/core/player_status.json',
 'game_state/meta/soul_state.json',
 'game_state/history/qte_history.json',
 'game_state/control/progression_schedule.json',
 'game_state/npcs/npc_core.json',
 'game_state/npcs/npc_journals.json',
 'game_state/npcs/item_journals.json',
 'game_state/inventory/items.json',
 'game_state/inventory/item_identity_index.json',
 'game_state/world/world_map.json',
 'game_state/world/current_location.json',
 'game_state/world/location_identity_index.json',
 'game_state/world/world_time.json',
 'game_state/misc/storage_access.json',
 'stories/mortal_life_2.jsonl')
OWNER = 'game_state/resources/resource_owner_authority.json'
ABSENT = ('game_state/misc/vehicles.json',
 'game_state/world/mortal_living_world_history.json',
 'input/turn_request.json',
 'ready/turn_complete.json',
 'ready/turn_error.json',
 'game_state/control/pending_turn_snapshot.json',
 'game_state/control/pending_turn_snapshot.authority.json',
 'game_state/control/pending_turn_snapshot',
 'game_state/control/validation_repair_request.json')
SCOPE = (*DURABLE, OWNER)
SAVE_STAGE = 'complete exact clean Save outcome'

def sha(data):
    return hashlib.sha256(data).hexdigest()

def ordinary(path):
    path=pathlib.Path(path)
    if any(p.is_symlink() for p in (path,*path.parents)) or not stat.S_ISREG(path.lstat().st_mode):
        raise ValueError('Nonordinary proof file: '+str(path))
    return path.read_bytes()

def checked_json(path, expected):
    data=ordinary(path)
    if not digest(expected) or sha(data)!=expected:
        raise ValueError('Pinned proof digest mismatch')
    return json.loads(data)

def digest(value):
    return type(value) is str and re.fullmatch('[0-9a-f]{64}',value) is not None

def integer(value, expected):
    return type(value) is int and value==expected

def owner_semantic_digest(data):
    value=json.loads(data)
    return sha(json.dumps(value,ensure_ascii=False,sort_keys=True,separators=(',',':'),allow_nan=False).encode())

def selected_review_path(accepted, actual, reviewer):
    # Original explicitly toggled selection stays admissible unchanged. The
    # distinct cancelled-successor route must prove its own retained selection,
    # retired/new original identities and consumed fresh independent review.
    if reviewer.get('Before') is False and reviewer.get('After') is True and reviewer.get('ActualToggle') is True:
        return True
    if (set(reviewer)!={'Before','After','ActualToggle','RetainedPriorSelectedChoice'} or
        reviewer.get('Before') is not True or reviewer.get('After') is not True or
        reviewer.get('ActualToggle') is not False or reviewer.get('RetainedPriorSelectedChoice') is not True):
        return False
    budget=accepted.get('DiagnosticBudget'); successor=accepted.get('CancelledSuccessorAdmission')
    story=accepted.get('AcceptedStory'); stopped=accepted.get('StoppedRecord')
    if not all(type(v) is dict for v in (budget,successor,story,stopped)) or budget.get('Profile')!='guided-joint-after-held-cancel':
        return False
    retired=successor.get('RetiredOriginal'); receipt=successor.get('ReviewReceipt'); identity=stopped.get('Identity')
    if not all(type(v) is dict for v in (retired,receipt,identity)):
        return False
    current=actual.get('requestId'); previous=retired.get('requestId'); session=actual.get('sessionId'); generation=identity.get('GenerationId')
    if not all(type(v) is str and v.strip() for v in (current,previous,session,generation,receipt.get('RequestId'))):
        return False
    return (current!=previous and retired.get('sessionId')==session and integer(retired.get('turnNumber'),43)
        and digest(successor.get('RetiredRequestSHA256')) and digest(successor.get('PriorCancellationProbeSHA256'))
        and successor.get('CurrentGenerationId')==generation and successor.get('NewRequestId')==current
        and digest(successor.get('NewRequestSHA256')) and successor['NewRequestSHA256']==accepted.get('ActualRequestSHA256')
        and story.get('requestId')==current and story.get('sessionGeneration')==generation and integer(story.get('turn'),43)
        and re.fullmatch('[0-9a-f]{32}',receipt['RequestId']) is not None
        and receipt.get('Verdict')=='pass' and integer(receipt.get('ReviewedDocumentCount'),40)
        and digest(receipt.get('PacketDigest')) and digest(receipt.get('VerdictSHA256')))

def accepted_scope(accepted):
    if accepted.get('Success') is not True or not integer(accepted.get('AcceptedGameTurns'),1) or not integer(accepted.get('GenuineActionsSent'),1) or not integer(accepted.get('AcceptedTurnNumber'),43) or accepted.get('RelayExecutionClosed') is not True or accepted.get('LogicalLifecycleVerified') is not True or not integer(accepted.get('ShutdownAttempts'),1):
        raise ValueError('Exact accepted guided turn43 required')
    capture=accepted.get('GuidedFinalRequestCapture',{})
    actual=accepted.get('ActualRequest',{})
    treatment=actual.get('mortalTreatment',{})
    selection=treatment.get('selection',{})
    reviewer=accepted.get('ReviewerChoice',{})
    if accepted.get('TestAuthoredJointPredecessor') is not True or accepted.get('ConsoleRoute')!={'Route':'birth'} or capture.get('CurrentPhysicalAndOriginalWitnessesMatched') is not True or capture.get('OriginalDeliveryMatched') is not True or not digest(capture.get('FinalRequestSHA256')) or capture['FinalRequestSHA256']!=accepted.get('ActualRequestSHA256') or not integer(actual.get('turnNumber'),43) or treatment.get('kind')!='mortal_guided_treatment_input' or selection.get('treatmentMode')!='guaranteed' or type(actual.get('woundOpportunities')) is not list or len(actual['woundOpportunities'])!=1 or not selected_review_path(accepted,actual,reviewer):
        raise ValueError('Exact guided joint request/actual reviewer path required')
    terminals=accepted['Terminals']
    if set(terminals)!={'client','bridge','daemon'} or any(not integer(t.get('ExitCode'),0) or t.get('EOF') is not True or t.get('TermiosRestored') is not True for t in terminals.values()):
        raise ValueError('Original clean terminals not established')
    stopped=accepted['StoppedRecord']
    if stopped['Disposition']!='Stopped' or stopped['StopEvidence']['Kind']!='OwnedScopeEmpty' or stopped['StopEvidence']['Identity']!=stopped['Identity']:
        raise ValueError('Original stopped Main not established')
    pins={n:accepted['FinalWorldPins'][n] for n in SCOPE}
    if not all(digest(d) for d in pins.values()):
        raise ValueError('Accepted scope digest absent')
    return pins

def verify_client(accepted,client):
    client=pathlib.Path(client)
    if client.name!='BookOfEternityClient.dll' or client.parent.name!='BookOfEternityClient':
        raise ValueError('Wrong client package path')
    pins=accepted['RuntimePins']
    if pins!=accepted['PhasePackage']['RuntimePins']:
        raise ValueError('Runtime package pin mismatch')
    prefix='BookOfEternityClient/'
    expected={k:v for k,v in pins.items() if k.startswith(prefix)}
    if prefix+client.name not in expected or not expected:
        raise ValueError('Client package pin absent')
    actual=set()
    for entry in client.parent.rglob('*'):
        mode=entry.lstat().st_mode
        if stat.S_ISREG(mode):actual.add(entry.relative_to(client.parent.parent).as_posix())
        elif not stat.S_ISDIR(mode):raise ValueError('Unexpected linked/special client runtime entry')
    if actual!=set(expected):raise ValueError('Exact client runtime inventory mismatch')
    for name,d in expected.items():
        rel=pathlib.PurePosixPath(name)
        if rel.is_absolute() or '..' in rel.parts or not digest(d) or sha(ordinary(client.parent.parent/name))!=d:
            raise ValueError('Exact client runtime source mismatch: '+name)
    return len(expected)

def check_guardian(guardian,normal):
    if guardian.get('echild') is not True or not integer(guardian.get('driverExitCode'),0 if normal else 1) or not integer(guardian.get('emergencySignals'),0) or not integer(guardian.get('failures'),0) or guardian.get('deadline') is not False:
        raise ValueError('Save guardian result mismatch')

def normal_close(result):
    return result.get('Success') is True and result.get('Failure') is None and result.get('CleanupFailures')==[] and all(result.get(k) is True for k in ('EOF','ChildRestoredConfiguredBaseline','OwnerRestoredOriginal','TerminalNormalClose','NoScriptedInput')) and all(integer(result.get(k),0) for k in ('ChildExitCode','TerminalExitCode')) and result.get('GameplayInputSent') is False

def validate_proof(proof,accepted,result,guardian,accepted_digest,result_digest):
    if proof.get('NoGameAction') is not True or proof.get('MainStopped') is not True or proof.get('PriorSaveUiSuccess') is not True or proof.get('AcceptedProbeSHA256')!=accepted_digest or proof.get('SaveDriverResultSHA256')!=result_digest or not digest(accepted_digest) or not digest(result_digest):
        raise ValueError('Prior proof provenance mismatch')
    if proof.get('ProtectedSHA256')!=accepted_scope(accepted) or type(proof.get('Absent')) is not list or len(proof['Absent'])!=len(ABSENT) or set(proof['Absent'])!=set(ABSENT):
        raise ValueError('Exact finite guided scope required')
    try:
        owner_raw=base64.b64decode(proof['OwnerOriginalBase64'],validate=True)
    except (KeyError,TypeError,binascii.Error,ValueError) as e:
        raise ValueError('Original owner bytes missing/malformed') from e
    if sha(owner_raw)!=proof['ProtectedSHA256'][OWNER] or owner_semantic_digest(owner_raw)!=proof.get('OwnerSemanticSHA256'):
        raise ValueError('Original owner semantic witness mismatch')
    if not digest(proof.get('ArchiveSHA256')) or not digest(proof.get('OwnerSemanticSHA256')) or type(proof.get('ArchiveBytes')) is not int or proof['ArchiveBytes']<=0 or type(proof.get('ArchiveName')) is not str or re.fullmatch(r's_[0-9]{8}_[0-9]{6}\.zip',proof['ArchiveName']) is None or not integer(proof['Metadata'].get('turnNumber'),43) or proof['Metadata'].get('saveName')!='s':
        raise ValueError('Wrong ordinary Save metadata or archive identity')
    if result.get('GameplayInputSent') is not False or result.get('NoScriptedInput') is not True or result.get('Stages',[]).count(SAVE_STAGE)!=1:
        raise ValueError('Exact prior Save success observation required')
    inputs=[i.get('kind') for i in result.get('Inputs',[]) if i.get('kind','').startswith('route-key:')]
    prefix=['route-key:Continue','route-key:local options command','route-key:Options select Save','route-key:Save Enter','route-key:fresh unique Save name','route-key:empty optional Save description']
    if inputs[:len(prefix)]!=prefix or inputs.count(prefix[-1])!=1:
        raise ValueError('Unexpected Save input sequence')
    if proof.get('SaveNormalClose') is True and proof.get('DetachedArchiveReadback') is False:
        suffix=['route-key:acknowledge actual Save result','route-key:local options command','route-key:Options select main exit','route-key:Options Enter','route-key:main select Exit','route-key:main Exit Enter']
        if not normal_close(result) or 'actual player prompt after Save' not in result['Stages'] or inputs!=prefix+suffix:
            raise ValueError('Normal Save closure not proved')
    elif proof.get('SaveNormalClose') is False and proof.get('DetachedArchiveReadback') is True:
        # Exact known harness-owned failure before acknowledgement; not a general failed-Save bypass.
        if result.get('Success') is not False or result.get('Failure')!="TypeError('list indices must be integers or slices, not str')" or proof.get('SaveDriverFailure')!=result['Failure'] or result.get('CleanupFailures')!=[] or result.get('Stages',[])[-1]!=SAVE_STAGE or inputs!=prefix:
            raise ValueError('Detached proof not the admitted pre-ack harness failure')
    else:
        raise ValueError('Explicit Save closure provenance required')
    check_guardian(guardian,proof['SaveNormalClose'])
    return proof
