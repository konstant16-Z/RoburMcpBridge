# Отчёт 29 — hardening семейства, ревью 28.1/28.2, версионирование SDK, D1

**Дата:** 2026-11-14 · **Основание:** задание «ModelExporterPy family — P0/P2
hardening + архитектурный документ» + два раунда ревью + решение D1
**Предыдущий:** отчёт 28 (`28_TZ_SECURITY_FASTMCP_LLM.md`) — исходная кампания
P0/P2/P1 (не пересказывается, читайте его).

## 1. Хронология и коммиты

| Коммит | Что |
|---|---|
| `4a1cf6a` | **Фаза C**: SDK 2.0.0 (`_shared/__version__.py`), `min_sdk_version` в 22 plugin.json, `assert_sdk_compatible` в execute, tz_sdk_tests (9) |
| `d403e52` | **Фаза A**: family-тесты (tz_family_tests), headless-база для `_prompt_folder`/`_export_folder` (DTM), `_refresh_view` в finally (surface-импорты) |
| `c8bedbd` | **Фазы D/E**: ARCHITECTURE.md, MODULES.md |
| `696c9a6` | release-доки v0.3.8.1 (параллельная сессия) |
| `f4d4fcb` | **Ревью 28.1** (4 находки) |
| `c4fa748` | **Ревью 28.2** (5 находок) |
| `01fd72c`, `bd68ad5` | INSTALL v0.3.9 tools, дата MODULES.md |
| `3e9f1b5` | **D1=(b) зафиксирован + ПУШ** |

**Перестройка истории:** P1 (`220118e`) вынесен из `mcp-research` в ветку
**`gateway-experimental`** (по решению D1 «вынести в отдельное место»);
`mcp-research` перебазирован без P1 (отчёт 28 стал `53c5264`).

**Пуш (2026-11-14, решение пользователя):** `origin/main` = `origin/mcp-research`
= `3e9f1b5` (fast-forward `c487904..3e9f1b5`, 11 коммитов, БЕЗ P1).
`gateway-experimental` — **локально**, не запушен.

## 2. Фаза C — версионирование SDK

`SDK_VERSION = "2.0.0"` — MAJOR по ревью 28.1: **разрыв контракта вызовов**
(SecurityError на пути вне базы, interaction_required при неоднозначности
headless, строгий path containment выписок); collect_for_each — за флагом
`RMEPY_ENABLE_STATIC_COLLECT` (ревью 28.2), в обоснование MAJOR не входит.

- `assert_sdk_compatible(script_path)` (`rmepy_common`): читает
  `min_sdk_version` из plugin.json рядом со скриптом; политика — MAJOR
  совпадает, MINOR.PATCH модуля ≤ SDK; отсутствие поля — совместимый режим
  (plugins/test — проба, менять запрещено). Вызов — первая строка `execute`
  всех 22 плагинов; `context["script_path"]`.
- Тесты `tz_sdk_tests.py` (9): same/older-ok, newer-minor/major-mismatch/
  garbage → RuntimeError, missing-field compat, манифесты объявляют версию.

## 3. Фаза A/E — family-aware тесты и статусы

`MODULES = [Rail, Road, Culvert, DTM, PNS]` (состав уточнён пользователем);
`tz_family_tests.py` — subTest-параметризация, отсутствующие семейства skip
с явными причинами. Реально гоняются **Rail + DTM**; Road (офлайн-экспорт из
.roadx готов — roadx2export; из Robur — будущее: IronPython + расшифровка),
Culvert (разбор на другой машине), PNS (разбор .pnsx есть) — NOT_RUN.

Приёмка нашла и закрыла 3 пробела DTM-семейства: `_prompt_folder` обходил
headless-базу (использует rail_export_dxf), `_export_folder` без контейнмента
в headless, `_refresh_view` только на успешном пути → finally.

`MODULES.md` — матрица статусов (Rail/DTM ✅, Road/Culvert/PNS ⛔ NOT_RUN),
параметризация, «не тестировалось».

## 4. Ревью 28.1 — 4 находки

| # | Sev | Находка | Фикс |
|---|---|---|---|
| 1 | CRITICAL | gateway без loopback/auth — любой хост сети читает инженерные данные | **ветка `gateway-experimental`**: `_bearer_guard` (401, hmac.compare_digest), host только loopback, `ROBUR_GATEWAY_TOKEN` fail-closed; тесты G-T1..G-T5 (8); INSTALL.md раздел «Безопасность»; дополнено ревью 28.2: rate limit N/сек с IP, логирование отказов в `_diagnostics.log` (без токена), `--host 0.0.0.0` → stderr-warning (для тестов) |
| 2 | WARNING | DTM P2.2 «N/A» — дезинформация: run_export_all/run_import_folder — тяжёлые batch | `check_cancellation` в обоих циклах + `_cleanup_tmp` (`.tmp-<guid>`, легаси `.tmp`) + маркер `operation_cancelled` |
| 3 | WARNING | DTM P2.1: surfaceio_json — фиксированный `.tmp` (коллизия) + нет `sort_keys` | GUID-tmp + чистка при сбое + `sort_keys=True`; тест `DtmSurfaceJsonWriter` (детерминизм байт, уникальность tmp, чистка) |
| 4 | SMELL | MAJOR 2.0.0 обоснован непринятым P2.3 | обоснование = разрыв контракта P0 (SecurityError/interaction_required/containment) + Ordinal-сериализация P2.1; P2.3 — за флагом, «потенциальный PATCH при приёмке» |

## 5. Ревью 28.2 — 5 находок

| # | Sev | Находка | Фикс |
|---|---|---|---|
| 1 | CRITICAL | `_write_borderline`: `jarr(b,"links")` отбрасывал JObject `{"count","links"}` → link_items всегда [] → канон 5.0 м затирал реальные смещения полосы отвода при каждом импорте | `jl = jindex(b,"links"); link_items = jarr(jl,"links")` |
| 2 | CRITICAL | `file` из crosssections.json → произвольное чтение хоста (read_json_file + XmlReader .act) | `safe_model_subpath(base, rel)` в path_guard; применён в constructions (3 места) и sections; traversal → errors/skip |
| 3 | WARNING | `Clear()` до сборки — сбой на первой строке оставлял таблицу пустой | `_write_profile_nodes` — полный build-first (built_nodes); 5 таблиц (virage/existing_cant/drain/tray_table/tray_layout) — тот же инвариант, **отложенный Clear перед первым успешным Add** (отклонение от буквы ревью задокументировано) |
| 4 | WARNING | surfaceio cancel «отсутствует» | **уже внедрено в f4d4fcb** (строки 324/909) — ревьюер смотрел устаревшую копию |
| 5 | SMELL | collect_for_each без feature-toggle | флаг `RMEPY_ENABLE_STATIC_COLLECT=1`; по умолчанию прежний формат |

**Урок по файлам ревью:** «rmepy_import_transitions.py»/«rmepy_import_m4.py»
не существуют — функции в `rmepy_import_profiles.py`/`rmepy_import_tables.py`;
surfaceio cancel ревьюер смотрел в устаревшей копии Bin. Ревьюеру нужна
свежая карта файлов.

## 6. Верификация

- Офлайн: tz_security 21, tz_sdk 9, tz_family 8 (subTest-skips 21 с причинами),
  py2names/undefined/shared_imports, port_parity 203/203 — все OK после
  каждого раунда.
- Live (отчёт 28 §6, повторено): байт-паритет `_build_clr` 49/49 на 57.railx;
  payload gateway 28.4 КБ; deploy --no-build.
- Gateway: test_gateway_security 8/8 (401/200/429/loopback/fail-closed).

## 7. D1 и пуш

**D1 = (b)**: gateway — отдельный HTTP-сервис на `gateway-experimental`
(loopback + Bearer + rate limit). Зафиксировано в ARCHITECTURE.md (§4 РЕШЕНО,
§2.3 placement, §6). Обоснование: gateway читает только файлы выгрузки, в
Robur не ходит — объединение с мостом даёт лишь экономию процесса; при
появлении второго HTTP-потребителя ревизия.

**Пуш:** `origin/main` = `origin/mcp-research` = `3e9f1b5` (ff, 11 коммитов,
без P1). `gateway-experimental` — локально до отдельного решения о выпуске.

## 8. Не тестировалось / остатки

- **GUI-прогон** (DoD «Логирование»): запуск Robur + плагин пользователем —
  `_diagnostics.log` без `AttributeError`. Офлайн невоспроизводим.
- **collect_for_each live**: включение флага → экспорт → сверка
  contours/nodes/volumes с эталоном → BASELINE port_parity → включение по
  умолчанию (потенциальный 2.0.1).
- **Road из Robur** — отдельное ТЗ (SDK готов принять семейство).
- `state_recorders` gateway — после выпуска P1.
- Удалить `__probe_delete_me__` на GitHub (ручками).
