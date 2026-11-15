# Отчёт 31 — v0.4.0: аудит v0.3.9 — исправление находок (ТЗ v0.4.0)

**Дата:** 2026-11-15
**ТЗ:** ТЗ v0.4.0 «аудит v0.3.9: исправление находок» (H1–H5, M1–M10, L1–L11; Appendix B — вне объёма)
**Машина:** Windows 11 (без WSL), Robur edu 16.0.62.12 (runtime — `Development/Out/Bin`), .NET SDK 8.0.428
**Evidence-типы (по ТЗ):** Code inspection (bridge), Code inspection (client), Live (probe), Report 30 / decompilation (not re-verifiable here), ApiNotes, SurfaceIO source
**Коммиты:** по практике репо — после приёмки пользователем.

---

## 0. Контекст

v0.3.9 — release-ready (pytest 48, A1, struct 27/27, e2e 19/19 — отчёт 30). Аудит v0.3.9 (сессия
2026-11-15) дал находки, не зависящие от декомпиляции. Цель v0.4.0 — закрыть их bridge-side,
свести код/документацию к одному контракту и зафиксировать границы доверия, не меняя протокол v1
и транспорт. `bridge_stop`, pipe-аутентификация (N22), `project_delete_item`, конкурентная
обработка клиентов, ротация bridge.log — осознанно вне объёма (Appendix B).

## 1. Реализация по файлам

### Module.cs
- **M4**: null от `openfile` → `PROJECT_OPEN_FAILED`, от `CreateProject` → `PROJECT_CREATE_FAILED` (не «ok, opened:false»).
- **M3**: `OpenProjectCore` — trust-check `FileManager.HasDrive` после `ToLocalUri` (как в create) → `PROJECT_NOT_TRUSTED`.
- **H2-вызывающий**: `ResolveTemplate` → null → `INVALID_ARGS` (шаблон вне `InstalledTemplatePath`).
- **L4**: входные ошибки project_* (пустые pathid/name/modelType, неизвестный alias, не-папка) — структурированный `INVALID_ARGS` вместо `ArgumentException`.
- **M5**: fallback `open` проверяется: null/false → новый код **`ACTIVATE_FAILED`** (не `activated:true` вслепую).
- **M6**: began-флаг транзакций (`BeginUpdate` внутри try; `EndUpdate` в finally при `began`).
- **M7/M8**: orphan-cleanup по **diff реестра** — `SnapshotChildUris` до, `RemoveNewChildren` после исключения (и для create_folder, и для «CreateModel создал и бросил»).
- **M2**: `DeniedModelTypes` (`folder`) + корневой тип дерева — deny для `create_model`.
- **L2**: `Save()` → false трактуется как `SAVE_FAILED`.

### ProjectArgs.cs
- **H1**: `FindByName(models, arg, out matches)` — при `matches > 1` возвращает null (раньше первый узел затирал `ITEM_AMBIGUOUS`); чистый seam для unit-тестов.
- **M1**: `FindChildByName(models, baseDirAbs, name, expectedModelType)` — фильтр по типу.
- **H2**: `ResolveTemplate` — канонизация `Path.GetFullPath` + контейнмент `IsInsideDir` (OrdinalIgnoreCase, разделитель-хвост); голое имя ищется только в `InstalledTemplatePath`.
- **Перечисление на реестр** (находка §2): `GetRegistryModels` (`ModelProject.GetModelIds()`), `RegistryPathId` (":" + rel-путь с "/"→":" — fallback, когда `FindModelPathId` не проходит по ленивым контейнерам), `DescribeModel` (pathid/childCount по реестру).
- `WalkProjectModels` (GetChilds-обход) удалён — ненадёжен (§2).

### BridgeServer.cs
- **H4.1**: `BuildResultEnvelope` обёрнут в sync- и async-ветках → `RESULT_SERIALIZATION_FAILED` с `executionState: COMPLETED`.
- **H4.2**: лимит строки `BridgeConfig.MaxStringLength` (64 KiB) — усечение с маркером `[Truncated]` и `state.Truncated = true`.
- **H4.3**: `Truncated` выставляется в ветках byte[]>1024 и IDictionary-break.
- **H4.4/N17**: off-by-one словаря (`count >= Max` вместо `count++ > Max`).
- **M9**: `list_commands` — `BridgeUnavailableException`/`TimeoutException` → код **`UI_BUSY`** (не «пустой каталог»).
- **L1**: `CLIENT_DISCONNECTED` проверяется до `FAILED`.
- **L3**: `ErrorTypeForCode` += `UI_BUSY`, `PROJECT_OPEN_FAILED`, `PROJECT_CREATE_FAILED`, `PROJECT_NOT_TRUSTED`, `ACTIVATE_FAILED`.
- **L5**: `FileNotFoundException` → `PROJECT_NOT_FOUND` только при `uid.StartsWith("bridge_project_")`; иначе `PLUGIN_EXECUTION_FAILED`.
- **H3**: публикация реестра — burst-повторы (3×1 с) + на каждой итерации `ServerLoopAsync` до успеха; попытки логируются.

### RegistryManager.cs
- **H3**: `PublishEntry()` → bool (true только при фактической записи; ошибка — в bridge.log).

### BridgeConfig.cs
- `BridgeVersion = "0.4.0"`; `MaxStringLength = 64 * 1024`.
- csproj: `<InternalsVisibleTo Include="ProjectToolsTests"/>` — для C# unit-тестов.

### Python
- `server.py`: INSTRUCTIONS — монополизация sync-execute и семантика `TIMED_OUT_RUNNING` (M10), deny `folder` (M2), trust-check open (M3), дедуп/existing; docstring `robur_create_model` — структурные типы отклоняются.
- `bridge_client.py`: `SAFE_RETRY_CODES` без изменений; новые коды пробрасываются как `BridgeRejected` → `ToolError` (L10) — изменений не потребовалось.
- `test_server.py`: `test_ui_busy_is_tool_error_without_retry_advice` (M21), `test_project_open_create_failed_are_tool_errors` (M22).

### C# unit (`tests/csharp/projecttools/`, образец uidispatcher)
`ProjectToolsTests` (8 кейсов): H1 (ambiguous → null + matches=2; одиночный матч; нет совпадений), M1 (expectedModelType фильтрует модель; настоящая папка; без типа; другой каталог), H2 (голое имя/`..`/абсолютный/`sub\..\evil`/несуществующее — 5 кейсов), H4 (строка >64 KiB; byte[]>1024; словарь Max+1 → ровно Max + Truncated; словарь без усечения), L3 (8 кодов). **8/8 PASSED.**

### Документация
- `PROTOCOL.md`: коды `PROJECT_OPEN_FAILED`, `PROJECT_CREATE_FAILED`, `PROJECT_NOT_TRUSTED`, `ACTIVATE_FAILED`, `UI_BUSY`; L6 (requestId:null для BAD_REQUEST без requestId); L5 (scope FileNotFound); L7 (коды create_folder); L8 (allowlist = pipe-scope); M10 (монополизация sync-execute); capabilities-семантика (v0.3.9 Q2).
- `INSTALL.md`: L8 (scope allowlist), L9 (menubars только rbproj), M3 (trust-check open).
- `CHANGELOG.md`: v0.4.0 (H1–H5, M1–M10, L1–L11, Appendix B, верификация, находка §2); **H5 зафиксирован**: тег `v0.3.9` остаётся на `8858e3b`, проверенная линия версионируется как v0.4.0.
- `TESTS.md`: M16–M24 (см. §3); M14 пересмотрен (см. §2.2); M12 остаётся NOT_COVERED по live-негативу.

## 2. Находка live-приёмки: ленивые контейнеры → переход на `GetModelIds()`

**Симптом (первый live-прогон v0.4.0):** M1-проверка «create_folder с именем, занятым моделью» вернула SUCCESS с моделью вместо `INVALID_ARGS` — pre-check `FindChildByName` не нашёл модель-ребёнка, mkitem дедуплицировал по URI и вернул существующий узел.

**Причина (уточнена в §4):** `GetChilds()` контейнеров ProjectModel наполняется **лениво из SoftReferences** — у свежесозданных/незагруженных папок он пуст; модели проекта лежат плоско в корневом контейнере с полными относительными путями (pathid вида `:MCP-005121/ЦММ-проба` — один сегмент со слэшем). Наблюдение совпадает с приёмкой v0.3.9 параллельной реализации (commit `8858e3b`: «GetChilds контейнера пуст лениво»).

**Решение:** перечисление/поиск/существование/снимки — через **`ModelProject.GetModelIds()`** (реестр моделей; API подтверждён в базе Bin: `GetModelIds() -> IEnumerable<KVP<string, IProjectModel>>`; prior art — ProjectToolsBridge.cs). `GetChilds`-обход (`WalkProjectModels`) удалён; `pathid` — `PluginCoreOps.FindModelPathId` с fallback на `RegistryPathId`; принадлежность каталогу — префикс-сравнение URI-строк (не `DirectoryUri`, нормализация которого у ленивых узлов ненадёжна).

**Следствия:** M1 (занятое имя) работает — подтверждено live; `list_models` видит модели в свежих папках; `existing`-проверка работает для папок любого уровня. Зарегистрировано как **M24** в TESTS.md (Code inspection + Live, PASSED).

### 2.2. M5 вскрыл ложный успех v0.3.9

`activate_item` на чертеже (`application/dwg`): `activate` → false, fallback `open` → **null** → честный **`ACTIVATE_FAILED`**. В v0.3.9 результат `open` не проверялся — отдаётся `activated:true, via:"open"` без подтверждения (ложный успех; M14-строка реестра пересмотрена: **NOT_COVERED** — успешный dwg-open на edu не достигнут). Механизм M5 работает как задумано.

## 3. Верификация

| Уровень | Сьют | Результат |
|---|---|---|
| Сборка | RoburMcpBridge.csproj (net48) + ProjectToolsTests.csproj | 0 / 0 оба |
| pytest | test_server + test_bridge_client + test_transport_w12 | **50 PASSED** (+2 новых) |
| C# unit | ProjectToolsTests | **8/8 PASSED** |
| Live pipe | tests/pipe_integration_client.py (A1) | **PASSED** |
| Live struct | tests/python/project_struct_probe.py | **33/33 PASSED** (H1/M1/M2/M3/H2 + dwg-блок с расширением и editor-window) |
| MCP e2e | tests/python/mcp_e2e_probe.py | **19/19 PASSED** |
| ping | bridgeVersion | `0.4.0`; capabilities: `[..., project_tools]` |

## 3.5 Чертежи (application/dwg): расширение документа и отдельный механизм активации

Доработка после приёмки v0.4.0 (наблюдение пользователя: созданные пробой чертежи
«Проба-А»/«Проба-Фикс» в тестовом проекте некорректны; уточнение по пустому имени:
«выдало сообщение об вводе имени, и я его ввел» — первый эксперимент был истолкован
неверно).

**Факты (live-эксперименты):**
1. mkitem с **кастомным именем без расширения** создаёт узел-инвалид: `Проба-А` без
   документа `.dwp` (Создать чертёж... = `mkitem "%0" application/dwg ""` — интерактивная
   команда по дизайну).
2. mkitem с **пустым именем** открывает **модальный диалог ввода имени** и блокирует
   UI-поток моста до ввода (класс опасности Form2) — мост не должен его вызывать.
3. mkitem с именем **с расширением** (`Проба.dwp`) создаёт валидный узел с документом,
   без диалога. Аналогично dtm: `Проба.sfcx`. Хост дописывает расширение только к
   сгенерированным им именам (`Eg.sfcx`, `Ось.roadx`, `1.dwp`); кастомные — дословно.

**Решения:**
- `create_model`: `ModelDocumentExtension` (dtm→`.sfcx`, dwg→`.dwp`) — расширение
  дописывается к имени автоматически; имя никогда не пустое → диалог не открывается.
  Белый список: dtm + application/dwg; остальные документные типы (road/rail/culvert) —
  через UI Robur.
- `activate_item`: активация у чертежей **другая** (портирована с эталона
  konstant16-Z/robur-mcp, `ProjectTools.ActivateProjectItem`):
  1) прямое `ModelProject.OpenModel(node)`, если не открыта (Execute("open") для dwg
  возвращает null — v0.3.9-шный «via=open» был ложным успехом);
  2) план-слой — `Execute("activate")` (`planLayerActivated`) — применим только к
  план-моделям (PlanModelEditor.Activate переключает ActiveLayer план-окна);
  3) документные модели — окно редактора из `EditorResult.Window` рефлексией +
  `Window.Activate()` (`editorWindowActivated`).
  Ответ: `activated`, `via: plan-layer|editor-window|opened`, `planLayerActivated`,
  `editorWindowActivated`, `opened`.

**Live:** dwg `Чертёж-проба.dwp` создан без диалога; `activate_item` → `activated=true,
via=editor-window`; dtm → `via=plan-layer`. struct-проба 33/33 (dwg-блок + M1/M24 с
расширениями: имя файла модели — «ЦММ-проба.sfcx»).

Новые live-проверки (ТЗ §7): H1 — две модели-тёзки в разных папках → `activate_item` по имени → `ITEM_AMBIGUOUS`; M1 — `create_folder` с именем модели → `INVALID_ARGS`; M2 — `create_model model_type=folder` → `INVALID_ARGS`; M3 — `bridge_project_open` из `%TEMP%` → `PROJECT_NOT_TRUSTED`; H2 — `bridge_project_create` с `..\..\evil.zip` → `INVALID_ARGS`.

## 3.6 `bridge_project_create`: проект в подпапке с именем проекта (коррекция пользователя)

Файлы проектов ранее создавались прямо в целевом каталоге — вперемешку с другими
проектами. Теперь `bridge_project_create` создаёт **подпапку с именем проекта** и кладёт
проект внутрь: `<folder>/<name>/<name>.rbprojx` (+ `config/`, `Модели/` и др. — всё внутри).
Имя санитизируется (недопустимые символы имени каталога → «_»); если пользователь уже
указал папку, оканчивающуюся на имя проекта — дубля нет. Trust-check выполняется по
финальному пути. Артефакт Robur: `<имя>.~backup` — zip-бэкап папки проекта — Robur кладёт
рядом с папкой (собственная конвенция `~backup`, поимённо привязана к проекту).

## 4. Не проверено / границы доверия (Appendix B)

- **M12 (orphan-cleanup на живом негативе)** — NOT_COVERED: воспроизводимый негатив на edu недоступен; bridge-side защита (M7/M8) реализована и покрыта Code inspection (M23).
- **M14 (успешный dwg-open)** — NOT_COVERED: edu не подтверждает открытие чертежа (`ACTIVATE_FAILED` — честный исход, §2.2).
- **N5–N7 (хостовые сценарии BeginUpdate/CreateModel/CreateFolder)** — NOT_COVERED: декомпиляция на машине отсутствует; bridge-side защита M6–M8 реализована.
- **N22 (same-user spoofing)** — задокументированная граница доверия (ACL пайпа по SID; аутентификация не реализуется в v0.4.0).
- Rail 16.0.50.8: `project_*` — по-прежнему NOT_RUN (PARTIAL_RUNTIME не расширялся).
- M10 (удержание гейта после `TIMED_OUT_RUNNING` для неидемпотентных UID) — желательное требование отложено; минимальное (документация) выполнено, ограничение зафиксировано в CHANGELOG.

## 5. Вердикт

**v0.4.0 — выполнена по ТЗ, DoD §8 закрыт:** сборка 0/0, pytest 50, C# unit 8/8, live A1 + struct 33/33 + e2e 19/19, доки/реестры обновлены, решение по тегу v0.3.9 зафиксировано (H5). Все находки аудита закрыты либо честно задокументированы как NOT_COVERED с обоснованием (M12/M14/N5–N7/N22). Готово к коммитам после приёмки пользователем.
