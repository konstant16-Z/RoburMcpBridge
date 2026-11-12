# Отчёт 19 — жизненный цикл экземпляров: kill, двойной kill, параллельные инстансы, обрыв клиента

**Дата:** 2026-11-10
**Статус:** все пять сценариев проверены на живом Robur, все PASSED.
**Версия моста:** 0.3.2 (`RoburMcpBridge.dll`, `Development/Out/Bin`)

---

## 1. Сценарии и результаты

| № | Сценарий | Команда/действие | Результат |
|---|---|---|---|
| 1 | Параллельные инстансы | запущены два `Robur.exe` (pid 19828 и 28424) | 2 пайпа, 2 файла в `instances`, оба отвечают на `ping` своим pid |
| 1a | Выбор инстанса | `resolve_pipe_name("28424")` / `"19828"` | по pid находится имя пайпа из реестра, `ping` возвращает соответствующий pid |
| 1b | Без выбора при двух инстансах | `resolve_pipe_name(None)` | `BridgeAmbiguous: 2 running Robur instances were found (pid 19828, 28424); specify one with --pipe, --pid or ROBUR_MCP_PIPE.` |
| 2 | Kill -9 | `Stop-Process -Force` | запись в реестре осталась (норма: процесс не успел убрать), пайп исчез |
| 2a | Клиент после kill | `list_live_instances()` | `0` — мёртвый pid отфильтрован, клиент не пытается подключиться |
| 2b | Двойной kill | убиты оба инстанса → 2 «мёртвых» json | после старта одного Robur: в `instances` остался только живой (оба мёртвых удалены `CleanupDeadEntries`) |
| 3 | Штатное закрытие | `CloseMainWindow()` | процесс завершился, `instances` пуст, кэш плагина удалён |
| 4 | Обрыв клиента | `tests/python/disconnect_probe.py` | **5/5 PASSED** — обрыв без запроса, обрыв с непрочитанным ответом, мост принимает следующий запрос, реестр цел, `bridge_status = running` |
| 5 | Kill во время запроса | `tests/python/kill_during_request_probe.py` + kill | клиент получил `BridgeOutcomeUnknown` через 7.7 с («The bridge connection failed after the request was sent: 109: канал закрыт»), без зависания |

Скриншот лога регистрации при старте (kill → старт):

```
instances после kill:  33616.json
instances после старта: 15864.json      (старый удалён, опубликован новый)
```

## 2. Что было исправлено по ходу проверки

1. **Выбор инстанса по pid.** `resolve_pipe_name(explicit)` теперь понимает
   число: ищет запись с этим pid в реестре и берёт `pipeName` оттуда
   (fallback — формат имени моста). Добавлен `--pid` в `robur_mcp.server`,
   сообщение `BridgeAmbiguous` перечисляет pid-ы.
2. **Ошибка «мост занят» (`ERROR_BUSY 231`) не была ошибкой** — пайп создаётся
   заново после каждого соединения. `disconnect_probe.py` теперь ждёт так же,
   как `bridge_client` (retry на `ERROR_FILE_NOT_FOUND 2` и `ERROR_PIPE_BUSY 231`).
3. **`BridgeAmbiguous` больше не маскируется под «мост недоступен».**
   В `server.py` появилась отдельная ветка с ToolError, которая просит выбрать
   инстанс (`--pid`/`--pipe`/`ROBUR_MCP_PIPE`) и сообщает, что запрос не выполнен.
   Добавлен unit-тест `test_ambiguous_bridge_asks_to_pick_one_instance`.
4. Обновлены проверки, ожидающие ровно три MCP-инструмента
   (`server_stdio_probe.py`, `mcp_e2e_probe.py`) — теперь их пять.

## 3. Прогоны (реальные)

| Проверка | Результат |
|---|---|
| `ProtocolProbe.exe` (C#, без Robur) | **64/64** |
| `pytest test_server.py test_bridge_client.py` | **38/38** (добавлен тест на ambiguous) |
| `tests/python/pipe_transport_probe.py` | **8/8** |
| `tests/python/disconnect_probe.py` | **5/5** |
| `tests/python/mcp_e2e_probe.py` (живой Robur) | **13/13** |
| A1 `tests/pipe_integration_client.py` (живой Robur) | **PASSED** |
| `kill_during_request_probe.py` (kill в момент запроса) | **PASSED** (BridgeOutcomeUnknown, 7.7 с) |

## 4. Изменённые файлы

- `robur_mcp/bridge_client.py` — pid в `resolve_pipe_name`, pid-ы в `BridgeAmbiguous`.
- `robur_mcp/server.py` — `--pid`, обработка `BridgeAmbiguous`, `timeoutMs` для
  create/open.
- `test_server.py` — тест на ambiguous; `FakeBridge.call` принимает `timeout_ms`.
- `tests/python/disconnect_probe.py` — retry на 2/231, корректная проверка статуса.
- `tests/python/kill_during_request_probe.py` — новый сценарий kill-во-время-запроса.
- `tests/python/server_stdio_probe.py`, `tests/python/mcp_e2e_probe.py` — 5 инструментов.

## 5. Что остаётся открытым (v0.3.2, не входит в этот прогон)

- **Б4**: классификация ошибок по типу исключения (сейчас `exMsg.Contains`).
- **Б6** — лимиты `JavaScriptSerializer` (`MaxJsonLength`) и явный
  `RESULT_SERIALIZATION_FAILED` — частично: снимок результата с глубиной/лимитом
  элементов есть, лимита JSON нет.
- **Б7** — `NetworkSid` Deny для пайпа (сейчас Allow только для SID пользователя).
  **[Поправка 2026-11-11, отчёт 21]:** при прогоне 19 этот пункт был перечислен
  ошибочно — фактически код (Module.cs, ACL пайпа) уже содержал Deny `NetworkSid`
  (S-1-5-2) и не добавлял Deny `WorldSid`; Б7 был закрыт ещё в v0.3.2.
- **Б9** — request-per-connection (сейчас одно соединение = несколько запросов,
  последовательно).
- **О1–О7** — структура файлов, `{value, valueType, serializationStatus}` для всех
  результатов, allowlist, `list_commands` только из `GetTasks`.
- **Лишние относительно v0.3.2 возможности** (по запросу пользователя):
  `bridge_env`, `bridge_project_open`, `bridge_project_create`, `timeoutMs` —
  работают, но должны быть зафиксированы как «сверх спецификации» либо убраны
  после приёмки v0.3.2.
