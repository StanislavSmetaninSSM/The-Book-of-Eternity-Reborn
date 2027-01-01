"""Exact fresh self-Save package placement and terminal data admission controls."""
import ast
import importlib.util
import os
from pathlib import Path
import shutil
import tempfile
import unittest
import relay_phase_evidence as evidence

spec=importlib.util.spec_from_file_location('prep',Path(__file__).with_name('prepare-mortal-live.py'))
prep=importlib.util.module_from_spec(spec);spec.loader.exec_module(prep)

class LargePriorPreparation(unittest.TestCase):
    def test_explicit_self_save_package_never_deploys_inside_world(self):
        with tempfile.TemporaryDirectory() as name:
            root=Path(name);package=root/'package';package.mkdir();(package/'file.dll').write_bytes(b'package')
            session=root/'play/game_session';session.mkdir(parents=True)
            self.assertEqual(prep.deploy_runtime(package,session,True),package)
            self.assertFalse((session/'_runtime').exists())
            self.assertEqual(evidence.self_save_runtime_root(session.parent),package)
            nested=session/'_runtime';nested.mkdir()
            with self.assertRaisesRegex(ValueError,'canonical _runtime'):
                prep.deploy_runtime(package,session,True)
            nested.rmdir()
            self.assertEqual(prep.deploy_runtime(package,session,False),nested)
            self.assertEqual(prep.relay_inventory(nested),prep.relay_inventory(package))

    def test_verify_reaches_real_source_and_output_drift_guard(self):
        # Execute the actual nested stage's verify branch. A deploy-local
        # variable must not shadow its captured owning build source pins.
        tree=ast.parse(Path(prep.__file__).read_text())
        outer=next(n for n in tree.body if isinstance(n,ast.FunctionDef) and n.name=='prepare')
        stage=next(n for n in ast.walk(outer) if isinstance(n,ast.FunctionDef) and n.name=='stage')
        wrapper=ast.parse('def bind(repo,dest,source,outputs,projects):\n    return stage').body[0]
        wrapper.body.insert(0,stage)
        module=ast.fix_missing_locations(ast.Module(body=[wrapper],type_ignores=[]))
        scope={'pins_match':prep.pins_match}
        exec(compile(module,str(prep.__file__),'exec'),scope)
        with tempfile.TemporaryDirectory() as name:
            root=Path(name);repo=root/'repo';repo.mkdir();dest=root/'fresh'
            (repo/'fixture.py').write_bytes(b'published source')
            (repo/'runtime.dll').write_bytes(b'compiled output')
            source={'fixture.py':prep.digest(repo/'fixture.py')}
            outputs={'runtime.dll':prep.digest(repo/'runtime.dll')}
            for relative in ('fixture.py','runtime.dll'):
                p=repo/relative;original=p.read_bytes();p.write_bytes(b'drift')
                with self.subTest(relative=relative),self.assertRaisesRegex(ValueError,'Closing input drift'):
                    scope['bind'](repo,dest,source,outputs,{})('verify')
                p.write_bytes(original)

    def test_real_pinned_terminal_inputs_publish_exact_new_package(self):
        # Use actual already-qualified Node and dependency files, no install, launch or API.
        repo=Path(os.environ['BOE_TEST_SOURCE_REPO'])
        inputs=prep.collect_terminal_inputs(repo,os.environ)
        with tempfile.TemporaryDirectory() as name:
            phase=Path(name)/'p01';phase.mkdir(mode=0o700)
            pins=prep.copy_terminal_inputs(repo,phase,inputs)
            pins['ConsoleRouteModuleSHA256']=prep.digest(repo/'tests/fixtures/ProductionMain/mortal_console_routes.py')
            root,node,prefix=evidence.terminal_package_preflight(phase,pins)
            self.assertEqual(root,phase/'terminal-fixture')
            self.assertEqual(prefix,phase/'terminal-deps')
            self.assertEqual(node,Path(os.environ['BOE_TERMINAL_NODE']))
            self.assertEqual(len(pins['TerminalDependencyPins']),17)
            self.assertEqual(set(pins['TerminalFixturePins']),evidence.TERMINAL_SOURCE_FILES)
            p=prefix/next(iter(pins['TerminalDependencyPins']))
            p.write_bytes(p.read_bytes()+b'drift')
            with self.assertRaisesRegex(ValueError,'dependency'):
                evidence.terminal_package_preflight(phase,pins)

    def test_unrelated_node_or_mutated_dependency_refused_before_copy(self):
        repo=Path(os.environ['BOE_TEST_SOURCE_REPO'])
        with tempfile.TemporaryDirectory() as name:
            root=Path(name);bad=root/'node';bad.write_bytes(b'unpinned')
            env=dict(os.environ,BOE_TERMINAL_NODE=str(bad))
            with self.assertRaisesRegex(ValueError,'Node pin'):
                prep.collect_terminal_inputs(repo,env)
            deps=root/'deps';shutil.copytree(Path(os.environ['BOE_TERMINAL_PREFIX']),deps)
            (deps/'extra').write_bytes(b'extra')
            env=dict(os.environ,BOE_TERMINAL_PREFIX=str(deps))
            with self.assertRaisesRegex(ValueError,'dependency'):
                prep.collect_terminal_inputs(repo,env)

if __name__=='__main__':unittest.main()
