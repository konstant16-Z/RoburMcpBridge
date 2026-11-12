# TESTS.md — реестр функциональных требований (MCP-слой, протокол клиента, async, dispatcher)

**Дата:** 2026-11-12 (v0.3.8.1, отчёты 26–27; реестр выделен из общего TESTS.md v0.3.6 — §2.5 ТЗ_037)
**Правило статуса:** каждый ID имеет ровно один статус: PASSED / NOT_COVERED / MANUAL / NOT_RUN / MOVED.
Тип доказательства указывается отдельно (Live / Automated test / Unit / Code inspection / Documentation) и не заменяет статус.
**Смежные реестры (ID не дублируются):** [TRANSPORT_TESTS.md](TRANSPORT_TESTS.md) — W/T; [LIFECYCLE_TESTS.md](LIFECYCLE_TESTS.md) — LC/LJ/R.
Требования M1–M8 — ТЗ rev.6 §9 (Python MCP), N1–N15 — rev.5 C2, A1–A9 — ТЗ_036 §6, U1-x — отчёт 22 (§2.2).

## MCP SDK layer (server.py) — M1–M8

| ID | Требование | Тест / источник | Файл / расположение | Тип доказательства | Статус |
|---|---|---|---|---|---|
| M1 | server/discover → protocolVersion 2026-07-28 | initialize: serverInfo в ответе (версию ставит MCP SDK v2) | tests/python/mcp_e2e_probe.py (проверка 1) | Live | MANUAL |
| M2 | tools/list → полный набор тулзов | test_tools_are_listed (6 тулзов с v0.3.6) | test_server.py | Automated test | PASSED |
| M3 | robur_list_commands → executionAvailabilityVerified:false проходит насквозь | test_list_commands_passes_availability_flag | test_server.py | Automated test | PASSED |
| M4 | robur_execute → UID strip + плоские args | test_execute_passes_stripped_uid_and_args (uid list_anotatiove_scales) | test_server.py | Automated test | PASSED |
| M5 | robur_execute несуществующий UID → is_error=True | test_rejected_becomes_tool_error_with_code; e2e «неизвестный UID» | test_server.py + mcp_e2e_probe.py | Automated test + Live | PASSED |
| M6 | retry при отсутствии Pipe (до deadline), сдача без отправки | test_retries_open_until_pipe_appears, test_waits_for_instance_to_appear, test_gives_up_after_connect_timeout_without_sending | test_bridge_client.py | Automated test | PASSED |
| M7 | args не-массив → ToolError до вызова моста | test_empty_uid_and_nested_args_are_rejected_before_calling_bridge | test_server.py | Automated test | PASSED |
| M8 | retry не происходит после timeout/отправки | test_read_timeout_never_retries, test_read_error_after_send_never_retries, test_partial_write_is_unknown_outcome_and_never_retried | test_bridge_client.py | Automated test | PASSED |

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
