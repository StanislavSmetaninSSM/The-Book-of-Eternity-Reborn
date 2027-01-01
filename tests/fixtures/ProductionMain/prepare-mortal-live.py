"""Prepare a fresh T016 package only. Never launches a client, relay or GM."""
import argparse
import base64
import hashlib
import json
import os
from pathlib import Path, PurePosixPath
import shutil
import stat
import subprocess
import time
import zipfile
import joint_seed_fixture
from streamed_live_evidence import prior_fixture_witness, prior_fixture_readback, file_witness, FileWitness, PRIOR_STORY_PATH
from relay_phase_evidence import (require_native_bootstrap_path_budget,
    relay_inventory, relay_package_preflight, strict_settings, TERMINAL_SOURCE_FILES,
    TERMINAL_NODE_SHA256S, terminal_package_preflight, self_save_runtime_root)

STAGES=('native','publish-client','publish-bridge','publish-helper','export','deploy','verify')
SEED_EXPORTS={
    'scout':'mortal-live-seed-export',
    'offscreen':'mortal-live-offscreen-seed-export',
    'offscreen-dual-due':'mortal-live-offscreen-dual-due-seed-export',
}


def digest(path):
    """Hash actual file bytes at the current freshness boundary."""
    with Path(path).open('rb') as source:
        return hashlib.file_digest(source,'sha256').hexdigest()


def safe_member(root, relative):
    """Resolve one exact relative member without following any linked component."""
    if not isinstance(relative,str):raise ValueError('Unsafe inventory path')
    name=PurePosixPath(relative)
    if not relative or name.is_absolute() or str(name)!=relative or '\\' in relative or any(x in ('.','..') for x in name.parts):
        raise ValueError('Unsafe inventory path')
    root=Path(root).absolute()
    for part in (root,*root.parents):
        if part.is_symlink():raise ValueError('Inventory link')
    path=root
    for part in name.parts:
        path=path/part
        if path.is_symlink():raise ValueError('Inventory link')
    return path


def inventory(root):
    """Return sorted exact file DATA, refusing links, special files and unsafe writes."""
    root=Path(root)
    if root.is_symlink() or not root.is_dir():raise ValueError('Inventory root/link')
    rows=[]
    for path in sorted(root.rglob('*')):
        mode=path.lstat().st_mode
        if stat.S_ISLNK(mode):raise ValueError('Inventory link')
        if mode & 0o022:raise ValueError('Unsafe writable mode')
        if stat.S_ISDIR(mode):continue
        if not stat.S_ISREG(mode):raise ValueError('Inventory special file')
        relative=path.relative_to(root).as_posix();safe_member(root,relative)
        rows.append({'path':relative,'size':path.stat().st_size,'sha256':digest(path),'mode':stat.S_IMODE(mode)})
    return rows


def pins_match(root, pins):
    """Check declared existing build members; no permission follows from these DATA."""
    if not isinstance(pins,dict) or not pins:return False
    for relative,expected in pins.items():
        path=safe_member(root,relative)
        if path.exists() and path.stat().st_mode & 0o022:raise ValueError('Unsafe writable mode')
        if not path.is_file() or not isinstance(expected,str) or len(expected)!=64 or digest(path)!=expected:return False
    return True


def admit_inputs(destination, source_root, output_root, source_pins, output_pins):
    """Refuse occupied destinations and stale explicit build inputs before writes."""
    destination=Path(destination)
    if os.path.lexists(destination):return {'admitted':False,'reason':'destination-exists'}
    safe_member(destination.parent,destination.name)
    if not pins_match(source_root,source_pins) or not pins_match(output_root,output_pins):
        return {'admitted':False,'reason':'input-drift'}
    return {'admitted':True,'reason':None}


def prepare_stages(run_stage):
    """Stop at the first unsuccessful or unsettled stage; mocks cannot issue readiness."""
    for stage in STAGES:
        result=run_stage(stage)
        if (type(result.get('exitCode')) is not int or result['exitCode']!=0 or
            any(result.get(k) is not True for k in ('settled','stdoutEof','stderrEof'))):
            return {'prepared':False,'failedStage':stage}
    return {'prepared':False,'failedStage':None} # Final real-file verifier alone issues the manifest.


def guardian_tool(repo, descriptor):
    """Verify separately bootstrapped guardian bytes/source/compiler provenance.

Bootstrap is an explicit input, not work claimed to have supervised itself.
No PID, generation or authority is imported from an earlier process.
"""
    binary=Path(descriptor['binaryPath']);provenance_path=Path(descriptor['provenancePath'])
    for path in (binary,provenance_path):
        if not path.is_absolute():raise ValueError('Guardian tool path must be absolute')
        safe_member(path.parent,path.name)
        if not path.is_file() or path.stat().st_mode & 0o022:raise ValueError('Unsafe guardian tool')
    if not os.access(binary,os.X_OK) or digest(binary)!=descriptor['binarySHA256']:raise ValueError('Guardian binary pin')
    if digest(provenance_path)!=descriptor['provenanceSHA256']:raise ValueError('Guardian provenance pin')
    provenance=strict_settings(provenance_path.read_bytes())
    source='tests/fixtures/LinuxHost/host-guardian.c'
    if digest(safe_member(repo,source))!=descriptor['sourceSHA256']:raise ValueError('Guardian source pin')
    assets=[a for a in provenance['assets'] if a.get('binary')=='host-guardian']
    if len(assets)!=1 or assets[0].get('source')!=source or assets[0].get('sourceSha256')!=descriptor['sourceSHA256'] or assets[0].get('binarySha256')!=descriptor['binarySHA256']:
        raise ValueError('Guardian provenance asset')
    invocation=Path(provenance['compiler'])
    if not invocation.is_absolute():raise ValueError('Guardian compiler invocation must be absolute')
    compiler=Path(descriptor['compilerPath']).resolve(strict=True)
    if str(compiler)!=str(invocation.resolve(strict=True)) or digest(compiler)!=descriptor['compilerSHA256']:
        raise ValueError('Guardian compiler provenance')
    if not provenance.get('flags') or subprocess.check_output([str(invocation),'--version'],text=True,timeout=10).strip()!=provenance['compilerVersion']:
        raise ValueError('Guardian compiler version/flags')
    return binary


def guardian_report_result(guardian_exit, report):
    """Interpret only the existing exact guardian report; malformed DATA is unknown."""
    if not isinstance(report,dict):return False,False
    counts=('driverExitCode','emergencySignals','failures','reaped')
    well_formed=(set(report)=={'echild','driverExitCode','emergencySignals','reaped','failures','deadline'} and
                 all(type(report.get(k)) is int for k in counts) and
                 type(report.get('deadline')) is bool and report.get('echild') is True and
                 report['reaped']>=1 and report['emergencySignals']>=0 and report['failures']>=0)
    settled=well_formed and report['failures']==0 and type(guardian_exit) is int and guardian_exit==0
    success=settled and report['driverExitCode']==0 and report['emergencySignals']==0 and report['deadline'] is False
    return settled,success


def run_owned(argv, cwd, log_root, stage, guardian, seconds=180):
    """Use the existing child-pidfd guardian, never numeric PID/group signals.

Its longer-budget switch selects only the existing deadline cap, not a game
launch. File sinks plus guardian ECHILD prove writer closure; an outer timeout
or missing/malformed report leaves settlement UNKNOWN and issues no readiness.
"""
    log_root=Path(log_root);start=time.monotonic();report_path=log_root/(stage+'.guardian.json')
    if not 0.05<=seconds<=300 or report_path.exists():raise ValueError('Guardian deadline/report path')
    if not argv or not Path(argv[0]).is_absolute() or not Path(guardian).is_absolute():raise ValueError('Absolute executable required')
    result={'exitCode':-1,'settled':False,'stdoutEof':False,'stderrEof':False,'argv':argv,'guardianReport':str(report_path)}
    env=os.environ.copy();env.update(MSBUILDDISABLENODEREUSE='1',DOTNET_CLI_USE_MSBUILD_SERVER='0')
    with (log_root/(stage+'.stdout')).open('xb') as out,(log_root/(stage+'.stderr')).open('xb') as err:
        try:
            proc=subprocess.Popen([str(guardian),'--live-turn',str(report_path),str(int(seconds*1000)),*argv],
                cwd=cwd,env=env,stdin=subprocess.DEVNULL,stdout=out,stderr=err)
            result['guardianExitCode']=proc.wait(timeout=seconds+15)
            report=strict_settings(report_path.read_bytes());result['report']=report
            settled,success=guardian_report_result(result['guardianExitCode'],report)
            result.update(exitCode=0 if success else -1,settled=settled,stdoutEof=settled,stderrEof=settled)
        except Exception as error:
            result.update(exceptionType=type(error).__name__,exception=str(error),settlement='UNKNOWN')
            # No signal fallback. Retain the report/logs and let the actual guardian
            # continue its own ownership work if its observation deadline expired.
    result['elapsedSeconds']=time.monotonic()-start
    write_diagnostic(log_root/(stage+'.outcome.json'),result)
    return result


def native_join(repo, native, commit):
    """Join actual native producer manifests to source and binary bytes."""
    provenance=strict_settings((native/'build-provenance.json').read_bytes())
    package=strict_settings((native/'package-manifest.json').read_bytes())
    assets=provenance['assets']
    expected={'boe-lineage-supervisor':'native/linux/boe-lineage-supervisor.c',
              'host-guardian':'tests/fixtures/LinuxHost/host-guardian.c'}
    if len(assets)!=2 or {a['binary']:a['source'] for a in assets}!=expected:raise ValueError('Native asset set')
    for row in assets:
        if digest(safe_member(repo,row['source']))!=row['sourceSha256'] or digest(safe_member(native,row['binary']))!=row['binarySha256']:
            raise ValueError('Native hash join')
        if not os.access(native/row['binary'],os.X_OK):raise ValueError('Native executable mode')
    supervisor=next(a for a in assets if a['binary']=='boe-lineage-supervisor')
    if (package['sourceCommit']!=commit or package['sourceSha256']!=supervisor['sourceSha256'] or
        package['binarySha256']!=supervisor['binarySha256'] or package['runtimeIdentifier']!='linux-x64' or
        package['guarantee']!='ordinary-same-namespace-lineage'):raise ValueError('Native package join')
    return inventory(native)


EVENTLOG_PACKAGE='System.Diagnostics.EventLog/8.0.0'
EVENTLOG_RESOURCE='runtimes/win/lib/net8.0/System.Diagnostics.EventLog.Messages.dll'


def eventlog_publish_asset(repo, project):
    """Verify the one net8.0 publish-only SDK copy against its restored archive."""
    assets=strict_settings(safe_member(repo,project+'/obj/project.assets.json').read_bytes())
    library=assets.get('libraries',{}).get(EVENTLOG_PACKAGE,{})
    target=assets.get('targets',{}).get('net8.0',{}).get(EVENTLOG_PACKAGE,{})
    if (library.get('path')!='system.diagnostics.eventlog/8.0.0' or library.get('type')!='package' or
            target.get('runtimeTargets',{}).get(EVENTLOG_RESOURCE)!={'assetType':'runtime','rid':'win'}):
        raise ValueError('Published EventLog resource has no exact restored runtime dependency')
    candidates=[]
    for root in assets.get('packageFolders',{}):
        if not Path(root).is_absolute():raise ValueError('Relative restored package root')
        archive=safe_member(Path(root),library['path']+'/system.diagnostics.eventlog.8.0.0.nupkg')
        if archive.is_file():
            content=strict_settings(safe_member(archive.parent,'.nupkg.metadata').read_bytes())
            sidecar=safe_member(archive.parent,archive.name+'.sha512')
            feed_root=Path(content.get('source',''))
            if not feed_root.is_absolute():raise ValueError('EventLog package must be restored from the local offline feed')
            feed_archive=safe_member(feed_root,archive.name)
            archive_bytes=archive.read_bytes()
            archive_sha=base64.b64encode(hashlib.sha512(archive_bytes).digest()).decode('ascii')
            # NuGet's signed-content hash is not the SHA512 of the zipped archive.
            if (content.get('contentHash')!=library.get('sha512') or sidecar.read_text().strip()!=archive_sha or
                    feed_archive.read_bytes()!=archive_bytes):
                raise ValueError('Restored EventLog package does not agree with the offline feed and recorded hashes')
            with zipfile.ZipFile(archive) as package:
                if package.namelist().count(EVENTLOG_RESOURCE)!=1:raise ValueError('Restored EventLog resource is ambiguous')
                candidates.append(hashlib.sha256(package.read(EVENTLOG_RESOURCE)).hexdigest())
    if len(candidates)!=1:raise ValueError('Restored EventLog package must resolve exactly once')
    return candidates[0]


def published_join(repo, published, project, output_pins, native):
    """Bind every published member to its owning build output or fresh native input.

These executable SDK projects have no publish-only managed transform under
--no-build. Additional inputs are the two explicitly injected native Content
members and one SDK runtime resource independently joined to its restored archive.
Unexpected publish-generated files fail closed rather than being self-pinned.
"""
    prefix=project+'/bin/Debug/net8.0/'
    expected={name[len(prefix):]:value for name,value in output_pins.items() if name.startswith(prefix)}
    if not expected:raise ValueError('Missing producer inventory')
    for name in ('boe-lineage-supervisor','package-manifest.json'):
        expected['runtimes/linux-x64/native/'+name]=digest(native/name)
    rows=inventory(published)
    actual={row['path']:row['sha256'] for row in rows}
    if EVENTLOG_RESOURCE in actual and EVENTLOG_RESOURCE not in expected:
        expected[EVENTLOG_RESOURCE]=eventlog_publish_asset(repo,project)
    if actual!=expected:raise ValueError('Published producer copy mismatch: '+project)
    return rows


def copied_source_join(source, copied):
    """Require copied relay DATA to match the actual tracked-source tree exactly."""
    expected={row['path']:row['sha256'] for row in inventory(source)}
    actual={row['path']:row['sha256'] for row in inventory(copied)}
    if not expected or actual!=expected:raise ValueError('Relay source copy mismatch')


def write_diagnostic(path, payload):
    """Persist one owned stage/terminal outcome outside Git, never readiness."""
    with Path(path).open('x') as stream:json.dump(payload,stream,indent=2)


def private_tree(root):
    """Restrict newly owned output trees, retaining executable file bits only."""
    for path in [Path(root),*Path(root).rglob('*')]:
        if path.is_symlink():raise ValueError('Output link')
        path.chmod(0o700 if path.is_dir() or path.stat().st_mode & 0o111 else 0o600)


def install_fixture_prior_history(source,session):
    """Copy only into an absent history path in an already owned test session."""
    source=Path(source);target=Path(session)/'game_state/world/mortal_living_world_history.json'
    if not source.is_file() or source.is_symlink():raise ValueError('Invalid prior fixture source')
    with source.open('rb') as source_stream,target.open('xb') as output_stream:
        shutil.copyfileobj(source_stream,output_stream,65536)
    def physical(path):
        with path.open('rb') as stream:return hashlib.file_digest(stream,'sha256').hexdigest()
    expected=physical(source)
    if physical(target)!=expected:raise ValueError('Fixture prior history copy mismatch')
    return {'sourceSHA256':expected,'sourceBytes':target.stat().st_size,
            'path':'game_state/world/mortal_living_world_history.json','syntheticPriorDataOnly':True}


def deploy_runtime(package,session,self_save):
    """The explicit active-Load route uses the sibling only; default unchanged."""
    package=Path(package);session=Path(session)
    if type(self_save) is not bool:raise ValueError('Exact runtime placement mode required')
    if self_save:
        if self_save_runtime_root(session.parent)!=package:
            raise ValueError('Unexpected self-Save runtime package')
        return package
    nested=session/'_runtime'
    shutil.copytree(package,nested)
    return nested


def collect_terminal_inputs(repo,env):
    """Pin the known terminal source, releases and actual Node before destination writes."""
    try:
        node=Path(env['BOE_TERMINAL_NODE']);prefix=Path(env['BOE_TERMINAL_PREFIX'])
    except KeyError as error:raise ValueError('Explicit terminal Node and dependency prefix required') from error
    if not node.is_absolute() or not prefix.is_absolute() or not safe_member(node.parent,node.name).is_file():
        raise ValueError('Terminal Node pin/path differs')
    node_sha=digest(node)
    if node_sha not in TERMINAL_NODE_SHA256S or not os.access(node,os.X_OK):raise ValueError('Terminal Node pin differs')
    root=Path(repo)/'tests/fixtures'
    sources={name:digest(safe_member(root,name)) for name in sorted(TERMINAL_SOURCE_FILES)}
    provenance=strict_settings(safe_member(root,'SelectionPrompt/terminal/provenance.json').read_bytes())
    if set(provenance)!={'@xterm/headless','@xterm/addon-unicode11'} or provenance['@xterm/headless']['version']!='6.0.0' or provenance['@xterm/addon-unicode11']['version']!='0.9.0':
        raise ValueError('Terminal dependency release differs')
    expected={name:hash for value in provenance.values() for name,hash in value['files'].items()}
    actual={row['path']:row['sha256'] for row in inventory(prefix)}
    if len(expected)!=17 or actual!=expected:raise ValueError('Terminal dependency inventory differs')
    return {'Sources':sources,'Dependencies':expected,'Node':str(node),'NodeSHA256':node_sha,'Prefix':str(prefix)}


def copy_terminal_inputs(repo,phase,inputs):
    """Copy only independently pinned DATA into fresh private roots."""
    source_root=Path(repo)/'tests/fixtures';prefix=Path(inputs['Prefix']);phase=Path(phase)
    def copy(root,target,pins):
        target.mkdir(mode=0o700)
        for name,expected in pins.items():
            source=safe_member(root,name)
            if digest(source)!=expected:raise ValueError('Terminal input drift')
            output=safe_member(target,name);output.parent.mkdir(parents=True,exist_ok=True)
            with source.open('rb') as src,output.open('xb') as dst:shutil.copyfileobj(src,dst,256*1024)
            output.chmod(0o700 if source.stat().st_mode&0o111 else 0o600)
            if digest(output)!=expected:raise ValueError('Terminal copy drift')
        rows=inventory(target)
        return {r['path']:r['mode'] for r in rows}
    sources=inputs['Sources'];dependencies=inputs['Dependencies']
    source_modes=copy(source_root,phase/'terminal-fixture',sources)
    dep_modes=copy(prefix,phase/'terminal-deps',dependencies)
    return {'TerminalFixturePins':sources,'TerminalFixtureModes':source_modes,
            'TerminalDependencyPins':dependencies,'TerminalDependencyModes':dep_modes,
            'TerminalNodePath':inputs['Node'],'TerminalNodeSHA256':inputs['NodeSHA256']}


def prepare(repo, destination, build_manifest, seed_scenario="scout", *, fixture_prior_history=None, joint_seed_result=None, fixture_prior_story=None):
    """Coordinate real publication/export once; write final readiness only after joins."""
    repo=Path(repo).absolute();dest=Path(destination).absolute();build_path=Path(build_manifest).absolute()
    if seed_scenario not in SEED_EXPORTS:raise ValueError('Unknown Mortal setup scenario')
    if joint_seed_result is not None and (seed_scenario!='scout' or fixture_prior_history is not None):raise ValueError('Joint setup is a separate explicit fixture')
    joint_seed=joint_seed_result is not None
    if fixture_prior_history is not None:
        prior_history=Path(fixture_prior_history).absolute()
        if seed_scenario!="offscreen-dual-due" or not prior_history.is_file() or prior_history.is_symlink():
            raise ValueError('Explicit prior history is limited to a fresh offscreen-dual-due fixture')
    else:prior_history=None
    if fixture_prior_story is not None:
        prior_story=Path(fixture_prior_story).absolute()
        if seed_scenario!='scout' or joint_seed or prior_history is not None or prior_story.is_symlink() or not prior_story.is_file():
            raise ValueError('Large prior story requires a fresh explicit scout setup')
        prior_story_proof=prior_fixture_witness(prior_story)
    else:prior_story=None;prior_story_proof=None
    terminal_inputs=collect_terminal_inputs(repo,os.environ) if prior_story is not None else None
    build_raw=build_path.read_bytes();build=strict_settings(build_raw)
    if build.get('configuration')!='Debug' or build.get('framework')!='net8.0' or not build.get('toolVersions'):
        raise ValueError('Owning build configuration/tool versions required')
    commit=subprocess.check_output(['git','rev-parse','HEAD'],cwd=repo,text=True,timeout=10).strip()
    if commit!=build['sourceCommit']:raise ValueError('Owning build checkout HEAD mismatch')
    published=build.get('publishedCheckpoint','')
    if len(published)!=40 or any(c not in '0123456789abcdef' for c in published):raise ValueError('Published checkpoint required separately')
    dirty=subprocess.check_output(['git','status','--porcelain'],cwd=repo,text=True,timeout=10).splitlines()
    guardian=guardian_tool(repo,build['guardianTool'])
    source=build['sourcePins'];outputs=build['outputPins']
    tracked=subprocess.check_output(['git','ls-files','-z'],cwd=repo,timeout=10).decode().split('\0')
    tracked={name for name in tracked if name and (repo/name).is_file()}
    if set(source)!=tracked:raise ValueError('Owning build must pin the complete tracked source set')
    for project in ('BookOfEternityClient','BookOfEternityGMBridge','BookOfEternityClient.TestSupport'):
        directory=repo/project/'bin/Debug/net8.0'
        if not directory.is_dir():raise ValueError('Missing owning project outputs')
        for row in inventory(directory):
            name=(directory/row['path']).relative_to(repo).as_posix()
            if outputs.get(name)!=row['sha256']:raise ValueError('Incomplete owning output inventory')
    for tool,argv in {'dotnet':['dotnet','--version'],'pwsh':['pwsh','--version'],'cc':['cc','--version']}.items():
        actual=subprocess.check_output(argv,cwd=repo,timeout=10,text=True).strip()
        if build['toolVersions'].get(tool)!=actual:raise ValueError('Tool version drift: '+tool)
    if admit_inputs(dest,repo,repo,source,outputs)['admitted'] is not True:raise ValueError('Preparation input refusal')
    require_native_bootstrap_path_budget(dest/'p01'/'tmp')
    if not dest.parent.is_dir() or dest.parent.stat().st_mode & 0o022:raise ValueError('Unsafe destination parent')
    old_umask=os.umask(0o077);owned=False
    try:
        dest.mkdir(mode=0o700);owned=True;logs=dest/'logs';logs.mkdir();native=dest/'native';package=dest/'package'
        helper=dest/'receipt-helper';phase=dest/'p01';phase.mkdir();seed_path=dest/'seed-manifest.json'
        driver=repo/'tests/fixtures/ProductionMain/live-mortal-phase.py';evidence=driver.with_name('relay_phase_evidence.py')
        projects={'publish-client':('BookOfEternityClient',package/'BookOfEternityClient'),
                  'publish-bridge':('BookOfEternityGMBridge',package/'BookOfEternityGMBridge'),
                  'publish-helper':('BookOfEternityClient.TestSupport',helper)}
        outcomes={};verified={}
        executables={name:shutil.which(name) for name in ('dotnet','pwsh')}
        if not all(executables.values()):raise ValueError('Required executable missing')
        def stage(name):
            if name=='native':argv=['pwsh','-NoProfile','-File',str(repo/'scripts/build-linux-supervisor.ps1'),'-OutputDirectory',str(native),'-IncludeHostGuardian']
            elif name in projects:
                project,target=projects[name]
                argv=['dotnet','publish',str(repo/project/(project+'.csproj')),'-c','Debug','--no-build','--no-restore',
                      '-p:BoeNativePackageDirectory='+str(native),'-p:BoeRequireNativePackage=true','-maxcpucount:1',
                      '-nodeReuse:false','-p:UseSharedCompilation=false','-o',str(target)]
            elif name=='export' and joint_seed:
                joint_seed_fixture.export(joint_seed_result,dest/'play',seed_path)
                return {'exitCode':0,'settled':True,'stdoutEof':True,'stderrEof':True}
            elif name=='export':argv=['dotnet',str(helper/'BookOfEternityClient.TestSupport.dll'),SEED_EXPORTS[seed_scenario],str(dest/'play'),str(repo/'FileSystemExample/game_session'),str(seed_path)]
            else:
                session=dest/'play/game_session'
                if name=='deploy':
                    seed=strict_settings(seed_path.read_bytes())
                    if not joint_seed and (seed.get('acceptedGmTurn') is not False or seed.get('validationIssues')!=0 or seed.get('setupTurn')!=41):raise ValueError('Seed export contract')
                    if (session/'_runtime').exists():raise ValueError('Unexpected pre-deploy runtime')
                    if prior_history is not None:
                        # This is synthetic prior DATA in a newly owned test
                        # session, not a native accepted turn. Record exact
                        # bytes before the ordinary client later validates it.
                        verified['fixturePriorHistory']=install_fixture_prior_history(prior_history,session)
                    if prior_story is not None:
                        target=session/PRIOR_STORY_PATH
                        if target.exists() or target.is_symlink():raise ValueError('Fresh large prior story path already exists')
                        with prior_story.open('rb') as prior_stream, target.open('xb') as output:
                            shutil.copyfileobj(prior_stream,output,256*1024)
                        if file_witness(prior_story)!=FileWitness(prior_story_proof['Length'],prior_story_proof['SHA256']):
                            raise ValueError('Independent prior fixture source changed during copy')
                        verified['fixturePriorStory']=prior_fixture_readback(session,prior_story_proof)
                    runtime=deploy_runtime(package,session,prior_story_proof is not None)
                    shutil.copytree(repo/'tools/gm-relay',phase/'relay')
                    terminal_pins=copy_terminal_inputs(repo,phase,terminal_inputs) if terminal_inputs is not None else {}
                    (phase/'empty-user.npmrc').write_bytes(b'');(phase/'empty-global.npmrc').write_bytes(b'')
                    private_tree(dest)
                    pins={'RuntimePins':relay_inventory(runtime),'RelayPins':relay_inventory(phase/'relay'),
                          'ReceiptHelperPins':relay_inventory(helper),'DriverSHA256':digest(driver),
                          'EvidenceModuleSHA256':digest(evidence),'ConsoleRouteModuleSHA256':digest(driver.with_name('mortal_console_routes.py'))}
                    if prior_story_proof is not None:
                        pins['LargePriorStory']=prior_story_proof
                        pins['StreamedEvidenceModuleSHA256']=digest(driver.with_name('streamed_live_evidence.py'))
                        pins.update(terminal_pins)
                        terminal_package_preflight(phase,pins)
                    if joint_seed:
                        pins['JointSeedModuleSHA256']=digest(driver.with_name('joint_seed_fixture.py'))
                        pins['JointSeedDescriptorSHA256']=digest(seed_path)
                    (phase/'relay-phase-package.json').write_text(json.dumps(pins,indent=2)+'\n')
                else:
                    if not pins_match(repo,source) or not pins_match(repo,outputs):raise ValueError('Closing input drift')
                    for project,target in projects.values():published_join(repo,target,project,outputs,native)
                    copied_source_join(repo/'tools/gm-relay',phase/'relay')
                    runtime=self_save_runtime_root(session.parent) if prior_story_proof is not None else session/'_runtime'
                    if runtime!=package and inventory(package)!=inventory(runtime):raise ValueError('Runtime deployment drift')
                    deployed_manifest,_=relay_package_preflight(phase,runtime,driver)
                    if prior_story_proof is not None:terminal_package_preflight(phase,deployed_manifest)
                    if strict_settings((phase/'relay-phase-package.json').read_bytes())['ReceiptHelperPins']!=relay_inventory(helper):raise ValueError('Helper deployment drift')
                    if prior_story_proof is not None:prior_fixture_readback(session,prior_story_proof)
                    if joint_seed:joint_seed_fixture.validate_deployed(strict_settings(seed_path.read_bytes()),dest/'play')
                    for folder in ('input','ready') if joint_seed else ('input','output','ready'):
                        path=session/folder
                        if path.is_file() or (path.is_dir() and any(path.iterdir())):raise ValueError('Unexpected runtime contents')
                    for path in ('queue','game_state/control/pending_turn_snapshot','game_state/control/pending_turn_snapshot.json','game_state/control/pending_turn_snapshot.authority.json','game_state/control/gm_bridge_status.json','game_state/control/validation_repair_request.json','game_state/control/gm_turn_helper.bootstrap.ps1'):
                        if (session/path).exists():raise ValueError('Unexpected live artifact')
                    if (dest/'play/.boe_runtime/gm-runs').exists() or (phase/'queue').exists():raise ValueError('Unexpected owner/queue')
                    verified.update(native=native_join(repo,native,commit),runtime=inventory(package),helper=inventory(helper),relay=inventory(phase/'relay'),seed=inventory(session))
                return {'exitCode':0,'settled':True,'stdoutEof':True,'stderrEof':True}
            argv[0]=executables[argv[0]]
            result=run_owned(argv,repo,logs,name,guardian);outcomes[name]=result
            if name=='native' and result['exitCode']==0:native_join(repo,native,commit)
            return result
        def observed_stage(name):
            try:
                result=stage(name)
                outcomes[name]=result
                if not (logs/(name+'.outcome.json')).exists():write_diagnostic(logs/(name+'.outcome.json'),result)
                return result
            except BaseException as error:
                failure={'stage':name,'exceptionType':type(error).__name__,'exception':str(error),'prepared':False}
                try:
                    path=logs/(name+'.exception.json')
                    write_diagnostic(path,failure)
                except Exception as diagnostic_error:error.add_note('Diagnostic write failed: '+str(diagnostic_error))
                raise
        result=prepare_stages(observed_stage)
        if result['failedStage'] is not None:raise ValueError('Preparation failed: '+result['failedStage'])
        manifest={'schemaVersion':1,'kind':'mortal-live-preparation','prepared':True,'checkoutHead':commit,'publishedCheckpoint':published,'checkoutChanges':dirty,
                  'configuration':'Debug','framework':'net8.0','toolVersions':build['toolVersions'],'guardianBootstrap':build['guardianTool'],
                  'seedScenario':joint_seed_fixture.KIND if joint_seed else seed_scenario,
                  'owningBuildManifest':str(build_path),'owningBuildManifestSHA256':hashlib.sha256(build_raw).hexdigest(),
                  'sourcePins':source,'outputPins':outputs,'inventories':verified,'stages':outcomes,
                  'seedManifestSHA256':digest(seed_path),'packageManifestSHA256':digest(phase/'relay-phase-package.json')}
        with (dest/'preparation.json').open('x') as stream:json.dump(manifest,stream,indent=2)
        return manifest
    except BaseException as error:
        if owned:
            try:write_diagnostic(dest/'preparation-failed.json',{'prepared':False,'exceptionType':type(error).__name__,'exception':str(error)})
            except Exception as diagnostic_error:error.add_note('Terminal diagnostic write failed: '+str(diagnostic_error))
        raise
    finally:os.umask(old_umask)

if __name__=='__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--repo',required=True);parser.add_argument('--destination',required=True);parser.add_argument('--build-manifest',required=True)
    parser.add_argument('--seed-scenario', choices=SEED_EXPORTS, default='scout')
    parser.add_argument('--fixture-prior-history',help='Synthetic prior receipt file for a fresh offscreen-dual-due test only')
    parser.add_argument('--joint-seed-result',help='Qualified Linux QTE42 test setup result, not a prior native relay turn')
    parser.add_argument('--fixture-prior-story',help='Explicit independently generated earlier-incarnation story for fresh #1597 scout fixture')
    args=parser.parse_args();prepare(args.repo,args.destination,args.build_manifest,args.seed_scenario,fixture_prior_history=args.fixture_prior_history,joint_seed_result=args.joint_seed_result,fixture_prior_story=args.fixture_prior_story)
