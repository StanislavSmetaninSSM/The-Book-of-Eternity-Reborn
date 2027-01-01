"""Actual driver AST DATA only: never imports or starts the live driver."""
import ast,pathlib,sys,unittest,tempfile,json,hashlib,os,stat,types,copy
from unittest.mock import patch
import relay_phase_evidence as evidence
sys.path.insert(0,str(pathlib.Path(__file__).resolve().parents[1]/'SelectionPrompt'))
source=pathlib.Path(__file__).with_name('live-mortal-phase.py').read_text()
tree=ast.parse(source)
node=next(n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name=='clean_save_player_interval')
namespace={};exec(compile(ast.Module(body=[node],type_ignores=[]),'<actual-driver-function>','exec'),namespace)
clean=namespace['clean_save_player_interval']
class Fences(unittest.TestCase):
    def test_joint_hold_review_receipt_requires_current_exact_nonpass(self):
        owner={'RunId':'1'*32,'Generation':'2'*32,'Session':'s','Request':'r','Turn':43,'Attempt':1}
        packet={'schemaVersion':1,'session':'s','generation':'2'*32,'request':'r','turn':43,'attempt':1,
                'documents':[{'id':'joint.presence','role':'candidate','path':'audit://joint-projected/presence',
                              'text':'{"scope":"joint-projected-common-publication"}'},
                             {'id':'narrative','role':'narrative','path':'output/narrative_response.json','text':'{}'}]}
        wire=lambda value:json.dumps(value,separators=(',',':')).encode()
        raw=wire(packet); digest=evidence.sha(raw); exchange='3'*32
        request={'RequestId':exchange,'PacketDigest':digest,'Owner':owner}
        verdict={'schemaVersion':1,'packetDigest':digest,'verdict':'uncertain',
                 'reviewedDocuments':['joint.presence','narrative'],'findings':[{'assessment':'uncertain'}]}
        def inputs(v=verdict,**changes):
            verdict_raw=wire(v); join={'RequestId':exchange,'PacketDigest':digest,'VerdictSHA256':evidence.sha(verdict_raw)}
            args={'request':request,'packet_bytes':raw,'verdict_bytes':verdict_raw,
                  'reply':{'Role':'reviewer','Adapter':'independent',**join},'received':join,'expected_owner':owner}
            return {**args,**changes}
        self.assertEqual(evidence.joint_review_refusal_received(**inputs())['Verdict'],'uncertain')
        self.assertEqual(evidence.joint_review_refusal_received(**inputs({**verdict,'verdict':'fail','findings':[{'assessment':'contradicted'}]}))['Verdict'],'fail')
        positive={**verdict,'verdict':'pass','findings':[{'assessment':'supported'}]}
        self.assertEqual(evidence.joint_review_acceptance_received(**inputs(positive))['Verdict'],'pass')
        for bad_pass in (inputs(),inputs({**positive,'findings':[]}),inputs({**positive,'findings':[{'assessment':'uncertain'}]}),
                         inputs({**positive,'reviewedDocuments':['narrative']}),inputs(positive,received=None)):
            with self.assertRaises(ValueError):evidence.joint_review_acceptance_received(**bad_pass)
        bad=[inputs({**verdict,'verdict':'pass'}),inputs({**verdict,'reviewedDocuments':['narrative']}),inputs({**verdict,'findings':[]}),
             inputs({**verdict,'reviewedDocuments':['narrative','narrative']}),
             inputs({**verdict,'packetDigest':'0'*64}), inputs(received=None),
             inputs(packet_bytes=raw+b' '),inputs(expected_owner={**owner,'Generation':'4'*32}),
             inputs(request={**request,'Owner':{**owner,'Attempt':2}}),
             inputs(reply={**inputs()['reply'],'VerdictSHA256':'0'*64}),
             inputs(received={**inputs()['received'],'RequestId':'4'*32})]
        for wrong in bad:
            with self.subTest(wrong=wrong):
                with self.assertRaises(ValueError):evidence.joint_review_refusal_received(**wrong)

    def test_joint_hold_current_source_fence_refuses_drift(self):
        import base64
        wire=lambda x:json.dumps(x,separators=(',',':')).encode()
        identity={'sessionId':'s','requestId':'r','turnNumber':43};gen='2'*32;token='A'*64
        inputs={'kind':'mortal_guided_treatment_input','inputFingerprint':'sha256:'+'1'*64,
                'heldRequestPath':'game_state/control/pending_wound_resolutions.json'}
        request=wire({**identity,'mortalTreatment':inputs})
        paths=('game_state/player/wounds.json','game_state/npcs/npc_wounds.json','game_state/npcs/npc_core.json',
               'game_state/resources/resource_state.json','game_state/resources/resource_history.json','game_state/wounds/wound_history.json',
               'game_state/history/qte_history.json','game_state/world/world_time.json','game_state/world/current_location.json',
               'game_state/misc/storage_access.json','game_state/control/pending_mortal_wound_occurrences.json','game_state/control/progression_schedule.json')
        source={k:wire({'fixture':k}) for k in paths}; story=b'\xef\xbb\xbfprior story\n'
        manifest=wire({**identity,'manifestPayloadHash':token,'snapshotFileHashes':{k:evidence.sha(v).upper() for k,v in source.items()},
                       'clientOwnedValidationHashes':{'stories/mortal_life_2.jsonl':evidence.sha(story[3:]).upper()}})
        authority=b'original authority';guided={'kind':'guided_treatment_hold','inputFingerprint':inputs['inputFingerprint'],
              'operationKey':'op','attemptId':'attempt','requestFingerprint':'sha256:'+'4'*64}
        before={'schemaVersion':1,'sessionId':'s','requestId':'r','snapshotToken':token,'repairPackets':[],
                 'repairReceipts':[],'guidedTreatmentRequest':guided};held=wire(before)
        checkpoint={**identity,'sessionGeneration':gen,'snapshotToken':token,'guidedInputFingerprint':inputs['inputFingerprint'],
                    'originalManifestHash':evidence.sha(manifest).upper(),'originalAuthorityHash':evidence.sha(authority).upper(),
                    'guidedHoldHash':evidence.sha(held).upper(),'guidedHoldBase64':base64.b64encode(held).decode(),
                    'fingerprint':'sha256:'+'5'*64,**{k:guided[k] for k in ('operationKey','attemptId','requestFingerprint')}}
        interface={'state':'Published','reviewRequired':True,'issues':[], 'binding':{**identity,'sessionGeneration':gen,'snapshotToken':token,
                    'realm':'mortal_world','checkpointFingerprint':checkpoint['fingerprint'],
                    **{k:guided[k] for k in ('operationKey','attemptId','requestFingerprint')}}}
        current={**before,'jointRepairCheckpoint':checkpoint,'jointInterfacePublication':interface}
        args=dict(request_bytes=request,current_request=request,manifest_bytes=manifest,current_manifest=manifest,authority_bytes=authority,
                  current_authority=authority,held_bytes=held,current_pending=wire(current),source_bytes=source,story_path='stories/mortal_life_2.jsonl',
                  story_before=story,story_after=story,generation=gen)
        self.assertEqual(evidence.joint_hold_source_readback(**args)['ProtectedSourceCount'],12)
        for delta in ({'current_request':request+b' '},{'current_manifest':manifest+b' '},{'current_authority':authority+b' '},
                      {'story_after':story+b'new'},{'story_after':story[3:]},{'held_bytes':held+b' '},{'generation':'3'*32},
                      {'source_bytes':{**source,paths[1]:b'drift'}},{'source_bytes':{k:v for k,v in source.items() if k!=paths[0]}},
                      {'current_pending':wire({**current,'jointInterfacePublication':{**interface,'reviewRequired':False}})},
                      {'current_pending':wire({**current,'jointRepairCheckpoint':{**checkpoint,'originalAuthorityHash':'0'*64}})},
                      {'current_pending':wire({**current,'repairReceipts':[{}]})}):
            with self.subTest(delta=delta):
                with self.assertRaises(ValueError):evidence.joint_hold_source_readback(**{**args,**delta})

    def test_guided_joint_refusal_profile_and_fresh_warning(self):
        seed={'kind':'linux-test-authored-qte-predecessor','setupTurn':42,'acceptedGmTurn':False}
        profile={'ReviewerChoice':True,'ExpectedTurn':43,'DiagnosticBudgetProfile':'guided-joint-selected-refusal'}
        route={'Route':'birth'}
        self.assertEqual(evidence.mortal_live_budget(profile,seed,route,None),(960,900,920,900))
        for changed in ({**profile,'ReviewerChoice':False},{**profile,'ExpectedTurn':42}):
            with self.assertRaises(ValueError):evidence.mortal_live_budget(changed,seed,route,None)
        with self.assertRaises(ValueError):evidence.mortal_live_budget(profile,seed,route,None,browser_actual=True)
        warning='Совместное исправление смертного хода заблокировано. Текущее состояние оставлено без дальнейшего \nотката; требуется безопасное восстановление.'
        self.assertTrue(evidence.joint_hold_menu_warning(warning))
        self.assertFalse(evidence.joint_hold_menu_warning(warning+warning))
        self.assertFalse(evidence.joint_hold_menu_warning('Главное меню'))
        self.assertFalse(evidence.joint_hold_menu_warning(warning.replace('без дальнейшего','после')))

    def test_held_reentry_profile_refuses_ordinary_or_unverified_prior(self):
        seed={'kind':'linux-test-authored-qte-predecessor','setupTurn':42,'acceptedGmTurn':False}
        profile={'ReviewerChoice':True,'ExpectedTurn':43,'DiagnosticBudgetProfile':'guided-joint-held-reentry'}
        route={'Route':'birth'};prior={'JointHoldCleanupVerified':True}
        self.assertEqual(evidence.mortal_live_budget(profile,seed,route,prior),(960,900,920,900))
        for invalid in (None,{}, {'JointHoldCleanupVerified':False},{'JointHoldCleanupVerified':1}):
            with self.assertRaises(ValueError):evidence.mortal_live_budget(profile,seed,route,invalid)
        with self.assertRaises(ValueError):evidence.mortal_live_budget({**profile,'ReviewerChoice':False},seed,route,prior)
        with self.assertRaises(ValueError):evidence.mortal_live_budget(profile,seed,route,prior,browser_actual=True)
        # A fake prior summary by itself never gets past the actual owner gate.
        raw=json.dumps(prior).encode();g=b'{}'
        with self.assertRaises(ValueError):evidence.require_joint_hold_predecessor({**profile,'PriorProbeSHA256':evidence.sha(raw),'PriorGuardianSHA256':evidence.sha(g)},seed,raw,g,{},42,pathlib.Path('/unused'),pathlib.Path('/unused'))

    def test_held_cancel_exact_data_plan_and_retirement(self):
        import base64
        wire=lambda x:json.dumps(x,separators=(',',':')).encode()
        state='game_state/player/wounds.json'; backup=state+'.rollback.123'
        snap='game_state/control/pending_turn_snapshot/'+state
        pending='game_state/control/pending_wound_resolutions.json'
        request='input/turn_request.json'; ready='ready/turn_complete.json'
        manifest='game_state/control/pending_turn_snapshot.json'
        authority='game_state/control/pending_turn_snapshot.authority.json'
        history='stories/mortal_life_2.jsonl'; chat='game_state/history/chat_log.json'
        digest=evidence.sha(b'original'); changed=evidence.sha(b'candidate')
        identity={'sessionId':'s','requestId':'r','turnNumber':43,'manifestPayloadHash':'A'*64}
        daemon=evidence._HELD_CANCEL_DAEMON; daemon_backup=daemon+'.rollback.123';daemon_snap=evidence._HELD_CANCEL_SNAPSHOT+daemon
        payload={**identity,'files':{state:snap,daemon:daemon_snap},'snapshotFileHashes':{state:digest.upper(),daemon:digest.upper()},
                 'snapshotHashMode':'bytes','rollbackHashMode':'bytes','rollbackBackups':{state:backup,daemon:daemon_backup},
                 'rollbackBackupHashes':{state:digest.upper(),daemon:digest.upper()},'rollbackBaselineFiles':[state,daemon],
                 'clientOwnedValidationHashes':{history:digest,chat:digest}}
        raw=wire(payload); envelope=wire({'formatVersion':4,'integrityAlgorithm':'SHA256-PAYLOAD-JSON',
                'payloadJsonBase64':base64.b64encode(raw).decode(),'payloadSha256':evidence.sha(raw).upper()})
        mb=wire({k:v for k,v in payload.items() if k not in ('snapshotHashMode','rollbackHashMode','rollbackBackupHashes')})
        pins={state:changed,backup:digest,snap:digest,pending:changed,request:changed,ready:changed,
              daemon:changed,daemon_backup:digest,daemon_snap:digest,
              history:digest,chat:digest,manifest:evidence.sha(mb),authority:evidence.sha(envelope)}
        prior={'FinalWorldPins':pins,'ActualRequest':{k:identity[k] for k in ('sessionId','requestId','turnNumber')},
               'JointHoldClosingSourceReadback':{'OriginalManifestSHA256':evidence.sha(mb),'OriginalAuthoritySHA256':evidence.sha(envelope)}}
        plan=evidence.held_cancellation_readback_plan(mb,envelope,prior)
        restored={state:digest,history:digest,chat:digest,daemon:changed}
        self.assertEqual(evidence.held_cancellation_readback(plan,restored)['RestoredBaselineCount'],1)
        for bad in ({**restored,state:changed},{**restored,history:changed},{**restored,backup:digest},
                    {**restored,daemon_backup:digest},{**restored,daemon_snap:digest},{**restored,request:changed},{**restored,pending:changed},{**restored,'game_state/player/foreign.json':digest}):
            with self.subTest(bad=bad):
                with self.assertRaises(ValueError):evidence.held_cancellation_readback(plan,bad)
        for bad in ({**prior,'FinalWorldPins':{**pins,backup:changed}},{**prior,'FinalWorldPins':{**pins,daemon_backup:changed}},
                    {**prior,'ActualRequest':{**prior['ActualRequest'],'requestId':'foreign'}}):
            with self.assertRaises(ValueError):evidence.held_cancellation_readback_plan(mb,envelope,bad)
        with self.assertRaises(ValueError):evidence.held_cancellation_readback_plan(mb,envelope+b' ',prior)

    def test_held_cancel_daemon_requires_fresh_same_runtime_owner_not_old_rollback(self):
        wire=lambda x:json.dumps(x,separators=(',',':')).encode()
        session='/test/session';owner='1'*32
        def pair(owner,pid=42,errors=0,turns=0,heartbeat=1,guard_owner=None):
            status=wire(dict(status='running',pid=pid,sessionPath=session,daemonGuardVersion=1,
                             daemonGuardOwnerId=owner,terminalSettled=False,turnCount=turns,errorCount=errors,heartbeat=heartbeat))
            guard=wire(dict(version=1,sessionPath=session,ownerId=owner if guard_owner is None else guard_owner,settled=False))
            return {'SessionPath':session,'OriginalStatusRawHex':status.hex(),'OriginalStatusSHA256':evidence.sha(status),
                    'OriginalGuardRawHex':guard.hex(),'OriginalGuardSHA256':evidence.sha(guard)}
        start=pair(owner)
        fresh=pair(owner,heartbeat=2)
        self.assertEqual(evidence.held_cancellation_current_daemon(start,fresh)['OwnerId'],owner)
        for mismatch in (pair('2'*32),pair(owner,pid=43),pair(owner,errors=1),pair(owner,turns=1),pair('2'*32,guard_owner=owner)):
            with self.assertRaises(ValueError):evidence.held_cancellation_current_daemon(start,mismatch)

    def test_held_cancel_profile_requires_exact_selected_stopped_predecessor(self):
        seed={'kind':'linux-test-authored-qte-predecessor','setupTurn':42,'acceptedGmTurn':False}
        profile={'ReviewerChoice':True,'ExpectedTurn':43,'DiagnosticBudgetProfile':'guided-joint-held-cancel'}
        route={'Route':'birth'};prior={'JointHoldCleanupVerified':True}
        self.assertEqual(evidence.mortal_live_budget(profile,seed,route,prior),(960,900,920,900))
        for bad in (None,{}, {'JointHoldCleanupVerified':False},{'JointHoldCleanupVerified':1}):
            with self.assertRaises(ValueError):evidence.mortal_live_budget(profile,seed,route,bad)
        with self.assertRaises(ValueError):evidence.mortal_live_budget(profile,seed,route,prior,browser_actual=True)

    def test_cancelled_successor_profile_never_admits_failed_or_ordinary_phase(self):
        seed={'kind':'linux-test-authored-qte-predecessor','setupTurn':42,'acceptedGmTurn':False}
        profile={'ReviewerChoice':True,'ExpectedTurn':43,'DiagnosticBudgetProfile':'guided-joint-after-held-cancel'}
        route={'Route':'birth'};prior={'JointHeldCancellationVerified':True}
        self.assertEqual(evidence.mortal_live_budget(profile,seed,route,prior),(1140,1080,1100,1080))
        for wrong in (None,{}, {'JointHeldCancellationVerified':False},{'JointHeldCancellationVerified':1},{'Success':True}):
            with self.assertRaises(ValueError):evidence.mortal_live_budget(profile,seed,route,wrong)
        for wrong in ({**profile,'ExpectedTurn':42},{**profile,'ReviewerChoice':False}):
            with self.assertRaises(ValueError):evidence.mortal_live_budget(wrong,seed,route,prior)
        with self.assertRaises(ValueError):evidence.mortal_live_budget(profile,seed,route,prior,browser_actual=True)

    def test_cancelled_successor_verifies_exact_retired_original_and_never_replays_request(self):
        wire=lambda x:json.dumps(x,separators=(',',':')).encode()
        state='game_state/player/wounds.json'; story='stories/mortal_life_2.jsonl'
        pins={state:evidence.sha(b'world'),story:evidence.sha(b'history')}
        plan={'Baseline':{state:pins[state]},'Histories':{story:pins[story]},
              'Retired':['input/turn_request.json'],'UiAllowed':None}
        raw=wire({'sessionId':'s','requestId':'old','turnNumber':43})
        plan_raw=wire(plan);owner='1'*32;session='/test/session'
        status=wire(dict(status='running',pid=42,sessionPath=session,daemonGuardVersion=1,
                         daemonGuardOwnerId=owner,terminalSettled=False,turnCount=0,errorCount=0))
        guard=wire(dict(version=1,sessionPath=session,ownerId=owner,settled=False))
        pair={'SessionPath':session,'OriginalStatusRawHex':status.hex(),'OriginalStatusSHA256':evidence.sha(status),
              'OriginalGuardRawHex':guard.hex(),'OriginalGuardSHA256':evidence.sha(guard)}
        current=evidence.held_cancellation_current_daemon(pair,pair)
        previous={'Success':False,'JointHeldCancellationVerified':True,'AcceptedGameTurns':0,'GenuineActionsSent':0,
                  'DiagnosticBudget':{'Profile':'guided-joint-held-cancel'},'SeedSessionId':'s',
                  'StoppedRecord':{'Identity':{'GenerationId':'g'}},'FinalWorldPins':pins,'DaemonSettlement':pair,
                  'JointHeldCancellationProof':{**evidence.held_cancellation_readback(plan,pins),
                    'RetainedOriginalSHA256':evidence.sha(raw),'RetainedOriginalRequestId':'old','GenerationId':'g',
                    'RollbackPlanSHA256':evidence.sha(plan_raw),'CurrentDaemon':current,'CurrentDaemonRaw':pair,
                    'Notice':'Ход отменён. Состояние перед этим ходом восстановлено.'},
                  'JointHeldCancellationClosingProof':evidence.held_cancellation_readback(plan,pins,after_owner_shutdown=True)}
        old=evidence.cancelled_successor_original(previous,plan_raw,raw)
        self.assertEqual(old,{'sessionId':'s','requestId':'old','turnNumber':43})
        good={'sessionId':'s','requestId':'new','turnNumber':43}
        evidence.require_cancelled_successor_new_request(old,good)
        for bad in ({**good,'requestId':'old'},{**good,'requestId':''},{**good,'sessionId':'foreign'},{**good,'turnNumber':44}):
            with self.assertRaises(ValueError):evidence.require_cancelled_successor_new_request(old,bad)
        for bad in ({**previous,'JointHeldCancellationVerified':False},{**previous,'GenuineActionsSent':1},
                    {**previous,'FinalWorldPins':{**pins,'input/turn_request.json':evidence.sha(raw)}},
                    {**previous,'JointHeldCancellationProof':{**previous['JointHeldCancellationProof'],'RetainedOriginalRequestId':'foreign'}},
                    {**previous,'JointHeldCancellationClosingProof':{}}):
            with self.assertRaises(ValueError):evidence.cancelled_successor_original(bad,plan_raw,raw)
        for wrong_plan,wrong_raw in ((plan_raw+b' ',raw),(plan_raw,raw+b' ')):
            with self.assertRaises(ValueError):evidence.cancelled_successor_original(previous,wrong_plan,wrong_raw)

    def test_held_continue_retains_prior_enabled_reviewer_without_options_save(self):
        prior={'JointHoldCleanupVerified':True,'ReviewerChoice':{'After':True}}
        value=evidence.retained_selected_reviewer_for_held_continue(prior,{'mortalIndependentReviewerEnabled':True})
        self.assertTrue(value['RetainedPriorSelectedChoice']);self.assertFalse(value['ActualToggle'])
        for config in ({},{'mortalIndependentReviewerEnabled':False},{'mortalIndependentReviewerEnabled':1},
                       {'MortalIndependentReviewerEnabled':True,'mortalIndependentReviewerEnabled':True}):
            with self.assertRaises(ValueError):evidence.retained_selected_reviewer_for_held_continue(prior,config)
        with self.assertRaises(ValueError):evidence.retained_selected_reviewer_for_held_continue({'JointHoldCleanupVerified':True}, {'mortalIndependentReviewerEnabled':True})

    def test_guided_selected_review_diagnostic_budget_is_explicit_and_scoped(self):
        seed={'kind':'linux-test-authored-qte-predecessor','setupTurn':42,'acceptedGmTurn':False}
        profile={'ReviewerChoice':True,'ExpectedTurn':43}
        route={'Route':'birth'}
        self.assertEqual(evidence.mortal_live_budget(profile,seed,route,None),(720,660,680,600))
        selected={**profile,'DiagnosticBudgetProfile':'guided-joint-selected-review'}
        self.assertEqual(evidence.mortal_live_budget(selected,seed,route,None),(960,900,920,900))
        for p,s,r,v in (
            ({**selected,'ReviewerChoice':False},seed,route,None),
            ({**selected,'ExpectedTurn':42},seed,route,None),
            ({**selected,'DiagnosticBudgetProfile':'unknown'},seed,route,None),
            ({**selected,'DiagnosticBudgetProfile':None},seed,route,None),
            (selected,{**seed,'kind':'seeded-live-mortal'},route,None),
            (selected,{**seed,'setupTurn':41},route,None),
            (selected,{**seed,'acceptedGmTurn':True},route,None),
            (selected,seed,{'Route':'ordinary-save'},None),
            (selected,seed,route,{}),
        ):
            with self.subTest(profile=p,seed=s,route=r,previous=v):
                with self.assertRaises(ValueError): evidence.mortal_live_budget(p,s,r,v)
    def test_guided_selected_completion_budget_is_distinct_from_reference_and_scoped(self):
        seed={'kind':'linux-test-authored-qte-predecessor','setupTurn':42,'acceptedGmTurn':False}
        profile={'ReviewerChoice':True,'ExpectedTurn':43}
        route={'Route':'birth'}
        completion={**profile,'DiagnosticBudgetProfile':'guided-joint-selected-completion'}
        self.assertEqual(evidence.mortal_live_budget(profile,seed,route,None),(720,660,680,600))
        self.assertEqual(evidence.mortal_live_budget({**profile,'DiagnosticBudgetProfile':'guided-joint-selected-review'},seed,route,None),(960,900,920,900))
        self.assertEqual(evidence.mortal_live_budget(completion,seed,route,None),(1140,1080,1100,1080))
        for p,s,r,v in (
            ({**completion,'ReviewerChoice':False},seed,route,None),
            ({**completion,'ReviewerChoice':1},seed,route,None),
            ({**completion,'ExpectedTurn':42},seed,route,None),
            ({**completion,'ExpectedTurn':43.0},seed,route,None),
            ({**completion,'DiagnosticBudgetProfile':True},seed,route,None),
            ({**completion,'DiagnosticBudgetProfile':'unknown'},seed,route,None),
            ({**completion,'JointPostPublicationDiagnostic':'reviewer-off'},seed,route,None),
            (completion,{**seed,'kind':'seeded-live-mortal'},route,None),
            (completion,{**seed,'setupTurn':41},route,None),
            (completion,{**seed,'acceptedGmTurn':True},route,None),
            (completion,seed,{'Route':'ordinary-save'},None),
            (completion,seed,route,{}),
        ):
            with self.subTest(profile=p,seed=s,route=r,previous=v):
                with self.assertRaises(ValueError): evidence.mortal_live_budget(p,s,r,v)
        with patch.object(evidence.sys,'flags',types.SimpleNamespace(optimize=1)):
            with self.assertRaises(ValueError): evidence.mortal_live_budget(completion,seed,route,None)
    def test_fresh_selected_browser_repair_budget_is_explicit_and_scoped(self):
        seed={'kind':'seeded-live-mortal','setupTurn':41,'acceptedGmTurn':False}
        profile={'ReviewerChoice':True,'ExpectedTurn':42}
        route={'Route':'birth'}
        selected={**profile,'DiagnosticBudgetProfile':'selected-browser-repair-completion'}
        self.assertEqual(evidence.mortal_live_budget(profile,seed,route,None),(720,660,680,600))
        self.assertEqual(evidence.mortal_live_budget(selected,seed,route,None,browser_actual=True),
                         (960,900,920,900))
        for p,s,r,v,b in (
            (selected,seed,route,None,False),
            (selected,seed,route,None,1),
            ({**selected,'ReviewerChoice':False},seed,route,None,True),
            ({**selected,'ReviewerChoice':1},seed,route,None,True),
            ({**selected,'ExpectedTurn':43},seed,route,None,True),
            ({**selected,'ExpectedTurn':42.0},seed,route,None,True),
            ({**selected,'JointPostPublicationDiagnostic':'reviewer-off'},seed,route,None,True),
            (selected,{**seed,'kind':'linux-test-authored-qte-predecessor'},route,None,True),
            (selected,{**seed,'setupTurn':42},route,None,True),
            (selected,{**seed,'setupTurn':41.0},route,None,True),
            (selected,{**seed,'acceptedGmTurn':True},route,None,True),
            (selected,seed,{'Route':'ordinary-save'},None,True),
            (selected,seed,route,{},True),
        ):
            with self.subTest(profile=p,seed=s,route=r,previous=v,browser=b):
                with self.assertRaises(ValueError):
                    evidence.mortal_live_budget(p,s,r,v,browser_actual=b)
        with patch.object(evidence.sys,'flags',types.SimpleNamespace(optimize=1)):
            with self.assertRaises(ValueError):
                evidence.mortal_live_budget(selected,seed,route,None,browser_actual=True)
    def test_joint_reviewer_off_diagnostic_is_distinct_and_strictly_scoped(self):
        seed={'kind':'linux-test-authored-qte-predecessor','setupTurn':42,'acceptedGmTurn':False}
        route={'Route':'birth'}
        flag='JointPostPublicationDiagnostic'
        profile={'ReviewerChoice':False,'ExpectedTurn':43,flag:'reviewer-off'}
        self.assertTrue(evidence.joint_postpublication_diagnostic_profile(profile,seed,route,None))
        self.assertEqual(evidence.mortal_live_budget(profile,seed,route,None),(720,660,680,600))
        self.assertFalse(evidence.joint_postpublication_diagnostic_profile({'ReviewerChoice':False,'ExpectedTurn':43},seed,route,None))
        self.assertFalse(evidence.joint_postpublication_diagnostic_profile({'ReviewerChoice':True,'ExpectedTurn':43},seed,route,None))
        for p,s,r,v in (
            ({**profile, 'ReviewerChoice':True},seed,route,None),
            ({**profile, 'ReviewerChoice':0},seed,route,None),
            ({**profile, 'ExpectedTurn':42},seed,route,None),
            ({**profile, flag:True},seed,route,None),
            ({**profile, flag:'unknown'},seed,route,None),
            ({**profile, 'DiagnosticBudgetProfile':'guided-joint-selected-review'},seed,route,None),
            (profile,{**seed,'kind':'seeded-live-mortal'},route,None),
            (profile,{**seed,'setupTurn':41},route,None),
            (profile,{**seed,'acceptedGmTurn':True},route,None),
            (profile,seed,{'Route':'ordinary-save'},None),
            (profile,seed,route,{}),
        ):
            with self.subTest(profile=p,seed=s,route=r,previous=v):
                with self.assertRaises(ValueError): evidence.joint_postpublication_diagnostic_profile(p,s,r,v)
    def test_exact_success_before_actual_clear(self):
        self.assertTrue(clean('✅ Игра сохранена\r\n'.encode()+b'\x1b[2J\x1b[Hplayer'))
    def test_warning_before_clear_even_when_final_cells_clean(self):
        for warning in ('Требуется служебная проверка хранилища сохранений.','unknown outcome','Требуется\x1b[1m служебная проверка'):
            self.assertFalse(clean(('✅ Игра сохранена\r\n'+warning+'\r\n').encode()+b'\x1b[2Jplayer'))
    def test_missing_success_or_clear_refuses(self):
        for raw in (b'\x1b[2Jplayer','✅ Игра сохранена\r\n'.encode(),b'unknown\x1b[2J'):
            self.assertFalse(clean(raw))
    def test_no_unconditional_client_control_c(self):
        terminal=next(n for n in tree.body if isinstance(n,ast.ClassDef) and n.name=='Terminal')
        send=next(n for n in terminal.body if isinstance(n,ast.FunctionDef) and n.name=='send')
        self.assertEqual(send.args.kwonlyargs[0].arg,'cleanup')
        self.assertIs(send.args.kw_defaults[0].value,False)
        for n in ast.walk(tree):
            if isinstance(n,ast.Call) and isinstance(n.func,ast.Attribute) and isinstance(n.func.value,ast.Name) and n.func.value.id=='client' and n.func.attr=='send':
                self.assertGreaterEqual(len(n.args),3)
                if isinstance(n.args[0],ast.Constant):self.assertNotEqual(n.args[0].value,b'\x03')
    def test_actual_constructor_rolls_back_each_owned_acquisition(self):
        terminal=next(n for n in tree.body if isinstance(n,ast.ClassDef) and n.name=='Terminal')
        init=next(n for n in terminal.body if isinstance(n,ast.FunctionDef) and n.name=='__init__')
        for stage in ('ioctl','baseline','preflight','sidecar','popen','evidence','journal','abort-proof'):
            events=[];primary=ValueError('injected '+stage);peers=[]
            def step(name,value=None):
                events.append(name)
                if stage==name or (stage=='abort-proof' and name=='journal'):raise primary
                return value
            attrs=[0,0,0,3,0,0,[]]
            child=types.SimpleNamespace(pid=123,stdout=None,poll=lambda:None,
                terminate=lambda:events.append('terminate'),wait=lambda **kw:events.append('wait'),kill=lambda:events.append('kill'))
            def abort():
                events.append('abort')
                if stage=='journal':raise RuntimeError('injected cleanup failure')
                return {'Joined':stage!='abort-proof','EOF':True,'Errors':['unjoined'] if stage=='abort-proof' else []}
            console=types.SimpleNamespace(abort=abort)
            fakeos=types.SimpleNamespace(set_blocking=lambda *a:None,close=lambda fd:events.append(('close',fd)))
            class Path:
                def __truediv__(self,other):return self
                def mkdir(self,**kw):pass
                def __str__(self):return 'inert-path'
            root,base,out,trace,marker,trace_profile,trace_env=self.trace_case()
            ns=dict(phase_evidence=evidence,base=base,trace_profile=trace_profile,pty=types.SimpleNamespace(openpty=lambda:(10,11)),fcntl=types.SimpleNamespace(ioctl=lambda *a:step('ioctl')),
                termios=types.SimpleNamespace(TIOCSWINSZ=1,TCSANOW=2,ECHO=1,ECHONL=2,
                    tcgetattr=lambda fd:step('baseline',attrs if 'configured' not in events else [0,0,0,0,0,0,[]]),
                    tcsetattr=lambda *a:events.append('configured')),
                struct=types.SimpleNamespace(pack=lambda *a:b''),copy=copy,os=fakeos,
                terminal_fixture_admission=lambda:step('preflight',(Path(),Path(),Path())),
                sys=types.SimpleNamespace(path=[],dont_write_bytecode=False),out=out,start=0,work_seconds=660,client_cleanup_seconds=680,
                console_routes=types.SimpleNamespace(client_environment=lambda env:env),env=trace_env,ship='inert',
                subprocess=types.SimpleNamespace(Popen=lambda *a,**kw:step('popen',child),TimeoutExpired=TimeoutError),
                evidence=types.SimpleNamespace(raw=lambda *a:step('evidence')),observed_processes=[],
                process_observer=types.SimpleNamespace(register=lambda pid:pid),peers=peers,
                journal=types.SimpleNamespace(append=lambda *a:step('journal')),elapsed=lambda:0,result={})
            module=types.ModuleType('client_session');module.ClientSession=lambda *a:step('sidecar',console)
            node=ast.ClassDef(name='Terminal',bases=[],keywords=[],body=[init],decorator_list=[])
            with patch.dict(sys.modules,{'client_session':module}):
                exec(compile(ast.fix_missing_locations(ast.Module(body=[node],type_ignores=[])),'<actual-init>','exec'),ns)
                with self.assertRaises(ValueError) as caught:ns['Terminal']('client',['never executed'])
            self.assertIs(caught.exception,primary)
            detail=ns['result']['TerminalInitializationFailures'][0]
            self.assertEqual(detail['PrimaryFailure'],str(type(primary).__name__)+': '+str(primary))
            self.assertFalse(detail['NormalExit'])
            if stage=='journal':self.assertIn('injected cleanup failure',' '.join(detail['CleanupFailures']))
            if stage=='abort-proof':
                self.assertFalse(detail['SidecarAbort']['Joined']);self.assertTrue(detail['CleanupFailures'])
            if stage in ('popen','evidence'):self.assertEqual(detail['SidecarAbort'],{'Joined':True,'EOF':True,'Errors':[]})
            self.assertIn(('close',10),events);self.assertIn(('close',11),events);self.assertEqual(peers,[])
            if stage in ('popen','evidence','journal'):self.assertIn('abort',events)
            if stage in ('evidence','journal'):
                self.assertIn('terminate',events);self.assertIn('wait',events)

    def trace_case(self):
        temporary=tempfile.TemporaryDirectory();self.addCleanup(temporary.cleanup)
        root=pathlib.Path(temporary.name).resolve();base=root/'play';base.mkdir();out=root/'p01';out.mkdir()
        trace=out/'physical-trace';trace.mkdir(mode=0o700);nonce='a'*32
        marker=trace/'owner-nonce';marker.write_bytes(nonce.encode());marker.chmod(0o600)
        profile={'StopNonce':nonce,'PhysicalTrace':{'Route':'external','Directory':str(trace)}}
        env={'BOE_MAIN_STOP_DIAGNOSTIC_NONCE':nonce,'BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE':'external','BOE_TEST_CANONICAL_LEASE_TRACE_DIR':str(trace)}
        return root,base,out,trace,marker,profile,env
    def trace_admission(self):
        fn=getattr(evidence,'require_physical_trace_admission',None)
        self.assertTrue(callable(fn),'Missing physical trace admission; downstream matrix UNEXECUTED')
        return fn
    def test_physical_trace_real_namespace_and_pinned_environment(self):
        fn=self.trace_admission()
        root,base,out,trace,marker,profile,env=self.trace_case()
        path=out/'launch-profile.json';raw=json.dumps(profile).encode();path.write_bytes(raw)
        env['BOE_TEST_PHYSICAL_TRACE_PROFILE_SHA256']=hashlib.sha256(raw).hexdigest()
        self.assertEqual(evidence.load_physical_trace_profile(out,env),profile)
        for invalid in (None,'','0'*64):
            changed=dict(env)
            if invalid is None:changed.pop('BOE_TEST_PHYSICAL_TRACE_PROFILE_SHA256')
            else:changed['BOE_TEST_PHYSICAL_TRACE_PROFILE_SHA256']=invalid
            with self.assertRaises(ValueError):evidence.load_physical_trace_profile(out,changed)
        path.write_bytes(raw+b' ')
        with self.assertRaises(ValueError):evidence.load_physical_trace_profile(out,env)
        path.unlink();path.symlink_to(root/'other-profile');(root/'other-profile').write_bytes(raw)
        with self.assertRaises(ValueError):evidence.load_physical_trace_profile(out,env)
        cases=('valid','missing-route','empty-route','stderr','unknown','missing-path','empty-path','other-path','other-nonce','under-base','equal-base','ancestor','linked-parent','linked-marker','fifo-marker','public-dir','public-marker','wrong-marker','short-marker','missing-marker','missing-dir','relative','missing-stop','malformed-stop','long-marker','dotdot','trailing-separator','fifo-directory')
        for case in cases:
            with self.subTest(case=case):
                root,base,out,trace,marker,profile,env=self.trace_case()
                if case=='missing-stop':profile.pop('StopNonce')
                elif case=='malformed-stop':profile['StopNonce']='not-a-nonce';env['BOE_MAIN_STOP_DIAGNOSTIC_NONCE']='not-a-nonce'
                elif case=='long-marker':marker.write_bytes(b'a'*33)
                elif case in ('dotdot','trailing-separator'):
                    path=str(out)+'/../p01/physical-trace' if case=='dotdot' else str(trace)+'/'
                    profile['PhysicalTrace']['Directory']=path;env['BOE_TEST_CANONICAL_LEASE_TRACE_DIR']=path
                elif case=='fifo-directory':marker.unlink();trace.rmdir();os.mkfifo(trace,0o600)
                elif case=='missing-route':env.pop('BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE')
                elif case in ('empty-route','stderr','unknown'):env['BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE']={'empty-route':'','stderr':'stderr','unknown':'other'}[case]
                elif case=='missing-path':env.pop('BOE_TEST_CANONICAL_LEASE_TRACE_DIR')
                elif case=='empty-path':env['BOE_TEST_CANONICAL_LEASE_TRACE_DIR']=''
                elif case=='other-path':
                    other=root/'other';other.mkdir(mode=0o700);(other/'owner-nonce').write_bytes(b'a'*32);(other/'owner-nonce').chmod(0o600);env['BOE_TEST_CANONICAL_LEASE_TRACE_DIR']=str(other)
                elif case=='other-nonce':env['BOE_MAIN_STOP_DIAGNOSTIC_NONCE']='b'*32;marker.write_bytes(b'b'*32)
                elif case in ('under-base','equal-base','ancestor','relative'):
                    target=base/'trace' if case=='under-base' else base if case=='equal-base' else root if case=='ancestor' else pathlib.Path('relative')
                    if case=='under-base':target.mkdir(mode=0o700);(target/'owner-nonce').write_bytes(b'a'*32);(target/'owner-nonce').chmod(0o600)
                    profile['PhysicalTrace']['Directory']=str(target);env['BOE_TEST_CANONICAL_LEASE_TRACE_DIR']=str(target)
                elif case=='linked-parent':
                    link=root/'linked';link.symlink_to(out,target_is_directory=True);profile['PhysicalTrace']['Directory']=str(link/'physical-trace');env['BOE_TEST_CANONICAL_LEASE_TRACE_DIR']=str(link/'physical-trace')
                elif case=='linked-marker':marker.unlink();marker.symlink_to(root/'real-marker');(root/'real-marker').write_bytes(b'a'*32)
                elif case=='fifo-marker':marker.unlink();os.mkfifo(marker,0o600)
                elif case=='public-dir':trace.chmod(0o755)
                elif case=='public-marker':marker.chmod(0o644)
                elif case=='wrong-marker':marker.write_bytes(b'b'*32)
                elif case=='short-marker':marker.write_bytes(b'a'*31)
                elif case=='missing-marker':marker.unlink()
                elif case=='missing-dir':marker.unlink();trace.rmdir()
                def snapshot():
                    return {str(p.relative_to(root)):(p.lstat().st_mode,os.readlink(p) if p.is_symlink() else p.read_bytes() if stat.S_ISREG(p.lstat().st_mode) else None) for p in root.rglob('*')}
                before=snapshot()
                if case=='valid':fn(base,out,profile,env)
                else:
                    with self.assertRaises(ValueError):fn(base,out,profile,env)
                self.assertEqual(snapshot(),before,'Admission mutated assets')
    def test_actual_direct_constructor_trace_refusal_precedes_acquisition(self):
        fn=self.trace_admission()
        for cls,names in [('Terminal',('client','bridge','daemon')),('ShippedRpc',('rpc',))]:
            node=next(n for n in tree.body if isinstance(n,ast.ClassDef) and n.name==cls)
            init=next(n for n in node.body if isinstance(n,ast.FunctionDef) and n.name=='__init__')
            for name in names:
                for valid in (True,False):
                    root,base,out,trace,marker,profile,env=self.trace_case()
                    if not valid:env['BOE_MAIN_STOP_DIAGNOSTIC_NONCE']='b'*32
                    acquired=[];sentinel=RuntimeError('First inert acquisition')
                    def stop(*a,**kw):acquired.append('acquire');raise sentinel
                    ns=dict(phase_evidence=evidence,base=base,out=out,trace_profile=profile,env=env,peers=[],result={},
                        pty=types.SimpleNamespace(openpty=stop),rpc_helper_arguments=lambda *a:[],ship=root,session=base/'game_session',__file__='inert',
                        console_routes=types.SimpleNamespace(client_environment=lambda value:dict(value)),subprocess=types.SimpleNamespace(Popen=stop,PIPE=1))
                    exec(compile(ast.Module(body=[init],type_ignores=[]),'<actual-init>','exec'),ns)
                    with self.assertRaises(RuntimeError if valid else ValueError) as caught:ns['__init__'](types.SimpleNamespace(),name,[]) if cls=='Terminal' else ns['__init__'](types.SimpleNamespace())
                    if valid:self.assertIs(caught.exception,sentinel)
                    self.assertEqual(acquired,['acquire'] if valid else [])
                    if not valid:self.assertEqual(list(out.glob('rpc-helper.*.log')),[])
    def test_actual_final_client_environment_is_checked_before_popen(self):
        fn=self.trace_admission()
        terminal=next(n for n in tree.body if isinstance(n,ast.ClassDef) and n.name=='Terminal');init=next(n for n in terminal.body if isinstance(n,ast.FunctionDef) and n.name=='__init__')
        for drift in (False,True):
            root,base,out,trace,marker,profile,env=self.trace_case();calls=[];sentinel=RuntimeError('First inert PTY acquisition')
            def stop(*a,**kw):calls.append('openpty');raise sentinel
            def mutate(value):return dict(value,BOE_MAIN_STOP_DIAGNOSTIC_NONCE='b'*32) if drift else dict(value)
            ns=dict(phase_evidence=evidence,base=base,out=out,trace_profile=profile,env=env,console_routes=types.SimpleNamespace(client_environment=mutate),peers=[],result={},pty=types.SimpleNamespace(openpty=stop))
            exec(compile(ast.Module(body=[init],type_ignores=[]),'<actual-full-client-init>','exec'),ns)
            with self.assertRaises(ValueError if drift else RuntimeError) as caught:ns['__init__'](types.SimpleNamespace(),'client',[])
            if not drift:self.assertIs(caught.exception,sentinel)
            self.assertEqual(calls,[] if drift else ['openpty'])
            self.assertFalse((out/'client-terminal').exists())
    def test_actual_receipt_trace_refusal_precedes_run(self):
        fn=self.trace_admission();root,base,out,trace,marker,profile,env=self.trace_case()
        matches=[]
        for parent in ast.walk(tree):
            for _,body in ast.iter_fields(parent):
                if not isinstance(body,list):continue
                for i,n in enumerate(body):
                    if isinstance(n,ast.Assign) and isinstance(n.value,ast.Call) and isinstance(n.value.func,ast.Attribute) and n.value.func.attr=='run' and any(isinstance(t,ast.Name) and t.id=='helper' for t in n.targets):
                        start=i
                        while start and not (isinstance(body[start-1],ast.Expr) and isinstance(body[start-1].value,ast.Call) and isinstance(body[start-1].value.func,ast.Attribute) and body[start-1].value.func.attr=='receipt_package_proved'):start-=1
                        matches.append(body[max(0,start-1):i+1])
        self.assertEqual(len(matches),1);calls=[]
        sentinel=RuntimeError('Run reached')
        def run(*a,**kw):calls.append(kw);raise sentinel
        pe=types.SimpleNamespace(require_physical_trace_admission=fn,receipt_package_proved=lambda *a:None)
        ns=dict(phase_evidence=pe,base=base,out=out,trace_profile=profile,env=env,receipt_helper=root/'helper.dll',package_manifest={'ReceiptHelperPins':{}},subprocess=types.SimpleNamespace(run=run),baseline=root,session=base/'game_session',receipt_check_budget=lambda *a:1,start=0,work_seconds=660,time=types.SimpleNamespace(monotonic=lambda:0))
        for valid in (True,False):
            calls.clear();env['BOE_TEST_CANONICAL_LEASE_TRACE_ROUTE']='external' if valid else ''
            with self.assertRaises(RuntimeError if valid else ValueError) as caught:exec(compile(ast.Module(body=matches[0],type_ignores=[]),'<actual-receipt-prelaunch>','exec'),ns)
            if valid:self.assertIs(caught.exception,sentinel)
            self.assertEqual(len(calls),1 if valid else 0)

    def package(self):
        temporary=tempfile.TemporaryDirectory();self.addCleanup(temporary.cleanup)
        root=pathlib.Path(temporary.name);source=root/'terminal-fixture';deps=root/'terminal-deps'
        for name in evidence.TERMINAL_SOURCE_FILES:
            p=source/name;p.parent.mkdir(parents=True,exist_ok=True);p.write_text('authored DATA')
        expected={}
        for index in range(17):
            name='node_modules/@xterm/authored/'+str(index);p=deps/name;p.parent.mkdir(parents=True,exist_ok=True);p.write_text(str(index));expected[name]=evidence.sha(p.read_bytes())
        provenance={'@xterm/headless':{'version':'6.0.0','files':expected},'@xterm/addon-unicode11':{'version':'0.9.0','files':{}}}
        (source/'SelectionPrompt/terminal/provenance.json').write_text(json.dumps(provenance))
        def pins(folder):return {str(p.relative_to(folder)):evidence.sha(p.read_bytes()) for p in folder.rglob('*') if p.is_file()}
        def modes(folder):return {str(p.relative_to(folder)):stat.S_IMODE(p.stat().st_mode) for p in folder.rglob('*') if p.is_file()}
        manifest={'TerminalFixturePins':pins(source),'TerminalFixtureModes':modes(source),'TerminalDependencyPins':pins(deps),'TerminalDependencyModes':modes(deps),'TerminalNodePath':os.environ['BOE_TERMINAL_NODE'],'TerminalNodeSHA256':evidence.sha(pathlib.Path(os.environ['BOE_TERMINAL_NODE']).read_bytes()),'ConsoleRouteModuleSHA256':pins(source)['ProductionMain/mortal_console_routes.py']}
        return root,manifest
    def test_package_exact_join_and_changed_source_refusal(self):
        root,m=self.package();evidence.terminal_package_preflight(root,m)
        (root/'terminal-fixture/SelectionPrompt/terminal/client_ui.py').write_text('changed')
        with self.assertRaises(ValueError):evidence.terminal_package_preflight(root,m)
    def test_package_node_refuses_unknown_binary_and_wrong_manifest_pin(self):
        root,m=self.package()
        actual=m['TerminalNodeSHA256']
        self.assertIn(actual,evidence.TERMINAL_NODE_SHA256S)
        evidence.terminal_package_preflight(root,m)
        m['TerminalNodeSHA256']=next(pin for pin in evidence.TERMINAL_NODE_SHA256S if pin!=actual)
        with self.assertRaisesRegex(ValueError,'Node pin mismatch'):evidence.terminal_package_preflight(root,m)
        unknown=root/'unknown-node';unknown.write_bytes(b'not an admitted runtime')
        m['TerminalNodePath']=str(unknown);m['TerminalNodeSHA256']=evidence.sha(unknown.read_bytes())
        with self.assertRaisesRegex(ValueError,'Node pin mismatch'):evidence.terminal_package_preflight(root,m)

    def test_reviewer_settings_exact_fresh_selection(self):
        import importlib.util
        path=pathlib.Path(__file__).resolve().parents[1]/'SelectionPrompt/terminal/client_ui.py'
        spec=importlib.util.spec_from_file_location('fixture_client_ui',path);ui=importlib.util.module_from_spec(spec);spec.loader.exec_module(ui)
        main=[ui.MAIN_HEADING]+[('➤ ' if index==5 else '◆ ')+str(index+1)+'. '+title for index,title in enumerate(ui.MAIN_CHOICES)]+[ui.MAIN_FOOTER]
        raw=('\n'.join(main)+'\n').encode();view=types.SimpleNamespace(pending=False,cut=len(raw),lines=main)
        self.assertTrue(ui.main_ready(view,raw,0,5))
        label='Независимый проверяющий ГМа (мир смертных)'
        rows=['⚙️ Опции','Предпросмотр настроек.','➤ 🔎 '+label+': Выключено',
              '↑/↓ или W/S — выбор • Enter — подтвердить • Esc — назад']
        raw=('\n'.join(rows)+'\n').encode();view=types.SimpleNamespace(pending=False,cut=len(raw),lines=rows)
        self.assertTrue(ui.settings_selection_ready(view,raw,0,label,'Выключено'))
        self.assertFalse(ui.settings_selection_ready(view,raw,len(raw),label,'Выключено'))
        self.assertFalse(ui.settings_selection_ready(view,raw,0,label,'Включено'))
        view.pending=True
        self.assertFalse(ui.settings_selection_ready(view,raw,0,label,'Выключено'))
        view.pending=False;view.lines=rows+['➤ Сложность']
        self.assertFalse(ui.settings_selection_ready(view,raw,0,label,'Выключено'))

    def test_package_extra_link_or_mode_refused(self):
        for change in ('extra','link','mode'):
            root,m=self.package();p=root/'terminal-deps/node_modules/@xterm/authored/0'
            if change=='extra':(p.parent/'extra').write_text('unexpected')
            elif change=='link':(p.parent/'linked-dir').symlink_to(p.parent,target_is_directory=True)
            else:p.chmod(stat.S_IMODE(p.stat().st_mode)^stat.S_IXUSR)
            with self.assertRaises(ValueError):evidence.terminal_package_preflight(root,m)

class OrdinarySave(unittest.TestCase):
    """#1515 short path: actual AST and authored DATA, never the live top module."""
    def actual(self,name,ns=None):
        nodes=[n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name==name]
        self.assertEqual(len(nodes),1,'Missing actual '+name+'; downstream controls UNEXECUTED')
        ns={} if ns is None else ns
        exec(compile(ast.Module(body=nodes,type_ignores=[]),'<actual-'+name+'>','exec'),ns)
        return ns[name]
    def helper(self,name):
        fn=getattr(evidence,name,None)
        self.assertTrue(callable(fn),'Missing '+name+'; downstream controls UNEXECUTED')
        return fn
    def test_closed_route_and_continuation_binding(self):
        import mortal_console_routes as routes,re
        route={'Route':'ordinary-save'}
        try:observed=routes.checked_route(route)
        except ValueError as ex:self.fail('ordinary-save route missing: '+str(ex))
        self.assertEqual(observed,route)
        for bad in ({'Route':'ordinary-save','ItemId':'x'},{'Route':'ordinary-save','StorageId':'x'},{'Route':'ordinary-save-extra'}):
            with self.assertRaises(ValueError):routes.checked_route(bad)
        p=pathlib.Path(__file__).resolve().parents[3]/'specs/1515-mortal-transport-storage/manual-mm21/prepare-mm21-profile.py'
        profile=ast.parse(p.read_text());node=next(n for n in profile.body if isinstance(n,ast.FunctionDef) and n.name=='checked_continuation_binding')
        ns={'re':re};exec(compile(ast.Module(body=[node],type_ignores=[]),'<actual-binding>','exec'),ns)
        binding=dict(Phase='p02',PreviousSHA256='a'*64,GuardianSHA256='b'*64,SeedSHA256='c'*64,PhasePackageSHA256='d'*64,SourcePins={},Action='Ask, do not take.',ConsoleRoute=route)
        self.assertEqual(ns['checked_continuation_binding'](binding),binding)
        for field,value in [('PreviousSHA256',None),('Phase','p01'),('ConsoleRoute',{'Route':'ordinary-save','ItemId':'x'})]:
            bad=copy.deepcopy(binding);bad[field]=value
            with self.assertRaises(ValueError):ns['checked_continuation_binding'](bad)
        # Execute the actual guarded target lookup only. No top-level profile work.
        target=[n for n in ast.walk(profile) if isinstance(n,ast.Expr) and isinstance(n.value,ast.Call) and isinstance(n.value.func,ast.Attribute) and n.value.func.attr=='storage_target']
        self.assertEqual(len(target),1)
        parents={id(c):n for n in ast.walk(profile) for c in ast.iter_child_nodes(n)}
        guard=parents[id(target[0])]
        self.assertIsInstance(guard,ast.If,'ordinary continuation must not read inventory target')
        calls=[];ns={'route':route,'routes':types.SimpleNamespace(storage_target=lambda *a:calls.append(a))}
        exec(compile(ast.Module(body=[guard],type_ignores=[]),'<actual-profile-target-guard>','exec'),ns)
        self.assertEqual(calls,[])
    def test_actual_inventory_preflight_skips_ordinary_only(self):
        candidates=[n for n in tree.body if isinstance(n,ast.If) and any(isinstance(c,ast.Call) and isinstance(c.func,ast.Name) and c.func.id=='current_inventory_menu' for c in ast.walk(n))]
        self.assertEqual(len(candidates),1);node=candidates[0]
        sentinel=RuntimeError('inert inventory reached')
        def inventory():raise sentinel
        for route in ('ordinary-save','birth','permission-with-denial','storage-local-proof'):
            ns={'route':{'Route':route},'current_inventory_menu':inventory}
            if route in ('birth','ordinary-save'):
                try:exec(compile(ast.Module(body=[node],type_ignores=[]),'<actual-preflight>','exec'),ns)
                except RuntimeError as ex:
                    if ex is sentinel:self.fail('ordinary-save incorrectly enters inventory preflight')
                    raise
            else:
                with self.assertRaises(RuntimeError) as caught:exec(compile(ast.Module(body=[node],type_ignores=[]),'<actual-preflight>','exec'),ns)
                self.assertIs(caught.exception,sentinel)
    def save_scope(self,turn=43,uncertain=False,warning=False,multiple=False,prior_change=None):
        import io,zipfile
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);session=pathlib.Path(tmp.name)
        saves=session/'saves/manual_saves';saves.mkdir(parents=True)
        (saves/'prior.zip').write_bytes(b'prior archive unchanged')
        capture=bytearray();calls=[];primary=RuntimeError('uncertain ACK')
        view=types.SimpleNamespace(prompt=lambda text,cut:text.encode() in capture[cut:])
        def options(*args):calls.append('options');capture.extend('Название сохранения:'.encode());return 0
        def send(data,label,predicate):
            self.assertTrue(predicate());cut=len(capture);calls.append(label)
            if 'Save name' in label:capture.extend('Описание (необязательно):'.encode())
            elif 'Save description' in label:
                capture.extend('✅ Игра сохранена\r\n'.encode())
                if prior_change=='overwrite':(saves/'prior.zip').write_bytes(b'overwritten')
                if prior_change=='delete':(saves/'prior.zip').unlink()
                for name in (('new.zip','extra.zip') if multiple else ('new.zip',)):
                    with zipfile.ZipFile(saves/name,'w') as z:z.writestr('save_metadata.json',json.dumps({'saveName':'s','turnNumber':turn}))
            elif 'acknowledge' in label:
                if uncertain:raise primary
                if warning:capture.extend('Требуется служебная проверка хранилища сохранений.\r\n'.encode())
                capture.extend(b'\x1b[2J\x1b[Hplayer')
            return cut
        def until(predicate,*args):self.assertTrue(predicate())
        ns=dict(session=session,client=types.SimpleNamespace(capture=capture,console=types.SimpleNamespace(view=view),send=send),
            options_choice=options,until=until,fresh_player=lambda *a:calls.append('fresh-player'),result={},
            io=io,zipfile=zipfile,strict_settings=evidence.strict_settings,sha=evidence.sha,
            clean_save_player_interval=clean,client_prompt=True,inventory_cleanup_required=False)
        return ns,calls,primary,saves
    def test_actual_shared_save_ui_current_turn_and_local_previous(self):
        # Same actual helper, not an authored implementation of Save.
        for expected in (43,42):
            ns,calls,_,saves=self.save_scope(expected)
            fn=self.actual('save_current_turn',ns);value=fn(expected)
            self.assertEqual(value['Metadata']['turnNumber'],expected)
            self.assertTrue(value['CleanOutcomeBeforeFirstPlayerClear'])
            self.assertEqual((saves/'prior.zip').read_bytes(),b'prior archive unchanged')
            self.assertEqual(sum('acknowledge' in c for c in calls),1);self.assertEqual(calls[-1],'fresh-player')
        # Keep the actual existing local caller's -1; ordinary must use current turn.
        local=next(n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name=='storage_local_route')
        uses=[n for n in ast.walk(local) if isinstance(n,ast.Call) and isinstance(n.func,ast.Name) and n.func.id=='save_current_turn']
        self.assertEqual(len(uses),1);self.assertEqual(ast.unparse(uses[0].args[0]),'expected_turn - 1')
    def test_actual_save_uncertain_ack_warning_multiple_and_wrong_turn(self):
        for mode in ('uncertain','warning','multiple','wrong-turn','overwrite','delete'):
            ns,calls,primary,_=self.save_scope(42 if mode=='wrong-turn' else 43,uncertain=mode=='uncertain',warning=mode=='warning',multiple=mode=='multiple',prior_change=mode)
            fn=self.actual('save_current_turn',ns)
            with self.assertRaises((RuntimeError,ValueError)) as caught:fn(43)
            if mode=='uncertain':self.assertIs(caught.exception,primary);self.assertNotIn('fresh-player',calls)
            self.assertLessEqual(sum('acknowledge' in c for c in calls),1)
            self.assertNotIn('OrdinarySaveProof',ns['result'])
    def data_case(self):
        tmp=tempfile.TemporaryDirectory();self.addCleanup(tmp.cleanup);s=pathlib.Path(tmp.name);q=s/'queue';q.mkdir()
        paths=('game_state/meta/soul_state.json','game_state/core/player_status.json','game_state/world/world_time.json',
            'game_state/control/progression_schedule.json','game_state/world/world_map.json','game_state/world/location_identity_index.json',
            'game_state/world/current_location.json','game_state/inventory/items.json','game_state/inventory/item_identity_index.json',
            'game_state/misc/vehicles.json','game_state/npcs/npc_core.json','game_state/npcs/npc_journals.json','game_state/npcs/item_journals.json')
        for name in paths:
            p=s/name;p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(json.dumps({'scoped':name}).encode())
        story=s/'stories/mortal_life_1.jsonl';story.parent.mkdir();story.write_bytes(b'{"turn":43,"narrative":"current"}\n')
        result={'AcceptedTurnNumber':43,'AcceptedGameTurns':1,'GenuineActionsSent':1,'StoryPath':str(story),'StoryAfterSHA256':evidence.sha(story.read_bytes())}
        return s,q,story,result
    def test_scoped_archive_bytes_history_aliases_and_operational_stability(self):
        import io,zipfile,warnings
        capture=self.helper('ordinary_save_snapshot');verify=self.helper('verify_ordinary_save_archive')
        s,q,story,result=self.data_case()
        authority=s/'game_state/resources/resource_owner_authority.json';authority.parent.mkdir();authority.write_bytes(b'old authority')
        snap=capture(s,story,q,result)
        self.assertEqual(snap['Files']['game_state/world/mortal_living_world_history.json'],None)
        self.assertNotIn('game_state/resources/resource_owner_authority.json',snap['Files'])
        self.assertIn('game_state/control/progression_schedule.json',snap['Files'])
        def archive(change=None):
            b=io.BytesIO()
            with warnings.catch_warnings():
                warnings.simplefilter('ignore',UserWarning)
                with zipfile.ZipFile(b,'w') as z:
                    z.writestr('save_metadata.json',json.dumps({'saveName':'s','turnNumber':42 if change=='turn' else 43}))
                    for path,raw in snap['Files'].items():
                        if raw is not None:z.writestr(path,b'changed' if change==path else bytes.fromhex(raw))
                    z.writestr('game_state/resources/resource_owner_authority.json',b'new recomposed authority')
                    if change=='duplicate':z.writestr('save_metadata.json',b'{}')
                    if change=='duplicate-data':z.writestr('game_state/world/world_time.json',bytes.fromhex(snap['Files']['game_state/world/world_time.json']))
                    if change=='alias':z.writestr('game_state/world/../world/world_time.json',b'alias')
                    if change=='history':z.writestr('game_state/world/mortal_living_world_history.json',b'fabricated')
            return b.getvalue()
        self.assertTrue(verify(archive(),snap,43))
        for bad in ('turn','duplicate','duplicate-data','alias','history','game_state/world/world_time.json',story.relative_to(s).as_posix()):
            with self.subTest(bad=bad),self.assertRaises(ValueError):verify(archive(bad),snap,43)
        history=s/'game_state/world/mortal_living_world_history.json';history.write_bytes(b'{"actual":"history"}')
        snap=capture(s,story,q,result);self.assertTrue(verify(archive(),snap,43))
        for name in ('input/turn_request.json','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json','ready/turn_complete.json','ready/turn_error.json'):
            p=s/name;p.parent.mkdir(parents=True,exist_ok=True);p.write_bytes(b'{}')
            with self.subTest(name=name),self.assertRaises(ValueError):capture(s,story,q,result)
            p.unlink()
        pending=s/'game_state/control/pending_turn_snapshot';pending.mkdir()
        with self.assertRaises(ValueError):capture(s,story,q,result)
        pending.rmdir()
        for key in ('AcceptedTurnNumber','AcceptedGameTurns','GenuineActionsSent'):
            bad=dict(result);bad[key]=0
            with self.subTest(key=key),self.assertRaises(ValueError):capture(s,story,q,bad)
        (q/'unsettled').write_bytes(b'extra');self.assertNotEqual(capture(s,story,q,result),snap)
    def test_actual_postaccept_gate_precedes_save_without_renewing_deadline(self):
        for mode in ('ok','refused','late','state-drift','queue-drift'):
            events=[];now=[200.];primary=RuntimeError('consumer refusal');result={'AcceptedGameTurns':1,'AcceptedTurnNumber':43}
            snapshot_value={'Files':{'stories/mortal_life_1.jsonl':b'accepted'.hex()},'Turn':43,'Queue':{},'StoryPath':'stories/mortal_life_1.jsonl'}
            def gate(deadline):
                events.append(('consumer',deadline))
                if mode=='refused':raise primary
                if mode=='late':now[0]=761.
            def snapshot(*args):events.append('snapshot');return copy.deepcopy(snapshot_value)
            def save(turn):
                events.append(('save',turn))
                if mode=='state-drift':snapshot_value['Files']['stories/mortal_life_1.jsonl']=b'changed'.hex()
                if mode=='queue-drift':snapshot_value['Queue']['unexpected']='changed'
                return {'ArchiveBytes':b'archive','Metadata':{'turnNumber':turn},'CleanOutcomeBeforeFirstPlayerClear':True}
            def verify(*args):events.append('verify');return True
            ns=dict(route={'Route':'ordinary-save'},result=result,start=100.,work_seconds=660,time=types.SimpleNamespace(monotonic=lambda:now[0]),
                wait_daemon_consumer_returned=gate,save_current_turn=save,session='data',story='story',relay_queue='queue',expected_turn=43,
                phase_evidence=types.SimpleNamespace(ordinary_save_snapshot=snapshot,verify_ordinary_save_archive=verify),sha=evidence.sha)
            fn=self.actual('ordinary_save_after_acceptance',ns)
            if mode=='ok':
                fn();self.assertEqual(events,[('consumer',760.),'snapshot',('save',43),'verify','snapshot'])
                self.assertEqual(result['OrdinarySaveProof']['Before'],result['OrdinarySaveProof']['After'])
            else:
                with self.assertRaises((RuntimeError,TimeoutError,ValueError)) as caught:fn()
                if mode=='refused':self.assertIs(caught.exception,primary)
                if mode in ('late','refused'):self.assertEqual(events,[('consumer',760.)])
                else:self.assertEqual(events,[('consumer',760.),'snapshot',('save',43),'verify','snapshot'])
                self.assertNotIn('OrdinarySaveProof',result)
        # This helper must be invoked by actual postaccept orchestration, not tests only.
        calls=[n for n in ast.walk(tree) if isinstance(n,ast.Call) and isinstance(n.func,ast.Name) and n.func.id=='ordinary_save_after_acceptance']
        self.assertEqual(len(calls),1)
    def test_actual_consumer_gate_uses_minimum_original_deadline(self):
        node=next(n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name=='wait_daemon_consumer_returned')
        self.assertTrue(node.args.defaults,'pre-Save original bound parameter missing; matrix UNEXECUTED')
        for requested in (50.,900.):
            clock=[0.];proof={};result={'ActualRequest':{'sessionId':'s','requestId':'r','turnNumber':43},'ActualRequestSHA256':'a'*64,'DaemonSettlement':{'OriginalStatusRawHex':json.dumps({'pid':1}).encode().hex()}}
            limit=min(680.,requested)
            def parse(*args):clock[0]=limit;return proof
            ns=dict(joint_held_cancel=False,joint_held_reentry=False,route={'Route':'ordinary-save'},result=result,daemon_return_cut=0,json=json,env={},daemon_owner='owner',original={},start=0,client_cleanup_seconds=680,
                time=types.SimpleNamespace(monotonic=lambda:clock[0]),phase_evidence=types.SimpleNamespace(daemon_consumer_returned=parse),daemon=types.SimpleNamespace(capture=b'',process=types.SimpleNamespace(poll=lambda:None)),pump=lambda:None)
            fn=self.actual('wait_daemon_consumer_returned',ns)
            with self.assertRaises(TimeoutError):fn(requested)
            self.assertNotIn('DaemonConsumerReturned',result)
    def test_actual_final_success_requires_exact_save_proof(self):
        assignments=[n for n in ast.walk(tree) if isinstance(n,ast.Assign) and any(isinstance(t,ast.Subscript) and isinstance(t.value,ast.Name) and t.value.id=='result' and isinstance(t.slice,ast.Constant) and t.slice.value=='Success' for t in n.targets)]
        assignments=[n for n in assignments if any(isinstance(c,ast.Attribute) and c.attr=='ordinary_save_proved' for c in ast.walk(n.value))]
        self.assertEqual(len(assignments),1)
        ns=dict(result={'AcceptedGameTurns':1,'AcceptedTurnNumber':43},route={'Route':'ordinary-save'},route_name='ordinary-save',client=None,phase_cleanup_proved=lambda r:True,phase_evidence=evidence)
        exec(compile(ast.Module(body=assignments,type_ignores=[]),'<actual-final-success>','exec'),ns)
        self.assertFalse(ns['result']['Success'],'accepted+clean without Save must not qualify ordinary-save')
        valid=self.helper('ordinary_save_proved')
        snapshot={'Turn':43,'StoryPath':'stories/mortal_life_1.jsonl','Files':{'stories/mortal_life_1.jsonl':b'accepted'.hex()},'Queue':{},'AcceptedGameTurns':1,'GenuineActionsSent':1}
        proof={'Turn':43,'Before':snapshot,'After':copy.deepcopy(snapshot),'ArchiveSHA256':evidence.sha(b'archive'),'ArchiveVerified':True,'CleanOutcomeBeforeFirstPlayerClear':True,'StorySHA256':evidence.sha(b'accepted')}
        r=dict(AcceptedTurnNumber=43,AcceptedGameTurns=1,GenuineActionsSent=1,StoryAfterSHA256=evidence.sha(b'accepted'),OrdinarySaveProof=proof)
        self.assertTrue(valid(r))
        for key,value in [('Turn',42),('ArchiveVerified',False),('ArchiveSHA256',''),('StorySHA256','0'*64),('After',{})]:
            bad=copy.deepcopy(r);bad['OrdinarySaveProof'][key]=value;self.assertFalse(valid(bad))
        ns['result']=r;exec(compile(ast.Module(body=assignments,type_ignores=[]),'<actual-final-success>','exec'),ns);self.assertTrue(r['Success'])

class MixedTrace(unittest.TestCase):
    def test_typed_mixed_trace_rows_never_ignore_unknown_or_foreign_data(self):
        parse=getattr(evidence,'parse_observed_diagnostic_trace_row',None)
        self.assertTrue(callable(parse),'actual typed diagnostic artifact parser missing')
        nonce='a'*32;root='/tmp/authored-canonical';pid=41
        owner=dict(RootKey=root,RunId='b'*32,GenerationId='c'*32,Epoch=2,Backend=2,HostInstanceId='d'*32,BootId='11111111-2222-3333-4444-555555555555')
        pin=dict(Ok=True,State=1,PinId='e'*32,CloseId='f'*32,OperationId='1'*32,Identity=owner,Error=None)
        physical=dict(Nonce=nonce,Occurrence=1,Root=root,Purpose='SessionMutation',OriginalPin=pin,Stage='physical-opened',Attempt=1,ProcessId=pid,CapturedAtUtc='2026-11-19T21:10:28Z',CaptureMonotonicTimestamp=100)
        marker=dict(Nonce=nonce,Occurrence=2,Root=root,Stage='active-received',ProcessId=pid,ObservedAtUtc='2026-11-19T21:10:28Z',CaptureMonotonicTimestamp=101,OriginalPin=pin,OriginalClose=None)
        def raw(kind,row):return (( 'BOE_CANONICAL_LEASE_OBSERVATION ' if kind=='physical' else 'BOE_MAIN_OPERATION_MARKER ')+json.dumps(row)+'\n').encode()
        def name(kind,row):return str(row['ProcessId'])+('-marker-' if kind=='marker' else '-')+str(row['Occurrence'])+'-'+row['Stage']+'.json'
        def call(kind,row,filename=None,data=None):return parse(filename or name(kind,row),raw(kind,row) if data is None else data,nonce,root,{pid},owner)
        observed=[]
        for index,stage in enumerate(('physical-opened','lease-granted','physical-dispose-completed')):
            row={**physical,'Stage':stage,'CaptureMonotonicTimestamp':100+index}
            self.assertEqual(call('physical',row),('physical',row));observed.append(row)
        self.assertEqual(call('marker',marker),('marker',marker))
        self.assertEqual([r['Stage'] for r in observed],['physical-opened','lease-granted','physical-dispose-completed'])
        for kind,base in (('physical',physical),('marker',marker)):
            for field,value in [('Nonce','0'*32),('Root','/tmp/foreign'),('ProcessId',42),('ProcessId',True),('Occurrence',0),('Stage','unknown')]:
                row={**base,field:value}
                with self.subTest(kind=kind,field=field,value=value),self.assertRaises(ValueError):call(kind,row)
            with self.assertRaises(ValueError):call(kind,base,filename='wrong.json')
            with self.assertRaises(ValueError):call(kind,base,data=raw(kind,base)[:-1])
            with self.assertRaises(ValueError):call(kind,base,data=b'unknown '+raw(kind,base))
            duplicate=raw(kind,base).replace(b'{',b'{"Nonce":"'+nonce.encode()+b'",',1)
            with self.assertRaises(ValueError):call(kind,base,data=duplicate)
            row=copy.deepcopy(base);row['OriginalPin']['Identity']['RunId']='0'*32
            with self.assertRaises(ValueError):call(kind,row)
        for key,value in (('Backend',2.0),('Epoch',True)):
            row=copy.deepcopy(marker);row['OriginalPin']['Identity'][key]=value
            with self.assertRaises(ValueError):call('marker',row)
        row=copy.deepcopy(marker);row['OriginalPin']['State']=0
        with self.assertRaises(ValueError):call('marker',row)

class TraceFreezer(unittest.TestCase):
    def test_actual_mixed_freezer_closes_all_observed_rows_without_claiming_os_inventory(self):
        summarize=getattr(evidence,'summarize_observed_diagnostic_trace',None)
        self.assertTrue(callable(summarize),'actual mixed trace freezer missing')
        accepted=pathlib.Path('/tmp/ms-877d479fb542')
        pins_path=pathlib.Path('/workspace/shared/relay-alternative/mortal-t034/mm27-marker-source/accepted-mixed-pins.json')
        pins=json.loads(pins_path.read_text())
        for name,digest in pins.items():self.assertEqual(hashlib.sha256(pathlib.Path(name).read_bytes()).hexdigest(),digest)
        self.assertEqual(set(pins),{str(accepted/'result.json')}|{str(p) for p in (accepted/'external-trace').iterdir()})
        result=json.loads((accepted/'result.json').read_text());owner=result['OriginalIdentity']
        nonce=(accepted/'external-trace/owner-nonce').read_text();pid=531
        with tempfile.TemporaryDirectory() as td:
            trace=pathlib.Path(td)/'trace';trace.mkdir(mode=0o700)
            originals={p.name:p.read_bytes() for p in (accepted/'external-trace').iterdir()}
            def restore():
                for p in trace.iterdir():p.unlink()
                for name,raw in originals.items():
                    p=trace/name;p.write_bytes(raw);p.chmod(0o600)
            def call():return summarize(trace,nonce,owner['RootKey'],owner,pid)
            restore();summary=call()
            self.assertEqual(summary['PhysicalEvents'],9);self.assertEqual(summary['PhysicalTriples'],3)
            self.assertEqual(summary['HealthyMarkers'],1);self.assertEqual(summary['ForegroundActiveWithMutationAndFinalization'],1)
            self.assertFalse(summary['ExhaustiveCoverage']);self.assertEqual(summary['IndependentForegroundPid'],pid)
            marker=next(name for name in originals if '-marker-' in name)
            physical=next(name for name in originals if name.endswith('-lease-granted.json'))
            for mode in ('unknown-file','missing-stage','duplicate-occurrence-stage','public-file','foreign-marker-pin','orphan-ready'):
                restore()
                with self.subTest(mode=mode):
                    if mode=='unknown-file':(trace/'unexpected').write_bytes(b'not a diagnostic')
                    elif mode=='missing-stage':(trace/physical).unlink()
                    elif mode=='duplicate-occurrence-stage':(trace/('copy-'+physical)).write_bytes(originals[physical])
                    elif mode=='public-file':(trace/physical).chmod(0o644)
                    else:
                        row=json.loads(originals[marker].split(b' ',1)[1])
                        if mode=='foreign-marker-pin':row['OriginalPin']['PinId']='0'*32
                        else:
                            pin=row['OriginalPin'];row['OriginalPin']=None
                            row['OriginalClose']={k:pin[k] for k in ('PinId','CloseId','OperationId','Identity')}
                            row['OriginalClose'].update(Outcome=0,ClosingFailed=False);row['Stage']='helper-ready-written'
                        (trace/marker).unlink();name=f"{pid}-marker-{row['Occurrence']}-{row['Stage']}.json"
                        (trace/name).write_bytes(('BOE_MAIN_OPERATION_MARKER '+json.dumps(row)+'\n').encode());(trace/name).chmod(0o600)
                    with self.assertRaises(ValueError):call()
            restore();self.assertEqual(call(),summary)
            # Authored helper sequence cloned from genuine typed DATA, not claimed captured helper execution.
            active=json.loads(originals[marker].split(b' ',1)[1]);helper_pid=pid+1
            pin=copy.deepcopy(active['OriginalPin']);pin['PinId']='a'*32;pin['CloseId']='b'*32;pin['OperationId']='c'*32
            for name,raw in originals.items():
                if name=='owner-nonce' or '-marker-' in name:continue
                row=json.loads(raw.split(b' ',1)[1]);row['ProcessId']=helper_pid;row['OriginalPin']=pin
                row['CaptureMonotonicTimestamp']=active['CaptureMonotonicTimestamp']+10000+(row['Occurrence']-1)*100+{'physical-opened':10,'lease-granted':20,'physical-dispose-completed':40}[row['Stage']]
                p=trace/f"{helper_pid}-{row['Occurrence']}-{row['Stage']}.json"
                p.write_bytes(('BOE_CANONICAL_LEASE_OBSERVATION '+json.dumps(row)+'\n').encode());p.chmod(0o600)
            for n,stage in enumerate(('active-received','canonical-current-generation-lease-acquired','helper-before-ready','helper-ready-written')):
                row=copy.deepcopy(active);row.update(ProcessId=helper_pid,Occurrence=n+1,Stage=stage,CaptureMonotonicTimestamp=active['CaptureMonotonicTimestamp']+10000+(0,30,50,60)[n])
                row['OriginalPin']=pin if n==0 else None
                row['OriginalClose']=None if n<2 else {**{k:pin[k] for k in ('PinId','CloseId','OperationId','Identity')},'Outcome':0,'ClosingFailed':False}
                p=trace/f"{helper_pid}-marker-{n+1}-{stage}.json";p.write_bytes(('BOE_MAIN_OPERATION_MARKER '+json.dumps(row)+'\n').encode());p.chmod(0o600)
            self.assertEqual(call()['HelperReadySequences'],1)
            cp=trace/f'{helper_pid}-marker-2-canonical-current-generation-lease-acquired.json';correct=cp.read_bytes()
            early=json.loads(correct.split(b' ',1)[1]);early['CaptureMonotonicTimestamp']=active['CaptureMonotonicTimestamp']+10001
            cp.write_bytes(('BOE_MAIN_OPERATION_MARKER '+json.dumps(early)+'\n').encode())
            with self.assertRaises(ValueError):call()
            cp.write_bytes(correct)
            (trace/f'{helper_pid}-marker-3-helper-before-ready.json').unlink()
            with self.assertRaises(ValueError):call()
            restore()
            # Actual offline freezer entrypoint, with explicitly authored settled metadata bound to copied real trace.
            wrapper=pathlib.Path(__file__).resolve().parents[3]/'specs/1515-mortal-transport-storage/manual-mm21/freeze-diagnostic-trace.py'
            wrapper_ns={'__file__':str(wrapper),'__name__':'freezer_data'}
            exec(compile(wrapper.read_text(),str(wrapper),'exec'),wrapper_ns)
            phase=pathlib.Path(td)/'phase';phase.mkdir();trace.rename(phase/'physical-trace')
            serialized_owner={**owner,'Backend':'LinuxSupervisor'}
            inputs={'launch-profile.json':{'StopNonce':nonce,'PhysicalTrace':{'Route':'external','Directory':str(phase/'physical-trace')}},'probe-result.json':{'OriginalRunningRecord':{'Identity':serialized_owner},'BasePath':owner['RootKey'],'Success':False},'rpc-journal.json':[{'Entrypoint':'client','OriginalPid':pid}]}
            digests=[]
            for name,value in inputs.items():
                raw=json.dumps(value).encode();(phase/name).write_bytes(raw);digests.append(hashlib.sha256(raw).hexdigest())
            (phase/'launch.exit').write_text('1\n');output=pathlib.Path(td)/'summary.json'
            frozen=wrapper_ns['freeze'](phase,*digests,output);self.assertFalse(frozen['RouteSuccess']);self.assertEqual(frozen['HealthyMarkers'],1)
            with self.assertRaises(FileExistsError):wrapper_ns['freeze'](phase,*digests,output)
            with self.assertRaises(ValueError):wrapper_ns['freeze'](phase,'0'*64,*digests[1:],pathlib.Path(td)/'bad.json')
            wrong=inputs['launch-profile.json'];wrong['PhysicalTrace']['Directory']=str(phase/'foreign')
            raw=json.dumps(wrong).encode();(phase/'launch-profile.json').write_bytes(raw)
            with self.assertRaises(ValueError):wrapper_ns['freeze'](phase,hashlib.sha256(raw).hexdigest(),*digests[1:],pathlib.Path(td)/'wrong-phase.json')
        for name,digest in pins.items():self.assertEqual(hashlib.sha256(pathlib.Path(name).read_bytes()).hexdigest(),digest)

class LocalTraceFreezer(unittest.TestCase):
    def test_exact_post_shutdown_local_helpers_are_separate_not_remote_receipts(self):
        actual=pathlib.Path('/workspace/shared/mm28-20261119/p01')
        outcome=pathlib.Path('/workspace/shared/relay-alternative/mortal-t034/mm28-preparation/p01-outcome.json')
        self.assertEqual(hashlib.sha256(outcome.read_bytes()).hexdigest(),'e6d57552b4f862afb753892d94bf1063b1b4437a34b444c2aebfd52745b70365')
        pins=json.loads(outcome.read_text())['Files'];sources=[*sorted((actual/'physical-trace').iterdir()),*(actual/n for n in ('launch-profile.json','probe-result.json','rpc-journal.json','launch.exit'))]
        self.assertEqual({str(p) for p in (actual/'physical-trace').iterdir()},{p for p in pins if p.startswith(str(actual/'physical-trace')+'/')})
        for path in sources:self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(),pins[str(path)])
        wrapper=pathlib.Path(__file__).resolve().parents[3]/'specs/1515-mortal-transport-storage/manual-mm21/freeze-diagnostic-trace.py'
        ns={'__file__':str(wrapper),'__name__':'local_trace_data'};exec(compile(wrapper.read_text(),str(wrapper),'exec'),ns)
        with tempfile.TemporaryDirectory() as td:
            phase=pathlib.Path(td)/'phase';phase.mkdir();trace=phase/'physical-trace';trace.mkdir(mode=0o700)
            for path in sources:
                target=trace/path.name if path.parent.name=='physical-trace' else phase/path.name
                target.write_bytes(path.read_bytes());target.chmod(0o600)
            profile=json.loads((phase/'launch-profile.json').read_text());profile['PhysicalTrace']['Directory']=str(trace)
            (phase/'launch-profile.json').write_text(json.dumps(profile))
            def invoke(name):
                digests=[hashlib.sha256((phase/n).read_bytes()).hexdigest() for n in ('launch-profile.json','probe-result.json','rpc-journal.json')]
                return ns['freeze'](phase,*digests,pathlib.Path(td)/name)
            try:summary=invoke('positive.json')
            except ValueError as failure:self.fail('actual qualified local post-shutdown shape refused: '+str(failure))
            self.assertEqual(summary['LocalPostShutdownHelpers'],2)
            self.assertEqual(summary['HealthyMarkers'],141);self.assertEqual(summary['PhysicalEvents'],7653)
            self.assertFalse(summary['ExhaustiveCoverage'])
            self.assertEqual(summary['Files'],{p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in trace.iterdir()})
            self.assertEqual(len(summary['Files']),7653+141+1)
            marker=trace/'895-marker-2-helper-before-ready.json';baseline=marker.read_bytes()
            for mode in ('pre-shutdown','incomplete','forged-null','cross-pin'):
                with self.subTest(mode=mode):
                    altered=None;old=None
                    if mode=='incomplete':marker.unlink()
                    elif mode=='pre-shutdown':
                        row=json.loads(baseline.split(b' ',1)[1]);row['ObservedAtUtc']='2026-11-19T21:54:00Z'
                        marker.write_bytes(('BOE_MAIN_OPERATION_MARKER '+json.dumps(row)+'\n').encode())
                    elif mode=='forged-null':
                        altered=next(p for p in trace.glob('*-helper-before-ready.json') if json.loads(p.read_bytes().split(b' ',1)[1])['OriginalClose'] is not None);old=altered.read_bytes()
                        row=json.loads(old.split(b' ',1)[1]);row['OriginalClose']=None;altered.write_bytes(('BOE_MAIN_OPERATION_MARKER '+json.dumps(row)+'\n').encode())
                    else:
                        pin=next(json.loads(p.read_bytes().split(b' ',1)[1])['OriginalPin'] for p in trace.glob('*-active-received.json'))
                        altered=trace/'895-1-lease-granted.json';old=altered.read_bytes();row=json.loads(old.split(b' ',1)[1]);row['OriginalPin']=pin
                        altered.write_bytes(('BOE_CANONICAL_LEASE_OBSERVATION '+json.dumps(row)+'\n').encode())
                    with self.assertRaises(ValueError):invoke(mode+'.json')
                    marker.write_bytes(baseline);marker.chmod(0o600)
                    if altered is not None:altered.write_bytes(old)
        for path in sources:self.assertEqual(hashlib.sha256(path.read_bytes()).hexdigest(),pins[str(path)])

if __name__=='__main__':
    selected=LocalTraceFreezer if sys.argv[1:]==['local-trace-freezer'] else TraceFreezer if sys.argv[1:]==['trace-freezer'] else MixedTrace if sys.argv[1:]==['mixed-trace'] else OrdinarySave if sys.argv[1:]==['ordinary-save'] else Fences
    expected=1 if selected in (MixedTrace,TraceFreezer,LocalTraceFreezer) else 8 if selected is OrdinarySave else 27
    suite=unittest.defaultTestLoader.loadTestsFromTestCase(selected);assert suite.countTestCases()==expected
    result=unittest.TextTestRunner(verbosity=2).run(suite)
    raise SystemExit(0 if result.wasSuccessful() and result.testsRun==expected and not result.skipped else 1)
