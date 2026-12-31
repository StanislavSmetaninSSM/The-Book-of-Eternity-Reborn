"""Selected guided joint final request witness controls; no native game or replay."""
import ast, copy, hashlib, json, os, tempfile, types, unittest
from pathlib import Path
import relay_phase_evidence as e

INPUT='input/turn_request.json'
MANIFEST='game_state/control/pending_turn_snapshot.json'
AUTHORITY=MANIFEST.replace('.json','.authority.json')
OCCURRENCE='game_state/control/pending_mortal_wound_occurrences.json'

def raw(value):
    return json.dumps(value,ensure_ascii=False,indent=2).encode('utf-8')

def sha(value):
    return hashlib.sha256(value).hexdigest()

class GuidedFinalRequestTests(unittest.TestCase):
    def fixture(self, root, *, already_projected=False):
        self.session=root/'game_session';self.baseline=root/'baseline';self.queue=root/'queue'
        self.folder=self.queue/('request-1-'+'a'*32);self.folder.mkdir(parents=True)
        ident={'sessionId':'s','requestId':'turn43','turnNumber':43}
        meta={'sessionId':'s','requestId':'turn42','snapshotToken':'original','turnNumber':42,'opportunityRef':'mortal_wound_'+'b'*64}
        context={'target':'вы','cause':'Прямой удар камня.','allowedLocationKinds':['anatomical','other']}
        occurrence={'sourceSessionId':'s','sourceRequestId':'turn42','sourceSnapshotToken':'original','sourceTurn':42,
                    'opportunityRef':meta['opportunityRef'],'domain':'physical','outcome':{'maximumSeverityRank':2},'safeContext':context}
        occurrence_raw=raw({'schemaVersion':1,'occurrences':[occurrence]})
        self.row={'opportunityRef':meta['opportunityRef'],'domain':'physical','maximumSeverity':'II','safeContext':copy.deepcopy(context)}
        self.seed={'kind':'linux-test-authored-qte-predecessor','setupTurn':42,'acceptedGmTurn':False,'sessionId':'s',
                   'sourceManifest':{'metadata':meta,'files':[{'path':'game_session/'+OCCURRENCE,'length':len(occurrence_raw),'sha256':sha(occurrence_raw).upper()}]}}
        self.initial={**ident,'playerAction':'treat','timestamp':'2026-12-31T00:00:00Z','mortalTreatment':{'kind':'mortal_guided_treatment_input'},
                      'progressionControl':{'currentWorldTimeInMinutes':1260,'mustEvaluateWorldProgression':False},
                      'woundOpportunities':[copy.deepcopy(self.row)] if already_projected else []}
        self.final={**copy.deepcopy(self.initial),'woundOpportunities':[copy.deepcopy(self.row)]}
        self.initial_raw=raw(self.initial);self.final_raw=raw(self.final);self.prompt=b'actual prompt'
        def write(base,name,data):
            path=base/name;path.parent.mkdir(parents=True,exist_ok=True);path.write_bytes(data)
        self.write=write
        for base in (self.session,self.baseline):
            write(base,MANIFEST,raw(ident));write(base,AUTHORITY,b'authority bytes')
        write(self.baseline,OCCURRENCE,occurrence_raw)
        self.header={'QueueId':self.folder.name,'Kind':'turn','RequestPath':INPUT,'SessionPath':str(self.session),
                     'TurnIdentity':ident,'PromptSHA256':sha(self.prompt),'RequestSHA256':sha(self.final_raw),
                     'TurnRequestSHA256':sha(self.final_raw),'Witnesses':{INPUT:sha(self.final_raw),MANIFEST:sha(raw(ident)),AUTHORITY:sha(b'authority bytes')}}
        self.publish()

    def publish(self):
        self.write(self.session,INPUT,self.final_raw)
        self.write(self.folder,'request.json',raw(self.header))
        self.write(self.folder,'prompt.txt',self.prompt)
        self.write(self.folder,'game-request.json',self.final_raw)

    def rehash(self):
        self.final_raw=raw(self.final)
        self.header['RequestSHA256']=self.header['TurnRequestSHA256']=self.header['Witnesses'][INPUT]=sha(self.final_raw)
        self.publish()

    def capture(self):
        return e.capture_guided_final_relay_request(self.initial_raw,self.queue,self.session,self.baseline,self.seed)

    def setUpRoot(self):
        temp=tempfile.TemporaryDirectory();self.addCleanup(temp.cleanup);return Path(temp.name)

    def test_final_projection_and_already_projected_are_exact(self):
        for projected in (False,True):
            with self.subTest(projected=projected):
                self.fixture(self.setUpRoot(),already_projected=projected)
                observed=self.capture()
                self.assertEqual(observed['RequestBytes'],self.final_raw)
                self.assertEqual(observed['QueueId'],self.folder.name)
                self.assertEqual(observed['PromptSHA256'],sha(self.prompt))
                dispatch={'disposition':'submission-observed','inputBindingId':'original-binding','operationKind':'turn','operationRevision':'live','contentHash':sha(b'1\n'+self.prompt).upper()}
                self.assertEqual(e.require_guided_final_relay_delivery(observed,raw(dispatch),dispatch,'original-binding'),self.final_raw)
                for key,val in [('disposition','draft-uncertain'),('operationRevision','1'),('operationKind','repair'),('inputBindingId','other'),('contentHash','wrong')]:
                    changed={**dispatch,key:val}
                    with self.subTest(key=key):
                        with self.assertRaises(ValueError):e.require_guided_final_relay_delivery(observed,raw(changed),changed,'original-binding')
                with self.assertRaises(ValueError):e.require_guided_final_relay_delivery(observed,raw({**dispatch,'other':True}),dispatch,'original-binding')

    def test_mutations_outside_the_exact_seeded_projection_refuse(self):
        for change in ('none','two','ref','domain','severity','safeContext','extra','action','timestamp','identity','control-type','control-value','treatment','duplicate','seed-raw'):
            with self.subTest(change=change):
                self.fixture(self.setUpRoot())
                if change=='none':self.final['woundOpportunities']=[]
                elif change=='two':self.final['woundOpportunities'].append(copy.deepcopy(self.row))
                elif change=='ref':self.final['woundOpportunities'][0]['opportunityRef']='other'
                elif change=='domain':self.final['woundOpportunities'][0]['domain']='spiritual'
                elif change=='severity':self.final['woundOpportunities'][0]['maximumSeverity']='III'
                elif change=='safeContext':self.final['woundOpportunities'][0]['safeContext']['cause']='other'
                elif change=='extra':self.final['woundOpportunities'][0]['unexpected']=True
                elif change=='action':self.final['playerAction']='other'
                elif change=='timestamp':self.final['timestamp']='other'
                elif change=='identity':self.final['requestId']='other'
                elif change=='control-type':self.final['progressionControl']['mustEvaluateWorldProgression']=0
                elif change=='control-value':self.final['progressionControl']['currentWorldTimeInMinutes']=1261
                elif change=='treatment':self.final['mortalTreatment']['kind']='other'
                elif change=='duplicate':self.initial_raw=self.initial_raw.replace(b'"requestId": "turn43"',b'"requestId": "turn43","requestId": "turn43"')
                elif change=='seed-raw':self.write(self.baseline,OCCURRENCE,b'{}')
                self.rehash()
                with self.assertRaises(ValueError):self.capture()

    def test_queue_and_current_witnesses_refuse_mismatch(self):
        for change in ('header-identity','header-hash','header-path','header-session','prompt','current','current-missing','baseline-manifest','current-authority','duplicate-first','foreign-first','persistent-alias'):
            with self.subTest(change=change):
                self.fixture(self.setUpRoot())
                if change=='header-identity':self.header['TurnIdentity']['requestId']='other'
                elif change=='header-hash':self.header['TurnRequestSHA256']='wrong'
                elif change=='header-path':self.header['RequestPath']='foreign'
                elif change=='header-session':self.header['SessionPath']='/other'
                elif change=='prompt':self.write(self.folder,'prompt.txt',b'wrong')
                elif change=='current':self.write(self.session,INPUT,b'{}')
                elif change=='current-missing':(self.session/INPUT).unlink()
                elif change=='baseline-manifest':self.write(self.baseline,MANIFEST,b'{}')
                elif change=='current-authority':self.write(self.session,AUTHORITY,b'other')
                elif change=='duplicate-first':(self.queue/('request-1-'+'c'*32)).mkdir()
                elif change=='foreign-first':
                    self.folder.rename(self.queue/('request-2-'+'c'*32))
                elif change=='persistent-alias':os.link(self.folder/'game-request.json',self.folder/'arbitrary-link')
                if self.folder.exists():self.write(self.folder,'request.json',raw(self.header))
                with self.assertRaises(ValueError):self.capture()

    def test_actual_driver_is_fresh_birth_only_and_joins_before_story_evidence(self):
        tree=ast.parse(Path(__file__).with_name('live-mortal-phase.py').read_text())
        assignment=next(n for n in ast.walk(tree) if isinstance(n,ast.Assign) and
            any(isinstance(t,ast.Name) and t.id=='guided_final_required' for t in n.targets))
        expr=compile(ast.Expression(assignment.value),'<actual-selection>','eval')
        original={'seed':{'kind':'linux-test-authored-qte-predecessor'},'previous':None,'route':{'Route':'birth'},
                  'expected_turn':43,'controlled_refusal':False,'joint_seed_fixture':types.SimpleNamespace(KIND='linux-test-authored-qte-predecessor')}
        self.assertTrue(eval(expr,original.copy()))
        for changes in ({'previous':{}},{'route':{'Route':'ordinary-save'}},{'expected_turn':44},
                        {'controlled_refusal':True},{'seed':{'kind':'seeded-live-mortal'}}):
            self.assertFalse(eval(expr,{**original,**changes}))
        calls={n.func.attr:n.lineno for n in ast.walk(tree) if isinstance(n,ast.Call) and isinstance(n.func,ast.Attribute)
               and n.func.attr in ('capture_guided_final_relay_request','require_guided_final_relay_delivery')}
        acceptance=next(n for n in ast.walk(tree) if isinstance(n,ast.If) and isinstance(n.test,ast.Name) and n.test.id=='accepted')
        self.assertLess(calls['capture_guided_final_relay_request'],calls['require_guided_final_relay_delivery'])
        self.assertLess(calls['require_guided_final_relay_delivery'],acceptance.lineno)
        self.assertIn('not final_request_bound',ast.unparse(acceptance.body[0]))

    def test_incomplete_atomic_publication_is_pending_but_never_final(self):
        self.fixture(self.setUpRoot())
        source=self.folder/'game-request.json';source.unlink()
        self.assertIsNone(self.capture())
        source.write_bytes(self.final_raw)
        companion=self.folder/'game-request.json.tmp.owned'
        os.link(source,companion)
        self.assertIsNone(self.capture())
        companion.unlink()
        self.assertEqual(self.capture()['RequestBytes'],self.final_raw)

if __name__=='__main__':unittest.main(verbosity=2)
