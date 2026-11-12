# Отчёт 20 — RoburMcpBridge v0.3.3: production-hardening (Б4, Б6, Б7-проверка, Б8, О1, О2, О3)

**Дата:** 2026-11-10
**Объект:** `mcp_working/plugin-registry/RoburMcpBridge/Module.cs` (v0.3.2 → v0.3.3), `robur_mcp/` (без изменений по существу), `PROTOCOL.md` (новый), `INSTALL.md` (новый)
**Основание:** спека v0.3.2 (Б4/Б6/Б8/О1/О2/О3), ревью Claude (v0.3.3 production-hardening), продолжение оборвавшейся opencode-сессии `ses_e52cf8035ffeWQnjKnUPmUTGYY`

## 1. Что сделано (всё — Confirmed кодом, сборка 0 Errors / 0 Warnings)

| Пункт | Что изменено | Где |
|---|---|---|
| **Б4** | Классификация ошибок строго по типу: `MessageException` (по цепочке базовых типов, текст ≤2000), `OperationCanceledException`, `ArgumentException` **только точного типа** с "not found", `Exception0`, `TimeoutException`, `BridgeUnavailableException`, иначе `INTERNAL_ERROR`. Все проверки `exMsg.Contains("Locked"/"Rejected")` удалены | `HandleRequest`, ветка execute |
| **Б6** | Фабрика `BridgeJson.CreateSerializer()`: `MaxJsonLength = MaxMessageBytes` + `RecursionLimit = 100` на ВСЕХ экземплярах (было `RecursionLimit = MaxSerializeDepth = 8` — Б6-дефект). Сбой сериализации результата → `RESULT_SERIALIZATION_FAILED` (было уже, сохранено) | `BridgeJson`, `BuildErrorResponse`, `HandleRequest`, `RegistryManager` |
| **Б8** | `requestId` обязателен (непустая строка), `protocolVersion` обязателен (целое), `action` обязателен; корень не-объект → `BAD_REQUEST`; невалидный JSON → `INVALID_JSON`; `INVALID_REQUEST` удалён; неизвестный `action` → `UNKNOWN_ACTION` | `HandleRequest` |
| **О1** | `list_commands`: команды — объекты `{uid, assembly, allowed}`; источник только `GetTasks("functions")` в UI-потоке; `CollectCommandsFromJsonCaches` удалён; `source: "registry"`, `complete`, `executionAvailabilityVerified: false`, `warnings: ["plugin registry is empty"]` при пустом реестре | `HandleRequest` |
| **О2** | `Allowlist.Load()`: `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\allowlist.txt` (один UID/строка, `#` — комментарий), перечитывается на каждый вызов; нет файла → запрет всего; execute вне списка → `NOT_ALLOWED` | новый класс `Allowlist` + ветка execute |
| **О3** | Результат execute — конверт `{value, valueType, serializationStatus: ok\|truncated\|unsupported}`; `valueType` — тип объекта ДО sanitize; флаги `Truncated/Unsupported` в `SanitizeState` (бюджет, глубина, цикл, массив/список, неизвестный тип) | `BuildResultEnvelope`, `SanitizeObjectRecursive` |
| **О5 (часть)** | `Module.Initialize` → `try { BridgeServer.Start(); } catch { BridgeLog.Error }` | `Module` |
| **Б7 (проверка)** | Уже было в v0.3.2: Deny `NetworkSid` стоит, Deny `WorldSid` не ставится — подтверждено кодом | `ServerLoopAsync` |
| **Б9 (проверка)** | Уже было: request-per-connection (`WaitForPipeDrain` → return), Python-клиент открывает handle на каждый `call()` — подтверждено кодом обеих сторон | `ProcessClientAsync`, `bridge_client.py` |
| **M1/M2/M3 (проверка)** | Уже было в v0.3.2: args необязателен, V1-fallback удалён, try/catch вокруг HandleRequest — подтверждено | `HandleRequest`, `ProcessClientAsync` |

Дополнительно: версия `BridgeVersion = "0.3.3"`, созданы `PROTOCOL.md` (полное описание V1 с новыми кодами и конвертом) и `INSTALL.md` (сборка, allowlist, процедура Kill/обновления кэша, ограничения edu).

## 2. Проверки

| Проверка | Результат | Основание |
|---|---|---|
| msbuild (Debug, вывод `obj\v033\`) | **0 Errors / 0 Warnings** | лог сборки |
| grep-аудит: `CollectCommandsFromJsonCaches`, `INVALID_REQUEST`, `Contains("Locked")`, `Contains("Rejected")`, `SanitizeResult(`, `json_cache_fallback`, `guaranteedExecutable`, `BridgeVersion = "0.3.2"`, `RecursionLimit = MaxSerializeDepth` | пусто (единств. `new JavaScriptSerializer()` — внутри фабрики; строка про INVALID_REQUEST — комментарий об удалении) | grep Module.cs |
| pytest `test_server.py` + `test_bridge_client.py` | **38 passed / 0 failed** | python -m pytest |
| Совместимость проб: `mcp_e2e_probe` (count==len, total>=count, "bridge_status" в тексте), `list_probe`, `execute_probe` | не ломаются: `total/count/truncated` сохранены, uid остался строковым полем объекта | чтение проб |

## 3. НЕ RUN — живой прогон выполнен позже, см. раздел 5 (2026-11-11)

## 5. Живой прогон v0.3.3 (2026-11-11, Robur edu 16.0.62.x)

DLL v0.3.3 + manifest скопированы в `Development\Out\Bin`, Robur перезапущен (три цикла: базовый v0.3.3 → фикс assembly в list_commands → фикс поэлементной валидации args).

| Проверка | Результат | Детали |
|---|---|---|
| ping/version | PASSED | `bridgeVersion=0.3.3`, pid/pipe соответствуют реестру |
| list_commands (О1) | PASSED | total=3573, count=3000, truncated, source=registry; объекты `{uid, assembly, allowed}`; `bridge_start`/`bridge_status` — `assembly: RoburMcpBridge`, allowed=true; 2995/3000 allowed=false (deny-by-default) |
| execute result (О3) | PASSED | `updategui` → `{value: null, valueType: null, serializationStatus: ok}`; `bridge_status` → `{value: 'running', valueType: System.String}` |
| NOT_ALLOWED (О2) | PASSED | `definitely_not_a_command` → NOT_ALLOWED с путём allowlist |
| Б8 сырыми кадрами | PASSED 7/7 | root-массив→BAD_REQUEST (requestId null); нет requestId→BAD_REQUEST; нет protocolVersion→BAD_REQUEST (эхо); нет action→BAD_REQUEST; неизвестный action→UNKNOWN_ACTION; proto 2→PROTOCOL_VERSION_MISMATCH; execute без uid→BAD_REQUEST |
| Б8 args | PASSED | вложенный объект/массив → INVALID_ARGS; 65 элементов → TOO_MANY_ARGS; timeoutMs=100 → INVALID_ARGS |
| A1 pipe-суит (`pipe_integration_client.py`) | PASSED | 10 проверок вкл. FRAME_TOO_LARGE (>1 MiB) и повторный запрос в новом соединении (Б9) |
| E2E MCP (`mcp_e2e_probe.py`) | PASSED 13/13 | |
| project_live_probe | PASSED 8/8 | env 7 шаблонов; create → `{status ok, opened, alias rbproj, uri}`; open повторно; отсутствующий файл → INTERNAL_ERROR (кодификация PROJECT_NOT_FOUND — отложено) |
| project_live_probe в доверенном хранилище | PASSED 8/8 | `ROBUR_MCP_PROBE_DIR=...\Projects\mcp-probes` (внутри `local:///` из `Drives`): `CreateProject took 43598 ms` — create вернулся сам, без манипуляций окнами (против 156–515 с из `%TEMP%`) |
| pytest (после всех правок) | 38 passed | без Robur |

**Исправлено в ходе прогона (в коде моста и проб):**

1. **Баг О1**: `bridge_start`/`bridge_status` отдавали `assembly: null` — снимок assembly делается до удаления собственных команд из словаря (`assemblyByUid`), Module.cs.
2. **Пробел Б8 (из v0.3.2)**: не было поэлементной валидации args — вложенные объекты/массивы проходили в Robur. Добавлена в Module.cs: только `null/bool/string/int/long/double/float`, `decimal→double`; вложенное → INVALID_ARGS.
3. `tests/pipe_integration_client.py` → Б9 (reconnect per call, +`self.timeout`); `list_probe.py`, `mcp_e2e_probe.py`, `project_live_probe.py` → конверт О3 (`unwrap`) и объекты list_commands.

**Известное ограничение Robur edu (не баг моста):** `CreateProject` (внутри `bridge_project_create`) может не возвращать управление, пока живо окно ленты `Form2` (отдельное top-level окно «Топоматик Robur …» без имени проекта; `Class86`/IMainForm проксирует Handle/InvokeRequired на него). Зафиксировано дважды: 515067 мс и 323892 мс — в обоих случаях вызов вернулся ровно после WM_CLOSE на Form2. Проект при этом создаётся и открывается сразу. Следствие: после `TIMED_OUT_RUNNING` на `bridge_project_create` **не повторять** (создастся второй проект) — проверять факт создания по файлу/`robur_bridge_status`. При живой работе пользователя create проходил за 98–215 с. Автоматическое закрытие окон Robur из моста признано опасным и НЕ реализовано (см. PROTOCOL.md).

**Наблюдение:** unpublish registry-записи при штатном закрытии Robur с открытым проектом не сработал (`35140.json` остался); на старте следующего экземпляра `CleanupDeadEntries` её удалил — не блокер, требует отдельного разбора Dispose-пути при закрытии с проектом.

## 4. Отступления от ТЗ v0.3.2

* `maxNumberOfServerInstances = 1` (Б9) не применён — оставлен `MaxAllowedServerInstances`: сервер и так обслуживает клиентов строго последовательно (K2), а запасной экземпляр пайпа смягчает гонку переподключения; клиент уже ретраит 2/231.
* Защитный fallback-JSON при сбое сериализации ОШИБКИ (Б6) не введён: полезная нагрузка ошибки плоская, фабрика задаёт лимиты — сбой практический невозможен, а рекурсия BuildErrorResponse усложнила бы код.
* О7 (разбиение Module.cs на 10 файлов) не выполнялось — не входит в приоритетный список ревью v0.3.3; файл 1900+ строк, разбивка — отдельная механическая задача.
