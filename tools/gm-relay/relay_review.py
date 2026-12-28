"""Detached reviewer role for the maintained relay; never invokes the game applier.

The original relay (not an adapter) creates and consumes a ReviewRequest under
its existing queue lifetime. The worker may inspect detached bytes and publish
one verdict; settlement/closure uses the same queue gate as ordinary GM traffic.
This module does not acquire game authority and does not read game paths.
"""
from dataclasses import dataclass
import json
from pathlib import Path
import re
import uuid
from relay_contract import (RelayAnswered, RelayClosed, RelayMismatch, RelayPending,
                            HEADER_BYTES, MAX_CONFIGURED_BYTES, atomic_write_once,
                            execution_gate, read_bounded, sha)


def _hex(value, size):
    return isinstance(value,str) and re.fullmatch(r'[0-9a-f]{%d}' % size,value) is not None


def _json(data):
    def unique(pairs):
        result={}
        for key,value in pairs:
            if key in result:raise RelayMismatch('Duplicate review field')
            result[key]=value
        return result
    try:result=json.loads(data.decode('utf8'),object_pairs_hook=unique)
    except (UnicodeError,ValueError) as ex:raise RelayMismatch('Malformed review JSON') from ex
    if not isinstance(result,dict):raise RelayMismatch('Review header is not an object')
    return result


def _wire(value):return (json.dumps(value,ensure_ascii=False,separators=(',',':'))+'\n').encode('utf8')


def _budget(value):
    if type(value) is not int or not 1<=value<=MAX_CONFIGURED_BYTES:raise RelayMismatch('Invalid role byte budget')
    return value


@dataclass(frozen=True)
class ReviewOwner:
    run_id:str
    generation:str
    session:str
    request:str
    turn:int
    attempt:int

    def __post_init__(self):
        if not _hex(self.run_id,32) or not _hex(self.generation,32) or any(not isinstance(x,str) or not x.strip() for x in (self.session,self.request)) or type(self.turn) is not int or self.turn<0 or type(self.attempt) is not int or self.attempt<1:
            raise RelayMismatch('Invalid original reviewer owner/attempt')

    def fields(self):return dict(RunId=self.run_id,Generation=self.generation,Session=self.session,Request=self.request,Turn=self.turn,Attempt=self.attempt)


@dataclass(frozen=True)
class ReviewRequest:
    queue:Path
    directory:Path
    owner:ReviewOwner
    request_id:str
    digest:str
    packet:bytes
    instructions:bytes
    request_bytes:int
    verdict_bytes:int
    header:bytes


def _open(queue,directory=None):
    if (queue/'close-request.json').exists() or (queue/'closed.json').exists() or (directory is not None and (directory/'review-cancelled.json').exists()):
        raise RelayClosed('Original reviewer role is closed')


PAGE_COMMAND_BYTES = 8192
PAGE_REPLY_BYTES = 256 * 1024


class RelayMissingCoverage(RelayMismatch):
    """The original page role did not serve all required evidence."""


def history_catalogs(value):
    """Closed compact packet catalog, never a path or an acceptance proof."""
    if value.get("schemaVersion") == 1:
        return ()
    items = value.get("historySources")
    if not isinstance(items,list) or not 1 <= len(items) <= 2:
        raise RelayMismatch("Expected current detached history sources")
    expected = {"section","sourceFormat","sourceSHA256","sourceBytes","recordCount","requiredOrdinal"}
    seen=set()
    for item in items:
        if (not isinstance(item,dict) or set(item)!=expected or
                item["section"] not in ("original.history","readback.history") or item["section"] in seen or
                item["sourceFormat"]!="canonical-history-v2" or not _hex(item["sourceSHA256"],64) or
                type(item["sourceBytes"]) is not int or item["sourceBytes"]<=0 or
                type(item["recordCount"]) is not int or item["recordCount"]<0 or
                (item["requiredOrdinal"] is not None and
                 (type(item["requiredOrdinal"]) is not int or not 0<=item["requiredOrdinal"]<item["recordCount"]))):
            raise RelayMismatch("Invalid detached history source catalog")
        seen.add(item["section"])
    return tuple(items)


def _packet(owner,digest,packet,instructions,request_bytes):
    if not _hex(digest,64) or not isinstance(packet,bytes) or not isinstance(instructions,bytes) or not instructions or len(packet)+len(instructions)>request_bytes or sha(packet)!=digest:
        raise RelayMismatch('Detached reviewer packet exceeds budget or digest differs')
    try:instructions.decode('utf8')
    except UnicodeError as ex:raise RelayMismatch('Reviewer instructions are not UTF8') from ex
    value=_json(packet)
    shape={'schemaVersion','session','generation','request','turn','attempt','documents'}
    version=value.get('schemaVersion')
    if type(version) is not int or version not in (1,2) or set(value)!=(shape if version==1 else shape|{'historySources'}) or value['session']!=owner.session or value['generation']!=owner.generation or value['request']!=owner.request or type(value['turn']) is not int or value['turn']!=owner.turn or type(value['attempt']) is not int or value['attempt']!=owner.attempt or not isinstance(value['documents'],list):
        raise RelayMismatch('Detached reviewer packet belongs to a different attempt')
    history_catalogs(value)
    return value


def open_review(queue,owner,request_id,digest,packet,instructions,*,request_bytes,verdict_bytes,cancelled=None):
    queue=Path(queue).resolve()
    if not _hex(request_id,32):raise RelayMismatch('Invalid exchange identity')
    _budget(request_bytes);_budget(verdict_bytes)
    packet_value=_packet(owner,digest,packet,instructions,request_bytes)
    directory=queue/('review-'+request_id)
    header=_wire(dict(Role='reviewer',RequestId=request_id,PacketDigest=digest,InstructionsSHA256=sha(instructions),Owner=owner.fields(),RequestBytes=request_bytes,VerdictBytes=verdict_bytes))
    if len(header)>HEADER_BYTES:raise RelayMismatch('Reviewer header too large')
    with execution_gate(queue,cancelled=cancelled):
        _open(queue)
        try:directory.mkdir()
        except FileExistsError as ex:raise RelayAnswered('Original review exchange already exists') from ex
        # Header is the last publication; partial files never admit inspection.
        atomic_write_once(directory/'review-packet.json',packet)
        atomic_write_once(directory/'review-instructions.txt',instructions)
        if history_catalogs(packet_value):
            (directory/'page-commands').mkdir()
            (directory/'page-replies').mkdir()
        atomic_write_once(directory/'review-request.json',header)
    return ReviewRequest(queue,directory,owner,request_id,digest,packet,instructions,request_bytes,verdict_bytes,header)


def read_review(queue,directory):
    queue,directory=Path(queue).resolve(),Path(directory).resolve()
    if directory.parent!=queue or not directory.name.startswith('review-') or not _hex(directory.name[7:],32):raise RelayMismatch('Not a detached reviewer exchange')
    _open(queue,directory)
    header=read_bounded(directory/'review-request.json',pending=True,limit=HEADER_BYTES,label='Review request header')
    h=_json(header)
    if set(h)!={'Role','RequestId','PacketDigest','InstructionsSHA256','Owner','RequestBytes','VerdictBytes'} or h['Role']!='reviewer' or h['RequestId']!=directory.name[7:] or not _hex(h['InstructionsSHA256'],64):raise RelayMismatch('Invalid reviewer role header')
    o=h['Owner']
    if not isinstance(o,dict) or set(o)!={'RunId','Generation','Session','Request','Turn','Attempt'}:raise RelayMismatch('Invalid reviewer owner fields')
    owner=ReviewOwner(o['RunId'],o['Generation'],o['Session'],o['Request'],o['Turn'],o['Attempt'])
    limit=_budget(h['RequestBytes']); verdict_limit=_budget(h['VerdictBytes'])
    packet=read_bounded(directory/'review-packet.json',pending=True,limit=limit,label='Reviewer packet')
    instructions=read_bounded(directory/'review-instructions.txt',pending=True,limit=limit,label='Reviewer instructions')
    _packet(owner,h['PacketDigest'],packet,instructions,limit)
    if sha(instructions)!=h['InstructionsSHA256']:raise RelayMismatch('Reviewer instructions changed')
    return ReviewRequest(queue,directory,owner,h['RequestId'],h['PacketDigest'],packet,instructions,limit,verdict_limit,header)


def _current(request):
    if read_review(request.queue,request.directory)!=request:raise RelayMismatch('Original reviewer request changed')


def _page_open(request):
    d=request.directory
    _open(request.queue,d)
    if (d/'review-reply.json').exists() or (d/'review-received.json').exists():
        raise RelayClosed("Original reviewer read role has settled")
    for leaf in ('page-commands','page-replies'):
        path=d/leaf
        if not path.is_dir() or path.is_symlink():
            raise RelayMismatch("Original reviewer has no current page channel")


def publish_page_command(request,section,body):
    # Commands are serializable bounded DATA, never a model-supplied path.
    catalogs=history_catalogs(_json(request.packet))
    if section not in {item["section"] for item in catalogs} or not isinstance(body,dict):
        raise RelayMismatch("Unknown reviewer history section or command")
    identity=uuid.uuid4().hex
    envelope=_wire(dict(Role="reviewer",RequestId=request.request_id,PacketDigest=request.digest,
                        CommandId=identity,Section=section,Command=body))
    if len(envelope)>PAGE_COMMAND_BYTES:
        raise RelayMismatch("Reviewer page command exceeds frame budget")
    with execution_gate(request.queue):
        _page_open(request)
        _current(request)
        atomic_write_once(request.directory/'page-commands'/(identity+'.json'),envelope)
    return identity


def read_page_reply(request,identity):
    if not _hex(identity,32):
        raise RelayMismatch("Invalid page command identity")
    with execution_gate(request.queue):
        _page_open(request)
        payload=_json(read_bounded(request.directory/'page-replies'/(identity+'.json'),
                                   pending=True,limit=PAGE_REPLY_BYTES,label="Reviewer page reply"))
        if (set(payload)!={"Role","RequestId","PacketDigest","CommandId","Status","Page","PageSHA256"} or
                payload["Role"]!="reviewer" or payload["RequestId"]!=request.request_id or
                payload["PacketDigest"]!=request.digest or payload["CommandId"]!=identity or
                payload["Status"] not in ("ok","refused") or not isinstance(payload["Page"],str) or
                sha(payload["Page"].encode("utf8"))!=payload["PageSHA256"]):
            raise RelayMismatch("Reviewer page reply belongs to a different original")
        return payload


def publish_verdict(request,verdict,*,adapter_id):
    if not isinstance(verdict,bytes) or not verdict or len(verdict)>request.verdict_bytes or not isinstance(adapter_id,str) or not adapter_id.strip() or len(adapter_id)>256:raise RelayMismatch('Invalid verdict bytes or reviewer identity')
    d=request.directory
    with execution_gate(request.queue):
        _open(request.queue,d)
        if any((d/name).exists() for name in ('review-verdict.json','review-reply.json','review-received.json')):raise RelayAnswered('Original review answer already owned or unresolved')
        _current(request)
        atomic_write_once(d/'review-verdict.json',verdict)
        atomic_write_once(d/'review-reply.json',_wire(dict(Role='reviewer',RequestId=request.request_id,PacketDigest=request.digest,VerdictSHA256=sha(verdict),Adapter=adapter_id)))


def consume_verdict(request,*,cancelled=None,page_coverage=None):
    d=request.directory
    with execution_gate(request.queue,cancelled=cancelled):
        _open(request.queue,d)
        if (d/'review-received.json').exists():raise RelayAnswered('Original verdict already consumed')
        # A missing response admits nothing. Read only its bounded envelope
        # while waiting; do not hash/parse the detached packet on each tick.
        h=_json(read_bounded(d/'review-reply.json',pending=True,limit=HEADER_BYTES,label='Reviewer reply'))
        if set(h)!={'Role','RequestId','PacketDigest','VerdictSHA256','Adapter'} or h['Role']!='reviewer' or h['RequestId']!=request.request_id or h['PacketDigest']!=request.digest or not isinstance(h['Adapter'],str) or not h['Adapter'].strip():raise RelayMismatch('Reviewer reply belongs to a different original exchange')
        # Fresh owner, original packet and instructions must still agree under
        # this same gate before any actual verdict may be consumed.
        _current(request)
        verdict=read_bounded(d/'review-verdict.json',pending=True,limit=request.verdict_bytes,label='Reviewer verdict')
        if not verdict or h['VerdictSHA256']!=sha(verdict):raise RelayMismatch('Reviewer verdict bytes changed')
        if history_catalogs(_json(request.packet)) and (page_coverage is None or not page_coverage(verdict)):
            raise RelayMissingCoverage("Required or cited history evidence not served by this original review")
        atomic_write_once(d/'review-received.json',_wire(dict(RequestId=request.request_id,PacketDigest=request.digest,VerdictSHA256=h['VerdictSHA256'])))
        return verdict


def cancel_review(request,*,cancelled=None):
    d=request.directory
    with execution_gate(request.queue,cancelled=cancelled):
        _open(request.queue)
        if (d/'review-cancelled.json').exists():return
        if (d/'review-received.json').exists():raise RelayAnswered('Original verdict is already consumed')
        _current(request)
        atomic_write_once(d/'review-cancelled.json',_wire(dict(RequestId=request.request_id,PacketDigest=request.digest)))
