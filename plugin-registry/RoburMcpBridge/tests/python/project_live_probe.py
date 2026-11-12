"""Живая проверка команд открытия/создания проекта через мост (без диалогов).

Запуск: python tests/python/project_live_probe.py
Код возврата: 0 — PASSED, 1 — FAILED, 2 — нет живого моста.
"""
from __future__ import annotations

import json
import os
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, ROOT)

from robur_mcp.bridge_client import BridgeRejected, PipeBridgeClient, list_live_instances  # noqa: E402

# Расположение тестовых проектов: по умолчанию %TEMP% (Robur показывает предупреждение
# о недоверенном расположении). Задайте ROBUR_MCP_PROBE_DIR на доверенный путь
# или добавьте папку проб в доверенные расположения Robur один раз.
TARGET_DIR = os.environ.get(
    "ROBUR_MCP_PROBE_DIR",
    os.path.join(os.environ.get("TEMP", r"C:\Temp"), "robur-mcp-project"),
)
TARGET_NAME = os.environ.get("ROBUR_MCP_PROBE_NAME", "mcp-smoke-" + time.strftime("%Y%m%d-%H%M%S"))


def uri_to_path(uri: str) -> str:
    for prefix in ("local:///", "file:///"):
        if uri.startswith(prefix):
            return uri[len(prefix):].replace("/", "\\")
    return uri


def unwrap(reply: dict) -> dict:
    """О3: result execute — конверт {value, valueType, serializationStatus};
    payload живёт в value. Для не-execute ответов и старого моста — passthrough."""
    res = reply.get("result") or {}
    if isinstance(res, dict) and "value" in res and "serializationStatus" in res:
        inner = res.get("value")
        return inner if isinstance(inner, dict) else {}
    return res


def main() -> int:
    if not list_live_instances():
        print("NOT_RUN: нет живого экземпляра Robur с мостом.")
        return 2

    client = PipeBridgeClient.from_env()
    checks: list[tuple[str, bool]] = []

    def check(name: str, ok: bool, detail: str = "") -> None:
        checks.append((name, ok))
        print(("PASS  " if ok else "FAIL  ") + name + ((" :: " + detail) if detail else ""))

    env = unwrap(client.call("execute", uid="bridge_env", args=[], read_timeout=60))
    check("env: есть шаблоны", bool(env.get("templates")), str(env.get("templates"))[:160])

    try:
        create = client.call(
            "execute",
            uid="bridge_project_create",
            args=[TARGET_NAME, TARGET_DIR, "rbproj", "Road.zip"],
            read_timeout=300,
            timeout_ms=240000,
        )
        result = unwrap(create)
        check("create: status ok", result.get("status") == "ok", json.dumps(result, ensure_ascii=False)[:300])
        check("create: проект открыт", bool(result.get("opened")), str(result.get("uri")))
        check("create: alias=rbproj", result.get("alias") == "rbproj", str(result.get("alias")))
    except BridgeRejected as exc:
        # Известное ограничение Robur edu (отчёт 20): CreateProject может не возвращать
        # управление, пока живо окно ленты (Form2); проект при этом создаётся и
        # открывается. Повторять команду нельзя (создаст второй проект) — факт
        # создания проверяем по файлу ниже.
        result = {}
        check(
            "create: таймаут = известное ограничение (TIMED_OUT_RUNNING)",
            exc.code == "COMMAND_TIMEOUT" and exc.details.get("executionState") == "TIMED_OUT_RUNNING",
            exc.code + " / " + str(exc.details.get("executionState")),
        )

    path = uri_to_path(result.get("uri") or "")
    if not path:
        import glob as _glob
        candidates = sorted(
            _glob.glob(os.path.join(TARGET_DIR, TARGET_NAME + "*.rbproj*")),
            key=os.path.getmtime,
        )
        path = candidates[-1] if candidates else ""
    check("create: файл проекта создан", bool(path) and os.path.isfile(path), path)

    if path and os.path.isfile(path):
        open_reply = client.call("execute", uid="bridge_project_open", args=[path], read_timeout=300, timeout_ms=240000)
        opened = unwrap(open_reply)
        check("open: status ok", opened.get("status") == "ok", json.dumps(opened, ensure_ascii=False)[:300])
        check("open: проект открыт", bool(opened.get("opened")), str(opened.get("uri")))

    bad_code = ""
    try:
        client.call("execute", uid="bridge_project_open", args=[r"C:\definitely\missing.rbproj"], read_timeout=60)
    except BridgeRejected as exc:
        bad_code = exc.code
    check("open: отсутствующий файл -> ошибка", bool(bad_code), bad_code)

    passed = sum(1 for _, ok in checks if ok)
    failed = len(checks) - passed
    print()
    print(f"PASSED: {passed}, FAILED: {failed}")
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
