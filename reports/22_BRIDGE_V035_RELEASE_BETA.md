# Отчёт 22 — RoburMcpBridge v0.3.5: release-beta по сводному документу (ТЗ_035.md, раздел 7)

**Дата:** 2026-11-11
**Объект:** `Module.cs` (v0.3.4 → v0.3.5), `INSTALL.md`, `tests/csharp/uidispatcher/` (новый), `ТЗ_035.md`
**Основание:** перечень пользователя (пункты 1–8), строгий порядок раздела 7 сводного документа
**Ограничение объёма:** PROTOCOL.md и остальной код не менялись (прямое указание)

## 1. Матрица: пункт → код (строка) → тест → статус

| Пункт | Код | Тест | Статус |
|---|---|---|---|
| 1. select_smdx_value + diagnostic → фактический Message | — | живой execute (§2) | **PASSED** |
| 2. Классификатор `StartsWith("Plugin executing exception:")` | Module.cs:1332 | живой: `select_smdx_value` → `PLUGIN_EXECUTION_FAILED` (§2) | **PASSED** |
| 3. U1-a/b/c на UiDispatcher с fake ISynchronizeInvoke | tests/csharp/uidispatcher/Program.cs | 3 теста, 6 assert — ALL PASSED, EXIT 0 (§3) | **PASSED** |
| 4. list_commands: лимит 20000 **и** allowed=true первыми | Module.cs:32 (лимит), 1030–1039 (порядок) | живой: total=3573, count=3573, truncated=False, 279 276 байт, allowed=true в позициях 1–5 (§4) | **PASSED** |
| 5. NOT_ALLOWED — «command not in allowlist», без пути | Module.cs:1109 | живой, полный кадр (§5) | **PASSED** |
| 6. CreateProject — доверенность пути | Module.cs:1998–2026 | живой: %TEMP% → reject 0.1 с; DefaultProjectDirectory → ok (§6) | **PASSED** |
| 7. INSTALL.md — окно stale-cache + уточнение про заглушку | INSTALL.md «Кэш плагинов Robur» | текст добавлен (§7) | **PASSED** |
| 8. Сводный документ — строки про имя кэша и загрузку без кэша | ТЗ_035.md §1, строки 15–16 | строки исправлены по декомпиляции (§8) | **PASSED** |

Регрессия: **pytest 38 passed** (`python -m pytest test_server.py test_bridge_client.py -q` → `38 passed, 1 warning in 4.20s`); сборка `msbuild -t:Rebuild` — 0 ошибок; `ping` → pid 36584, `bridgeVersion 0.3.5`.

## 2. select_smdx_value: фактический Message + классификатор

**Шаги 1–3 (п.1).** `select_smdx_value` добавлен в `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\allowlist.txt`; execute без args с `diagnostic: true`. **Ответ на вопрос протокола: да — `Message` начинается с `Plugin executing exception:`; да — содержит `Inner exception:`.** (Обфусцированный префикс в кадре — это `ex.ToString()`: имя типа + «: » + Message; `StartsWith` проверяет именно `Message`.)

**Полный кадр (без обрезки), Robur edu pid 36584, v0.3.5:**

```json
{"protocolVersion":1,"requestId":"5e6581a1b6d045ab88317f4e94301d78","status":"error","error":{"code":"PLUGIN_EXECUTION_FAILED","type":"PluginExecutionFailed","message":"\r\n\r\n\r\n\r\n: Plugin executing exception:\r\nuid: select_smdx_value\r\nInner exception:\r\nSystem.ArgumentException: Значение не попадает в ожидаемый диапазон.\r\n   в Topomatic.ApplicationPlatform.Plugins.PluginInitializator.\r\n\r\n.Execute(Object[] )\r\n   в \r\n\r\n\r\n\r\n\r\n\r\n\r\n\r\n.Execute(Object[] )\r\n   в \r\n\r\n\r\n\r\n\r\n.Execute(String , Object[] )\r\n\r\n   в \r\n\r\n\r\n\r\n\r\n.Execute(String , Object[] )\r\n   в RoburMcpBridge.BridgeServer.<>c__DisplayClass16_0.<HandleRequest>b__1()\r\n   в RoburMcpBridge.UiDispatcher.<>c__DisplayClass6_0.<Post>b__0()\r\n--- Конец трассировка стека из предыдущего расположения, где возникло исключение ---\r\n   в System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw()\r\n   в RoburMcpBridge.UiDispatcher.Post(ISynchronizeInvoke sync, Action action, Int32 timeoutMs, CancellationToken token)\r\n   в RoburMcpBridge.UiDispatcher.Post(Action action, Int32 timeoutMs, CancellationToken token)\r\n   в RoburMcpBridge.BridgeServer.HandleRequest(String jsonLine, CancellationToken token) [diagnostic: true]","diagnostic":true},"result":null,"executionState":"FAILED"}
```

Примечание: в терминале вместо «\r\n\r\n\r\n\r\n: » видны нечитаемые символы — обфусцированное имя типа из `ToString()`; в JSON-кадре выше они заменены на видимые escape'ы. Содержательно: `Plugin executing exception:` → `uid: select_smdx_value` → `Inner exception:` → `System.ArgumentException: Значение не попадает в ожидаемый диапазон.` + stack trace.

**Шаг 4 (п.2) — код классификатора до/после:**

Было (v0.3.4, Module.cs):
```csharp
else if (exType == "Exception0")   // ← имя типа в runtime обфусцировано — ветка мертвая
{
    code = "PLUGIN_EXECUTION_FAILED";
    type = "PluginExecutionFailed";
}
```

Стало (v0.3.5, Module.cs:1329–1337, позиция: после MessageException → OperationCanceledException → FileNotFoundException → ArgumentException "not found"; до TimeoutException → BridgeUnavailableException):
```csharp
// Exception0 в runtime обфусцирован — имя типа нечитаемо (не "Exception0").
// Классификация по строковой константе сообщения (подтверждена live:
// "Plugin executing exception:\nuid: <uid>\nInner exception: ...")
else if (exMsg.StartsWith("Plugin executing exception:", StringComparison.Ordinal))
{
    code = "PLUGIN_EXECUTION_FAILED";
    type = "PluginExecutionFailed";
}
```

**Шаг 6:** проверка `exType == "Exception0"` удалена — в коде `Exception0` больше не встречается (grep по `Exception0` → только комментарии о том, что имя типа нечитаемо). `Contains("Locked")/Contains("Rejected")` не возвращались и не добавлены.

**Шаг 5 — живой ответ после правки:** см. полный кадр выше — `code: PLUGIN_EXECUTION_FAILED`, `type: PluginExecutionFailed`, `executionState: FAILED`. Критерий PASSED.

**Не сделано (отдельный пункт «если успеешь», сознательно отложено):** извлечение исходного типа из строки после `Inner exception:` и отдача `error.data.causeType` — это расширение схемы ответа (error.data), т.е. изменение протокола, прямо запрещённое в этой итерации («Не меняй протокол и остальной код»). Вынесено в v0.3.6. Извлечение тривиально (первая строка после `Inner exception:` до первого `:`), но требует правки `BuildErrorResponse` и клиентского `_parse`.

## 3. U1-a/b/c — юнит-тесты UiDispatcher

**Сверка сигнатуры с Module.cs (реальный API):** `public static UiDispatchStatus Post(ISynchronizeInvoke sync, Action action, int timeoutMs, CancellationToken token)` (Module.cs:225) и короткая перегрузка `Post(Action, int, CancellationToken)`. В тестах используется 4-арг с именованным `timeoutMs` (в примере документа параметр назывался `timeout` — придуман, фактический — `timeoutMs`).

**Fake ISynchronizeInvoke** (tests/csharp/uidispatcher/Program.cs): `QueuedSynchronizeInvoke` — `InvokeRequired=true`, делегат сохраняется в очередь, исполняется только по `DispatchPending()`; `ThreadedSynchronizeInvoke` — делегат исполняется на фоновом потоке (имитация «UI уже взял в работу»); `ImmediateSynchronizeInvoke` — исполняет синхронно в `BeginInvoke`.

- **U1-a** (очередь задержана): `Post(sync, inc, timeoutMs: 0)` → `TIMED_OUT_NOT_STARTED`; `DispatchPending()` → `executions == 0` (поздний делегат видит `Completed != Pending` → return).
- **U1-b** (делегат начал и блокируется): делегат на фоне ставит `started`, блокируется на `release`; `Post(..., timeoutMs: 1000)` → `TIMED_OUT_RUNNING` (захват уже сделан делегатом); `release.Set()` → ровно одно завершение, `executions == 1` (ожидающий action не выполнял).
- **U1-c** (успех): `ImmediateSynchronizeInvoke` → `COMPLETED`, `executions == 1`.

**Вывод (команда + вывод):** `UiDispatcherTests.exe` (msbuild 0 ошибок):

```
=== UiDispatcher U1 Tests ===

U1-a: TimedOutQueuedDelegate_IsSkippedWhenEventuallyDispatched
Test: TimedOutQueuedDelegate_IsSkippedWhenEventuallyDispatched
  [PASS] Status = TIMED_OUT_NOT_STARTED
  [PASS] Late delegate skipped (executions == 0)

U1-b: DelegateStartedThenTimeout_IsTimedOutRunning_AndCompletesExactlyOnce
  [PASS] Status = TIMED_OUT_RUNNING
  [PASS] Exactly one completion (executions == 1)

U1-c: SuccessfulDispatch_ExecutesDelegate
Test: SuccessfulDispatch_ExecutesDelegate
  [PASS] Status = COMPLETED
  [PASS] Delegate executed (executions == 1)

=== Results: ALL PASSED ===
EXIT: 0
```

Тест-раннер — самодостаточный exe (NUnitLite-runner через vstest/nunit3-console на этой машине не запускается: `Unknown framework version 10.0` в nunit3-console 3.15.2). Для UiDispatcher/UiDispatchStatus модификаторы доступа изменены `internal → public` (единственное изменение доступности; тело не менялось).

## 4. list_commands — лимит 20000 + allowed=true первыми

Код: `MaxListedCommands = 20000` (Module.cs:32); порядок — собственные `bridge_start`/`bridge_status`, затем allowed=true по алфавиту, затем остальные по алфавиту (Module.cs:1030–1039).

**Живой тест (Robur edu 36584, v0.3.5, команда — сырой кадр list_commands через PipeBridgeClient):**

```
=== ping ===
pid: 36584 | bridgeVersion: 0.3.5

=== list_commands (п.4) ===
total: 3573 | count: 3573 | truncated: False | size: 279276 bytes
first 20: ['bridge_start', 'bridge_status', 'bridge_env', 'bridge_project_create', 'bridge_project_open', '3dexp_dlg', '3dface', '3dimp_dlg', '3dimp_dlg_filter', '3dimp_file', '3dimp_ifc', 'GetSurfaceProfileExample', 'InternalAddLine', 'InternalAddLineExample', 'InternalAddNodes', 'InternalAddNodesExample', 'InternalFillNodeConstructionExample', 'InternalGetNodeCache', 'InternalGetNodeConstructionTemplateFromFile', 'InternalUpdateNodeConstructionExample']
allowed=true: ['bridge_start', 'bridge_status', 'bridge_env', 'bridge_project_create', 'bridge_project_open']
```

Критерий: **все 3573 доступны** (truncated=False), **allowed=true в первых N** (позиции 1–5), размер 279 276 байт ≪ 1 МиБ кадра и лимита сериализатора. PASSED.

**Открытие (зафиксировано, не чинилось в этой итерации — вне перечня):** `GetTasks("functions")` возвращает команды только плагинов (115 сборок); встроенные [cmd] хоста Robur.exe (Class139: `updategui`, `clearcache`, `select_smdx_value`, …) в list_commands НЕ попадают, но исполняются через execute. Отсутствие uid в list_commands ≠ COMMAND_NOT_FOUND при execute. Задокументировать в PROTOCOL.md в следующей итерации (сейчас протокол не трогаем).

## 5. NOT_ALLOWED — полный ответ

Код (Module.cs:1109): сообщение `"command not in allowlist"` — путь allowlist и имя пользователя больше не раскрываются.

**Живой тест (сырой кадр):**

```json
{"protocolVersion":1,"requestId":"b32a1b23a25d489d901fe19d7bf12cf2","status":"error","error":{"code":"NOT_ALLOWED","type":"NotAllowed","message":"command not in allowlist","diagnostic":true},"result":null,"executionState":null}
```

Запрос: `execute uid=definitely_not_allowed_xyz args=[] diagnostic=true`. Критерий PASSED.

## 6. CreateProject — доверенность пути

Код (Module.cs:1998–2026, до создания каталогов — reject без побочных эффектов): преобразование папки тем же кодом, что `ProjectArgs.ToLocalUri` (→ `local:///`); если преобразование не дало `local://` → `PROJECT_NOT_TRUSTED`; затем `Topomatic.ApplicationPlatform.Core.FileManager.HasDrive(new URI(locationUri))` — префикс-сверка с зарегистрированными хранилищами через **API Robur** (ключ реестра Drives не хардкодится; FileManager.list_0 наполняется из Drives). Неподходящий путь → структурированная ошибка `PROJECT_NOT_TRUSTED` с понятным сообщением.

**Живой тест 1 — %TEMP% (ожидание reject, без ожидания hanging):** запрос `bridge_project_create args=['mcp-untrusted-v035', '%TEMP%\robur-mcp-project\mcp-untrusted-v035']`:

```json
{"protocolVersion":1,"requestId":"ec2eda6190cb4b78b57c03a3eb1e1197","status":"error","error":{"code":"PROJECT_NOT_TRUSTED","type":"CommandError","message":"project folder is outside trusted storages: C:\\Users\\zkons\\AppData\\Local\\Temp\\robur-mcp-project\\mcp-untrusted-v035 — use the default project directory or add the folder as a storage (Сервис → Настройка → Файлы)","diagnostic":false},"result":null,"executionState":"COMPLETED"}

elapsed: 0.1 s
dir created? False
```

Было: 156–515 с зависания (до WM_CLOSE окна ленты). Стало: **0.1 с**, каталог не создан.

**Живой тест 2 — DefaultProjectDirectory (folder пустой):**

```json
{"protocolVersion":1,"requestId":"1c08d3a1389a4a23a2b016a3e2376f9a","status":"ok","error":null,"result":{"value":{"status":"ok","opened":true,"alias":"rbproj","uri":"local:///C:/Users/zkons/OneDrive/Документы/Топоматик Robur (Учебная версия)/Projects/mcp-smoke-v035.rbprojx"},"valueType":"System.Collections.Generic.Dictionary`2[...]","serializationStatus":"ok"},"executionState":"COMPLETED"}

elapsed: 113.7 s
```

Критерий PASSED: %TEMP% → reject; DefaultProjectDirectory → успех, вернулся сам (113.7 с — в документированном диапазоне 44–215 с; базовые 44 с — при закрытом окне ленты). Тестовый проект `mcp-smoke-v035` остался в доверенном хранилище (Robur с ним открыт — удаление после закрытия).

## 7. INSTALL.md — diff изменённых секций

Раздел «Кэш плагинов Robur (главная ловушка)», после абзаца про `clearcache`/`DeleteLoop` (п.7 — окно stale-cache, текст из §3.1 документа):

> **Окно stale-cache (остаточный риск):** при аварийном завершении Robur во время очистки кэша или при невозможности удалить файл (блокировка антивирусом/сторонним процессом) устаревший `RoburMcpBridge.*.json` может сохраниться: Robur зарегистрирует команды из старого кэша вместо актуального Initialize, и мост не загрузится. Если мост не поднимает Pipe — проверьте наличие и дату кэша `RoburMcpBridge.*.json` в каталоге `assemblies\`; при необходимости удалите только кэш моста и перезапустите Robur.
>
> Уточнение: опасен только кэш с **другим набором команд** (отчёт 14). Если набор uid'ов тот же, `projectopened` запустит мост **через заглушку** (Class280: команды из кэша регистрируются как ленивые, DLL грузится при первом `Invoke`), даже если `DeleteLoop` не успел удалить кэш. Имя файла кэша — `<Сборка>.<версия платформы>.json` (версия хоста, одна для всех плагинов) и не меняется при обновлении DLL моста.

## 8. Сводный документ (ТЗ_035.md §1) — исправленные факты

**Строка про имя кэша.** Было: `Кэш = <AssemblyName>.<AssemblyVersion>.json` / «Версия не помогает при апгрейде без смены AssemblyVersion». Стало (декомпиляция `Class273.cs:1370–1375` + `Class232.cs:168,389`): версия в имени файла — **версия платформы** (`typeof(Class232).Assembly.GetName().Version` = 16.0.62.12, одна для всех плагинов; наблюдение: `tables.16.0.62.12.json`, `tool_bridge.controller.16.0.62.12.json`, `RoburMcpBridge.16.0.62.12.json`), может переопределяться из конфига (Class232.cs:389). Следствие усилено: имя файла кэша **вообще не зависит** от версии плагина.

**Строка про загрузку без кэша.** Было: `assemblies → cache read, не load` / «Eager load без кэша не работает». Стало (декомпиляция `Class273.cs:1358–1460`): кэш есть → uid'ы из кэша как ленивые заглушки Class280, DLL не грузится до первого Invoke; кэша нет → **реальная загрузка** сборки через `Execute(loader)`. Следствие: стейл-кэш с тем же набором команд не мешает (`projectopened` → `Execute("bridge_start")` по заглушке → DLL грузится → мост стартует); опасен только кэш с другим набором uid'ов (отчёт 14).

## 9. Не тестировалось / известные ограничения

- **Robur (production), Robur-Rail — BLOCKED (лицензия только edu).** Код вариант-агностичен; при проблемах — `ROBUR_MCP_TRACE=1` + bridge.log.
- Форма U1-b с параллельным гонщиком (делегат и таймаут захватывают box одновременно) не покрыта — покрыты три дискретных сценария a/b/c; гонка закрыта атомарным CompareExchange (кто первый).
- `error.data.causeType` — отложено в v0.3.6 (см. §2).
- Скоуп list_commands (только команды плагинов, host-[cmd] не перечисляются) — зафиксировано в §4, документирование в PROTOCOL.md — следующая итерация (протокол не менялся по указанию).
- Свежая установка на чистой VM — не выполнялась (v0.3.6/перед production).
- Allowlist: в него добавлен `select_smdx_value` (нужен для контрольного теста классификатора; живой прогон его выполнял).
- Тестовый проект `mcp-smoke-v035` создан в доверенном хранилище; Robur (pid 36584) оставлен запущенным с открытым проектом.

## 10. Регрессия и артефакты

| Проверка | Результат |
|---|---|
| msbuild `-t:Rebuild` | Сборка успешно завершена, 0 ошибок |
| pytest (test_server + test_bridge_client) | **38 passed**, 1 warning, 4.20s |
| U1-a/b/c (UiDispatcherTests.exe) | **ALL PASSED**, EXIT 0 |
| Живой Robur edu 16.0.62.x (pid 36584) | ping 0.3.5; list 3573/3573; NOT_ALLOWED; select_smdx_value → PLUGIN_EXECUTION_FAILED; create %TEMP% → PROJECT_NOT_TRUSTED 0.1 с; create default → ok 113.7 с |
