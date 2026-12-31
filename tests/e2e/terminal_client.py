"""WebSocket client of the attempt terminal (spec §19.3, §19.4) on the standard library only."""

import base64
import json
import os
import secrets
import socket
import struct
import time
import urllib.parse
from dataclasses import dataclass

from acceptance import CheckFailed

TEXT, BINARY, CLOSE, PING, PONG = 0x1, 0x2, 0x8, 0x9, 0xA
CONNECT_TIMEOUT_SECONDS = 10


@dataclass(frozen=True)
class Closed:
    code: int
    reason: str


class Terminal:
    def __init__(self, connection: socket.socket, buffered: bytes) -> None:
        self._socket = connection
        self._buffer = bytearray(buffered)
        self._output = bytearray()
        self._received = 0
        self.closed: Closed | None = None

    def __enter__(self) -> "Terminal":
        return self

    def __exit__(self, *_: object) -> None:
        self._socket.close()

    def type(self, text: str) -> None:
        self._send(BINARY, text.encode())

    def resize(self, columns: int, rows: int) -> None:
        self._send(TEXT, json.dumps({"type": "resize", "columns": columns, "rows": rows}).encode())

    def until(self, expected: str, timeout: float = 10) -> str:
        wanted = expected.encode()
        deadline = time.monotonic() + timeout
        while (found := self._output.find(wanted)) < 0:
            if self.closed is not None:
                raise CheckFailed(f"terminal closed ({self.closed}) before {expected!r}: {self._text()!r}")
            if not self._receive(deadline):
                raise CheckFailed(f"no {expected!r} in the terminal after {timeout:.0f} s: {self._text()!r}")
        end = found + len(wanted)
        text = self._output[:end].decode(errors="replace")
        del self._output[:end]
        return text

    def until_closed(self, timeout: float = 10) -> Closed:
        deadline = time.monotonic() + timeout
        while self.closed is None:
            if not self._receive(deadline):
                raise CheckFailed(f"the terminal is still open after {timeout:.0f} s")
        return self.closed

    def _text(self) -> str:
        return self._output.decode(errors="replace")

    def _receive(self, deadline: float) -> bool:
        frame = self._read_frame(deadline)
        if frame is None:
            return False
        opcode, payload = frame
        if opcode == BINARY:
            self._output += payload
            self._received += len(payload)
            self._send(TEXT, json.dumps({"type": "ack", "offset": self._received}).encode())
        elif opcode == PING:
            self._send(PONG, payload)
        elif opcode == CLOSE:
            code = struct.unpack("!H", payload[:2])[0] if len(payload) >= 2 else 1005
            self.closed = Closed(code, payload[2:].decode())
        return True

    def _read_frame(self, deadline: float) -> tuple[int, bytes] | None:
        while True:
            frame = self._parse_frame()
            if frame is not None:
                return frame
            left = deadline - time.monotonic()
            if left <= 0:
                return None
            self._socket.settimeout(left)
            try:
                chunk = self._socket.recv(65536)
            except TimeoutError:
                return None
            if not chunk:
                raise CheckFailed("the connection was dropped without a close frame")
            self._buffer += chunk

    def _parse_frame(self) -> tuple[int, bytes] | None:
        if len(self._buffer) < 2:
            return None
        opcode, length, start = self._buffer[0] & 0x0F, self._buffer[1] & 0x7F, 2
        if length >= 126:
            size = 2 if length == 126 else 8
            start += size
            if len(self._buffer) < start:
                return None
            length = int.from_bytes(self._buffer[2:start])
        if len(self._buffer) < start + length:
            return None
        payload = bytes(self._buffer[start:start + length])
        del self._buffer[:start + length]
        return opcode, payload

    def _send(self, opcode: int, payload: bytes) -> None:
        length = len(payload)
        header = bytes([0x80 | opcode, 0x80 | (length if length < 126 else 126)])
        if length >= 126:
            header += struct.pack("!H", length)
        mask = os.urandom(4)
        self._socket.settimeout(CONNECT_TIMEOUT_SECONDS)
        self._socket.sendall(header + mask + bytes(byte ^ mask[i % 4] for i, byte in enumerate(payload)))


def request_terminal(base_url: str, job_id: str, origin: str | None,
                     columns: int = 100, rows: int = 30) -> tuple[int, Terminal | None]:
    url = urllib.parse.urlsplit(base_url)
    connection = socket.create_connection((url.hostname, url.port or 80), CONNECT_TIMEOUT_SECONDS)
    lines = [
        f"GET /api/jobs/{job_id}/terminal?columns={columns}&rows={rows} HTTP/1.1",
        f"Host: {url.netloc}", "Connection: Upgrade", "Upgrade: websocket", "Sec-WebSocket-Version: 13",
        f"Sec-WebSocket-Key: {base64.b64encode(secrets.token_bytes(16)).decode()}",
    ]
    if origin is not None:
        lines.append(f"Origin: {origin}")
    try:
        connection.sendall(("\r\n".join(lines) + "\r\n\r\n").encode())
        response = bytearray()
        while b"\r\n\r\n" not in response:
            chunk = connection.recv(4096)
            if not chunk:
                raise CheckFailed(f"no HTTP answer to the terminal request: {bytes(response)!r}")
            response += chunk
    except BaseException:
        connection.close()
        raise
    head, _, rest = bytes(response).partition(b"\r\n\r\n")
    status = int(head.split(b" ", 2)[1])
    if status != 101:
        connection.close()
        return status, None
    return status, Terminal(connection, rest)


def open_terminal(base_url: str, job_id: str, columns: int = 100, rows: int = 30) -> Terminal:
    url = urllib.parse.urlsplit(base_url)
    status, terminal = request_terminal(base_url, job_id, f"{url.scheme}://{url.netloc}", columns, rows)
    if terminal is None:
        raise CheckFailed(f"terminal of job {job_id}: expected 101, got {status}")
    return terminal
