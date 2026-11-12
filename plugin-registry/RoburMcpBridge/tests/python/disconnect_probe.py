"""Живая проверка: клиент обрывает соединение (kill клиента, обрыв на полуслове),
а мост обязан остаться работоспособным и не копить "висящие" подключения.

Требует запущенного Robur с мостом.
Запуск:  python tests/python/disconnect_probe.py
Код возврата: 0 - PASSED, 1 - FAILED, 2 - NOT_RUN.
"""
from __future__ import annotations

import json
import os
import sys
import time

sys.path.insert(0, os.path.abspath(os.path.join(os.path.dirname(__file__), "..", "..")))

import pywintypes
import win32file
import win32pipe

from robur_mcp.bridge_client import PROTOCOL_VERSION, PipeBridgeClient, list_live_instances

OPEN_TIMEOUT_MS = 5000


def open_raw(pipe_name: str):
    full = r"\\.\pipe" + "\\" + pipe_name
    deadline = time.monotonic() + 15.0
    while True:
        try:
            handle = win32file.CreateFile(
                full,
                win32file.GENERIC_READ | win32file.GENERIC_WRITE,
                0,
                None,
                win32file.OPEN_EXISTING,
                0,
                None,
            )
            break
        except pywintypes.error as exc:
            # 231 = ERROR_PIPE_BUSY: мост занят другим клиентом; так же,
            # как настоящий клиент, ждём освобождения до deadline.
            if exc.winerror in (2, 231) and time.monotonic() < deadline:
                try:
                    win32pipe.WaitNamedPipe(full, 1000)
                except pywintypes.error:
                    pass
                time.sleep(0.1)
                continue
            raise
    win32pipe.SetNamedPipeHandleState(handle, win32pipe.PIPE_READMODE_MESSAGE, None, None)
    return handle


def close_raw(handle) -> None:
    try:
        win32file.CloseHandle(handle)
    except pywintypes.error:
        pass


def main() -> int:
    instances = list_live_instances()
    if not instances:
        print("NOT_RUN: нет живого экземпляра Robur с мостом.")
        return 2

    pipe_name = str(instances[0]["pipeName"])
    client = PipeBridgeClient(explicit_pipe=pipe_name)
    checks: list[tuple[str, bool]] = []

    def check(name: str, ok: bool, detail: str = "") -> None:
        checks.append((name, ok))
        print(("PASS  " if ok else "FAIL  ") + name + ((" :: " + detail) if detail else ""))

    def ping(tag: str) -> None:
        try:
            reply = client.call("ping", read_timeout=20)
            pid = (reply.get("result") or {}).get("pid")
            check(f"{tag}: мост отвечает", bool(pid), f"pid={pid}")
        except Exception as exc:  # noqa: BLE001 - проверка должна показать любой сбой
            check(f"{tag}: мост отвечает", False, type(exc).__name__ + ": " + str(exc)[:120])

    # 1. Подключились и сразу закрыли, ничего не отправив.
    handle = open_raw(pipe_name)
    close_raw(handle)
    time.sleep(0.3)
    ping("обрыв без запроса")

    # 2. Отправили половину кадра и закрыли.
    handle = open_raw(pipe_name)
    payload = json.dumps({"protocolVersion": PROTOCOL_VERSION, "requestId": "half", "action": "ping"})
    win32file.WriteFile(handle, payload[: len(payload) // 2].encode("utf-8"))
    time.sleep(0.2)
    close_raw(handle)
    time.sleep(0.3)
    ping("обрыв на полуслове")

    # 3. Отправили корректный запрос и закрыли, не прочитав ответ.
    handle = open_raw(pipe_name)
    request = json.dumps({"protocolVersion": PROTOCOL_VERSION, "requestId": "no-read", "action": "ping"})
    win32file.WriteFile(handle, request.encode("utf-8"))
    close_raw(handle)
    time.sleep(0.5)
    ping("клиент не прочитал ответ")

    # 4. После всех обрывов в реестре по-прежнему один живой экземпляр.
    live = list_live_instances()
    check("реестр: один живой экземпляр", len(live) == 1 and str(live[0]["pipeName"]) == pipe_name,
          str([i.get("pid") for i in live]))

    # 5. Состояние моста не деградировало.
    status = client.call("execute", uid="bridge_status", args=[], read_timeout=20)
    state = (status.get("result") or {})
    check("мост не залип (bridge_status отвечает)", "running" in str(state), str(state)[:120])

    passed = sum(1 for _, ok in checks if ok)
    failed = len(checks) - passed
    print()
    print(f"PASSED: {passed}, FAILED: {failed}")
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
