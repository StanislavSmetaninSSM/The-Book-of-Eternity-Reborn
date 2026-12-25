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
