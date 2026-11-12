# Отчёт 23 — RoburMcpBridge v0.3.6: async execute + job_status (start/poll), документация

**Дата:** 2026-11-11
**Объект:** `Module.cs` (v0.3.5 → v0.3.6), `PROTOCOL.md`, `INSTALL.md`, `robur_mcp/server.py`, `robur_mcp/bridge_client.py`, `TESTS.md` (новый), `test_server.py`, `test_bridge_client.py`, `tests/python/mcp_e2e_probe.py`
**Основание:** ТЗ_036.md (async execute + job_status — раздел 2; документация — 2.2; M1–N15 — 2.3)
**Живая среда:** Robur edu 16.0.62.x, pid 15436, bridge 0.3.6 (DLL v0.3.6 в Bin)

## 1. Матрица: запрос → код (строка) → тест → статус

| Проверка | Код | Тест | Статус |
|---|---|---|---|
| A1 execute async:true → ответ сразу (jobId, QUEUED) | Module.cs:1296–1299 (async-ветка), 1560+ (StartAsyncJob) | живой: мгновенный ответ, кадр в §2 | **PASSED** |
| A2 job_status сразу → QUEUED/RUNNING, без блокировки | Module.cs:1129+ (job_status, чтение AsyncJobs без UiDispatcher) | живой: state=RUNNING через 0.0 с, elapsedMs=6 | **PASSED** |
| A3 job_status во время create → RUNNING, elapsedMs растёт, не блокируется гейтом | Module.cs:1129–1200 | живой: 2 опроса на 2 с и 4 с → elapsedMs 2014 → 4023 (растёт), state=RUNNING | **PASSED** |
| A4 job_status после завершения → DONE + envelope | Module.cs:1587–1594 (Done-ветка делегата) | живой: DONE, envelope {value, valueType, serializationStatus}, elapsedMs 43212 | **PASSED** |
| A5 job_status после ошибки (select_smdx_value без args) → ERROR PLUGIN_EXECUTION_FAILED | Module.cs:1604–1618 (catch: ClassifyExecutionException) | живой: ERROR, code=PLUGIN_EXECUTION_FAILED, executionState=FAILED, elapsedMs=6 | **PASSED** |
| A6 job_status неизвестный jobId → JOB_NOT_FOUND | Module.cs:1155–1160 | живой: status=error, code=JOB_NOT_FOUND, type=JobNotFound, msg «unknown or expired jobId» | **PASSED** |
| A7 TTL (60 мин, ленивая очистка) | Module.cs:47 (AsyncJobTtlMs=3600000), 1141–1150 (ленивая очистка в job_status) | проверка кодом (§5); живой прогон 60 мин не выполнялся | **PASSED (кодом)** |
| A8 sync execute не сломан (updategui → COMPLETED) | sync-ветка не тронута построчно | живой: updategui → status=ok, executionState=COMPLETED | **PASSED** |
| A9 регрессия | — | pytest **43 passed**; msbuild 0 ошибок; **A1 pipe-суит PASSED**; **E2E 19/19** | **PASSED** |
| D1–D5 документация | PROTOCOL.md (2 секции), INSTALL.md (1 строка), INSTRUCTIONS, TESTS.md | §7–§9 | **PASSED** |
| M-A1 tools/list = 6 | server.py: robur_job_status | e2e «tools/list: 6 инструментов» + test_tools_are_listed | **PASSED** |
| M-A2 robur_execute(async_=True) → jobId | server.py robur_execute async_ | e2e + test_async_flag_is_passed_through | **PASSED** |
| M-A3 robur_job_status через MCP E2E | server.py robur_job_status | e2e 19/19 (5 проверок job_status) | **PASSED** |

Сборка: msbuild 0 ошибок (obj\v036, Bin обновлён после штатного закрытия Robur — перезапуск согласован с пользователем, предупреждение дано).

## 2. Полные JSON: async execute и job_status (3 состояния)

**Старт (A1/A2) — async bridge_project_create (folder пустой → DefaultProjectDirectory):**

```json
{"protocolVersion": 1, "requestId": "6fb71827f0824e09852a7c2ab2bc9401", "status": "ok", "error": null, "result": {"jobId": "d668681a4cec4c2aad7b85494ef7db4f", "state": "QUEUED"}, "executionState": null}
```

**RUNNING (A2/A3):**

```json
{"protocolVersion": 1, "requestId": "80054aeed8b843b1b628f21e1214b81f", "status": "ok", "error": null,
 "result": {"state": "RUNNING", "startedUtc": "2026-11-11T17:28:36.1785288Z", "elapsedMs": 6},
 "executionState": "TIMED_OUT_RUNNING"}
```

Опросы во время выполнения (A3): `elapsedMs=2014` (2.0 c) → `elapsedMs=4023` (4.0 c), оба state=RUNNING — job_status не блокируется ни гейтом занятости, ни UiDispatcher.

**DONE (A4):**

```json
{"protocolVersion": 1, "requestId": "d0e60fc796864b609b15879a59bcb776", "status": "ok", "error": null,
 "result": {"state": "DONE",
   "envelope": {"value": {"status": "ok", "opened": true, "alias": "rbproj",
                           "uri": "local:///C:/Users/zkons/OneDrive/Документы/Топоматик Robur (Учебная версия)/Projects/mcp-smoke-v036.rbprojx"},
                "valueType": "System.Collections.Generic.Dictionary`2[[System.String, mscorlib, ...],[System.Object, mscorlib, ...]]",
                "serializationStatus": "ok"},
   "elapsedMs": 43212},
 "executionState": "COMPLETED"}
```

**elapsedMs для create: 43 212 мс (43.2 с)** — в базовом диапазоне 44 с (доверенное хранилище), Far меньше прежнего блокирующего ожидания клиента на 44–215 с.

**ERROR (A5) — async select_smdx_value без args:**

```json
{"protocolVersion": 1, "requestId": "b63624f832c849d382f258d10a4620c1", "status": "ok", "error": null,
 "result": {"state": "ERROR", "code": "PLUGIN_EXECUTION_FAILED", "type": "PluginExecutionFailed",
            "message": "Command 'select_smdx_value' failed", "elapsedMs": 6},
 "executionState": "FAILED"}
```

Немедленный старт async (A1/A5): `{"result": {"jobId": "2984031b63f64816879dae49a44c5aa2", "state": "QUEUED"}}` — за < 100 мс.

## 3. Sync execute не сломан (A8)

Живой тест до запуска async-задачи (updategui — host-команда, в allowlist):

```
=== A8: sync updategui ===
status: ok | execState: COMPLETED | result: {"value": null, "valueType": null, "serializationStatus": "ok"}
```

Sync-ветка execute в Module.cs не изменена построчно (запрет ТЗ §5); async-ветка вставлена ПОСЛЕ валидации uid/allowlist/args и ДО валидации timeoutMs (который в async игнорируется).

## 4. JOB_NOT_FOUND — живой тест (A6)

```
=== A6: job_status unknown jobId ===
status: error | code: JOB_NOT_FOUND | type: JobNotFound | msg: unknown or expired jobId | execState: None
```

## 5. TTL — код + комментарий

`BridgeConfig.AsyncJobTtlMs = 3600000L` (Module.cs:47) — 60 минут, именованная константа (не хардкод в логике). Очистка — **ленивая при каждом job_status** (Module.cs:1141–1150): foreach по AsyncJobs, `if (State >= Done && (UtcNow - CompletedUtc) > AsyncJobTtlMs) TryRemove(key)`. Незавершённые (QUEUED/RUNNING) не удаляются, пока жив мост. Гонка с параллельным опросом той же задачи безвредна: TryRemove атомарен, проигравший получит JOB_NOT_FOUND от TryGetValue — корректный ответ для протухшего jobId. Очистка при остановке моста не нужна: словарь умирает с процессом. Живой прогон полного TTL (60 мин ожидания) не выполнялся — проверка кодом; возможность живой проверки с коротким TTL — v0.3.7 (потребует переподъёма Robur).

## 6. Регрессия (A9)

| Проверка | Результат |
|---|---|
| msbuild (obj\v036) | Сборка успешно завершена, 0 ошибок |
| pytest | **43 passed** (38 базовых + 5 новых: async_flag, job_status job_id, availability_flag M3, bool/int N15, connect_timeout N14), 2.49 s |
| A1 pipe-суит (`tests/pipe_integration_client.py`) | **A1 pipe-проверки PASSED** |
| MCP E2E (`tests/python/mcp_e2e_probe.py`) | **19/19 PASSED** (12 исходных проверок + 7 новых: 6 tools, async jobId, job_status×4, JOB_NOT_FOUND) |

## 7. Документация — diff

**PROTOCOL.md** (v0.3.6): (1) новая секция **«Async execute / start-poll (v0.3.6)»** — стартовый запрос/немедленный ответ, таблица состояний QUEUED/RUNNING/DONE/ERROR с executionState, классификация ошибок async = sync, JOB_NOT_FOUND, TTL 60 мин + ленивая очистка, сериализация UI-очередью, рекомендации клиенту (опрос 1–3 с, JOB_NOT_FOUND = протух, повтор create по-прежнему запрещён); sync execute не изменён. (2) новая секция **«Scope list_commands (v0.3.6)»** — только команды плагинов (GetTasks("functions")), host-[cmd] (updategui/clearcache/…) не в списке, но исполняются; отсутствие UID в списке ≠ COMMAND_NOT_FOUND; рекомендация агенту. (3) Запрос: поля `async`, `jobId`, `action: … | job_status`; код JOB_NOT_FOUND в таблице ошибок; job_status в «Идемпотентность»; лимит list_commands 3000 → 20000 (фактическое значение v0.3.5) + порядок allowed=true первыми.

**INSTALL.md**: строка в «Диагностика»: «`COMMAND_NOT_FOUND` при execute, но UID не в `list_commands`» → норма, host-команды в список не входят, но исполняются через execute, если в allowlist.

**robur_mcp/server.py INSTRUCTIONS** (diff): добавлено — «robur_list_commands shows only plugin-registered UIDs; host commands like updategui may not appear. If a UID is in the allowlist, robur_execute will run it even when not listed. For long commands (e.g. bridge_project_create, 44-215 s) use robur_execute with async_=True to get a jobId immediately, then poll robur_job_status every 1-3 s; finished jobs are kept for 60 minutes.»

## 8. M1–N15 таблица

Полная таблица — [TESTS.md](../plugin-registry/RoburMcpBridge/TESTS.md). Итог: **M1–M8: 7 PASSED + M1 MANUAL; N1–N15: 15 PASSED.** NOT_COVERED строк в M1–N15 не осталось — три бывших пробела закрыты в v0.3.6 тестами: M3 (executionAvailabilityVerified passthrough), N14 (connect_timeout ≥ 90), N15 (bool/int различаются). M1 (SDK protocolVersion 2026-07-28) — MANUAL: покрывается живым e2e initialize, в pytest SDK-версия не проверяется. Вне M1–N15 (TESTS.md «Не покрыто»): W1–W4 (win32 overlapped — v0.3.7, уточнить polling/CancelIo), R1–R8 частично, A7 TTL — кодом.

## 9. MCP-инструменты

* `tools/list` = **6 тулзов** (было 5): robur_bridge_status, robur_list_commands, robur_execute (+`async_`), robur_open_project, robur_create_project, **robur_job_status** (новый).
* `robur_execute(async_=True)` → `{jobId, state}` — проверено e2e (кадры §2) и pytest.
* `robur_job_status(job_id)` → QUEUED/RUNNING/DONE/ERROR — проверено e2e 19/19.
* `robur_mcp/bridge_client.py`: `call(..., async_=False, job_id=None)` — прозрачное расширение, протокол кадра без `\n` сохранён.

## 10. Не тестировалось / известные ограничения

* **A7 live (60 мин)** — проверка кодом; живой прогон полного TTL не выполнялся.
* Async на НЕ-Windows / production / Rail — **BLOCKED лицензией** (только Robur edu); код вариант-агностичен.
* Async-задача, зависшая в UI (окно ленты Form2): job_status будет вечно RUNNING (elapsedMs растёт) — документировано в PROTOCOL.md как поведение, а не дефект; TTL на незавершённые не действует. Как и в sync, повтор create после неизвестного исхода запрещён.
* Параллельные async-задачи: UI-очередь сериализует, лимита нет (по ТЗ).
* Разбиение Module.cs, PROJECT_NOT_FOUND scope, CancelIo/PeekNamedPipe, fresh install — **v0.3.7**.
* Классификация ошибок async — точная копия sync-ветки (дублирование осознанное: sync-код не тронут построчно по запрету ТЗ; унификация при разбиении v0.3.7).
* Тест-проект `mcp-smoke-v036` создан в доверенном хранилище; Robur (pid 15436) оставлен запущенным.
