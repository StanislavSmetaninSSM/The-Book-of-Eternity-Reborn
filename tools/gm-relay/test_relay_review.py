"""Tests for the maintained, detached verdict-only role queue."""
import json
import tempfile
import subprocess
import sys
import unittest
from pathlib import Path
from relay_contract import RelayAnswered, RelayClosed, RelayMismatch, RelayPending, read_request, request_close, sha
from relay_review import ReviewOwner, open_review, read_review, publish_verdict, consume_verdict, cancel_review


class ReviewerQueueTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.queue = Path(self.temp.name)
        self.owner = ReviewOwner('a'*32, 'b'*32, 'soul', 'turn-request', 42, 1)
        self.request_id='c'*32
        self.packet=json.dumps(dict(schemaVersion=1,session='soul',generation='b'*32,request='turn-request',turn=42,attempt=1,documents=[]),ensure_ascii=False).encode()
        self.instructions='Проверить только данные'.encode()

    def start(self):
        return open_review(self.queue,self.owner,self.request_id,sha(self.packet),self.packet,self.instructions,request_bytes=4096,verdict_bytes=1024)

    def verdict(self):
        return json.dumps(dict(schemaVersion=1,packetDigest=sha(self.packet),verdict='pass',reviewedDocuments=[],findings=[])).encode()

    def test_detached_review_is_not_a_gm_request_and_consumed_once(self):
        original=self.start();observed=read_review(self.queue,original.directory)
        self.assertEqual(original,observed);self.assertEqual(self.packet,observed.packet);self.assertEqual(self.instructions,observed.instructions)
        with self.assertRaises(RelayMismatch):read_request(self.queue,original.directory)
        publish_verdict(observed,self.verdict(),adapter_id='independent-reviewer')
        self.assertEqual(self.verdict(),consume_verdict(original))
        with self.assertRaises(RelayAnswered):consume_verdict(original)
        with self.assertRaises(RelayAnswered):publish_verdict(observed,self.verdict(),adapter_id='a-second-worker')
        self.assertFalse((original.directory/'executing-response.json').exists());self.assertFalse((original.directory/'started.json').exists())

    def test_repair_attempt_never_reuses_prior_directory_or_verdict(self):
        original=self.start();publish_verdict(original,self.verdict(),adapter_id='reviewer')
        other=ReviewOwner('a'*32,'b'*32,'soul','turn-request',42,2)
        with self.assertRaises(RelayMismatch):open_review(self.queue,other,'d'*32,sha(self.packet),self.packet,self.instructions,request_bytes=4096,verdict_bytes=1024)
        self.assertEqual(self.verdict(),consume_verdict(original))

    def test_cancel_before_publication_refuses_late_reply(self):
        original=self.start();cancel_review(original)
        with self.assertRaises(RelayClosed):publish_verdict(original,self.verdict(),adapter_id='reviewer')
        with self.assertRaises(RelayClosed):consume_verdict(original)
        self.assertFalse((original.directory/'review-verdict.json').exists())
        self.assertFalse((self.queue/'close-request.json').exists())

    def test_original_queue_close_keeps_already_written_late_reply_inert(self):
        original=self.start();publish_verdict(original,self.verdict(),adapter_id='reviewer');request_close(self.queue)
        with self.assertRaises(RelayClosed):consume_verdict(original)
        self.assertFalse((original.directory/'review-received.json').exists())

    def test_modified_detached_bytes_or_wrong_digest_refuses_before_writing(self):
        with self.assertRaises(RelayMismatch):open_review(self.queue,self.owner,self.request_id,'0'*64,self.packet,self.instructions,request_bytes=4096,verdict_bytes=1024)
        self.assertFalse((self.queue/('review-'+self.request_id)).exists())
        original=self.start();(original.directory/'review-packet.json').write_bytes(self.packet+b' ')
        with self.assertRaises(RelayMismatch):publish_verdict(original,self.verdict(),adapter_id='reviewer')
        self.assertFalse((original.directory/'review-verdict.json').exists())

    def test_response_failure_is_not_replayed(self):
        original=self.start()
        with self.assertRaises(RelayPending):consume_verdict(original)
        with self.assertRaises(RelayMismatch):publish_verdict(original,b'x'*1025,adapter_id='reviewer')
        (original.directory/'review-verdict.json').write_bytes(self.verdict())
        with self.assertRaises(RelayAnswered):publish_verdict(original,self.verdict(),adapter_id='reviewer')
        with self.assertRaises(RelayPending):consume_verdict(original)

    def test_worker_commands_are_explicitly_role_separated(self):
        original=self.start()
        worker=Path(__file__).with_name('relay_worker.py')
        def invoke(*args):return subprocess.run([sys.executable,'-B',str(worker),*map(str,args)],capture_output=True,check=False)
        wrong=invoke('inspect',original.directory)
        self.assertNotEqual(0,wrong.returncode)
        observed=invoke('review-inspect',original.directory)
        self.assertEqual(0,observed.returncode,observed.stderr.decode())
        wire=json.loads(observed.stdout)
        self.assertEqual('reviewer',wire['Request']['Role'])
        self.assertEqual(self.packet.decode(),wire['Packet'])
        self.assertEqual(self.instructions.decode(),wire['Instructions'])
        self.assertNotIn('GameRequest',wire)
        answer=self.queue/'answer.json';answer.write_bytes(self.verdict())
        wrong=invoke('answer',original.directory,answer,'--adapter','gm')
        self.assertNotEqual(0,wrong.returncode)
        reply=invoke('review-answer',original.directory,answer,'--adapter','independent-reviewer')
        self.assertEqual(0,reply.returncode,reply.stderr.decode())
        self.assertEqual(False,json.loads(reply.stdout)['Accepted'])
        self.assertEqual(self.verdict(),consume_verdict(original))
