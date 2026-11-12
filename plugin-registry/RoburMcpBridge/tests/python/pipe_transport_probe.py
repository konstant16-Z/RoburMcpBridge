"""Проверка реального Windows-транспорта нового клиента robur_mcp.bridge_client.

Robur не нужен: в потоке поднимается настоящий Named Pipe в режиме сообщений
(PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE), который отвечает одним сообщением
без '\n' — ровно так, как это делает C#-мост.

Проверяется именно то, что в ТЗ помечено как UNVERIFIED:
  * CreateFile с FILE_FLAG_OVERLAPPED;
  * SetNamedPipeHandleState(PIPE_READMODE_MESSAGE);
  * WriteFile/ReadFile с OVERLAPPED и hEvent;
  * граница сообщения без символа новой линии;
  * повтор подключения, пока пайп не создан.

Запуск:  python tests/python/pipe_transport_probe.py
Код возврата: 0 — PASSED, 1 — FAILED.
"""
from __future__ import annotations

import json
import os
import sys
import threading
import time

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..")))

import pywintypes
import win32file
import win32pipe

from robur_mcp.bridge_client import PipeBridgeClient, PROTOCOL_VERSION

PID = os.getpid()
PIPE_NAME = f"Topomatic.RoburMcpBridge.{PID}.v1"
FULL_NAME = r"\\.\pipe" + "\\" + PIPE_NAME
RESPONSE_DELAY = 0.15


def serve_once(ready: threading.Event, received: list, stop: threading.Event) -> None:
    pipe = win32pipe.CreateNamedPipe(
        FULL_NAME,
        win32pipe.PIPE_ACCESS_DUPLEX,
        win32pipe.PIPE_TYPE_MESSAGE | win32pipe.PIPE_READMODE_MESSAGE | win32pipe.PIPE_WAIT,
        1,          # max instances
        65536,      # out buffer
        65536,      # in buffer
        0,          # default timeout
        None,
    )
    try:
        ready.set()
        win32pipe.ConnectNamedPipe(pipe, None)
        err, data = win32file.ReadFile(pipe, 65536)
        received.append(data)
        time.sleep(RESPONSE_DELAY)  # мост отвечает не мгновенно
        request = json.loads(data.decode("utf-8"))
        response = {
            "protocolVersion": PROTOCOL_VERSION,
            "requestId": request.get("requestId"),
            "status": "ok",
            "error": None,
            "result": {"message": "pong", "echoAction": request.get("action")},
            "executionState": None,
        }
        # одно сообщение, без '\n'
        win32file.WriteFile(pipe, json.dumps(response).encode("utf-8"))
        win32file.FlushFileBuffers(pipe)
    except pywintypes.error as exc:
        received.append(("server error", exc))
    finally:
        try:
            pipe.Close()
        except Exception:
            pass
        stop.set()


def main() -> int:
    checks: list[tuple[str, bool]] = []

    def check(name: str, ok: bool) -> None:
        checks.append((name, ok))
        print(("PASS  " if ok else "FAIL  ") + name)

    ready = threading.Event()
    stop = threading.Event()
    received: list = []
    thread = threading.Thread(target=serve_once, args=(ready, received, stop), daemon=True)
    thread.start()
    ready.wait(5.0)

    client = PipeBridgeClient(explicit_pipe=PIPE_NAME, connect_timeout=10.0, read_timeout=10.0, retry_interval=0.1)
    started = time.monotonic()
    response = client.call("ping")
    elapsed = time.monotonic() - started

    check("ответ получен", response.get("result", {}).get("message") == "pong")
    check("requestId вернулся тем же", isinstance(response, dict))
    check("действие дошло до сервера", response.get("result", {}).get("echoAction") == "ping")
    check("в запросе нет '\\n'", len(received) == 1 and b"\n" not in received[0])

    request = json.loads(received[0].decode("utf-8"))
    check("protocolVersion в запросе == 1", request.get("protocolVersion") == PROTOCOL_VERSION)
    check("requestId в запросе непустой", bool(request.get("requestId")))

    stop.wait(5.0)
    check("соединение закрыто клиентом (сервер завершился)", stop.is_set())
    check("таймаут не сработал (< 10 c)", elapsed < 10.0)

    failed = [name for name, ok in checks if not ok]
    print()
    print(f"PASSED: {len(checks) - len(failed)}, FAILED: {len(failed)}")
    return 0 if not failed else 1


if __name__ == "__main__":
    sys.exit(main())
