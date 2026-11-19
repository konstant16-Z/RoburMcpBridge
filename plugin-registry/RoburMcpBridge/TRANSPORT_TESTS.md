# TRANSPORT_TESTS.md — реестр транспорта (Win32 overlapped, Pipe framing/request-per-connection)

**Дата:** 2026-11-12 (v0.3.8.1, отчёты 26–27; актуализирован до v0.4.6-fix / 2026-11-19 — W5–W7,
аргумент-проверки CancelIo/CloseHandle/ms, ветки _write/_read)
**Правило статуса (унифицировано с TESTS.md/LIFECYCLE_TESTS.md, v0.4.6-fix SMELL 13):** PASSED /
NOT_COVERED / MANUAL / NOT_RUN / MOVED / REPLACED (пометка) — по одному на ID; live-аспекты — в Evidence.
**Правило статуса:** PASSED / NOT_COVERED / MANUAL / NOT_RUN / MOVED — по одному на ID; тип доказательства указывается отдельно.
**Смежные реестры:** [TESTS.md](TESTS.md) — M/N/A/U; [LIFECYCLE_TESTS.md](LIFECYCLE_TESTS.md) — LC/LJ/R.

**Факт о реализации (v0.3.7, Code inspection — robur_mcp/bridge_client.py `_complete`):** транспорт —
overlapped I/O: ReadFile/WriteFile с OVERLAPPED+event, ожидание WaitForSingleObject, по таймауту —
`win32file.CancelIo` + GetOverlappedResult(TRUE) с ожиданием ERROR_OPERATION_ABORTED. Это **НЕ polling
через PeekNamedPipe**: предпосылка ТЗ_037 §2.5.2/§4.3 («polling») ошибочна, что зафиксировано
комментарием в `_complete` (§4.3 ТЗ_037). Требование W1 (CancelIo) совпадает с фактической реализацией.

## Win32 overlapped I/O — W1–W4

| ID | Требование | Тест / источник | Файл / расположение | Тип доказательства | Статус |
|---|---|---|---|---|---|
| W1 | WriteFile с OVERLAPPED: по таймауту CancelIo → GetOverlappedResult(TRUE) → ERROR_OPERATION_ABORTED → исход неизвестен | test_write_cancel_io_timeout_raises_pipe_write_partial: WriteFile→IO_PENDING, Wait→WAIT_TIMEOUT, **строгий порядок CancelIo → GetOverlappedResult(TRUE) → CloseHandle** (v0.4.4 T-1), wait=True и `overlapped.hEvent is fake_event` проверяются, GetOverlappedResult→995 → PipeWritePartial("write timed out") | test_transport_w12.py | Automated test | PASSED |
| W2 | ReadFile с OVERLAPPED: по таймауту CancelIo → ERROR_OPERATION_ABORTED → PipeReadTimeout; буфер/событие не освобождаются до завершения отмены | test_read_cancel_io_timeout_raises_pipe_read_timeout: ReadFile→IO_PENDING, Wait→WAIT_TIMEOUT, **строгий порядок CancelIo → GetOverlappedResult(TRUE) → CloseHandle** (v0.4.4 T-1), GetOverlappedResult→995 → PipeReadTimeout | test_transport_w12.py | Automated test | PASSED |
| W3 | Механика CancelIo + GetOverlappedResult + OVERLAPPED.hEvent при отмене (оригинал: заголовок bridge_client.py, ТЗ rev.6 — «перекрывающийся ввод-вывод (ReadFile/WriteFile с OVERLAPPED, CancelIo, GetOverlappedResult, OVERLAPPED.hEvent)») | Механика CancelIo/abort покрыта W1+W2 (CancelIo ровно 1 раз, ветка ERROR_OPERATION_ABORTED, возврат None); v0.4.4 T-1: hEvent-привязка проверяется прямо (`assert overlapped.hEvent is fake_event`) в fake_get_overlapped | test_transport_w12.py (W1+W2) | Automated test | PASSED |
| W4 | SetNamedPipeHandleState(PIPE_READMODE_MESSAGE) на клиентском дескрипторе (оригинал: заголовок bridge_client.py, ТЗ rev.6) | pipe_transport_probe.py: настоящий message-пайп, клиент `CreateFile(FILE_FLAG_OVERLAPPED)` → `SetNamedPipeHandleState(PIPE_READMODE_MESSAGE)` → успешный обмен кадрами | tests/python/pipe_transport_probe.py | Live | PASSED |
| W5 | ТЗ v0.4.4 H-3: после ERROR_IO_PENDING запрос у ядра — сбой завершения записи → PipeWritePartial (outcome unknown), не PipeWriteError (retry запрещён) | test_write_error_after_io_pending_raises_partial: WriteFile→IO_PENDING, Wait→WAIT_OBJECT_0, GetOverlappedResult→232 (ERROR_BROKEN_PIPE) → PipeWritePartial с winerror 232 | test_transport_w12.py | Automated test | PASSED |
| W6 | ТЗ v0.4.4 M-6: WAIT_FAILED → явная ошибка (не блокирующий GetOverlappedResult); CancelIo не вызывается | test_wait_failed_raises: WriteFile→IO_PENDING, Wait→WAIT_FAILED → PipeWritePartial (winerror от GetLastError); GetOverlappedResult должен был бы бросить AssertionError, CancelIo — пусто | test_transport_w12.py | Automated test | PASSED |
| W7 | ТЗ v0.4.4 M-6: гонка отмены — операция успела завершиться между CancelIo и GetOverlappedResult: байты валидны (write — успешна; read — возвращает данные) | test_cancel_io_race_returns_bytes: CancelIo → GetOverlappedResult вернул len(data) → write без исключения; read-вариант возвращает buffer[:10] | test_transport_w12.py | Automated test | PASSED |

**История (v0.3.7→v0.3.8):** в v0.3.7 W1–W4 были NOT_COVERED с неверной предпосылкой ТЗ_037 §4.3
(«polling через PeekNamedPipe») — факт: транспорт overlapped I/O + CancelIo (см. docstring `_complete`).
В v0.3.8: оригинальные формулировки восстановлены из заголовка bridge_client.py (ТЗ rev.6);
W1–W2 покрыты автоматическими тестами с monkeypatch win32; W3 закрыт через W1+W2 (механика
CancelIo/abort); W4 закрыт live-пробой pipe_transport_probe.py (report 11: «ровно те W1–W4»).

## Pipe transport / framing — T1–T6

| ID | Требование | Тест / источник | Файл / расположение | Тип доказательства | Статус |
|---|---|---|---|---|---|
| T1 | Message framing без `\n`: граница — IsMessageComplete (C#) / PIPE_READMODE_MESSAGE (Python); кадр доставляется одним сообщением | pipe_transport_probe.py: «в запросе нет '\n'», single-message приём, pong | tests/python/pipe_transport_probe.py | Live | MANUAL |
| T2 | Request-per-connection: WriteAsync+FlushAsync и закрытие после ответа (v0.4.6 W5: блокирующий WaitForPipeDrain удалён — локальный DoS); следующий запрос — новое соединение | A1 pipe-суит (pipe_integration_client.py, reconnect per call) | tests/pipe_integration_client.py | Live | PASSED |
| T3 | FRAME_TOO_LARGE (кадр > 1 MiB) → код ошибки и закрытие соединения | A1 pipe-суит: «кадр > MaxMessageBytes → FRAME_TOO_LARGE» | tests/pipe_integration_client.py | Live | PASSED |
| T4 | args-строка вместо массива → INVALID_ARGS (raw-кадр) | A1 pipe-суит: «execute с args-строкой → INVALID_ARGS» | tests/pipe_integration_client.py | Live | PASSED |
| T5 | RequestId correlation 1:1: чужой requestId → протокольная ошибка | test_request_id_mismatch_is_protocol_error | test_bridge_client.py | Automated test | PASSED |
| T6 | Обрыв соединения посреди запроса не кладёт мост; клиент получает BridgeOutcomeUnknown | disconnect_probe.py (live), test_read_error_after_send_never_retries (unit-часть) | tests/python/disconnect_probe.py | Live + Automated | MANUAL |

## Кросс-версионное подтверждение (Rail 16.0.50.8 + edu 16.0.62.12, отчёт 27)

A1 pipe-суит (framing без `\n`, request-per-connection Б9, FRAME_TOO_LARGE, INVALID_ARGS,
bridge_status-конверт) PASSED **дважды** на Robur rail 16.0.50.8 (r50-флейвор, VM «VMRobur»)
и **один раз** на edu 16.0.62.12 (тот же r50-DLL в dev Bin) — транспорт версионно-независим,
новых W/T-ID не требует.

**Linux-прогон W1–W3 (2026-11-12, отчёт 27 §9):** `test_transport_w12.py` **2/2 PASSED** в WSL2
Ubuntu (Python 3.14.4, pytest 9.0.2; pywin32 отсутствует — кроссплатформенные стабы работают на
реальном Linux). Измерение «Linux/CI NOT_RUN» из отчёта 26.1 закрыто live.

**v0.4.4 (2026-11-16, T-1):** файл переработан — top-level `import pywintypes/win32*` удалены,
стабы создаются в фикстуре `win32_env` через `monkeypatch.setitem(sys.modules)` (глобальная
мутация sys.modules при импорте файла устранена; на не-Windows коллекция не требует pywin32);
W1/W2 проверяют строгий порядок CancelIo → GetOverlappedResult(TRUE) → CloseHandle и параметры
(wait=True, hEvent); добавлены W5 (H-3) / W6+W7 (M-6). Итог — 5 тестов в файле. Попутно тесты
поймали реальный баг: `_complete` звал `win32api.GetLastError()` без `import win32api`
(NameError на WAIT_FAILED) — исправлено в v0.4.4.
