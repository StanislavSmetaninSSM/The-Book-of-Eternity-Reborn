"""Run with python3 -B -m unittest discover -s tools/gm-relay -p test_relay_evidence.py."""
import hashlib
import io
import inspect
import json
import unittest

from relay_evidence import EvidenceError, EvidenceScope, HistoryPager


def record(turn, text="город открыт"):
    return (json.dumps({"turn": turn, "sessionId": "s", "requestId": "r", "text": text}, ensure_ascii=False) + "\n").encode()


class TrackedFile(io.BytesIO):
    reads = None
    line_reads = None

    def readline(self, size=-1):
        if self.line_reads is not None:
            self.line_reads.append((self.tell(), size))
        return super().readline(size)

    def read(self, size=-1):
        if self.reads is not None:
            self.reads.append((self.tell(), size))
        return super().read(size)


class HistoryPagerTests(unittest.TestCase):
    def pager(self, data, role="reviewer", attempt=1, budget=350, expected=None):
        source = TrackedFile(data)
        self.addCleanup(source.close)
        scope = EvidenceScope(role, "owner-1", 2, "request-41", attempt)
        pager = HistoryPager(source, scope, expected or hashlib.sha256(data).hexdigest(), page_bytes=budget)
        self.addCleanup(pager.close)
        source.reads = []
        source.line_reads = []
        return pager, source

    def test_actual_revision_two_source_pages_only_selected_raw_receipts(self):
        self.assertIn("source_format", inspect.signature(HistoryPager).parameters)
        # Canonical receipt history is an object, not a JSONL save.
        # Historical records include the exact UTF-8 content and raw pretty
        # whitespace; punctuation inside a string cannot alter entry boundaries.
        rows = [json.dumps(dict(turn=i, sessionId="сессия", requestId=f"req-{i}",
                               note='Лес [ { } ] \" \n 🌲' * 3),
                           ensure_ascii=False, indent=1).encode("utf8") for i in range(2000)]
        prefix = b'\xef\xbb\xbf{ "schemaVersion": 2, "entries": [\n '
        data = prefix + b',\n '.join(rows) + b'\n ] }\n'
        source = TrackedFile(data)
        self.addCleanup(source.close)
        scope = EvidenceScope("reviewer", "41db7746c1b249b38d4637c589ae6e5b",
                              "ec7dcbf3b1574b0886353befcab8966e", "current-request", 2)
        pager = HistoryPager(source, scope, hashlib.sha256(data).hexdigest(),
                             page_bytes=350, source_format="canonical-history-v2")
        self.addCleanup(pager.close)
        # The raw bytes, not a reserialized object, appear in the bounded page.
        source.reads, source.line_reads = [], []
        first = pager.command(b'{"command":"open","section":"history","ordinal":1997}')
        first_data = json.loads(first)
        self.assertEqual(1997, first_data["firstOrdinal"])
        self.assertIn(rows[1997], first)
        self.assertEqual([dict(turn=1997, sessionId="сессия", requestId="req-1997",
                               note=json.loads(rows[1997])["note"])], first_data["records"])
        self.assertEqual([(data.index(rows[1997]), len(rows[1997]))], source.reads)
        next_page = pager.command(json.dumps(dict(command="next", cursor=first_data["next"])).encode())
        self.assertIn(rows[1998], next_page)
        self.assertEqual(1998,json.loads(next_page)["firstOrdinal"])
        self.assertEqual([(data.index(rows[i]), len(rows[i])) for i in (1997,1998)], source.reads)
        self.assertEqual([],source.line_reads)
        same = pager.open_at(1997, session="сессия", request="req-1997")
        self.assertEqual(first,same)
        gm_source = TrackedFile(data)
        self.addCleanup(gm_source.close)
        gm = HistoryPager(gm_source, EvidenceScope("gm",scope.owner,scope.generation,scope.request,scope.attempt),
                          hashlib.sha256(data).hexdigest(), page_bytes=350,source_format="canonical-history-v2")
        self.addCleanup(gm.close)
        with self.assertRaisesRegex(EvidenceError,"invalid_cursor"):
            gm.next(first_data["next"])

    def test_distinct_history_sections_catalogue_and_cursors(self):
        self.assertIn("section", inspect.signature(HistoryPager).parameters)
        records = [record(i, "я" * 70)[:-1] for i in (1,2)]
        data = b'{"entries":[' + b', '.join(records) + b'],"schemaVersion":2}'
        scope = EvidenceScope("reviewer","owner", "ec7dcbf3b1574b0886353befcab8966e", "request", 1)
        digest = hashlib.sha256(data).hexdigest()
        original = HistoryPager(io.BytesIO(data),scope,digest,page_bytes=350,
                                source_format="canonical-history-v2",section="original.history")
        candidate = HistoryPager(io.BytesIO(data),scope,digest,page_bytes=350,
                                 source_format="canonical-history-v2",section="readback.history")
        self.addCleanup(original.close); self.addCleanup(candidate.close)
        self.assertEqual(dict(section="original.history", sourceFormat="canonical-history-v2",
                              sourceSHA256=digest, sourceBytes=len(data), recordCount=2), original.catalog())
        self.assertEqual("readback.history",candidate.catalog()["section"])
        before = json.loads(original.command(b'{"command":"open","section":"original.history","ordinal":0}'))
        self.assertEqual("original.history",before["section"])
        with self.assertRaisesRegex(EvidenceError,"invalid_cursor"):
            candidate.next(before["next"])
        with self.assertRaisesRegex(EvidenceError,"invalid_command"):
            original.command(b'{"command":"open","section":"readback.history","ordinal":0}')
        original.close()
        with self.assertRaisesRegex(EvidenceError,"closed"):
            original.catalog()

    def test_canonical_chunk_boundary_escape_and_changed_selected_bytes(self):
        prefix = b'{"entries":['
        begin = b'{"turn":1,"sessionId":"s","requestId":"r","note":"'
        padding = b"x" * (65535 - len(prefix) - len(begin))
        first = begin + padding + b'\\"brace { [ } ]","second":"ok"}'
        # The escape backslash is byte 65535; its escaped quote is
        # the first byte of the next source chunk.
        self.assertEqual(b'\\"', (prefix+first)[65535:65537])
        last = record(9)[:-1]
        data = prefix + first + b',  ' + last + b'],"schemaVersion":2}'
        src = TrackedFile(data)
        self.addCleanup(src.close)
        scope = EvidenceScope("reviewer", "owner", "ec7dcbf3b1574b0886353befcab8966e", "request", 1)
        pager = HistoryPager(src,scope,hashlib.sha256(data).hexdigest(),
                             page_bytes=131072,source_format="canonical-history-v2")
        self.addCleanup(pager.close)
        self.assertTrue(json.loads(pager.open_at(1))["records"][0]["note"].endswith('"brace { [ } ]'))
        src.seek(data.index(last));src.write(b'[')
        with self.assertRaisesRegex(EvidenceError,"changed_evidence"):
            pager.open_at(9)

    def test_canonical_history_source_requires_closed_root_and_exact_digest(self):
        self.assertIn("source_format", inspect.signature(HistoryPager).parameters)
        raw = record(1)[:-1]
        valid = b'{"entries":['+raw+b'],"schemaVersion":2}'
        scope = EvidenceScope("reviewer","owner", "ec7dcbf3b1574b0886353befcab8966e", "request",1)
        for data in (b'{"entries":['+raw+b'],"schemaVersion":1}',
                     b'{"entries":['+raw+b'],"schemaVersion":2,"extra":0}',
                     b'{"entries":['+raw+b'],"schemaVersion":2,"schemaVersion":2}',
                     b'{"entries":['+raw+b',],"schemaVersion":2}',
                     valid+b'{}', b'{"entries":[1],"schemaVersion":2}'):
            with self.subTest(data=data):
                with self.assertRaisesRegex(EvidenceError,"invalid_history"):
                    HistoryPager(io.BytesIO(data),scope,hashlib.sha256(data).hexdigest(),
                                 source_format="canonical-history-v2")
        with self.assertRaisesRegex(EvidenceError,"wrong_snapshot"):
            HistoryPager(io.BytesIO(valid),scope,"0"*64,source_format="canonical-history-v2")
        pager = HistoryPager(io.BytesIO(valid),scope,hashlib.sha256(valid).hexdigest(),
                             source_format="canonical-history-v2")
        self.addCleanup(pager.close)
        self.assertEqual(1,json.loads(pager.open_at(1))["records"][0]["turn"])

    def test_late_exact_lookup_and_continuation_read_only_selected_records(self):
        early = b"".join(record(i) for i in range(1, 4500))
        tail = [record(i, "лес" * 15) for i in [7100, 7200, 9900]]
        pager, source = self.pager(early + b"".join(tail), budget=325)
        first_wire = pager.open_at(7100)
        first = json.loads(first_wire)
        self.assertEqual([7100], [entry["turn"] for entry in first["records"]])
        self.assertEqual([(len(early), len(tail[0]))], source.reads)
        second = json.loads(pager.next(first["next"]))
        self.assertEqual(7200, second["records"][0]["turn"])
        last = json.loads(pager.next(second["next"]))
        self.assertEqual(9900, last["records"][0]["turn"])
        self.assertIsNone(last["next"])
        offset = len(early)
        expected_reads = []
        for row in tail:
            expected_reads.append((offset, len(row)))
            offset += len(row)
        self.assertEqual(expected_reads, source.reads)
        self.assertEqual([], source.line_reads)
        self.assertLessEqual(len(first_wire), 325)
        self.assertEqual(first_wire, pager.open_at(7100))
        with self.assertRaisesRegex(EvidenceError, "unknown_anchor"):
            pager.open_at(7101)

    def test_tokens_do_not_cross_role_attempt_or_close(self):
        data = record(30, "я" * 70) + record(44, "я" * 70)
        old, old_source = self.pager(data)
        gm, _ = self.pager(data, role="gm")
        repaired, _ = self.pager(data, attempt=2)
        cursor = json.loads(old.open_at(30))["next"]
        for pager in (gm, repaired):
            with self.assertRaisesRegex(EvidenceError, "invalid_cursor"):
                pager.next(cursor)
        with self.assertRaisesRegex(EvidenceError, "invalid_cursor"):
            old.next(cursor + "x")
        old.close()
        self.assertTrue(old_source.closed)
        with self.assertRaisesRegex(EvidenceError, "closed"):
            old.next(cursor)
        self.assertEqual(44, json.loads(gm.open_at(44))["records"][0]["turn"])

    def test_changed_selected_bytes_and_wrong_snapshot_digest_fail(self):
        data = record(30)
        pager, source = self.pager(data)
        source.seek(data.index("город".encode()))
        source.write("ог".encode())
        with self.assertRaisesRegex(EvidenceError, "changed_evidence"):
            pager.open_at(30)
        with self.assertRaisesRegex(EvidenceError, "wrong_snapshot"):
            self.pager(data, expected="0" * 64)

    def test_oversize_record_is_not_skipped_or_returned_partial(self):
        pager, source = self.pager(record(1, "я" * 130) + record(7))
        with self.assertRaisesRegex(EvidenceError, "record_too_large"):
            pager.open_at(1)
        self.assertEqual([], source.reads)
        self.assertEqual(7, json.loads(pager.open_at(7))["records"][0]["turn"])

    def test_eof_suffix_can_fit_even_when_a_continuation_page_cannot(self):
        first = record(1, "a" * 55)
        last = record(2, "")
        expected = b'{"section":"history","firstOrdinal":0,"records":[' + first[:-1] + b"," + last[:-1] + b'],"next":null}\n'
        self.assertGreater(len(expected), 128)
        for budget in (len(expected), len(expected) + 1):
            pager, source = self.pager(first + last, budget=budget)
            self.assertEqual(expected, pager.open_at(1))
            self.assertEqual([(0, len(first)), (len(first), len(last))], source.reads)
        pager, source = self.pager(first + last, budget=len(expected) - 1)
        with self.assertRaisesRegex(EvidenceError, "record_too_large"):
            pager.open_at(1)
        self.assertEqual([], source.reads)

    def test_continuation_budget_is_exact_in_utf8_bytes(self):
        first, last = record(1, "я" * 90), record(2, "🌲" * 90)
        probe, _ = self.pager(first + last, budget=400)
        page_size = len(probe.open_at(1))
        for budget in (page_size, page_size + 1):
            pager, source = self.pager(first + last, budget=budget)
            wire = pager.open_at(1)
            reply = json.loads(wire)
            self.assertEqual(page_size, len(wire))
            expected = b'{"section":"history","firstOrdinal":0,"records":[' + first[:-1] + b'],"next":"' + reply["next"].encode() + b'"}\n'
            self.assertEqual(expected, wire)
            self.assertEqual([(0, len(first))], source.reads)
        pager, source = self.pager(first + last, budget=page_size - 1)
        with self.assertRaisesRegex(EvidenceError, "record_too_large"):
            pager.open_at(1)
        self.assertEqual([], source.reads)

    def test_preserves_exact_multibyte_bytes_and_returns_no_partial_page(self):
        first, second = record(9, "Лес 🌲"), record(19, "дорога")
        pager, source = self.pager(first + second)
        expected = b'{"section":"history","firstOrdinal":0,"records":[' + first[:-1] + b"," + second[:-1] + b'],"next":null}\n'
        self.assertEqual(expected, pager.open_at(9))
        source.seek(len(first) + second.index("дорога".encode()))
        source.write("Д".encode())
        with self.assertRaisesRegex(EvidenceError, "changed_evidence"):
            pager.open_at(9)

    def test_failed_index_leaves_source_with_the_caller(self):
        invalid = (b'{"turn":1,"turn":2}\n', b'{"turn":1,"text":"\xff"}\n')
        scope = EvidenceScope("reviewer", "owner-1", 2, "request-41", 1)
        for data in invalid:
            with TrackedFile(data) as source:
                with self.assertRaisesRegex(EvidenceError, "invalid_history"):
                    HistoryPager(source, scope, hashlib.sha256(data).hexdigest())
                self.assertFalse(source.closed)

    def test_exact_receipt_anchors_keep_source_order_even_when_turns_repeat(self):
        def receipt(session, request, turn):
            return (json.dumps(dict(sessionId=session, requestId=request, turn=turn)) + "\n").encode()

        source_rows = [
            receipt("first", "request-a", 12), receipt("new", "request-b", 12),
            receipt("new", "request-zero", 0), receipt("new", "another", 12),
        ]
        pager, _ = self.pager(b"".join(source_rows), budget=512)
        with self.assertRaisesRegex(EvidenceError, "ambiguous_anchor"):
            pager.open_at(12)
        page = json.loads(pager.open_at(12, session="new", request="request-b"))
        self.assertEqual(["request-b", "request-zero", "another"], [r["requestId"] for r in page["records"]])
        self.assertIsNone(page["next"])
        self.assertEqual("request-zero", json.loads(pager.open_at(0))["records"][0]["requestId"])
        with self.assertRaisesRegex(EvidenceError, "unknown_anchor"):
            pager.open_at(12, session="new", request="request-a")
        with self.assertRaisesRegex(EvidenceError, "invalid_history"):
            self.pager(source_rows[0] * 2)

    def test_identity_whitespace_matches_receipt_validation(self):
        def with_session(session):
            return (json.dumps(dict(turn=1, sessionId=session, requestId="r")) + "\n").encode()
        exact = "\x1cfirst\x1f"
        pager, _ = self.pager(with_session(exact))
        result = pager.open_at(1, session=exact, request="r")
        self.assertEqual(exact, json.loads(result)["records"][0]["sessionId"])
        with self.assertRaisesRegex(EvidenceError, "invalid_history"):
            self.pager(with_session("\u00a0first"))

    def test_local_commands_return_the_same_bound_pages_for_both_roles(self):
        source = record(8, "я" * 70) + record(19, "🌲" * 50)
        gm, _ = self.pager(source, role="gm")
        reviewer, _ = self.pager(source)
        request = b'{"command":"open","section":"history","turn":8,"sessionId":"s","requestId":"r"}'
        gm_page = gm.command(request)
        review_page = reviewer.command(request)
        self.assertEqual(gm.open_at(8, session="s", request="r"), gm_page)
        self.assertEqual(reviewer.open_at(8, session="s", request="r"), review_page)
        gm_cursor = json.loads(gm_page)["next"]
        continuation = json.dumps(dict(command="next", cursor=gm_cursor)).encode()
        self.assertEqual(19, json.loads(gm.command(continuation))["records"][0]["turn"])
        with self.assertRaisesRegex(EvidenceError, "invalid_cursor"):
            reviewer.command(continuation)

    def test_ordinal_command_addresses_receipt_even_with_long_exact_identity(self):
        def receipt(session, request):
            return (json.dumps(dict(sessionId=session, requestId=request, turn=8)) + "\n").encode()
        first = receipt("first-" + "a" * 4200, "a")
        last = receipt("second-" + "b" * 4200, "b")
        pager, source = self.pager(first + last, budget=4600)
        with self.assertRaisesRegex(EvidenceError, "ambiguous_anchor"):
            pager.command(b'{"command":"open","section":"history","turn":8}')
        begin = pager.command(b'{"command":"open","section":"history","ordinal":0}')
        self.assertEqual(0, json.loads(begin)["firstOrdinal"])
        cursor = json.loads(begin)["next"]
        tail = pager.command(json.dumps(dict(command="next", cursor=cursor)).encode())
        self.assertEqual(1, json.loads(tail)["firstOrdinal"])
        self.assertEqual("b", json.loads(tail)["records"][0]["requestId"])
        self.assertEqual(tail, pager.command(b'{"command":"open","section":"history","ordinal":1}'))
        self.assertEqual([(0, len(first)), (len(first), len(last)), (len(first), len(last))], source.reads)
        for ordinal in (-1, 2, True):
            with self.assertRaises(EvidenceError):
                pager.command(json.dumps(dict(command="open", section="history", ordinal=ordinal)).encode())

    def test_commands_refuse_unknown_fields_roles_and_paths_without_reading(self):
        pager, source = self.pager(record(1))
        commands = (
            b'{"command":"open","section":"../game_state","turn":1}',
            b'{"command":"open","section":"history","turn":1,"role":"gm"}',
            b'{"command":"open","section":"history","turn":1,"path":"config.json"}',
            b'{"command":"open","section":"history","turn":1,"sessionId":"s"}',
            b'{"command":"open","section":"history","turn":true}',
            b'{"command":"open","section":"history","turn":1,"turn":2}',
            b'{"command":"next","cursor":"x"}\n{"command":"close"}',
            b'{"command":"verdict","verdict":"pass"}',
            b'{"command":"close"}',
            b' ' * 4097,
        )
        for command in commands:
            with self.subTest(command=command[:200]):
                with self.assertRaisesRegex(EvidenceError, "invalid_command"):
                    pager.command(command)
        self.assertEqual([], source.reads)

    def test_rejects_ambiguous_and_incomplete_history(self):
        for data in (record(1) + record(1), b'{"turn":2}\n', record(1)[:-1]):
            with self.assertRaisesRegex(EvidenceError, "invalid_history"):
                self.pager(data)


if __name__ == "__main__":
    unittest.main()
