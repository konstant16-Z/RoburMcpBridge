# Отчёт 37 — v0.4.5: MessageException от mkitem → MODEL_CREATE_FAILED + Low-косметика

**Файл:** `reports/37_BRIDGE_V045_MKITEM_CLASS139.md`
**Дата:** 2026-11-17/18 (v0.4.5-fix — 2026-11-18)
**ТЗ:** ТЗ_045 (основание — аудит v0.4.4-fix + декомпиляция Class139.cs, host-реализация mkitem, сессия 2026-11-17) + v0.4.5-fix (аудит релиза v0.4.5)
**Машина:** Windows 11, Robur edu 16.0.62.12, .NET SDK 8.0.428
**Коммиты:** `20862db` (v0.4.5 код + реестры), `<hash>` (v0.4.5-fix: перенос M-64 в Module.cs + тесты + доки), `<hash>` (отчёт 37)

---

## 1. Контекст

Декомпиляция Class139.cs (host `[cmd("mkitem")]` → method_24) дала три факта, изменивших
классификацию и реестры: (1) mkitem после Add вызывает UnlockWrite и
UpdateModelsMasterStatus в finally — оба могут бросить → MessageException → PluginCoreOps
бросает → `created == null` в мосте (orphan-window подтверждён кодом хоста); (2) mkitem
идемпотентен для folder (`"folder".Equals(text)` → return), для файлов бросает
MessageException (`Resources.sFileExists`) — объясняет dedup-цикл и M13; (3) dedup-цикл
PluginCoreOps.CreateModel в корне промахивается (root Uri — файл проекта,
FindModelFromFullPath). Цель v0.4.5 — Medium (неверный code для MessageException от
mkitem) + три Low аудита v0.4.4-fix. Объём ~40 строк кода + ~15 строк тестов.

## 2. Что сделано

| ID | Severity | Суть | Файл | Evidence |
|---|---|---|---|---|
| M-64 | Medium | MessageException от mkitem/mkfolder для `bridge_project_create_model`/`bridge_project_create_folder` → `MODEL_CREATE_FAILED`/`ModelCreateFailed`, не `PLUGIN_EXECUTION_FAILED`/`COMMAND_LOCKED_OR_REJECTED`. **v0.4.5-fix**: ветка `uid` в `ClassifyExecutionException` НЕДОСТИЖИМА в проде (Robur оборачивает исключения [cmd] в `Exception0("Plugin executing exception: ...")`) — перехват перенесён в `Module.cs`: флаг `inHostCreate` вокруг вызова PluginCoreOps + `ProjectArgs.TryFindMessageException` (цепочка InnerException и BaseType, по имени типа) → `ProjectError` ПОСЛЕ orphan-cleanup (ProjectError из [cmd] не оборачивается Exception0; EndUpdate в finally работает как раньше); ветка uid в классификаторе убрана (MessageException вне mkitem/mkfolder — стабильно `COMMAND_LOCKED_OR_REJECTED`) | Module.cs (ProjectCreateModelCore/ProjectCreateFolderCore), ProjectArgs.cs (TryFindMessageException), BridgeServer.cs (откат uid-ветки) | `Code inspection (bridge)` + `Automated test (C# unit)` (Test_V045_MessageExceptionFromMkitem: TryFindMessageException прямой/обёрнутый Exception0-стиль/негатив + классификатор вне mkitem) + `Live (probe)` (дубль DTM в КОРНЕ → `MODEL_CREATE_FAILED`, не PLUGIN_EXECUTION_FAILED) |
| M-65 (L-1) | Low | `_parse`: `{"protocolVersion": true}` отклоняется (`True == 1` в Python проходил проверку) | robur_mcp/bridge_client.py | `Code inspection (client)` + `Automated test (pytest)` (test_protocol_version_true_is_protocol_error) |
| M-66 (L-2) | Low | `ErrorTypeForCode`: `INVALID_ARGS` → `InvalidArguments`, `BRIDGE_UNAVAILABLE` → `BridgeUnavailable` | BridgeServer.cs | `Code inspection (bridge)` + `Automated test (C# unit)` (Test_L3 +2 кейса) |
| M-67 (L-3) | Low | `Process.GetCurrentProcess()` в `using` в PublishEntry (native-handle StartTime не висит до финализатора; StartTime-fallback сохранён) | RegistryManager.cs | `Code inspection (bridge)` (тест не нужен по ТЗ) |
| — | Known limitation | Гонка `Start()`/`ProcessExit` — **won't fix**, переформулирована в INSTALL.md (v0.4.4-fix #5 частично закрывает token-проверками; остаточное окно — микросекунда между `new Thread(...)` и `Start()`) | INSTALL.md | Documentation |
| — | Docs | Реестры переклассифицированы по Class139.method_24 (§4) | TESTS.md, PROTOCOL.md | `Decompilation 16.0.62.12` |

**Приложение C ТЗ (осознанно НЕ делаем):** try/catch с return вокруг PluginCoreOps.*
(сломал бы orphan-cleanup — внешний catch не увидел бы `created == null`);
ModelCreateFailedException (оверкилл — меняется только классификация); правка dedup-цикла
PluginCoreOps (хостовое поведение, задокументировано в отчёте 30 §3).
**Вне объёма:** project_delete_item (rmitem — destructive), ротация bridge.log,
GetProcessTimes P/Invoke (DST), NOT_COVERED-пункты (M-12 live, M-37, M-31 live, H-пред
live, M-49 live, Rail project_*).

## 3. Verification (финальные прогоны v0.4.5-fix, 2026-11-18)

| Проверка | Команда / источник | Результат | Evidence |
|---|---|---|---|
| Сборка моста | `dotnet build RoburMcpBridge.csproj -c Debug` | 0/0 (DLL 0.4.5-fix в `Out\Bin`, баннеры 12 × v0.4.5 — check_banners OK) | `Automated` |
| Сборка тестов | `dotnet build ProjectToolsTests.csproj -c Debug` | 0/0 | `Automated` |
| C# unit | `ProjectToolsTests.exe` | **107/107 PASSED** (102 + TryFindMessageException ×3 + классификатор вне mkitem + IDictionary key-bytes ×2 + ResolveTemplate без .zip ×2, −старый V045 ×3) | `Automated test (C# unit)` |
| pytest | `python -m pytest test_transport_w12.py test_bridge_client.py test_server.py -q` | **70 passed** (+protocolVersion:True) | `Automated test (pytest)` |
| Live A1 | `tests/pipe_integration_client.py` | PASSED (BridgeVersion **0.4.5**) | `Live (probe)` |
| Live struct | `tests/python/project_struct_probe.py` | **PASSED 100%** — включая живое подтверждение M-64: дубль DTM в КОРНЕ (`folder_pathid=""`, имя повторно) → `MODEL_CREATE_FAILED` (не PLUGIN_EXECUTION_FAILED/COMMAND_LOCKED_OR_REJECTED); close-уборка: closed=1, savedModels в записях, opened=false | `Live (probe)` |
| Live e2e | `tests/python/mcp_e2e_probe.py` | **19/19 PASSED** | `Live (probe)` |

Примечание (v0.4.5 → v0.4.5-fix): первый офлайн-прогон unit v0.4.5 показал 98/102 —
тесты грузили СТАРЫЙ DLL из `Out\Bin` (Robur держал файл, сборка уходила в `-o <tmp>`);
после подкладки свежей DLL в bin тестов — 102/102. Аудит v0.4.5 additionally выявил:
ветка `MessageException` в `ClassifyExecutionException` недостижима в проде — закрыто
переносом в Module.cs (v0.4.5-fix).

## 4. Реестры по Class139.method_24 (Decompilation 16.0.62.12)

- **M12** — единый статус **NOT_COVERED** (требование — живой негативный путь; текст
  с evidence Class139.method_24 сохранён, PASSED-инспекция orphan-diff учтена в M23 —
  согласовано с аудит-замечанием о несогласованности).
- **M13** — +evidence: mkitem идемпотентен для folder, MessageException для файлов
  (`sFileExists`) — объясняет dedup-цикл до mkitem.
- **M18** — +evidence: dedup-цикл в корне промахивается (root Uri = файл проекта,
  FindModelFromFullPath) → `MessageException("file exists")` → с v0.4.5-fix
  `MODEL_CREATE_FAILED` (отчёт 30 §3 подтверждён декомпиляцией).
- **M23** — +evidence Class139 (orphan-window).
- **M-64** — обновлён: реализация Module.cs/ProjectArgs.cs (v0.4.5-fix), +Live.
- **PROTOCOL.md**: `MODEL_CREATE_FAILED` дополнен (MessageException-ветка); новый
  подраздел «Dedup в корне не работает» с практическим правилом для агентов.
- **INSTALL.md**: гонка Start/ProcessExit — «won't fix, документировано» (вместо
  «v0.4.5-кандидат»).

## 5. Известные ограничения (без изменений)

NOT_COVERED: M-12 live, M-37 (CanUndo), M-31 live, M-35/H-пред live, M-49 live,
mkitem-инъекция, Rail project_*. Форм2-механизм 1 (окно ленты) — интермиттент хоста;
механизм 2 (грязный предыдущий) устранён в пробе (отчёт 36). DST fall-back, ротация
bridge.log, rmitem — вне объёма (ТЗ_045 Приложение B).

## 6. Вердикт

v0.4.5 — PASSED по DoD ТЗ_045: build 0/0, C# 102/102, pytest 70, live A1/struct 53/53/
e2e 19/19 (BridgeVersion 0.4.5). Medium (M-64) закрыт классификацией, Low-1..3 закрыты,
Start/ProcessExit — won't fix документировано, реестры переклассифицированы по
Class139.method_24. Объём: ~45 строк кода + ~20 строк тестов (в рамках оценки ТЗ).
