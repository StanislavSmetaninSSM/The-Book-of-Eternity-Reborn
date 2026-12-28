import json
import os
import subprocess
import sys
import time
import tempfile
import unittest
from pathlib import Path
from relay_contract import RelayClosed, RelayMismatch, sha
from relay_review import read_review,publish_verdict
from relay_review_link import ReviewerLink

class ReviewLinkTests(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory();self.addCleanup(self.tmp.cleanup)
        root=Path(self.tmp.name);self.link=root/'link'; self.link.mkdir();self.queue=root/'queue';self.queue.mkdir()
        self.run='a'*32;self.gen='b'*32;self.nonce='d'*32;self.req='c'*32
        self.role=ReviewerLink(self.link,self.queue,self.run,self.gen,self.nonce)
        self.packet=json.dumps(dict(schemaVersion=1,session='s',generation=self.gen,request='r',turn=42,attempt=1,documents=[])).encode(); self.instructions=b'independent role'
    def create(self,nonce=None):
        d=self.link/('exchange-'+self.req);d.mkdir();(d/'packet.json').write_bytes(self.packet);(d/'instructions.txt').write_bytes(self.instructions)
        (d/'request.json').write_text(json.dumps(dict(RequestId=self.req,PacketDigest=sha(self.packet),RunId=self.run,Generation=self.gen,LinkNonce=nonce or self.nonce,InstructionsSHA256=sha(self.instructions),RequestBytes=4096,VerdictBytes=1024)),encoding='utf8');return d
    def _paged_create(self,attempt=1,required=3,note_repeat=4000):
        rows=[json.dumps(dict(turn=i,sessionId="s",requestId=f"r{i}",note="Лес"*note_repeat),
                         ensure_ascii=False,separators=(",",":")).encode() for i in range(4)]
        history=b'{"schemaVersion":2,"entries":['+b','.join(rows)+b']}'
        catalog=[dict(section=section,sourceFormat="canonical-history-v2",
                      sourceSHA256=sha(history),sourceBytes=len(history),recordCount=len(rows),
                      requiredOrdinal=required) for section in ("original.history","readback.history")]
        self.packet=json.dumps(dict(schemaVersion=2,session="s",generation=self.gen,request="r",turn=42,
                                    attempt=attempt,documents=[],historySources=catalog)).encode()
        d=self.create()
        for item in catalog:(d/(item["section"]+".json")).write_bytes(history)
        return d

    def test_actual_paged_review_link_serves_required_records_and_retires_cursors(self):
        import relay_review
        d=self._paged_create();self.role.pump()
        directory=self.queue/("review-"+self.req)
        self.assertTrue(directory.exists(),"actual maintained reviewer link did not bind paged source")
        req=read_review(self.queue,directory)
        def command(section,body):
            identity=relay_review.publish_page_command(req,section,body)
            self.role.pump()
            return relay_review.read_page_reply(req,identity)
        # Leave room for one bounded record per page and an explicit continuation.
        first=command("original.history",dict(command="open",section="original.history",ordinal=2))
        self.assertEqual("ok",first["Status"])
        row=json.loads(first["Page"]);self.assertEqual(2,row["firstOrdinal"])
        self.assertIsNotNone(row["next"])
        wrong=command("readback.history",dict(command="next",cursor=row["next"]))
        self.assertEqual("refused",wrong["Status"])
        last=command("original.history",dict(command="next",cursor=row["next"]))
        self.assertEqual("ok",last["Status"])
        self.assertEqual(3,json.loads(last["Page"])["firstOrdinal"])
        candidate=command("readback.history",dict(command="open",section="readback.history",ordinal=3))
        self.assertEqual("ok",candidate["Status"])
        self.assertEqual(3,json.loads(candidate["Page"])["firstOrdinal"])
        verdict=json.dumps(dict(findings=[dict(evidence=[dict(documentId="readback.history",
            pointer="/entries/3/turn",value=3)])])).encode()
        publish_verdict(req,verdict,adapter_id="independent")
        self.role.pump()
        self.assertEqual(verdict,(d/"verdict.json").read_bytes())
        self.assertFalse((directory/"executing-response.json").exists())
        self.assertFalse((directory/"started.json").exists())
        with self.assertRaises(RelayClosed):
            relay_review.publish_page_command(req,"readback.history",dict(command="open",section="readback.history",ordinal=3))

    def test_required_fragment_is_not_covered_until_complete_real_read(self):
        from relay_review import publish_page_command,read_page_reply
        d=self._paged_create(note_repeat=12000);self.role.pump()
        req=read_review(self.queue,self.queue/("review-"+self.req))
        def page(section,body):
            identity=publish_page_command(req,section,body);self.role.pump()
            reply=read_page_reply(req,identity);self.assertEqual("ok",reply["Status"])
            return json.loads(reply["Page"])
        for section in ("original.history","readback.history"):
            first=page(section,dict(command="open",section=section,ordinal=3))
            self.assertIn("fragment",first)
            self.assertEqual(0,first["fragment"]["index"])
            self.assertFalse(self.role.active[2].complete)
            # Repeated delivery of the first fragment is not completion.
            self.assertEqual(first, page(section,dict(command="open",section=section,ordinal=3)))
        publish_verdict(req,b'{}',adapter_id="independent")
        self.role.pump()
        self.assertFalse((req.directory/"review-received.json").exists())
        self.assertEqual("refused",json.loads((d/"settled.json").read_bytes())["State"])

    def test_all_required_fragments_allow_exact_role_verdict(self):
        from relay_review import publish_page_command,read_page_reply
        d=self._paged_create(note_repeat=12000);self.role.pump()
        req=read_review(self.queue,self.queue/("review-"+self.req))
        for section in ("original.history","readback.history"):
            body=dict(command="open",section=section,ordinal=3)
            while True:
                identity=publish_page_command(req,section,body);self.role.pump()
                reply=read_page_reply(req,identity);self.assertEqual("ok",reply["Status"])
                part=json.loads(reply["Page"]);self.assertIn("fragment",part)
                if part["next"] is None:break
                body=dict(command="next",cursor=part["next"])
        self.assertTrue(self.role.active[2].complete)
        verdict=json.dumps(dict(findings=[dict(evidence=[dict(documentId="readback.history",
            pointer="/entries/3/turn",value=3)])])).encode()
        publish_verdict(req,verdict,adapter_id="independent");self.role.pump()
        self.assertEqual(verdict,(d/"verdict.json").read_bytes())

    def test_worker_page_command_uses_actual_original_reviewer_link(self):
        d=self._paged_create();self.role.pump();directory=self.queue/("review-"+self.req)
        self.assertTrue(directory.exists())
        command=Path(self.tmp.name)/"page.json"
        command.write_text('{"command":"open","section":"readback.history","ordinal":3}',encoding="utf8")
        worker=Path(__file__).with_name("relay_worker.py")
        call=[sys.executable,"-B",str(worker),"review-page",str(directory),"readback.history",str(command)]
        child=subprocess.Popen(call,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
        try:
            deadline=time.monotonic()+5
            while not list((directory/"page-commands").glob("*.json")) and child.poll() is None:
                self.assertLess(time.monotonic(),deadline,"worker never published original page command")
                time.sleep(.02)
            self.role.pump()
            stdout,stderr=child.communicate(timeout=5)
            self.assertEqual(0,child.returncode,stderr.decode())
            result=json.loads(stdout)
            self.assertEqual("ok",result["Status"])
            self.assertEqual(3,json.loads(result["Page"])["firstOrdinal"])
            self.assertFalse((directory/"executing-response.json").exists())
            self.role.close()
            stale=subprocess.run(call,capture_output=True,timeout=3)
            self.assertNotEqual(0,stale.returncode)
        finally:
            if child.poll() is None:child.terminate();child.wait(timeout=3)

    def test_paged_review_cannot_consume_verdict_without_required_page(self):
        d=self._paged_create();self.role.pump();directory=self.queue/("review-"+self.req)
        self.assertTrue(directory.exists())
        req=read_review(self.queue,directory)
        publish_verdict(req,b'{}',adapter_id="independent")
        self.role.pump()
        self.assertFalse((d/"reply.json").exists())
        self.assertFalse((directory/"review-received.json").exists())
        self.assertEqual("refused",json.loads((d/"settled.json").read_bytes())["State"])

    def test_actual_repair_exchange_cannot_use_previous_cursor_even_same_bytes(self):
        from relay_review import publish_page_command,read_page_reply
        d=self._paged_create();self.role.pump();directory=self.queue/("review-"+self.req)
        old=read_review(self.queue,directory)
        def page(request,section,body):
            command_id=publish_page_command(request,section,body)
            self.role.pump()
            return read_page_reply(request,command_id)
        first=page(old,"original.history",dict(command="open",section="original.history",ordinal=2))
        cursor=json.loads(first["Page"])["next"]
        self.assertIsNotNone(cursor)
        (d/"cancel.json").write_text("{}")
        self.role.pump()
        with self.assertRaises(RelayClosed):
            publish_page_command(old,"original.history",dict(command="next",cursor=cursor))
        self.req="e"*32
        d2=self._paged_create(attempt=2);self.role.pump()
        new=read_review(self.queue,self.queue/("review-"+self.req))
        self.assertNotEqual(old.request_id,new.request_id)
        self.assertEqual(2,new.owner.attempt)
        self.assertEqual("refused",page(new,"original.history",dict(command="next",cursor=cursor))["Status"])
        fresh=page(new,"original.history",dict(command="open",section="original.history",ordinal=2))
        self.assertEqual("ok",fresh["Status"])
        self.assertNotEqual(cursor,json.loads(fresh["Page"])["next"])
        self.assertFalse((d2/"reply.json").exists())
        self.role.close()

    def test_verdict_cannot_cite_unserved_optional_history_record(self):
        from relay_review import publish_page_command,read_page_reply
        d=self._paged_create();self.role.pump();req=read_review(self.queue,self.queue/("review-"+self.req))
        for section in ("original.history","readback.history"):
            command_id=publish_page_command(req,section,dict(command="open",section=section,ordinal=3))
            self.role.pump();self.assertEqual("ok",read_page_reply(req,command_id)["Status"])
        # The required records were served, but the purported evidence from
        # an earlier record was never delivered through this exact role.
        verdict=json.dumps(dict(findings=[dict(evidence=[dict(documentId="original.history",
            pointer="/entries/0/turn",value=0)])])).encode()
        publish_verdict(req,verdict,adapter_id="independent")
        self.role.pump()
        self.assertFalse((req.directory/"review-received.json").exists())
        self.assertEqual("refused",json.loads((d/"settled.json").read_bytes())["State"])

    def test_changed_paged_source_record_is_refused_without_coverage(self):
        from relay_review import publish_page_command,read_page_reply
        d=self._paged_create();self.role.pump();directory=self.queue/("review-"+self.req)
        req=read_review(self.queue,directory);path=d/"readback.history.json"
        raw=path.read_bytes();position=raw.index(b'"turn":3')
        with path.open("r+b") as stream:
            stream.seek(position);stream.write(b'"turn":9')
        command_id=publish_page_command(req,"readback.history",dict(command="open",section="readback.history",ordinal=3))
        self.role.pump()
        result=read_page_reply(req,command_id)
        self.assertEqual("refused",result["Status"])
        self.assertEqual("changed_evidence",json.loads(result["Page"])["error"])
        self.assertFalse(self.role.active[2].complete)
        self.role.close()

    def test_paged_verdict_racing_read_poll_still_requires_coverage(self):
        from unittest.mock import patch
        d=self._paged_create();self.role.pump();directory=self.queue/("review-"+self.req)
        req=read_review(self.queue,directory)
        # Actual verdict publication appears after the outer no-reply hint.
        # No page read or proof occurred in this window.
        with patch.object(self.role.active[2],"pump",side_effect=lambda *a,**k:
                 publish_verdict(req,b'{}',adapter_id="independent")):
            self.role.pump()
        self.assertFalse((directory/"review-received.json").exists())
        self.assertFalse((d/"reply.json").exists())
        self.assertEqual("refused",json.loads((d/"settled.json").read_bytes())["State"])

    def test_paged_review_refuses_foreign_source_digest_before_queue(self):
        d=self._paged_create();(d/"readback.history.json").write_bytes(b"{}")
        self.role.pump()
        self.assertFalse((self.queue/("review-"+self.req)).exists())
        self.assertEqual("refused",json.loads((d/"settled.json").read_bytes())["State"])

    def test_registered_link_delivers_only_original_verdict(self):
        ready=json.loads((self.link/'reviewer-ready.json').read_bytes());self.assertEqual(self.nonce,ready['LinkNonce']);self.assertEqual(self.run,ready['RunId'])
        d=self.create();self.role.pump(); original=read_review(self.queue,self.queue/('review-'+self.req));self.assertEqual('reviewer',json.loads(original.header)['Role'])
        self.assertEqual(self.packet,original.packet); verdict=b'{"raw":"verdict"}';publish_verdict(original,verdict,adapter_id='independent')
        self.role.pump();self.assertEqual(verdict,(d/'verdict.json').read_bytes()); reply=json.loads((d/'reply.json').read_bytes());self.assertEqual(sha(verdict),reply['VerdictSHA256']);self.assertEqual(self.req,reply['RequestId']); self.role.pump();self.assertFalse((original.directory/'executing-response.json').exists())
    def test_waiting_ticks_do_not_reread_detached_packet(self):
        from unittest.mock import patch
        import relay_review
        d=self.create();self.role.pump()
        reads=[];actual_read=relay_review.read_bounded
        def observe(path,**kwargs):
            data=actual_read(path,**kwargs)
            reads.append((path.name,len(data)))
            return data
        with patch.object(relay_review,'read_bounded',side_effect=observe):
            for _ in range(3):self.role.pump()
        self.assertEqual([],reads)
        self.assertFalse((d/'reply.json').exists())
        original=read_review(self.queue,self.queue/('review-'+self.req))
        publish_verdict(original,b'{}',adapter_id='independent')
        reads.clear()
        with patch.object(relay_review,'read_bounded',side_effect=observe):
            self.role.pump()
        self.assertEqual(['review-reply.json','review-request.json','review-packet.json',
                          'review-instructions.txt','review-verdict.json'],[path for path,_ in reads])
        self.assertEqual(b'{}',(d/'verdict.json').read_bytes())

    def test_pending_packet_mutation_refuses_at_reply_admission(self):
        d=self.create();self.role.pump()
        original=read_review(self.queue,self.queue/('review-'+self.req))
        publish_verdict(original,b'{}',adapter_id='independent')
        (original.directory/'review-packet.json').write_bytes(self.packet+b' ')
        self.role.pump()
        self.assertFalse((original.directory/'review-received.json').exists())
        self.assertFalse((d/'reply.json').exists())
        self.assertEqual('uncertain',json.loads((d/'settled.json').read_bytes())['State'])

    def test_foreign_link_refuses_before_review_queue_creation(self):
        d=self.create(nonce='e'*32);self.role.pump();self.assertFalse((self.queue/('review-'+self.req)).exists());self.assertEqual('refused',json.loads((d/'settled.json').read_bytes())['State'])
    def test_cancel_after_publish_before_consume_prevents_verdict(self):
        d=self.create();self.role.pump();r=read_review(self.queue,self.queue/('review-'+self.req));publish_verdict(r,b'{}',adapter_id='independent');(d/'cancel.json').write_text('{}');self.role.pump();self.assertFalse((d/'reply.json').exists());self.assertEqual('cancelled',json.loads((d/'settled.json').read_bytes())['State'])
    def test_original_close_retires_pending_role(self):
        d=self.create();self.role.pump();r=read_review(self.queue,self.queue/('review-'+self.req));self.role.close();self.assertEqual('cancelled',json.loads((d/'settled.json').read_bytes())['State']);with_late=lambda:publish_verdict(r,b'{}',adapter_id='late')
        with self.assertRaises(RelayClosed):with_late()

    @unittest.skipUnless(os.name=='posix','Linux actual PTY fixture')
    def test_maintained_terminal_process_pumps_role_without_gm_request(self):
        import pty
        from relay_contract import request_close
        # A fresh bridge-owned link is negotiated by the actual relay CLI, not by the fixture.
        cli_link=Path(self.tmp.name)/'native-link';cli_link.mkdir()
        cli_queue=Path(self.tmp.name)/'native-queue';cli_queue.mkdir()
        session=Path(self.tmp.name)/'game_session';session.mkdir()
        master,slave=pty.openpty()
        env=dict(os.environ,BOE_REVIEWER_LINK_ROOT=str(cli_link),BOE_REVIEWER_LINK_RUN=self.run,BOE_REVIEWER_LINK_GENERATION=self.gen,BOE_REVIEWER_LINK_NONCE=self.nonce)
        proc=subprocess.Popen([sys.executable,'-B',str(Path(__file__).with_name('relay_cli.py')),'--session',str(session),'--queue',str(cli_queue)],stdin=slave,stdout=slave,stderr=slave,env=env)
        os.close(slave)
        def await_file(path):
            end=time.monotonic()+6
            while not path.exists() and proc.poll() is None and time.monotonic()<end:time.sleep(.05)
            self.assertTrue(path.exists(),str(path))
        try:
            await_file(cli_link/'reviewer-ready.json')
            self.link=cli_link
            d=self.create();await_file(cli_queue/('review-'+self.req)/'review-request.json')
            review=read_review(cli_queue,cli_queue/('review-'+self.req));publish_verdict(review,b'{"raw":"native-fixture"}',adapter_id='independent-native-context')
            await_file(d/'reply.json');self.assertEqual(b'{"raw":"native-fixture"}',(d/'verdict.json').read_bytes())
            self.assertFalse(list(cli_queue.glob('request-*')))
            request_close(cli_queue);await_file(cli_queue/'closed.json');await_file(cli_link/'reviewer-closed.json')
        finally:
            if proc.poll() is None:
                proc.terminate()
                try:proc.wait(timeout=5)
                except subprocess.TimeoutExpired:proc.kill();proc.wait(timeout=5)
            os.close(master)
        self.assertEqual(0,proc.returncode)
