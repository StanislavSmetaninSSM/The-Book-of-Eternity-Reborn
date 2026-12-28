"""Read-only page packing for trusted, detached relay evidence.

No model-supplied paths, canonical state reads, verdicts or publication.
The caller must bind the current owner/attempt and dispose it at settlement.
"""
from bisect import bisect_left
from dataclasses import astuple, dataclass
from hashlib import sha256
import hmac
import json
import re
import secrets
from typing import BinaryIO

_MAX_COMMAND_BYTES = 4096
_MAX_RECORD_BYTES = 1024 * 1024  # Detached record format, not a save-file limit.
_PAGE_SUFFIX = b'],"next":'


class EvidenceError(ValueError):
    """A typed evidence refusal; never a partial page."""


@dataclass(frozen=True)
class EvidenceScope:
    role: str
    owner: str
    generation: int | str
    request: str
    attempt: int


@dataclass(frozen=True)
class _Record:
    offset: int
    size: int  # exact original record extent, including LF for JSONL
    payload_size: int
    payload_end: int  # cumulative payload bytes in this index
    digest: bytes


def _unique_object(pairs):
    result = dict(pairs)
    if len(result) != len(pairs):
        raise EvidenceError("invalid_history")
    return result


def _invalid_constant(_):
    raise EvidenceError("invalid_history")


def _exact_id(value):
    # Match the receipt's .NET Trim rule, which excludes U+001C–U+001F.
    def space(char):
        return char.isspace() and not "\x1c" <= char <= "\x1f"

    return isinstance(value, str) and bool(value) and not (space(value[0]) or space(value[-1]))


class _CanonicalHistoryReader:
    """One forward chunked read of an exact revision-2 receipt object.

    Raw object extents (including internal whitespace) are indexed, not
    reconstructed. The owner separately authenticates canonical receipt
    semantics; this reader validates the closed transport shape and anchors.
    """
    _structural = re.compile(rb'["{}\[\]\\]')
    _whitespace = b" \t\r\n"

    def __init__(self, source: BinaryIO):
        self.source = source
        self.digest = sha256()
        self.buf = b""
        self.base = 0
        self.pos = 0

    def _fill(self):
        if self.pos < len(self.buf):
            return True
        self.base += len(self.buf)
        self.buf = self.source.read(65536)
        self.pos = 0
        self.digest.update(self.buf)
        return bool(self.buf)

    def _peek(self):
        return self.buf[self.pos] if self._fill() else None

    def _take(self, expected):
        if self._peek() != expected:
            raise EvidenceError("invalid_history")
        self.pos += 1

    def _skip_ws(self):
        while (char := self._peek()) is not None and char in self._whitespace:
            self.pos += 1

    def _key(self):
        self._take(ord('"'))
        raw = bytearray(b'"')
        escaped = False
        while len(raw) < 128:
            char = self._peek()
            if char is None:
                raise EvidenceError("invalid_history")
            self.pos += 1
            raw.append(char)
            if escaped:
                escaped = False
            elif char == ord('\\'):
                escaped = True
            elif char == ord('"'):
                try:
                    return json.loads(raw.decode("utf-8"))
                except (UnicodeError, ValueError) as ex:
                    raise EvidenceError("invalid_history") from ex
        raise EvidenceError("invalid_history")

    def _record(self):
        self._skip_ws()
        if self._peek() != ord('{'):
            raise EvidenceError("invalid_history")
        start = self.base + self.pos
        parts = []
        total = 0
        stack = []
        quoted = False
        escaped_at = None
        while self._fill():
            segment = self.buf
            begin = self.pos
            for match in self._structural.finditer(segment, begin):
                i = match.start()
                char = segment[i]
                absolute = self.base + i
                if escaped_at is not None:
                    if absolute == escaped_at:
                        escaped_at = None
                        continue
                    if absolute > escaped_at:
                        escaped_at = None
                if quoted:
                    if char == ord('\\'):
                        escaped_at = absolute + 1
                    elif char == ord('"'):
                        quoted = False
                elif char == ord('"'):
                    quoted = True
                elif char in (ord('{'), ord('[')):
                    stack.append(ord('}') if char == ord('{') else ord(']'))
                    if len(stack) > 1024:
                        raise EvidenceError("invalid_history")
                elif char in (ord('}'), ord(']')):
                    if not stack or stack.pop() != char:
                        raise EvidenceError("invalid_history")
                    if not stack:
                        self.pos = i + 1
                        total += self.pos - begin
                        if total > _MAX_RECORD_BYTES:
                            raise EvidenceError("record_too_large")
                        parts.append(segment[begin:self.pos])
                        return start, b"".join(parts)
                elif char == ord('\\'):
                    raise EvidenceError("invalid_history")
            part = segment[begin:]
            total += len(part)
            if total > _MAX_RECORD_BYTES:
                raise EvidenceError("record_too_large")
            parts.append(part)
            self.pos = len(segment)
        raise EvidenceError("invalid_history")

    def records(self):
        if self._peek() == 0xef:
            for byte in b"\xef\xbb\xbf":
                self._take(byte)
        self._skip_ws()
        self._take(ord('{'))
        fields = set()
        while True:
            self._skip_ws()
            key = self._key()
            if key not in ("schemaVersion", "entries") or key in fields:
                raise EvidenceError("invalid_history")
            fields.add(key)
            self._skip_ws()
            self._take(ord(':'))
            self._skip_ws()
            if key == "schemaVersion":
                self._take(ord('2'))
            else:
                self._take(ord('['))
                self._skip_ws()
                if self._peek() != ord(']'):
                    while True:
                        yield self._record()
                        self._skip_ws()
                        if self._peek() != ord(','):
                            break
                        self._take(ord(','))
                self._take(ord(']'))
            self._skip_ws()
            if self._peek() != ord(','):
                break
            self._take(ord(','))
        self._take(ord('}'))
        self._skip_ws()
        if self._peek() is not None or fields != {"schemaVersion", "entries"}:
            raise EvidenceError("invalid_history")


class HistoryPager:
    """One sequential-command pager per role/owner/request/attempt.

    Takes ownership of an already-open detached binary stream on success.
    After close, neither typed anchors nor old opaque cursors can read it.
    """

    def __init__(self, source: BinaryIO, scope: EvidenceScope, expected_digest: str,
                 *, page_bytes: int = 32768, source_format: str = "jsonl",
                 section: str = "history"):
        if (scope.role not in ("gm", "reviewer") or not scope.owner or not scope.request
                or not ((type(scope.generation) is int and scope.generation >= 0)
                        or (isinstance(scope.generation, str) and re.fullmatch(r"[0-9a-f]{32}", scope.generation)))
                or source_format not in ("jsonl", "canonical-history-v2")
                or section not in ("history", "original.history", "readback.history")
                or type(scope.attempt) is not int or scope.attempt < 1
                or type(page_bytes) is not int or not 128 <= page_bytes <= _MAX_RECORD_BYTES):
            raise EvidenceError("invalid_scope_or_budget")
        self._records: list[_Record] = []
        self._anchors: list[tuple[int, str, str, int]] = []
        self._budget = page_bytes
        self._section = section
        self._source_format = source_format
        source.seek(0)
        if source_format == "canonical-history-v2":
            scanner = _CanonicalHistoryReader(source)
            digest = scanner.digest
            records = ((offset, raw, len(raw)) for offset, raw in scanner.records())
        else:
            digest = sha256()
            def lines():
                while True:
                    offset = source.tell()
                    raw = source.readline(_MAX_RECORD_BYTES + 1)
                    if not raw:
                        break
                    if len(raw) > _MAX_RECORD_BYTES or not raw.endswith(b"\n"):
                        raise EvidenceError("invalid_history")
                    digest.update(raw)
                    yield offset, raw, len(raw) - 1
            records = lines()
        for offset, raw, payload_size in records:
            try:
                obj = json.loads(raw.decode("utf-8"), object_pairs_hook=_unique_object,
                                 parse_constant=_invalid_constant)
            except (ValueError, RecursionError) as ex:
                raise EvidenceError("invalid_history") from ex
            turn = obj.get("turn") if isinstance(obj, dict) else None
            session = obj.get("sessionId") if isinstance(obj, dict) else None
            request = obj.get("requestId") if isinstance(obj, dict) else None
            if type(turn) is not int or not 0 <= turn <= 2147483647 or not _exact_id(session) or not _exact_id(request):
                raise EvidenceError("invalid_history")
            self._anchors.append((turn, session, request, len(self._records)))
            previous_end = self._records[-1].payload_end if self._records else 0
            self._records.append(_Record(offset, len(raw), payload_size,
                                         previous_end + payload_size, sha256(raw).digest()))
        if digest.hexdigest() != expected_digest:
            raise EvidenceError("wrong_snapshot")
        self._anchors.sort()
        if any(self._anchors[i - 1][:3] == self._anchors[i][:3]
               for i in range(1, len(self._anchors))):
            raise EvidenceError("invalid_history")
        self._source_digest = expected_digest
        self._source_bytes = source.tell()
        context = json.dumps((*astuple(scope), section, source_format, expected_digest),
                             ensure_ascii=True, separators=(",", ":")).encode("ascii")
        self._key = hmac.digest(secrets.token_bytes(32), context, "sha256")
        self._source = source

    def catalog(self):
        """Exact detached source metadata, not a claim of model coverage."""
        self._ensure_open()
        return dict(section=self._section, sourceFormat=self._source_format,
                    sourceSHA256=self._source_digest, sourceBytes=self._source_bytes,
                    recordCount=len(self._records))

    def close(self):
        source, self._source = self._source, None
        self._records.clear()
        self._anchors.clear()
        self._key = b""
        if source is not None:
            source.close()

    def command(self, data: bytes) -> bytes:
        """Handle one complete local read frame; the caller selects the role."""
        self._ensure_open()
        if type(data) is not bytes or not 0 < len(data) <= _MAX_COMMAND_BYTES:
            raise EvidenceError("invalid_command")
        try:
            value = json.loads(data.decode("utf-8"), object_pairs_hook=_unique_object,
                               parse_constant=_invalid_constant)
        except (ValueError, RecursionError) as ex:
            raise EvidenceError("invalid_command") from ex
        if not isinstance(value, dict):
            raise EvidenceError("invalid_command")
        kind = value.get("command")
        if kind == "next" and value.keys() == {"command", "cursor"}:
            return self.next(value["cursor"])
        if kind == "open" and value.get("section") == self._section and value.keys() == {"command", "section", "ordinal"}:
            ordinal = value["ordinal"]
            if type(ordinal) is not int or not 0 <= ordinal < len(self._records):
                raise EvidenceError("unknown_anchor")
            return self._read_page(ordinal)
        short_open = {"command", "section", "turn"}
        exact_open = short_open | {"sessionId", "requestId"}
        if (kind != "open" or value.keys() not in (short_open, exact_open)
                or value.get("section") != self._section or type(value.get("turn")) is not int):
            raise EvidenceError("invalid_command")
        if value.keys() == exact_open and not (_exact_id(value["sessionId"]) and _exact_id(value["requestId"])):
            raise EvidenceError("invalid_command")
        return self.open_at(value["turn"], session=value.get("sessionId"), request=value.get("requestId"))

    def open_at(self, turn: int, *, session: str | None = None,
                request: str | None = None) -> bytes:
        self._ensure_open()
        if type(turn) is not int or not 0 <= turn <= 2147483647:
            raise EvidenceError("unknown_anchor")
        by_turn_only = session is None and request is None
        if not by_turn_only and (not _exact_id(session) or not _exact_id(request)):
            raise EvidenceError("unknown_anchor")
        anchor = (turn,) if by_turn_only else (turn, session, request)
        ix = bisect_left(self._anchors, anchor)
        if ix == len(self._anchors) or self._anchors[ix][:len(anchor)] != anchor:
            raise EvidenceError("unknown_anchor")
        if by_turn_only and ix + 1 < len(self._anchors) and self._anchors[ix + 1][0] == turn:
            raise EvidenceError("ambiguous_anchor")
        return self._read_page(self._anchors[ix][3])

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
        # Payload extents may have arbitrary whitespace between them in
        # canonical JSON. The cumulative payload length in the single record
        # index gives the complete EOF suffix in O(1). Otherwise every legal
        # prefix needs a quoted cursor.
        prefix = b'{"section":"' + self._section.encode("ascii") + b'","firstOrdinal":' + str(start).encode("ascii") + b',"records":['
        used = len(prefix) + len(_PAGE_SUFFIX) + len(b"}\n")
        previous_end = self._records[start - 1].payload_end if start else 0
        suffix_bytes = self._records[-1].payload_end - previous_end + len(self._records) - start - 1
        if used + suffix_bytes + 4 <= self._budget:
            end = len(self._records)
        else:
            end = start
            for position in range(start, len(self._records)):
                used += self._records[position].payload_size + (position != start)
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
            rows.append(raw[:rec.payload_size])
        next_field = (b'null' if end == len(self._records)
                      else b'"' + self._cursor(end).encode("ascii") + b'"')
        return b''.join((prefix, b','.join(rows), _PAGE_SUFFIX, next_field, b'}\n'))
