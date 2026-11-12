# Отчёт 14 — A1: живая проверка моста внутри Robur

**Дата:** 2026-11-10
**Статус:** **A1 PASSED** (реальный запуск Robur, реальный named pipe, реальный MCP-клиент)
**Версия моста:** 0.3.2 (protocol 1)

---

## 1. Почему раньше плагин «не работал»

Причина не в коде моста: Robur кэширует зарегистрированные задачи плагина в
`%LOCALAPPDATA%\Topomatic\Robur <variant>\16.0\assemblies\<assembly>.<версия>.json`.
У нас там лежал файл от 07.11.2026 с единственной командой `mcp_bridge_ping` —
то есть от версии, где команды назывались иначе. Пока кэш есть, Robur не
перечитывает манифест и не вызывает `Initialize`, поэтому:

- `bridge_start`/`bridge_status` в меню были «мертвы»;
- пайп не создавался, реестр пустой, в `bridge.log` — ни одной строки;
- при этом сам `.plugin` и `.dll` лежали на месте, а процесс Robur даже не
  держал `RoburMcpBridge.dll` (сборка проходила при запущенном Robur).

Лечение: удалить устаревший кэш (или `clearcache` в Robur), после чего манифест
читается заново. Проверено удалением файла:

```
%LOCALAPPDATA%\Topomatic\Robur edu\16.0\assemblies\RoburMcpBridge.16.0.62.12.json
```

После перезапуска Robur кэш переписался:

```json
{
    "functions": [
        "bridge_start",
        "bridge_status"
    ]
}
```

## 2. Что показал bridge.log после загрузки

```
17:56:14 [INFO] module initialized; pid=35372
17:56:14 [INFO] start requested; alive=False; state=stopped
17:56:14 [INFO] bootstrap: start
17:56:15 [INFO] start requested; alive=True; state=starting
17:56:17 [INFO] bootstrap: ui ready=True
17:56:17 [INFO] bootstrap: server loop
17:56:17 [INFO] pipe created: Topomatic.RoburMcpBridge.35372.v1
17:56:17 [INFO] registry published: ...\instances\35372.json
```

`bridge_start` вызывается дважды (broadcasts `assembly_loaded` и `projectopened`) —
повторный вызов безопасен: `Start()` видит живой поток и выходит.

## 3. Результат A1 (реальный прогон)

Команда: `python mcp_working/plugin-registry/RoburMcpBridge/tests/pipe_integration_client.py`

| Проверка | Результат |
|---|---|
| discovery через `instances\<pid>.json` | PASSED (pid=35372) |
| `ping` → `status ok`, `requestId` эхо, `pong` | PASSED |
| `version` → 0.3.2, protocol 1 | PASSED |
| `list_commands` → runtime, 1000 UID (`source=runtime`) | PASSED |
| список содержит UID, а не имена сборок | PASSED |
| `execute` с `args`-строкой → `INVALID_ARGS` | PASSED |
| `bridge_status` → `state=running` | PASSED |
| кадр > 1 MiB → `FRAME_TOO_LARGE` | PASSED |
| после `FRAME_TOO_LARGE` соединение закрыто | PASSED |

Дополнительно, реальные `execute` через `robur_mcp`-клиент:

```
OK   updategui            -> None            state=COMPLETED
OK   bridge_status        -> running         state=COMPLETED
REJ  definitely_not_a_command -> COMMAND_NOT_FOUND
```

Закрытие Robur (штатное): запись `instances\35372.json` удалена, пайп
`\\.\pipe\Topomatic.RoburMcpBridge.35372.v1` исчез. **A1 в части cleanup — PASSED.**

## 4. Изменения в коде по итогам A1

- `Module.cs`: добавлена пошаговая трассировка bootstrap в `bridge.log`
  (`module initialized`, `start requested`, `bootstrap: ui ready=`, `pipe created`).
- `Module.cs`: `BridgeTrace` (TEMP-файл) включается только по `ROBUR_MCP_TRACE=1`.
- `tests/python/execute_probe.py` — проверка реальных `execute` через Python-клиент.
- `tests/minimal-plugin/` — минимальный плагин-пробник (`McpProbe`), которым
  доказано, что загрузка сторонних плагинов и `Initialize` работают (в т.ч. с
  `System.Web.Extensions`), и что дело было именно в кэше.

## 5. Что осталось

- Повторить A1 на «чистой» машине по чек-листу (без ручного удаления кэша) —
  убедиться, что после `clearcache` поведение такое же.
- Прогнать `tests/pipe_integration_client.py` на варианте Robur-Rail.
