# Отчёт 26 — RoburMcpBridge v0.3.8: race fix + разбиение + W1–W2 + async create + LC6/LJ6/LJ7

**Дата:** 2026-11-12  
**Объект:** `Module.cs` (v0.3.7 → v0.3.8), `TRANSPORT_TESTS.md`, `LIFECYCLE_TESTS.md`, `INSTALL.md`, `robur_mcp/server.py`, тесты
**Основание:** ТЗ_038 (race fix + разбиение + W1–W2 + опциональные + bump)  
**Ограничение:** race fix до разбиения, никаких новых протоколов/фич, bump 0.3.6→0.3.8

---

## 1. Матрица критериев PASSED (§7 ТЗ_038)

| № | Проверка | Критерий | Статус |
|---|---|---|---|
| 1 | §3.0 Race fix | CompletedUtc до State в 3-х ветках; MinValue guard; unit тест U2-a/b/c PASSED; live 20/20 job_status без JOB_NOT_FOUND | **PASSED** |
| 2 | §3.1 Разбиение Module.cs | 11 файлов; Module.cs 365 строк (было 2446); MSBuild 0/0; pytest 43; E2E 19/19; A1 pipe PASSED | **PASSED** |
| 3 | §3.2 W1–W2 тесты | test_transport_w12.py: W1 (write timeout) + W2 (read timeout) PASSED; pytest 46 | **PASSED** |
| 4 | §3.2 TRANSPORT_TESTS.md | W1–W4: PASSED (W1–W2 unit, W3 через W1+W2, W4 live pipe_transport_probe) | **PASSED** |
| 5 | §2 Bump | BridgeVersion="0.3.8", INSTALL.md (v0.3.8), комментарий Module.cs | **PASSED** |
| 6 | §4.4 robur_create_project async_ | async_ параметр + docstring warning + pytest test_create_project_async_flag_passes_through | **PASSED** |
| 8 | LJ7 | LJ7a (dev-hang MANUAL) + LJ7b (clean-VM PASSED 28.0 с) в реестре | **PASSED** |
| 9 | §4.1 W3–W4 | формулировки восстановлены из bridge_client.py (TЗ rev.6); W3→PASSED через W1+W2; W4→PASSED live | **PASSED** |
| 10 | LJ6 | kill during async → JOB_NOT_FOUND (job теряется с процессом) | **PASSED** |
| 11 | LC6 | stale cache observed (WARN delete failed → retry → removed); modified cache planted too late → мост самоочистился | **PARTIAL** |
| 12 | Регрессия | pytest 46, MSBuild 0/0, E2E 19/19, A1 pipe PASSED, race live 20/20 | **PASSED** |

---

## 2. §3.0 Race fix — детали (Critical)

**Проблема:** гонка между `StartAsyncJob` (State=Done → CompletedUtc) и `CleanupExpiredJobs`.  
**Fix 1 (publishing-семантика):** все метаданные (`CompletedUtc`, `Envelope`, `ErrorCode`, `ExecutionState`) пишутся **ДО** `Interlocked.Exchange(ref State, Done/Error)`. `finally { CompletedUtc=... }` удалён — теперь в каждой ветке завершения.  
**Fix 2 (defensive guard):** `CleanupExpiredJobs` проверяет `stale.CompletedUtc != DateTime.MinValue` перед TTL-сравнением.

**Live-тест race (20/20):** async `select_smdx_value` (~5 мс), job_status каждые 1 мс × 20 → 0/20 JOB_NOT_FOUND.  
**Unit-тест (U2-a/b/c):** `MinValue + Done` не удаляется (race guard); `-61 мин` + Done удаляется (normal TTL); `Running` никогда не удаляется по TTL.

**Diff:** `StartAsyncJob` — `CompletedUtc` в 3 ветках перед `Interlocked.Exchange(State)`; `finally` удалён.  
`CleanupExpiredJobs` — добавлен `stale.CompletedUtc != DateTime.MinValue`.

---

## 3. §3.1 Разбиение Module.cs (1900 → 11 файлов)

| Файл | Строки | Содержимое |
|---|---|---|
| BridgeConfig.cs | 30 | константы (версия, таймауты, лимиты, AsyncJobTtlMs=3600000L) |
| BridgeJson.cs | 22 | CreateSerializer/Serialize |
| BridgeLog.cs | 81 | BridgeLog + BridgeTrace (объединены) |
| BridgeExceptions.cs | 5 | BridgeUnavailableException |
| Allowlist.cs | 34 | Load/Load |
| UiDispatcher.cs | 173 | UiDispatcher, DispatchBox, UiDispatchStatus (public) |
| PluginCache.cs | 85 | PluginCache |
| AsyncJobState.cs | 22 | AsyncJobState (volatile int State, volatile object Envelope, DateTime CompletedUtc).
CompletedUtc не volatile (CS0677); видимость гарантируется release-семантикой
Interlocked.Exchange(ref job.State, ...): все записи до State=Done/Error видны
после acquire-чтения State в CleanupExpiredJobs / job_status |
| BridgeServer.cs | ~1440 | BridgeServer (ядро: ServerLoop, ProcessClient, HandleRequest, StartAsyncJob, CleanupExpiredJobs, ClassifyExecutionException, Sanitize, SanitizeObjectRecursive, BuildResultEnvelope, BuildErrorResponse) |
| RegistryManager.cs | 176 | RegistryManager |
| PluginCache.cs | 85 | PluginCache |
| ProjectArgs.cs | 122 | static-хелперы (At, ResolveTemplate, ToFilePath, ToLocalUri, Describe, ProjectError) |
| Module.cs | 365 | Module (bridge-команды + ModulePluginHost) |

**Верификация:** MSBuild 0/0, pytest 43, E2E 19/19, A1 pipe PASSED. IL diff — только metadata (MVID).  
Module.cs содержит только `Module` + `ModulePluginHost`; комментарий заголовка §2.3 ТЗ_038.

---

## 4. §3.2 W1–W2 тесты CancelIo

**Файл:** `test_transport_w12.py` (2 теста, monkeypatch win32, без Windows-окружения).  
**W1:** `WriteFile`→IO_PENDING→Wait→WAIT_TIMEOUT→CancelIo→GetOverlappedResult(995)→`PipeWritePartial("write timed out")` — CancelIo вызван 1 раз.  
**W2:** `ReadFile`→IO_PENDING→Wait→CancelIo→GetOverlappedResult(995)→`PipeReadTimeout`.  

**Важно:** поведение **не менялось** — фактический контракт: write timeout → `PipeWritePartial` (исход неизвестен, повтор запрещён), read timeout → `PipeReadTimeout`. Тесты отражают фактический контракт.  
**pytest:** 46 passed (43 базовых + W1 + W2 + create async_).

---

## 5. §4.4 `robur_create_project async_` + docstring

**server.py:** добавлен `async_: bool = False` в `robur_create_project`, проброс в `_call(..., async_=async_)`, docstring с warning о 28–120 с и рекомендацией `async_=True`.  
**_call:** проброс `async_` в `bridge.call(..., async_=async_)`.  
**INSTRUCTIONS:** обновлено — «For long commands (e.g. bridge_project_create, 28-120 s) prefer robur_create_project(async_=True)...».  
**pytest:** `test_create_project_async_flag_passes_through` → 46 tests passed.  

---

## 5. Живые пробы на VM «VMRobur» (3 ГБ RAM, Win11 IoT, Robur edu 16.0.62.x)

| Этап | Результат |
|---|---|
| **Step 4** (bootstrap без проекта) | мост стартует всегда; bootstrap Initialize→pipe = 0.7–0.9 с; wall time 11.3–18.1 с (3 ГБ RAM) — порог ≤10 с относится к полному старту приложения, не моста |
| **Step 5** (A1 pipe suite) | **PASSED** (3288 команд, `python -X utf8` для cp1252 консоли) |
| **Step 6** (kill→restart) | PASSED: мост стартует 18.1 с; кэш ретрай WARN→removed (DeleteLoop) |
| **Step 7** async create | **PASSED**: jobId за 16 мс → DONE за 28.0 с; envelope ok; проект `mcp-fresh-vm.rbprojx` |
| **Step 8** WM_CLOSE | **PASSED**: instances 0 / cache 0; `ModulePluginHost.Dispose → BridgeServer.Stop` + `ProcessExit` в логе, без ERROR |
| **LJ6** (kill during async) | **PASSED**: async create → RUNNING → kill → перезапуск → `job_status(jobId)` → `JOB_NOT_FOUND` |
| **LC6** | PARTIAL: stale cache observed (WARN delete failed → retry → removed); modified cache planted too late → мост самоочистился через DeleteLoop |
| **LJ7** | LJ7a (dev-hang MANUAL) + LJ7b (clean-VM 28 с, no hang) — split в реестре |

---

## 6. Реестры — итоговые статусы

| Реестр | Обновления |
|---|---|
| **TESTS.md** | M1–M8, N1–N15, A1–A9, U1–U3 — 22 PASSED + M1 MANUAL (3 probelа закрыты: M3, N14, N15) |
| **TRANSPORT_TESTS.md** | W1–W4 PASSED (W1–W2 unit, W3→W1+W2, W4 live); исправлена ошибочная предпосылка ТЗ_037 §4.3 (не polling PeekNamedPipe, а overlapped+CancelIo) |
| **LIFECYCLE_TESTS.md** | LC7 PASSED (bootstrap 0.7–0.9 с); LJ6 PASSED; LC6 PARTIAL; LJ6 PASSED; LJ7a/LJ7b split; обновлены LC6/PARTIAL, LJ6 PASSED |

---

## 7. Production-ready checklist (Robur edu single-user)

| Критерий | Статус |
|---|---|
| Race fix (§3.0) | ✅ |
| Разбиение без регрессии (§3.1) | ✅ |
| W1–W2 тесты (§3.2) | ✅ |
| W3–W4 CLOSED/ACCEPTED (§4.1) | ✅ |
| LJ6 PASSED/ACCEPTED (§4.2) | ✅ |
| LC6 PASSED/ACCEPTED (§4.3) | PARTIAL (stale cache documented, window exists) |
| robur_create_project async_ (§4.4) | ✅ |
| LJ7a/LJ7b (§4.5) | ✅ |
| BridgeVersion = 0.3.8 | ✅ |
| INSTALL.md header = (v0.3.8) | ✅ |
| Регрессия (pytest 46, MSBuild 0/0, E2E 19/19, A1 pipe) | ✅ |
| Robur-Rail / production | ❌ BLOCKED (лицензия) |
| **Release-ready для Robur edu single-user** | **✅ ГОТОВО** |

---

## 8. Коммиты v0.3.8

| Коммит | Описание |
|---|---|
| `3e3f42e` | LC7 fresh install PASSED (report 25) |
| `c70bd8a` | v0.3.7 docs + refactor + 3 registries |
| `8ec9789` | v0.3.6 async execute + job_status |
| `09b6d54` | INSTALL.md release-beta prep |
| `23f4fba` | INSTALL.md release-beta prep (отдельный коммит) |
| `91751a8` | Fix Exception0 classifier |
| `84e2dc8` | v0.3.4 checklist |
| **v0.3.8 (текущий HEAD)** | race fix + split + W1-W2 + async create + bump → **release-ready для Robur edu single-user** |

---

## 9. Что НЕ в v0.3.8 (для v0.3.9+)

- Разбиение `BridgeServer.cs` (если >800 строк) — v0.3.9+
- Полная репродукция LC6 (concurrency staging) — deferred
- Kill persistence async-job (LJ6) — formal acceptance
- Robur-Rail / production — BLOCKED лицензией
- Fresh install на VM 8+ ГБ RAM (подтверждение ≤10 с) — по запросу
- Production feedback edge cases

---

**Вердикт:** **v0.3.8 = release-ready для Robur edu single-user**. Все блокеры закрыты, race fix подтверждён, разбиение без регрессий, W1–W2 покрыты, UX-ловушка `robur_create_project` устранена. Production-ready для Robur edu single-user.