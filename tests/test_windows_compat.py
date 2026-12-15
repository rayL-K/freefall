"""Windows compatibility tests for control channel, display enumeration and CLI."""

import asyncio
import errno
import json
import sys
from contextlib import asynccontextmanager

import pytest

from freefall import cli, server
from freefall.config import Config


@pytest.mark.skipif(sys.platform != "win32", reason="Windows-only control and Win32 checks")
def test_win32_tcp_control_channel_auth_and_cleanup(monkeypatch, tmp_path):
    from websockets.asyncio.server import serve as listen
    from freefall.mcp import Bridge

    info_file = tmp_path / "control-18765.json"
    monkeypatch.setattr(server, "control_info_path", lambda _port: info_file)
    monkeypatch.setattr("freefall.mcp.control_info_path", lambda _port: info_file)
    monkeypatch.setenv("FREEFALL_PORT", "18765")

    async def run():
        ready = asyncio.get_running_loop().create_future()

        @asynccontextmanager
        async def capture_port(*args, **kwargs):
            async with listen(*args, **kwargs) as listener:
                ready.set_result(listener.sockets[0].getsockname()[1])
                yield listener

        monkeypatch.setattr(server, "listen", capture_port)
        task = asyncio.create_task(server.serve("127.0.0.1", 0, Config(provider="fake:demo", decider="local")))
        try:
            await asyncio.wait_for(ready, 5)
            assert info_file.is_file()
            info = json.loads(info_file.read_text(encoding="utf-8"))
            assert info["host"] == "127.0.0.1" and isinstance(info["port"], int) and len(info["token"]) == 64

            # Unauthorized / wrong token must be rejected
            for payload in ({"op": "tasks"}, {"op": "tasks", "token": "wrong"}):
                reader, writer = await asyncio.open_connection(info["host"], info["port"])
                try:
                    writer.write(json.dumps(payload).encode() + b"\n")
                    await writer.drain()
                    resp = json.loads(await reader.readline())
                    assert resp == {"error": "unauthorized"}
                finally:
                    writer.close()

            # Valid token without any connected app yields {"offline": True}, so Bridge falls back locally
            reader, writer = await asyncio.open_connection(info["host"], info["port"])
            try:
                writer.write(json.dumps({"op": "tasks", "token": info["token"]}).encode() + b"\n")
                await writer.drain()
                resp = json.loads(await reader.readline())
                assert resp == {"offline": True}
            finally:
                writer.close()

            # Valid token with a connected session executes via Bridge
            from websockets.asyncio.client import connect as ws_connect

            ws_port = ready.result()
            async with ws_connect(f"ws://127.0.0.1:{ws_port}/v1/session", proxy=None) as ws:
                await ws.send(json.dumps({
                    "type": "session.create",
                    "data": {"mode": "dry-run", "modes": ["dry-run"]},
                }))
                while json.loads(await ws.recv())["type"] != "computer.label.updated":
                    pass
                bridge = Bridge()
                tasks = await bridge.call("tasks")
                assert tasks == []
        finally:
            task.cancel()
            await asyncio.gather(task, return_exceptions=True)
        assert not info_file.exists()

    asyncio.run(run())


@pytest.mark.skipif(sys.platform != "win32", reason="Windows-only display checks")
def test_win32_displays_and_cursor():
    from freefall.capture.displays import cursor_position, list_displays

    displays = list_displays()
    assert displays, "expected at least one Win32 display"
    assert displays[0].is_main
    assert all(d.width_pt > 0 and d.height_pt > 0 and d.scale >= 1.0 for d in displays)
    cx, cy = cursor_position()
    assert isinstance(cx, float) and isinstance(cy, float)


@pytest.mark.skipif(sys.platform != "win32", reason="Windows-only CLI checks")
def test_win32_doctor_and_serve_eaddrinuse(monkeypatch, capsys):
    perms = cli._perm_checks()
    names = {name for name, _, _ in perms}
    assert "Screen Recording" in names
    assert "Microphone" in names
    assert all("Quartz" not in status for _, status, _ in perms)

    async def fail_serve(*_a, **_kw):
        raise OSError(errno.EADDRINUSE, "address in use")

    monkeypatch.setattr("freefall.server.serve", fail_serve)
    rc = cli.main(["serve", "--port", "18765", "--provider", "fake:demo", "--decider", "local"])
    assert rc == 2
    assert "already in use" in capsys.readouterr().err
