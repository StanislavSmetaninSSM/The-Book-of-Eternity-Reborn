"""Detached Linux test-authored QTE42 setup, not a prior live GM relay turn."""
import hashlib
import json
import shutil
import stat
from pathlib import Path, PurePosixPath

KIND = 'linux-test-authored-qte-predecessor'
OUTPUTS = {'game_session/output/narrative_response.json',
           'game_session/output/debug_logs.json',
           'game_session/output/interface_updates.json'}
STORY = 'game_session/stories/mortal_life_2.jsonl'
OCCURRENCE = 'game_session/game_state/control/pending_mortal_wound_occurrences.json'
GENERATION = '.boe_runtime/session-generation/current.json'

def digest(raw):
    return hashlib.sha256(raw).hexdigest()

def require(condition, message):
    if not condition:
        raise ValueError(message)

def strict(raw):
    def object_pairs(pairs):
        result = {}
        for key, value in pairs:
            require(key not in result, 'Duplicate joint fixture key')
            result[key] = value
        return result
    return json.loads(raw.decode('utf-8-sig'), object_pairs_hook=object_pairs)

def safe_name(name):
    require(isinstance(name, str) and name and '\\' not in name and
            not PurePosixPath(name).is_absolute() and str(PurePosixPath(name)) == name and
            all(part not in ('.','..') for part in PurePosixPath(name).parts),
            'Invalid joint fixture path')
    require(name in ('.boe_runtime','.boe_runtime/session-generation',GENERATION,'game_session')
            or name.startswith('game_session/'), 'Unexpected joint fixture root')
    return name

def inventory(root, deployed=False):
    root = Path(root)
    require(root.is_dir() and not any(p.is_symlink() for p in (root,*root.parents)), 'Linked joint fixture root')
    files = {}; directories = set()
    pending = [root]
    while pending:
        for path in pending.pop().iterdir():
            relative = path.relative_to(root).as_posix()
            mode = path.lstat().st_mode
            if deployed and relative == 'game_session/_runtime':
                require(stat.S_ISDIR(mode), 'Runtime deployment is not an ordinary directory')
                continue
            safe_name(relative)
            if stat.S_ISDIR(mode):
                directories.add(relative); pending.append(path)
            elif stat.S_ISREG(mode):
                raw = path.read_bytes()
                files[relative] = (len(raw),digest(raw))
            else:
                raise ValueError('Linked or special joint fixture member')
    return directories, files

def expected_inventory(manifest):
    require(manifest.get('version') == 1, 'Joint fixture manifest version')
    dirs = [safe_name(p) for p in manifest['directories']]
    rows = manifest['files']; names = [safe_name(row['path']) for row in rows]
    require(len(dirs)==len(set(dirs)) and len(names)==len(set(names)), 'Duplicate joint inventory')
    expected = {row['path']:(row['length'],row['sha256'].lower()) for row in rows}
    require(GENERATION in expected and not any(p.startswith('.boe_runtime/') and p != GENERATION for p in expected),
            'Joint source contains runtime authority other than generation')
    require({p for p in expected if p.startswith('game_session/output/')} == OUTPUTS,
            'Unexpected prior output inventory')
    require(not any(p.startswith(('game_session/input/','game_session/ready/','game_session/_runtime/'))
                    or p.startswith('game_session/game_state/control/pending_turn_snapshot')
                    for p in expected), 'Joint source contains pending ordinary work')
    return set(dirs), expected

def validate_world(root, manifest, deployed=False):
    root = Path(root)
    require(inventory(root,deployed) == expected_inventory(manifest), 'Joint fixture inventory/hash drift')
    meta = manifest['metadata']
    require(meta['turnNumber']==42 and digest((root/GENERATION).read_bytes())==meta['generationSha256'].lower(),
            'Joint source generation/turn mismatch')
    raw = (root/STORY).read_bytes()
    rows = [json.loads(line) for line in raw.decode('utf-8-sig').splitlines() if line.strip()]
    require(len(rows)==1 and rows[0]['turn']==42 and rows[0]['realm']=='Mortal World', 'Joint source story mismatch')
    session = strict((root/'game_session/game_state/history/chat_log.json').read_bytes())
    require(session['sessionId']==meta['sessionId'],'Joint source session mismatch')
    occurrences = strict((root/OCCURRENCE).read_bytes())['occurrences']
    require(len(occurrences)==1,'Joint source occurrence count')
    occurrence=occurrences[0]
    require((occurrence['sourceSessionId'],occurrence['sourceRequestId'],occurrence['sourceSnapshotToken'],
             occurrence['sourceTurn'],occurrence['opportunityRef'],occurrence['outcome']['maximumSeverityRank']) ==
            (meta['sessionId'],meta['requestId'],meta['snapshotToken'],42,meta['opportunityRef'],2),
            'Joint source occurrence identity or cap mismatch')
    return digest(raw.splitlines()[0])

def export(result_path, destination, seed_path):
    result_path=Path(result_path).absolute()
    require(not any(p.is_symlink() for p in (result_path,*result_path.parents)), 'Linked joint setup result')
    result_raw=result_path.read_bytes(); result=strict(result_raw)
    require(result.get('SchemaVersion')==1 and result.get('Qualified') is True and
            result.get('SetupProvenance')==KIND and result.get('Failure') is None and
            result.get('CopyCleanup') is True and result.get('SourceCleanup') is True and
            result.get('LoadedAssembliesFailure') is None,'Joint setup not qualified')
    artifact=result_path.parent/'artifact'
    require(Path(result['ArtifactPath'])==artifact and not artifact.is_symlink(), 'Joint artifact path mismatch')
    manifest_raw=(artifact/'manifest.json').read_bytes(); manifest=strict(manifest_raw)
    require(digest(manifest_raw)==result['ManifestSha256'].lower() and
            manifest['contractFingerprint']==result['ContractFingerprint'], 'Joint manifest pin mismatch')
    require({k[0].lower()+k[1:]:v for k,v in result['Metadata'].items()}==manifest['metadata'] and
            result['FileCount']==len(manifest['files']) and result['PayloadBytes']==sum(f['length'] for f in manifest['files']),
            'Joint result/manifest mismatch')
    payload=artifact/'payload'; story_hash=validate_world(payload,manifest)
    destination=Path(destination).absolute()
    require(not destination.exists() and not destination.is_symlink() and not Path(seed_path).exists(),'Joint destination already exists')
    shutil.copytree(payload,destination,symlinks=True)
    require(validate_world(destination,manifest)==story_hash,'Joint copy mismatch')
    seed={'schemaVersion':1,'kind':KIND,'acceptedGmTurn':False,'setupTurn':42,
          'basePath':str(destination),'sessionId':manifest['metadata']['sessionId'],
          'setupStoryEntrySha256':story_hash,'sourceResultSha256':digest(result_raw),
          'sourceManifestSha256':digest(manifest_raw),'sourceManifest':manifest,
          'priorTurnProvenance':'test-authored QTE only; no live GM relay'}
    with Path(seed_path).open('x',encoding='utf-8') as stream:
        json.dump(seed,stream,indent=2)
    return seed

def validate_deployed(seed, root):
    require(seed.get('schemaVersion')==1 and seed.get('kind')==KIND and
            seed.get('acceptedGmTurn') is False and seed.get('setupTurn')==42 and
            seed.get('basePath')==str(root) and
            seed.get('sessionId')==seed['sourceManifest']['metadata']['sessionId'],
            'Joint setup descriptor mismatch')
    require(validate_world(root,seed['sourceManifest'],deployed=True)==seed['setupStoryEntrySha256'],
            'Joint setup marker mismatch')
