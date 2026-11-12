# Отчёт 11 — Интеграция новой Python-части (MCP-сервер по ТЗ) и сверка контракта с C#

**Дата:** 2026-11-10
**Ветка:** `mcp-research`
**Среда:** Windows, Python 3.10.6, mcp 2.0.0, pytest 9.2.0, psutil 7.2.2, pywin32; .NET SDK 10.0.403, плагин — net48

---

## 1. Что пришло от пользователя

В `mcp_working/plugin-registry/RoburMcpBridge/` вместо старых `robur_mcp_server.py` и `mcp_client.py`
положены четыре файла (`files.zip`): `bridge_client.py`, `server.py`, `test_bridge_client.py`,
`test_server.py`. Внутри — MCP Python SDK v2, message-based Pipe без `\n`, discovery через реестр
`%LOCALAPPDATA%\Topomatic\RoburMcpBridge\instances`.

## 2. Что пришлось поправить в раскладке (иначе не запускается)

`server.py` использует относительный импорт (`from .bridge_client import ...`), а тесты —
`from robur_mcp.bridge_client import ...`. Плоские файлы в каталоге этому не удовлетворяют:
`python server.py` падает на relative import, `python -m robur_mcp.server` — нет пакета.

Сделано:
- `robur_mcp/` — пакет: `bridge_client.py`, `server.py`, `__init__.py`, `__main__.py`
  (`python -m robur_mcp.server`, `python -m robur_mcp`);
- тесты остались рядом и запускаются из каталога `RoburMcpBridge`.

## 3. Что реально запускалось

| Проверка | Команда | Результат |
|---|---|---|
| Тесты клиента | `python -m pytest test_bridge_client.py -q` | **PASSED 27** |
| Тесты MCP-слоя | `python -m pytest test_server.py -q` | **PASSED 10** |
| Транспорт на живом пайпе | `python tests/python/pipe_transport_probe.py` | **PASSED 8** |
| MCP-сервер как процесс (stdio) | `python tests/python/server_stdio_probe.py` | **PASSED 8** |
| Сборка C# | `dotnet build ...RoburMcpBridge.csproj -c Debug` | **PASSED** 0/0 |
| Протокол C# без Robur | `ProtocolProbe.exe ...\RoburMcpBridge.dll` | **PASSED 36** |

Новые пробники (написаны в этом заходе, лежат в репозитории):

- `tests/python/pipe_transport_probe.py` — поднимает **настоящий** Named Pipe
  `PIPE_TYPE_MESSAGE | PIPE_READMODE_MESSAGE` и гоняет через него новый `PipeBridgeClient`:
  `CreateFile` с `FILE_FLAG_OVERLAPPED`, `SetNamedPipeHandleState`, `ReadFile`/`WriteFile` с
  `OVERLAPPED`, ответ без `\n`, ожидание появления пайпа. Это ровно те W1–W4, что в шапке
  клиента помечены как UNVERIFIED.
- `tests/python/server_stdio_probe.py` — запускает `python -m robur_mcp.server` и говорит с ним
  по stdio: `initialize` → `notifications/initialized` → `tools/list` → `tools/call`.
  Проверено: сервер стартует, отдаёт `robur-mcp`, ровно 3 инструмента, а без Robur
  `robur_bridge_status` возвращает `isError` с текстом «The Robur bridge is not available».

## 4. Сверка контракта C# ↔ новый Python-клиент

Что уже совпадало (проверено чтением обоих файлов и пробниками):

| Пункт | Совпадение |
|---|---|
| Framing | message, без `\n`, граница — сообщение пайпа |
| Имя пайпа | `Topomatic.RoburMcpBridge.<pid>.v1` |
| Реестр | `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\instances\<pid>.json`, атомарная запись |
| `processStartTimeUtc` | формат «o» (7 знаков + Z) разбирается `_parse_utc` |
| `protocolVersion` | 1 |
| `requestId` | эхо; `null` допустим только для `INVALID_JSON`/`FRAME_TOO_LARGE` |
| `args` | необязателен (после M1), плоские значения |
| `executionState` | `TIMED_OUT_NOT_STARTED` / `TIMED_OUT_RUNNING` / `COMPLETED` / `FAILED` |
| Коды | `COMMAND_NOT_FOUND`, `COMMAND_TIMEOUT`, `BRIDGE_UNAVAILABLE`, `FRAME_TOO_LARGE` |

Что пришлось дописать в C# (иначе ТЗ-схема ответа/реестра не совпадала):

1. `error.diagnostic` (`bool`) — ТЗ: `error{code,type,message,diagnostic}`; клиент его читает в `details`.
   Теперь ставится во всех ветках ошибок, включая `execute`.
2. Поле реестра `product` вместо `variant` — так в ТЗ-схеме и в тестовом `write_entry`.
3. `ping` отдаёт `pid`, `bridgeVersion`, `protocolVersion`, `pipeName`, `capabilities`
   (описание инструмента обещает «process id, versions, capabilities»), `message: "pong"` сохранён.
4. `version` дополнительно отдаёт `bridgeVersion`, `protocolVersion`, `pid` (`version` сохранён).

## 5. Открытые вопросы по ТЗ (нужно решение)

1. **Allowlist.** `INSTRUCTIONS` и описание `robur_execute` говорят: «runs only UIDs from the bridge
   allowlist». В C#-мосту allowlist нет: выполняется любой uid, который принимает `Plugins.Execute`.
   Нужен текст ТЗ (какие UID разрешены, как пополняется) — иначе реализация будет догадкой.
2. **`ROBUR_MCP_CONNECT_TIMEOUT` = 90 с.** Если Robur не запущен, `robur_bridge_status` висит до 90 с
   (пробник выставил 1 с). Так задумано ТЗ или для статуса нужен короткий таймаут?
3. `files.zip` оставлен в рабочем каталоге неотслеживаемым (это исходный архив пользователя).

## 6. Изменённые файлы

- `robur_mcp/{__init__.py,__main__.py,bridge_client.py,server.py}` — новый пакет
  (`bridge_client.py`/`server.py` перенесены из корня без изменения логики);
- `tests/python/pipe_transport_probe.py`, `tests/python/server_stdio_probe.py` — новые пробники;
- `tests/csharp/probe/Program.cs` — +6 проверок схемы (diagnostic, ping/version payload);
- `Module.cs` — `error.diagnostic`, `product`, расширенные `ping`/`version`;
- удалены `robur_mcp_server.py`, `mcp_client.py` (заменены новой частью).

## 7. Итог

Python-часть по ТЗ **работает и проверена** на реальном транспорте и реальном stdio-хендшейке.
C#-мост сверен с ней по схеме ответа и реестру. **A1 по-прежнему NOT_RUN**: живого Robur нет,
`tests/pipe_integration_client.py` вернёт `NOT_RUN` (exit 2) до запуска Robur.
