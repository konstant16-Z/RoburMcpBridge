# RoburMcpBridge

MCP-интеграция для Topomatic Robur: ИИ-агент → Python MCP Server (STDIO) → Named Pipe →
C# Bridge → Robur.

Исходники: [plugin-registry/RoburMcpBridge/](plugin-registry/RoburMcpBridge/) ·
Отчёты: [reports/](reports/) · Гейт для offline-читалки: `gateway/` (отдельная фаза, см.
[CHANGELOG.md](CHANGELOG.md))

## Проверено на

| Variant | Версия платформы | Сборка | Статус |
|---|---|---|---|
| Robur edu | 16.0.62.12 | v0.3.9 (bind 16.0.62.12) | ✅ Полная функциональность (12 MCP tools) |
| Robur rail | 16.0.50.8 | r50-флейвор (bind 16.0.50.7) | ✅ Базовые операции (A1 + rail_probe); `project_*` не проверены |
| Другие редакции | — | — | Не проверено (в тестах не участвовали) |

> **О редакциях Robur.** edu-редакция содержит полную функциональность MCP-моста.
> Отличие от других редакций — защита и **блокировка штатного UI-экспорта**.
> MCP-мост работает независимо от этого ограничения: он использует
> `Plugins.Execute(uid, args)`, а не UI-команды. Регистрация `[cmd]`-команд
> (в том числе `rail.export_json`/`rmepy_*` через RailModelExporterPy)
> в edu не ограничена.

Кросс-версия: r50-DLL (bind 16.0.50.7) работает и на 16.0.50.8 (вниз по редиректу), и на
16.0.62.12 (вверх) — проверено живьём в обе стороны (отчёт 27). Правило: запрошенная версия
сборки должна лежать внутри `oldVersion`-диапазона `<variant>.exe.config` целевого варианта.

## Установка

См. [plugin-registry/RoburMcpBridge/INSTALL.md](plugin-registry/RoburMcpBridge/INSTALL.md).
Минимум: DLL + `.plugin` в каталог установки варианта, `allowlist.txt` в
`%LOCALAPPDATA%\Topomatic\RoburMcpBridge\`, Python-сервер `python -m robur_mcp.server`.

Быстрая проверка после установки: `python tests/pipe_integration_client.py` → «A1 pipe-проверки PASSED».

## Tools (13)

| Tool | Назначение |
|---|---|
| `robur_bridge_status` | ping, versions, capabilities |
| `robur_list_commands` | UID-каталог команд (source=registry) |
| `robur_execute` | Generic execute по UID (sync; `async_` → jobId) |
| `robur_job_status` | Async poll (QUEUED/RUNNING/DONE/ERROR) |
| `robur_open_project` | Открытие проекта по пути |
| `robur_create_project` | Создание проекта (sync/async) — в подпапке `<folder>/<name>/`; bridge_env отдаёт `projectFolderConvention` |
| `robur_get_active_project` | Что открыто: alias, uri, modified (v0.3.9) |
| `robur_list_models` | Дерево проекта: pathid/name/modelType/uri (v0.3.9) |
| `robur_activate_item` | «Сделать текущим» узел дерева (v0.3.9) |
| `robur_save_project` | Сохранить открытый проект (v0.3.9) |
| `robur_create_model` | Новый узел модели (dtm / application/dwg / из дерева) (v0.3.9) |
| `robur_create_folder` | Новая папка в дереве (идемпотентно) (v0.3.9) |
| `robur_close_project` | Закрыть проект headlessly (несохранённое — сохранить) (v0.4.3) |

## Не проверено

- `bridge_project_*` на Rail 16.0.50.8 (project_* tools — только edu 16.0.62.12).
- Другие редакции Robur — в тестах не участвовали.
- Gateway (offline HTTP :8010) — отдельная фаза, auth fix before push.

## Документация

- [plugin-registry/RoburMcpBridge/INSTALL.md](plugin-registry/RoburMcpBridge/INSTALL.md) — сборка, установка, диагностика
- [plugin-registry/RoburMcpBridge/PROTOCOL.md](plugin-registry/RoburMcpBridge/PROTOCOL.md) — Named Pipe протокол v1
- [plugin-registry/RoburMcpBridge/TESTS.md](plugin-registry/RoburMcpBridge/TESTS.md) ·
  [TRANSPORT_TESTS.md](plugin-registry/RoburMcpBridge/TRANSPORT_TESTS.md) ·
  [LIFECYCLE_TESTS.md](plugin-registry/RoburMcpBridge/LIFECYCLE_TESTS.md) — реестры тестов
- [reports/](reports/) — отчёты 00–30; [CHANGELOG.md](CHANGELOG.md) — история версий
