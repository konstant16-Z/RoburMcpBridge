# Отчёт 13 — RoburMcpBridge C# v0.3.2

**Дата:** 2026-11-10
**Ветка:** `mcp-research`
**Платформа:** .NET Framework 4.8, `<LangVersion>8.0</LangVersion>`

---

## 1. Что изменено в этой версии

| # | Изменение | Файл | Проверка |
|---|---|---|---|
| 1 | `ProcessClientAsync` дожидается подключения клиента (`IsConnected` + `BeginWaitForConnection`), с защитой от гонки «успел подключиться» | `Module.cs` | живой пайп-тест |
| 2 | `FRAME_TOO_LARGE`: остаток кадра не вычитывается — ответ и закрытие сразу после превышения лимита | `Module.cs` | живой пайп-тест |
| 3 | `WaitForUiReady` ограничивает каждую попытку по времени (`UiReadyAttemptTimeoutMs`), а не только общий таймаут | `Module.cs` | код + сборка |
| 4 | `Stop()`: закрытие активного пайпа, ограниченное ожидание bootstrap-потока (`Join(2000)`), затем снятие записи реестра | `Module.cs` | код + сборка |
| 5 | Версия моста поднята до `0.3.2` (заголовок + `BridgeConfig.BridgeVersion`) | `Module.cs`, `Program.cs` пробника | `version`/`ping` |
| 6 | Контракт ответа: `error.diagnostic`, `product` в реестре, расширенный `ping`/`version` | `Module.cs` | пробник |

## 2. Как проверялось (реальные запуски)

| Проверка | Команда | Результат |
|---|---|---|
| Сборка плагина | `dotnet build mcp_working/plugin-registry/RoburMcpBridge/RoburMcpBridge.csproj -c Debug` | **PASSED** — 0 ошибок, 0 предупреждений |
| Пробник протокола + живой пайп + реестр | `ProtocolProbe.exe Development/Out/Bin/RoburMcpBridge.dll` | **PASSED** — 55/55 |
| Python-клиент (pytest) | `python -m pytest test_bridge_client.py -q` | **PASSED** — 27/27 |
| Python-сервер (pytest) | `python -m pytest test_server.py -q` | **PASSED** — 10/10 |
| Транспорт пайпа из Python (message mode) | `python tests/python/pipe_transport_probe.py` | **PASSED** — 8/8 |
| MCP stdio handshake | `python tests/python/server_stdio_probe.py` | **PASSED** — 8/8 |
| A1 (живой Robur) | `python tests/pipe_integration_client.py` | **NOT_RUN** — Robur не запущен |

Что именно проверяет живой пайп-тест (55 проверок суммарно с протоколом):

- сообщение 100 КБ собирается из нескольких `ReadAsync` по `IsMessageComplete` и парсится;
- два запроса подряд в одном соединении дают два независимых ответа;
- в ответе нет `\n`;
- кадр > 1 МБ → `FRAME_TOO_LARGE` и закрытие соединения;
- сессия `ProcessClientAsync` завершается без faulted-исключений при отмене.

Реестр (E1–E5): путь `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\instances\<pid>.json`,
набор полей, `pipeName` c PID и `.v1`, ISO-8601 UTC `processStartTimeUtc`,
`CleanupDeadEntries` не удаляет живой экземпляр, удаляет мёртвый PID,
переименовывает повреждённый JSON в `.corrupt.*`, `UnpublishEntry` удаляет файл.

## 3. Что не сделано

- **A1 не выполнен**: нужен запущенный Robur с `RoburMcpBridge.plugin`.
  Чек-лист — раздел 3 отчёта `10_V031_VERIFICATION.md`.
- Исключение `Exception0` по-прежнему распознаётся по имени типа, а не по типу:
  ссылки на `Topomatic.*` в плагине есть, но приведение к конкретному типу
  не делается сознательно (не тянуть лишние зависимости в UI-поток).

## 4. Изменённые файлы

- `mcp_working/plugin-registry/RoburMcpBridge/Module.cs`
- `mcp_working/plugin-registry/RoburMcpBridge/tests/csharp/probe/Program.cs`
