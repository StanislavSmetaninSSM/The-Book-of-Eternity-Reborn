"""Read-only page packing for trusted, detached relay evidence.

No model-supplied paths, canonical state reads, verdicts or publication.
The caller must bind the current owner/attempt and dispose it at settlement.
"""
from bisect import bisect_left
from dataclasses import astuple, dataclass
from hashlib import sha256
import hmac
import json
import secrets
from typing import BinaryIO

_MAX_RECORD_BYTES = 1024 * 1024  # Detached record format, not a save-file limit.
_PAGE_PREFIX = b'{"section":"history","records":['
_PAGE_SUFFIX = b'],"next":'


class EvidenceError(ValueError):
    """A typed evidence refusal; never a partial page."""


@dataclass(frozen=True)
class EvidenceScope:
    role: str
    owner: str
    generation: int
    request: str
    attempt: int


@dataclass(frozen=True)
class _Record:
    offset: int
    size: int  # includes original LF
    digest: bytes


def _unique_object(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise EvidenceError("invalid_history")
    return result


def _invalid_constant(_):
    raise EvidenceError("invalid_history")


class HistoryPager:
    """One sequential-command pager per role/owner/request/attempt.

    Takes ownership of an already-open detached binary stream on success.
    After close, neither typed anchors nor old opaque cursors can read it.
    """

    def __init__(self, source: BinaryIO, scope: EvidenceScope, expected_digest: str,
                 *, page_bytes: int = 32768):
        if (scope.role not in ("gm", "reviewer") or not scope.owner or not scope.request
                or type(scope.generation) is not int or scope.generation < 0
                or type(scope.attempt) is not int or scope.attempt < 1
                or type(page_bytes) is not int or not 128 <= page_bytes <= _MAX_RECORD_BYTES):
            raise EvidenceError("invalid_scope_or_budget")
        self._records: list[_Record] = []
        self._turns: list[int] = []
        self._budget = page_bytes
        source.seek(0)
        digest = sha256()
        while True:
            offset = source.tell()
            raw = source.readline(_MAX_RECORD_BYTES + 1)
            if not raw:
                break
            if len(raw) > _MAX_RECORD_BYTES or not raw.endswith(b"\n"):
                raise EvidenceError("invalid_history")
            try:
                obj = json.loads(raw.decode("utf-8"), object_pairs_hook=_unique_object,
                                 parse_constant=_invalid_constant)
            except (ValueError, RecursionError) as ex:
                raise EvidenceError("invalid_history") from ex
            turn = obj.get("turn") if isinstance(obj, dict) else None
            if type(turn) is not int or turn <= 0 or (self._turns and self._turns[-1] >= turn):
                raise EvidenceError("invalid_history")
            self._turns.append(turn)
            self._records.append(_Record(offset, len(raw), sha256(raw).digest()))
            digest.update(raw)
        if digest.hexdigest() != expected_digest:
            raise EvidenceError("wrong_snapshot")
        context = json.dumps((*astuple(scope), "history", expected_digest),
                             ensure_ascii=True, separators=(",", ":")).encode("ascii")
        self._key = hmac.digest(secrets.token_bytes(32), context, "sha256")
        self._source = source

    def close(self):
        source, self._source = self._source, None
        self._records.clear()
        self._turns.clear()
        self._key = b""
        if source is not None:
            source.close()

    def open_at(self, turn: int) -> bytes:
        self._ensure_open()
        if type(turn) is not int:
            raise EvidenceError("unknown_anchor")
        ix = bisect_left(self._turns, turn)
        if ix == len(self._turns) or self._turns[ix] != turn:
            raise EvidenceError("unknown_anchor")
        return self._read_page(ix)

    def next(self, cursor: str) -> bytes:
        self._ensure_open()
        if not isinstance(cursor, str) or len(cursor) != 80 or not cursor.isascii():
            raise EvidenceError("invalid_cursor")
        try:
            position = int(cursor[:16], 16)
        except ValueError as ex:
            raise EvidenceError("invalid_cursor") from ex
        if not 0 < position < len(self._records) or not hmac.compare_digest(cursor, self._cursor(position)):
            raise EvidenceError("invalid_cursor")
        return self._read_page(position)

    def _ensure_open(self):
        if self._source is None:
            raise EvidenceError("closed")

    def _cursor(self, position: int) -> str:
        raw = position.to_bytes(8, "big")
        return (raw + hmac.digest(self._key, raw, "sha256")).hex()

    def _read_page(self, start: int) -> bytes:
        # Rows are contiguous; each comma replaces one LF and the final LF is
        # omitted. Test the complete EOF suffix in O(1), since null is shorter
        # than a quoted cursor. Otherwise every legal prefix needs a cursor.
        used = len(_PAGE_PREFIX) + len(_PAGE_SUFFIX) + len(b"}\n")
        last = self._records[-1]
        suffix_bytes = last.offset + last.size - self._records[start].offset - 1
        if used + suffix_bytes + 4 <= self._budget:
            end = len(self._records)
        else:
            end = start
            for position in range(start, len(self._records)):
                used += self._records[position].size - 1 + (position != start)
                if used + 82 > self._budget:
                    break
                end = position + 1
        if end == start:
            raise EvidenceError("record_too_large")
        rows = []
        for position in range(start, end):
            rec = self._records[position]
            self._source.seek(rec.offset)
            raw = self._source.read(rec.size)
            if len(raw) != rec.size or sha256(raw).digest() != rec.digest:
                raise EvidenceError("changed_evidence")
            rows.append(raw[:-1])
        next_field = (b'null' if end == len(self._records)
                      else b'"' + self._cursor(end).encode("ascii") + b'"')
        return b''.join((_PAGE_PREFIX, b','.join(rows), _PAGE_SUFFIX, next_field, b'}\n'))
