# Отчёт 24 — RoburMcpBridge v0.3.7: документация async-зависаний, три реестра тестов, унификация классификатора, TTL в StartAsyncJob

**Дата:** 2026-11-11
**Объект:** `PROTOCOL.md`, `INSTALL.md`, `robur_mcp/server.py` (INSTRUCTIONS), `Module.cs` (только рефакторинг), `TESTS.md` (переписан), `TRANSPORT_TESTS.md` (новый), `LIFECYCLE_TESTS.md` (новый), `robur_mcp/bridge_client.py` (только комментарий)
**Основание:** ТЗ_037 (разделы 2–4, критерии раздела 7, формат отчёта раздела 8)
**Ограничение объёма соблюдено:** новые фичи/протоколы/MCP-команды — нет; разбиение Module.cs — v0.3.8; транспорт не менялся.
**Живая среда:** Robur edu 16.0.62.x, pid 26440 (перезапуск согласован с пользователем через AskUserQuestion — ответ «Да, перезапускай»).

**Замечание о версиях:** BridgeVersion осталась «0.3.6» — итерация v0.3.7 не меняет поведение протокола (чистый рефакторинг), поэтому версия моста не поднималась; факт развёртывания нового бинарника подтверждается штампом времени DLL в Bin (21:04 против 20:27 у сборки v0.3.6) и логом сборки. INSTALL.md заголовок — `(v0.3.6)` по буквальному требованию ТЗ §2.3.

## 8.1. Матрица блокеров (§2.1–2.5)

| Пункт | Изменённые файлы | Статус | Доказательство |
|---|---|---|---|
| §2.1 PROTOCOL.md «Зависание в UI» | PROTOCOL.md, подраздел в секции «Async execute / start-poll» | **PASSED** | Полный текст секции — в PROTOCOL.md; покрывает RUNNING > 120 с (5 шагов: не повторять → проверить файл → файл ≠ доказательство полного завершения → если файла нет — не повторять → после перезапуска задачи теряются) и QUEUED > 60 с (4 шага, порог 300000 мс); «Важно»: TTL не действует на QUEUED/RUNNING, потеря заданий при перезапуске, jobId ≠ exactly-once; рекомендация передавать folder явно |
| §2.2 PROTOCOL.md PROJECT_NOT_FOUND scope | PROTOCOL.md, строка таблицы «Коды ошибок» | **PASSED** | Scope явно ограничен bridge-командами (FileNotFoundException в sync-классификаторе + структурированная ошибка в async); generic [cmd] → `PLUGIN_EXECUTION_FAILED` через обёртку |
| §2.3 INSTALL.md | INSTALL.md: заголовок `(v0.3.4)` → `(v0.3.6)`; 2 строки в «Диагностика» | **PASSED** | Строки: RUNNING > 120 с на create (Form2, проверить файл, не повторять) и QUEUED > 60 с (UI занят, опросить, >300 с — проверять Robur); обе со ссылкой на PROTOCOL.md «Зависание в UI» |
| §2.4 INSTRUCTIONS | robur_mcp/server.py INSTRUCTIONS | **PASSED** | Оба сценария с порогами (RUNNING > 120000 мс; QUEUED > 60000 мс, > 300000 мс) и явным «Do NOT retry»; проверка файла `<name>.rbprojx` + обязательная верификация доступности проекта перед признанием успеха |
| §2.5 Три реестра тестов | TESTS.md (переписан), TRANSPORT_TESTS.md (новый), LIFECYCLE_TESTS.md (новый) | **PASSED** | См. §8.2 |
| §3.1 Унификация классификатора | Module.cs | **PASSED** | См. §8.3 |
| §3.2 TTL в StartAsyncJob | Module.cs | **PASSED** (Code inspection) | См. §8.4 |
| §4.1 Fresh install | — | **NOT_RUN** | LC7 = NOT_RUN: VM-платформы отсутствуют (VirtualBox — нет, VMware Workstation/Player — нет, Hyper-V не проверяем без прав администратора; проверено 2026-11-11 `Test-Path` + DISM), отдельный профиль требует прав и согласия пользователя |
| §4.3 Комментарий транспорта | robur_mcp/bridge_client.py (`_complete` docstring) | **PASSED** с исправлением факта | **Предпосылка ТЗ §4.3 ошибочна**: реализация НЕ polling через PeekNamedPipe — это overlapped I/O с `CancelIo` (ReadFile/WriteFile + OVERLAPPED, WaitForSingleObject, по таймауту CancelIo → GetOverlappedResult(TRUE) → ERROR_OPERATION_ABORTED). Комментарий задокументировал фактический механизм; требование W1 (CancelIo) с реализацией совпадает. Транспорт не менялся |

## 8.2. Три реестра тестов (§2.5)

**Файлы:** `TESTS.md` (M1–M8, N1–N15, A1–A9, U1-a/b/c), `TRANSPORT_TESTS.md` (W1–W4, T1–T6), `LIFECYCLE_TESTS.md` (LC1–LC7, LJ1–LJ7, R1–R8).

**Миграция (откуда → куда):**

| Откуда | Куда | Что |
|---|---|---|
| TESTS.md v0.3.6 «Не покрыто» | TRANSPORT_TESTS.md | W1–W4 (с исправлением факта: реализация — overlapped+CancelIo, не polling) |
| TESTS.md v0.3.6 «Живые пробы» (частично) | TRANSPORT_TESTS.md | T1–T6 (framing, request-per-connection, FRAME_TOO_LARGE, INVALID_ARGS, requestId, disconnect) |
| TESTS.md v0.3.6 «Не покрыто» (R1–R8) | LIFECYCLE_TESTS.md | R1–R8 (статусы уточнены по отчётам 19/21: Live vs Code inspection) |
| TESTS.md v0.3.6 (A7) | TESTS.md (статус MOVED) → LIFECYCLE_TESTS.md LJ4 | Ссылка A7 → LJ4, без дублирования описания TTL |
| Отчёт 17 | LIFECYCLE_TESTS.md | LC1, LC2 |
| Отчёты 19/21 | LIFECYCLE_TESTS.md | LC3–LC5, R1–R4, R7, R8 |
| Отчёт 21 §3 | LIFECYCLE_TESTS.md | LC4, LC6 (NOT_COVERED — риск documented) |
| Отчёт 22 §3 | TESTS.md | U1-a/b/c (Unit) |
| Отчёт 23 §2–§6 | TESTS.md | A1–A6, A8, A9 (A7 → MOVED) |
| Отчёт 23 §5 | LIFECYCLE_TESTS.md | LJ4 (PASSED, Code inspection) |
| Отчёт 23 §10 | LIFECYCLE_TESTS.md | LJ7 (MANUAL — документирование, не воспроизведение) |

**Подтверждение уникальности ID:** M*/N*/A*/U* — только в TESTS.md; W*/T* — только в TRANSPORT_TESTS.md; LC*/LJ*/R* — только в LIFECYCLE_TESTS.md. Перекрёстная ссылка ровно одна: A7 (TESTS.md, статус MOVED) → LJ4. Дублирующих записей нет; e2e/pipe-пробы упоминаются как источник в строках, но не как отдельные ID второго реестра.

**Все NOT_COVERED/NOT_RUN с причиной и планом:**

| ID | Статус | Причина | План |
|---|---|---|---|
| W1 | NOT_COVERED | Реализация содержит CancelIo (Code inspection), но автоматического теста нет; pytest-набор подменяет win32 | v0.3.8: тест с управляемым таймаутом (ERROR_OPERATION_ABORTED) либо формальное принятие реализации |
| W2 | NOT_COVERED | Аналогично W1; live-пробы таймаут-отмену не проверяют | v0.3.8 вместе с W1 |
| W3, W4 | NOT_COVERED | Оригинальные формулировки из ТЗ rev.6 не восстановлены (документ в репо отсутствует) | v0.3.8: восстановить формулировки из источника, затем решать покрытие |
| LC6 | NOT_COVERED | Риск stale-cache задокументирован (INSTALL.md), управляемое воспроизведение (блокировка файла антивирусом) не выполнялось | Принять как известное ограничение или смоделировать блокировку (v0.3.8+) |
| LC7 | NOT_RUN | VM-платформы нет (проверено), профиль требует прав/согласия | §4.1 ТЗ_037 при доступной VM / с согласия пользователя |
| LJ6 | NOT_COVERED | Kill во время async-задачи отдельно не прогонялся | v0.3.8: тест либо формальное принятие «jobs не переживают перезапуск» |

**Типы доказательств для каждого PASSED** — столбец «Тип доказательства» в каждом реестре (Live / Automated test / Unit / Code inspection / Documentation); PASSED по коду нигде не подан как live.

## 8.3. Унификация classifier (§3.1)

**Diff (Module.cs, sync-ветка execute):** inline-блок из ~60 строк (1399–1448 в v0.3.6: локальные `exType/exMsg/safeMessage` + 8 веток) заменён на:

```csharp
string code;
string type;
string message;
ClassifyExecutionException(executionEx, uid, out code, out type, out message);
if (diagnostic)
{
    // H4: полный текст (stack trace, аргументы) — только при diagnostic=true
    message = executionEx.ToString() + " [diagnostic: true]";
}
return BuildErrorResponse(code, type, message, reqIdObj, diagnostic, execStateStr);
```

`ClassifyExecutionException` (Module.cs:1666+) — прежний метод async-ветки; порядок веток не менялся (MessageException → OperationCanceled → FileNotFound → ArgumentException-"not found" → `StartsWith("Plugin executing exception:", Ordinal)` → Timeout → BridgeUnavailable → INTERNAL_ERROR); diagnostic — снаружи классификатора в обеих ветках. Сигнатура `HasTypeInHierarchy`/`TruncateText` не менялась; вызовы классификатора: sync Module.cs:1421, async Module.cs:1545.

**Пять живых проверок (Robur edu pid 26440):** запросы/ответы сырыми кадрами через PipeBridgeClient.

| № | Запрос | Ответ | Статус |
|---|---|---|---|
| 1 | `execute uid=select_smdx_value args=[] timeoutMs=10000` (sync) | `status:error, code=PLUGIN_EXECUTION_FAILED, type=PluginExecutionFailed, message="Command 'select_smdx_value' failed", executionState=FAILED` | **PASSED** |
| 2 | `execute uid=select_smdx_value args=[] async=true` → `job_status` | immediate `{"jobId":"07b931bf...","state":"QUEUED"}`; job_status: `{"state":"ERROR","code":"PLUGIN_EXECUTION_FAILED","elapsedMs":5}`, `executionState=FAILED` | **PASSED** |
| 3 | `execute uid=updategui args=[] timeoutMs=30000` (sync) | `status:ok, executionState=COMPLETED, result={"value":null,"valueType":null,"serializationStatus":"ok"}` | **PASSED** |
| 4 | `execute uid=ghost_command_for_test_xyz args=[] timeoutMs=10000` (UID добавлен в allowlist на время теста, затем удалён) | `status:error, code=COMMAND_NOT_FOUND, type=CommandNotFound, message="Function 'ghost_command_for_test_xyz' not found.", executionState=FAILED` | **PASSED** |
| 5 | `execute uid=not_in_allowlist_xyz args=[]` | `status:error, code=NOT_ALLOWED, type=NotAllowed, message="command not in allowlist"` | **PASSED** |

Проверки 4 и 5 выполнены раздельно (разные ветви авторизации/поиска — по требованию ТЗ). Ping после перезапуска: pid 26440, bridgeVersion 0.3.6 (см. замечание о версиях).

## 8.4. TTL cleanup (§3.2)

**Diff:** inline-цикл очистки из `job_status` извлечён в метод:

```csharp
private static void CleanupExpiredJobs(DateTime nowUtc)   // Module.cs:1610
{
    foreach (KeyValuePair<string, AsyncJobState> kv in AsyncJobs)
    {
        AsyncJobState stale = kv.Value;
        if (stale.State >= AsyncJobState.Done &&
            (nowUtc - stale.CompletedUtc).TotalMilliseconds > BridgeConfig.AsyncJobTtlMs)
        {
            ((ICollection<KeyValuePair<string, AsyncJobState>>)AsyncJobs)
                .Remove(new KeyValuePair<string, AsyncJobState>(kv.Key, stale));
        }
    }
}
```

**Места вызова (оба подтверждены):** `job_status` — Module.cs:1145 (`CleanupExpiredJobs(nowUtc)`, nowUtc далее используется в elapsedMs); `StartAsyncJob` — Module.cs:1565 (`CleanupExpiredJobs(DateTime.UtcNow)` перед регистрацией новой задачи — закрытие накопления при отсутствии опросов).

**Подтверждения:** `AsyncJobTtlMs = 3600000L` не менялся (BridgeConfig, Module.cs:47); удаляются только `State >= Done` с `CompletedUtc` старше TTL — QUEUED/RUNNING по TTL не удаляются никогда; удаление — conditional `ICollection<KVP>.Remove(пара ключ+экземпляр)`: удаляется именно прочитанный экземпляр, более новая запись по тому же ключу не пострадает; потокобезопасность ConcurrentDictionary сохранена.

**Unit-тест:** не реализован — CleanupExpiredJobs private, работает со статическим словарём BridgeServer.AsyncJobs и реальным UtcNow; вынесение хранилища/времени в инъекцию ради теста — изменение поверхности вне объёма v0.3.7 (запрет «не менять то, что стабильно»). По критерию ТЗ §3.2: **PASSED — только Code inspection**; live-проверка полного 60-минутного TTL — **NOT_RUN** (явно указано; не выдавалась за выполненную).

## 8.5. Fresh install (§4.1) — LC7 = NOT_RUN

Проверка доступности платформ (2026-11-11, powershell `Test-Path` + Get-WindowsOptionalFeature): `C:\Program Files\Oracle\VirtualBox\VirtualBox.exe` — False; VMware Workstation (`...\VMware Workstation\vmware.exe`) — False; VMware Player — False; Hyper-V — запрос состояния требует повышения прав (ошибка DISM «Запрошенная операция требует повышения»). Альтернатива «отдельный Windows-профиль с пустым %LOCALAPPDATA%» — требует прав администратора и явного согласия пользователя. Восемь шагов §4.1 не выполнялись; LC7 = NOT_RUN с этой причиной (LIFECYCLE_TESTS.md). Выводы из dev-машины за fresh install не выдаются.

## 8.6. Регрессия (фактические результаты)

| Проверка | Результат |
|---|---|
| MSBuild (obj\v037, затем DLL+plugin в Bin) | Сборка успешно завершена, 0 ошибок |
| pytest | **43 passed**, 1 warning, 6.81 s |
| A1 pipe-суит (`tests/pipe_integration_client.py`) | **A1 pipe-проверки PASSED** |
| MCP E2E (`tests/python/mcp_e2e_probe.py`) | **19/19 PASSED** |
| sync `updategui` | `ok / COMPLETED` (§8.3, проверка 3) |
| sync `select_smdx_value` | `PLUGIN_EXECUTION_FAILED / FAILED` (§8.3, проверка 1) |
| async `select_smdx_value` | `ERROR / PLUGIN_EXECUTION_FAILED / FAILED` (§8.3, проверка 2) |
| sync несуществующий UID (в allowlist / без) | `COMMAND_NOT_FOUND` / `NOT_ALLOWED` (§8.3, проверки 4–5) |
| async `bridge_project_create` (mcp-smoke-v037, default dir) | immediate `QUEUED`; финал **DONE, elapsedMs=119868 (120.5 c), COMPLETED**, envelope.value `{"status":"ok","opened":true,"uri":".../Projects/mcp-smoke-v037.rbprojx"}` — в диапазоне 44–215 с, Form2 hang не наблюдался |

## 8.7. Не тестировалось

* **Fresh VM (LC7)** — NOT_RUN, причина в §8.5; production-hardening остаётся незакрытым.
* **Live TTL 60 минут** — NOT_RUN: CleanupExpiredJobs проверен Code inspection (§8.4); ожидание 60 минут не выполнялось (и по ТЗ не обязательно для v0.3.7).
* **W1–W2** — NOT_COVERED: overlapped/CancelIo-ветки не покрыты автотестами (pytest подменяет win32); транспорт оставлен как есть.
* **W3–W4** — NOT_COVERED: исходные формулировки не восстановлены.
* **LJ6 kill persistence** — NOT_COVERED: kill во время async-задачи не прогонялся.
* **Разбиение Module.cs** — запрещено в v0.3.7, v0.3.8.

## 8.8. Известные ограничения

* **Robur-Rail / production — BLOCKED** (лицензия только edu); ограничение сохранено в INSTALL.md.
* **Вечный RUNNING при Form2 hang** — документированное ограничение Robur edu (PROTOCOL.md «Зависание в UI», INSTALL.md, INSTRUCTIONS); наличие файла проекта само по себе не гарантирует полного завершения операции.
* **Classifier унифицирован** — единый `ClassifyExecutionException` для sync/async; поведение идентично v0.3.6 (проверки §8.3).
* **TTL live 60 минут** — не закрыт (Code inspection только).
* **Fresh install** — не закрыт (LC7 NOT_RUN).
* **Разбиение Module.cs** — v0.3.8 (план файлов — ТЗ_037 §3.3; критерий: MSBuild 0/0, pytest ≥ 43, E2E 19/19, A1 PASSED без изменения поведения).
* BridgeVersion — 0.3.6 (рефакторинг без изменения поведения; см. замечание в начале отчёта).
