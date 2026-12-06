"""Run with python3 -B -m unittest discover -s tools/gm-relay -p test_relay_evidence.py."""
import hashlib
import io
import json
import unittest

from relay_evidence import EvidenceError, EvidenceScope, HistoryPager


def record(turn, text="город открыт"):
    return (json.dumps({"turn": turn, "text": text}, ensure_ascii=False) + "\n").encode()


class TrackedFile(io.BytesIO):
    reads = None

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
        return pager, source

    def test_late_exact_lookup_and_continuation_read_only_selected_records(self):
        early = b"".join(record(i) for i in range(1, 4500))
        tail = [record(i, "лес" * 15) for i in [7100, 7200, 9900]]
        pager, source = self.pager(early + b"".join(tail), budget=250)
        first_wire = pager.open_at(7100)
        first = json.loads(first_wire)
        self.assertEqual([7100], [entry["turn"] for entry in first["records"]])
        self.assertEqual([(len(early), len(tail[0]))], source.reads)
        second = json.loads(pager.next(first["next"]))
        self.assertEqual(7200, second["records"][0]["turn"])
        last = json.loads(pager.next(second["next"]))
        self.assertEqual(9900, last["records"][0]["turn"])
        self.assertIsNone(last["next"])
        self.assertLessEqual(len(first_wire), 250)
        self.assertEqual(first_wire, pager.open_at(7100))
        with self.assertRaisesRegex(EvidenceError, "unknown_anchor"):
            pager.open_at(7101)

    def test_tokens_do_not_cross_role_attempt_or_close(self):
        data = record(30, "я" * 80) + record(44, "я" * 80)
        old, _ = self.pager(data)
        gm, _ = self.pager(data, role="gm")
        repaired, _ = self.pager(data, attempt=2)
        cursor = json.loads(old.open_at(30))["next"]
        for pager in (gm, repaired):
            with self.assertRaisesRegex(EvidenceError, "invalid_cursor"):
                pager.next(cursor)
        with self.assertRaisesRegex(EvidenceError, "invalid_cursor"):
            old.next(cursor + "x")
        old.close()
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

    def test_rejects_ambiguous_and_incomplete_history(self):
        for data in (record(1) + record(1), record(12) + record(2), record(1)[:-1]):
            with self.assertRaisesRegex(EvidenceError, "invalid_history"):
                self.pager(data)


if __name__ == "__main__":
    unittest.main()
