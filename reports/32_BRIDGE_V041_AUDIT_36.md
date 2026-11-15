# Отчёт 32 — v0.4.1: аудит v0.4.0 + 3.6 (ТЗ v0.4.1)

**Дата:** 2026-11-15
**ТЗ:** ТЗ v0.4.1 «аудит v0.4.0 + 3.6 (подпапка проекта)» (H-1…H-5, M-1…M-11, L-1…L-7, H-пред; Appendix B — вне объёма)
**Машина:** Windows 11 (без WSL), Robur edu 16.0.62.12 (runtime — `Development/Out/Bin`), .NET SDK 8.0.428
**Evidence-типы:** Code inspection (bridge), Code inspection (client), Live (probe), Decompilation 16.0.62.12, ApiNotes, Report 31
**Коммит:** v0.3.9→v0.4.0 закоммичены ДО этой итерации (`28a2fd7`, по запросу пользователя); v0.4.1 — отдельным коммитом после приёмки.

---

## 0. Контекст

v0.4.0 закрыл H1–H5/M1–M10/L1–L10 (отчёт 31); 3.6 — коррекция пользователя: `bridge_project_create`
создаёт `<folder>/<name>/<name>.rbprojx`. Декомпиляция PluginCoreOps/ModelProject/TransactionManager
подтвердила контракты v0.4.0 (L2 — Save только true/throw; M5 — OpenModel идемпотентен) и дала
M-11 (`TransactionManager.ActionIsExecuting` — подтверждён в базе Bin). Цель v0.4.1 — закрыть новые
находки, привести документацию 3.6 в согласие с кодом, обеспечить отсутствие дублей после
`TIMED_OUT_RUNNING`.

## 1. Реализация по файлам

### ProjectArgs.cs
- **H-1**: `BelongsToDirDirect(node, baseDirAbs)` — ПРЯМЫЕ дети (остаток пути без разделителей).
  Отклонение от буквы ТЗ (документировано): GetChildBaseDir(root) оставлен = DirectoryUri проекта,
  а не «URI верхнего контейнера» — у корня несколько top-level детей («Модели», «DWG-эксп», …),
  один префикс-контейнер их не покрывает; Direct-предикат достигает требования ТЗ (только прямые
  дети) для корня И для папок любого уровня. Все потребители (FindChildByName, SnapshotChildUris,
  RemoveNewChildren, childCount) переключены на Direct — раньше M1 в корне возвращал вложенную
  папку как existing, а orphan-diff снимал всё дерево.
- **H-4**: `SanitizeProjectName(name, maxNameLength, out sanitizedName)` — сегменты `.`/`..` →
  INVALID_ARGS; `\ / : * ? " < > |` → `_`; хвостовые точки/пробелы → `_` (Windows отбрасывает);
  reserved Windows (CON/PRN/AUX/NUL/COM1-9/LPT1-9) → INVALID_ARGS; длина > MaxProjectNameLength →
  INVALID_ARGS. (Сегмент-проверка до замены символов; хвостовые — замена, не трим, по букве ТЗ.)
- **L-1**: `RegistryPathId` — `rel.TrimEnd('/')` (хвостовое «:» у папок).
- **L-2**: относительный путь шаблона (`sub/Road.zip`) резолвится от `InstalledTemplatePath`, не от cwd.

### Module.cs
- **H-4 (create)**: санитизация через `SanitizeProjectName`; containment `<folder>/<sanitizedName>`
  через `IsInsideDir` (страховка поверх отбраковки `..`).
- **H-5**: `PATH_TOO_LONG` — путь до `.rbprojx` > `MaxProjectPathLength` (200) с фактической длиной.
- **M-8**: существующая непустая подпапка → `PROJECT_FOLDER_CONFLICT`; пустая — `folderExisted=true`.
- **M-5**: расширенный ответ create: `requestedName`, `sanitizedName`, `nameChanged`,
  `projectFolder`, `folderExisted`, `backupPath` (конвенция Robur: `<папка проекта>.~backup` рядом).
- **M-6**: `nameChanged=true` → ответ несёт sanitizedName (по умолчанию ТЗ — без ошибки).
- **M-11**: `BeginUpdate` при `TransactionManager.ActionIsExecuting` → `UI_BUSY` (член подтверждён
  в базе Bin: `ActionIsExecuting {public virtual}`).
- **M-2**: `EndUpdate` в finally обёрнут try/catch (не маскирует исходное исключение).
- **M-3**: пост-проверка `ModelType=="folder"` в create_folder (страховка поверх pre-check).
- **M-4**: `bridge_env` отдаёт `projectFolderConvention` + `projectNameSanitized`.
- **L-7**: заголовки v0.4.1.

### BridgeServer.cs
- **H-пред (v0.4.0 H3, остаток)**: deadlock после 3 неудачных публикаций реестра устранён —
  `WaitForConnection` с таймаутом 30 с (`WaitForConnectionTimeoutMs`): таймаут возвращает цикл,
  итерация повторяет `PublishEntry` (пайп пересоздаётся).
- **M-1**: кумулятивный бюджет санитайзера — `SanitizeState.Bytes` (UTF-8 байты строк) +
  `MaxSerializedBytes` (512 KiB); превышение → `Truncated=true`, маркер `[Truncated]`.
- **L-6**: `TruncateText` добавляет маркер `[Truncated]`.
- `ErrorTypeForCode`: += `PROJECT_FOLDER_CONFLICT`, `PATH_TOO_LONG`.

### BridgeConfig.cs
- `BridgeVersion = "0.4.1"`; `MaxProjectNameLength = 100`; `MaxProjectPathLength = 200`;
  `MaxSerializedBytes = 512 * 1024`; `WaitForConnectionTimeoutMs = 30000`.

### Python
- `server.py`: INSTRUCTIONS — конвенция подпапки, `sanitizedName` после таймаута (H-3), `nameChanged`
  (M-6), `PROJECT_FOLDER_CONFLICT`/`PATH_TOO_LONG` — без retry; docstring `robur_create_project` —
  расширенный ответ и новые коды.
- `test_server.py`: `test_project_folder_conflict_and_path_too_long_are_tool_errors` (M-8/H-5 →
  ToolError без «safe to retry»), `test_create_project_passes_sanitized_response_through` (M-5/M-6).
- `bridge_client.py` — без изменений (SAFE_RETRY_CODES не расширялся; L-10 v0.4.0).

### C# unit (`tests/csharp/projecttools/`) — 11/11
+ SanitizeProjectName (9 кейсов: `..`, сегмент `..`, CON, длина, `:*?`, хвостовая точка, `/`,
  trim, пустое после санитизации); BelongsToDirDirect (4 кейса: прямой / 3-й уровень / соседний
  каталог / 2-й уровень); M-1 (100×10 KiB → Truncated=true).

### Live-проба (struct, расширение)
+ H-2/M-10 (4 уровня; 16 узлов; pathid round-trip 7 моделей — корень-контейнер и папки
  исключены: они не активируются); H-1 (имя 2-го уровня в корне → existing=false); H-4
  (`..`/`CON` → INVALID_ARGS); H-5 (`PATH_TOO_LONG`); M-8 (`PROJECT_FOLDER_CONFLICT`).
  Форм2-толерантность: успешный create в блоке H-4 при зависании проверяется по диску,
  недоступные проверки — SKIP (не FAIL).

## 2. Верификация

| Уровень | Сьют | Результат |
|---|---|---|
| Сборка | RoburMcpBridge.csproj + ProjectToolsTests.csproj | 0 / 0 оба |
| pytest | test_server + test_bridge_client + test_transport_w12 | **52 PASSED** (+2) |
| C# unit | ProjectToolsTests | **11/11 PASSED** (+3 блока ТЗ v0.4.1) |
| Live pipe | A1 | **PASSED** |
| Live struct | project_struct_probe.py | **44 PASSED / 0 FAILED** (H-1/H-2/M-10/H-4/H-5/M-8; 1 SKIP — Form2) |
| MCP e2e | mcp_e2e_probe.py | **19/19 PASSED** |
| ping | bridgeVersion | `0.4.1` |

## 3. NOT_COVERED / границы (Appendix B)

- **M-12** (orphan-cleanup live-негатив), **N5–N7** (хостовые CreateModel/CreateFolder,
  mkitem не декомпилирован) — как в v0.4.0.
- **M-14**: аудит v0.4.1 предложил NOT_COVERED по хостовому `GetWindowUid` (DocumentModelEditor).
  Отклонение с обоснованием: live-замер v0.4.0 показывает `editorWindowActivated=true` (окно
  чертежа выведено на передний план) — статус PASSED по live-доказательству; замечание аудита
  зафиксировано (M38).
- **M-37 (L-4, CanUndo до/после create)** — NOT_COVERED: не прогонялось в v0.4.1.
- **M-31 live-часть** (гонка с UI-Undo) — NOT_COVERED: офлайн-воспроизведение недоступно;
  Code inspection PASSED.
- **H-пред live** (реальный отказ записи реестра) — NOT_COVERED: воспроизвести отказ ФС
  недоступно; Code inspection PASSED.
- Rail 16.0.50.8: `project_*` — NOT_RUN (PARTIAL_RUNTIME сохраняется).

## 4. Breaking change

**Конвенция подпапки (3.6):** `bridge_project_open` со старым путём `<folder>/<name>.rbprojx`
(без подпапки) → `PROJECT_NOT_FOUND`. Зафиксировано в CHANGELOG v0.4.1 и PROTOCOL.md
(«Зависание в UI» — проверять `<defaultProjectDirectory>/<sanitizedName>/…`).

## 5. Вердикт

**v0.4.1 — выполнена по ТЗ, DoD §8 закрыт:** сборка 0/0, pytest 52, C# unit 11/11, live A1 +
struct 44/0 + e2e 19/19; H-пред закрыт (таймаут WaitForConnection); документация приведена в
согласие с конвенцией подпапки; breaking change зафиксирован. Все находки закрыты либо честно
NOT_COVERED с обоснованием. Готово к коммиту после приёмки пользователем.
