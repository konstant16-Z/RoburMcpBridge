# Changelog — RoburMcpBridge

Все заметные изменения моста. Полная история — отчёты в [reports/](reports/) (00–28) и
реестры тестов ([plugin-registry/RoburMcpBridge/TESTS.md](plugin-registry/RoburMcpBridge/TESTS.md),
[TRANSPORT_TESTS.md](plugin-registry/RoburMcpBridge/TRANSPORT_TESTS.md),
[LIFECYCLE_TESTS.md](plugin-registry/RoburMcpBridge/LIFECYCLE_TESTS.md)).

## v0.3.8.1 (2026-11-12, tag `v0.3.8.1` → `48425d1`)

### Hotfix аудита v0.3.8 (13c53fc, ca14b13)
- Кроссплатформенные W1–W3 тесты: `test_transport_w12.py` — Windows 46 pytest PASSED;
  Linux WSL2 (Python 3.14.4, pytest 9.0.2, без pywin32) — 2/2 PASSED
- Rail 16.0.50.8 — **PARTIAL_RUNTIME** (см. «Проверено на»)
- r50-флейвор — один DLL на 16.0.50.8 и 16.0.62.12 (`RoburMcpBridge.r50.csproj`)
- `robur_create_project` — параметр `async_`
- LC6 (окно stale-cache) → ACCEPTED LIMITATION

### Корневая причина отказа на старой платформе (отчёт 27)
DLL привязана strong-name к версии платформы сборки (16.0.62.12). Вариант грузит её только
если `oldVersion`-диапазон его `<variant>.exe.config` покрывает запрошенную версию; иначе —
молчаливый FileLoadException, симптом «Ошибка broadcast - bridge_start не найден» (манифест
парсится, сборка не грузится). Фикс — сборка против 16.0.50.7: диапазоны обоих вариантов
покрывают её в обе стороны (проверено живьём 16.0.50.8 ↔ 16.0.62.12).

### Проверено на
- Robur edu 16.0.62.12 — **production-ready** (fresh install LC7, E2E 19/19, A1 pipe, async create, kill-safe, Dispose)
- Robur rail 16.0.50.8 — **PARTIAL_RUNTIME** (A1 pipe ×2, rail_probe ×2: list_commands 2444,
  updategui COMPLETED, bridge_env ok, классификатор, NOT_ALLOWED, INVALID_ARGS; kill-safe
  ghost-cleanup; WM_CLOSE Dispose/unpublish; bootstrap→pipe ~1,05 с)

### Не проверено
- Robur production — BLOCKED (лицензия)
- `bridge_project_*` на Rail
- Async create на Rail
- Полный E2E 19/19 на Rail

### Известные ограничения
- Form2 hang на `bridge_project_create` (dev-среда); на чистой VM не воспроизводится (LJ7a/LJ7b)
- `list_commands` показывает только команды плагинов; host-команды (`updategui`) исполняются,
  но в списке отсутствуют (О1 scope)
- Стейл-кэш — окно ~1,5 с (PluginCache/DeleteLoop решает); при живом кэше платформа не
  пересканирует манифесты — новый `.plugin` требует пересоздания кэша варианта (INSTALL.md)
- BridgeVersion в коде — 0.3.8 (hotfix-линия без изменения поведения)

## v0.3.8 (2026-11-12, `89d3345`) — release-ready
- Race fix: `CompletedUtc` до `Interlocked.Exchange(State)` + guard MinValue в CleanupExpiredJobs
  (unit U2-a/b/c) — исключён JOB_NOT_FOUND → дубль проекта
- Module.cs (2446 строк) → 12 файлов; csproj SDK-style
- W1–W2 unit-тесты CancelIo (факт: транспорт overlapped+CancelIo, не polling); W3/W4 закрыты
- `robur_execute` async + `robur_job_status`; `bridge_start`/`bridge_status`/`bridge_env`/
  `bridge_project_open`/`bridge_project_create`
- LJ6 PASSED (kill во время async → JOB_NOT_FOUND), LJ7a MANUAL / LJ7b PASSED (clean VM)
- BridgeVersion 0.3.6 → 0.3.8; INSTALL.md v0.3.8

## v0.3.7 (2026-11-11, `c70bd8a`) — docs + safe refactor
PROTOCOL.md «Зависание в UI», PROJECT_NOT_FOUND scope, три реестра тестов (TESTS /
TRANSPORT_TESTS / LIFECYCLE_TESTS), классификатор унифицирован (ClassifyExecutionException).

## v0.3.6 (2026-11-11, `8ec9789`) — async execute + job_status
## v0.3.5 (2026-11-11, `09b6d54`) — release-beta (классификатор, О1–О5, allowlist, trust-paths)
## До v0.3.5 — см. отчёты 00–21 в [reports/](reports/)
