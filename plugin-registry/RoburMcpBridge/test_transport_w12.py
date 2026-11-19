# -*- coding: utf-8 -*-
"""W1–W2 (ТЗ_038 §3.2) + T-1/H-3/M-6 (ТЗ_044): юнит-тесты overlapped-транспорта с CancelIo.

Механика (факт по коду, см. комментарий _complete): WriteFile/ReadFile с OVERLAPPED →
WaitForSingleObject → по таймауту CancelIo → GetOverlappedResult(TRUE) →
ERROR_OPERATION_ABORTED → операция отменена.

Фактические типы исключений (менять поведение запрещено — ТЗ_038 §5):
  * W1 (write-таймаут с CancelIo) → PipeWritePartial("write timed out") — байты могли
    уйти, исход неизвестен, повтор запрещён (та же семантика, что у
    test_partial_write_is_unknown_outcome_and_never_retried).
  * W2 (read-таймаут с CancelIo) → PipeReadTimeout.
  * H-3: после ERROR_IO_PENDING любой сбой завершения записи → PipeWritePartial
    (outcome unknown, повтор недопустим), не PipeWriteError.
  * M-6: WAIT_FAILED → явная ошибка (не блокирующий GetOverlappedResult);
    гонка отмены — операция успела завершиться, байты валидны.

Тесты не требуют живой трубы и НЕ импортируют pywin32 на уровне модуля: стабы
win32 подменяются в фикстуре через monkeypatch.setitem(sys.modules) (ТЗ v0.4.4 T-1) —
на не-Windows коллекция pytest не ломается, глобальные sys.modules не мутируются.
"""
import sys
import types

import pytest

from robur_mcp.bridge_client import (
    MAX_RESPONSE_BYTES,
    PipeBridgeClient,
    PipeReadError,
    PipeReadTimeout,
    PipeWriteError,
    PipeWritePartial,
)

ERROR_MORE_DATA = 234

ERROR_IO_PENDING = 997
ERROR_OPERATION_ABORTED = 995
ERROR_BROKEN_PIPE = 232
WAIT_TIMEOUT = 0x00000102
WAIT_FAILED = 0xFFFFFFFF


class _PyWinError(Exception):
    """Стаб pywintypes.error(winerror, funcname, strerror)."""

    def __init__(self, winerror, funcname="", strerror=""):
        self.winerror = winerror
        self.funcname = funcname
        self.strerror = strerror
        super().__init__(winerror, funcname, strerror)


class _Overlapped:
    def __init__(self):
        self.hEvent = None


def _make_win32_modules():
    """Стабы модулей pywin32. Заглушки в каждом модуле конкретный тест заменяет
    через monkeypatch.setattr; фикстура ставит сами модули в sys.modules —
    bridge_client импортирует их по месту вызова."""
    pywintypes = types.ModuleType("pywintypes")
    pywintypes.error = _PyWinError
    pywintypes.OVERLAPPED = _Overlapped

    win32api = types.ModuleType("win32api")
    win32api.CloseHandle = lambda handle: None
    win32api.GetLastError = lambda: 6  # ERROR_INVALID_HANDLE

    win32event = types.ModuleType("win32event")
    win32event.WAIT_TIMEOUT = WAIT_TIMEOUT
    win32event.WAIT_FAILED = WAIT_FAILED
    win32event.CreateEvent = lambda *args, **kwargs: object()
    win32event.WaitForSingleObject = lambda event, ms: WAIT_TIMEOUT

    win32file = types.ModuleType("win32file")
    win32file.WriteFile = lambda *args, **kwargs: (None, 0)
    win32file.ReadFile = lambda *args, **kwargs: (None, b"")
    win32file.CancelIo = lambda handle: None
    win32file.GetOverlappedResult = lambda *args, **kwargs: 0
    win32file.AllocateReadBuffer = lambda size: bytearray(size)

    win32pipe = types.ModuleType("win32pipe")

    return {
        "pywintypes": pywintypes,
        "win32api": win32api,
        "win32event": win32event,
        "win32file": win32file,
        "win32pipe": win32pipe,
    }


@pytest.fixture
def win32_env(monkeypatch):
    """ТЗ v0.4.4 T-1: подмена pywintypes/win32api/win32event/win32file/win32pipe
    через monkeypatch.setitem(sys.modules) — восстанавливается после теста,
    без top-level импортов и без глобальной мутации sys.modules."""
    mods = _make_win32_modules()
    for name, module in mods.items():
        monkeypatch.setitem(sys.modules, name, module)
    return mods


@pytest.fixture
def client():
    return PipeBridgeClient(
        explicit_pipe="Topomatic.RoburMcpBridge.4242.v1",
        connect_timeout=1.0,
        read_timeout=1.0,
        write_timeout=1.0,
    )


def _pending(funcname):
    """WriteFile/ReadFile, который уходит в ERROR_IO_PENDING."""
    def fake(handle, data_or_buffer, overlapped):
        raise _PyWinError(ERROR_IO_PENDING, funcname, "overlapped pending")
    return fake


def test_write_cancel_io_timeout_raises_pipe_write_partial(client, win32_env, monkeypatch):
    """W1 (ТЗ v0.4.4 T-1): WriteFile → ERROR_IO_PENDING → Wait → таймаут →
    строгий порядок CancelIo → GetOverlappedResult(TRUE) → CloseHandle;
    wait=True и hEvent проверяются; итог — PipeWritePartial (исход неизвестен)."""
    pywintypes = win32_env["pywintypes"]
    win32api = win32_env["win32api"]
    win32event = win32_env["win32event"]
    win32file = win32_env["win32file"]

    events = []
    fake_event = object()

    monkeypatch.setattr(win32event, "CreateEvent", lambda *a, **k: fake_event)
    monkeypatch.setattr(
        win32event, "WaitForSingleObject",
        lambda ev, ms: events.append(("Wait", ev, ms)) or win32event.WAIT_TIMEOUT)
    monkeypatch.setattr(win32file, "WriteFile", _pending("WriteFile"))
    monkeypatch.setattr(win32file, "CancelIo", lambda h: events.append(("CancelIo", h)))

    def fake_get_overlapped(handle, overlapped, wait):
        assert wait is True, "отмена дожидается завершения (GetOverlappedResult(TRUE))"
        assert getattr(overlapped, "hEvent", None) is fake_event, "hEvent — событие операции"
        events.append("GetOverlappedResult")
        raise pywintypes.error(ERROR_OPERATION_ABORTED, "GetOverlappedResult", "aborted")

    monkeypatch.setattr(win32file, "GetOverlappedResult", fake_get_overlapped)
    monkeypatch.setattr(win32api, "CloseHandle", lambda h: events.append(("CloseHandle", h)))

    pipe_handle = object()
    with pytest.raises(PipeWritePartial, match="write timed out"):
        client._write(pipe_handle, b"test data")

    # ТЗ v0.4.6 SMELL 14: сверяем АРГУМЕНТЫ — ms передан из write_timeout (1.0 с),
    # CancelIo получил pipe-handle, CloseHandle — событие операции
    assert events == [
        ("Wait", fake_event, 1000),
        ("CancelIo", pipe_handle),
        "GetOverlappedResult",
        ("CloseHandle", fake_event),
    ]


def test_read_cancel_io_timeout_raises_pipe_read_timeout(client, win32_env, monkeypatch):
    """W2 (ТЗ v0.4.4 T-1): ReadFile → ERROR_IO_PENDING → Wait → таймаут →
    CancelIo → GetOverlappedResult(TRUE) → ERROR_OPERATION_ABORTED → PipeReadTimeout
    (исход неизвестен: запрос мог дойти — повтор НЕ безопасен, BridgeOutcomeUnknown)."""
    pywintypes = win32_env["pywintypes"]
    win32api = win32_env["win32api"]
    win32event = win32_env["win32event"]
    win32file = win32_env["win32file"]

    events = []
    fake_event = object()

    monkeypatch.setattr(win32event, "CreateEvent", lambda *a, **k: fake_event)
    monkeypatch.setattr(
        win32event, "WaitForSingleObject",
        lambda ev, ms: events.append(("Wait", ev, ms)) or win32event.WAIT_TIMEOUT)
    monkeypatch.setattr(win32file, "AllocateReadBuffer", lambda n: bytearray(n))
    monkeypatch.setattr(win32file, "ReadFile", _pending("ReadFile"))
    monkeypatch.setattr(win32file, "CancelIo", lambda h: events.append(("CancelIo", h)))

    def fake_get_overlapped(handle, overlapped, wait):
        assert wait is True
        assert getattr(overlapped, "hEvent", None) is fake_event
        events.append("GetOverlappedResult")
        raise pywintypes.error(ERROR_OPERATION_ABORTED, "GetOverlappedResult", "aborted")

    monkeypatch.setattr(win32file, "GetOverlappedResult", fake_get_overlapped)
    monkeypatch.setattr(win32api, "CloseHandle", lambda h: events.append(("CloseHandle", h)))

    pipe_handle = object()
    with pytest.raises(PipeReadTimeout):
        client._read_message(pipe_handle, 1.0)

    # ТЗ v0.4.6-fix (аудит раунд 4): сверка аргументов — ms из read_timeout (1.0 с),
    # CancelIo получил pipe-handle, CloseHandle — событие операции (симметрично W1)
    assert events == [
        ("Wait", fake_event, 1000),
        ("CancelIo", pipe_handle),
        "GetOverlappedResult",
        ("CloseHandle", fake_event),
    ]


def test_write_error_after_io_pending_raises_partial(client, win32_env, monkeypatch):
    """H-3 (ТЗ v0.4.4): после ERROR_IO_PENDING запрос уже у ядра — сбой завершения
    записи (не aborted-гонка) → PipeWritePartial, а не PipeWriteError (исход
    неизвестен, повтор недопустим)."""
    pywintypes = win32_env["pywintypes"]
    win32api = win32_env["win32api"]
    win32event = win32_env["win32event"]
    win32file = win32_env["win32file"]

    monkeypatch.setattr(win32file, "WriteFile", _pending("WriteFile"))
    # операция «завершилась» — но с ошибкой канала
    monkeypatch.setattr(win32event, "WaitForSingleObject", lambda ev, ms: 0)

    def broken_result(handle, overlapped, wait):
        assert wait is True
        raise pywintypes.error(ERROR_BROKEN_PIPE, "GetOverlappedResult", "broken pipe")

    monkeypatch.setattr(win32file, "GetOverlappedResult", broken_result)
    monkeypatch.setattr(win32api, "CloseHandle", lambda h: None)

    with pytest.raises(PipeWritePartial) as info:
        client._write(object(), b"payload")
    # именно Partial — подкласс PipeWriteError, но семантика «исход неизвестен»
    assert isinstance(info.value, PipeWriteError)
    assert "232" in str(info.value)


def test_wait_failed_raises(client, win32_env, monkeypatch):
    """M-6 (ТЗ v0.4.4): WAIT_FAILED → явная ошибка (в _write → PipeWritePartial
    с winerror от GetLastError); блокирующий GetOverlappedResult НЕ вызывается,
    CancelIo не вызывается."""
    pywintypes = win32_env["pywintypes"]
    win32api = win32_env["win32api"]
    win32event = win32_env["win32event"]
    win32file = win32_env["win32file"]

    monkeypatch.setattr(win32file, "WriteFile", _pending("WriteFile"))
    monkeypatch.setattr(
        win32event, "WaitForSingleObject", lambda ev, ms: win32event.WAIT_FAILED)

    cancelled = []
    monkeypatch.setattr(win32file, "CancelIo", lambda h: cancelled.append(h))

    def must_not_be_called(*args, **kwargs):
        raise AssertionError("GetOverlappedResult не должен вызываться при WAIT_FAILED")

    monkeypatch.setattr(win32file, "GetOverlappedResult", must_not_be_called)
    monkeypatch.setattr(win32api, "CloseHandle", lambda h: None)

    with pytest.raises(PipeWritePartial, match="6"):  # 6 = ERROR_INVALID_HANDLE от GetLastError
        client._write(object(), b"payload")
    assert cancelled == []


def test_cancel_io_race_returns_bytes(client, win32_env, monkeypatch):
    """M-6 (ТЗ v0.4.4): гонка отмены — операция успела завершиться между CancelIo и
    GetOverlappedResult: байты валидны. Write — успешна без исключения;
    Read — возвращает полученные байты."""
    pywintypes = win32_env["pywintypes"]
    win32api = win32_env["win32api"]
    win32event = win32_env["win32event"]
    win32file = win32_env["win32file"]

    monkeypatch.setattr(
        win32event, "WaitForSingleObject", lambda ev, ms: win32event.WAIT_TIMEOUT)
    monkeypatch.setattr(win32file, "WriteFile", _pending("WriteFile"))

    cancelled = []
    monkeypatch.setattr(win32file, "CancelIo", lambda h: cancelled.append(h))

    # ядро успело завершить запись ДО отмены: GetOverlappedResult вернёт число байт
    monkeypatch.setattr(
        win32file, "GetOverlappedResult",
        lambda handle, overlapped, wait: len(b"race bytes") if wait else 0)
    monkeypatch.setattr(win32api, "CloseHandle", lambda h: None)

    client._write(object(), b"race bytes")  # не бросает
    assert len(cancelled) == 1, "CancelIo вызван один раз перед гонкой"

    # read-вариант той же гонки
    buffer = bytearray(64)
    monkeypatch.setattr(win32file, "AllocateReadBuffer", lambda n: buffer)
    monkeypatch.setattr(win32file, "ReadFile", _pending("ReadFile"))
    monkeypatch.setattr(
        win32file, "GetOverlappedResult", lambda handle, overlapped, wait: 10)

    data = client._read_message(object(), 1.0)
    assert data == bytes(buffer[:10])


def _signaled_setup(client, win32_env, monkeypatch):
    """Общая обвязка: WriteFile/ReadFile → pending, Wait → сигнализировано."""
    pywintypes = win32_env["pywintypes"]
    win32api = win32_env["win32api"]
    win32event = win32_env["win32event"]
    win32file = win32_env["win32file"]
    monkeypatch.setattr(win32file, "WriteFile", _pending("WriteFile"))
    monkeypatch.setattr(win32file, "ReadFile", _pending("ReadFile"))
    monkeypatch.setattr(win32event, "WaitForSingleObject", lambda ev, ms: 0)  # WAIT_OBJECT_0
    monkeypatch.setattr(win32file, "AllocateReadBuffer", lambda n: bytearray(n))
    monkeypatch.setattr(win32api, "CloseHandle", lambda h: None)
    return pywintypes, win32api, win32event, win32file


def test_write_partial_bytes_raises_partial(client, win32_env, monkeypatch):
    """ТЗ v0.4.6 SMELL 14: 0 < written < len(data) → PipeWritePartial (partial write) —
    часть ушла, исход неизвестен."""
    pywintypes, win32api, win32event, win32file = _signaled_setup(client, win32_env, monkeypatch)
    monkeypatch.setattr(
        win32file, "GetOverlappedResult", lambda handle, overlapped, wait: 4)

    with pytest.raises(PipeWritePartial, match="partial write"):
        client._write(object(), b"payload-data")


def test_write_zero_bytes_raises_write_error(client, win32_env, monkeypatch):
    """ТЗ v0.4.6 SMELL 14: written == 0 → PipeWriteError («nothing was written») —
    ничего не ушло, это не outcome-unknown."""
    pywintypes, win32api, win32event, win32file = _signaled_setup(client, win32_env, monkeypatch)
    monkeypatch.setattr(win32file, "GetOverlappedResult", lambda handle, overlapped, wait: 0)

    with pytest.raises(PipeWriteError, match="nothing was written"):
        client._write(object(), b"payload")


def test_read_more_data_raises_too_large(client, win32_env, monkeypatch):
    """ТЗ v0.4.6 SMELL 14: ERROR_MORE_DATA из GetOverlappedResult → PipeReadError
    (response is too large) — буфер MAX+1 заполнен."""
    pywintypes, win32api, win32event, win32file = _signaled_setup(client, win32_env, monkeypatch)

    def more_data(handle, overlapped, wait):
        assert wait is True
        raise pywintypes.error(ERROR_MORE_DATA, "GetOverlappedResult", "more data")

    monkeypatch.setattr(win32file, "GetOverlappedResult", more_data)
    with pytest.raises(PipeReadError, match="too large"):
        client._read_message(object(), 1.0)


def test_read_zero_bytes_raises_pipe_closed(client, win32_env, monkeypatch):
    """ТЗ v0.4.6 SMELL 14: received == 0 → PipeReadError (pipe closed before full response)."""
    pywintypes, win32api, win32event, win32file = _signaled_setup(client, win32_env, monkeypatch)
    monkeypatch.setattr(win32file, "GetOverlappedResult", lambda handle, overlapped, wait: 0)

    with pytest.raises(PipeReadError, match="closed"):
        client._read_message(object(), 1.0)


def test_read_oversized_response_raises_too_large(client, win32_env, monkeypatch):
    """ТЗ v0.4.6 SMELL 14: received > MAX_RESPONSE_BYTES → PipeReadError (response is too
    large) — защита от переполнения на границе."""
    pywintypes, win32api, win32event, win32file = _signaled_setup(client, win32_env, monkeypatch)
    monkeypatch.setattr(
        win32file, "GetOverlappedResult", lambda handle, overlapped, wait: MAX_RESPONSE_BYTES + 1)

    with pytest.raises(PipeReadError, match="too large"):
        client._read_message(object(), 1.0)
