# Отчёт 12 — Живые проверки пайпа и реестра (v0.3.1)

**Дата:** 2026-11-10
**Ветка:** `mcp-research`
**Основание:** чек-лист ревизии 6 (C#) — пункты K1/H3, E1–E5, а также запрос «Проверяй ещё раз».
**Статус:** PASSED (кроме A1 — он требует запуска Robur, NOT_RUN).

---

## 1. Что было найдено при реальном запуске

Проверки писались не как «прочитать код глазами», а как исполняемый пробник:
`tests/csharp/probe` грузит собранную `RoburMcpBridge.dll`, вызывает приватные
`BridgeServer.ProcessClientAsync` / `HandleRequest` / `SanitizeResult` / `RegistryManager.*`
через рефлексию и работает с настоящим named pipe в режиме `Message`.

Первый прогон дал 4 падения и вскрыл реальный дефект:

**K1-остаток: `ProcessClientAsync` не дожидался подключения клиента.**
Метод начинал `Read` сразу. Если клиент подключался позже (а в автономном вызове —
всегда), чтение падало с `InvalidOperationException`, сессия молча завершалась,
клиент получал таймаут. В `ServerLoopAsync` дефект был замаскирован тем, что
`WaitForConnectionAsync` вызывается снаружи.

Исправление в `Module.cs`:

```csharp
if (!pipe.IsConnected)
{
    try
    {
        await Task.Factory.FromAsync(
            pipe.BeginWaitForConnection,
            pipe.EndWaitForConnection,
            null).ConfigureAwait(false);
    }
    catch (InvalidOperationException)
    {
        // Клиент успел подключиться между проверкой и ожиданием.
        if (!pipe.IsConnected) throw;
    }
}
```

Отдельно: сам пробник сначала падал на `IsMessageComplete` — свойство требует
`client.ReadMode = PipeTransmissionMode.Message`. Это ограничение клиента, не сервера;
в пробнике режим выставляется после `Connect`.

---

## 2. Результаты прогонов (реальные, не по коду)

| Проверка | Команда | Результат |
|---|---|---|
| Сборка плагина | `dotnet build mcp_working/plugin-registry/RoburMcpBridge/RoburMcpBridge.csproj -c Debug` | **PASSED** — 0 ошибок, 0 предупреждений, .NET Framework 4.8 |
| Протокол + живой пайп + реестр | `ProtocolProbe.exe <...>\Development\Out\Bin\RoburMcpBridge.dll` | **PASSED — 55 / 55**, exit 0 |
| Python-клиент (unit) | `python -m pytest test_bridge_client.py -q` | **PASSED — 27 / 27** |
| MCP-сервер (unit) | `python -m pytest test_server.py -q` | **PASSED — 10 / 10** |
| Транспорт pipе (message mode, OVERLAPPED) | `python tests/python/pipe_transport_probe.py` | **PASSED — 8 / 8** |
| STDIO-handshake MCP | `python tests/python/server_stdio_probe.py` | **PASSED — 8 / 8** |
| A1 в живом Robur | требуется запуск Robur | **NOT_RUN** |

### Что покрывают 55 проверки пробника

**Протокол (`HandleRequest`)** — 36 проверок: `ping` (status/requestId/pong/pid/bridgeVersion/
capabilities), `version`, `INVALID_JSON`, `PROTOCOL_VERSION_MISMATCH`, нецелый
`protocolVersion`, `UNKNOWN_ACTION`, отсутствие V1-fallback (`method`/`command`),
`INVALID_REQUEST` без `uid`, `args` не массив, 65 args → `TOO_MANY_ARGS`, отсутствие
`args` не даёт `INVALID_ARGS` (M1), JSON-массив `args` принимается, `diagnostic=false`
не содержит stack trace и помечен `error.diagnostic=false`, `diagnostic=true` помечен,
плюс 10 проверок `SanitizeResult` (DateTime, Guid, enum, NaN, byte[], цикл, глубина,
усечение массива/строки, неизвестный тип).

**Живой пайп (`ProcessClientAsync`, message mode)** — 9 проверок:

- сообщение 100 КБ (2 чтения по 64 КБ) собирается целиком по `IsMessageComplete`;
- два запроса подряд в одном соединении дают два независимых ответа;
- в ответе нет `\n` (framing по границе сообщения);
- сообщение > 1 МБ → `FRAME_TOO_LARGE`, соединение закрывается;
- после `FRAME_TOO_LARGE` сервер больше не читает (клиент видит EOF);
- сессия завершается без faulted-состояния.

**Реестр (`RegistryManager`)** — 10 проверок: путь
`%LOCALAPPDATA%\Topomatic\RoburMcpBridge\instances` (без дубля), имя `<pid>.json`,
обязательные поля, `pipeName` содержит pid и оканчивается `.v1`, ISO-8601 UTC,
`CleanupDeadEntries` не удаляет живой экземпляр, `UnpublishEntry` удаляет файл,
запись с мёртвым pid удаляется, повреждённый JSON переименовывается в `.corrupt.*`.

---

## 3. Что остаётся непроверенным

- **A1** (живой Robur): проект → broadcasts → `bridge_start` → `Initialize` →
  `WaitForUiReady` → pipe → `<pid>.json` → `ping` → чистое закрытие. Требует запуска Robur.
- `list_commands`/`execute` через `ApplicationHost.Current.Plugins` вне Robur недоступны:
  в автономном прогоне они дают `BRIDGE_UNAVAILABLE` (это и проверяется), реальный
  список UID подтверждается только в A1.
- `ClientWaitState.CLIENT_DISCONNECTED` / `COMPLETED_AFTER_TIMEOUT` не наблюдаются
  снаружи: при разрыве клиент не получает ответ (это корректно), проверяется только
  отсутствие падения сервера.

---

## 4. Изменённые файлы

- `mcp_working/plugin-registry/RoburMcpBridge/Module.cs` — ожидание подключения в
  `ProcessClientAsync` + защита от гонки `InvalidOperationException`.
- `mcp_working/plugin-registry/RoburMcpBridge/tests/csharp/probe/Program.cs` — живые
  проверки пайпа и реестра, `ReadMode = Message`.
- `mcp_working/reports/12_LIVE_PIPE_AND_REGISTRY_VERIFICATION.md` — этот отчёт.
