# Отчёт 38 — v0.4.6: аудит v0.4.5-fix (Stop/Start гонка, COMPLETED-семантика async, строгие типы, санитайзер-ключи)

**Файл:** `reports/38_BRIDGE_V046_AUDIT_45FIX.md`
**Дата:** 2026-11-19
**ТЗ:** аудит релиза v0.4.5-fix (коммит `20862db`, отчёт 37) + v0.4.6-fix (аудит текста v0.4.6)
**Машина:** Windows 11, Robur edu 16.0.62.12, .NET SDK 8.0.428
**Коммиты:** `6c39769` (v0.4.6: аудит v0.4.5-fix — C1–C4/W5–W12/SMELL),
`5141448` (v0.4.6-fix: аудит v0.4.6 — WARNING 2–5, SMELL 6–9 + unit-тесты; отчёт 38 в том же коммите),
`a93f706` (v0.4.6-fix раунд 2: строгие типы изолированы в IsStrictInteger, кейс суррогата/коллизии
переработан, реестры унифицированы), `aef555b` (v0.4.6-fix раунд 3: SMELL 6 — SuffixNext в локальный
словарь ветки IDictionary, store под базой, surrogate-безопасная обрезка с резервом « #5000»)

---

## 1. Что сделано

### CRITICAL

| ID | Суть | Файл | Evidence |
|---|---|---|---|
| C1 | `Stop()`: если bootstrap-поток не завершился за 3000 мс — cts НЕ диспозится и `_bootstrapThread` НЕ сбрасывается (exited-guard): живой `ServerLoopAsync` не падает с ObjectDisposedException, повторный `Start()` не плодит второй пайп-луп. Владение `cts.Dispose()` передано единственному владельцу — finally `BootstrapAndServe`; переживший Stop() поток сам снимает себя с учёта (`_bootstrapThread = null` в finally) | BridgeServer.cs (Stop/BootstrapAndServe) | `Code inspection (bridge)` — unit-теста гонки нет (воспроизведение требует точного тайминга) |
| C2 | async-сбой санитайзера (`RESULT_SERIALIZATION_FAILED`) отдаёт `executionState: COMPLETED` — команда реально выполнилась (sync-семантика); `job.ExecutionState` (раньше write-only) читается `SerializeJobStatus`: `State==Done \|\| ExecCompleted → COMPLETED` (дефолт −1 legacy-объектов не даёт FAILED) | BridgeServer.cs (StartAsyncJob, SerializeJobStatus) | `Code inspection (bridge)` + `Automated test (C# unit)` (M-1 фикстуры обновлены: `ExecutionState = ExecCompleted`) |
| C3 | `HandleRequest`: строгие типы — `protocolVersion`/`timeoutMs` принимаются только int/long (`Convert.ToInt32` принимал bool/string/дробные); симметрично L-1 v0.4.5. Тип/диапазон timeoutMs изолированы в `ValidateTimeoutMs` (internal static, раунд 4) | BridgeServer.cs (HandleRequest, ValidateTimeoutMs) | `Code inspection (bridge)` + `Automated test (C# unit)` (Test_V046_HandleRequest_StrictTypes ×10 — IsStrictInteger ×7 без allowlist-зависимости + ValidateTimeoutMs ×4 + e2e ×3, M68) |
| C4 | `robur_get_active_project`: `timeout_ms=10000` согласован с `read_timeout=15 с` (раньше 240000: после BridgeOutcomeUnknown `_executeBusy` держался до 4 минут → BRIDGE_BUSY) | robur_mcp/server.py | `Code inspection (client)` + `Automated test (pytest)` (test_get_active_project_uses_consistent_timeouts + kwargs-проверки в project_tools) |

### WARNING

| ID | Суть | Файл | Evidence |
|---|---|---|---|
| W5 | `WaitForPipeDrain()` удалён из `ProcessClientAsync` — синхронный FlushFileBuffers без таймаута ставил весь пайп-сервер навечно при клиенте, не вычитавшем ответ (локальный DoS) | BridgeServer.cs | `Code inspection (bridge)` |
| W6 | `UiDispatcher.Post` при OperationCanceledException возвращает `CANCELED` (не бросает) → ветка CLIENT_DISCONNECTED в HandleRequest достижима; `Invoke<T>` при CANCELED бросает `OperationCanceledException` (v0.4.6-fix CRITICAL 1: иначе list_commands ловил её как BridgeUnavailableException → UI_BUSY) | UiDispatcher.cs | `Code inspection (bridge)` |
| W7 | `list_commands`: OperationCanceledException не глотается (остановка моста), прочие сбои GetTasks → честный UI_BUSY (раньше ложный «ok, пустой каталог»); мёртвый `catch (TimeoutException)` удалён; дублирующие catch слиты (SMELL 6) | BridgeServer.cs | `Code inspection (bridge)` |
| W8 | Санитайзер: ключ IDictionary — без `ToString()` на CAD-объекте (строка/примитив/**decimal**/Guid/Enum → значение, DateTime → «o», остальное → `[Тип]`); усечение строки/ключа — общий `TruncateStringSafe` с суррогатной проверкой на границе; Array/IList не дублируют `[Truncated]` | BridgeServer.cs | `Code inspection (bridge)` + `Automated test (C# unit)` (Test_V045_Sanitize_DictionaryBytesBudget ×2 + Test_V046_Sanitize_Keys ×6 — decimal/DateTime/CAD-ключ/суррогат/коллизии, M70) |
| W9 | `CleanupDeadEntries`: временные IOException/UnauthorizedAccess НЕ переименовывают валидный `<pid>.json` живого экземпляра в `.corrupt.*` | RegistryManager.cs | `Code inspection (bridge)` |
| W10 | 5 методов с `InvalidOperationException("application host is not available")` → `BridgeUnavailableException` → `BRIDGE_UNAVAILABLE` (было `PLUGIN_EXECUTION_FAILED`) | Module.cs | `Code inspection (bridge)` |
| W11 | `project.Model == null`: list_models не завышает total (пустой корень не добавляется); create_model/create_folder → `MODEL_CREATE_FAILED` вместо передачи null в PluginCoreOps | Module.cs | `Code inspection (bridge)` |
| W12 | `--pid`/`--pipe` — mutually exclusive; `--pid <= 0` → parser.error (0 молча игнорировался, −1 уходил в поиск трубы) | robur_mcp/server.py | `Code inspection (client)` |

### v0.4.6-fix (аудит текста v0.4.6)

| # | Суть | Файл |
|---|---|---|
| fix 1 | Возврат `CANCELED` из `Post` сломал reachability: `Invoke<T>` при CANCELED бросает `OperationCanceledException` (list_commands честно репортит остановку), `WaitForUiReady` проверяет `readyStatus == CANCELED → return false` (без 500 мс-задержки) И временные ошибки UI снова глотаются (найдено live: «MainForm handle is not created yet» ронял bootstrap — catch восстановлен) | UiDispatcher.cs, BridgeServer.cs |
| fix 2 | SerializeJobStatus: `State==Done \|\| ExecCompleted → COMPLETED` (legacy-объекты с дефолтом ExecutionState=−1 не дают ложный FAILED) | BridgeServer.cs |
| fix 3 | Ключи IDictionary: decimal/DateTime — значения (IsPrimitive == false), DateTime «o»; усечение ключа — через `TruncateStringSafe` (суррогатная пара на границе) | BridgeServer.cs |
| fix 4 | SMELL: cts dispose — единственный владелец finally BootstrapAndServe; `_bootstrapThread = null` в finally переживший поток; слияние дублирующих catch list_commands; create_folder — идемпотентное попадание без транзакции (existing-ветка → ранний return), удалены избыточные existingNode/existing; баннер-примечания BridgeLog/UiDispatcher актуализированы; `BridgeConfig.CurrentPid` (кешированный) вместо 5×`GetCurrentProcess().Id` | BridgeServer.cs, Module.cs, BridgeLog.cs, UiDispatcher.cs, BridgeConfig.cs, RegistryManager.cs |

---

## 2. Verification (финальные прогоны v0.4.6-fix раунд 3, 2026-11-19, pid 15952 — DLL после ВСЕХ правок, коммит aef555b)

| Проверка | Команда / источник | Результат | Evidence |
|---|---|---|---|
| Сборка моста | `dotnet build RoburMcpBridge.csproj -c Debug` | 0/0 (DLL 0.4.6 в `Out\Bin`; баннеры 12 × v0.4.6 — check_banners OK) | `Automated` |
| Сборка тестов | `dotnet build ProjectToolsTests.csproj -c Debug` | 0/0 | `Automated` |
| C# unit | `ProjectToolsTests.exe` | **131/131 PASSED**, exit 0 — фактический вывод: `PASSED: 131/131, FAILED: 0`.
  Состав (v0.4.6-fix, все раунды): +10 строгие типы (IsStrictInteger ×7 без allowlist-зависимости + e2e
  HandleRequest ×3: timeoutMs строкой/true → INVALID_ARGS «must be an integer», int → reaches range check),
  +3 SerializeJobStatus (Done+дефолт −1 → COMPLETED; Error+ExecCompleted → COMPLETED; ExecFailed → FAILED),
  +6 ключи IDictionary (decimal/DateTime значениями; CAD-ключ через ThrowingToStringKey → [Тип]; суррогатная
  пара на границе — строгий UTF8; коллизия усечённых ключей → уникализация), +1 UiDispatcher-CANCELED
  (Test_V046_UiDispatcher_Canceled, фейковый ISynchronizeInvoke — паттерн U1-a/b/c). Состав Test_V045 ×4 —
  без изменений с v0.4.5-fix | `Automated test (C# unit)` (свежий лог) |
| pytest | `python -m pytest test_transport_w12.py test_bridge_client.py test_server.py -q` | **78 passed** — фактический вывод `78 passed in 1.84s` (последний прогон) | `Automated test (pytest)` (свежий лог) |
| Live A1 | `tests/pipe_integration_client.py` | PASSED — фактический вывод: `A1 pipe-проверки PASSED` (pid 15952, BridgeVersion 0.4.6) | `Live (probe)` |
| Live struct | `tests/python/project_struct_probe.py` | **55/55 PASSED** — фактический вывод: `PASSED: 55, FAILED: 0`; `M-64: дубль в корне -> MODEL_CREATE_FAILED :: MODEL_CREATE_FAILED/COMPLETED`; `close: уборка — closed=1, savedModels` — прогон на ФИНАЛЬНОЙ DLL (pid 15952, коммит aef555b, после ВСЕХ правок) | `Live (probe)` |
| Live e2e | `tests/python/mcp_e2e_probe.py` | **19/19 PASSED** — фактический вывод: `PASSED: 19, FAILED: 0` (pid 15952, финальная DLL) | `Live (probe)` |

Поймано live-приёмкой: первый деплой v0.4.6 ронял bootstrap («MainForm handle is not created yet») —
`WaitForUiReady` потерял catch временных ошибок UI при рефакторинге CANCELED; восстановлено, деплой
повторён (см. v0.4.6-fix 1).

---

## 3. Реестры/доки (SMELL 13/15)

- **TESTS.md**: один статус на ID (M23/M31/M35/M38/M49/M60 — live-аспекты в evidence);
  M-64..M-67 → M64..M67; M39 — L-12 (REPLACED BY M48) с корректной формулировкой регрессии;
  шапка: дата **2026-11-19**, унифицированный список статусов (REPLACED — допустимая пометка;
  live-аспекты — в Evidence, не в Статусе).
- **LIFECYCLE_TESTS.md**: LC6 ACCEPTED LIMITATION → NOT_COVERED (accepted limitation в
  evidence); LJ4 файл-референс Module.cs → BridgeConfig.cs/BridgeServer.cs; R7 +автотест
  test_default_is_alive_different_start_time_is_dead.
- **TRANSPORT_TESTS.md**: шапка актуализирована; **T2** переформулирован без
  WaitForPipeDrain (WriteAsync+FlushAsync + закрытие — v0.4.6 W5); шапки всех трёх
  реестров несут единый список статусов (v0.4.6-fix SMELL 13). LC6 — NOT_COVERED
  (accepted limitation в Evidence; формулировка ACCEPTED LIMITATION из ТЗ_038_1 §1.3
  унифицирована в NOT_COVERED по списку ТЗ_037 §2.5.5). Удаление «BLOCKED (лицензия)»
  из INSTALL.md — прямая инструкция пользователя (2026-11-14/15, editions wording
  rule), не внешнее правило ТЗ — сохраняется.
- **INSTALL.md**: таблица «Проверено на» — edu v0.3.8.1 → **v0.4.5/0.4.6**; удалена
  «BLOCKED (лицензия)» формулировка (editions wording rule).
- **PROTOCOL.md**: TTL — CleanupExpiredJobs также в StartAsyncJob; BAD_REQUEST +пустой
  jobId +строгие типы protocolVersion; PROJECT_CREATE_FAILED +CreateDirectory-сбой.
- **server.py**: шапка без «НЕ ЗАПУСКАЛСЯ. UNVERIFIED» (в проде с v0.3.7); docstring
  robur_close_project +savedModels; INSTRUCTIONS — дедуп только в папках (корень →
  MODEL_CREATE_FAILED).

## 4. NOT_COVERED (осознанно, без изменений)

M-12 live, M-37, M-31 live, M-35/H-пред live, M-49 live, mkitem-инъекция,
ProjectModel.GetChilds, Rail project_*, C1 (unit-тест гонки Stop/Start), DST fall-back,
ротация bridge.log, rmitem. **Code inspection only (v0.4.6, теперь закрыто unit после
v0.4.6-fix — см. M68–M70):** строгие типы HandleRequest (C3), ExecutionState (C2),
ключи IDictionary (W3/W8/SMELL 9). **W6 закрыт unit** (Test_V046_UiDispatcher_Canceled: фейковый ISynchronizeInvoke —
паттерн U1-a/b/c; Post при отменённом token → CANCELED). **Остаются Code inspection
only:** W7/Invoke<T> (идёт через 2-арговый Post → ResolveSync — ApplicationHost
недоступен вне Robur; механика CANCELED покрыта W6-тестом), W2 (OCE-rethrow в
ProcessClientAsync), C1 (гонка Stop/Start), W9 (CleanupDeadEntries), W10 (5 ×
BridgeUnavailableException), W11 (project.Model null).

## 4.1 Раунд 3 (повторный аудит — SMELL 6 + реестры)

- **SMELL 6**: уникализация коллидирующих ключей IDictionary — счётчик следующего
  суффикса в `SanitizeState.SuffixNext` (O(1) вместо O(N²) при 5000 коллизий); основа
  обрезается до `MaxStringLength − 4` перед суффиксом (ключ+суффикс не превышают лимит).
- **Реестры**: M23/M31/M35/M49/M60 — скобки «(live-аспект NOT_COVERED)» перенесены из
  Статуса в Evidence (Статус = PASSED); заголовок секции TESTS.md → «M1–M71»; M59 —
  без формулы (состав по строкам реестра); LIFECYCLE/TRANSPORT шапки дат → 2026-11-19;
  TRANSPORT — правило статусов синхронизировано с TESTS/LIFECYCLE.
- Live (pid 30176 → финальный прогон на pid 15952, DLL с SMELL 6): A1 PASSED,
  struct **55/55**, e2e **19/19** — полный цикл на финальной сборке.

## 4.2 Раунд 4 (повторный аудит — SMELL 1/2 + PROTOCOL/INSTALL)

- **SMELL 1**: raw-строки в test_server.py (`r"C:\p.rbproj"`, `r"C:\Projects"`) —
  `` в обычной строке давала BEL в значении, отправляемом мосту.
- **SMELL 2**: `--pid`/`--pipe` валидация вынесена в `_resolve_pipe_target` (server.py) —
  unit-тесты ×5 (pid положительный/0/-1/SystemExit, конфликт mutually exclusive, pipe);
  W2 — сверка аргументов `Wait`/`CancelIo`/`CloseHandle` (ms=1000, pipe-handle, event —
  симметрично W1).
- **Доки**: PROTOCOL — развесклена склеенная строка таблицы (`PROJECT_CREATE_FAILED` ||
  `PROJECT_NOT_TRUSTED`), шапка v0.4.6, GetProcessTimes → won't fix, ERROR-состояние async
  + «COMPLETED при RESULT_SERIALIZATION_FAILED» (v0.4.6 C2); INSTALL — шапка/таблица
  «Проверено на» → v0.4.6 (отчёты 25–38).
- **SuffixNext (повтор)** — закрыт ранее (aef555b): локальный словарь ветки IDictionary,
  store под базой, surrogate-безопасная обрезка с резервом « #5000» — у аудитора был
  срез коммита 5141448.

## 4.3 Раунд 5 (аудит struct-пробы — H-2 fall-through)

- **H-2 (v0.4.2) блок**: после записи FAIL по реальной ошибке create (не COMMAND_TIMEOUT)
  выполнение проваливалось в disk_ok-логику — ложный `SKIP ... COMMAND_TIMEOUT` при
  `PROJECT_CREATE_FAILED`/`PROJECT_NOT_TRUSTED` или второй противоречивый PASS при уже
  существующей папке. Исправлено: disk_ok/SKIP-ветка перенесена в `else:` (diff аудита
  принят); H-4 road:<ts> блок проверен — уже имел корректную if/else структуру.
- Live: struct-проба 55/55 после фикса (pid 15952; H-2 v0.4.2 прошёл через ok-ветку).

## 5. Вердикт

v0.4.6 — PASSED по DoD: build 0/0, C# **131/131**, pytest 78, live A1/struct 55/55/e2e 19/19
на BridgeVersion 0.4.6 (финальная DLL раунда 3, pid 15952, полный live-цикл после всех правок
включая SMELL 6). Все 4 CRITICAL и 8 WARNING аудита v0.4.5-fix закрыты или
документированы; SMELL-блок (реестры/тесты/доки) выполнен. NOT_COVERED — осознанные.
