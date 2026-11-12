# Отчёт 21 — RoburMcpBridge v0.3.4: Dispose-путь, kill→restart, PROJECT_NOT_FOUND, BRIDGE_BUSY, M1–N15

**Дата:** 2026-11-11
**Объект:** `Module.cs` (v0.3.3 → v0.3.4), `PROTOCOL.md`, `INSTALL.md`
**Основание:** чек-лист пользователя после v0.3.3 (8 пунктов)

## 1. Unpublish при закрытии с проектом — Dispose-путь разобран

**Статус: Dispose исправен, дефекта моста нет. Вчерашний остаток — дефект моей процедуры закрытия.**

* Добавлено логирование: `ModulePluginHost.Dispose -> BridgeServer.Stop` и `ProcessExit -> BridgeServer.Stop` (Module.cs).
* Живой тест (Robur edu, pid 15968, проект открыт через `bridge_project_open`): штатное закрытие (WM_CLOSE) → в bridge.log **есть** `ModulePluginHost.Dispose -> BridgeServer.Stop` (01:49:25) и fallback `ProcessExit` (01:49:28); `instances/` пуст — unpublish отработал; ERROR UnpublishEntry отсутствует.
* Причина вчерашнего `35140.json`: при закрытии 2026-11-10 команда сначала вызывала `Stop-Process` (жёсткий TerminateProcess — kill), и уже на умирающем процессе посылался WM_CLOSE → Dispose не успевал. **INSTALL.md дополнен: штатное закрытие — только WM_CLOSE (`CloseMainWindow`/`taskkill` без `/F`).**

## 2. Б7 (NetworkSid Deny) — противоречия отчётов нет

`grep NetworkSid Module.cs` → строки 605–607: Deny `NetworkSid` (S-1-5-2) стоит, `WorldSid` не добавляется. Хронология: аудит v0.3.0 (K4) ошибочно требовал убрать ОБЕ Deny-строки → v0.3.1 убрала обе → ТЗ v0.3.2 (Б7) исправило аудиторскую ошибку: убрать только WorldSid, NetworkSid вернуть → сделано в v0.3.2 (`3c1cc15`-период) и без изменений в v0.3.3/v0.3.4. Отчёты 19/20 противоречат только формой («убрать обе» в 19 не писалось — в 19 вопроса о NetworkSid не было; в 20 зафиксировано «Б7 уже было») — фактическое состояние кода единообразно.

## 3. Kill → перезапуск без проекта — PASSED (протокол с проверкой кэша)

Живой тест: старт Robur (pid 19496) → ping 0.3.4 → `Stop-Process -Force` (kill) → `19496.json` осталась (ожидаемо: при kill unpublish невозможен) → повторный старт (pid 11756) БЕЗ проекта → **ping 0.3.4 OK, мост поднялся**, мёртвая `19496.json` удалена `CleanupDeadEntries`, `instances/` содержит только живую запись. Фикс не потребовался (InvalidateOnce из статического конструктора не нужен). Дополнено в INSTALL.md: kill оставляет registry-запись — клиент отфильтрует по `processStartTimeUtc`, мост подчистит на старте.

### Протокол «kill → warm cache» из чек-листа (2026-11-11 01:53–01:54)

| Шаг протокола | Факт |
|---|---|
| 2. `Stop-Process -Name Robur -Force` (pid 22720-предшественник) | KILLED |
| 3. Кэш после kill | `assemblies\RoburMcpBridge*.json` **отсутствует** |
| 4–5. Старт без проекта, 15 с | Robur pid 22720 |
| 6а. bridge.log | `start requested; state=starting` → **`plugin cache removed: ...RoburMcpBridge.16.0.62.12.json`** (01:54:16) → `bootstrap: ui ready=True` → `pipe created: Topomatic.RoburMcpBridge.22720.v1` → `registry published: ...22720.json` |
| 6б. Pipe | `\\.\pipe\Topomatic.RoburMcpBridge.22720.v1` существует |
| 6в. instances | только `22720.json` |
| 6г. Кэш после старта | снова отсутствует (удалён следом за созданием) |
| ping | 22720, bridgeVersion 0.3.4 |

**Исход №2 — «работает».** Ответ на вопрос «откуда InvalidateOnce при warm cache» — путь единственный, не «откуда-то ещё»: `BridgeServer.Start()` (последний оператор Start) → вызывается из `Module.Initialize` (eager-загрузка сборки по секции `assemblies` манифеста `.plugin` → Robur грузит DLL → `Initialize` → `Start`) и из `[cmd] bridge_start` (broadcasts `assembly_loaded`/`projectopened`). Плюс `PluginCache.DeleteNow` синхронно при `Stop`.

**Ключевое наблюдение о жизненном цикле кэша:** Robur создаёт `RoburMcpBridge.<ver>.json` при каждой загрузке сборки (файл существовал в момент удаления в 01:54:16, хотя за 38 с до старта его не было), мост удаляет его сразу же (`DeleteLoop`, ~1,5 с, повторы на гонку записи). Следствие: **стейл-кэш между сессиями невозможен по построению** — после каждого старта моста каталог кэша чист; стейл возможен только если мост вообще не загрузился в предыдущей сессии (но тогда кэш и не создавался бы… кроме сценария «DLL подменили при работающем Robur до внедрения DeleteLoop» — именно так возник стейл в отладке A1, закрыт коммитом cd86040).

## 4. bridge_project_open → PROJECT_NOT_FOUND — сделано

Прямой throw не работает: Robur оборачивает исключения `[cmd]`-методов в обфусцированную обёртку — в runtime имя типа нечитаемо (не «Exception0» из декомпиляции), classification не может сработать честно, клиент получал INTERNAL_ERROR. Решение (без рефлексии и без Contains): bridge-команды возвращают структурированную ошибку `{status:"error", code:"PROJECT_NOT_FOUND", message}` (`ProjectArgs.ProjectError`) для отсутствующего файла проекта и шаблона; execute переводит её в error-ответ (`ProjectNotFound`, executionState COMPLETED). Живой тест: `open C:\definitely\missing.rbproj` → **PROJECT_NOT_FOUND: project file not found: C:\definitely\missing.rbproj**.

## 5. bridge_project_create → BRIDGE_BUSY — гейт реализован, из клиентов недостижим (документировано)

Interlocked-гейт `_executeBusy` в execute-ветке добавлен (Б1): параллельный запрос → BRIDGE_BUSY (safe-to-retry), освобождение в finally (после TIMED_OUT_RUNNING гейт открыт — повтор всё равно запрещён контрактом, а вечно занятый гейт при зависшей команде блокировал бы мост навсегда). **Живой тест двух потоков дал ложный негатив по конструкции**: при request-per-connection и последовательном accept второй клиент физически ждёт подключения, пока не завершится первый запрос — BRIDGE_BUSY из двух соединений недостижим. Гейт оставлен как защита-in-depth (keep-alive/параллельные листенеры в будущем). Отражено в PROTOCOL.md.

## 6–7. Документация

* INSTALL.md: отдельный раздел «Известный баг Robur edu (CreateProject)» — не повторять после TIMED_OUT_RUNNING, проверять по файлу; + правило штатного закрытия; + kill→restart поведение.
* PROTOCOL.md: код `PROJECT_NOT_FOUND`, раздел «Идемпотентность» (bridge_project_create не идемпотентен, повтор после неизвестного исхода запрещён, BRIDGE_BUSY-семантика), версия v0.3.4.

## 8. M1–N15 — статус

Определений M1–N15 **не существует ни в репо, ни в декодированных вложениях opencode** — это метка ревью «Python MCP-тесты (не stdlib), не написаны». Вместо выдуманного списка — фактическая инвентаризация Python-тестов:

| Область | Что есть | Статус |
|---|---|---|
| MCP-слой (server.py): тулы, валидация, коды→советы по повтору, BridgeAmbiguous | `test_server.py` — 11 тестов (pytest, без Robur) | есть |
| Pipe-клиент: протокол, requestId, PARSE_ERROR_CODES, выбор экземпляра, реестр, liveness | `test_bridge_client.py` — 27 тестов | есть |
| Живые пробы Robur: list/execute/e2e (13)/project (8)/transport/disconnect/kill-during-request/stdio | `tests/python/*_probe.py` — 8 проб | есть |
| Пробелы: pytest-тесты на НЕ Win32 (win32-ветки клиента UNVERIFIED — перекрытый ввод-вывод W1–W4 из ТЗ rev.6) | нет — требуют Windows-моков/живой трубы | TODO при необходимости |
| Пробелы: тесты registry-фильтрации Python-стороны (R1–R8 из ТЗ) в pytest | частично — liveness/битые файлы покрыты в test_bridge_client | смотри отчёт |

Итого Python-покрытие: **38 pytest + 8 живых проб**, оба без Robur-набора зелёные (38 passed 2026-11-11).

## Сборка и регрессия v0.3.4

* msbuild: 0 Errors / 0 Warnings (obj\v034).
* pytest: 38 passed.
* Живой Robur edu: ping 0.3.4; PROJECT_NOT_FOUND; Dispose/unpublish при закрытии с проектом; kill→restart без проекта; A1 pipe-суит PASSED; E2E MCP 13/13.
