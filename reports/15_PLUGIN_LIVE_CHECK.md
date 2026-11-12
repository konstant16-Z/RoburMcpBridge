# Отчёт 15 — проверка плагина в живом Robur (E2E через MCP)

**Дата:** 2026-11-10
**Статус:** **PASSED** — A1 11/13→13/13 после исправления, E2E MCP 13/13
**Версия моста:** 0.3.2

---

## 1. Что проверялось

| Проверка | Команда | Результат |
|---|---|---|
| Пробник протокола (без Robur) | `ProtocolProbe.exe Development/Out/Bin/RoburMcpBridge.dll` | PASSED 64/64 |
| Python-клиент и сервер (pytest) | `python -m pytest test_bridge_client.py test_server.py` | PASSED 37/37 |
| A1 (живой Robur, пайп) | `python tests/pipe_integration_client.py` | PASSED |
| E2E: MCP stdio → сервер → пайп → Robur | `python tests/python/mcp_e2e_probe.py` | PASSED 13/13 |

Живой экземпляр: pid=32508, пайп `Topomatic.RoburMcpBridge.32508.v1`,
реестр `instances\32508.json`.

## 2. Найденный дефект и исправление

**`list_commands` терял команды моста.** Список задач Robur — 3570 UID; в коде был
жёсткий срез до 1000 (`GetRange(0, 1000)`) без гарантии порядка, поэтому
`bridge_start`/`bridge_status` попадали за границу и MCP-клиент их не видел
(`robur_execute` при этом работал).

Исправлено в `Module.cs`:

- `BridgeConfig.MaxListedCommands = 3000` вместо литерала `1000`;
- собственные команды моста (`bridge_start`, `bridge_status`) всегда идут первыми,
  остальные — по алфавиту (`StringComparer.Ordinal`), результат детерминирован;
- в ответ добавлено поле `total` (полное число UID) рядом с `count` и `truncated`.

Фактический ответ после правки:

```
count=3000  total=3570  truncated=True  len(commands)=3000
first: bridge_start, bridge_status, 3dexp_dlg, 3dface, 3dimp_dlg
```

## 3. Сквозной сценарий MCP (реальный запуск)

```
initialize                -> ok
tools/list                -> 3 инструмента (bridge_status, list_commands, execute)
robur_bridge_status       -> ok, версия 0.3.2, pid совпадает с реестром
robur_list_commands       -> ok, содержит bridge_status
list_commands: count == len(commands), total >= count, truncated — bool
robur_execute(bridge_status) -> ok, state=running
robur_execute(неизвестный UID) -> ошибка (COMMAND_NOT_FOUND)
robur_execute(пустой uid)      -> ошибка
```

## 4. Изменённые файлы

- `mcp_working/plugin-registry/RoburMcpBridge/Module.cs` — `list_commands`: лимит,
  порядок, `total`.
- `mcp_working/plugin-registry/RoburMcpBridge/tests/python/mcp_e2e_probe.py` —
  строгие проверки `count`/`total`/`truncated`.
- `mcp_working/plugin-registry/RoburMcpBridge/tests/python/list_probe.py` — быстрый
  просмотр списка команд через пайп.
