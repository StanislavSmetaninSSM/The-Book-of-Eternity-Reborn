"""Original GM page role: isolated from reviewer and response execution."""
import json
import os
import threading
import time
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from relay_contract import RelayClosed, RelayMismatch, read_request, sha


class GmHistoryPagesTests(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name)
        self.source=self.root/"original.history.json"
        records=[dict(turn=i,sessionId="session",requestId=f"request-{i}",note="Лес"*4000) for i in range(4)]
        self.raw=json.dumps(dict(schemaVersion=2,entries=records),ensure_ascii=False,separators=(",",":")).encode()
        self.source.write_bytes(self.raw)

    def bind(self, attempt=1, digest=None):
        from relay_gm_pages import GmHistoryPages
        return GmHistoryPages(self.source, "session", "request-42", "a"*32, "request-owner", attempt,
                              digest or sha(self.raw))

    def test_catalog_late_exact_anchor_and_next_are_role_and_attempt_bound(self):
        with self.bind() as first:
            catalog=first.catalog()
            self.assertEqual(4,catalog["recordCount"])
            self.assertEqual(sha(self.raw),catalog["sourceSHA256"])
            page=first.read(dict(command="open",section="original.history",turn=2,
                                 sessionId="session",requestId="request-2"))
            self.assertEqual(2,page["firstOrdinal"])
            self.assertIsNotNone(page["next"])
            tail=first.read(dict(command="next",cursor=page["next"]))
            self.assertEqual(3,tail["firstOrdinal"])
        with self.assertRaises(RelayClosed):
            first.read(dict(command="next",cursor=page["next"]))
        with self.bind(2) as replacement:
            self.assertRaises(RelayMismatch,replacement.read,dict(command="next",cursor=page["next"]))
            self.assertRaises(RelayMismatch,replacement.read,dict(command="open",section="readback.history",ordinal=0))

    @unittest.skipUnless(os.name=="posix","POSIX shared witness semantics")
    def test_competing_writer_is_waited_and_read_lock_is_released(self):
        import fcntl
        with self.source.open("r+b") as writer:
            fcntl.flock(writer,fcntl.LOCK_EX)
            timer=threading.Timer(.15,lambda:fcntl.flock(writer,fcntl.LOCK_UN))
            timer.start()
            try:
                started=time.monotonic()
                with self.bind() as pages:
                    self.assertGreaterEqual(time.monotonic()-started,.95)
                    # No original read lock is held during model deliberation.
                    fcntl.flock(writer,fcntl.LOCK_EX|fcntl.LOCK_NB)
                    fcntl.flock(writer,fcntl.LOCK_UN)
                    self.assertEqual(4,pages.catalog()["recordCount"])
            finally:timer.join()

    @unittest.skipUnless(os.name=="posix","POSIX shared witness semantics")
    def test_later_page_waits_on_original_writer_without_rebuilding_index(self):
        import fcntl
        with self.bind() as pages, self.source.open("r+b") as writer:
            fcntl.flock(writer,fcntl.LOCK_EX)
            timer=threading.Timer(.15,lambda:fcntl.flock(writer,fcntl.LOCK_UN))
            timer.start()
            try:
                started=time.monotonic()
                page=pages.read(dict(command="open",section="original.history",ordinal=3))
                self.assertEqual(3,page["firstOrdinal"])
                self.assertGreaterEqual(time.monotonic()-started,.95)
            finally:timer.join()

    def make_request(self):
        queue=self.root/"queue";queue.mkdir()
        directory=queue/"request-1-original";directory.mkdir()
        session=self.root/"session";session.mkdir()
        identity=dict(sessionId="session",requestId="request-42",turnNumber=42)
        turn=json.dumps(identity).encode()
        paths={"input/turn_request.json":turn,
               "game_state/control/pending_turn_snapshot.json":turn,
               "game_state/control/pending_turn_snapshot.authority.json":b"authority"}
        for path,data in paths.items():
            target=session/path;target.parent.mkdir(parents=True,exist_ok=True);target.write_bytes(data)
        witnesses={path:sha(data) for path,data in paths.items()}
        goal=b"GM read only"
        header=dict(QueueId=directory.name,Kind="turn",Model="gm",SessionPath=str(session),
                    RequestPath="input/turn_request.json",PromptSHA256=sha(goal),RequestSHA256=sha(turn),
                    TurnRequestSHA256=sha(turn),TurnIdentity=identity,Witnesses=witnesses)
        (directory/"request.json").write_text(json.dumps(header))
        (directory/"prompt.txt").write_bytes(goal)
        (directory/"game-request.json").write_bytes(turn)
        return read_request(queue,directory)

    def test_original_worker_catalog_page_and_answer_retire_distinct_role(self):
        from relay_gm_pages import GmPageLink, publish_gm_page, read_gm_page_reply
        request=self.make_request()
        with GmPageLink(request,lambda req:self.bind()) as link:
            command=self.root/"command.json"
            command.write_text('{"command":"catalog"}',encoding="utf8")
            worker=Path(__file__).with_name("relay_worker.py")
            child=subprocess.Popen([sys.executable,"-B",str(worker),"gm-page",str(request.directory),str(command)],
                                   stdout=subprocess.PIPE,stderr=subprocess.PIPE)
            try:
                deadline=time.monotonic()+5
                while not list((request.directory/"gm-page-commands").glob("*.json")) and child.poll() is None:
                    self.assertLess(time.monotonic(),deadline);time.sleep(.02)
                link.pump()
                stdout,stderr=child.communicate(timeout=5)
                self.assertEqual(0,child.returncode,stderr.decode())
                self.assertEqual(4,json.loads(stdout)["Data"]["recordCount"])
            finally:
                if child.poll() is None:child.kill();child.communicate()
            identity=publish_gm_page(request,dict(command="open",section="original.history",ordinal=2))
            link.pump();page=read_gm_page_reply(request,identity)
            self.assertEqual(2,page["Data"]["firstOrdinal"])
            self.assertFalse((request.directory/"reply.json").exists())
            self.assertFalse((request.directory/"execution.json").exists())
            (request.directory/"reply.json").write_bytes(b"{}")
            link.pump()
            with self.assertRaises(RelayClosed):
                publish_gm_page(request,dict(command="next",cursor=page["Data"]["next"]))

    def test_original_gm_mailbox_serves_fragmented_canonical_record_then_next(self):
        from relay_gm_pages import GmPageLink,publish_gm_page,read_gm_page_reply
        big=json.dumps(dict(turn=99,sessionId="session",requestId="large",note="Лес 🌲"*140000),
                       ensure_ascii=False,separators=(",",":")).encode()
        self.assertGreater(len(big),1024*1024)
        tail=json.dumps(dict(turn=100,sessionId="session",requestId="tail")).encode()
        self.raw=b'{"schemaVersion":2,"entries":['+big+b','+tail+b']}'
        self.source.write_bytes(self.raw)
        request=self.make_request()
        with GmPageLink(request,lambda req:self.bind()) as link:
            def page(command):
                identity=publish_gm_page(request,command);link.pump()
                reply=read_gm_page_reply(request,identity)
                self.assertEqual("ok",reply["Status"])
                return reply["Data"]
            command=dict(command="open",section="original.history",ordinal=0)
            parts=[]
            while True:
                payload=page(command);f=payload["fragment"];chunk=f["text"].encode()
                self.assertEqual(sha(chunk),f["chunkSHA256"]);parts.append(chunk)
                self.assertFalse((request.directory/"reply.json").exists())
                self.assertFalse((request.directory/"execution.json").exists())
                command=dict(command="next",cursor=payload["next"])
                if f["index"]+1==f["count"]:break
            self.assertEqual(big,b"".join(parts))
            self.assertEqual(100,page(command)["records"][0]["turn"])
            (request.directory/"reply.json").write_bytes(b"{}");link.pump()
            with self.assertRaises(RelayClosed):publish_gm_page(request,command)

    def test_answer_winning_during_source_bind_never_publishes_page(self):
        from relay_gm_pages import GmPageLink, publish_gm_page
        request=self.make_request()
        identity=publish_gm_page(request,dict(command="catalog"))
        pages=[]
        def bind(req):
            pages.append(self.bind())
            (request.directory/"reply.json").write_bytes(b"{}")
            return pages[-1]
        with GmPageLink(request,bind) as link:
            link.pump()
            self.assertTrue(link.closed)
            self.assertFalse((request.directory/"gm-page-replies"/(identity+".json")).exists())
            self.assertFalse((request.directory/"execution.json").exists())
            with self.assertRaises(RelayClosed):pages[0].catalog()

    def test_wrong_digest_refused_before_catalog(self):
        with self.assertRaises(RelayMismatch):
            self.bind(digest="b"*64)

    def test_changed_original_record_refused(self):
        with self.bind() as first:
            self.source.write_bytes(self.raw.replace(b"request-3",b"request-X"))
            with self.assertRaises(RelayMismatch):
                first.read(dict(command="open",section="original.history",ordinal=3))


if __name__=="__main__":
    unittest.main()
