# Changelog — RoburMcpBridge

Все заметные изменения моста. Полная история — отчёты в [reports/](reports/) (00–31) и
реестры тестов ([plugin-registry/RoburMcpBridge/TESTS.md](plugin-registry/RoburMcpBridge/TESTS.md),
[TRANSPORT_TESTS.md](plugin-registry/RoburMcpBridge/TRANSPORT_TESTS.md),
[LIFECYCLE_TESTS.md](plugin-registry/RoburMcpBridge/LIFECYCLE_TESTS.md)).

## v0.4.0 (2026-11-15) — аудит v0.3.9: исправление находок (ТЗ v0.4.0, отчёт 31)

### High (H1–H5)
- **H1**: `ITEM_AMBIGUOUS` стал достижим — `FindModelByPathidOrName`/`FindByName` при
  `matches > 1` возвращают null (раньше первый узел затирал сигнал неоднозначности).
- **H2**: `ResolveTemplate` — канонизация + контейнмент `InstalledTemplatePath` («..»,
  абсолютные пути и голые имена, не найденные в доверенном каталоге, → `INVALID_ARGS`).
- **H3**: `RegistryManager.PublishEntry()` → bool; публикация реестра повторяется
  (burst 3×1 с + каждая итерация ServerLoopAsync) до успеха — раньше ошибка глоталась,
  и мост работал, но клиент его не видел.
- **H4**: санитайзер — `BuildResultEnvelope` обёрнут (сбой → `RESULT_SERIALIZATION_FAILED`
  с `executionState: COMPLETED`, sync+async); лимит строки `MaxStringLength` (64 KiB) с
  маркером; флаг `Truncated` во всех ветках усечения (byte[], IDictionary); off-by-one
  словаря (`>=` вместо `>`).
- **H5 (процессное, решение по тегу v0.3.9)**: тег `v0.3.9` **остаётся** на `8858e3b`
  (параллельная реализация project_* tools из другого сеанса — вне origin/main, без
  ТЗ_039/аудита; удерживается только тегом). Проверенная линия (ТЗ_039 + аудит
  2.1–2.4/§3.2 + настоящий ТЗ) версионируется как **v0.4.0**; force-переноса тега нет.

### Medium (M1–M10)
- **M1**: `create_folder` с именем, занятым не-папкой → `INVALID_ARGS`, mkitem не вызывается
  (`FindChildByName` без фильтра по типу); `existing` выдаётся только для настоящих папок.
- **M2**: deny-множество `create_model` — `folder` и корневой тип дерева запрещены.
- **M3**: `bridge_project_open` — trust-check `FileManager.HasDrive` (как у create);
  `%TEMP%`/Downloads → `PROJECT_NOT_TRUSTED`.
- **M4**: null от `openfile`/`CreateProject` → новые коды `PROJECT_OPEN_FAILED` /
  `PROJECT_CREATE_FAILED` (не «ok, opened:false»).
- **M5**: `activate_item` проверяет результат fallback `open`; без подтверждения — новый
  код `ACTIVATE_FAILED` (не `activated:true` вслепую).
- **M6**: began-флаг транзакций — `EndUpdate` только после успешного `BeginUpdate`.
- **M7**: `create_folder` — orphan-cleanup по diff детей (bridge-side, без опоры на декомпиляцию).
- **M8**: `create_model` — orphan-cleanup покрывает «создал и бросил» (diff детей при
  `created == null` после исключения).
- **M9**: `list_commands` при занятом UI → код `UI_BUSY` вместо «пустого каталога».
- **M10**: документирована монополизация sync-execute и семантика `TIMED_OUT_RUNNING`
  (PROTOCOL.md, INSTRUCTIONS); удержание гейта — осознанное ограничение, не реализовано.

### Low (L1–L11)
- **L1**: `CLIENT_DISCONNECTED` проверяется до `FAILED` (ветка достижима).
- **L2**: `Save()` → false трактуется как `SAVE_FAILED`.
- **L3**: `ErrorTypeForCode`: `PROJECT_NOT_TRUSTED`, `UI_BUSY`, `PROJECT_OPEN_FAILED`,
  `PROJECT_CREATE_FAILED`, `ACTIVATE_FAILED`.
- **L4**: входные ошибки project_* — структурированный `INVALID_ARGS` вместо
  `ArgumentException`.
- **L5**: `FileNotFoundException` → `PROJECT_NOT_FOUND` только для UID `bridge_project_*`.
- **L6**: `requestId:null` задокументирован для `BAD_REQUEST` без requestId.
- **L7**: коды `create_folder` задокументированы в PROTOCOL.md.
- **L8**: scope allowlist (pipe-клиент, не внутренние `[cmd]`) — PROTOCOL/INSTALL.
- **L9**: menubars только rbproj — задокументировано в INSTALL.md.
- **L10**: новые коды пробрасываются клиентом без изменения retry-советов; SAFE_RETRY_CODES
  не расширялся.
- **L11**: ротация bridge.log — вне объёма (осознанное ограничение).

### Вне объёма (Appendix B)
Аутентификация pipe (N22, same-user spoofing) — задокументированная граница доверия;
`bridge_stop` — не добавляется; `project_delete_item` — не портируется; конкурентная
обработка клиентов — не реализуется; перепроверка хостового PluginCoreOps — требует
декомпиляции, отсутствующей на машине (bridge-side защита M6–M8 реализована).

### Верификация
Сборка 0/0; pytest 50 PASSED; C# unit `ProjectToolsTests` 8/8; live на edu 16.0.62.12 —
A1 PASSED, struct-проба **33/33** (включая H1/M1/M2/M3/H2), e2e 19/19.

### Находка live-приёмки v0.4.0 (отчёт 31 §2–§3)
1. **Ленивые контейнеры.** `GetChilds()` дерева наполняется лениво — у свежих/незагруженных
   папок пуст, из-за чего pre-check M1 пропускал занятое имя. Перечисление/поиск/существование
   переведены на реестр `ModelProject.GetModelIds()` (prior art — реализация 8858e3b).
2. **Расширение документа модели (найдено на чертеже, подтверждено пользователем).**
   mkitem дописывает расширение формата только к сгенерированным им именам (`Eg.sfcx`,
   `Ось.roadx`, `1.dwp`); кастомное имя берёт дословно — узел получался БЕЗ документа
   («Проба-А», «Проба-Фикс» без `.dwp` — некорректны). Пустое имя → модальный диалог
   ввода имени («Чертёж...» — интерактивная команда; первый эксперимент неверно был
   записан как «хост назначает имя сам» — имя вводил пользователь). Мост теперь
   **дописывает расширение сам** (`ModelDocumentExtension`: dtm→`.sfcx`, dwg→`.dwp`) —
   узлы создаются валидными, без диалогов. Белый список create_model: dtm + application/dwg.
3. **Активация чертежей — отдельный механизм** (портирован с эталона
   konstant16-Z/robur-mcp, `ProjectTools.ActivateProjectItem`): план-модели —
   `Execute("activate")` переключает слой план-окна (`planLayerActivated`); чертежи и
   прочие документные модели — прямое `ModelProject.OpenModel` + окно редактора из
   `EditorResult.Window` через рефлексию (`editorWindowActivated`). v0.3.9-шный
   `Execute("open")` для чертежей возвращал null — «via=open» был ложным успехом.
   `activate_item` отдаёт `planLayerActivated`/`editorWindowActivated`/`opened` и `via`:
   `plan-layer` / `editor-window`.
4. **`bridge_project_create` создаёт проект в подпапке с именем проекта**
   (`<folder>/<name>/<name>.rbprojx`, коррекция по замечанию пользователя — файлы
   проектов не смешиваются в общем каталоге). Имя санитизируется (недопустимые символы
   имени каталога → «_»); если папка уже оканчивается на имя проекта — дубля нет.
   Артефакт Robur: `<имя>.~backup` — zip-бэкап папки проекта — Robur кладёт рядом с
   ней (собственная конвенция `~backup`, на неё мост не влияет; файл поименован и
   привязан к проекту).

## v0.3.9 (2026-11-14) — project_* tools

### Новые команды/инструменты (ТЗ_039)
- C#: `bridge_project_get_active`, `bridge_project_list_models`, `bridge_project_activate_item`,
  `bridge_project_save`, `bridge_project_create_model`, `bridge_project_create_folder`
  (Module.cs + ProjectArgs.cs: `GetActiveModelProject`, `WalkProjectModels`, `DescribeModel`,
  `FindModelByPathidOrName`).
- Python MCP: `robur_get_active_project`, `robur_list_models`, `robur_activate_item`,
  `robur_save_project`, `robur_create_model`, `robur_create_folder` (Tools 6 → 12).
- Новые структурированные коды: `PROJECT_NOT_OPENED`, `ITEM_NOT_FOUND`, `ITEM_AMBIGUOUS`,
  `SAVE_FAILED`, `MODEL_CREATE_FAILED` (единый маппинг `ErrorTypeForCode` в BridgeServer.cs
  для sync- и async-веток).
- Белый список типов `create_model`: `dtm`, `application/dwg` + типы, реально присутствующие
  в дереве (type-строки rail/road для mkitem не подтверждены — ApiNotes/model-editor.md).
- Инварианты Robur: транзакция BeginUpdate/EndUpdate в finally, try/catch на GetChilds (NRE),
  orphan-cleanup при сбое после создания, белый список до mkitem.
- Аудит v0.3.9 (2.1–2.4, отчёт 30 §3.1): `existing` у create_folder — детерминированный
  pre-check по имени ребёнка; `create_model` отдаёт `requestedName`/`deduplicated`
  (прозрачность дедупа `(1)`); семантика total/count у list_models документирована в
  описании инструмента; orphan-путь проанализирован (окно пустое по конструкции).
- Аудит §3.2 (пропуски реестра): TESTS.md дополнен M12–M15 (орфан — NOT_COVERED
  с обоснованием; existing-коллизия, fallback activate→open на чертеже и дедуп —
  PASSED, fallback via=open продемонстрирован живьём; struct-проба 27/27).
- Аудит Q2: ping.capabilities дополнен флагом группы `project_tools` (не каталог
  команд — состав отдаёт list_commands); семантика — PROTOCOL.md. Q1 (тег v0.3.9
  занят параллельной реализацией 8858e3b вне main) — решение при коммите, отчёт 30 §3.3.

### О редакциях Robur

- **edu 16.0.62.12** — полная функциональность MCP-моста. Штатный UI-экспорт
  заблокирован редакцией; MCP-мост не зависит от этого — использует
  `Plugins.Execute(uid, args)`, а не UI-команды. `[cmd]`-команды
  (включая `rail.export_json`, `rmepy_*` через RailModelExporterPy)
  регистрируются и исполняются без ограничений.
- **rail 16.0.50.8** — базовые операции (A1 pipe, rail_probe); `project_*`
  tools не проверялись.
- **Другие редакции** — не проверялись; архитектурно MCP tools от редакции
  не зависят.

### Прочее
- `BridgeVersion` 0.3.8 → 0.3.9.
- `Tools/api-base` (корневой репо): fix схемы `name_hints` — DDL ScanDb.cs дополнен колонкой
  `ambiguous` (Queries.cs её читал; база, созданная только scan'ом, падала в `type --all`).
- База API восстановлена на dev-машине из `Development/Bin` (тег `Bin`: 213 сборок /
  30 584 типов / 480 737 членов); корпуса `Bin_16_50`/`Slayed` на машине отсутствуют.
- Верификация (отчёт 30): pytest 48 PASSED; live на Robur edu 16.0.62.12 — A1 PASSED,
  project_struct_probe 23/23, MCP e2e 19/19.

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
