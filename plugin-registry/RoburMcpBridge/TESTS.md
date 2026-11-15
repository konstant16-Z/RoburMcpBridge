# TESTS.md — реестр функциональных требований (MCP-слой, протокол клиента, async, dispatcher)

**Дата:** 2026-11-15 (v0.4.0, ТЗ v0.4.0; реестр выделен из общего TESTS.md v0.3.6 — §2.5 ТЗ_037)
**Правило статуса:** каждый ID имеет ровно один статус: PASSED / NOT_COVERED / MANUAL / NOT_RUN / MOVED.
Тип доказательства указывается отдельно (Live / Automated test / Unit / Code inspection / Documentation) и не заменяет статус.
**Смежные реестры (ID не дублируются):** [TRANSPORT_TESTS.md](TRANSPORT_TESTS.md) — W/T; [LIFECYCLE_TESTS.md](LIFECYCLE_TESTS.md) — LC/LJ/R.
Требования M1–M8 — ТЗ rev.6 §9 (Python MCP), M9–M11 — ТЗ_039 §7 (project_* tools), M12–M15 — аудит v0.3.9 §3.2 (предложены ревьюером как M15–M18; перенумерованы без дыр, маппинг в отчёте 30 §3.2), M16–M24 — ТЗ v0.4.0 §7 (аудит v0.3.9; M24 — находка live-приёмки v0.4.0), M25–M36 — ТЗ v0.4.1 §7, M39–M45 — ТЗ v0.4.2 §5, M46 — v0.4.3 (close), M47–M50 — ТЗ v0.4.3-патч, N1–N15 — rev.5 C2, A1–A9 — ТЗ_036 §6, U1-x — отчёт 22 (§2.2).

## MCP SDK layer (server.py) — M1–M50

| ID | Требование | Тест / источник | Файл / расположение | Тип доказательства | Статус |
|---|---|---|---|---|---|
| M1 | server/discover → protocolVersion 2026-07-28 | initialize: serverInfo в ответе (версию ставит MCP SDK v2) | tests/python/mcp_e2e_probe.py (проверка 1) | Live | MANUAL |
| M2 | tools/list → полный набор тулзов | test_tools_are_listed (6 тулзов с v0.3.6, 12 с v0.3.9) | test_server.py | Automated test | PASSED |
| M3 | robur_list_commands → executionAvailabilityVerified:false проходит насквозь | test_list_commands_passes_availability_flag | test_server.py | Automated test | PASSED |
| M4 | robur_execute → UID strip + плоские args | test_execute_passes_stripped_uid_and_args (uid list_anotatiove_scales) | test_server.py | Automated test | PASSED |
| M5 | robur_execute несуществующий UID → is_error=True | test_rejected_becomes_tool_error_with_code; e2e «неизвестный UID» | test_server.py + mcp_e2e_probe.py | Automated test + Live | PASSED |
| M6 | retry при отсутствии Pipe (до deadline), сдача без отправки | test_retries_open_until_pipe_appears, test_waits_for_instance_to_appear, test_gives_up_after_connect_timeout_without_sending | test_bridge_client.py | Automated test | PASSED |
| M7 | args не-массив → ToolError до вызова моста | test_empty_uid_and_nested_args_are_rejected_before_calling_bridge | test_server.py | Automated test | PASSED |
| M8 | retry не происходит после timeout/отправки | test_read_timeout_never_retries, test_read_error_after_send_never_retries, test_partial_write_is_unknown_outcome_and_never_retried | test_bridge_client.py | Automated test | PASSED |
| M9 | 6 project_* tools → uid/args по контракту ТЗ_039 §2 | test_project_tools_pass_uid_and_args | test_server.py | Automated test | PASSED |
| M10 | пустые обязательные строки project_* tools отклоняются до моста | test_project_tools_validate_required_strings | test_server.py | Automated test | PASSED |
| M11 | project_struct live: get_active → list_models → create_folder → create_model(dtm) → activate_item → save; дедупликация имени (deduplicated/requestedName); негативные PROJECT_NOT_OPENED/ITEM_NOT_FOUND/INVALID_ARGS | tests/python/project_struct_probe.py (33/33) | tests/python/project_struct_probe.py | Live | PASSED |
| M12 | create_model orphan-cleanup на живом негативном пути (сбой после создания узла) | нет воспроизводимого негатива на edu: INVALID_ARGS отбраковывается до mkitem, license-null возвращает null узла (отчёт 30 §3.1, п. 2.2) | — | Analysis (Live-воспроизведение недоступно на edu) | NOT_COVERED |
| M13 | existing=true при реальной коллизии: создать папку → создать снова → существующий узел, дубля нет | struct-проба «create_folder: ok, pathid» + «existing=false в первый раз» + «повер → existing=true» (тот же URI) | tests/python/project_struct_probe.py | Live | PASSED |
| M14 | activate_item на чертёж (application/dwg) — документный механизм: прямое OpenModel + окно редактора (editorWindowActivated), план-слой к чертежам неприменим | struct-проба dwg-блок: «create_model dwg: ok, uri с .dwp» + «activate_item dwg: окно активировано (editor-window)»; механизм портирован с эталона konstant16-Z/robur-mcp (ProjectTools.ActivateProjectItem) | tests/python/project_struct_probe.py | Live | PASSED |
| M15 | create_model с занятым preferredName → дедуп <name>(1), deduplicated=true, requestedName передан | struct-проба «повтор → deduplicated=true, name=ЦММ-проба(1)» + «pathid различаются» | tests/python/project_struct_probe.py | Live | PASSED |
| M16 | ТЗ v0.4.0 H1: activate_item по имени при двух узлах-тёзках → ITEM_AMBIGUOUS (ветка достижима: FindByName возвращает null при matches>1) | struct-проба H1-блок («тёзка создана в другой папке» + «activate_item … -> ITEM_AMBIGUOUS»); C# unit FindByName ambiguous | tests/python/project_struct_probe.py; tests/csharp/projecttools/Program.cs | Live + Automated test | PASSED |
| M17 | ТЗ v0.4.0 M1: create_folder с именем, занятым не-папкой → INVALID_ARGS; existing только для настоящих папок | struct-проба M1-блок; C# unit FindChildByName expectedModelType | tests/python/project_struct_probe.py; tests/csharp/projecttools/Program.cs | Live + Automated test | PASSED |
| M18 | create_model: белый список dtm/application/dwg с автодополнением расширения документа (.sfcx/.dwp); всё прочее → INVALID_ARGS | struct-проба M2-блок («folder» → INVALID_ARGS) + dwg-блок («uri с .dwp»); находка: именованный mkitem без расширения создаёт узел без документа (инвалид) | tests/python/project_struct_probe.py; Module.cs (ModelDocumentExtension) | Live + Code inspection (bridge) | PASSED |
| M19 | ТЗ v0.4.0 H2: шаблон вне InstalledTemplatePath («..», абсолютный, голое имя не найдено) → INVALID_ARGS | struct-проба H2-блок; C# unit ResolveTemplate containment (4 кейса) | tests/python/project_struct_probe.py; tests/csharp/projecttools/Program.cs | Live + Automated test | PASSED |
| M20 | ТЗ v0.4.0 M3: bridge_project_open вне доверенных хранилищ (%TEMP%) → PROJECT_NOT_TRUSTED | struct-проба M3-блок | tests/python/project_struct_probe.py | Live | PASSED |
| M21 | ТЗ v0.4.0 M9/L10: UI_BUSY → ToolError, без «safe to retry» | test_ui_busy_is_tool_error_without_retry_advice | test_server.py | Automated test | PASSED |
| M22 | ТЗ v0.4.0 M4: PROJECT_OPEN_FAILED / PROJECT_CREATE_FAILED → ToolError с кодом | test_project_open_create_failed_are_tool_errors | test_server.py | Automated test | PASSED |
| M23 | ТЗ v0.4.0 M6/M7/M8: began-флаг транзакций + orphan-cleanup по diff реестра (bridge-side защита «создал и бросил») | Code inspection Module.cs/ProjectArgs.cs (SnapshotChildUris/RemoveNewChildren; began-паттерн) | Module.cs; ProjectArgs.cs | Code inspection (bridge) | PASSED; live-негатив хоста — по-прежнему NOT_COVERED (M12) |
| M24 | Перечисление дерева/поиск/существование — по реестру ModelProject.GetModelIds(), не по GetChilds (контейнеры наполняются лениво; у свежих папок GetChilds пуст — M1 пропускал занятое имя) | Code inspection ProjectArgs.cs (GetRegistryModels/FindByName/FindChildByName/RegistryPathId) + live: struct-проба M1/H1-блоки и list_models после создания моделей | ProjectArgs.cs; Module.cs | Code inspection (bridge) + Live | PASSED |
| M25 | ТЗ v0.4.1 H-1: принадлежность каталогу — только ПРЯМЫЕ дети (BelongsToDirDirect); имя 2-го уровня в корне — existing=false | C# unit BelongsToDirDirect (4 кейса: прямой/3-й уровень/соседний каталог/2-й уровень); struct-проба «H-1: имя 2-го уровня в корне — existing=false» | tests/csharp/projecttools/Program.cs; tests/python/project_struct_probe.py | Automated test + Live | PASSED |
| M26 | ТЗ v0.4.1 H-2: вложенность 3+ уровней — list_models видит все уровни; create_model во вложенной папке с занятым именем → deduplicated=true | struct-проба H-2-блок (4 уровня, 16 узлов; «Глубокая(1)») | tests/python/project_struct_probe.py | Live | PASSED |
| M27 | ТЗ v0.4.1 M-10: pathid round-trip — activate_item по pathid каждой модели из list_models (кроме корня-контейнера и папок — они не активируются) | struct-проба M-10 (7 моделей) | tests/python/project_struct_probe.py | Live | PASSED |
| M28 | ТЗ v0.4.1 H-4: санитизация имени проекта (..: сегменты, reserved Windows, ':*?/' → '_', хвостовые точки/пробелы → '_', длина, пустое) | C# unit SanitizeProjectName (9 кейсов); live-негативы name '..'/'CON' → INVALID_ARGS; live-ответ nameChanged=true — Form2-зависим (SKIP при зависании create) | tests/csharp/projecttools/Program.cs; tests/python/project_struct_probe.py | Automated test + Live | PASSED |
| M29 | ТЗ v0.4.1 H-5: имя ≤100, но путь >200 → PATH_TOO_LONG | struct-проба «H-5: длинное имя -> PATH_TOO_LONG» | tests/python/project_struct_probe.py | Live | PASSED |
| M30 | ТЗ v0.4.1 M-8: существующая непустая подпапка → PROJECT_FOLDER_CONFLICT (повтор после TIMED_OUT_RUNNING не затирает неполный проект) | struct-проба «M-8: существующая непустая папка -> PROJECT_FOLDER_CONFLICT» | tests/python/project_struct_probe.py | Live | PASSED |
| M31 | ТЗ v0.4.1 M-11: BeginUpdate при ActionIsExecuting → UI_BUSY | Code inspection Module.cs (create_model/create_folder; ActionIsExecuting подтверждён в базе Bin) | Module.cs | Code inspection (bridge) | PASSED; live-гонка с UI-Undo не воспроизводится офлайн — NOT_COVERED |
| M32 | ТЗ v0.4.1 M-1: кумулятивный бюджет санитайзера MaxSerializedBytes (512 KiB) | C# unit: 100×10 KiB строк → Truncated=true | tests/csharp/projecttools/Program.cs | Automated test | PASSED |
| M33 | ТЗ v0.4.1 M-2/M-3: EndUpdate в try/catch (не маскирует исходное); пост-проверка ModelType=='folder' | Code inspection Module.cs | Module.cs | Code inspection (bridge) | PASSED |
| M34 | ТЗ v0.4.1 M-4/M-5: bridge_env отдаёт projectFolderConvention; ответ create несёт requestedName/sanitizedName/nameChanged/projectFolder/folderExisted/backupPath | Code inspection Module.cs + live create-ответ (struct-проба create-чек; nameChanged-ответ — Form2-зависим, см. M28) | Module.cs | Code inspection (bridge) + Live | PASSED |
| M35 | ТЗ v0.4.1 H-пред: deadlock после 3 неудачных публикаций реестра устранён — таймаут WaitForConnection (30 с) возвращает цикл на повтор PublishEntry | Code inspection BridgeServer.cs (ServerLoopAsync) | BridgeServer.cs | Code inspection (bridge) | PASSED; live-воспроизведение отказа записи реестра недоступно — NOT_COVERED |
| M36 | ТЗ v0.4.1 L-1/L-2/L-6: RegistryPathId TrimEnd; шаблон с относительным путём — от InstalledTemplatePath; TruncateText с маркером [Truncated] | Code inspection ProjectArgs.cs/BridgeServer.cs (L-1 подтверждён live: pathid 3-го уровня без хвостового ':') | ProjectArgs.cs; BridgeServer.cs | Code inspection (bridge) + Live | PASSED |
| M37 | ТЗ v0.4.1 L-4: undo history после create_model/create_folder (TransactionManager.CanUndo до/после) | не прогонялось в v0.4.1 (IrreversibleCommand — хостовое поведение) | — | — | NOT_COVERED |
| M38 | ТЗ v0.4.1 M-14 пересмотр (dwg-активация): хостовый GetWindowUid (DocumentModelEditor) — аудитом предположен NOT_COVERED; live-эvidence v0.4.0: editorWindowActivated=true (окно выведено на передний план) — статус PASSED по live-замеру, предположение аудита о GetWindowUid не опровергает замер | struct-проба dwg-блок + Code inspection DocumentModelEditor (частично) | tests/python/project_struct_probe.py | Live | PASSED (по live-замеру; замечание аудита зафиксировано) |
| M39 | ТЗ v0.4.2 H-1: усечение МНОГО-байтовых строк по символам (40K кириллицы → маркер, без исключения; 40K ASCII → без усечения) | C# unit Test_H1_Sanitize_MultibyteString | tests/csharp/projecttools/Program.cs | Automated test | PASSED |
| M40 | ТЗ v0.4.2 H-2: IsInsideDirOrEqual (равенство легально для 3.6; строгое IsInsideDir сохранено для шаблонов) | C# unit Test_H2_IsInsideDirOrEqual; live прицельный прогон (первый create сеанса, folder = имя проекта): status ok, projectFolder без дубля, проект на диске. Полный struct-проб прогон — Form2-зависим (2-й create сеанса может зависнуть до создания) | tests/csharp/projecttools/Program.cs; tests/python/project_struct_probe.py | Automated test + Live | PASSED |
| M41 | ТЗ v0.4.2 M-1: backupPath = <projectFolder>.~backup (сиблинг фактической папки; v0.4.1 считал от папки-родителя) | live прицельный прогон: backupPath = …\Projects\h2same-…\h2same-….~backup (сиблинг) | tests/python/project_struct_probe.py | Live | PASSED |
| M42 | ТЗ v0.4.2 M-2: reserved с расширением (CON.txt/con.TXT/COM1.zip/NUL → INVALID_ARGS; CONSOLE → OK) | C# unit Test_M2_Sanitize_ReservedWithExtension | tests/csharp/projecttools/Program.cs | Automated test | PASSED |
| M43 | ТЗ v0.4.2 L-5: activate_item несёт newlyOpened/isOpen | pytest test_activate_item_newly_opened_flag + live dwg-блок (isOpen=true) | test_server.py; tests/python/project_struct_probe.py | Automated test + Live | PASSED |
| M44 | ТЗ v0.4.2 L-8: два dwg в одной папке — окна активируются раздельно (опасение по хостовому GetWindowUid не подтвердилось) | struct-проба «L-8 (v0.4.2): два dwg … оба окна активируются» | tests/python/project_struct_probe.py | Live | PASSED |
| M45 | ТЗ v0.4.2 инфраструктура: баннер каждого .cs = BridgeVersion (check_banners.py; csproj Target CheckBanners + pre-commit hook) | скрипт + цель сборки: негативный тест рассинхрона → FAILED/блок сборки | scripts/check_banners.py; RoburMcpBridge.csproj | Automated check | PASSED |
| M46 | v0.4.3: bridge_project_close — закрывает ВСЕ открытые проекты headlessly с автосохранением (Modified → Save → Close; повтор → PROJECT_NOT_OPENED; переоткрытие подтверждает сохранённые узлы) | live: 2 открытых проекта → close → {closed:1, saved:1, total:1} (open/create в edu закрывают предыдущий); get_active{opened:false}; повтор PROJECT_NOT_OPENED; переоткрытие с «Для-закрытия»/«Проверка»; pytest test_close_project_passes_through (multi-формат ответа) | live-скрипт (диагностика 2026-11-15); pytest test_close_project_passes_through | Live + Automated test | PASSED |
| M47 | ТЗ v0.4.3-патч M-1: reserved с несколькими точками (CON.tar.gz, COM1.a.b → INVALID_ARGS; CONSOLE.x, COM10.tar → OK) | C# unit Test_V043_Sanitize_ReservedMultiDot | tests/csharp/projecttools/Program.cs | Automated test | PASSED |
| M48 | ТЗ v0.4.3-патч M-2/L-1: budget — фактический вклад (40K кириллицы → Bytes=80000); L-1: без ложного маркера при s.Length ≤ MaxStringLength; 70K ASCII → маркер при реальном усечении | C# unit Test_V043_Sanitize_BytesBudgetActual (2 кейса) | tests/csharp/projecttools/Program.cs | Automated test | PASSED |
| M49 | ТЗ v0.4.3-патч L-2: CreateDirectory при сбое ФС → PROJECT_CREATE_FAILED с деталями | Code inspection Module.cs (try/catch вокруг CreateDirectory) | Module.cs | Code inspection (bridge) | PASSED; live-отказ ФС недоступен — NOT_COVERED |
| M50 | ТЗ v0.4.3-патч UNC edge: 4+ ведущих бэкслешей → ровно два; 1 ведущий (rooted) — без изменений; двойной mid-path → одинарный | C# unit Test_V043_NormalizeClientPath_UNC (6 кейсов) | tests/csharp/projecttools/Program.cs | Automated test | PASSED |

## Протокол клиента (bridge_client.py) — N1–N15

| ID | Требование | Тест / источник | Файл / расположение | Тип доказательства | Статус |
|---|---|---|---|---|---|
| N1 | executionState → текст (COMPLETED/TIMED_OUT_*/CLIENT_DISCONNECTED/FAILED) | test_ok_response_returns_result_and_execution_state, test_error_response_becomes_rejected_with_state_and_type, test_retry_advice_follows_execution_state | test_bridge_client.py, test_server.py | Automated test | PASSED |
| N2 | result: null проходит (updategui) | test_execute_without_args_sends_empty_list (value None/valueType null) | test_server.py | Automated test | PASSED |
| N3 | error без details (без leak) | test_unavailable_and_protocol_errors_do_not_leak_details | test_server.py | Automated test | PASSED |
| N4 | BridgeUnavailable → ToolError (не MCPError) | test_unavailable_and_protocol_errors_do_not_leak_details (unavailable-ветка) | test_server.py | Automated test | PASSED |
| N5 | PROTOCOL_VERSION_MISMATCH → протокольная ошибка → ToolError | test_non_json_wrong_version_and_unknown_status_are_protocol_errors + server-ветка BridgeProtocolError | test_bridge_client.py + test_server.py | Automated test | PASSED |
| N6 | INVALID_ARGS → ToolError | test_empty_uid_and_nested_args_are_rejected_before_calling_bridge | test_server.py | Automated test | PASSED |
| N7 | len(bridge.calls) == 1 после BridgeOutcomeUnknown (повтора нет) | test_unknown_outcome_warns_against_retry_for_execute_only + test_read_timeout_never_retries | test_server.py + test_bridge_client.py | Automated test | PASSED |
| N8 | requestId: null только для parse-errors (INVALID_JSON/FRAME_TOO_LARGE) | test_null_request_id_is_allowed_only_for_parse_errors, test_null_request_id_for_other_codes_is_protocol_error, test_null_request_id_on_success_is_protocol_error | test_bridge_client.py | Automated test | PASSED |
| N9 | payload без `\n`, граница — message-режим | test_request_envelope_has_no_newline_and_keeps_unicode | test_bridge_client.py | Automated test | PASSED |
| N10 | приоритет источника пайпа: --pipe > ROBUR_MCP_PIPE > реестр | test_pipe_name_priority_explicit_then_env_then_registry | test_bridge_client.py | Automated test | PASSED |
| N11 | несколько живых экземпляров → BridgeAmbiguous (без ретрая) | test_ambiguous_instances_are_not_retried, test_no_instances_is_unavailable_and_several_are_ambiguous | test_bridge_client.py | Automated test | PASSED |
| N12 | пустой uid → ToolError до моста | test_empty_uid_and_nested_args_are_rejected_before_calling_bridge + e2e «пустой uid» | test_server.py + mcp_e2e_probe.py | Automated test + Live | PASSED |
| N13 | list_commands без параметров | test_list_commands_takes_no_parameters | test_server.py | Automated test | PASSED |
| N14 | connect_timeout >= 90 (ждёт появления моста) | test_from_env_defaults_connect_timeout_at_least_90 | test_bridge_client.py | Automated test | PASSED |
| N15 | bool/int различаются в payload (true ≠ 1) | test_bool_and_int_stay_distinct_in_payload | test_bridge_client.py | Automated test | PASSED |

## Async execute + job_status (ТЗ_036 §6) — A1–A9

| ID | Требование | Тест / источник | Файл / расположение | Тип доказательства | Статус |
|---|---|---|---|---|---|
| A1 | execute async:true → ответ сразу (< 100 мс, jobId, state=QUEUED) | Отчёт 23 §2 (кадр, живой Robur edu pid 15436) | отчёт 23 | Live | PASSED |
| A2 | job_status сразу → QUEUED/RUNNING, без блокировки | Отчёт 23 §2 (state=RUNNING через 0.0 с, elapsedMs=6) | отчёт 23 | Live | PASSED |
| A3 | job_status во время create → RUNNING, elapsedMs растёт, не блокируется гейтом | Отчёт 23 §2 (2 опроса: elapsedMs 2014 → 4023) | отчёт 23 | Live | PASSED |
| A4 | job_status после завершения → DONE + envelope | Отчёт 23 §2 (envelope {value, valueType, serializationStatus}, elapsedMs 43212) | отчёт 23 | Live | PASSED |
| A5 | job_status после ошибки (select_smdx_value без args) → ERROR, code=PLUGIN_EXECUTION_FAILED | Отчёт 23 §2; повторно в v0.3.7 §3.1 (проверка 2) | отчёт 23 | Live | PASSED |
| A6 | job_status неизвестный jobId → JOB_NOT_FOUND | Отчёт 23 §4 | отчёт 23 | Live | PASSED |
| A7 | TTL 60 мин | См. LIFECYCLE_TESTS.md → LJ4 | — | — | MOVED |
| A8 | sync execute не сломан (updategui → COMPLETED) | Отчёт 23 §3; повторно в v0.3.7 §3.1 (проверка 3) | отчёт 23 | Live | PASSED |
| A9 | Регрессия (pytest, msbuild, A1 pipe, E2E) | Отчёт 23 §6: 43 passed, 0/0, PASSED, 19/19 | отчёт 23 | Automated test + Live | PASSED |

## UiDispatcher unit tests (отчёт 22 §3) — U1-a/b/c

| ID | Требование | Тест / источник | Файл / расположение | Тип доказательства | Статус |
|---|---|---|---|---|---|
| U1-a | Пост: очередь задержана, Wait(0) → TIMED_OUT_NOT_STARTED; после DispatchPending() поздний delegate пропущен (executions == 0) | UiDispatcherTests.exe (Test_TimedOutQueuedDelegate_IsSkippedWhenEventuallyDispatched) | tests/csharp/uidispatcher/Program.cs | Unit | PASSED |
| U1-b | Делегат начал и блокируется → TIMED_OUT_RUNNING; после освобождения ровно одно завершение | UiDispatcherTests.exe (Test_DelegateStartedThenTimeout_CompletesExactlyOnce) | tests/csharp/uidispatcher/Program.cs | Unit | PASSED |
| U1-c | Выполнилось вовремя → COMPLETED, результат один | UiDispatcherTests.exe (Test_SuccessfulDispatch_ExecutesDelegate) | tests/csharp/uidispatcher/Program.cs | Unit | PASSED |

## Кросс-версионное подтверждение (Rail 16.0.50.8, отчёт 27)

На старой платформе r50-флейвором (bind 16.0.50.7, VM «VMRobur») повторно подтверждены live:
list_commands (2444/2444, source=registry — `GetTasks` работает), execute `updategui` →
COMPLETED (UiDispatcher/ISynchronizeInvoke.BeginInvoke), `bridge_env` → ok (ApplicationHost API),
классификатор `Plugin executing exception:` → PLUGIN_EXECUTION_FAILED, NOT_ALLOWED (default-deny),
INVALID_ARGS (Б8). Это повторное live-подтверждение на другой платформе, а не новые требования —
статусы соответствующих ID не меняются. `bridge_env` на Rail вернул modelTypes=0/templates=0
(отличие набора варианта, не сбой вызова). Проба: tests/rail_probe.py.
