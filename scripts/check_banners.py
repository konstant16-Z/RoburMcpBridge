#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Проверка баннеров-версий в шапках .cs RoburMcpBridge (v0.4.2).

Каждый .cs плагина обязан начинаться баннером
    // RoburMcpBridge — <ИмяФайла> (vX.Y.Z[; роль])
где версия совпадает с BridgeVersion из BridgeConfig.cs. Рассинхрон баннеров
возникал дважды (v0.4.0/v0.4.1) — проверка включена в сборку (csproj Target)
и в git pre-commit hook (.git/hooks/pre-commit вызывает этот же скрипт).

Запуск: python scripts/check_banners.py [--quiet]
Код возврата: 0 — OK; 1 — расхождения (печатаются).
"""
import io
import os
import re
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
# scripts/ лежит в <репо>/RoburMcpBridge/scripts; плагин — в
# <репо>/RoburMcpBridge/plugin-registry/RoburMcpBridge
PLUGIN_DIR = os.path.join(os.path.dirname(HERE), "plugin-registry", "RoburMcpBridge")

BANNER_RE = re.compile(r"^//\s*RoburMcpBridge\s*[—-]\s*\S+\s*\((v\d+\.\d+(\.\d+)*)")


def bridge_version():
    """BridgeVersion из BridgeConfig.cs: public const string BridgeVersion = "X.Y.Z";"""
    cfg = os.path.join(PLUGIN_DIR, "BridgeConfig.cs")
    with io.open(cfg, encoding="utf-8-sig") as f:
        m = re.search(r'BridgeVersion\s*=\s*"(\d+\.\d+(?:\.\d+)?)"', f.read())
    if not m:
        raise SystemExit("BridgeConfig.cs: BridgeVersion не найден")
    return m.group(1)


def main():
    expected = bridge_version()
    problems = []
    cs_files = sorted(
        f for f in glob_cs()
        if not f.replace("\\", "/").endswith("/obj/" + os.path.basename(f))
    )
    for cs in cs_files:
        with io.open(cs, encoding="utf-8-sig", errors="replace") as f:
            first = f.readline().rstrip("\r\n")
        m = BANNER_RE.match(first)
        if not m:
            problems.append(f"{os.path.basename(cs)}: баннер не найден (первая строка: {first[:80]!r})")
        elif m.group(1).lstrip("v") != expected:
            problems.append(
                f"{os.path.basename(cs)}: баннер {m.group(1)} != BridgeVersion {expected}")

    if problems:
        print("check_banners: FAILED")
        for p in problems:
            print("  " + p)
        return 1

    if "--quiet" not in sys.argv:
        print(f"check_banners: OK — {len(cs_files)} файлов, v{expected}")
    return 0


def glob_cs():
    """*.cs плагина, исключая tests/ (у пробников своих баннеров может не быть)."""
    out = []
    tests_dir = os.path.join(PLUGIN_DIR, "tests") + os.sep
    for root, _dirs, files in os.walk(PLUGIN_DIR):
        if root.startswith(tests_dir) or os.sep + "obj" + os.sep in root + os.sep:
            continue
        for f in files:
            if f.endswith(".cs"):
                out.append(os.path.join(root, f))
    return out


if __name__ == "__main__":
    sys.exit(main())
