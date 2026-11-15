"""Живая проверка project_* tools (v0.3.9, ТЗ_039 §7) через мост.

Сценарий: get_active → list_models → create_folder (+повтор = existing) →
create_model(dtm) (+повтор = дедуп) → activate_item → save_project; негативные:
PROJECT_NOT_OPENED (если стартовали без проекта), ITEM_NOT_FOUND, INVALID_ARGS,
NOT_ALLOWED.

Запуск: python tests/python/project_struct_probe.py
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
# о недоверенном расположении). Задайте ROBUR_MCP_PROBE_DIR на доверенный путь.
TARGET_DIR = os.environ.get(
    "ROBUR_MCP_PROBE_DIR",
    os.path.join(os.environ.get("TEMP", r"C:\Temp"), "robur-mcp-project"),
)
TARGET_NAME = os.environ.get("ROBUR_MCP_PROBE_NAME", "mcp-struct-" + time.strftime("%Y%m%d-%H%M%S"))
FOLDER_NAME = "MCP-" + time.strftime("%H%M%S")
MODEL_NAME = "ЦММ-проба"


def uri_to_path(uri: str) -> str:
    for prefix in ("local:///", "file:///"):
        if uri.startswith(prefix):
            return uri[len(prefix):].replace("/", "\\")
    return uri


def unwrap(reply: dict) -> dict:
    """О3: result execute — конверт {value, valueType, serializationStatus}."""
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

    def call(uid: str, args: list):
        return client.call(
            "execute", uid=uid, args=args, read_timeout=300, timeout_ms=240000,
        )

    def expected_code(fn, uid: str, args: list, code: str) -> tuple[bool, str]:
        try:
            result = unwrap(fn(uid, args))
            actual = result.get("code") or json.dumps(result, ensure_ascii=False)[:160]
            return (result.get("status") == "error" and actual == code), actual
        except BridgeRejected as exc:
            return (exc.code == code, exc.code + "/" + str(exc.details.get("executionState")))

    env = unwrap(client.call("execute", uid="bridge_env", args=[], read_timeout=60))
    check("env: мост жив", env.get("status") == "ok", str(env.get("status")))

    # --- до открытия проекта: PROJECT_NOT_OPENED (только если реально ничего не открыто)
    active_before = unwrap(call("bridge_project_get_active", []))
    if not active_before.get("opened"):
        ok_nop, detail = expected_code(call, "bridge_project_list_models", [], "PROJECT_NOT_OPENED")
        check("list_models без проекта -> PROJECT_NOT_OPENED", ok_nop, detail)
    else:
        print("SKIP  list_models без проекта: в Robur уже открыт проект")

    # --- создаём тестовый проект (с толерантностью к Form2-ограничению, отчёт 20)
    create_result: dict = {}
    try:
        create_result = unwrap(call("bridge_project_create", [TARGET_NAME, TARGET_DIR, "rbproj", "Road.zip"]))
        check(
            "create: status ok",
            create_result.get("status") == "ok",
            json.dumps(create_result, ensure_ascii=False)[:240],
        )
    except BridgeRejected as exc:
        check(
            "create: таймаут = известное ограничение (TIMED_OUT_RUNNING)",
            exc.code == "COMMAND_TIMEOUT" and exc.details.get("executionState") == "TIMED_OUT_RUNNING",
            exc.code + " / " + str(exc.details.get("executionState")),
        )

    # Коррекция v0.4.0: проект создаётся в подпапке с именем проекта —
    # <folder>/<name>/<name>.rbprojx (файлы проектов не смешиваются в общем каталоге).
    # При Form2-таймауте ответа нет — проверяем по диску (проект создан, окно ленты живо).
    proj_uri = (create_result.get("uri") or "") if isinstance(create_result, dict) else ""
    sub_ok = f"/{TARGET_NAME}/" in proj_uri or os.path.isdir(os.path.join(TARGET_DIR, TARGET_NAME))
    check("create: проект в подпапке <имя>/", sub_ok,
          proj_uri[:200] if proj_uri else os.path.join(TARGET_DIR, TARGET_NAME) + " (по диску)")

    # --- H2 (ТЗ v0.4.0): произвольный шаблон вне InstalledTemplatePath
    h2_ok, h2_detail = expected_code(
        call, "bridge_project_create",
        [TARGET_NAME + "-evil", TARGET_DIR, "rbproj", "..\\..\\evil.zip"],
        "INVALID_ARGS")
    check("create с шаблоном вне InstalledTemplatePath -> INVALID_ARGS (H2)", h2_ok, h2_detail)

    # --- M3 (ТЗ v0.4.0): open файла вне доверенных хранилищ
    temp_file = os.path.join(os.environ.get("TEMP", r"C:\Temp"), "mcp-trust-probe.rbprojx")
    try:
        with open(temp_file, "w", encoding="ascii") as f:
            f.write("probe")
        m3_ok, m3_detail = expected_code(call, "bridge_project_open", [temp_file], "PROJECT_NOT_TRUSTED")
        check("open из %TEMP% -> PROJECT_NOT_TRUSTED (M3)", m3_ok, m3_detail)
    finally:
        try:
            os.remove(temp_file)
        except OSError:
            pass

    # --- get_active: проект открыт
    active = unwrap(call("bridge_project_get_active", []))
    check("get_active: opened=true", bool(active.get("opened")), json.dumps(active, ensure_ascii=False)[:240])
    check("get_active: alias=rbproj", active.get("alias") == "rbproj", str(active.get("alias")))
    check("get_active: modified присутствует", "modified" in active, str(active.get("modified")))

    # --- list_models: дерево непустое, узлы с pathid/name/modelType
    listing = unwrap(call("bridge_project_list_models", []))
    models = listing.get("models") or []
    check("list_models: total >= 1", isinstance(listing.get("total"), int) and listing["total"] >= 1,
          "total=" + str(listing.get("total")))
    check("list_models: count == len(models)", listing.get("count") == len(models),
          "count=" + str(listing.get("count")))
    check("list_models: у узлов есть pathid/name/modelType",
          bool(models) and all(("pathid" in m and "name" in m and "modelType" in m) for m in models),
          json.dumps(models[0], ensure_ascii=False)[:160] if models else "empty")
    folders_before = unwrap(call("bridge_project_list_models", ["folder"]))
    check("list_models: фильтр folder", (folders_before.get("count") or 0) <= (listing.get("count") or 0),
          "folder=" + str(folders_before.get("count")))

    # --- create_folder + идемпотентность
    folder1 = unwrap(call("bridge_project_create_folder", ["", FOLDER_NAME]))
    check("create_folder: ok, pathid", folder1.get("status") == "ok" and folder1.get("pathid") is not None,
          json.dumps(folder1, ensure_ascii=False)[:240])
    check("create_folder: existing=false в первый раз", folder1.get("existing") is False, str(folder1.get("existing")))
    folder2 = unwrap(call("bridge_project_create_folder", ["", FOLDER_NAME]))
    check("create_folder: повтор -> existing=true", folder2.get("existing") is True,
          "existing=" + str(folder2.get("existing")) + " uri=" + str(folder2.get("uri")))

    folder_pathid = folder1.get("pathid") or ""

    # --- create_model(dtm) в папке + дедуп имени
    model1 = unwrap(call("bridge_project_create_model", [folder_pathid, "dtm", MODEL_NAME]))
    check("create_model dtm: ok, pathid", model1.get("status") == "ok" and model1.get("pathid") is not None,
          json.dumps(model1, ensure_ascii=False)[:240])
    model_pathid = model1.get("pathid") or ""
    check("create_model dtm: deduplicated=false в первый раз", model1.get("deduplicated") is False,
          str(model1.get("deduplicated")))
    model2 = unwrap(call("bridge_project_create_model", [folder_pathid, "dtm", MODEL_NAME]))
    check("create_model dtm: повтор -> ok (дедуп имени)", model2.get("status") == "ok",
          json.dumps(model2, ensure_ascii=False)[:160])
    check("create_model dtm: pathid различаются", model2.get("pathid") not in (None, model_pathid),
          str(model2.get("pathid")))
    check("create_model dtm: повтор -> deduplicated=true", model2.get("deduplicated") is True,
          "deduplicated=" + str(model2.get("deduplicated")) + " name=" + str(model2.get("name")))
    model_file = (model1.get("uri") or "").rsplit("/", 1)[-1]   # "ЦММ-проба.sfcx"
    check("create_model dtm: requestedName с расширением документа",
          model2.get("requestedName") == model_file,
          str(model2.get("requestedName")))

    # --- M2 (ТЗ v0.4.0): структурный тип folder запрещён в create_model
    m2_ok, m2_detail = expected_code(
        call, "bridge_project_create_model", [folder_pathid, "folder", ""], "INVALID_ARGS")
    check("create_model model_type=folder -> INVALID_ARGS (M2)", m2_ok, m2_detail)

    # --- M1 (ТЗ v0.4.0): create_folder с именем, занятым моделью
    m1_ok, m1_detail = expected_code(
        call, "bridge_project_create_folder", [folder_pathid, model_file], "INVALID_ARGS")
    check("create_folder имя файла модели занято -> INVALID_ARGS (M1)", m1_ok, m1_detail)

    # --- H1 (ТЗ v0.4.0): две модели с одинаковым именем в разных папках ->
    # activate_item по имени = ITEM_AMBIGUOUS (ветка достижима)
    folder2 = unwrap(call("bridge_project_create_folder", ["", FOLDER_NAME + "-b"]))
    f2_pathid = folder2.get("pathid") or ""
    twin = unwrap(call("bridge_project_create_model", [f2_pathid, "dtm", MODEL_NAME]))
    check("H1 подготовка: тёзка создана в другой папке", twin.get("status") == "ok",
          json.dumps(twin, ensure_ascii=False)[:160])
    h1_ok, h1_detail = expected_code(
        call, "bridge_project_activate_item", [MODEL_NAME], "ITEM_AMBIGUOUS")
    check("activate_item по имени с 2 совпадениями -> ITEM_AMBIGUOUS (H1)", h1_ok, h1_detail)

    # --- activate_item на чертёж (application/dwg): у документных моделей механизм другой —
    # прямое OpenModel + окно редактора на передний план (editorWindowActivated), план-слой
    # к чертежам неприменим (эталон robur-mcp ProjectTools.ActivateProjectItem; реестр M14)
    dwg = unwrap(call("bridge_project_create_model", [folder_pathid, "application/dwg", "Чертёж-проба"]))
    check("create_model dwg: ok, uri с .dwp",
          dwg.get("status") == "ok" and (dwg.get("uri") or "").endswith(".dwp"),
          json.dumps(dwg, ensure_ascii=False)[:200])
    dwg_pathid = dwg.get("pathid") or ""
    if dwg_pathid:
        act_dwg = unwrap(call("bridge_project_activate_item", [dwg_pathid]))
        check("activate_item dwg: окно активировано (editor-window)",
              act_dwg.get("activated") is True and act_dwg.get("editorWindowActivated") is True,
              "via=" + str(act_dwg.get("via")) + " planLayer=" + str(act_dwg.get("planLayerActivated")))

    # --- activate_item по pathid
    if model_pathid:
        activated = unwrap(call("bridge_project_activate_item", [model_pathid]))
        check("activate_item pathid: activated=true", activated.get("activated") is True,
              "via=" + str(activated.get("via")))
    activate_miss_ok, activate_miss_detail = expected_code(
        call, "bridge_project_activate_item", ["no-such-item-xyz-12345"], "ITEM_NOT_FOUND")
    check("activate_item неизвестное имя -> ITEM_NOT_FOUND", activate_miss_ok, activate_miss_detail)

    # --- негативные create_model
    bad_type_ok, bad_type_detail = expected_code(
        call, "bridge_project_create_model", ["", "nonexistent-type-xyz", ""], "INVALID_ARGS")
    check("create_model неизвестный тип -> INVALID_ARGS", bad_type_ok, bad_type_detail)
    bad_folder_ok, bad_folder_detail = expected_code(
        call, "bridge_project_create_model", [model_pathid, "dtm", ""], "INVALID_ARGS")
    check("create_model в не-папку -> INVALID_ARGS", bad_folder_ok, bad_folder_detail)

    # --- save_project
    saved = unwrap(call("bridge_project_save", []))
    check("save: saved=true", saved.get("saved") is True, json.dumps(saved, ensure_ascii=False)[:160])
    active_after = unwrap(call("bridge_project_get_active", []))
    check("save: modified=false после сохранения", active_after.get("modified") is False,
          str(active_after.get("modified")))

    # --- NOT_ALLOWED: UID вне allowlist (гейт срабатывает до поиска команды)
    not_allowed_ok, not_allowed_detail = expected_code(
        call, "uid_not_in_allowlist_probe_xyz", [], "NOT_ALLOWED")
    check("UID вне allowlist -> NOT_ALLOWED", not_allowed_ok, not_allowed_detail)

    passed = sum(1 for _, ok in checks if ok)
    failed = len(checks) - passed
    print()
    print(f"PASSED: {passed}, FAILED: {failed}")
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
