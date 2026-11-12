# RoburMcpBridge

MCP-интеграция для Topomatic Robur: ИИ-агент → Python MCP Server (STDIO) → Named Pipe →
C# Bridge → Robur.

Исходники: [plugin-registry/RoburMcpBridge/](plugin-registry/RoburMcpBridge/) ·
Отчёты: [reports/](reports/) · Гейт для offline-читалки: `gateway/` (отдельная фаза, см.
[CHANGELOG.md](CHANGELOG.md))

## Проверено на

| Variant | Версия платформы | Сборка | Статус |
|---|---|---|---|
| Robur edu | 16.0.62.12 | v0.3.8.1 (bind 16.0.62.12) | ✅ Production-ready |
| Robur rail | 16.0.50.8 | r50-флейвор (bind 16.0.50.7) | ⚠️ PARTIAL_RUNTIME |
| Robur production | — | — | BLOCKED (лицензия) |

Кросс-версия: r50-DLL (bind 16.0.50.7) работает и на 16.0.50.8 (вниз по редиректу), и на
16.0.62.12 (вверх) — проверено живьём в обе стороны (отчёт 27). Правило: запрошенная версия
сборки должна лежать внутри `oldVersion`-диапазона `<variant>.exe.config` целевого варианта.

## Установка

См. [plugin-registry/RoburMcpBridge/INSTALL.md](plugin-registry/RoburMcpBridge/INSTALL.md).
Минимум: DLL + `.plugin` в каталог установки варианта, `allowlist.txt` в
`%LOCALAPPDATA%\Topomatic\RoburMcpBridge\`, Python-сервер `python -m robur_mcp.server`.

Быстрая проверка после установки: `python tests/pipe_integration_client.py` → «A1 pipe-проверки PASSED».

## Tools (6)

| Tool | Назначение |
|---|---|
| `robur_bridge_status` | ping, versions, capabilities |
| `robur_list_commands` | UID-каталог команд (source=registry) |
| `robur_execute` | Generic execute по UID (sync; `async_` → jobId) |
| `robur_job_status` | Async poll (QUEUED/RUNNING/DONE/ERROR) |
| `robur_open_project` | Открытие проекта по пути |
| `robur_create_project` | Создание проекта (sync/async) |

## Не проверено

- Robur production — BLOCKED (лицензия)
- `bridge_project_*` на Rail 16.0.50.8 (PARTIAL_RUNTIME)

## Документация

- [plugin-registry/RoburMcpBridge/INSTALL.md](plugin-registry/RoburMcpBridge/INSTALL.md) — сборка, установка, диагностика
- [plugin-registry/RoburMcpBridge/PROTOCOL.md](plugin-registry/RoburMcpBridge/PROTOCOL.md) — Named Pipe протокол v1
- [plugin-registry/RoburMcpBridge/TESTS.md](plugin-registry/RoburMcpBridge/TESTS.md) ·
  [TRANSPORT_TESTS.md](plugin-registry/RoburMcpBridge/TRANSPORT_TESTS.md) ·
  [LIFECYCLE_TESTS.md](plugin-registry/RoburMcpBridge/LIFECYCLE_TESTS.md) — реестры тестов
- [reports/](reports/) — отчёты 00–28; [CHANGELOG.md](CHANGELOG.md) — история версий
