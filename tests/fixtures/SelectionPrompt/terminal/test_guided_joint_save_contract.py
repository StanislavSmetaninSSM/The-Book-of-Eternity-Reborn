"""Cheap admission negative controls, no process/game or save replay."""
import base64, copy, unittest
from guided_joint_save_contract import SCOPE, ABSENT, OWNER, SAVE_STAGE, validate_proof, owner_semantic_digest, sha

class AdmissionTests(unittest.TestCase):
    def setUp(self):
        self.a='a'*64;self.r='b'*64
        ident={'RootKey':'/fixture'}
        self.accepted={'Success':True,'AcceptedGameTurns':1,'GenuineActionsSent':1,'AcceptedTurnNumber':43,
          'RelayExecutionClosed':True,'LogicalLifecycleVerified':True,'ShutdownAttempts':1,
          'TestAuthoredJointPredecessor':True,'ConsoleRoute':{'Route':'birth'},
          'GuidedFinalRequestCapture':{'CurrentPhysicalAndOriginalWitnessesMatched':True,'OriginalDeliveryMatched':True,'FinalRequestSHA256':'f'*64},
          'ActualRequestSHA256':'f'*64,'ActualRequest':{'turnNumber':43,'mortalTreatment':{'kind':'mortal_guided_treatment_input','selection':{'treatmentMode':'guaranteed'}},'woundOpportunities':[{}]},
          'ReviewerChoice':{'Before':False,'After':True,'ActualToggle':True},
          'Terminals':{k:{'ExitCode':0,'EOF':True,'TermiosRestored':True} for k in ('client','bridge','daemon')},
          'StoppedRecord':{'Disposition':'Stopped','Identity':ident,'StopEvidence':{'Identity':ident,'Kind':'OwnedScopeEmpty'}},
          'FinalWorldPins':{n:'c'*64 for n in SCOPE}}
        owner_raw=b'{"k":1}'
        self.accepted['FinalWorldPins'][OWNER]=sha(owner_raw)
        self.proof={'ArchiveName' :'s_20261230_204257.zip','ArchiveSHA256':'d'*64,'ArchiveBytes':1,
          'Metadata':{'turnNumber':43,'saveName':'s'},'ProtectedSHA256':self.accepted['FinalWorldPins'].copy(),
          'OwnerSemanticSHA256':owner_semantic_digest(owner_raw),'OwnerOriginalBase64':base64.b64encode(owner_raw).decode(),'Absent':list(ABSENT),
          'AcceptedProbeSHA256':self.a,'SaveDriverResultSHA256':self.r,
          'NoGameAction':True,'MainStopped':True,'PriorSaveUiSuccess':True,'SaveNormalClose':False,
          'DetachedArchiveReadback':True,'SaveDriverFailure':"TypeError('list indices must be integers or slices, not str')"}
        prefix=['Continue','local options command','Options select Save','Save Enter','fresh unique Save name','empty optional Save description']
        self.result={'Success':False,'Failure':self.proof['SaveDriverFailure'],'CleanupFailures':[],
          'GameplayInputSent':False,'NoScriptedInput':True,'Stages':[SAVE_STAGE],
          'Inputs':[{'kind':'route-key:'+n} for n in prefix]}
        self.guardian={'echild':True,'driverExitCode':1,'emergencySignals':0,'failures':0,'deadline':False}
    def validate(self):
        return validate_proof(self.proof,self.accepted,self.result,self.guardian,self.a,self.r)
    def test_detached_exact(self):
        self.assertIs(self.validate(),self.proof)
    def test_empty_or_omitted_scope_refused(self):
        for field,value in (('ProtectedSHA256',{}),('Absent',[]),('Absent',list(ABSENT[:-1])),('Absent',[*ABSENT,ABSENT[0]])):
            with self.subTest(field=field,value=value):
                original=self.proof[field];self.proof[field]=value
                with self.assertRaises(ValueError):self.validate()
                self.proof[field]=original
    def test_wrong_current_pin_and_type_refused(self):
        for field,value in (('MainStopped',1),('NoGameAction','true'),('PriorSaveUiSuccess',1),('ArchiveName','../s.zip'),('ArchiveBytes',True),('AcceptedProbeSHA256','e'*64),('OwnerSemanticSHA256','')):
            with self.subTest(field=field):
                original=self.proof[field];self.proof[field]=value
                with self.assertRaises(ValueError):self.validate()
                self.proof[field]=original
        self.proof['ProtectedSHA256'][SCOPE[0]]='0'*64
        with self.assertRaises(ValueError):self.validate()
    def test_no_failed_save_closure_promotion(self):
        self.proof['SaveNormalClose']=True;self.proof['DetachedArchiveReadback']=False
        with self.assertRaises(ValueError):self.validate()
    def test_detached_requires_exact_failure_and_no_ack(self):
        self.result['Failure']='Other failure'
        with self.assertRaises(ValueError):self.validate()
        self.result['Failure']=self.proof['SaveDriverFailure']
        self.result['Inputs'].append({'kind':'route-key:acknowledge actual Save result'})
        with self.assertRaises(ValueError):self.validate()
    def test_normal_requires_all_final_cleanup_and_guardian(self):
        self.proof['SaveNormalClose']=True;self.proof['DetachedArchiveReadback']=False
        self.result.update(Success=True,Failure=None,EOF=True,ChildRestoredConfiguredBaseline=True,OwnerRestoredOriginal=True,TerminalNormalClose=True,ChildExitCode=0,TerminalExitCode=0)
        self.result['Stages'].append('actual player prompt after Save')
        self.result['Inputs'].extend({'kind':'route-key:'+n} for n in ('acknowledge actual Save result','local options command','Options select main exit','Options Enter','main select Exit','main Exit Enter'))
        with self.assertRaises(ValueError):self.validate()
        self.guardian['driverExitCode']=0
        self.assertIs(self.validate(),self.proof)
        self.result['OwnerRestoredOriginal']=False
        with self.assertRaises(ValueError):self.validate()
    def test_owner_claim_requires_original_pinned_bytes(self):
        forged=b'{"k":2}'
        self.proof['OwnerOriginalBase64']=base64.b64encode(forged).decode()
        self.proof['OwnerSemanticSHA256']=owner_semantic_digest(forged)
        with self.assertRaises(ValueError):self.validate()
    def test_non_guided_accepted_turn_refused(self):
        self.accepted['GuidedFinalRequestCapture']['OriginalDeliveryMatched']=False
        with self.assertRaises(ValueError):self.validate()
    def retained_successor(self):
        a=self.accepted
        a['ActualRequest'].update(sessionId='session',requestId='new_original')
        a['AcceptedStory']={'requestId':'new_original','sessionGeneration':'generation','turn':43}
        a['StoppedRecord']['Identity']['GenerationId']='generation'
        a['ReviewerChoice']={'Before':True,'After':True,'ActualToggle':False,'RetainedPriorSelectedChoice':True}
        a['DiagnosticBudget']={'Profile':'guided-joint-after-held-cancel'}
        a['CancelledSuccessorAdmission']={
            'RetiredOriginal':{'sessionId':'session','requestId':'old_original','turnNumber':43},
            'RetiredRequestSHA256':'1'*64,'PriorCancellationProbeSHA256':'2'*64,
            'CurrentGenerationId':'generation','NewRequestId':'new_original','NewRequestSHA256':'f'*64,
            'ReviewReceipt':{'RequestId':'5'*32,'PacketDigest':'3'*64,'VerdictSHA256':'4'*64,
                'Verdict':'pass','ReviewedDocumentCount':40}}
    def test_exact_retained_successor_review_admitted(self):
        self.retained_successor()
        self.assertIs(self.validate(),self.proof)
    def test_retained_successor_requires_fresh_exact_bound_review(self):
        self.retained_successor()
        baseline=copy.deepcopy(self.accepted)
        paths=[(('ReviewerChoice','RetainedPriorSelectedChoice'),False),
            (('ReviewerChoice','RetainedPriorSelectedChoice'),1),
            (('ReviewerChoice','Before'),1), (('ReviewerChoice','After'),1.0),
            (('ReviewerChoice','ActualToggle'),0),
            (('CancelledSuccessorAdmission','ReviewReceipt','RequestId'),'not_a_relay_id'),
            (('DiagnosticBudget','Profile'),'guided-joint-selected-completion'),
            (('CancelledSuccessorAdmission','RetiredOriginal','requestId'),'new_original'),
            (('CancelledSuccessorAdmission','RetiredOriginal','turnNumber'),42),
            (('CancelledSuccessorAdmission','PriorCancellationProbeSHA256'),'bad'),
            (('CancelledSuccessorAdmission','CurrentGenerationId'),'other'),
            (('CancelledSuccessorAdmission','NewRequestSHA256'),'0'*64),
            (('CancelledSuccessorAdmission','ReviewReceipt','Verdict'),'uncertain'),
            (('CancelledSuccessorAdmission','ReviewReceipt','ReviewedDocumentCount'),True),
            (('CancelledSuccessorAdmission','ReviewReceipt','PacketDigest'),''),
            (('AcceptedStory','requestId'),'old_original')]
        for keys,value in paths:
            with self.subTest(keys=keys,value=value):
                self.accepted=copy.deepcopy(baseline)
                current=self.accepted
                for key in keys[:-1]:current=current[key]
                current[keys[-1]]=value
                with self.assertRaises(ValueError):self.validate()
        self.accepted=copy.deepcopy(baseline)
        del self.accepted['CancelledSuccessorAdmission']
        with self.assertRaises(ValueError):self.validate()
    def test_owner_semantic_digest_invariant_and_distinct(self):
        self.assertEqual(owner_semantic_digest(b'{"a":1,"b":2}'),owner_semantic_digest(b'{ "b": 2, "a": 1 }'))
        self.assertNotEqual(owner_semantic_digest(b'{"a":1}'),owner_semantic_digest(b'{"a":2}'))

if __name__=='__main__': unittest.main()
