"""Сценарий: Robur убивают в момент выполнения запроса.

Клиент не должен висеть вечно и должен честно сказать, что исход неизвестен
(BridgeOutcomeUnknown) либо что мост пропал (BridgeUnavailable).

Запуск: python tests/python/kill_during_request_probe.py <seconds-before-kill>
(убийство делает внешний процесс; сам скрипт только ждёт ответа).
"""
from __future__ import annotations

import os
import sys
import time

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
sys.path.insert(0, ROOT)

from robur_mcp.bridge_client import (  # noqa: E402
    BridgeOutcomeUnknown,
    BridgeUnavailable,
    PipeBridgeClient,
    list_live_instances,
)

TARGET_DIR = os.path.join(os.environ.get("TEMP", r"C:\Temp"), "robur-mcp-kill-test")
NAME = "kill-" + time.strftime("%H%M%S")


def main() -> int:
    if not list_live_instances():
        print("NOT_RUN: нет живого моста")
        return 2

    client = PipeBridgeClient.from_env()
    started = time.monotonic()
    try:
        reply = client.call(
            "execute",
            uid="bridge_project_create",
            args=[NAME, TARGET_DIR, "rbproj", "Road.zip"],
            read_timeout=300,
            timeout_ms=240000,
        )
        print("UNEXPECTED: команда успела завершиться:", reply.get("result"))
        return 1
    except BridgeOutcomeUnknown as exc:
        elapsed = time.monotonic() - started
        print(f"PASS: BridgeOutcomeUnknown через {elapsed:.1f} c :: {exc}")
        return 0
    except BridgeUnavailable as exc:
        elapsed = time.monotonic() - started
        print(f"PASS: BridgeUnavailable через {elapsed:.1f} c :: {exc}")
        return 0
    except Exception as exc:  # noqa: BLE001
        elapsed = time.monotonic() - started
        print(f"FAIL: неожиданный тип {type(exc).__name__} через {elapsed:.1f} c :: {exc}")
        return 1


if __name__ == "__main__":
    sys.exit(main())
