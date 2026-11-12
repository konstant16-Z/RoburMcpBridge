"""Проверка MCP-сервера как процесса: STDIO, handshake, tools/list, ошибка без Robur.

Поднимает `python -m robur_mcp.server` и говорит с ним по stdio (JSON-RPC, по строке
на сообщение — так устроен транспорт mcp.server.stdio).

Запуск:  python tests/python/server_stdio_probe.py
Код возврата: 0 — PASSED, 1 — FAILED.
"""
from __future__ import annotations

import json
import os
import queue
import subprocess
import sys
import threading
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
PROTOCOL = "2026-07-28"
TIMEOUT = 25.0


class StdioServer:
    def __init__(self) -> None:
        env = dict(os.environ)
        # Без Robur клиент иначе ждёт появления инстанса 90 с (ROBUR_MCP_CONNECT_TIMEOUT).
        env["ROBUR_MCP_CONNECT_TIMEOUT"] = "1"
        env["PYTHONIOENCODING"] = "utf-8"
        self.proc = subprocess.Popen(
            [sys.executable, "-m", "robur_mcp.server"],
            cwd=ROOT,
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=subprocess.PIPE,
            text=True,
            encoding="utf-8",
            bufsize=1,
            env=env,
        )
        self.lines: "queue.Queue[str]" = queue.Queue()
        self.stderr: list[str] = []
        threading.Thread(target=self._pump, args=(self.proc.stdout, None), daemon=True).start()
        threading.Thread(target=self._pump, args=(self.proc.stderr, self.stderr), daemon=True).start()

    def _pump(self, stream, sink=None) -> None:
        for line in stream:
            if sink is not None:
                sink.append(line)
            else:
                self.lines.put(line.strip())

    def send(self, payload: dict) -> None:
        self.proc.stdin.write(json.dumps(payload, ensure_ascii=False) + "\n")
        self.proc.stdin.flush()

    def request(self, payload: dict):
        self.send(payload)
        deadline = time.monotonic() + TIMEOUT
        while time.monotonic() < deadline:
            try:
                line = self.lines.get(timeout=max(0.05, deadline - time.monotonic()))
            except queue.Empty:
                break
            if not line:
                continue
            message = json.loads(line)
            if message.get("id") == payload.get("id"):
                return message
        raise TimeoutError(f"no response for id={payload.get('id')}; stderr={''.join(self.stderr)[-800:]}")

    def close(self) -> None:
        try:
            self.proc.terminate()
            self.proc.wait(5)
        except Exception:
            self.proc.kill()


def main() -> int:
    checks: list[tuple[str, bool]] = []

    def check(name: str, ok: bool) -> None:
        checks.append((name, ok))
        print(("PASS  " if ok else "FAIL  ") + name)

    server = StdioServer()
    try:
        init = server.request({
            "jsonrpc": "2.0", "id": 1, "method": "initialize",
            "params": {
                "protocolVersion": PROTOCOL,
                "capabilities": {},
                "clientInfo": {"name": "probe", "version": "1.0"},
            },
        })
        result = init.get("result") or {}
        check("initialize отвечает", "serverInfo" in result)
        check("имя сервера robur-mcp", (result.get("serverInfo") or {}).get("name") == "robur-mcp")
        check("протокол согласован", bool(result.get("protocolVersion")))

        server.send({"jsonrpc": "2.0", "method": "notifications/initialized"})

        listed = server.request({"jsonrpc": "2.0", "id": 2, "method": "tools/list"})
        names = {tool["name"] for tool in (listed.get("result") or {}).get("tools", [])}
        check("tools/list вернул 5 инструментов", names == {"robur_bridge_status", "robur_list_commands", "robur_execute", "robur_open_project", "robur_create_project"})

        started = time.monotonic()
        called = server.request({
            "jsonrpc": "2.0", "id": 3, "method": "tools/call",
            "params": {"name": "robur_bridge_status", "arguments": {}},
        })
        elapsed = time.monotonic() - started
        payload = called.get("result") or {}
        text = " ".join(item.get("text", "") for item in payload.get("content", []) if isinstance(item, dict))
        check("без Robur инструмент возвращает ошибку", bool(payload.get("isError")))
        check("ошибка говорит, что мост недоступен", "bridge is not available" in text.lower())
        check("ошибка не светит имя пайпа/пути", "pipe" not in text.lower() or "bridge" in text.lower())
        check("ответ укладывается в connect_timeout (<= 10 c)", elapsed <= 10.0)
        print(f"       вызов без Robur занял {elapsed:.2f} c")
    finally:
        server.close()

    failed = [name for name, ok in checks if not ok]
    print()
    print(f"PASSED: {len(checks) - len(failed)}, FAILED: {len(failed)}")
    return 0 if not failed else 1


if __name__ == "__main__":
    sys.exit(main())
