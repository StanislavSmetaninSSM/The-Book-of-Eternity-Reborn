"""Streaming test evidence for an actual ordinary large-story fixture.

No model response, game mutation, permission or replacement source.
Callers still own actual request/answer, Load and native owner admission.
"""
from dataclasses import dataclass
from pathlib import Path, PurePosixPath
import hashlib
import json
import os
import stat
import zipfile

CHUNK = 256 * 1024

@dataclass(frozen=True)
class FileWitness:
    length: int
    sha256: str

def identity(value):
    return (value.st_dev, value.st_ino, value.st_size, value.st_mtime_ns,
            value.st_ctime_ns, value.st_mode, value.st_nlink)

def open_plain(path):
    # Witness a real original ordinary file, never resolve a changed link
    # as if it were the selected physical evidence file.
    path = Path(path)
    first = path.lstat()
    if not stat.S_ISREG(first.st_mode) or first.st_nlink != 1:
        raise ValueError('Linked/special live evidence file: '+str(path))
    stream = path.open('rb')
    try:
        if identity(os.fstat(stream.fileno())) != identity(first):
            raise ValueError('Live evidence file changed on open: '+str(path))
        return stream, identity(first)
    except BaseException:
        stream.close()
        raise

def close_witness(path, stream, initial):
    try:
        if identity(os.fstat(stream.fileno())) != initial or identity(Path(path).lstat()) != initial:
            raise ValueError('Live evidence file changed during read: '+str(path))
    finally:
        stream.close()

def file_witness(path):
    stream, initial = open_plain(path)
    digest = hashlib.sha256()
    count = 0
    try:
        while True:
            block = stream.read(CHUNK)
            if not block: break
            digest.update(block)
            count += len(block)
        if count != initial[2]:
            raise ValueError('Live evidence extent changed: '+str(path))
        close_witness(path, stream, initial)
        return FileWitness(count, digest.hexdigest())
    finally:
        if not stream.closed: stream.close()

def story_summary(path):
    """All nonempty physical JSONL rows are parsed, but only first/last/max kept."""
    stream, initial = open_plain(path)
    digest = hashlib.sha256()
    length = count = 0
    maximum = None
    first = last = None
    first_chunk = True
    try:
        for physical in stream:
            digest.update(physical)
            length += len(physical)
            decoded = physical.decode('utf-8-sig' if first_chunk else 'utf-8')
            first_chunk = False
            for row in decoded.splitlines():
                if not row.strip(): continue
                value = json.loads(row)
                if not isinstance(value, dict) or type(value.get('turn')) is not int:
                    raise ValueError('Actual story row/turn invalid')
                if first is None: first = value
                last = value
                maximum = value['turn'] if maximum is None else max(maximum,value['turn'])
                count += 1
        if length != initial[2]:
            raise ValueError('Story extent changed')
        close_witness(path, stream, initial)
        return {'Witness':FileWitness(length,digest.hexdigest()),'Count':count,
                'First':first,'Last':last,'MaximumTurn':maximum}
    finally:
        if not stream.closed: stream.close()

def verify_story_append(path, before, request, realm):
    """Verify old exact prefix, one correlated row and complete new digest."""
    stream, initial = open_plain(path)
    prefix = hashlib.sha256()
    whole = hashlib.sha256()
    remaining = before.length
    count = 0
    try:
        while remaining:
            block = stream.read(min(CHUNK,remaining))
            if not block:
                raise ValueError('Prior story bytes truncated')
            prefix.update(block)
            whole.update(block)
            remaining -= len(block)
            count += len(block)
        if prefix.hexdigest() != before.sha256:
            raise ValueError('Prior story bytes changed')
        row = None
        first_chunk = True
        for physical in stream:
            count += len(physical)
            whole.update(physical)
            decoded = physical.decode('utf-8-sig' if first_chunk else 'utf-8')
            first_chunk = False
            for line in decoded.splitlines():
                if not line.strip():continue
                if row is not None:
                    raise ValueError('Expected exactly one appended story row')
                row = json.loads(line)
                if not isinstance(row,dict):
                    raise ValueError('New story row is not an object')
        if (row is None or row.get('turn')!=request['turnNumber'] or
            row.get('realm')!=realm or row.get('player')!=request['playerAction'] or
            not row.get('narrative','').strip()):
            raise ValueError('Story does not match actual request')
        if 'requestId' in row and row['requestId']!=request['requestId']:
            raise ValueError('Conflicting optional story identity')
        if count!=initial[2]:
            raise ValueError('New story extent changed')
        close_witness(path,stream,initial)
        return row, FileWitness(count,whole.hexdigest())
    finally:
        if not stream.closed: stream.close()

def verify_archive_members(path, expected_members):
    """Hash exact streamed ZIP members from detached baselines, with full
    member CRC consumed by ZipExtFile and independent archive identity."""
    before = file_witness(path)
    with zipfile.ZipFile(path) as archive:
        entries={}
        for info in archive.infolist():
            name = info.filename
            lexical = PurePosixPath(name)
            if (not name or '\\' in name or ':' in name or lexical.is_absolute()
                    or '..' in lexical.parts or str(lexical)!=name.rstrip('/')
                    or stat.S_ISLNK(info.external_attr>>16)):
                raise ValueError('Unsafe archive member: '+name)
            key = str(lexical).casefold()
            if key in entries: raise ValueError('Duplicate archive member: '+name)
            entries[key] = info
        for name,expected in expected_members.items():
            info = entries.get(name.casefold())
            if info is None or info.filename!=name or info.is_dir() or info.file_size!=expected.length:
                raise ValueError('Missing, aliased or different archive member: '+name)
        # Preserve the full original ZIP testzip CRC witness, rather than
        # checking only selected story members or decoding them twice.
        for info in archive.infolist():
            if info.is_dir():
                if info.file_size!=0:raise ValueError('Archive directory payload')
                continue
            expected=expected_members.get(info.filename)
            digest=hashlib.sha256() if expected is not None else None
            count=0
            with archive.open(info) as member:
                while True:
                    block=member.read(CHUNK)
                    if not block:break
                    count+=len(block)
                    if digest is not None:digest.update(block)
            if count!=info.file_size or (expected is not None and digest.hexdigest()!=expected.sha256):
                raise ValueError('Archive member bytes differ: '+info.filename)
    if file_witness(path)!=before:
        raise ValueError('Archive changed during evidence readback')
    return before

PRIOR_STORY_PATH = 'stories/mortal_life_1.jsonl'

def prior_fixture_witness(path):
    """Explicit synthetic prior data: no accepted/request identity claims."""
    stream, initial=open_plain(path)
    digest=hashlib.sha256()
    count=length=0
    turns=[]
    first=True
    try:
        for physical in stream:
            digest.update(physical);length+=len(physical)
            decoded=physical.decode('utf-8-sig' if first else 'utf-8');first=False
            for line in decoded.splitlines():
                if not line.strip():continue
                row=json.loads(line)
                if (type(row) is not dict or type(row.get('turn')) is not int or not 1<=row['turn']<=40 or
                    row.get('realm')!='Mortal World' or 'requestId' in row or
                    type(row.get('narrative')) is not str or not row['narrative'].strip() or
                    row.get('player')!='[SYNTHETIC PRIOR HISTORY ONLY]'):
                    raise ValueError('Invalid prior-history fixture row')
                if turns and row['turn']<turns[-1]:raise ValueError('Prior-history fixture order differs')
                if not turns or turns[-1]!=row['turn']:turns.append(row['turn'])
                count+=1
        if length!=initial[2] or not turns:raise ValueError('Prior fixture extent/rows differ')
        close_witness(path,stream,initial)
        return {'Path':PRIOR_STORY_PATH,'Length':length,'SHA256':digest.hexdigest(),
                'Rows':count,'MaximumTurn':turns[-1]}
    finally:
        if not stream.closed:stream.close()

def prior_fixture_readback(session, expected, parse=False):
    import re
    if (type(expected) is not dict or set(expected)!={'Path','Length','SHA256','Rows','MaximumTurn'}
        or expected['Path']!=PRIOR_STORY_PATH or type(expected['Length']) is not int or expected['Length']<=0
        or type(expected['Rows']) is not int or expected['Rows']<=0 or type(expected['MaximumTurn']) is not int
        or not 1<=expected['MaximumTurn']<=40 or type(expected['SHA256']) is not str
        or re.fullmatch('[0-9a-f]{64}',expected['SHA256']) is None):
        raise ValueError('Invalid prior-history fixture profile')
    path=Path(session)/PRIOR_STORY_PATH
    if parse:
        actual=prior_fixture_witness(path)
        if actual!=expected:raise ValueError('Prior-history fixture rows or bytes differ')
    else:
        actual=file_witness(path)
        if actual!=FileWitness(expected['Length'],expected['SHA256']):
            raise ValueError('Prior-history fixture bytes differ')
    return dict(expected)
