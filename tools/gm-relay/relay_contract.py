"""Bounded local worker contract. Queue evidence is never main-run authority."""
from dataclasses import dataclass
from contextlib import contextmanager
import hashlib
import errno
import json
import os
import stat
from pathlib import Path
import tempfile
import time
from types import MappingProxyType

DEFAULT_PACKET_BYTES = 16 * 1024 * 1024
DEFAULT_PASTE_BYTES = 4 * 1024 * 1024
DEFAULT_CONSUMER_OUTPUT_BYTES = 4 * 1024 * 1024
DEFAULT_RESPONSE_WRITES = 256
MAX_CONFIGURED_BYTES = 256 * 1024 * 1024
MAX_RESPONSE_WRITES = 4096
HEADER_BYTES = 1024 * 1024
# Backward-compatible name for older local adapters.
LIMIT = DEFAULT_PACKET_BYTES


class RelayError(Exception):
    pass


class RelayPending(RelayError):
    """Original request publication is not complete; no response is ready."""


class RelayMismatch(RelayError):
    """Bytes/identity/capability do not match the retained request."""


class RelayClosed(RelayError):
    """Execution closure was requested; publication cannot authorize execution."""


class RelayAnswered(RelayError):
    """A response winner already exists, including unresolved partial publication."""


class RelayGateCancelled(RelayError):
    """Original owner stopped before publishing any queue operation."""


class RelayGateUnavailable(RelayMismatch):
    """Close/start serialization is unconfirmed; no execution or ACK is permitted."""


@dataclass(frozen=True)
class RelayLimits:
    """Configured local resource bounds retained with each request."""

    PasteBytes: int = DEFAULT_PASTE_BYTES
    PacketBytes: int = DEFAULT_PACKET_BYTES
    ConsumerOutputBytes: int = DEFAULT_CONSUMER_OUTPUT_BYTES
    ResponseWrites: int = DEFAULT_RESPONSE_WRITES

    def __post_init__(self):
        byte_limits = (
            ('PasteBytes', self.PasteBytes),
            ('PacketBytes', self.PacketBytes),
            ('ConsumerOutputBytes', self.ConsumerOutputBytes),
        )
        for name, value in byte_limits:
            if isinstance(value, bool) or not isinstance(value, int) or value < 1 or value > MAX_CONFIGURED_BYTES:
                raise ValueError(f'{name} must be an integer from 1 through {MAX_CONFIGURED_BYTES}')
        if (isinstance(self.ResponseWrites, bool) or not isinstance(self.ResponseWrites, int) or
                self.ResponseWrites < 1 or self.ResponseWrites > MAX_RESPONSE_WRITES):
            raise ValueError(f'ResponseWrites must be an integer from 1 through {MAX_RESPONSE_WRITES}')

    def to_json(self):
        return {
            'PasteBytes': self.PasteBytes,
            'PacketBytes': self.PacketBytes,
            'ConsumerOutputBytes': self.ConsumerOutputBytes,
            'ResponseWrites': self.ResponseWrites,
        }

    @classmethod
    def from_json(cls, value):
        if value is None:
            return cls()
        if not isinstance(value, dict):
            raise RelayMismatch('Request limits must be a JSON object')
        defaults = cls()
        try:
            return cls(
                PasteBytes=value.get('PasteBytes', defaults.PasteBytes),
                PacketBytes=value.get('PacketBytes', defaults.PacketBytes),
                ConsumerOutputBytes=value.get('ConsumerOutputBytes', defaults.ConsumerOutputBytes),
                ResponseWrites=value.get('ResponseWrites', defaults.ResponseWrites),
            )
        except (TypeError, ValueError) as ex:
            raise RelayMismatch('Invalid request resource limits') from ex


class ContentionWait:
    """Mirror OrdinaryContentionWait for the independent Python queue owner.

    One instance per exact original acquisition; no authority or file data is
    retained here. Keep the same progressive 1000..60000ms interval as the C#
    shared ordinary file policy.
    """
    def __init__(self):
        self._next_ms = 1000

    def next_delay(self):
        delay = self._next_ms
        self._next_ms = min(60000, delay * 2)
        return delay / 1000.0

    def wait(self, cancelled=None):
        deadline = time.monotonic() + self.next_delay()
        while True:
            remaining = deadline - time.monotonic()
            if remaining <= 0:
                return
            time.sleep(min(remaining, 1.0))
            if time.monotonic() < deadline and cancelled is not None and cancelled():
                raise RelayGateCancelled('Queue wait cancelled before publication')


@contextmanager
def execution_gate(queue, *, cancelled=None):
    """Wait on the stable queue-local lock until release or caller cancellation."""
    try:
        if os.name == 'nt':
            import msvcrt
        else:
            import fcntl
        stream = (Path(queue) / '.execution.lock').open('ab')
    except (ImportError, OSError) as ex:
        raise RelayGateUnavailable('Queue serialization unavailable') from ex
    acquired = False
    contention = ContentionWait()
    try:
        while not acquired:
            if cancelled is not None and cancelled():
                raise RelayGateCancelled('Queue wait cancelled before publication')
            try:
                if os.name == 'nt':
                    stream.seek(0)
                    msvcrt.locking(stream.fileno(), msvcrt.LK_NBLCK, 1)
                else:
                    fcntl.flock(stream.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB)
                acquired = True
            except OSError as ex:
                contended = ex.errno in (errno.EACCES, errno.EAGAIN) if os.name == 'nt' else isinstance(ex, BlockingIOError)
                if not contended:
                    raise RelayGateUnavailable('Queue serialization unavailable') from ex
                contention.wait(cancelled)
        if cancelled is not None and cancelled():
            raise RelayGateCancelled('Queue wait cancelled before publication')
        yield
    finally:
        try:
            if acquired:
                if os.name == 'nt':
                    stream.seek(0)
                    msvcrt.locking(stream.fileno(), msvcrt.LK_UNLCK, 1)
                else:
                    fcntl.flock(stream.fileno(), fcntl.LOCK_UN)
        except OSError as ex:
            raise RelayGateUnavailable('Queue serialization release unconfirmed') from ex
        finally:
            stream.close()
        # Never unlink: contenders must retain the same inode for this queue lifetime.


def sha(data):
    return hashlib.sha256(data).hexdigest()


def read_bounded(path, *, pending=False, limit=DEFAULT_PACKET_BYTES, label='Packet/input'):
    try:
        with Path(path).open('rb') as stream:
            data = stream.read(limit + 1)
    except FileNotFoundError as ex:
        raise (RelayPending if pending else RelayMismatch)('Required file missing: ' + Path(path).name) from ex
    if len(data) > limit:
        raise RelayMismatch(f'{label} exceeded {limit} bytes')
    return data



# Mutable game witnesses, unlike immutable queue packets, participate in
# real FileStream-style sharing. POSIX raw open alone ignores flock. On
# Windows use the actual sharing-aware native open, not generic EACCES.
if os.name == 'nt':
    import ctypes
    from ctypes import wintypes
    import msvcrt

    class _WitnessFileId(ctypes.Structure):
        _fields_ = [('volume', ctypes.c_uint64), ('file_id', ctypes.c_ubyte * 16)]

    class _WitnessAttributeTag(ctypes.Structure):
        _fields_ = [('attributes', wintypes.DWORD), ('tag', wintypes.DWORD)]

    _witness_kernel = ctypes.WinDLL('kernel32', use_last_error=True)
    _witness_kernel.CreateFileW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD,
                                           ctypes.c_void_p, wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE]
    _witness_kernel.CreateFileW.restype = wintypes.HANDLE
    _witness_kernel.GetFileInformationByHandleEx.argtypes = [wintypes.HANDLE, ctypes.c_int,
                                                             ctypes.c_void_p, wintypes.DWORD]
    _witness_kernel.GetFileInformationByHandleEx.restype = wintypes.BOOL
    _witness_kernel.CloseHandle.argtypes = [wintypes.HANDLE]
    _witness_kernel.CloseHandle.restype = wintypes.BOOL

    def _windows_witness_open(path, access):
        # The metadata-only probe can share all (access zero, no data).
        # A real data read shares READ only, matching FileShare.Read: a
        # writer with GENERIC_WRITE + SHARE_READ must finish before we read.
        sharing = 7 if access == 0 else 1
        handle = _witness_kernel.CreateFileW(str(path), access, sharing, None, 3, 0x00200000, None) # OPEN_REPARSE_POINT
        if handle == ctypes.c_void_p(-1).value:
            raise ctypes.WinError(ctypes.get_last_error())
        return handle

    def _windows_witness_identity(handle):
        # Match the existing C# native 128-bit file identity and regular-file
        # boundary; a metadata-only handle is suitable even during sharing.
        attrs = _WitnessAttributeTag()
        if not _witness_kernel.GetFileInformationByHandleEx(handle, 9, ctypes.byref(attrs), ctypes.sizeof(attrs)):
            raise ctypes.WinError(ctypes.get_last_error())
        if attrs.attributes & (0x10 | 0x40 | 0x400):
            raise RelayMismatch('Original witness is not a regular file')
        info = _WitnessFileId()
        if not _witness_kernel.GetFileInformationByHandleEx(handle, 18, ctypes.byref(info), ctypes.sizeof(info)):
            raise ctypes.WinError(ctypes.get_last_error())
        index = bytes(info.file_id)
        if not any(index):
            raise RelayMismatch('Original witness has no physical identity')
        return info.volume, index


def _witness_posix_identity(value):
    if not stat.S_ISREG(value.st_mode) or not value.st_ino:
        raise RelayMismatch('Original witness is not an identified regular file')
    return value.st_dev, value.st_ino


def _named_witness_identity(path):
    if os.name != 'nt':
        return _witness_posix_identity(path.stat(follow_symlinks=False))
    handle = _windows_witness_open(path, 0)
    try:
        return _windows_witness_identity(handle)
    finally:
        _witness_kernel.CloseHandle(handle)


def _opened_witness_identity(stream):
    if os.name != 'nt':
        return _witness_posix_identity(os.fstat(stream.fileno()))
    return _windows_witness_identity(msvcrt.get_osfhandle(stream.fileno()))


def _open_witness_stream(path):
    if os.name != 'nt':
        return path.open('rb')
    handle = _windows_witness_open(path, 0x80000000)  # GENERIC_READ
    try:
        fd = msvcrt.open_osfhandle(handle, os.O_RDONLY | os.O_BINARY)
    except BaseException:
        _witness_kernel.CloseHandle(handle)
        raise
    try:
        return os.fdopen(fd, 'rb')
    except BaseException:
        os.close(fd)
        raise


def read_original_witness_bounded(path, *, limit=DEFAULT_PACKET_BYTES, label='Witness input',
                                  cancelled=None, on_busy=None):
    """Read the original named game source, awaiting only actual sharing.

    Keep the occupied identity across retries, hold a shared descriptor only
    during the read, and never wait with a queue/reservation lock. A missing or
    replaced held input is not a new source even if its bytes are identical.
    """
    data = consume_original_witness(path, lambda stream:stream.read(limit + 1),
                                    cancelled=cancelled, on_busy=on_busy)
    if len(data) > limit:
        raise RelayMismatch(f'{label} exceeded {limit} bytes')
    return data


def consume_original_witness(path, consume, *, cancelled=None, on_busy=None):
    """Apply a read-only consumer under the same original source sharing wait.

    The callback borrows the exact shared stream only for its read operation;
    the descriptor and lock are always released before returning.
    """
    path = Path(path)
    contention = ContentionWait()
    occupied = None

    def check_cancel():
        if cancelled is not None and cancelled():
            raise RelayGateCancelled('Original witness wait cancelled before publication')

    def observed(expected=None):
        try:
            current = _named_witness_identity(path)
        except FileNotFoundError as ex:
            if expected is not None:
                raise RelayMismatch('Original witness file identity changed: ' + path.name) from ex
            raise RelayMismatch('Required file missing: ' + path.name) from ex
        if expected is not None and current != expected:
            raise RelayMismatch('Original witness file identity changed: ' + path.name)
        return current

    while True:
        check_cancel()
        named = observed(occupied)
        busy = False
        try:
            stream = _open_witness_stream(path)
        except OSError as ex:
            # Only this exact Windows constructor reports sharing; ordinary
            # permissions, metadata or body failures do not enter the wait.
            if os.name != 'nt' or getattr(ex, 'winerror', None) not in (32, 33):
                raise
            busy = True
        else:
            with stream:
                actual = _opened_witness_identity(stream)
                if actual != named:
                    raise RelayMismatch('Original witness file identity changed: ' + path.name)
                if os.name != 'nt':
                    import fcntl
                    try:
                        fcntl.flock(stream.fileno(), fcntl.LOCK_SH | fcntl.LOCK_NB)
                    except BlockingIOError as ex:
                        if ex.errno not in (errno.EAGAIN, errno.EWOULDBLOCK):
                            raise
                        busy = True
                if not busy:
                    observed(actual)
                    check_cancel()
                    data = consume(stream)
                    observed(actual)
                    check_cancel()
                    return data
        # At this point no original descriptor, payload or gate is retained.
        # Mark the exact busy source before advancing the common schedule.
        occupied = named
        observed(occupied)
        if on_busy is not None:
            on_busy()
        contention.wait(cancelled)


def _object(data):
    try:
        value = json.loads(data)
    except (ValueError, UnicodeError) as ex:
        raise RelayMismatch('Malformed JSON packet') from ex
    if not isinstance(value, dict):
        raise RelayMismatch('Expected JSON object')
    return value


def atomic_write_once(path, data):
    """Same-directory atomic publication; never replace a winner or clean its data."""
    path = Path(path)
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(prefix=path.name + '.tmp.', dir=path.parent, delete=False) as stream:
            temporary = Path(stream.name)
            stream.write(data)
            stream.flush()
            os.fsync(stream.fileno())
        os.link(temporary, path)
    finally:
        if temporary is not None:
            temporary.unlink(missing_ok=True)


def _json_bytes(value):
    return (json.dumps(value, ensure_ascii=False, indent=2) + '\n').encode('utf8')


def _open(queue):
    if (queue / 'close-request.json').exists() or (queue / 'closed.json').exists():
        raise RelayClosed('Queue closure requested; never replay')


@dataclass(frozen=True)
class RelayRequest:
    queue: Path
    directory: Path
    header_bytes: bytes
    prompt: bytes
    game_request: bytes
    model: str
    turn_identity: object
    limits: RelayLimits


def read_request(queue: Path, request_dir: Path) -> RelayRequest:
    queue, directory = Path(queue).resolve(), Path(request_dir).resolve()
    if directory.parent != queue or not directory.name.startswith('request-'):
        raise RelayMismatch('Request is not in its original queue')
    _open(queue)
    header_bytes = read_bounded(directory / 'request.json', pending=True, limit=HEADER_BYTES, label='Request header')
    header = _object(header_bytes)
    limits = RelayLimits.from_json(header.get('Limits'))
    prompt = read_bounded(directory / 'prompt.txt', pending=True, limit=limits.PasteBytes, label='Prompt')
    game_request = read_bounded(directory / 'game-request.json', pending=True, limit=limits.PacketBytes, label='Game request')
    kind = header.get('Kind')
    source = 'input/turn_request.json' if kind == 'turn' else 'game_state/control/validation_repair_request.json'
    expected_paths = {source, 'input/turn_request.json', 'game_state/control/pending_turn_snapshot.json',
                      'game_state/control/pending_turn_snapshot.authority.json'}
    witnesses = header.get('Witnesses')
    model = header.get('Model')
    if (header.get('QueueId') != directory.name or kind not in ('turn', 'repair') or
            header.get('RequestPath') != source or not isinstance(model, str) or not model or
            not isinstance(witnesses, dict) or set(witnesses) != expected_paths or
            header.get('PromptSHA256') != sha(prompt) or header.get('RequestSHA256') != sha(game_request) or
            header.get('RequestSHA256') != witnesses[source] or
            header.get('TurnRequestSHA256') != witnesses['input/turn_request.json']):
        raise RelayMismatch('Original request header/bytes mismatch')
    try:
        prompt.decode('utf8')
        session = Path(header['SessionPath'])
    except (KeyError, TypeError, UnicodeError) as ex:
        raise RelayMismatch('Invalid session/prompt') from ex
    if not session.is_absolute():
        raise RelayMismatch('Original session path must be absolute')
    turn = pending = None
    def closed():
        return (queue / 'close-request.json').exists() or (queue / 'closed.json').exists()
    try:
        for path, witness in witnesses.items():
            data = read_original_witness_bounded(session / path, limit=limits.PacketBytes, cancelled=closed)
            if sha(data) != witness:
                raise RelayMismatch('Original request/pending changed: ' + path)
            if path == 'input/turn_request.json':
                turn = _object(data)
            elif path == 'game_state/control/pending_turn_snapshot.json':
                pending = _object(data)
    except RelayGateCancelled:
        _open(queue)  # retain the existing closed-queue public refusal
        raise
    _open(queue)
    identity = header.get('TurnIdentity')
    if (not isinstance(identity, dict) or set(identity) != {'sessionId', 'requestId', 'turnNumber'} or
            any(turn.get(key) != value or pending.get(key) != value for key, value in identity.items())):
        raise RelayMismatch('Original turn/pending identity mismatch')
    return RelayRequest(queue, directory, header_bytes, prompt, game_request, model, MappingProxyType(identity), limits)


def publish_response(request: RelayRequest, packet: bytes, *, adapter_id: str):
    directory = request.directory
    # Partial publication is already a winner; never complete/retry an unknown response.
    if (directory / 'response.json').exists() or (directory / 'reply.json').exists():
        raise RelayAnswered('Original response already published or unresolved')
    _open(request.queue)
    if not isinstance(packet, bytes) or len(packet) > request.limits.PacketBytes:
        raise RelayMismatch(f'Response packet exceeded {request.limits.PacketBytes} bytes')
    _object(packet)
    if not isinstance(adapter_id, str) or not adapter_id.strip() or len(adapter_id) > 256:
        raise RelayMismatch('Required bounded adapter identity')
    current = read_request(request.queue, directory)
    if current != request:
        raise RelayMismatch('Retained original request changed')
    header = _object(request.header_bytes)
    reply = {key: header[key] for key in ('QueueId', 'PromptSHA256', 'RequestSHA256', 'TurnRequestSHA256')}
    reply.update(ResponseSHA256=sha(packet), Model=request.model, AgentTask=adapter_id)
    try:
        atomic_write_once(directory / 'response.json', packet)
    except FileExistsError as ex:
        raise RelayAnswered('Another original response won publication') from ex
    # Closure racing publication leaves inert response bytes; it never permits execution/replay.
    _open(request.queue)
    try:
        atomic_write_once(directory / 'reply.json', _json_bytes(reply))
    except FileExistsError as ex:
        raise RelayAnswered('Reply publication already owned') from ex


def request_close(queue: Path):
    queue = Path(queue)
    with execution_gate(queue):
        try:
            atomic_write_once(queue / 'close-request.json', b'{}\n')
        except FileExistsError:
            pass


def read_close(queue: Path):
    path = Path(queue) / 'closed.json'
    if not path.exists():
        return None
    closed = _object(read_bounded(path))
    if any(closed.get(key) is not True for key in ('ExecutionDisabled', 'ChildExited', 'IoDrained')):
        raise RelayMismatch('Execution closure/I-O unconfirmed')
    return closed
