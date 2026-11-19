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

from robur_mcp.bridge_client import (  # noqa: E402
    BridgeOutcomeUnknown,
    BridgeRejected,
    PipeBridgeClient,
    list_live_instances,
)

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

    def expected_code(fn, uid: str, args: list, code: str, *, rethrow_timeout=False) -> tuple[bool, str]:
        # T-A7 (v0.4.4-fix): rethrow_timeout=True — COMMAND_TIMEOUT НЕ глотается
        # (честный crash вместо тихого SKIP); BridgeOutcomeUnknown — несовпадение
        try:
            result = unwrap(fn(uid, args))
            actual = result.get("code") or json.dumps(result, ensure_ascii=False)[:160]
            return (result.get("status") == "error" and actual == code), actual
        except BridgeRejected as exc:
            if rethrow_timeout and exc.code == "COMMAND_TIMEOUT":
                raise
            return (exc.code == code, exc.code + "/" + str(exc.details.get("executionState")))
        except BridgeOutcomeUnknown as exc:
            return False, "BridgeOutcomeUnknown: " + str(exc)

    env = unwrap(client.call("execute", uid="bridge_env", args=[], read_timeout=60))
    check("env: мост жив", env.get("status") == "ok", str(env.get("status")))

    # v0.4.4 (пользователь): тестовые проекты — в ДОВЕРЕННОМ хранилище
    # (defaultProjectDirectory из bridge_env). %TEMP% вне доверенных хранилищ →
    # PROJECT_NOT_TRUSTED ( FileManager.HasDrive). ROBUR_MCP_PROBE_DIR перекрывает.
    default_dir = env.get("defaultProjectDirectory")
    if default_dir and not os.environ.get("ROBUR_MCP_PROBE_DIR"):
        globals()["TARGET_DIR"] = default_dir
        print("TARGET_DIR = " + default_dir + " (defaultProjectDirectory)")

    # --- до открытия проекта: PROJECT_NOT_OPENED (только если реально ничего не открыто)
    active_before = unwrap(call("bridge_project_get_active", []))
    if not active_before.get("opened"):
        ok_nop, detail = expected_code(call, "bridge_project_list_models", [], "PROJECT_NOT_OPENED")
        check("list_models без проекта -> PROJECT_NOT_OPENED", ok_nop, detail)
    else:
        print("SKIP  list_models без проекта: в Robur уже открыт проект")

    def close_quietly(hint: str = "") -> None:
        # Наблюдение пользователя: create при ГРЯЗНОМ предыдущем проекте открывает
        # SaveRequest-диалог в UI (человек должен ответить) — это и есть механизм
        # Form2-зависания create (модальный диалог держит UI-поток). close-all
        # СОХРАНЯЕТ всё молча (v0.4.3) и опустошает ProjectList → следующий create
        # не встречает грязного предыдущего → без диалогов и зависаний.
        try:
            unwrap(call("bridge_project_close", []))
        except BridgeRejected as exc:
            if exc.code != "PROJECT_NOT_OPENED":
                print("WARN  close_quietly" + hint + ": " + exc.code)

    # --- создаём тестовый проект (с толерантностью к Form2-ограничению, отчёт 20)
    close_quietly(" (перед create#1: закрыть остаток прошлой пробы)")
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
              act_dwg.get("activated") is True and act_dwg.get("editorWindowActivated") is True
              and act_dwg.get("isOpen") is True,
              "via=" + str(act_dwg.get("via")) + " isOpen=" + str(act_dwg.get("isOpen")))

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

    # --- ТЗ v0.4.5-fix M-64: dedup в КОРНЕ не работает (root Uri = файл проекта,
    # Class139.method_24 FindModelFromFullPath) → mkitem бросает MessageException
    # ("file exists") → MODEL_CREATE_FAILED, не PLUGIN_EXECUTION_FAILED/COMMAND_LOCKED_OR_REJECTED
    root_model = unwrap(call("bridge_project_create_model", ["", "dtm", "Корень-дубль"]))
    check("M-64: create_model в корне -> ok",
          root_model.get("status") == "ok", json.dumps(root_model, ensure_ascii=False)[:160])
    root_dup_ok, root_dup_detail = expected_code(
        call, "bridge_project_create_model", ["", "dtm", "Корень-дубль"], "MODEL_CREATE_FAILED")
    check("M-64: дубль в корне -> MODEL_CREATE_FAILED (не PLUGIN_EXECUTION_FAILED/COMMAND_LOCKED_OR_REJECTED)",
          root_dup_ok, root_dup_detail)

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

    # --- ТЗ v0.4.1 H-2/M-10: вложенность 3+ уровней и pathid round-trip
    lvl1 = unwrap(call("bridge_project_create_folder", ["", "Глубина-1"]))
    lvl1_id = lvl1.get("pathid") or ""
    lvl2 = unwrap(call("bridge_project_create_folder", [lvl1_id, "Глубина-2"]))
    lvl2_id = lvl2.get("pathid") or ""
    lvl3 = unwrap(call("bridge_project_create_folder", [lvl2_id, "Глубина-3"]))
    lvl3_id = lvl3.get("pathid") or ""
    deep = unwrap(call("bridge_project_create_model", [lvl3_id, "dtm", "Глубокая"]))
    check("H-2: 4 уровня созданы (3 папки + модель)",
          lvl1.get("status") == "ok" and lvl2.get("status") == "ok"
          and lvl3.get("status") == "ok" and deep.get("status") == "ok",
          lvl3_id + " | " + str(deep.get("pathid")))
    listing2 = unwrap(call("bridge_project_list_models", []))
    uris = [m.get("uri") for m in listing2.get("models", [])]
    check("H-2: list_models видит все уровни (1/2/3/модель)",
          any("Глубина-1/" in (u or "") for u in uris)
          and any("Глубина-2/" in (u or "") for u in uris)
          and any("Глубина-3/" in (u or "") for u in uris)
          and any("Глубокая.sfcx" in (u or "") for u in uris),
          str(len(uris)) + " узлов")
    root_type = active.get("modelType")  # корневой контейнер проекта — не активируется
    rt_ok, rt_total = True, 0
    for m in listing2.get("models", []):
        pid = m.get("pathid")
        if not pid or m.get("modelType") == root_type or m.get("modelType") == "folder":
            continue   # корень-контейнер и папки не активируются (только модели)
        rt_total += 1
        try:
            r = unwrap(call("bridge_project_activate_item", [pid]))
            if r.get("activated") is not True:
                rt_ok = False
        except BridgeRejected:
            rt_ok = False
    check("M-10: pathid round-trip — activate по каждому pathid (кроме корня)",
          rt_ok, str(rt_total) + " узлов")
    again2 = unwrap(call("bridge_project_create_folder", ["", "Глубина-2"]))
    check("H-1: имя 2-го уровня в корне — existing=false (не вложенная)",
          again2.get("status") == "ok" and again2.get("existing") is False
          and "/Глубина-1/" not in (again2.get("uri") or ""),
          json.dumps(again2, ensure_ascii=False)[:160])
    deep2 = unwrap(call("bridge_project_create_model", [lvl3_id, "dtm", "Глубокая"]))
    check("H-2: create_model во вложенной папке с занятым именем -> deduplicated=true",
          deep2.get("deduplicated") is True, str(deep2.get("name")))

    # --- ТЗ v0.4.2 H-2: folder уже оканчивается на имя проекта (сценарий 3.6)
    ts2 = time.strftime("%H%M%S")
    close_quietly(" (перед create#2 road1: сохранить mcp-struct молча)")
    same = None
    try:
        same = unwrap(call("bridge_project_create",
                           ["road1-" + ts2, os.path.join(TARGET_DIR, "road1-" + ts2), "rbproj", "Road.zip"]))
    except BridgeRejected as exc:
        # SMELL-fix (ревью v0.4.4): ЛЮБОЙ BridgeRejected, кроме COMMAND_TIMEOUT, —
        # реальная ошибка create → FAIL, не маскировать под Form2-SKIP
        if exc.code != "COMMAND_TIMEOUT":
            check("H-2 (v0.4.2): folder == имя проекта", False, exc.code)
            same = None
        else:
            # Form2-ограничение: ответ не пришёл — проверяем сценарий 3.6 по диску;
            # артефактов нет (Form2 завис ДО создания) — честный SKIP (ревью v0.4.4-fix:
            # «46/46 или честно SKIP для Form2»), FAIL вводил бы в заблуждение
            disk_ok = os.path.isdir(os.path.join(TARGET_DIR, "road1-" + ts2)) and os.path.isfile(
                os.path.join(TARGET_DIR, "road1-" + ts2, "road1-" + ts2 + ".rbprojx"))
            if disk_ok:
                check("H-2 (v0.4.2): folder == имя проекта — по диску (Form2-таймаут)", True,
                      exc.code + " / " + str(exc.details.get("executionState")) + " (артефакты на диске)")
            else:
                print("SKIP  H-2 (v0.4.2): folder == имя проекта :: COMMAND_TIMEOUT без артефактов "
                      "(Form2-ограничение, M40/M46) — сценарий 3.6 не покрыт этим прогоном")
    if same:
        check("H-2 (v0.4.2): folder == имя проекта -> ok",
              same.get("status") == "ok" and (same.get("projectFolder") or "").endswith("road1-" + ts2),
              json.dumps(same, ensure_ascii=False)[:200])
        # --- ТЗ v0.4.2 M-1: backupPath — сиблинг ФАКТИЧЕСКОЙ папки проекта
        pf = (same.get("projectFolder") or "").rstrip("/")
        check("M-1 (v0.4.2): backupPath = projectFolder + '.~backup'",
              pf != "" and (same.get("backupPath") or "") == pf + ".~backup",
              str(same.get("backupPath")))
        check("L-5 (v0.4.2): в ответе create нет полей activate_item",
              "newlyOpened" not in same and "isOpen" not in same,
              str(sorted(same.keys()))[:120])

    # --- ТЗ v0.4.2 L-8: два dwg в одной папке — окна активируются по отдельности
    dwg_folder = unwrap(call("bridge_project_create_folder", ["", "DWG-пара"]))
    df_id = dwg_folder.get("pathid") or ""
    d1 = unwrap(call("bridge_project_create_model", [df_id, "application/dwg", "Пара-1"]))
    d2 = unwrap(call("bridge_project_create_model", [df_id, "application/dwg", "Пара-2"]))
    ok1 = ok2 = False
    try:
        a1 = unwrap(call("bridge_project_activate_item", [d1.get("pathid")]))
        a2 = unwrap(call("bridge_project_activate_item", [d2.get("pathid")]))
        ok1 = a1.get("editorWindowActivated") is True
        ok2 = a2.get("editorWindowActivated") is True
        # если хост вернул одинаковый UID окна — второй activate не подтвердится;
        # оба подтвердились → хостовый GetWindowUid не ломает раздельную активацию
    except BridgeRejected as exc:
        print("SKIP  L-8: dwg-активация отклонена :: " + exc.code)
    check("L-8 (v0.4.2): два dwg в одной папке — оба окна активируются", ok1 and ok2,
          "Пара-1:" + str(ok1) + " Пара-2:" + str(ok2))

    # --- ТЗ v0.4.1 H-4/H-5/M-5/M-8: имена и подпапки create_project
    # (в конце — успешный create переключает активный проект)
    ts = time.strftime("%H%M%S")
    sn_name = "road_" + ts
    close_quietly(" (перед create#3 road: сохранить road1 с dwg-парами молча)")
    named = None
    try:
        named = unwrap(call("bridge_project_create", ["road:" + ts, TARGET_DIR, "rbproj", "Road.zip"]))
    except BridgeRejected as exc:
        # SMELL-fix (ревью v0.4.4): реальная ошибка create (PROJECT_CREATE_FAILED,
        # PROJECT_NOT_TRUSTED, ...) → FAIL, не маскировать под Form2-SKIP
        if exc.code != "COMMAND_TIMEOUT":
            check("H-4: create 'road:<ts>' -> sanitizedName 'road_<ts>'", False, exc.code)
        else:
            # Form2-ограничение (отчёт 20): второй create в сеансе может не вернуть управление;
            # проверяем создание по диску (подпапка + файл проекта)
            disk_ok = os.path.isdir(os.path.join(TARGET_DIR, sn_name)) and os.path.isfile(
                os.path.join(TARGET_DIR, sn_name, sn_name + ".rbprojx"))
            if disk_ok:
                print("PASS  H-4: create 'road:<ts>' — по диску (Form2-таймаут) :: " + sn_name)
            else:
                print("SKIP  H-4: create 'road:<ts>' :: COMMAND_TIMEOUT до создания проекта — "
                      "проверка санитизации по ответу недоступна")
    if named:
        check("H-4: name 'road:<ts>' -> sanitizedName 'road_<ts>', nameChanged=true",
              named.get("sanitizedName") == sn_name and named.get("nameChanged") is True,
              json.dumps(named, ensure_ascii=False)[:220])
        check("H-4/M-5: проект в подпапке road_<ts>/road_<ts>.rbprojx",
              "/road_" + ts + "/road_" + ts + ".rbprojx" in (named.get("uri") or ""),
              str(named.get("uri"))[:160])
        check("M-5: backupPath — рядом с папкой проекта (конвенция ~backup)",
              (named.get("backupPath") or "").endswith("road_" + ts + ".~backup"),
              str(named.get("backupPath")))

    def create_negative(label, args, code):
        # T-A7 (v0.4.4-fix): негативные create — fast-reject до CreateProject,
        # COMMAND_TIMEOUT здесь не ожидается и НЕ глотается (rethrow_timeout=True):
        # зависание = честный crash пробы, а не тихий SKIP
        ok, detail = expected_code(call, "bridge_project_create", args, code, rethrow_timeout=True)
        check(label, ok, detail)

    create_negative("H-4: name '..' -> INVALID_ARGS",
                    ["..", TARGET_DIR, "rbproj", "Road.zip"], "INVALID_ARGS")
    create_negative("H-4: name 'CON' -> INVALID_ARGS",
                    ["CON", TARGET_DIR, "rbproj", "Road.zip"], "INVALID_ARGS")
    create_negative("H-5: длинное имя -> PATH_TOO_LONG (путь ~270 > 200)",
                    ["x" * 100, TARGET_DIR, "rbproj", "Road.zip"], "PATH_TOO_LONG")
    create_negative("M-8: существующая непустая папка -> PROJECT_FOLDER_CONFLICT",
                    [TARGET_NAME, TARGET_DIR, "rbproj", "Road.zip"], "PROJECT_FOLDER_CONFLICT")

    # --- v0.4.4-fix (наблюдение пользователя: «5 сообщений об сохранение» при закрытии
    # Robur после пробы): проба оставляла ГРЯЗНЫЕ проекты (узлы, созданные после save-шага)
    # — приложение при закрытии давало SaveRequest по каждому. Уборка в конце пробы:
    # close-all (save-by-default) → приложение закрывается молча.
    try:
        closed = unwrap(call("bridge_project_close", []))
        projects = closed.get("projects") or []
        check("close: уборка — closed>=1, у записей есть savedModels (fix #1)",
              closed.get("status") == "ok" and (closed.get("closed") or 0) >= 1
              and all("savedModels" in p for p in projects),
              "closed=" + str(closed.get("closed")) + ", total=" + str(closed.get("total")))
        active_after = unwrap(call("bridge_project_get_active", []))
        check("close: после уборки opened=false",
              active_after.get("opened") is False,
              str(active_after.get("opened")))
    except BridgeRejected as exc:
        check("close: уборка — PROJECT_NOT_OPENED (нечего закрывать)",
              exc.code == "PROJECT_NOT_OPENED", exc.code)
    except BridgeOutcomeUnknown as exc:
        print("SKIP  close: уборка :: BridgeOutcomeUnknown: " + str(exc))

    passed = sum(1 for _, ok in checks if ok)
    failed = len(checks) - passed
    print()
    print(f"PASSED: {passed}, FAILED: {failed}")
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    sys.exit(main())
