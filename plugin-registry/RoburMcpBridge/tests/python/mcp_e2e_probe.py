"""Сквозная проверка: MCP stdio -> robur_mcp.server -> именованный пайп -> Robur.

Требует запущенного Robur с загруженным RoburMcpBridge (bridge.log: "pipe created",
в instances есть <pid>.json).

Запуск:  python tests/python/mcp_e2e_probe.py
Код возврата: 0 - PASSED, 1 - FAILED, 2 - нет живого моста (NOT_RUN).
"""
from __future__ import annotations

import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from server_stdio_probe import PROTOCOL, StdioServer  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, ROOT)

from robur_mcp.bridge_client import list_live_instances  # noqa: E402


def main() -> int:
    instances = list_live_instances()
    if not instances:
        print("NOT_RUN: нет живого экземпляра Robur с мостом (instances пуст).")
        return 2

    instance = instances[0]
    print(f"Instance: pid={instance.get('pid')} pipe={instance.get('pipeName')}")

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
                "clientInfo": {"name": "e2e-probe", "version": "1.0"},
            },
        })
        check("initialize отвечает", "serverInfo" in (init.get("result") or {}))
        server.send({"jsonrpc": "2.0", "method": "notifications/initialized"})

        listed = server.request({"jsonrpc": "2.0", "id": 2, "method": "tools/list"})
        names = {tool["name"] for tool in (listed.get("result") or {}).get("tools", [])}
        check("tools/list: 13 инструментов (v0.4.3: +robur_close_project)",
              names == {"robur_bridge_status", "robur_list_commands", "robur_execute",
                        "robur_open_project", "robur_create_project", "robur_job_status",
                        "robur_get_active_project", "robur_list_models", "robur_activate_item",
                        "robur_save_project", "robur_create_model", "robur_create_folder",
                        "robur_close_project"})

        def call(call_id: int, name: str, arguments: dict) -> dict:
            response = server.request({
                "jsonrpc": "2.0", "id": call_id, "method": "tools/call",
                "params": {"name": name, "arguments": arguments},
            })
            return response.get("result") or {}

        def text_of(payload: dict) -> str:
            return " ".join(
                item.get("text", "") for item in payload.get("content", []) if isinstance(item, dict)
            )

        status = call(3, "robur_bridge_status", {})
        status_text = text_of(status)
        check("robur_bridge_status: не ошибка", not status.get("isError"))
        check("robur_bridge_status: версия моста совпадает с реестром",
              str(instance.get("bridgeVersion") or "") in status_text)
        check("robur_bridge_status: pid совпадает с реестром",
              str(instance.get("pid")) in status_text)

        commands = call(4, "robur_list_commands", {})
        commands_text = text_of(commands)
        check("robur_list_commands: не ошибка", not commands.get("isError"))
        check("robur_list_commands: содержит bridge_status", "bridge_status" in commands_text)

        try:
            listing = json.loads(commands["content"][0]["text"])
        except Exception:
            listing = {}
        listed = listing.get("commands") if isinstance(listing, dict) else None
        check(
            "list_commands: count == длине списка",
            isinstance(listed, list) and listing.get("count") == len(listed),
        )
        check(
            "list_commands: total >= count и есть флаг truncated",
            isinstance(listing.get("total"), int)
            and listing.get("total", 0) >= listing.get("count", 0)
            and isinstance(listing.get("truncated"), bool),
        )

        executed = call(5, "robur_execute", {"uid": "bridge_status", "args": []})
        executed_text = text_of(executed)
        check("robur_execute(bridge_status): не ошибка", not executed.get("isError"))
        check("robur_execute(bridge_status): state=running", "running" in executed_text)

        missing = call(6, "robur_execute", {"uid": "definitely_not_a_command", "args": []})
        check("robur_execute(неизвестный UID): ошибка", bool(missing.get("isError")))

        empty = call(7, "robur_execute", {"uid": "   ", "args": []})
        check("robur_execute(пустой uid): ошибка", bool(empty.get("isError")))

        # v0.3.6: async execute (start/poll) через MCP
        async_call = call(8, "robur_execute", {"uid": "bridge_status", "args": [], "async_": True})
        async_text = text_of(async_call)
        check("robur_execute(async_=True): не ошибка", not async_call.get("isError"))
        try:
            async_payload = json.loads(async_call["content"][0]["text"])
        except Exception:
            async_payload = {}
        job_id = async_payload.get("jobId") if isinstance(async_payload, dict) else None
        check("robur_execute(async_=True): jobId получен",
              isinstance(job_id, str) and len(job_id) >= 8 and async_payload.get("state") == "QUEUED")

        job = call(9, "robur_job_status", {"job_id": job_id or "x"})
        job_text = text_of(job)
        check("robur_job_status: не ошибка", not job.get("isError"))
        try:
            job_payload = json.loads(job["content"][0]["text"])
        except Exception:
            job_payload = {}
        check("robur_job_status: state DONE или RUNNING",
              job_payload.get("state") in ("DONE", "RUNNING", "QUEUED"))
        check("robur_job_status(DONE): envelope есть",
              job_payload.get("state") != "DONE" or isinstance(job_payload.get("envelope"), dict))

        ghost = call(10, "robur_job_status", {"job_id": "00000000000000000000000000000000"})
        check("robur_job_status(неизвестный jobId): ошибка JOB_NOT_FOUND",
              bool(ghost.get("isError")) and "JOB_NOT_FOUND" in text_of(ghost))
    finally:
        server.close()

    passed = sum(1 for _, ok in checks if ok)
    failed = len(checks) - passed
    print()
    print(f"PASSED: {passed}, FAILED: {failed}")
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
