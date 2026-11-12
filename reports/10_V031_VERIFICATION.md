# Отчёт 10 — Повторная проверка v0.3.1 и закрытие дефектов

**Дата:** 2026-11-10
**Ветка:** `mcp-research`
**Среда:** Windows, .NET SDK 10.0.403, целевой фреймворк плагина — .NET Framework 4.8

---

## 1. Что проверялось и чем

| Проверка | Команда | Результат |
|---|---|---|
| Сборка плагина | `dotnet build mcp_working/plugin-registry/RoburMcpBridge/RoburMcpBridge.csproj -c Debug` | **PASSED** — 0 ошибок, 0 предупреждений |
| Протокол без Robur | `ProtocolProbe.exe Development\Out\Bin\RoburMcpBridge.dll` | **PASSED** — 30/30 |
| Интеграция A1 (живой Robur) | `python tests\pipe_integration_client.py` | **NOT_RUN** — живых экземпляров нет (exit 2) |

`tests\csharp\probe` — новый консольный пробник: грузит собранную `RoburMcpBridge.dll`,
вызывает приватные `BridgeServer.HandleRequest`/`SanitizeResult` по рефлексии.
Он ничего не мокает в Robur, поэтому проверяет ровно тот код, который попадёт в плагин.

---

## 2. Состояние дефектов после патча

### Критические

| # | Дефект | Статус | Чем подтверждено |
|---|---|---|---|
| K1 | line-based framing (`ReadLineAsync`) | **PASSED** | grep пуст; чтение копит сообщение до `pipe.IsMessageComplete` |
| K2 | `_activePipe = null` до конца сессии | **PASSED** | grep `_ = ProcessClientAsync` пуст; `await ProcessClientAsync(...)` + сброс в `finally` |
| K3 | дубль `RoburMcpBridge` в пути реестра | **PASSED** | единая `GetRegistryDir()` → `...\Topomatic\RoburMcpBridge\instances` |
| K4 | Deny ACE (WorldSid/NetworkSid) | **PASSED** | grep `WellKnownSidType` пуст, остался только `Allow` для текущего SID |
| — | `list_commands` возвращал `t.Key` (сборку) | **PASSED** | `list.Add(t.Value)` (UID) |
| — | реестр публиковался до создания пайпа (Запрет №22) | **PASSED** | `PublishEntry()` вызывается после `new NamedPipeServerStream(...)` |

### Высокие

| # | Дефект | Статус | Чем подтверждено |
|---|---|---|---|
| H1 | `CleanupDeadEntries` удаляла записи по любому исключению | **PASSED** | парсится JSON, сверяется `pid` + `processStartTimeUtc` (допуск 2 c), AccessDenied (5) сохраняет запись, битый JSON → `.corrupt.<ticks>` |
| H2 | `TIMED_OUT_NOT_STARTED` недостижим | **PASSED** | флаг `started` внутри делегата; маппинг `QUEUED → TIMED_OUT_NOT_STARTED`, `RUNNING → TIMED_OUT_RUNNING` |
| H3 | `FRAME_TOO_LARGE` не реализован | **PASSED (код)** | при превышении `MaxMessageBytes` дочитывает кадр, отдаёт `FRAME_TOO_LARGE` и закрывает соединение |
| H4 | `Exception0.Message` (stack trace) при `diagnostic=false` | **PASSED** | ветки классификации используют `safeMessage`; probe: «нет stack trace», «короткое сообщение» |

### Средние

| # | Дефект | Статус | Чем подтверждено |
|---|---|---|---|
| M1 | `args` обязателен | **PASSED** | отсутствие/`null` = `[]`; probe: «не даёт INVALID_ARGS» |
| M1b | `JavaScriptSerializer` отдаёт массив как `object[]`, а код ждал `ArrayList` | **PASSED** | принимаются `ArrayList` и `Array`; probe: «JSON-массив args принимается» |
| M2 | V1-fallback `method`/`command` | **PASSED** | grep пуст; probe: оба дают `UNKNOWN_ACTION`/`INVALID_REQUEST` |
| M3 | нет try/catch в `ProcessClientAsync` | **PASSED** | общий catch + лог; `HandleRequest` обёрнут отдельно |
| M4 | молчаливый fallback `StartTime` | **PASSED** | fallback остался аварийным, но пишется в лог |
| M5 | `else → CLIENT_DISCONNECTED` как catch-all | **PASSED** | `else → INTERNAL_ERROR`; перечисление сохранено для спецификации |
| — | Sanitize без `DateTime`/`Guid`/enum | **PASSED** | probe: ISO-8601, D-формат, имя enum |
| — | бюджет элементов был на коллекцию, а не на ответ | **PASSED** | глобальный счётчик; probe: «[Truncated]» |
| — | `visited` не снимался → ложные «циклы» на общих ссылках | **PASSED** | обход по текущей ветке (`Active` + `finally`) |

### Конфигурация

| Пункт | Статус |
|---|---|
| `<LangVersion>8.0</LangVersion>` | **PASSED** (было `latest`) |
| `.plugin`: `broadcasts` + `actions` + `menubars`, без `dynamics`/`project_created` | **PASSED** (`assembly_loaded`, `projectopened` → `bridge_start`) |
| UTF-8 без BOM в `Module.cs` | **PASSED** (первые байты `47 47 32`) |
| `tests/**` исключены из сборки плагина | **PASSED** (иначе пробник попадал в DLL) |

---

## 3. Что осталось непроверенным (честно)

**A1 не выполнен.** Без запущенного Robur нельзя проверить: создание пайпа, запись
`<pid>.json`, реальный `execute` через `Plugins.Execute`, снятие записи при закрытии.
Все утверждения выше — про статику кода и протокол, а не про живую интеграцию.

Чек-лист A1 (после `dotnet build` и копирования `.plugin` в каталог Robur):

1. Запустить Robur, открыть проект → в `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\instances`
   появляется `<pid>.json` с `pipeName` = `Topomatic.RoburMcpBridge.<pid>.v1`.
2. `python mcp_working/plugin-registry/RoburMcpBridge/tests/pipe_integration_client.py`
   → ожидается `A1 pipe-проверки PASSED` (ping, version, второй запрос, list_commands,
   INVALID_ARGS, bridge_status, FRAME_TOO_LARGE).
3. Закрыть Robur → `<pid>.json` исчезает, в `...\RoburMcpBridge\bridge.log` нет `ERROR`.

Известные ограничения, не блокирующие A1:
- `ClientWaitState.CLIENT_DISCONNECTED` и `COMPLETED_AFTER_TIMEOUT` остаются в перечислении,
  но ответ с ними не отдаётся (при разрыве соединения ответ отправлять некуда).
- Обнаружение пайпа в Python-сервере (`robur_mcp_server.py`) всё ещё старое: жёсткое имя
  `RoburMcpBridgePipe` и `\n`. Это следующий шаг (Stage C), к A1 не относится.

---

## 4. Изменённые файлы

- `mcp_working/plugin-registry/RoburMcpBridge/Module.cs`
- `mcp_working/plugin-registry/RoburMcpBridge/RoburMcpBridge.csproj`
- `mcp_working/plugin-registry/RoburMcpBridge/RoburMcpBridge.plugin`
- `mcp_working/plugin-registry/RoburMcpBridge/tests/pipe_integration_client.py`
- `mcp_working/plugin-registry/RoburMcpBridge/tests/csharp/probe/ProtocolProbe.csproj` (новый)
- `mcp_working/plugin-registry/RoburMcpBridge/tests/csharp/probe/Program.cs` (новый)
- удалён `mcp_working/plugin-registry/RoburMcpBridge/v0.3/Module_v03.cs` (слит в `Module.cs`)
