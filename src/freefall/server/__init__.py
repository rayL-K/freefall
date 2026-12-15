"""WebSocket sessions and an owner-only local control channel."""

import asyncio
import hmac
import json
import os
import secrets
import struct
import sys
from pathlib import Path

from websockets.asyncio.server import serve as listen
from websockets.exceptions import ConnectionClosed

from .dispatch import DryRunOnly
from .session import Session


def _private_dir():
    directory = Path.home() / ".freefall"
    if sys.platform == "win32":
        directory.mkdir(exist_ok=True)
        return directory
    directory.mkdir(mode=0o700, exist_ok=True)
    info = directory.stat()
    if info.st_uid != os.getuid() or info.st_mode & 0o077:
        raise PermissionError("~/.freefall must be private (0700)")
    return directory


def socket_path(port):
    return _private_dir() / f"control-{port}.sock"


def control_info_path(port):
    return _private_dir() / f"control-{port}.json"


class Hub:
    def __init__(self, cfg):
        self.cfg = cfg
        self.sessions = set()

    async def websocket(self, ws):
        if ws.request.path != "/v1/session":
            await ws.close(1008, "expected /v1/session")
            return
        s = Session(self.cfg, ws)
        try:
            raw = await asyncio.wait_for(ws.recv(), 10)
            if not isinstance(raw, str):
                raise ValueError
            first = json.loads(raw)
            if not isinstance(first["data"], dict):
                raise ValueError
            if first["type"] != "session.create":
                raise ValueError
            await s.create(first["data"])
            self.sessions.add(s)
            async for msg in ws:
                try:
                    await s.receive(msg)
                except DryRunOnly as exc:
                    await s.emit("error", code="dry_run_only", message=str(exc))
                except (
                    ValueError,
                    TypeError,
                    KeyError,
                    AttributeError,
                    RecursionError,
                    OverflowError,
                    SyntaxError,
                    struct.error,
                    OSError,
                ):
                    await s.emit(
                        "error",
                        code="bad_event",
                        message="Invalid event or busy session",
                    )
        except (ValueError, TypeError, KeyError, IndexError, RecursionError, TimeoutError):
            await ws.close(1008, "invalid session.create or missing consent")
        except ConnectionClosed:
            pass
        finally:
            self.sessions.discard(s)
            await s.close()

    async def _handle_control_request(self, req):
        if not isinstance(req, dict):
            return {"error": "control request failed"}
        if not self.sessions:
            return {"offline": True}
        if len(self.sessions) > 1:
            raise ValueError("connect only one app for MCP control")
        return {"value": await next(iter(self.sessions)).call(**req)}

    async def control(self, reader, writer):
        try:
            req = json.loads(await asyncio.wait_for(reader.readline(), 5))
            result = await self._handle_control_request(req)
        except ValueError as exc:
            result = {"error": str(exc)}
        except Exception:
            result = {"error": "control request failed"}
        try:
            writer.write(json.dumps(result).encode() + b"\n")
            await writer.drain()
        finally:
            writer.close()

    def make_tcp_control(self, token: str):
        async def control_tcp(reader, writer):
            try:
                req = json.loads(await asyncio.wait_for(reader.readline(), 5))
                tok = req.pop("token", None) if isinstance(req, dict) else None
                if not isinstance(tok, str) or not hmac.compare_digest(tok, token):
                    result = {"error": "unauthorized"}
                else:
                    result = await self._handle_control_request(req)
            except ValueError as exc:
                result = {"error": str(exc)}
            except Exception:
                result = {"error": "control request failed"}
            try:
                writer.write(json.dumps(result).encode() + b"\n")
                await writer.drain()
            finally:
                writer.close()

        return control_tcp


async def serve(host, port, cfg):
    hub = Hub(cfg)
    if sys.platform == "win32":
        info_path = Path(control_info_path(port))
        token = secrets.token_hex(32)
        ctrl_server = await asyncio.start_server(hub.make_tcp_control(token), "127.0.0.1", 0)
        ctrl_port = ctrl_server.sockets[0].getsockname()[1]
        tmp_path = info_path.with_suffix(".tmp")
        tmp_path.write_text(
            json.dumps({"host": "127.0.0.1", "port": ctrl_port, "token": token}),
            encoding="utf-8",
        )
        os.replace(tmp_path, info_path)
        try:
            async with (
                ctrl_server,
                listen(hub.websocket, host, port, max_size=8 << 20, origins=[None]),
            ):
                await asyncio.Future()
        finally:
            info_path.unlink(missing_ok=True)
    else:
        async with listen(hub.websocket, host, port, max_size=8 << 20, origins=[None]):
            async with await asyncio.start_unix_server(hub.control, socket_path(port)):
                await asyncio.Future()
