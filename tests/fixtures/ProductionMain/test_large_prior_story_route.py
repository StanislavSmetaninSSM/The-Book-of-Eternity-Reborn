"""Bounded real-file controls for the explicitly large prior-story route."""
import ast
import copy
import importlib.util
import io
import json
from pathlib import Path
import tempfile
import unittest
import zipfile
import relay_phase_evidence as evidence
from streamed_live_evidence import PRIOR_STORY_PATH, prior_fixture_witness

spec = importlib.util.spec_from_file_location('self_save_test', Path(__file__).with_name('test-self-save-load-turn.py'))
baseline = importlib.util.module_from_spec(spec)
spec.loader.exec_module(baseline)

class LargePriorStoryRoute(unittest.TestCase):
    def setup_fixture(self, root):
        session, story, queue = baseline.SelfSaveLoadTurn().snapshot_fixture(root)
        prior = session / PRIOR_STORY_PATH
        prior.write_text(json.dumps({'turn': 40, 'realm':'Mortal World',
                         'player':'[SYNTHETIC PRIOR HISTORY ONLY]', 'narrative':'Earlier events.'})+'\n')
        return session, story, queue, prior, prior_fixture_witness(prior)

    def test_explicit_profile_only_and_exact_readback(self):
        with tempfile.TemporaryDirectory() as name:
            session, story, queue, prior, witness = self.setup_fixture(Path(name))
            with self.assertRaisesRegex(ValueError,'inventory'):
                evidence.self_save_load_snapshot(session,story,queue)
            snapshot = evidence.self_save_load_snapshot(session,story,queue,witness)
            self.assertEqual(snapshot['LargePriorStory'], witness)
            self.assertNotIn(PRIOR_STORY_PATH,snapshot['Files'])
            foreign=prior.with_name('mortal_life_3.jsonl')
            foreign.write_bytes(b'{}\n')
            with self.assertRaisesRegex(ValueError,'inventory'):
                evidence.self_save_load_snapshot(session,story,queue,witness)
            foreign.unlink()
            prior.write_bytes(prior.read_bytes().replace(b'Earlier',b'Changed'))
            with self.assertRaisesRegex(ValueError,'bytes differ'):
                evidence.self_save_load_snapshot(session,story,queue,witness)
            prior.unlink()
            with self.assertRaisesRegex(ValueError,'inventory'):
                evidence.self_save_load_snapshot(session,story,queue,witness)

    def test_actual_driver_prior_branch_binds_existing_witness(self):
        tree=ast.parse(Path(__file__).with_name('live-mortal-phase.py').read_text())
        branch=next(n for n in tree.body if isinstance(n,ast.If) and ast.unparse(n.test)=="'LargePriorStory' in trace_profile" and any(isinstance(x,ast.Name) and x.id=='all_entries' for x in ast.walk(n)))
        with tempfile.TemporaryDirectory() as name:
            session,story,queue,prior,witness=self.setup_fixture(Path(name))
            ns={'trace_profile':{'LargePriorStory':witness},'route':{'Route':'self-save-load-turn'},
                'previous':None,'restored_diagnostic':False,'cold_loaded':False,
                'phase_evidence':evidence,'session':session,'large_prior_launch':witness,
                'story_before':story.read_bytes(),'json':json}
            exec(compile(ast.Module(body=[branch],type_ignores=[]),'actual prior branch','exec'),ns)
            self.assertEqual([row['turn'] for row in ns['all_entries']],[41,40])

    def test_actual_startup_wait_keeps_default_and_allows_large_prior(self):
        tree=ast.parse(Path(__file__).with_name('live-mortal-phase.py').read_text())
        call=next(n for n in ast.walk(tree) if isinstance(n,ast.Expr)
                  and isinstance(n.value,ast.Call) and isinstance(n.value.func,ast.Name)
                  and n.value.func.id=='until' and len(n.value.args)==3
                  and isinstance(n.value.args[2],ast.Constant)
                  and n.value.args[2].value=='actual startup Continue menu')
        with tempfile.TemporaryDirectory() as name:
            *_,witness=self.setup_fixture(Path(name))
            for profile,expected in ((None,12),(witness,60)):
                calls=[]
                def startup_main(cut,selected):
                    calls.append((cut,selected));return True
                def until(predicate,seconds,label):
                    self.assertTrue(predicate())
                    self.assertEqual(seconds,expected)
                    self.assertEqual(label,'actual startup Continue menu')
                ns={'until':until,'startup_main':startup_main,'large_prior_launch':profile}
                with self.subTest(prior=profile is not None):
                    exec(compile(ast.Module(body=[call],type_ignores=[]),'actual startup wait','exec'),ns)
                    self.assertEqual(calls,[(0,0)])

    def test_launch_requires_exact_package_and_parsed_prior(self):
        with tempfile.TemporaryDirectory() as name:
            root=Path(name);out=root/'p01';out.mkdir()
            session,story,queue,prior,witness=self.setup_fixture(root/'play')
            seed=root/'seed-manifest.json'
            helper=root/'receipt-helper/BookOfEternityClient.TestSupport.dll'
            seed_raw=json.dumps({'kind':'seeded-live-mortal','basePath':str(root/'play')}).encode()
            action=b'one action'
            profile={'Route':'self-save-load-turn','ExpectedTurn':42,'PreviousResult':None,
                       'PreviousSHA256':None,'SeedSHA256':evidence.sha(seed_raw),
                       'ActionSHA256':evidence.sha(action),'LargePriorStory':witness}
            package={'LargePriorStory':witness,
                     'StreamedEvidenceModuleSHA256':evidence.sha(Path(evidence.__file__).with_name('streamed_live_evidence.py').read_bytes())}
            pin=out/'relay-phase-package.json';pin.write_text(json.dumps(package))
            check=lambda: evidence.require_self_save_launch(out,seed,seed_raw,action,helper,profile,None,0)
            self.assertEqual(check(),witness)
            for changed in (dict(package,StreamedEvidenceModuleSHA256='0'*64),
                            dict(package,LargePriorStory=dict(witness,Rows=999))):
                pin.write_text(json.dumps(changed))
                with self.assertRaisesRegex(ValueError,'not bound'):check()
            pin.write_text(json.dumps(package))
            prior.write_bytes(prior.read_bytes().replace(b'Earlier',b'Changed'))
            with self.assertRaisesRegex(ValueError,'bytes differ'):check()

    def test_full_manifest_cannot_substitute_prior_bytes(self):
        with tempfile.TemporaryDirectory() as name:
            session,story,queue,prior,witness=self.setup_fixture(Path(name))
            snapshot=evidence.self_save_load_snapshot(session,story,queue,witness)
            def archive(prior_raw):
                payload={p:bytes.fromhex(v) for p,v in snapshot['Files'].items() if v is not None}
                payload['config.json']=bytes.fromhex(snapshot['ConfigRawHex'])
                payload['save_metadata.json']=json.dumps({'saveName':'s','turnNumber':41}).encode()
                if prior_raw is not None: payload[PRIOR_STORY_PATH]=prior_raw
                entries=[{'path':p,'length':len(b),'sha256':evidence.sha(b)} for p,b in payload.items()]
                result=io.BytesIO()
                with zipfile.ZipFile(result,'w') as z:
                    for p,b in payload.items(): z.writestr(p,b)
                    z.writestr('save_manifest.json',json.dumps({'schemaVersion':1,'algorithm':'SHA-256','entries':entries}))
                return result.getvalue()
            raw=prior.read_bytes()
            self.assertEqual(evidence.verify_self_save_archive(archive(raw),snapshot)['LargePriorStoryVerified'],witness)
            with self.assertRaisesRegex(ValueError,'large prior story differs'):
                evidence.verify_self_save_archive(archive(raw.replace(b'Earlier',b'Changed')),snapshot)
            with self.assertRaisesRegex(ValueError,'large prior story absent'):
                evidence.verify_self_save_archive(archive(None),snapshot)

    def test_final_prior_proof_is_joined_to_profile_and_final_disk(self):
        expected,doc,value=baseline.SelfSaveLoadTurn().completed()
        with tempfile.TemporaryDirectory() as name:
            *_,witness=self.setup_fixture(Path(name))
        proof=value['SelfSaveLoadProof']
        for key in ('Before','AfterSave','AfterLoad','PreActionReadback'):
            proof[key]['LargePriorStory']=copy.deepcopy(witness)
        proof['ArchiveContentProof']['LargePriorStoryVerified']=copy.deepcopy(witness)
        value['PhasePackage']={'LargePriorStory':copy.deepcopy(witness)}
        value['FinalWorldPins'][PRIOR_STORY_PATH]=witness['SHA256']
        prove=lambda v:evidence.relay_self_save_load_turn_cleanup_proved(v,baseline.load_data.wire(doc),0,expected)
        self.assertTrue(prove(value))
        for defect in ('archive','profile','disk','extra-story'):
            fresh=copy.deepcopy(value)
            if defect=='archive':fresh['SelfSaveLoadProof']['ArchiveContentProof']['LargePriorStoryVerified']['SHA256']='0'*64
            if defect=='profile':fresh['PhasePackage']['LargePriorStory']['Length']+=1
            if defect=='disk':fresh['FinalWorldPins'][PRIOR_STORY_PATH]='0'*64
            if defect=='extra-story':fresh['FinalWorldPins']['stories/mortal_life_3.jsonl']='0'*64
            with self.subTest(defect=defect):self.assertFalse(prove(fresh))

if __name__=='__main__':unittest.main()
