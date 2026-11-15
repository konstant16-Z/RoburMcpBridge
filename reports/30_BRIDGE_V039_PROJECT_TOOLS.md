# Отчёт 30 — v0.3.9: project_* tools (ТЗ_039) + восстановление базы API

**Дата:** 2026-11-14
**ТЗ:** [ТЗ/ТЗ_039.md](../../ТЗ/ТЗ_039.md) — 6 команд `bridge_project_*` + 6 MCP-инструментов
**Машина:** Windows 11 (без WSL), Robur edu 16.0.62.12 (runtime — `Development/Out/Bin`, полный экземпляр)
**Коммиты:** по практике репо — после приёмки пользователем (рабочее дерево содержит правки корневого репо и субмодуля не содержит).

---

## 0. Восстановление среды (предусловие ТЗ_039)

| Шаг | Результат |
|---|---|
| .NET SDK | Был только runtime 3.1/7.0 → установлен SDK 8.0.428 (winget) |
| NuGet | Источников не было → добавлен nuget.org (уровень пользователя) |
| apiq | `dotnet build Tools/api-base/api-base.csproj -c Debug` — OK; `build-api-base.sh` не использовался (известный баг: `dotnet <apphost>` без `.dll`, см. Tools/AGENTS.md) |
| Скан корпуса | `apiq scan --db ~/out/api-base.db Development/Bin Bin` → **213 сборок / 30 584 типов / 480 737 членов** — байт-в-байт совпадает с эталоном Tools/AGENTS.md; БД 128 МБ |
| doc_refs | ПУСТ (краул robur_doc на машине отсутствует) — слой описаний не восстановлен |
| Корпус сборки | `Development/Bin` (оказался полным runtime Robur: exe + config + все .plugin) скопирован в `Development/Out/Bin` — HintPath/OutputPath csproj |
| **Фикс api-base** | `apiq type --all` падал: `no such column: ambiguous` — DDL `name_hints` в ScanDb.cs не содержал колонку, которую читает Queries.cs:140 (на старой машине база создавалась `name_alias.py`, у которого колонка есть). Дополнен DDL + `ALTER TABLE` существующей базы + `schema_check.py` OK + пересборка apiq |

База API использовалась для сверки всех членов (CreateModel/FindModel/FindModelPathId/FilterModels семантика,
Save/Modified/Temporary, Remove, TransactionManager, IProjectModel.Uri/GetChilds) перед кодированием.

## 1. Реализация

### C# (`plugin-registry/RoburMcpBridge/`)
- **Module.cs**: 6 `[cmd]`-команд по образцу ProjectOpen/ProjectCreate (wrapper try/core/log + `ProjectArgs.ProjectError` вместо throw). Ключевые решения:
  - `get_active` — без проекта → `{opened:false, status:ok}` (щуп, не ошибка); для ModelProject — `modified`, `modelType` корня.
  - `list_models` — обход дерева через новый `WalkProjectModels` (DFS со стоп-предикатом, **try/catch на каждом GetChilds** — FilterModels хоста NRE не ловит); `pathid=FindModelPathId`, `name=getname→LastPathComponent`, `uri`, `parentUri`, `childCount`, `opened=IsModelOpened`; `total`=все узлы, `count`=после фильтра.
  - `activate_item` — разрешение через `FindModelByPathidOrName`: аргумент с `:` = pathid (`PluginCoreOps.FindModel(project, pathid)`), без `:` = точное имя (LastPathComponent/getname, OrdinalIgnoreCase); >1 совпадений → `ITEM_AMBIGUOUS`. Канонический fallback хоста: `activate`→false ⇒ `open` (AlignmentModelEditor.cs:1043-1057) → `via:"open"`.
  - `save` — `ModelProject.Save()` в try: исключение (в т.ч. NotImplementedException Temporary) → `SAVE_FAILED`; Stopwatch в bridge.log.
  - `create_model` — белый список (`dtm`, `application/dwg`, типы из дерева — `IsAllowedModelType` обходом) **до** транзакции; папка = root (`project.Model`) или `FindModelByPathidOrName` с проверкой `ModelType=="folder"`; `PluginCoreOps.CreateModel` (дедуп имени `(1)`); null → `MODEL_CREATE_FAILED`; orphan-cleanup `folder.Remove(created,false)` при исключении; всё внутри `TransactionManager.BeginUpdate/EndUpdate` (finally).
  - `create_folder` — `PluginCoreOps.CreateFolder(parent, name)` (идемпотентен у хоста); флаг `existing` — предварительный `FindModelFromFullPath` (см. §3 находка).
- **ProjectArgs.cs**: `GetActiveModelProject()`, `WalkProjectModels(root, Func<...,bool>)`, `DescribeModel(node, project)` (только примитивы для санитайзера), `FindModelByPathidOrName(project, arg, out matches)` (CS1628: out-параметр счётчика — через локальную переменную).
- **BridgeServer.cs**: тернарники `PROJECT_NOT_FOUND→ProjectNotFound` (sync 1010 / async 1096) заменены единым `ErrorTypeForCode` (+5 кодов v0.3.9).
- **BridgeConfig.cs**: `BridgeVersion = "0.3.9"`.
- Сборка: `dotnet build` (SDK-стиль, net48, LangVersion 8) — **0 Errors / 0 Warnings**; msbuild/VS на машине нет — не потребовалось.

### Python MCP (`robur_mcp/`)
- **server.py**: 6 `@mcp.tool()` (Tools 6→12) по образцу robur_open_project/create_project; `PROJECT_*` таймауты; docstring-предупреждения для mutating-команд; `INSTRUCTIONS` дополнен разделом project structure (pathid-адресация, не-идемпотентность create_model, existing для create_folder, проверка modified вместо повтора save).
- **test_server.py**: `test_project_tools_pass_uid_and_args` (uid/args контракта §2 ТЗ_039), `test_project_tools_validate_required_strings` (пустые обязательные строки отклоняются до моста), `test_tools_are_listed` → 12 имён.

### Документация
- **PROTOCOL.md**: 6 строк в таблице кодов (`PROJECT_NOT_OPENED`, `ITEM_NOT_FOUND`, `ITEM_AMBIGUOUS`, `SAVE_FAILED`, `MODEL_CREATE_FAILED`), idempotency-блок project_* tools.
- **README.md**: Tools 6→12; **CHANGELOG.md**: v0.3.9; **TESTS.md**: M9–M11; INSTALL.md §2 сверён (6 UID уже перечислены, `project_delete_item` не портируется).
- **tests/python/project_struct_probe.py** (новый) — live-проба §7 ТЗ_039.

## 2. Верификация

| Уровень | Сьют | Результат |
|---|---|---|
| Офлайн pytest | test_server + test_bridge_client + test_transport_w12 | **48 passed** (было 44, +4 новых проверок) |
| Сборка | RoburMcpBridge.csproj (net48) | 0 / 0 |
| Live pipe | tests/pipe_integration_client.py (A1) | **PASSED**; list_commands показывает новые UID (allowed) |
| Live struct | tests/python/project_struct_probe.py | **27/27 PASSED** (M11+M14; после аудита 2.1–2.4 и §3.2, было 23/23) |
| MCP e2e | tests/python/mcp_e2e_probe.py (STDIO → pipe → Robur) | **19/19 PASSED**; tools/list = 12 инструментов |
| ping | bridgeVersion | `0.3.9` в реестре instances |

Фрагмент struct-пробы: создание проекта → `get_active{opened,alias,uri,modified}` → `list_models total=6` → `create_folder ":MCP-123928"` (existing=false → повтор existing=true) → `create_model dtm` (pathid `:MCP-123928/ЦММ-проба`, повтор → дедуп `ЦММ-проба(1)`) → `activate_item` via=activate → `save{saved:true}` → modified=false; негативные: `PROJECT_NOT_OPENED`, `ITEM_NOT_FOUND`, `INVALID_ARGS` ×2, `NOT_ALLOWED`.

## 3. Находка live-раунда: флаг existing у create_folder

**Симптом:** повторный `create_folder` вернул узел (URI тот же, дубля нет), но `existing:false`.

**Причина (декомпиляция PluginCoreOps.cs):** `FindModelFromFullPath(project, new URI(parent.Uri, name))` — у корневой модели `Uri` — **файл** проекта (`*.rbprojx`), поэтому URI-база `parent.Uri` давала «…rbprojx/MCP-…» и сравнение с фактическим URI узла («…/Projects/MCP-…») промахивалось. Хостовый `CreateFolder(IProjectModel,…)` промахивается так же (mkitem сам дедуплицирует по URI — потому дубля и не было).

**Фикс:** база URI для проверки — `project.TargetProjectUri.DirectoryUri` при `parent==project.Model` (как в `CreateFolder(string[])` хоста), иначе `parent.Uri`. Повтор struct-пробы: existing=true — PASS.

**Следствие для create_model в корень:** дедуп имени `CreateModel` (`FindModel(folder.Uri, …)`) при folder=корень тоже промахивается → mkitem создаёт узел с точным именем; mkitem дедуплицирует по URI, поэтому дубля узла не возникает, но суффикса `(1)` в корне может не быть. Принято как поведение хоста (v0.3.9 не правит mkitem); default-папка для create_model — корень — задокументирована в tool description.

## 3.1 Аудит v0.3.9 — находки 2.1–2.4 и их судьба

| # | Находка | Решение |
|---|---|---|
| 2.1 | `existing` у create_folder может врать в обе стороны (pre-check по построенному URI зависит от нормализации хостом) | **Переработано**: факт существования — pre-check по **имени ребёнка** (`FindChildByName`: LastPathComponent, OrdinalIgnoreCase, без опоры на URI-нормализацию). Найден — узел возвращается как есть (`existing:true`, mkitem не вызывается); не найден — mkitem создаёт новый, `existing` детерминированно false. Предложение ревьюера (post-сравнение URI с ожидаемым) не различает «mkitem создал новый узел ровно по ожидаемому URI» и «mkitem вернул существующий после дедупликации» — в обоих случаях URI совпадает |
| 2.2 | orphan-cleanup не проверен на живом негативном пути | **Проанализировано, окно пустое по конструкции**: мост ничего не пишет в узел после создания (в отличие от SurfaceIO); INVALID_ARGS отбраковывается до транзакции; license-null возвращается при `created==null`. Единственное окно — исключение между успешным mkitem и сборкой ответа, но `DescribeModel` целиком внутри try/catch. Cleanup оставлен как защита; сбой Remove логируется («orphan cleanup failed» в bridge.log). Живое воспроизведение отказа лицензии на edu недоступно (создание dtm разрешено) — смоделировать нечего |
| 2.3 | Агент не видит факт дедупликации имени при create_model | **Внедрено**: ответ несёт `requestedName`, фактическое имя и `deduplicated:true/false` (сравнение LastPathComponent узла с запрошенным именем, Ordinal). В struct-пробу добавлены 3 проверки (deduplicated=false в первый раз, true на повторе, requestedName передан); docstring и INSTRUCTIONS дополнены («не ошибка») |
| 2.4 | Неочевидная семантика total/count у list_models | **Документировано** (переименование полей сломало бы контракт ТЗ_039 §2): в docstring `robur_list_models` и в INSTRUCTIONS явно — «total = все узлы дерева (папки и корень включительно), count = после фильтра modelType; большой total при малом count — не потеря данных» |

Верификация после правок: сборка 0/0, pytest 48 PASSED, live: A1 PASSED, struct **27/27** (с dwg-проверкой §3.2), MCP e2e 19/19.

## 3.2 Аудит v0.3.9 — пропуски TESTS.md (находка §3.2) и их закрытие

Предложенные ревьюером M15–M18 перенумерованы в **M12–M15** (без дыр в реестре; маппинг ниже).
Две из четырёх находок на момент ревью уже были покрыты struct-пробой 26/26 — статусы выставлены
по фактическим доказательствам, а не по предложению:

| Ревьюер | Реестр | Требование | Статус | Доказательство |
|---|---|---|---|---|
| M15 | **M12** | orphan-cleanup на живом негативном пути | **NOT_COVERED** | на edu нет воспроизводимого негатива: INVALID_ARGS до mkitem, license-null → узла нет (анализ §3.1 п. 2.2) |
| M16 | **M13** | existing=true при реальной коллизии папки | **PASSED** | уже было: struct-проба «повтор → existing=true», тот же URI, дубля нет |
| M17 | **M14** | activate_item на чертёж — fallback via:"open" | **PASSED** | **закрыто этим раундом**: в struct-пробу добавлено создание `application/dwg` + activate → живой замер **via=open** (чертёж не ответил на activate, fallback сработал); проба 26/26 → **27/27** |
| M18 | **M15** | create_model с занятым preferredName → дедуп (1) | **PASSED** | уже было: struct-проба «deduplicated=true, name=ЦММ-проба(1)», pathid различаются |

Замечание ревьюера «M11 — есть» подтверждено: негативная ветка get_active/list_models на
странице без проекта (`PROJECT_NOT_OPENED`) в struct-пробе есть; сценарий «открыт не-ModelProject
(cadastre)» живьём не воспроизводится без соответствующего проекта — отмечено как ограничение
пробы, отдельного ID не заводилось (покрытие анализа: `GetActiveModelProject` возвращает null для
любого не-ModelProject, все команды дают `PROJECT_NOT_OPENED` — один кодовый путь).

## 3.3 Аудит v0.3.9 — открытые вопросы Q1/Q2

**Q2 (capabilities) — закрыто с задокументированным отклонением от буквы рекомендации.**
Вместо 6 отдельных имён `project_*` в массив добавлен **один флаг группы `project_tools`**:
каталог команд и так отдаёт `list_commands` (source=registry, с allowed-флагами по allowlist);
дублирование 6 UID в capabilities не масштабируется (каждая новая команда требовала бы
синхронного роста массива). Интент ревьюера (агент не должен считать project_* недоступными)
закрыт; семантика зафиксирована в PROTOCOL.md §«capabilities (ping) — признаки уровня фич, не
каталог команд». Живый замер: ping → `[ping, version, list_commands, execute, job_status,
project_tools]`, bridgeVersion 0.3.9.

**Q1 (теги) — состояние зафиксировано, решение за пользователем:**
- `v0.3.8.1` — стоит, указывает на `48425d1`, соответствует CHANGELOG (аннотированный, в origin).
- `v0.3.9` — **уже занят**: указывает на `8858e3b` — параллельную реализацию project_* tools
  из другого сеанса (`ProjectToolsBridge.cs`, `ModelProject.GetModelIds()`, pytest 53,
  «report 29 ТЗ v0.3.9 Фаза C»). Факты об этом коммите: **не входит в origin/main**,
  **не принадлежит ни одной ветке** (удерживается только тегом), **не содержит ТЗ_039.md**,
  аудит 2.1–2.4 и §3.2 не проходил, на этой машине не верифицировался.
- Реализация из этого отчёта (Module.cs + ProjectArgs.cs, `WalkProjectModels`,
  `FindChildByName`) ещё не закоммичена — ждёт приёмки; тегирование её как v0.3.9 требует
  решения о судьбе существующего тега (перенос force-тегом / иная версия / merge чужой ветки).

## 4. Ограничения и не проверено

- **База API** — только тег `Bin` (16.0.62.12): на машине нет DLL 16.0.50.x (установленный Rail = 16.0.28.15) и нет de4dot-корпуса для `Slayed`; doc-слой пуст. Для r50-работ базу надо восстанавливать после доставки DLL 16.0.50.
- **Rail 16.0.50.8**: `bridge_project_*` не проверялись — edu 16.0.62.12 покрывает DoD ТЗ_039.
  Если понадобится — отдельный live-прогон на Rail (r50-флейвор на этой машине не собирался:
  Development/Out/Bin_16_50 отсутствует).
- `create_model` типов rail/road — не подтверждены независимо, работают только если тип есть в дереве (белый список §1 ТЗ_039).
- Тестовый артефакт: тестовые проекты `mcp-struct-*.rbprojx` в доверенном каталоге Projects — удалять вручную не требуется, но и не мешают.

## 5. Вердикт

**v0.3.9 — выполнена по ТЗ_039, DoD §8 закрыт:** apiq восстановлен, pytest 48 PASSED, DLL 0/0,
live A1 + struct 27/27 + e2e 19/19, доки и реестры обновлены (аудит 2.1–2.4 и §3.2 закрыты:
M12 NOT_COVERED с обоснованием, M13–M15 PASSED).

Проверено на **edu 16.0.62.12** — полная функциональность MCP-моста (12 tools). Штатный
UI-экспорт в edu заблокирован редакцией; MCP-мост работает независимо (`Plugins.Execute`,
не UI-команды). **Rail 16.0.50.8** — базовые операции (отчёт 27); `project_*` на Rail не
проверены.

Готово к коммитам после приёмки пользователем.
