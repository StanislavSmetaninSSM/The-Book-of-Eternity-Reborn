"""One original review exchange's read-only frozen history sources."""
import json
import os
import re
import stat
from pathlib import Path
from relay_contract import RelayMismatch, RelayClosed, atomic_write_once, execution_gate, read_bounded, sha
from relay_evidence import EvidenceError, EvidenceScope, HistoryPager
from relay_review import _hex, _json, _wire, _page_open, PAGE_COMMAND_BYTES, PAGE_REPLY_BYTES


class ReviewPages:
    """The underlying streams and indexes are owned only until role retirement."""

    def __init__(self, link_directory, owner, catalogs):
        self.pagers={}
        self.required={}
        self.covered=set()
        self.served={}
        self.served_fragments={}
        scope=EvidenceScope("reviewer",owner.run_id,owner.generation,owner.request,owner.attempt)
        try:
            for catalog in catalogs:
                section=catalog["section"]
                path=Path(link_directory)/(section+".json")
                # The linked original bridge publishes this exact regular file
                # before the request header. Never follow an adapter path.
                if os.name!="posix" or not hasattr(os,"O_NOFOLLOW"):
                    raise RelayMismatch("Paged original source route requires safe local open")
                descriptor=os.open(path,os.O_RDONLY|os.O_NOFOLLOW|os.O_NONBLOCK)
                stream=None
                try:
                    metadata=os.fstat(descriptor)
                    if not stat.S_ISREG(metadata.st_mode) or metadata.st_size!=catalog["sourceBytes"]:
                        raise RelayMismatch("Original history source size or kind differs")
                    stream=os.fdopen(descriptor,"rb")
                    descriptor=None
                    pager=HistoryPager(stream,scope,catalog["sourceSHA256"],
                                       source_format=catalog["sourceFormat"],section=section)
                    self.pagers[section]=pager
                    self.served[section]=set()
                    self.served_fragments[section]={}
                    stream=None # pager owns it
                    actual=pager.catalog()
                    if actual!={k:v for k,v in catalog.items() if k!="requiredOrdinal"}:
                        raise RelayMismatch("Frozen source catalog differs")
                    if catalog["requiredOrdinal"] is not None:
                        self.required[section]=catalog["requiredOrdinal"]
                finally:
                    if descriptor is not None:os.close(descriptor)
                    if stream is not None:stream.close()
        except BaseException:
            self.close()
            raise

    @property
    def complete(self):
        return self.covered==set(self.required)

    def covers_verdict(self,raw):
        if not self.complete:return False
        try:findings=_json(raw).get("findings",[])
        except RelayMismatch:return False
        if not isinstance(findings,list):return False
        for finding in findings:
            if not isinstance(finding,dict) or not isinstance(finding.get("evidence"),list):return False
            for evidence in finding["evidence"]:
                if not isinstance(evidence,dict):return False
                section=evidence.get("documentId")
                if not isinstance(section,str):return False
                if section not in self.served:continue
                pointer=evidence.get("pointer")
                match=re.fullmatch(r"/entries/(0|[1-9][0-9]{0,9})(?:/.*)?",pointer) if isinstance(pointer,str) else None
                if match is None or int(match[1]) not in self.served[section]:return False
        return True

    def close(self):
        for pager in self.pagers.values():pager.close()
        self.pagers.clear()
        self.required.clear()
        self.covered.clear()
        self.served.clear()
        self.served_fragments.clear()

    def pump(self,request,*,cancelled=None):
        # At most one pending command per relay tick. The already served
        # commands are not rescanned; original page replies are one-use files.
        d=request.directory
        with execution_gate(request.queue,cancelled=cancelled):
            # A written verdict races only an optional read poll. The
            # definitive coverage check belongs to verdict consumption.
            if (d/'review-reply.json').exists():return
            _page_open(request)
            for path in sorted((d/'page-commands').glob('*.json')):
                identity=path.stem
                reply_path=d/'page-replies'/path.name
                if not _hex(identity,32) or path.is_symlink() or reply_path.exists():
                    raise RelayMismatch("Original page command identity or settlement differs")
                command=_json(read_bounded(path,limit=PAGE_COMMAND_BYTES,label="Reviewer page command"))
                if (set(command)!={"Role","RequestId","PacketDigest","CommandId","Section","Command"} or
                        command["Role"]!="reviewer" or command["RequestId"]!=request.request_id or
                        command["PacketDigest"]!=request.digest or command["CommandId"]!=identity or
                        command["Section"] not in self.pagers or not isinstance(command["Command"],dict)):
                    raise RelayMismatch("Page command belongs to a different review source")
                section=command["Section"]
                try:
                    page=self.pagers[section].command(_wire(command["Command"]))
                    decoded=json.loads(page)
                    status="ok"
                except EvidenceError as error:
                    # Explicit refusal; incomplete fragments never grant record coverage.
                    page=_wire(dict(error=str(error)))
                    status="refused"
                envelope=_wire(dict(Role="reviewer",RequestId=request.request_id,PacketDigest=request.digest,
                                    CommandId=identity,Status=status,Page=page.decode("utf8"),PageSHA256=sha(page)))
                if len(envelope)>PAGE_REPLY_BYTES:
                    raise RelayMismatch("Reviewer page reply exceeds its frame budget")
                atomic_write_once(reply_path,envelope)
                if status=="ok":
                    self.served[section].update(range(decoded["firstOrdinal"],
                                      decoded["firstOrdinal"]+len(decoded["records"])))
                    fragment=decoded.get("fragment")
                    if fragment is not None:
                        ordinal=fragment["ordinal"]
                        if ordinal not in self.served[section]:
                            observed=self.served_fragments[section].setdefault(ordinal,set())
                            observed.add(fragment["index"])
                            if len(observed)==fragment["count"]:
                                self.served[section].add(ordinal)
                                del self.served_fragments[section][ordinal]
                    if self.required.get(section) in self.served[section]:
                        self.covered.add(section)
                path.unlink()
                return
