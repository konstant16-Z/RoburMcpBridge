# PROTOCOL.md — Pipe-протокол RoburMcpBridge V1 (v0.4.6)

Внутренний протокол между внешним Python MCP-сервером (`robur_mcp`) и C#-плагином
`RoburMcpBridge` внутри запущенного Robur. Транспорт — Named Pipe в режиме
`PipeTransmissionMode.Message`; **одно соединение = один запрос = один ответ**
(Б9, вариант A: request-per-connection), без `\n` — граница сообщения определяется
`IsMessageComplete` на стороне C# и `PIPE_READMODE_MESSAGE` на стороне Python.

Имя пайпа: `Topomatic.RoburMcpBridge.<pid>.v1` — по экземпляру процесса Robur.
Обнаружение: реестр `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\instances\<pid>.json`
(публикуется ПОСЛЕ создания пайпа; `processStartTimeUtc` защищает от переиспользования PID).
Ограничение (v0.4.4 L-1, Won't fix): сравнение времени старта не учитывает DST fall-back —
в час осеннего перевода часов (1 раз в год) живой экземпляр может быть ошибочно отвергнут
как переиспользованный PID; обход — перезапуск Robur; P/Invoke `GetProcessTimes` — **won't fix** (v0.4.6-fix:
документировано в INSTALL.md; кандидат снят с повестки).

> Все нижеописанные инструменты используют `Plugins.Execute(uid, args)`,
> а не UI-команды. Ограничения редакции Robur (например, блокировка
> штатного UI-экспорта в edu) на MCP-инструменты не распространяются.

## Запрос (JSON; обязательны protocolVersion, requestId, action — остальное по action, Б8/L-15)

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

* **Обязательные для всех action**: `protocolVersion`, `requestId`, `action`.
  Остальные поля зависят от action или опциональны (`uid`/`args` — execute;
  `jobId` — job_status; `async`/`timeoutMs`/`diagnostic` — опциональны).
  Заголовок «все поля обязательны» относился к разбору корня запроса, а не к каждому полю.
* `protocolVersion` — обязателен, целое; несовпадение → `PROTOCOL_VERSION_MISMATCH`.
* `requestId` — обязателен, непустая строка; возвращается в ответе. Семантика
  `requestId: null`: сервер допускает его ТОЛЬКО в error-ответах на неразобранные
  запросы (`INVALID_JSON`, `FRAME_TOO_LARGE`, а также `BAD_REQUEST` до валидации
  requestId). Клиент `PipeBridgeClient` всегда шлёт `requestId` и считает
  `BAD_REQUEST` с `requestId: null` сбоем сервера (`BridgeProtocolError`).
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

`requestId: null` допустим в ошибках разбора кадра (`INVALID_JSON`, `FRAME_TOO_LARGE`) и в
`BAD_REQUEST`, вызванном отсутствием/пустотой самого `requestId` (v0.4.0 L6: эхо невозможно —
эхировать нечего).

### result для execute — конверт (О3)

```json
{ "value": <sanitized>, "valueType": "<System.Type.FullName до sanitize>", "serializationStatus": "ok | truncated | unsupported" }
```

* `truncated` — сработал глобальный бюджет элементов (5000), глубина (8) или лимит кадра; место подрезки помечено в `value` (`[Truncated]`, `[Cyclic Reference]`, …).
* `unsupported` — неизвестный тип: в `value` лежит `{valueType, serializationStatus: "unsupported"}`; `ToString()` и рефлексия по свойствам CAD-объектов не вызываются.
* `ping`/`version`/`list_commands` возвращают обычные словари (см. ниже), не конверт.

### capabilities (ping) — признаки уровня фич, не каталог команд

`ping.result.capabilities` (v0.3.9): `ping`, `version`, `list_commands`, `execute`, `job_status`,
`project_tools`. Это **признаки уровня фич**, а не перечень команд: каталог команд —
`list_commands` (`source=registry`, с `allowed` по allowlist). Флаг `project_tools` означает,
что группа `bridge_project_*` доступна **включая `bridge_project_close`** (v0.4.4 L-18:
код capabilities не фильтрует close отдельно — флаг покрывает все project_* команды);
состав и доступность конкретных UID — только через
`list_commands` (аудит v0.3.9 Q2: агент не должен считать project_* недоступными).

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
| `ERROR` | `{state, code, type, message, elapsedMs}` | `FAILED` (при `RESULT_SERIALIZATION_FAILED` в async — `COMPLETED`: команда реально выполнилась, v0.4.6 C2) |

* Ошибка классифицируется тем же кодом, что sync execute (MessageException →
  OperationCanceled → FileNotFound → ArgumentException-"not found" →
  `Plugin executing exception:` → Timeout → BridgeUnavailable → INTERNAL_ERROR);
  структурированные ошибки bridge-команд (`{status:"error", code}`) тоже переводятся в
  `ERROR` с исходным кодом. `message` — safe (без stack trace), полный текст — только
  при `diagnostic: true` в исходном запросе.
* Неизвестный или протухший jobId → `{"status":"error","error":{"code":"JOB_NOT_FOUND",
  "type":"JobNotFound","message":"unknown or expired jobId"},"executionState":null}`.
* **TTL:** завершённые (DONE/ERROR) хранятся 60 минут (`BridgeConfig.AsyncJobTtlMs`)
  после CompletedUtc, затем лениво удаляются при очередном job_status И при регистрации
  новой async-задачи (StartAsyncJob, v0.4.6 — уточнение); незавершённые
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
   * `bridge_env` → `result.value.defaultProjectDirectory` — доверенный каталог по умолчанию;
     `projectFolderConvention` — конвенция размещения (v0.4.1).
   * **Ожидаемый файл (v0.4.1, конвенция подпапки):** `<defaultProjectDirectory>/<sanitizedName>/<sanitizedName>.rbprojx`.
     `sanitizedName` брать из ответа `bridge_project_create` (поле `sanitizedName`; при
     `nameChanged=true` папка/файл называются sanitizedName, а не исходным name). Проверять
     также наличие папки `<defaultProjectDirectory>/<sanitizedName>/`.
3. Если файл существует, считать, что проект, вероятно, был создан, но **не считать это
   достаточным доказательством полного завершения операции**:
   * не запускать повторное создание;
   * проверить, открыт ли проект в Robur и доступен ли он;
   * если проект открыт и доступен, зафиксировать фактический результат как успешно
     созданный проект, несмотря на оставшийся `RUNNING`;
   * если состояние проекта проверить невозможно, сообщить о неопределённом результате
     и не повторять команду автоматически.
4. Если файла нет, результат операции не подтверждён. Не повторять команду автоматически
   (повтор при существующей непустой папке вернёт `PROJECT_FOLDER_CONFLICT` — M-9, но
  hang мог произойти и до создания папки). Проверить состояние Robur, диалоги и
   возможность завершения операции. Если Robur действительно заблокирован, закрыть
   диалог вручную либо перезапустить Robur.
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
| `BAD_REQUEST` | корень не объект; отсутствует/пуст `requestId`; отсутствует/не целое `protocolVersion` (v0.4.6 — bool/string/дробные отклоняются); отсутствует/пустой `action`; отсутствует `uid` в execute; пустой/не-строковый `jobId` в job_status (Б8) |
| `UNKNOWN_ACTION` | `action` не входит в список известных |
| `PROTOCOL_VERSION_MISMATCH` | `protocolVersion != 1` |
| `INVALID_JSON` | кадр не разбирается как JSON |
| `FRAME_TOO_LARGE` | кадр > 1 MiB (соединение закрывается) |
| `INVALID_ARGS` / `TOO_MANY_ARGS` | `args` не массив / вложенные значения / > 64 элементов; `timeoutMs` вне 1000…300000 |
| `NOT_ALLOWED` | UID нет в allowlist (О2) |
| `COMMAND_NOT_FOUND` | верхнеуровневый `ArgumentException` с "not found" от PluginManager (Б4: только точный тип, без наследников) |
| `PROJECT_NOT_FOUND` | **Только bridge-команды** `bridge_project_*` (v0.4.0 L5: scope по префиксу UID — для generic `[cmd]` `FileNotFoundException` → `PLUGIN_EXECUTION_FAILED`): через `FileNotFoundException` в sync-классификаторе либо через структурированную ошибку `{status:"error", code:"PROJECT_NOT_FOUND"}` в async |
| `PROJECT_NOT_OPENED` | **project_* tools (v0.3.9)**: команда требует открытый модельный проект, а `ActiveProject` отсутствует/не `ModelProject` (Robur на стартовой странице). Сначала `bridge_project_open`/`bridge_project_create` |
| `PROJECT_OPEN_FAILED` | **`bridge_project_open` (v0.4.0 M4)**: `openfile` вернул null |
| `PROJECT_CREATE_FAILED` | **`bridge_project_create` (v0.4.0 M4)**: `CreateProject` вернул null; сбой `Directory.CreateDirectory` (v0.4.3-патч L-2, живой отказ ФС — NOT_COVERED M-49) |
| `PROJECT_NOT_TRUSTED` | **open/create (v0.3.5/v0.4.0 M3)**: папка/файл вне доверенных хранилищ (`FileManager.HasDrive`); применён и к `bridge_project_open` |
| `ITEM_NOT_FOUND` | **project_* tools (v0.3.9)**: `activate_item`/`create_model`/`create_folder` — аргумент не разрешился ни в pathid, ни в имя узла |
| `ITEM_AMBIGUOUS` | **project_* tools (v0.3.9/v0.4.0 H1)**: аргумент-имя совпал у нескольких узлов дерева — использовать pathid из `bridge_project_list_models` (ветка достижима: поиск возвращает null при >1 совпадений) |
| `ACTIVATE_FAILED` | **`bridge_project_activate_item` (v0.4.0 M5)**: `activate` вернул false, а fallback `open` не подтвердил активацию; с v0.4.4 (L-19) — ВСЕГДА ошибка при неподтверждённой активации (раньше возвращался ok с `activated:false, via:"opened"`; модель могла быть открыта — проверять через `list_models`) |
| `SAVE_FAILED` | **`bridge_project_save` (v0.3.9)**: `ModelProject.Save()` бросил (в т.ч. `NotImplementedException` для Temporary-проектов) или вернул false (v0.4.0 L2) |
| `MODEL_CREATE_FAILED` | **project_* tools (v0.3.9)**: `mkitem` вернул null — молчаливый отказ лицензии или незарегистрированный редактор модели (см. ApiNotes/pitfalls.md §4); с v0.4.5 — также `mkitem`/`mkfolder` бросил `MessageException` (ФС, редактор, конфликт имени файла `sFileExists`, UnlockWrite/UpdateModelsMasterStatus в finally — Class139.method_24): для `bridge_project_create_model`/`bridge_project_create_folder` классифицируется как `MODEL_CREATE_FAILED`/`ModelCreateFailed`, НЕ `COMMAND_LOCKED_OR_REJECTED` (v0.4.5 M-64) |
| `UI_BUSY` | **v0.4.0 M9**: `list_commands` при занятом/недоступном UI-потоке — точный код вместо «пустого каталога». **Расширение v0.4.1 M-11**: `create_model`/`create_folder` при `TransactionManager.ActionIsExecuting` (гонка с UI-Undo) — повторить через короткий интервал |
| `PROJECT_FOLDER_CONFLICT` | **`bridge_project_create` (v0.4.1 M-8)**: подпапка `<folder>/<sanitizedName>/` существует и непуста — проект не создаётся (защита от затирания неполного проекта после `TIMED_OUT_RUNNING`); выбрать другое имя или очистить папку |
| `PATH_TOO_LONG` | **`bridge_project_create` (v0.4.1 H-5)**: путь до `.rbprojx` длиннее `MaxProjectPathLength` (200) — net48, long path не гарантирован; сократить имя/папку |
| `PROJECT_CLOSE_FAILED` | **`bridge_project_close` (v0.4.3)**: `Project.Close()` бросил или вернул false |
| `COMMAND_LOCKED_OR_REJECTED` | `MessageException` (по цепочке базовых типов), текст обрезается до 2000 символов |
| `COMMAND_CANCELLED` | `OperationCanceledException` |
| `PLUGIN_EXECUTION_FAILED` | `Exception0` Robur (текст не отдаётся — в нём stack trace и аргументы) |
| `COMMAND_TIMEOUT` | таймаут ожидания UI (`TIMED_OUT_NOT_STARTED` / `TIMED_OUT_RUNNING` в `executionState`) |
| `BRIDGE_UNAVAILABLE` | UI-поток/PluginManager недоступны |
| `BRIDGE_BUSY` | второй `execute` при незавершённом предыдущем (sync; в async-режиме не используется) |
| `JOB_NOT_FOUND` | `job_status` с неизвестным или протухшим jobId (v0.3.6; TTL — 60 мин после завершения) |
| `RESULT_SERIALIZATION_FAILED` | результат не сериализуется (Б6); команда реально выполнилась; для `job_status` — `requestId` и `executionState` сохраняются в failure-ответе (v0.4.4 M-1: переполнение `MaxJsonLength` больше не даёт `INTERNAL_ERROR` с `requestId: null`) |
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
* **Конвенция подпапки проекта (v0.4.1, коррекция 3.6):** проект создаётся в
  `<folder>/<sanitizedName>/<sanitizedName>.rbprojx`; (v0.4.4 L-7) расширение
  `.rbprojx` захардкожено в create/open — ограничение headless-режима: мост создаёт
  и открывает только rbproj-проекты, road/rail-проекты — из UI Robur; имя санитизируется (недопустимые
  символы → «_», сегменты `.`/`..` и зарезервированные имена Windows → `INVALID_ARGS`,
  хвостовые точки/пробелы → «_»); ответ несёт `requestedName`/`sanitizedName`/`nameChanged`/
  `projectFolder`/`folderExisted`/`backupPath`. Существующая **непустая** подпапка →
  `PROJECT_FOLDER_CONFLICT` (M-9: повтор после `TIMED_OUT_RUNNING` не затирает неполный
  проект). Артефакт Robur: `<имя>.~backup` — zip-бэкап папки проекта — Robur кладёт рядом
  с папкой; **при удалении проекта `~backup` не удаляется**, при повторном создании с тем
  же именем может содержать данные предыдущего (L-3). Поле `backupPath` в ответе —
  **ожидаемый** путь (сиблинг папки проекта); фактическое появление `~backup` зависит от
  Robur (после сохранения) — для созданного проекта проверять `<projectFolder>.~backup`
  по месту, а не по ответу (v0.4.2 M-1). `nameChanged=true` отражает ТОЛЬКО санитизацию
  недопустимых символов / reserved / длины; Trim пробелов по краям изменением не
  считается (v0.4.2 L-4).
* `bridge_project_open` — повторный вызов с тем же путём безопасен (открывает тот же проект),
  но во время выполняющегося create тоже вернёт `BRIDGE_BUSY`.
* **project_* tools (v0.3.9)**:
  * `bridge_project_get_active`, `bridge_project_list_models` — чтение, безопасно повторять всегда.
  * `bridge_project_save` — после успешного ответа повтор безопасен (сохранение уже
    выполнено); после неизвестного исхода не повторять вслепую — проверить `modified`
    через `bridge_project_get_active`.
  * `bridge_project_activate_item` — не идемпотентен (меняет активный контекст);
    повтор после неизвестного исхода — сначала `bridge_project_get_active`. Ответ несёт
    `newlyOpened` (открыто ЭТИМ вызовом) и `isOpen` (открыто сейчас после активации)
    (v0.4.2 L-5).
  * `bridge_project_close` (v0.4.3) — закрывает ВСЕ открытые проекты headlessly, БЕЗ
    диалога сохранения: для каждого с `Modified` сначала `Save()` (по умолчанию —
    сохранить; при сбое сохранения проект НЕ закрывается → `SAVE_FAILED` в его записи).
    Ответ: `{closed: <кол-во>, saved, failed, total, projects: [{alias, uri, hadChanges,
    saved, closed, savedModels, error?}]}`. Поля сохранения (v0.4.4 L-19): `saved` —
    выполнился ли `Project.Save()` ПРОЕКТА (уровень 1); `savedModels` — сколько
    изменённых МОДЕЛЕЙ сохранено `node.Save(false)` (уровень 2); `hadChanges` — были ли
    изменения на любом уровне (`project.Modified`, сохранённые модели, сбой сохранения
    модели). После закрытия `get_active` → `opened:false`;
    повтор → `PROJECT_NOT_OPENED`. Сбой Close() у отдельного проекта — `error` в его записи,
    общий статус остаётся ok. Закрывает только ModelProject (rbproj): для non-ModelProject
    (road/rail/culverts/pipes в UI-сеансе) Close() вызывает CanClose() => true и закрывает
    без сохранения — bridge_project_close такие проекты не закрывает (возвращает error в
    записи, проект остаётся открыт). В headless non-ModelProject не встречается.
    Сохранение двухуровневое (v0.4.4-fix: порядок в этом тексте был перепутан —
    фактически ПЕРВЫМИ сохраняются изменённые модели, ПРОЕКТ — последним):
    сначала каждая изменённая модель проекта — `node.Save(false)` (Project.Save() НЕ
    сохраняет произвольные изменённые модели — без этого шага Close() открывает
    SaveRequest-диалоги по каждой грязной модели, наблюдение пользователя), ЗАТЕМ
    `Project.Save()` (проект + locked-write/local модели) — ставит `Modified=false`
    последним и завершает асинхронное сохранение моделей до `Close()`.
  * `bridge_project_create_model` — **не идемпотентен**: повтор после неизвестного
    исхода может создать дубль узла (mkitem не проверяет существование).
  * `bridge_project_create_folder` — идемпотентен по (parent, name): существующая папка
    возвращается с `existing:true`, дубль не создаётся. Коды ошибок (v0.4.0 L7, расширенная
    таблица): `PROJECT_NOT_OPENED`, `INVALID_ARGS` (имя занято не-папкой, parent не папка),
    `ITEM_NOT_FOUND`/`ITEM_AMBIGUOUS` (parent не разрешился), `MODEL_CREATE_FAILED` (mkitem
    вернул null).
* Параллельные `execute` невозможны: гейт занятости отдаёт второму запросу `BRIDGE_BUSY`
  (код входит в `SAFE_RETRY_CODES` клиента — повтор безопасен).

## Безопасность

* ACL пайпа: Allow текущему SID; Deny `NetworkSid` (S-1-5-2). Deny `WorldSid` НЕ ставится — он блокирует владельца (Б7).
* Allowlist: `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\allowlist.txt` — один UID на строку, `#` — комментарий, перечитывается на каждый вызов. Нет файла → запрет всего (О2). **Scope allowlist (v0.4.0 L8): ограничивает только pipe-клиента моста** — выполнение `[cmd]`-команд внутри самого Robur (меню, hotkeys, broadcasts, другие плагины через `Plugins.Execute`) allowlist не ограничивает.
* **Монополизация sync-execute (v0.4.0 M10):** синхронный `execute` занимает гейт моста до завершения команды или таймаута — параллельные `ping`/`job_status`/`list_commands` в это время не обслуживаются (K2, request-per-connection, клиенты стоят в очереди на пайпе). `TIMED_OUT_RUNNING` **не гарантирует отмены** команды — она может продолжать выполняться в UI-потоке; для неидемпотентных команд (`bridge_project_create`, `bridge_project_create_model`) это означает: не повторять и не считать `TIMED_OUT_RUNNING` отменой.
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

**Механизм 2 (v0.4.4-fix, подтверждён live):** частая причина зависания/диалогов create —
**ГРЯЗНЫЙ предыдущий проект**: авто-закрытие предыдущего при `CreateProject` показывает
SaveRequest-диалог (ждёт человека) → create висит до таймаута, в UI висит диалог.
Митигация — перед новым `create` вызвать `bridge_project_close` (save-by-default:
сохраняет изменённые модели и проект молча, ProjectList пуст → create без диалогов;
замер v0.4.4: create 6.7–10 с против 97 с/таймаут при грязном предыдущем).

### Dedup в корне не работает (v0.4.5, evidence Class139.method_24)

`PluginCoreOps.CreateModel` перед `mkitem` выполняет dedup-поиск по
`folderModel.Uri` + имени. У **корня проекта** `Uri` — это файл проекта
(`*.rbprojx`), поэтому `FindModel(folder.Uri, name)` существующий узел в корне
не находит → dedup промахивается → `mkitem` бросает `MessageException`
(`Resources.sFileExists`) → с v0.4.5 клиент получает `MODEL_CREATE_FAILED`/
`ModelCreateFailed` (раньше — `COMMAND_LOCKED_OR_REJECTED`, неверная семантика).
Практическое правило для агентов: при создании модели в КОРНЕ проекта после
`MODEL_CREATE_FAILED` с «file exists» — имя занято; выбрать другое имя или
создавать в подпапке (там dedup-цикл работает, `deduplicated=true`).
Задокументировано в отчёте 30 §3; evidence — Decompilation 16.0.62.12
(Class139.method_24, FindModelFromFullPath).
