# Changelog — RoburMcpBridge

Все заметные изменения моста. Полная история — отчёты в [reports/](reports/) (00–35) и
реестры тестов ([plugin-registry/RoburMcpBridge/TESTS.md](plugin-registry/RoburMcpBridge/TESTS.md),
[TRANSPORT_TESTS.md](plugin-registry/RoburMcpBridge/TRANSPORT_TESTS.md),
[LIFECYCLE_TESTS.md](plugin-registry/RoburMcpBridge/LIFECYCLE_TESTS.md)).

## v0.4.6 (2026-11-18) — аудит v0.4.5-fix: Stop/Start гонка, COMPLETED-семантика async, строгие типы (отчёт 38)

### CRITICAL
- **C1**: `Stop()` — если bootstrap-поток не завершился за 3000 мс (длинный синхронный
  Execute), cts больше не диспозится и `_bootstrapThread` не сбрасывается (exited-guard):
  живой `ServerLoopAsync` не падает с ObjectDisposedException, повторный `Start()` не
  плодит второй пайп-луп. Владение cts передано в finally `BootstrapAndServe`.
- **C2**: async-сбой санитайзера (`RESULT_SERIALIZATION_FAILED`) отдаёт
  `executionState: COMPLETED` (команда реально выполнилась — как в sync; `job.ExecutionState`
  теперь читается `SerializeJobStatus`, раньше было write-only поле).
- **C3**: `HandleRequest` — строгие типы: `protocolVersion`/`timeoutMs` принимаются только
  int/long (`Convert.ToInt32` принимал bool/string/дробные; симметрично L-1 v0.4.5).
- **C4**: `robur_get_active_project` — `timeout_ms=10000` согласован с `read_timeout=15 с`
  (раньше 240000: после BridgeOutcomeUnknown `_executeBusy` держался до 4 минут →
  BRIDGE_BUSY на повторных вызовах).

### WARNING
- **W5**: `WaitForPipeDrain()` удалён из `ProcessClientAsync` — синхронный FlushFileBuffers
  без таймаута ставил весь пайп-сервер навечно, если клиент не вычитал ответ (локальный DoS).
- **W6**: `UiDispatcher.Post` при OperationCanceledException возвращает `CANCELED` (не
  бросает) — ветка CLIENT_DISCONNECTED в HandleRequest стала достижимой.
- **W7**: `list_commands` — OperationCanceledException не глотается (остановка моста), прочие
  сбои GetTasks → честный UI_BUSY (раньше — ложный «ok, пустой каталог»); мёртвый
  catch (TimeoutException) удалён.
- **W8**: санитайзер — ключ IDictionary без `ToString()` на CAD-объекте (строка/примитив/
  Guid/Enum → значение, остальное → `[Тип]`; PROTOCOL-инвариант), усечение ключа по
  MaxStringLength; Array/IList не дублируют `[Truncated]`.
- **W9**: `CleanupDeadEntries` — временные IOException/UnauthorizedAccess больше НЕ
  переименовывают валидный `<pid>.json` живого экземпляра в `.corrupt.*`.
- **W10**: 5 методов с `InvalidOperationException("application host is not available")` →
  `BridgeUnavailableException` → `BRIDGE_UNAVAILABLE` (было `PLUGIN_EXECUTION_FAILED`).
- **W11**: `project.Model == null` — проверки в list_models (не завышать total) и
  create_model/create_folder (не передавать null в PluginCoreOps).
- **W12**: `--pid`/`--pipe` — mutually exclusive; `--pid <= 0` → parser.error.

### SMELL / реестры / тесты
- Реестры: один статус на ID (ТЗ_037 §2.5.5) в M23/M31/M35/M38/M49/M60; M-64..M-67 → M64..M67;
  M39 — L-12 (REPLACED BY M48) с корректной формулировкой регрессии; LIFECYCLE LC6 →
  NOT_COVERED (accepted limitation), LJ4 файл-референс, R7 +автотест; TRANSPORT шапка.
- Тесты: struct-проба +живое подтверждение; transport — сверка аргументов CancelIo/CloseHandle/
  ms, ветки partial write/written==0/ERROR_MORE_DATA/received==0/received>MAX; server —
  согласованность таймаутов get_active, happy-path bridge_status/open_project/create_project/
  create_folder, FakeBridge пишет read_timeout.
- Доки/мелкий код: INSTALL «Проверено на» актуализировано (edu v0.4.5), PROTOCOL TTL/
  BAD_REQUEST(пустой jobId)/PROJECT_CREATE_FAILED(CreateDirectory), server.py шапка без
  «НЕ ЗАПУСКАЛСЯ» + savedModels в docstring close_project, BridgeLog lock по приватному
  объекту (не typeof), SanitizeItemName без недостижимой проверки пробела, идемпотентное
  попадание create_folder без транзакции, BridgeConfig без unused using.

- Верификация: сборка 0/0, C# unit **107/107**, pytest **78**, live — см. отчёт 38.

## v0.4.6 (2026-11-19) — аудит v0.4.5-fix: Stop/Start гонка, COMPLETED-семантика async, строгие типы ([отчёт 38](reports/38_BRIDGE_V046_AUDIT_45FIX.md))

Кратко: **C1** Stop()/bootstrap — exited-guard (CTS-dispose/_bootstrapThread только при выходе потока,
владение dispose в finally BootstrapAndServe); **C2** async sanitizer-сбой отдаёт COMPLETED
(job.ExecutionState читается SerializeJobStatus); **C3** protocolVersion/timeoutMs — только int/long;
**C4** get_active timeout_ms=10000 (согласован с read_timeout=15 c). WARNING: WaitForPipeDrain удалён
(локальный DoS), UiDispatcher.Post возвращает CANCELED, list_commands — честный UI_BUSY/остановка,
санитайзер — ключи без ToString()/усечение с суррогатной проверкой/без дубля [Truncated],
CleanupDeadEntries не портит живые записи при I/O-ошибке, BridgeUnavailableException ×5,
project.Model == null, --pid/--pipe mutually exclusive + pid>0. SMELL: реестры (один статус на ID,
M64..M67, M39 по L-12), LIFECYCLE LC6/LJ4/R7, TRANSPORT шапка, INSTALL «Проверено на» + editions
wording, PROTOCOL TTL/BAD_REQUEST/PROJECT_CREATE_FAILED, server.py шапка/savedModels,
BridgeLog BridgeTraceLock, идемпотентный create_folder без транзакции, BridgeConfig.CurrentPid.
Верификация: сборка 0/0, C# unit **107/107**, pytest **78**, live A1/struct 55/55/e2e 19/19
(BridgeVersion 0.4.6).

 — MessageException от mkitem → MODEL_CREATE_FAILED + Low-косметика (ТЗ_045 + v0.4.5-fix, [отчёт 37](reports/37_BRIDGE_V045_MKITEM_CLASS139.md))

- **M-1 (Medium, перенесён в v0.4.5-fix)**: `MessageException` (mkitem/mkfolder:
  `sFileExists`, сбой UnlockWrite/UpdateModelsMasterStatus в finally — Class139.method_24)
  для `bridge_project_create_model`/`bridge_project_create_folder` →
  `MODEL_CREATE_FAILED`/`ModelCreateFailed`, не `PLUGIN_EXECUTION_FAILED`/
  `COMMAND_LOCKED_OR_REJECTED`. **v0.4.5-fix**: перехват перенесён из
  `ClassifyExecutionException` (там ветка недостижима — Robur оборачивает исключения
  [cmd] в `Exception0("Plugin executing exception: ...")`) в `Module.cs`
  (`ProjectCreateModelCore`/`ProjectCreateFolderCore`): флаг `inHostCreate` вокруг вызова
  PluginCoreOps + `ProjectArgs.TryFindMessageException` (цепочка InnerException и BaseType,
  по имени типа — сборка хоста не референсится) → `ProjectError` после orphan-cleanup
  (ProjectError из [cmd] НЕ оборачивается Exception0; orphan-cleanup и EndUpdate работают
  как раньше). Классификатор вне mkitem/mkfolder — стабильно
  `COMMAND_LOCKED_OR_REJECTED`.
- **L-1**: `bridge_client._parse` — `{"protocolVersion": true}` отклоняется (bool; `True == 1`
  в Python раньше проходил проверку) → `BridgeProtocolError`.
- **L-2**: `ErrorTypeForCode`: `INVALID_ARGS` → `InvalidArguments`,
  `BRIDGE_UNAVAILABLE` → `BridgeUnavailable` (раньше — общий `CommandError`).
- **L-3**: `RegistryManager.PublishEntry` — `Process.GetCurrentProcess()` в `using`
  (native-handle `StartTime` не висит до финализатора).
- **won't fix**: гонка `Start()`/`ProcessExit` — переформулирована в INSTALL.md как known
  limitation (v0.4.4-fix #5 частично закрывает token-проверками; остаточное окно —
  микросекунда между `new Thread(...)` и `Start()`).
- **Реестры (Class139.cs evidence, Decompilation 16.0.62.12)**: M12 — единый статус
  **NOT_COVERED** (требование про живой негативный путь; orphan-window подтверждён
  декомпиляцией, PASSED-инспекция учтена в M23), M13/M18/M23 — evidence
  Class139.method_24 (mkitem идемпотентен для folder, бросает MessageException для
  файлов; dedup-цикл в корне промахивается — root Uri = файл проекта); новые
  M-64 (перенос)/M-65/M-66/M-67.
- **Доп. unit-тесты v0.4.5-fix**: Test_V045_Sanitize_DictionaryBytesBudget (100×10KiB
  ключей IDictionary → бюджет по keyStr), Test_V045_ResolveTemplate_RelativeWithoutExtension
  (`sub\Road` → `sub\Road.zip`; провал к cwd исключён). server.py INSTRUCTIONS/
  docstring: дедуп `<name>(1)` — внутри папок; занятое имя в КОРНЕ → `MODEL_CREATE_FAILED`.
  Live (struct-проба): дубль в корне → `MODEL_CREATE_FAILED` (живое подтверждение M-64).
- Верификация: сборка 0/0, C# unit **107/107**, pytest **70**
  (+test_protocol_version_true_is_protocol_error); live — см. отчёт 37.

## v0.4.4 (2026-11-16) — аудит v0.4.3 (ТЗ_044, отчёт 35)

### High
- **H-1**: `ResolveTemplate` — folder-относительные пути с разделителями резолвятся
  с containment-страховкой: `..\..\evil.zip` и `sub/../evil.zip` (выход за доверенный
  каталог) → null, `sub/Road.zip` внутри — абсолютный путь.
- **H-2**: `CloseProjectsCore` вынесен internal static и покрыт unit-тестами вне Robur
  (`FakeModelProject : ModelProject` + `FakeHost : IApplicationHost` — ctor
  `Project(string)` требует `ApplicationHost.CreateProjectImp`): ровно один
  `projects.Add` на итерацию (регрессия двойного Add), `modelSaveFailed` → break
  (не доходим до Close()), `anyChanges` фиксируется до веток continue;
  `host == null` → `BridgeUnavailableException`.
- **H-3**: `bridge_client` — после `ERROR_IO_PENDING` запрос у ядра: ЛЮБОЙ сбой
  завершения записи → `PipeWritePartial` (outcome unknown, повтор недопустим), не
  `PipeWriteError` (retry). Попутно пойман реальный баг: `_complete` использовал
  `win32api.GetLastError()` без `import win32api` — NameError при WAIT_FAILED
  (изолированные тесты T-1).
- **H-4**: `SanitizeObjectRecursive` — строки длиннее `MaxStringLength` усекаются ПО
  СИМВОЛАМ (charLimit) с проверкой суррогатной пары на границе (одинокий высокий
  суррогат не остаётся — строгий UTF-8 больше не ломается). Контракт M-2 изменён:
  70K ASCII → len = Bytes = 65547 (65536 + маркер), не 70000.

### Medium
- **M-1**: `SerializeJobStatus` — State читается ОДИН раз (`Volatile.Read`, раньше 4
  независимых чтения давали разорванные поля при переходе Queued→Running→Done);
  сериализация ответа job_status в try/catch → `RESULT_SERIALIZATION_FAILED` с
  requestId и executionState (переполнение `MaxJsonLength` больше не
  `INTERNAL_ERROR` с `requestId: null`).
- **M-2**: `BelongsToDirDirect` — хвостовые `\`/`/` в uri папки снимаются.
- **M-3**: `SanitizeItemName` для create_model/create_folder: путь-разделители, `:`,
  reserved-имена, хвостовые точки отклоняются (INVALID_ARGS), не заменяются.
- **M-4**: бюджет санитайзера — byte[] считается как b64; Array/IList — mid-loop
  break при исчерпании бюджета; `list_commands` сериализация в try/catch.
- **M-5**: `Stop()` — Join без lock (lock-inversion), `UnpublishEntry` — гонка
  bootstrap-потока устранена.
- **M-6**: `bridge_client` — `WAIT_FAILED` → явная ошибка (не блокирующий
  `GetOverlappedResult`); гонка CancelIo — операция успела завершиться, байты
  валидны; `read_timeout=0.0` валиден (`or` подменял его дефолтом).
- **M-7**: resource leaks — `WindowsIdentity`/`MemoryStream` в using, `Task.Delay`
  с токеном и linked CTS для timeoutTask.

### Low / docs
- **L-19**: `bridge_project_activate_item` — активация не подтвердилась (ни план-слой,
  ни окно) → `ACTIVATE_FAILED` по контракту PROTOCOL M5 (раньше ok с `via: "opened"`).
- **L-16/L-17**: INSTRUCTIONS — плоский `<name>.rbprojx` убран (подпапка-конвенция);
  `robur_create_model` — только `dtm`/`application/dwg` в описании.
- **L-6**: `diagnostic` прокидывается в `BuildErrorResponse` при
  `INVALID_ARGS`/`TOO_MANY_ARGS`. **L-8**: `DefaultProjectDirectory == null` →
  `BRIDGE_UNAVAILABLE`. **L-9**: `locationUri` переиспользуется. **L-10**: Trim
  снимает UTF-8 BOM. **L-11**: `BridgeTrace.Write` под lock.
- **L-4**: дубль блока «Патч по аудиту v0.4.2» в CHANGELOG удалён. **L-5**: заголовок
  PROTOCOL.md → v0.4.4. **L-7**: хардкод `.rbprojx` задокументирован. **L-12/L-13**:
  TESTS.md — M39 REPLACED, M2 = 13 тулзов. **L-14**: TEST_RESULTS.md — актуальные
  имена пайпа/модуля. **L-15/L-18**: PROTOCOL.md — обязательные поля разделены;
  `project_tools` покрывает `bridge_project_close`. **L-1**: DST в проверке
  PID reuse — Won't fix, задокументировано (INSTALL/PROTOCOL).

### Тесты (T-1..T-3)
- **T-1**: `test_transport_w12.py` переработан — стабы win32 в фикстуре через
  `monkeypatch.setitem(sys.modules)` (без top-level pywin32; коллекция pytest на
  не-Windows не ломается), строгий порядок `CancelIo → GetOverlappedResult(TRUE) →
  CloseHandle` с проверкой `wait=True` и `hEvent`; +3 теста H-3/M-6.
- **T-2**: `FakeBridge(wrap_in_envelope=True)` — конверт только для sync execute;
  граничные тесты: `validate_args` напрямую (NaN/Inf — MCP-транспорт приводит их к
  null до тулзы), >64 args, пустые/пробельные job_id/path/name; проверки возврата
  данных в project-tools тесте.
- **T-3**: `delenv` в from_env-тесте; `_default_is_alive` (psutil-стабы: совпадение/
  разница времени старта, Error); `resolve_pipe_name("4242")` (в реестре и вне);
  async/jobId/timeoutMs в payload; исчерпание deadline при повторных
  `PipeWriteError` → `BridgeUnavailable`; `read_timeout=0.0`.

### Патч v0.4.4-fix (ревью финального плана; закрытие расхождений аудита 35 — [отчёт 36](reports/36_BRIDGE_V044FIX_AUDIT_35.md))

- **#1** `CloseProjectsCore`: `entry["savedModels"]` в КАЖДОЙ записи ответа (поле
  отсутствовало в основном пути).
- **#2** `BelongsToDirDirect`: пустой rest (папка == baseDir) → false — папка не ребёнок
  самой себе.
- **#3** Санитайзер IDictionary: бюджет ДО каждой записи + байты ключа в бюджет; контракт
  N17 уточнён (глобальный бюджет включает сам словарь → Max-1 записей из Max+1).
- **#4** `SanitizeItemName`: reserved base до первой точки (`CON.tar.gz` → err).
- **#5** ServerLoopAsync: token-проверки перед `_activePipe = pipe` (dispose+break) и перед
  `PublishEntry()` (мёртвая запись не публикуется при Stop()).
- **#10/#6** `ResolveTemplate`: folder-относительная ветка — вариант «+.zip» и `return null`
  (не проваливаться в cwd-разрешение).
- Тесты: T-A1 (requestId в failure-ответе job_status, длинный ErrorMessage), T-A3
  (root-фейк рефлексией по типу IProjectModel + savedModels-проверка), T-A4/T-A5,
  T-A7 (probe: rethrow_timeout для негативных create, честные SKIP по Form2).
- Гигиена struct-пробы: close-уборка в конце (проба оставляла грязные проекты — 5
  SaveRequest-диалогов при закрытии Robur, наблюдение пользователя) + `close_quietly()`
  перед КАЖДЫМ create. **Находка: ВТОРОЙ механизм Form2-зависаний create — ГРЯЗНЫЙ
  предыдущий проект** (авто-закрытие при CreateProject показывает SaveRequest-диалог;
  первый механизм — окно ленты — остаётся интермиттентом, PROTOCOL «Механизм 1»);
  с close-перед-create create идёт 6.7–10 с (было 97 с/таймаут), struct-прогон 53/53
  без единого SKIP. PROTOCOL.md «Механизм 2».

### Верификация
Сборка 0/0 (CheckBanners OK); C# unit `ProjectToolsTests` **97/97**; pytest **69 PASSED**;
live edu 16.0.62.12 (финальный раунд v0.4.4-fix DLL): struct **53/53 PASSED** (H-2 v0.4.2
ok, close-уборка closed=1 + savedModels live), e2e **19/19**; ранее: A1 PASSED (0.4.4), L-6
live-подтверждён, kill → перезапуск: stale `20940.json` удалён мостом при старте (отчёт 35).

## v0.4.3 (2026-11-15) — bridge_project_close: headless-закрытие проекта (запрос пользователя)

- **Новая команда/tool**: `bridge_project_close` / `robur_close_project` (Tools 13) — закрывает
  **ВСЕ открытые проекты** без участия человека (коррекция: create/open оставляют прежние
  открытыми — закрывался только активный, остальные висели). Для каждого с `Modified` —
  сначала `Save()`, затем каждая изменённая МОДЕЛЬ проекта — `Save(false)` (Project.Save()
  не сохраняет произвольные изменённые модели — без этого шага Close() открывает
  SaveRequest-диалоги по каждой грязной модели, наблюдение пользователя: 2 запроса).
  Ответ `{closed, saved, failed, total, projects: [{..., savedModels}]}`. Патч аудита
  v0.4.3: проверка возврата `mp.Save()`; non-ModelProject не закрывается (см.
  PROTOCOL.md). Поведение IProjectImp.Close() подтверждено декомпиляцией Class285
  (Topomatic.Robur): Close() → CanClose(), без SaveRequest() — диалоги v0.4.2 были из
  UI-авто-закрытия при create, не из нашего Close().
- Ответ: `{closed, saved, hadChanges}`; коды: `PROJECT_NOT_OPENED`, `SAVE_FAILED`
  (сбой сохранения — проект НЕ закрывается), `PROJECT_CLOSE_FAILED` (новый).
- Live (edu 16.0.62.12): close с несохранёнными изменениями → saved=true; переоткрытие
  проекта подтверждает сохранённые узлы (папка + модель); повтор → `PROJECT_NOT_OPENED`.
  Замечание: ProjectList в edu содержит 1 проект — open/create автоматически закрывают
  предыдущий; накопление открытых возникает в UI-сеансах — close-all покрывает и его.
- Allowlist: +`bridge_project_close` (13 UID).

## v0.4.2 (2026-11-15) — исправление находок аудита v0.4.1 (ТЗ v0.4.2, отчёт 33)

### High
- **H-1**: `SanitizeObjectRecursive` — усечение много-байтовых строк ПО СИМВОЛАМ
  (`Math.Min(s.Length, MaxStringLength)`); раньше `Substring(0, 65536)` на строке короче
  65536 символов (40000 кириллицы = 80000 байт) бросал `ArgumentOutOfRangeException` →
  `RESULT_SERIALIZATION_FAILED` на выполненной команде.
- **H-2**: `IsInsideDirOrEqual` — сценарий 3.6 «folder уже оканчивается на имя проекта»
  больше не ломается containment-страховкой (равенство легально); `IsInsideDir` — строгое
  (шаблоны), не тронуто.

### Medium
- **M-1**: `backupPath` считается от ФАКТИЧЕСКОЙ папки проекта (`<folder>/<name>.~backup`),
  а не от папки-родителя; документировано — `backupPath` ожидаемый, фактический `~backup`
  появляется после сохранения (Robur).
- **M-2**: reserved-имена Windows отсекаются и с расширением (`CON.txt`, `com1.zip` —
  Windows резолвит в устройство).

### Low
- **L-1/L-2**: очистка `_activePipe` до continue и поглощение `waitTask` после таймаута
  `WaitForConnection` (stale-ссылка/unobserved exception).
- **L-3**: консервативность `state.Bytes` при усечении — комментарий.
- **L-4**: `nameChanged` — только санитизация; Trim пробелов не считается (PROTOCOL).
- **L-5**: `activate_item` — `opened` → `newlyOpened` («открыто этим вызовом») + новое поле
  `isOpen` (фактическое состояние после активации).
- **L-6**: INSTALL header v0.4.2. **L-7**: отклонение H-1 v0.4.1 (GetChildBaseDir(root)
  = DirectoryUri, компенсировано BelongsToDirDirect) зафиксировано как эквивалент ТЗ.
- **L-8**: live-проба двух dwg в одной папке — оба окна активируются раздельно
  (`editorWindowActivated=true` ×2); опасение аудита по хостовому GetWindowUid не
  подтвердилось.

### Инфраструктура
- Проверка баннеров версий: `scripts/check_banners.py` (баннер каждого .cs = BridgeVersion);
  подключена к сборке (csproj Target `CheckBanners`) и к git pre-commit hook. Рассинхрон
  баннеров возникал дважды (v0.4.0/v0.4.1) — цель поймала реальный случай на первой же
  сборке v0.4.2.
- **NormalizeClientPath** (live-находка): клиентские пути с удвоенными бэкслешами
  ("C:\a\\b") роняли net48 `Path.GetFullPath` (`ArgumentException` →
  `PLUGIN_EXECUTION_FAILED`); схлопывание серий \ и / в один \, UNC-префикс
  (ровно два ведущих) сохраняется. C# unit: 8 кейсов (двойные/нормальный/forward/
  UNC-«перестарание»/null/пустая/граничные).

### Патч по аудиту v0.4.2 (ТЗ v0.4.3-патч, отчёт 33 addendum)
- **M-1**: reserved-имена с несколькими точками (`CON.tar.gz`, `COM1.a.b`) — base до
  первой точки (`GetFileNameWithoutExtension` давал «CON.tar» и промахивался).
- **M-2**: в бюджет санитайзера — ФАКТИЧЕСКИЙ вклад входа (`state.Bytes += byteCount`);
  много-байтовые строки 32–64K символов больше не недооцениваются (бюджет получал +65536
  при фактических 80–131 KB).
- **L-1**: маркер `[Truncated]`/`Truncated=true` — только при РЕАЛЬНОМ усечении по
  символам (`charLimit < s.Length`); для много-байтовых строк ≤ MaxStringLength данные
  полны и не помечаются усечёнными.
- **L-2**: `Directory.CreateDirectory` → `PROJECT_CREATE_FAILED` с деталями (сбой ФС).
- **UNC edge**: 4+ ведущих бэкслешей → ровно два; 1 ведущий (rooted) — без изменений.

### Верификация
Сборка 0/0 (CheckBanners OK); pytest 54 PASSED (+test_activate_item_newly_opened_flag,
+test_close_project_passes_through); C# unit `ProjectToolsTests` 22/22 (много-байтовые
строки, IsInsideDirOrEqual, NormalizeClientPath 8+6 кейсов, reserved-многоточечный,
байтовый бюджет); live edu 16.0.62.12 — A1, struct 46 PASS (H-2 live — Form2-зависим),
e2e 19/19.

## v0.4.1 (2026-11-15) — аудит v0.4.0 + 3.6 (ТЗ v0.4.1, отчёт 32)

### High (H-1…H-5)
- **H-1**: принадлежность каталогу — только ПРЯМЫЕ дети (`BelongsToDirDirect`; у корня
  DirectoryUri матчит и вложенных — M1 в корне возвращал вложенную папку как existing,
  orphan-diff снимал всё дерево).
- **H-2**: вложенность 3+ уровней подтверждена live (list_models видит все уровни,
  pathid round-trip, дедуп во вложенной папке).
- **H-3**: PROTOCOL/INSTRUCTIONS/INSTALL — новый путь
  `<folder>/<sanitizedName>/<sanitizedName>.rbprojx` после `TIMED_OUT_RUNNING` (агент не
  найдёт проект по старому пути и создаст дубль). **Breaking change:**
  `bridge_project_open` со старым путём `<folder>/<name>.rbprojx` → `PROJECT_NOT_FOUND`.
- **H-4**: санитизация имени проекта — сегменты `.`/`..` и зарезервированные имена
  Windows → INVALID_ARGS; недопустимые символы → «_»; хвостовые точки/пробелы → «_»;
  длина > 100 → INVALID_ARGS; containment `<folder>/<sanitizedName>` (страховка).
- **H-5**: `PATH_TOO_LONG` — путь до `.rbprojx` > 200 (net48, long path не гарантирован).

### Medium (M-1…M-11)
- **M-1**: кумулятивный бюджет санитайзера `MaxSerializedBytes` (512 KiB, UTF-8 байты
  строк).
- **M-2**: `EndUpdate` в finally обёрнут (сбой не маскирует исходное исключение).
- **M-3**: пост-проверка `ModelType=="folder"` в create_folder.
- **M-4**: `bridge_env` отдаёт `projectFolderConvention` + `projectNameSanitized`.
- **M-5**: расширенный ответ create: `requestedName`, `sanitizedName`, `nameChanged`,
  `projectFolder`, `folderExisted`, `backupPath`.
- **M-8**: существующая непустая подпапка → `PROJECT_FOLDER_CONFLICT`.
- **M-11**: `BeginUpdate` при `ActionIsExecuting` → `UI_BUSY`.
- M-6/M-7/M-9/M-10: covered (санитизация+конфликт, лимиты, доки, pathid round-trip).

### Low (L-1…L-7)
- **L-1**: `RegistryPathId` — `TrimEnd('/')`; **L-2**: относительный путь шаблона — от
  `InstalledTemplatePath`; **L-3**: `~backup` не удаляется при удалении проекта —
  задокументировано; **L-6**: маркер `[Truncated]` в классификаторе; **L-7**: заголовки
  v0.4.1. L-4 (undo history) — live-проверка; L-5 — комментарий.

### BridgeServer
- **H-пред (v0.4.0 H3, остаток)**: deadlock после 3 неудачных публикаций реестра устранён —
  таймаут `WaitForConnection` (30 с) возвращает цикл на повтор `PublishEntry`.

### Верификация
Сборка 0/0; pytest 52 PASSED; C# unit `ProjectToolsTests` 11/11; live на edu 16.0.62.12 —
A1 PASSED, struct-проба расширена (H-1/H-2/H-4/H-5/M-3/M-8/M-10), e2e 19/19.

### Breaking change
`bridge_project_open` со старым путём `<folder>/<name>.rbprojx` (без подпапки) →
`PROJECT_NOT_FOUND` — конвенция подпапки 3.6. См. PROTOCOL.md «Зависание в UI».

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
