# Отчёт 35 — RoburMcpBridge v0.4.4 (аудит v0.4.3, ТЗ_044)

**Дата:** 2026-11-17
**Версия:** 0.4.4 (баннеры всех .cs — 0.4.4, `scripts/check_banners.py` OK)
**База:** edu 16.0.62.12 (`Development/Out/Bin` — полный edu-рантайм), apiq Bin-tag 213/30584/480737

---

## 1. Объём

ТЗ_044: H-1..H-4, M-1..M-7, L-1..L-19, T-1..T-3 + правки по ревью ТЗ (вариант A теста H-2,
дедуп «одиночная 40K», контракт M-1). Полный список изменений — [CHANGELOG.md](../CHANGELOG.md) §v0.4.4.

## 2. Код (C# — сборка 0/0, 0 предупреждений)

| ID | Суть | Где |
|---|---|---|
| H-1 | `ResolveTemplate`: folder-относительные пути с containment (`..` за каталог → null) | ProjectArgs.cs |
| H-2 | `CloseProjectsCore` internal static: ровно один `projects.Add`/итерация, `modelSaveFailed` → break, `anyChanges` до веток, `host==null` → `BridgeUnavailableException` | Module.cs |
| H-4 | Санитайзер: усечение строк ПО СИМВОЛАМ (charLimit) + суррогатная пара на границе; контракт M-2 изменён (70K ASCII → len=Bytes=65547) | BridgeServer.cs |
| M-1 | `SerializeJobStatus`: Volatile.Read один раз, try/catch → `RESULT_SERIALIZATION_FAILED` с requestId/executionState; **контракт по ревью: jobResult строится внутри метода, HandleRequest-ветка минимальна** | BridgeServer.cs |
| M-2 | `BelongsToDirDirect` — TrimEnd хвостовых разделителей | ProjectArgs.cs |
| M-3 | `SanitizeItemName` в create_model/create_folder | ProjectArgs.cs, Module.cs |
| M-4 | бюджет byte[]/Array/IList mid-loop break; list_commands в try/catch | BridgeServer.cs |
| M-5 | Stop() lock-inversion; UnpublishEntry гонка bootstrap-потока | BridgeServer.cs |
| M-6 | bridge_client: WAIT_FAILED явная ошибка; гонка CancelIo — байты валидны; `read_timeout=0.0` валиден (`or` подменял) | bridge_client.py |
| M-7 | WindowsIdentity/MemoryStream в using, Task.Delay с токеном, linked CTS | BridgeServer.cs |
| L-6 | diagnostic в INVALID_ARGS/TOO_MANY_ARGS (**live-подтверждён**: diagnostic:true → diagnostic в details обеих веток) | BridgeServer.cs |
| L-8/L-9/L-10/L-11 | BRIDGE_UNAVAILABLE при null-каталоге; locationUri reuse; BOM-Trim; BridgeTrace lock | Module.cs, BridgeServer.cs, BridgeLog.cs |
| L-19 | activate_item: !activated → `ACTIVATE_FAILED` (по контракту PROTOCOL M5; раньше ok `via:"opened"`) | Module.cs |
| L-16/L-17 | INSTRUCTIONS: плоский `<name>.rbprojx` убран; model_type — только dtm/application-dwg | server.py |
| — | **Баг, пойманный тестами T-1**: `_complete` звал `win32api.GetLastError()` без `import win32api` → NameError при WAIT_FAILED — исправлен | bridge_client.py |

## 3. Тесты

**C# unit (`tests/csharp/projecttools`) — 97/97 (v0.4.4-fix, было 92/92):**
- H-2 — по ревью (вариант A): `FakeModelProject : ModelProject` с **реальным ctor** +
  `FakeHost : IApplicationHost` (CreateProjectImp) + `FakeProjectImp : IProjectImp`;
  `ApplicationHost.Current` — в try, восстановление в finally. Close() НЕ перекрыт — базовый
  `Project.Close() → Imp.Close()` → impFail/impOk (как в проде). FormatterServices-подход удалён.
- H-4 — 10×40K кириллицы (бюджет) + суррогатная пара на границе; «одиночная 40K» — дубликат
  M48, убран по ревью §H-4.
- L-2 — `PROJECT_CLOSE_FAILED` в `Test_L3_ErrorTypeForCode_NewCodes`.
- L-3 — динамический `_checks`: устранены фантомные failures (UNC-тест cases=6 при 4 кейсах;
  три теста с ручными `_failures++` без `_checks++`); M-2 70K ожидание обновлено под H-4.
- M-1 — флаги рефлексии: internal в рефлексии = **NonPublic** (Public не находит).

**pytest — 69 PASSED:**

**v0.4.4-fix (ревью финального плана) — код 6 правок + тесты T-A1/A3/A4/A5/A7:**
- #1 `CloseProjectsCore`: `entry["savedModels"]` в каждой записи (поле отсутствовало в
  основном пути — PROTOCOL обещал, ответ не отдавал).
- #2 `BelongsToDirDirect`: пустой rest (uri папки == baseDir) → false — папка не ребёнок
  самой себе.
- #3 Санитайзер IDictionary: бюджет ДО каждой записи (count/state.Count/state.Bytes) +
  байты КЛЮЧА в бюджет. Контракт N17 уточнён: глобальный бюджет включает сам словарь →
  Max+1 записей → Max-1 в результате (1 + (Max-1) = Max).
- #4 `SanitizeItemName`: reserved base до ПЕРВОЙ точки (GetFileNameWithoutExtension давал
  «CON.tar» для «CON.tar.gz» — та же механика, что M-1 v0.4.3-патча).
- #5 ServerLoopAsync: token-проверки — перед `_activePipe = pipe` под lock (dispose+break)
  и перед `RegistryManager.PublishEntry()` в burst-цикле (мёртвая запись не публикуется).
- #10/#6 `ResolveTemplate`: folder-относительная ветка — вариант «+ .zip» и `return null`
  после ветки (не проваливаться в `Path.GetFullPath(template)` от cwd).
- T-A1: кейс 3 M-1 — длинный ErrorMessage (MaxMessageBytes+10, не circular) →
  RESULT_SERIALIZATION_FAILED + FAILED + req-3 (requestId в failure-ответе); кейс 2 — +req-2.
- T-A3: root-модель фейка — рефлексией ПО ТИПУ IProjectModel (поле `iprojectModel_0` в
  ModelProject), Modified=true → base get_Modified без NRE → ветка Save(); + проверка
  `projects[0]["savedModels"]` (иначе баг #1 не ловится).
- T-A4: папка не ребёнок самой себе; T-A5: `CON.tar.gz`/`COM1.a.b` → err.
- T-A7: struct-проба — `expected_code(..., rethrow_timeout=...)`; негативные create НЕ
  глотают COMMAND_TIMEOUT (честный crash); BridgeOutcomeUnknown → несовпадение; H-2
  v0.4.2-блок: таймаут без артефактов → честный SKIP (не FAIL).
- SMELL-fix (финальное замечание ревью): H-2 v0.4.2 и H-4 road:<ts> блоки — ЛЮБОЙ
  BridgeRejected, кроме COMMAND_TIMEOUT (PROJECT_CREATE_FAILED, PROJECT_NOT_TRUSTED,
  ...) → честный FAIL через check(), не маскируется под Form2-SKIP. Верифицировано:
  чистый сеанс 53/53 без SKIP, отравленный сеанс 47 PASS + 2 честных SKIP (обе ветки
  COMMAND_TIMEOUT), 0 FAILED.
- Гигиена пробы (наблюдение пользователя: «5 сообщений об сохранение» при закрытии Robur —
  проба оставляла грязные проекты, узлы после save-шага): close-уборка в конце
  (closed>=1 + savedModels в записях + opened=false после).
- T-1: `test_transport_w12.py` переработан — стабы win32 в фикстуре
  (`monkeypatch.setitem(sys.modules)`, без top-level pywin32 — коллекция на не-Windows не
  ломается); W1/W2 проверяют строгий порядок CancelIo → GetOverlappedResult(TRUE) →
  CloseHandle и параметры (wait=True, hEvent); +W5 (H-3), W6/W7 (M-6).
- T-2: `FakeBridge(wrap_in_envelope=True)` — конверт только sync execute; NaN/Inf — через
  прямой `validate_args` (**факт: MCP-транспорт приводит float("nan"/"inf") к null до тулзы**,
  tool-уровневый ToolError для них недостижим); >64 args; пустые job_id/path/name; возврат
  данных в project-tools тесте.
- T-3: delenv в from_env; `_default_is_alive` (psutil-стабы одного модуля — иначе except
  psutil.Error не ловит); `resolve_pipe_name("4242")` в реестре/вне; async/jobId/timeoutMs в
  payload; исчерпание deadline при повторных PipeWriteError → BridgeUnavailable;
  read_timeout=0.0.

## 4. Live (edu 16.0.62.12)

**Раунд 1 (pid 20940 → kill → pid 29884):** A1 PASSED (BridgeVersion 0.4.4); L-6 live —
diagnostic в details обеих веток; struct 45/46 + SKIP (FAIL — Form2 2-й create); e2e 19/19;
kill → перезапуск: stale `20940.json` удалён мостом при старте, новый `29884.json`
опубликован.

**Раунд 2, финальный (v0.4.4-fix DLL, pid 27684 → 30716):** struct **53/53 PASSED, FAILED: 0**
— H-2 v0.4.2 (folder == имя проекта) → **ok** (2-й create завершился — Form2 не ударил),
road:<ts> → ok, негативные create с rethrow — fast-reject, close-уборка: closed=1,
savedModels в записях (fix #1 live), opened=false после → приложение закрывается молча;
e2e **19/19**.

**Находки live:**
1. struct-проба создавала проекты в %TEMP% — вне доверенных хранилищ
   (`FileManager.HasDrive`) → PROJECT_NOT_TRUSTED. Исправлено: TARGET_DIR =
   `defaultProjectDirectory` из bridge_env (ROBUR_MCP_PROBE_DIR перекрывает).
2. Проба оставляла ГРЯЗНЫЕ проекты (узлы после save-шага) → при закрытии Robur
   пользователь получил 5 SaveRequest-диалогов. Исправлено: close-уборка в конце пробы
   (closed>=1 + savedModels + opened=false; get_active после уборки — opened:false).
3. Диалог при закрытии приложения ПОСЛЕ чистой уборки (opened=false, проектов нет) —
   выяснено с пользователем: это запрос сохранения РАСКЛАДКИ/настроек edu (проба
   активировала окна чертежей и слои плана — раскладка изменилась). Штатное поведение
   edu, ВНЕ контракта моста; проектный SaveRequest не появляется (лог: закрытие
   `closed 1/1 (saved 1, failed 0)` молча). Лечится настройкой edu «сохранять
   раскладку без вопроса», в мост не выносится.
4. **Первопричина Form2-зависаний create — ГРЯЗНЫЙ предыдущий проект** (замечание
   пользователя «probe создаёт лишние диалоги»): авто-закрытие предыдущего при
   `CreateProject` показывает SaveRequest-диалог → create висит до таймаута, в UI висит
   диалог. Фикс пробы: `close_quietly()` (bridge_project_close, save-by-default) перед
   КАЖДЫМ create. Результат (pid 29748, чистый прогон): create 8.7 / **6.7** /
   **10.0** с (было 97 с и таймауты), все close 0.8–1.2 с молча, **struct 53/53 — без
   единого SKIP**. PROTOCOL.md «Механизм 2» задокументирован: перед новым create —
   закрывать предыдущий проект.

## 5. Документация

PROTOCOL.md (v0.4.4: L-15 обязательные поля requestId-null семантика, L-18 project_tools
покрывает close, L-19 saved/savedModels, L-7 rbproj-хардкод, L-1 DST Won't fix, M-1
RESULT_SERIALIZATION_FAILED, ACTIVATE_FAILED-контракт); INSTALL.md (v0.4.4, L-1 DST);
CHANGELOG.md (v0.4.4 + L-4 дубль удалён); TESTS.md (M2=13, M39 REPLACED BY M48, M46 через
unit + edu-ограничение, M50=4 кейса, +M51–M63); TRANSPORT_TESTS.md (W1–W3 обновлены,
+W5/W6/W7, T-1-история); TEST_RESULTS.md (L-14 актуальные имена пайпа/модуля).

## 6. Статус ТЗ_044

- Closed: **H-1..H-4, M-1..M-7, T-1..T-3** — полностью.
- L-пункты: L-2/L-3/L-5/L-6/L-7/L-8/L-9/L-10/L-11/L-12/L-13/L-14/L-15/L-16/L-17/L-18/L-19 —
  closed. **L-1 (DST в проверке PID reuse)** — **Won't fix** по ТЗ, задокументировано
  (INSTALL/PROTOCOL; P/Invoke GetProcessTimes — кандидат v0.4.5). **L-4** — дубль в
  CHANGELOG удалён.
- Замечание: «L-2 (unit-тест)» и «L-2 (CreateDirectory)» в разных нумерациях — в ТЗ_044
  L-2 = тест PROJECT_CLOSE_FAILED (выполнен), CreateDirectory-пункт — это M49 (v0.4.3-патч,
  уже PASSED).

## 7. Известные ограничения (без изменений)

- Form2: 2-й+ create проекта в сеансе может зависнуть до 240 с (интермиттент; probe-пробы
  Form2-толерантны) — M40/M46.
- Единый проект в edu: open/create закрывают предыдущий (ProjectList = 1).
- DST fall-back в проверке PID reuse — Won't fix (L-1).
- MCP-транспорт приводит NaN/Inf в args к null до валидации — контракт validate_args
  проверяется unit-тестом напрямую.
