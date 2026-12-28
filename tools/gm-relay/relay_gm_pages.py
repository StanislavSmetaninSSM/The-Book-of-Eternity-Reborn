"""One actual GM original-history role. Detached DATA, not write authority."""
import json
from pathlib import Path
from relay_contract import (RelayClosed, RelayMismatch, consume_original_witness,
                            _named_witness_identity, _opened_witness_identity)
from relay_evidence import EvidenceError, EvidenceScope, HistoryPager


class _BorrowedHistoryStream:
    """The index outlives a short physical read, never its file descriptor."""
    def __init__(self):
        self.stream=None

    def _borrow(self):
        if self.stream is None:raise RelayMismatch("No original GM history read in progress")
        return self.stream

    def read(self,*args):return self._borrow().read(*args)
    def seek(self,*args):return self._borrow().seek(*args)
    def tell(self):return self._borrow().tell()
    def close(self):self.stream=None


class GmHistoryPages:
    """One frozen source and independent cursor key for this GM attempt."""

    def __init__(self, source, session, request, generation, owner, attempt, digest, *, cancelled=None):
        self.source=Path(source)
        self.pager=None
        self.stream=_BorrowedHistoryStream()
        self.session=session
        self.identity=None
        self.cancelled=cancelled
        scope=EvidenceScope("gm",owner,generation,request,attempt)

        def bind(stream):
            self.identity=_opened_witness_identity(stream)
            self.stream.stream=stream
            try:
                return HistoryPager(self.stream,scope,digest,source_format="canonical-history-v2",section="original.history")
            except EvidenceError as failure:
                raise RelayMismatch("Original GM history: "+str(failure)) from failure
            finally:self.stream.stream=None
        self.pager=consume_original_witness(self.source,bind,cancelled=cancelled)

    def _require_current(self):
        if self.pager is None:
            raise RelayClosed("Original GM history role closed")
        try: current=_named_witness_identity(self.source)
        except FileNotFoundError as failure:
            raise RelayMismatch("Original GM history source disappeared") from failure
        if current!=self.identity:
            raise RelayMismatch("Original GM history source identity changed")

    def catalog(self):
        self._require_current()
        return self.pager.catalog()

    def read(self,command):
        self._require_current()
        def read_locked(stream):
            if _opened_witness_identity(stream)!=self.identity:
                raise RelayMismatch("Original GM history source identity changed")
            self.stream.stream=stream
            try:
                return json.loads(self.pager.command(json.dumps(command,ensure_ascii=False,separators=(",",":")).encode()))
            except EvidenceError as failure:
                raise RelayMismatch("Original GM history: "+str(failure)) from failure
            finally:self.stream.stream=None
        value=consume_original_witness(self.source,read_locked,cancelled=self.cancelled)
        self._require_current()
        return value

    def close(self):
        if self.pager is not None:
            self.pager.close()
            self.pager=None

    def __enter__(self):return self

    def __exit__(self,*args):self.close()


# Separate original GM page mailbox; never a mutation or response packet.
import uuid
from relay_contract import (RelayPending, RelayGateCancelled, atomic_write_once, execution_gate,
                            read_bounded, read_request, sha)

COMMAND_BYTES=8192
REPLY_BYTES=256*1024


def _wire(value):
    return (json.dumps(value,ensure_ascii=False,separators=(",",":"))+"\n").encode("utf8")


def _object(raw):
    def unique(items):
        result={}
        for k,v in items:
            if k in result:raise RelayMismatch("Duplicate GM page field")
            result[k]=v
        return result
    try:value=json.loads(raw,object_pairs_hook=unique)
    except (ValueError,UnicodeError) as failure:raise RelayMismatch("Malformed GM page JSON") from failure
    if not isinstance(value,dict):raise RelayMismatch("GM page object required")
    return value


def _id(value):
    return isinstance(value,str) and len(value)==32 and all(c in "0123456789abcdef" for c in value)


def _closed(request):
    return (any((request.queue/name).exists() for name in ("close-request.json","closed.json"))
            or any((request.directory/name).exists() for name in
                   ("response.json","reply.json","started.json","execution.json","gm-page-closed.json")))


def _open(request):
    if _closed(request):raise RelayClosed("Original GM page role retired")
    if read_bounded(request.directory/"request.json",limit=1024*1024)!=request.header_bytes:
        raise RelayMismatch("Original GM page request header changed")


def publish_gm_page(request,command):
    if not isinstance(command,dict):raise RelayMismatch("GM page command must be an object")
    identity=uuid.uuid4().hex
    raw=_wire(dict(Role="gm",QueueId=request.directory.name,RequestSHA256=sha(request.header_bytes),
                   CommandId=identity,Command=command))
    if len(raw)>COMMAND_BYTES:raise RelayMismatch("GM page command exceeds bounded frame")
    _open(request)
    try:
        with execution_gate(request.queue,cancelled=lambda:_closed(request)):
            _open(request)
            commands=request.directory/"gm-page-commands";commands.mkdir(exist_ok=True)
            replies=request.directory/"gm-page-replies";replies.mkdir(exist_ok=True)
            if commands.is_symlink() or replies.is_symlink():raise RelayMismatch("Invalid GM page mailbox")
            atomic_write_once(commands/(identity+".json"),raw)
    except RelayGateCancelled:
        _open(request)
        raise
    return identity


def read_gm_page_reply(request,identity):
    if not _id(identity):raise RelayMismatch("Invalid GM page command identity")
    _open(request)
    raw=read_bounded(request.directory/"gm-page-replies"/(identity+".json"),pending=True,limit=REPLY_BYTES)
    value=_object(raw)
    if (set(value)!={"Role","QueueId","RequestSHA256","CommandId","Status","Data","DataSHA256"}
            or value["Role"]!="gm" or value["QueueId"]!=request.directory.name
            or value["RequestSHA256"]!=sha(request.header_bytes) or value["CommandId"]!=identity
            or value["Status"] not in ("ok","refused") or sha(_wire(value["Data"]))!=value["DataSHA256"]):
        raise RelayMismatch("Original GM page reply binding differs")
    _open(request)
    return value


class GmPageLink:
    """Owned by the active relay attempt, with expensive source work outside queue gate."""
    def __init__(self,request,bind):
        self.request=request
        self.bind=bind
        self.pages=None
        self.bound=False
        self.bind_error=None
        self.closed=False

    def close(self):
        self.closed=True
        if self.pages is not None:self.pages.close();self.pages=None

    def __enter__(self):return self
    def __exit__(self,*args):self.close()

    def pump(self,*,cancelled=None):
        try:self._pump_current(cancelled=cancelled)
        except (RelayClosed,RelayGateCancelled):self.close()

    def _pump_current(self,*,cancelled=None):
        r=self.request
        def stopped():return self.closed or _closed(r) or (cancelled is not None and cancelled())
        if stopped():self.close();return
        commands=r.directory/"gm-page-commands"
        replies=r.directory/"gm-page-replies"
        if not commands.exists():return
        with execution_gate(r.queue,cancelled=stopped):
            _open(r)
            if commands.is_symlink() or replies.is_symlink():raise RelayMismatch("Invalid GM page mailbox")
            pending=sorted(commands.glob("*.json"))
            if not pending:return
            path=pending[0];identity=path.stem
            if not _id(identity) or path.is_symlink() or (replies/path.name).exists():
                raise RelayMismatch("Original GM page command identity differs")
            raw=read_bounded(path,limit=COMMAND_BYTES)
            envelope=_object(raw)
            if (set(envelope)!={"Role","QueueId","RequestSHA256","CommandId","Command"}
                    or envelope["Role"]!="gm" or envelope["QueueId"]!=r.directory.name
                    or envelope["RequestSHA256"]!=sha(r.header_bytes) or envelope["CommandId"]!=identity
                    or not isinstance(envelope["Command"],dict)):
                raise RelayMismatch("GM page command does not belong to current attempt")
        # Revalidate original game witnesses outside the queue gate. The bind
        # itself can wait on the original helper or scan a large frozen source.
        def require_original():
            current=read_request(r.queue,r.directory)
            if current.header_bytes!=r.header_bytes:raise RelayMismatch("Original GM page request changed")
        require_original()
        try:
            if not self.bound:
                self.bound=True
                try:self.pages=self.bind(r)
                except RelayMismatch as failure:self.bind_error=str(failure)
            if self.bind_error is not None:raise RelayMismatch(self.bind_error)
            command=envelope["Command"]
            if command=={"command":"catalog"}:
                data=self.pages.catalog() if self.pages is not None else dict(section="original.history",present=False)
            elif self.pages is None:raise RelayMismatch("Original GM history is absent")
            else:data=self.pages.read(command)
            status="ok"
        except RelayMismatch as failure:
            data=dict(error=str(failure));status="refused"
        require_original()
        with execution_gate(r.queue,cancelled=stopped):
            _open(r)
            if read_bounded(path,limit=COMMAND_BYTES)!=raw:raise RelayMismatch("Original GM page command changed")
            reply=_wire(dict(Role="gm",QueueId=r.directory.name,RequestSHA256=sha(r.header_bytes),
                             CommandId=identity,Status=status,Data=data,DataSHA256=sha(_wire(data))))
            if len(reply)>REPLY_BYTES:raise RelayMismatch("GM page reply exceeds bounded frame")
            atomic_write_once(replies/path.name,reply)
            path.unlink()


def bind_original_gm_history(request,session,attempt,*,cancelled=None):
    """Ask the existing participating helper to attest the fixed signed source.

    The helper returns only a digest/identity coordinate, never history bytes.
    A fresh shared read then verifies every byte while building the role index.
    No lease spans deliberation or page commands.
    """
    import subprocess
    if cancelled is not None and cancelled():raise RelayGateCancelled("GM history binding cancelled")
    helper=Path(__file__).with_name("relay-history-source.ps1")
    # Read-only participating operation. Wait for its actual return rather
    # than killing an admitted helper or retrying an uncertain operation.
    result=subprocess.run(["pwsh","-NoLogo","-NoProfile","-File",str(helper),"-SessionPath",str(session)],
                          cwd=session,stdin=subprocess.DEVNULL,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
    if result.returncode!=0:raise RelayMismatch("Original GM history helper did not attest source")
    if len(result.stdout)>COMMAND_BYTES:raise RelayMismatch("Original GM history helper returned an oversized descriptor")
    descriptor=_object(result.stdout)
    identity=request.turn_identity
    expected={"sessionId","requestId","turnNumber","generation","present","sourceSHA256"}
    if (set(descriptor)!=expected or any(descriptor.get(k)!=v for k,v in identity.items())
            or not _id(descriptor["generation"]) or type(descriptor["present"]) is not bool):
        raise RelayMismatch("Original GM history helper descriptor belongs to a different request")
    if not descriptor["present"]:
        if descriptor["sourceSHA256"] is not None:raise RelayMismatch("Absent original GM history has a digest")
        return None
    digest=descriptor["sourceSHA256"]
    if not isinstance(digest,str) or len(digest)!=64 or any(c not in "0123456789abcdef" for c in digest):
        raise RelayMismatch("Original GM history helper digest invalid")
    fixed=Path(session)/"game_state/control/pending_turn_snapshot/game_state/world/mortal_living_world_history.json"
    return GmHistoryPages(fixed,identity["sessionId"],identity["requestId"],descriptor["generation"],
                          request.directory.name,attempt,digest,cancelled=cancelled)
