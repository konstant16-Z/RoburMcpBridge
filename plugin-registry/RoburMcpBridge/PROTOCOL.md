# PROTOCOL.md — Pipe-протокол RoburMcpBridge V1 (v0.3.6)

Внутренний протокол между внешним Python MCP-сервером (`robur_mcp`) и C#-плагином
`RoburMcpBridge` внутри запущенного Robur. Транспорт — Named Pipe в режиме
`PipeTransmissionMode.Message`; **одно соединение = один запрос = один ответ**
(Б9, вариант A: request-per-connection), без `\n` — граница сообщения определяется
`IsMessageComplete` на стороне C# и `PIPE_READMODE_MESSAGE` на стороне Python.

Имя пайпа: `Topomatic.RoburMcpBridge.<pid>.v1` — по экземпляру процесса Robur.
Обнаружение: реестр `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\instances\<pid>.json`
(публикуется ПОСЛЕ создания пайпа; `processStartTimeUtc` защищает от переиспользования PID).

## Запрос (JSON, все поля обязательны — Б8)

```json
{
  "protocolVersion": 1,
  "requestId": "<непустая строка>",
  "action": "ping | version | list_commands | execute | job_status",
  "uid": "<только для execute>",
  "args": ["только для execute; плоские скаляры"],
  "async": false,
  "jobId": "<только для job_status>",
  "timeoutMs": 60000,
  "diagnostic": false
}
```

* `protocolVersion` — обязателен, целое; несовпадение → `PROTOCOL_VERSION_MISMATCH`.
* `requestId` — обязателен, непустая строка; возвращается в ответе.
* `args` — только `null/bool/string/int/long/double/decimal`; вложенные объекты и массивы → `INVALID_ARGS`; максимум `MaxArgs = 64`.
* `timeoutMs` (только sync execute) — 1000…300000, по умолчанию 60000; создание/открытие проекта — 240000. В async-режиме игнорируется.
* `async` (только execute, v0.3.6) — опциональный bool, по умолчанию false; см. «Async execute / start-poll».
* `jobId` (только job_status, v0.3.6) — обязателен, непустая строка.

## Ответ

```json
{
  "protocolVersion": 1,
  "requestId": "<эхо>",
  "status": "ok | error",
  "error": null | { "code": "...", "type": "...", "message": "...", "diagnostic": false },
  "result": null | <конверт или данные>,
  "executionState": null | "COMPLETED | FAILED | TIMED_OUT_NOT_STARTED | TIMED_OUT_RUNNING | COMPLETED_AFTER_TIMEOUT | CLIENT_DISCONNECTED"
}
```

`requestId: null` допустим **только** в ошибках разбора кадра: `INVALID_JSON`, `FRAME_TOO_LARGE`.

### result для execute — конверт (О3)

```json
{ "value": <sanitized>, "valueType": "<System.Type.FullName до sanitize>", "serializationStatus": "ok | truncated | unsupported" }
```

* `truncated` — сработал глобальный бюджет элементов (5000), глубина (8) или лимит кадра; место подрезки помечено в `value` (`[Truncated]`, `[Cyclic Reference]`, …).
* `unsupported` — неизвестный тип: в `value` лежит `{valueType, serializationStatus: "unsupported"}`; `ToString()` и рефлексия по свойствам CAD-объектов не вызываются.
* `ping`/`version`/`list_commands` возвращают обычные словари (см. ниже), не конверт.

### list_commands (О1) — источник только runtime

```json
{
  "status": "ok", "source": "registry", "complete": true,
  "executionAvailabilityVerified": false,
  "total": 42, "count": 42, "truncated": false,
  "warnings": [],
  "commands": [ { "uid": "bridge_status", "assembly": "RoburMcpBridge", "allowed": true } ]
}
```

Порядок: сначала `bridge_start`/`bridge_status`, затем allowed=true (по алфавиту), затем
остальные (по алфавиту); максимум 20000 записей (`truncated: true`; на Robur edu 3573 —
все доступны, ответ ~280 КБ). `warnings: ["plugin registry is empty"]` если реестр
плагинов пуст. Fallback на JSON-кэши удалён (О1).

### Scope list_commands (v0.3.6)

`list_commands` возвращает UID из `PluginManager.GetTasks("functions")` — **только
зарегистрированные команды плагинов** (на Robur edu — 115 сборок, 3573 UID). Встроенные
`[cmd]`-методы хоста Robur.exe (Class139: `updategui`, `clearcache`,
`select_smdx_value`, …) в этот список **не попадают**, но исполняются через `execute`
(если UID в allowlist).

* Отсутствие UID в `list_commands` ≠ `COMMAND_NOT_FOUND` при execute: execute работает
  по allowlist, а не по списку.
* **Рекомендация ИИ-агенту:** не полагайтесь на `list_commands` как на полный каталог.
  Если UID известен (из документации/шаблона) — вызывайте `execute`, предварительно
  убедившись, что UID в allowlist (поле `allowed` в list_commands; отсутствие в списке
  не запрещает — попробуйте execute: `NOT_ALLOWED` ответит точно).

## Async execute / start-poll (v0.3.6)

Долгие команды (`bridge_project_create` — 44–215 с) превышают типовые MCP-таймауты
клиентов. `async: true` в execute возвращает `jobId` немедленно (< 100 мс), команда
выполняется в UI-очереди; состояние опрашивается `job_status`.

**Старт:** execute с `"async": true` (валидация та же: uid, allowlist, args; `timeoutMs`
игнорируется; `BRIDGE_BUSY` в async-режиме не используется — async не занимает гейт):

```json
{ "protocolVersion": 1, "requestId": "...", "action": "execute",
  "uid": "...", "args": [...], "async": true, "diagnostic": false }
```

Ответ немедленный:

```json
{ "protocolVersion": 1, "requestId": "...", "status": "ok", "error": null,
  "result": { "jobId": "<uuid>", "state": "QUEUED" }, "executionState": null }
```

**Опрос:** `{"action": "job_status", "jobId": "<uuid>"}`. Читает `ConcurrentDictionary`
напрямую — без UiDispatcher и без гейта занятости; sequential accept (request-per-connection)
обслуживает опросы короткими запросами, пока UI занят длинной командой.

| state | result | executionState |
|---|---|---|
| `QUEUED` | `{state, startedUtc, elapsedMs}` | null |
| `RUNNING` | `{state, startedUtc, elapsedMs}` | `TIMED_OUT_RUNNING` |
| `DONE` | `{state, envelope: {value, valueType, serializationStatus}, elapsedMs}` | `COMPLETED` |
| `ERROR` | `{state, code, type, message, elapsedMs}` | `FAILED` |

* Ошибка классифицируется тем же кодом, что sync execute (MessageException →
  OperationCanceled → FileNotFound → ArgumentException-"not found" →
  `Plugin executing exception:` → Timeout → BridgeUnavailable → INTERNAL_ERROR);
  структурированные ошибки bridge-команд (`{status:"error", code}`) тоже переводятся в
  `ERROR` с исходным кодом. `message` — safe (без stack trace), полный текст — только
  при `diagnostic: true` в исходном запросе.
* Неизвестный или протухший jobId → `{"status":"error","error":{"code":"JOB_NOT_FOUND",
  "type":"JobNotFound","message":"unknown or expired jobId"},"executionState":null}`.
* **TTL:** завершённые (DONE/ERROR) хранятся 60 минут (`BridgeConfig.AsyncJobTtlMs`)
  после CompletedUtc, затем лениво удаляются при очередном job_status; незавершённые
  (QUEUED/RUNNING) не удаляются, пока жив мост.
* Параллельные async-задачи не ограничиваются явным лимитом: UI-очередь сериализует
  выполнение (одна команда в UI за раз), остальные ждут с state=QUEUED.
* **Рекомендации клиенту:** опрос раз в 1–3 с; `JOB_NOT_FOUND` — протух; повтор
  `bridge_project_create` после неизвестного исхода по-прежнему запрещён (см.
  «Идемпотентность») — проверяйте файл проекта.
#### Зависание в UI (вечный RUNNING / QUEUED)

Известное ограничение Robur edu: `bridge_project_create` внутри `ApplicationHost.CreateProject`
может не возвращать управление, пока открыто окно ленты Robur (`Form2`). В sync execute это
приводит к `TIMED_OUT_RUNNING` (см. «Известное ограничение Robur edu»). В async `job_status`
продолжает показывать `state=RUNNING` с **растущим `elapsedMs`** и не переходит в
`DONE`/`ERROR`, пока операция не получит возможность завершиться.

**Что делать ИИ-агенту при `RUNNING` с `elapsedMs > 120000`:**

1. **Не повторять** `bridge_project_create`: повторный вызов может создать второй проект.
2. Проверить, существует ли файл проекта:
   * `bridge_env` → `result.value.defaultProjectDirectory` — доверенный каталог по умолчанию.
   * Ожидаемый файл: `<name>.rbprojx` в этом каталоге.
3. Если файл существует, считать, что проект, вероятно, был создан, но **не считать это
   достаточным доказательством полного завершения операции**:
   * не запускать повторное создание;
   * проверить, открыт ли проект в Robur и доступен ли он;
   * если проект открыт и доступен, зафиксировать фактический результат как успешно
     созданный проект, несмотря на оставшийся `RUNNING`;
   * если состояние проекта проверить невозможно, сообщить о неопределённом результате
     и не повторять команду автоматически.
4. Если файла нет, результат операции не подтверждён. Не повторять команду автоматически.
   Проверить состояние Robur, диалоги и возможность завершения операции. Если Robur
   действительно заблокирован, закрыть диалог вручную либо перезапустить Robur.
5. После перезапуска Robur незавершённые async-задачи не восстанавливаются. Их состояние
   теряется вместе с процессом.

**Что делать при `state=QUEUED` с `elapsedMs > 60000`:**

1. UI-поток занят: возможные причины — модальный диалог, sync execute или предыдущая
   async-задача.
2. Задача не потеряна: она ожидает выполнения в UI-очереди.
3. **Не повторять команду** — продолжать опрос `job_status`.
4. Если `QUEUED` сохраняется более 300000 мс, Robur может быть заблокирован модальным
   диалогом или другой операцией. Проверить UI Robur; при необходимости закрыть диалог
   вручную или перезапустить Robur.

**Важно:**

* TTL не действует на `QUEUED` и `RUNNING`: такие задания остаются в `AsyncJobs`, пока
  работает мост.
* При перезапуске или аварийном завершении Robur все `QUEUED`/`RUNNING` задания теряются.
* Потеря ответа `execute async` или неизвестное состояние задания не являются основанием
  для автоматического повтора команды с побочными эффектами.
* `jobId` — идентификатор отслеживания, а не гарантия exactly-once выполнения.

**Рекомендация:** в `bridge_project_create` передавать `folder` явно —
`DefaultProjectDirectory`, полученный из `bridge_env`. По результатам v0.3.6 создание в
доверенном каталоге занимало 43–113 с. Попытка использовать `%TEMP%` отклонялась с
`PROJECT_NOT_TRUSTED` примерно за 0.1 с (v0.3.5).

* Sync execute не изменён: `async` опционален, по умолчанию false; `timeoutMs` сохранён
  для старых клиентов.

## Коды ошибок

| Код | Когда |
|---|---|
| `BAD_REQUEST` | корень не объект; отсутствует/пуст `requestId`; отсутствует/не целое `protocolVersion`; отсутствует/пустой `action`; отсутствует `uid` в execute (Б8) |
| `UNKNOWN_ACTION` | `action` не входит в список известных |
| `PROTOCOL_VERSION_MISMATCH` | `protocolVersion != 1` |
| `INVALID_JSON` | кадр не разбирается как JSON |
| `FRAME_TOO_LARGE` | кадр > 1 MiB (соединение закрывается) |
| `INVALID_ARGS` / `TOO_MANY_ARGS` | `args` не массив / вложенные значения / > 64 элементов; `timeoutMs` вне 1000…300000 |
| `NOT_ALLOWED` | UID нет в allowlist (О2) |
| `COMMAND_NOT_FOUND` | верхнеуровневый `ArgumentException` с "not found" от PluginManager (Б4: только точный тип, без наследников) |
| `PROJECT_NOT_FOUND` | **Только bridge-команды** `bridge_project_open`/`bridge_project_create`: через `FileNotFoundException` в sync-классификаторе либо через структурированную ошибку `{status:"error", code:"PROJECT_NOT_FOUND"}` в async. Для generic `[cmd]` отсутствие файла НЕ классифицируется как `PROJECT_NOT_FOUND`: если Robur вернул обёртку `Plugin executing exception:`, результат — `PLUGIN_EXECUTION_FAILED` (v0.3.7, scope уточнён) |
| `COMMAND_LOCKED_OR_REJECTED` | `MessageException` (по цепочке базовых типов), текст обрезается до 2000 символов |
| `COMMAND_CANCELLED` | `OperationCanceledException` |
| `PLUGIN_EXECUTION_FAILED` | `Exception0` Robur (текст не отдаётся — в нём stack trace и аргументы) |
| `COMMAND_TIMEOUT` | таймаут ожидания UI (`TIMED_OUT_NOT_STARTED` / `TIMED_OUT_RUNNING` в `executionState`) |
| `BRIDGE_UNAVAILABLE` | UI-поток/PluginManager недоступны |
| `BRIDGE_BUSY` | второй `execute` при незавершённом предыдущем (sync; в async-режиме не используется) |
| `JOB_NOT_FOUND` | `job_status` с неизвестным или протухшим jobId (v0.3.6; TTL — 60 мин после завершения) |
| `RESULT_SERIALIZATION_FAILED` | результат не сериализуется (Б6); команда реально выполнилась |
| `INTERNAL_ERROR` | всё остальное (сообщение обезличено) |

Классификация (Б4) — строго по типу исключения с обходом базовых типов; проверок
`exMsg.Contains(...)` нет. `diagnostic: true` в запросе добавляет полный `ex.ToString()`
(только для отладки — в тексте аргументы и stack trace).

## Идемпотентность

* `ping`, `version`, `list_commands` — идемпотентны, безопасно повторять всегда.
* `job_status` — идемпотентный опрос, безопасно повторять (v0.3.6).
* `execute` — **не идемпотентен по определению**: команда может иметь любые побочные эффекты.
* `bridge_project_create` — **не идемпотентен** (bonus, вне исходного ТЗ): повторный вызов
  создаёт второй проект. После `TIMED_OUT_RUNNING`/`BridgeOutcomeUnknown` НЕ повторять —
  проверять факт создания по файлу проекта или `robur_bridge_status`.
* `bridge_project_open` — повторный вызов с тем же путём безопасен (открывает тот же проект),
  но во время выполняющегося create тоже вернёт `BRIDGE_BUSY`.
* Параллельные `execute` невозможны: гейт занятости отдаёт второму запросу `BRIDGE_BUSY`
  (код входит в `SAFE_RETRY_CODES` клиента — повтор безопасен).

## Безопасность

* ACL пайпа: Allow текущему SID; Deny `NetworkSid` (S-1-5-2). Deny `WorldSid` НЕ ставится — он блокирует владельца (Б7).
* Allowlist: `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\allowlist.txt` — один UID на строку, `#` — комментарий, перечитывается на каждый вызов. Нет файла → запрет всего (О2).
* Пайп и registry — только текущий пользователь; имя пайпа с PID изолирует несколько экземпляров Robur.
* Журнал: `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\bridge.log` (без args и результатов); трассировка загрузки — `ROBUR_MCP_TRACE=1` → `%TEMP%\roburmcp-bootstrap.log`.

## Известное ограничение Robur edu (2026-11-11)

`bridge_project_create` (внутри — `ApplicationHost.CreateProject`) может **не возвращать
управление, пока живо окно ленты Robur** (`Form2` — отдельное top-level окно с заголовком
без имени проекта). Проект при этом создаётся и открывается сразу (файл на диске, окно
проекта активно), но ответ не уходит: клиент получает `COMMAND_TIMEOUT` с
`executionState = TIMED_OUT_RUNNING`. **Повторять команду в этом состоянии нельзя** —
будет создан второй проект. Правильная реакция: проверить факт создания (файл проекта,
`robur_bridge_status`) или закрыть окно ленты — вызов вернётся. При живой работе
пользователя ограничение проявляется редко (98–215 с на создание).
