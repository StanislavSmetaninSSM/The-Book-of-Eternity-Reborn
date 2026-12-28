"""Original relay-side link for detached bridge reviewer exchanges.

The link directory is supplied by the original bridge launch, never by a
worker or a GM prompt. The launcher must create that private run-local
location and bind its random nonce to the actual original owner. No game file
or authoring capability is exposed. The bridge remains responsible for
validating live ownership and accepting the verdict at its engine fence.
"""
from pathlib import Path
import json
from relay_contract import RelayError, RelayGateCancelled, RelayPending, RelayMismatch, HEADER_BYTES, atomic_write_once, read_bounded, sha
from relay_review import ReviewOwner, open_review, consume_verdict, cancel_review, _json, _hex, _budget, _wire, _packet, history_catalogs, RelayMissingCoverage
from relay_review_pages import ReviewPages
from relay_evidence import EvidenceError


class ReviewerLink:
    def __init__(self, root, queue, run_id, generation, nonce):
        self.root=Path(root).resolve();self.queue=Path(queue).resolve()
        if not self.root.is_dir() or not _hex(run_id,32) or not _hex(generation,32) or not _hex(nonce,32):raise RelayMismatch('Invalid original reviewer link')
        if any(self.root.iterdir()):raise RelayMismatch('Original reviewer link is not fresh')
        self.run_id=run_id;self.generation=generation;self.nonce=nonce;self.active=None;self.closed=False
        atomic_write_once(self.root/'reviewer-ready.json',_wire(dict(Role='reviewer',RunId=run_id,Generation=generation,LinkNonce=nonce)))

    def _settle(self,d,state,request_id):
        atomic_write_once(d/'settled.json',_wire(dict(State=state,RequestId=request_id,RunId=self.run_id,Generation=self.generation,LinkNonce=self.nonce)))

    def _directory(self,d):
        if d.is_symlink() or not d.is_dir() or d.parent!=self.root or not d.name.startswith('exchange-') or not _hex(d.name[9:],32):raise RelayMismatch('Invalid reviewer link exchange directory')
        return d.name[9:]

    def _admit(self,d,cancelled):
        req=self._directory(d)
        if (d/'cancel.json').exists():self._settle(d,'cancelled',req);return None
        h=_json(read_bounded(d/'request.json',pending=True,limit=HEADER_BYTES,label='Reviewer link request'))
        if set(h)!={'RequestId','PacketDigest','RunId','Generation','LinkNonce','InstructionsSHA256','RequestBytes','VerdictBytes'} or h['RequestId']!=req or h['RunId']!=self.run_id or h['Generation']!=self.generation or h['LinkNonce']!=self.nonce:raise RelayMismatch('Reviewer link owner/exchange differs')
        limit=_budget(h['RequestBytes']);verdict_limit=_budget(h['VerdictBytes'])
        for name in ('request.json','packet.json','instructions.txt'):
            if (d/name).is_symlink():raise RelayMismatch('Linked reviewer input is not admitted')
        packet=read_bounded(d/'packet.json',pending=True,limit=limit,label='Reviewer link packet')
        instructions=read_bounded(d/'instructions.txt',pending=True,limit=limit,label='Reviewer link instructions')
        if sha(instructions)!=h['InstructionsSHA256']:raise RelayMismatch('Reviewer link instructions changed')
        p=_json(packet)
        try:owner=ReviewOwner(self.run_id,self.generation,p['session'],p['request'],p['turn'],p['attempt'])
        except KeyError as ex:raise RelayMismatch('Missing reviewer attempt identity') from ex
        value=_packet(owner,h['PacketDigest'],packet,instructions,limit)
        catalogs=history_catalogs(value)
        pages=None
        try:
            # The exact compact packet, role and current attempt are already
            # authenticated before opening the bridge-owned detached source.
            if catalogs:pages=ReviewPages(d,owner,catalogs)
            current=open_review(self.queue,owner,req,h['PacketDigest'],packet,instructions,
                                request_bytes=limit,verdict_bytes=verdict_limit,cancelled=cancelled)
            return current,pages
        except BaseException:
            if pages is not None:pages.close()
            raise

    def _retire_active(self):
        if self.active is not None:
            _,_,pages=self.active
            self.active=None
            if pages is not None:pages.close()

    def pump(self,cancelled=None):
        if self.closed:return
        if self.active is None:
            # One current exchange, not a latent queue of reviews. Completed
            # exchange directories are retained until the bridge retires them.
            for d in sorted(self.root.glob('exchange-*')):
                req=self._directory(d)
                if (d/'settled.json').exists() or (d/'reply.json').exists() or not (d/'request.json').exists():continue
                try:
                    admitted=self._admit(d,cancelled)
                    if admitted is not None:self.active=(d,*admitted)
                except (RelayPending,RelayGateCancelled):return
                except (RelayError,OSError,UnicodeError,EvidenceError):self._settle(d,'refused',req)
                break
        if self.active is None:return
        d,current,pages=self.active
        if (d/'cancel.json').exists():
            try:cancel_review(current,cancelled=cancelled);self._settle(d,'cancelled',current.request_id)
            except (RelayError,OSError):self._settle(d,'uncertain',current.request_id)
            self._retire_active();return
        if pages is not None and not (current.directory/'review-reply.json').exists():
            try:pages.pump(current,cancelled=cancelled)
            except (RelayPending,RelayGateCancelled):return
            except (RelayError,OSError):
                self._settle(d,'uncertain',current.request_id);self._retire_active();return
        try:verdict=consume_verdict(current,cancelled=cancelled,
                                    page_coverage=(lambda:pages.complete) if pages is not None else None)
        except RelayMissingCoverage:
            try:cancel_review(current,cancelled=cancelled);self._settle(d,'refused',current.request_id)
            except (RelayError,OSError):self._settle(d,'uncertain',current.request_id)
            self._retire_active();return
        except (RelayPending,RelayGateCancelled):return
        except (RelayError,OSError):self._settle(d,'uncertain',current.request_id);self._retire_active();return
        if (d/'cancel.json').exists():
            self._settle(d,'uncertain',current.request_id);self._retire_active();return
        try:
            atomic_write_once(d/'verdict.json',verdict)
            atomic_write_once(d/'reply.json',_wire(dict(Role='reviewer',RequestId=current.request_id,PacketDigest=current.digest,VerdictSHA256=sha(verdict),RunId=self.run_id,Generation=self.generation,LinkNonce=self.nonce)))
        except OSError:self._settle(d,'uncertain',current.request_id)
        self._retire_active()

    def close(self,cancelled=None):
        if self.closed:return
        self.closed=True
        if self.active is not None:
            d,request,_=self.active
            try:cancel_review(request,cancelled=cancelled);self._settle(d,'cancelled',request.request_id)
            except (RelayError,OSError):self._settle(d,'uncertain',request.request_id)
            self._retire_active()
        atomic_write_once(self.root/'reviewer-closed.json',_wire(dict(Role='reviewer',RunId=self.run_id,Generation=self.generation,LinkNonce=self.nonce)))
