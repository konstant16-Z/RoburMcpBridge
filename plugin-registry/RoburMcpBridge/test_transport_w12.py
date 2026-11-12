# -*- coding: utf-8 -*-
"""W1–W2 (ТЗ_038 §3.2): юнит-тесты overlapped-транспорта с CancelIo.

Механика (факт по коду, см. комментарий _complete): WriteFile/ReadFile с OVERLAPPED →
WaitForSingleObject → по таймауту CancelIo → GetOverlappedResult(TRUE) →
ERROR_OPERATION_ABORTED → операция отменена.

Фактические типы исключений (менять поведение запрещено — ТЗ_038 §5):
  * W1 (write-таймаут с CancelIo) → PipeWritePartial("write timed out") — байты могли
    уйти, исход неизвестен, повтор запрещён (та же семантика, что у
    test_partial_write_is_unknown_outcome_and_never_retried).
  * W2 (read-таймаут с CancelIo) → PipeReadTimeout.
Тесты не требуют живой трубы: весь win32-слой подменён через monkeypatch.
"""
import sys
import types

import pytest

# ─────────────────────────────────────────────────────────────────────
# Кроссплатформенные stubs win32: активируются только если pywin32 отсутствует.
# Все имена, которые monkeypatch'ат тест/фикстуры, должны существовать ДО теста,
# иначе monkeypatch.setattr упадёт с AttributeError на dummy-модуле.
# ─────────────────────────────────────────────────────────────────────
for _mod_name in ("pywintypes", "win32api", "win32event", "win32file"):
    if _mod_name in sys.modules:
        continue
    try:
        __import__(_mod_name)
    except ImportError:
        sys.modules[_mod_name] = types.ModuleType(_mod_name)

import pywintypes
import win32api
import win32event
import win32file


def _install_win32_stubs():
    """Заполнить dummy-атрибуты, которых может не быть без pywin32.
    На Windows-с-pywin32 функция ничего не делает (hasattr == True)."""
    # pywintypes.error(winerror, funcname, strerror) — класс исключения
    if not hasattr(pywintypes, "error"):
        class _PyWinError(Exception):
            def __init__(self, winerror, funcname="", strerror=""):
                self.winerror = winerror
                self.strerror = strerror
                super().__init__(winerror, funcname, strerror)
        pywintypes.error = _PyWinError

    # pywintypes.OVERLAPPED() — фикстура overlapped_env подменяет через monkeypatch;
    # здесь нужен только атрибут, чтобы monkeypatch.setattr не упал.
    if not hasattr(pywintypes, "OVERLAPPED"):
        pywintypes.OVERLAPPED = type("OVERLAPPED", (), {})

    if not hasattr(win32api, "CloseHandle"):
        win32api.CloseHandle = lambda handle: None

    if not hasattr(win32event, "CreateEvent"):
        win32event.CreateEvent = lambda *args, **kwargs: object()
    if not hasattr(win32event, "WaitForSingleObject"):
        win32event.WaitForSingleObject = lambda event, ms: win32event.WAIT_TIMEOUT
    if not hasattr(win32event, "WAIT_TIMEOUT"):
        win32event.WAIT_TIMEOUT = 258  # 0x00000102

    if not hasattr(win32file, "WriteFile"):
        win32file.WriteFile = lambda *args, **kwargs: (None, 0)
    if not hasattr(win32file, "ReadFile"):
        win32file.ReadFile = lambda *args, **kwargs: (None, b"")
    if not hasattr(win32file, "CancelIo"):
        win32file.CancelIo = lambda handle: None
    if not hasattr(win32file, "GetOverlappedResult"):
        win32file.GetOverlappedResult = lambda *args, **kwargs: 0
    if not hasattr(win32file, "AllocateReadBuffer"):
        win32file.AllocateReadBuffer = lambda size: bytearray(size)


_install_win32_stubs()

from robur_mcp.bridge_client import PipeBridgeClient, PipeReadTimeout, PipeWritePartial

ERROR_IO_PENDING = 997
ERROR_OPERATION_ABORTED = 995


@pytest.fixture
def client():
    return PipeBridgeClient(
        explicit_pipe="Topomatic.RoburMcpBridge.4242.v1",
        connect_timeout=1.0,
        read_timeout=1.0,
        write_timeout=1.0,
    )


@pytest.fixture
def overlapped_env(monkeypatch):
    """Подменяет CreateEvent/OVERLAPPED/CloseHandle: без реальных дескрипторов."""
    monkeypatch.setattr(win32event, "CreateEvent", lambda *a, **k: object())
    monkeypatch.setattr(pywintypes, "OVERLAPPED", lambda: type("Ov", (), {})())
    monkeypatch.setattr(win32api, "CloseHandle", lambda h: None)


def test_write_cancel_io_timeout_raises_pipe_write_partial(client, monkeypatch, overlapped_env):
    """W1: WriteFile → ERROR_IO_PENDING → Wait(1.0) таймаут → CancelIo →
    GetOverlappedResult(TRUE) → ERROR_OPERATION_ABORTED → PipeWritePartial
    (исход неизвестен: байты могли уйти; повтор запрещён)."""
    # WriteFile ушёл в pending
    monkeypatch.setattr(
        win32file, "WriteFile",
        lambda handle, data, overlapped: (_ for _ in ()).throw(
            pywintypes.error(ERROR_IO_PENDING, "WriteFile", "overlapped pending")))
    # ядро не сигнализирует за write_timeout
    monkeypatch.setattr(win32event, "WaitForSingleObject",
                        lambda ev, ms: win32event.WAIT_TIMEOUT)
    cancelled = []

    def fake_cancel_io(handle):
        cancelled.append(handle)

    monkeypatch.setattr(win32file, "CancelIo", fake_cancel_io)
    monkeypatch.setattr(
        win32file, "GetOverlappedResult",
        lambda handle, overlapped, wait: (_ for _ in ()).throw(
            pywintypes.error(ERROR_OPERATION_ABORTED, "GetOverlappedResult", "aborted")))

    with pytest.raises(PipeWritePartial, match="write timed out"):
        client._write(object(), b"test data")

    assert len(cancelled) == 1, "CancelIo должен быть вызван ровно один раз"


def test_read_cancel_io_timeout_raises_pipe_read_timeout(client, monkeypatch, overlapped_env):
    """W2: ReadFile → ERROR_IO_PENDING → Wait(1.0) таймаут → CancelIo →
    GetOverlappedResult(TRUE) → ERROR_OPERATION_ABORTED → PipeReadTimeout
    (исход неизвестен, повтор безопасен — запрос мог дойти)."""
    monkeypatch.setattr(win32file, "AllocateReadBuffer", lambda n: bytearray(n))
    monkeypatch.setattr(
        win32file, "ReadFile",
        lambda handle, buffer, overlapped: (_ for _ in ()).throw(
            pywintypes.error(ERROR_IO_PENDING, "ReadFile", "overlapped pending")))
    monkeypatch.setattr(win32event, "WaitForSingleObject",
                        lambda ev, ms: win32event.WAIT_TIMEOUT)
    cancelled = []

    def fake_cancel_io(handle):
        cancelled.append(handle)

    monkeypatch.setattr(win32file, "CancelIo", fake_cancel_io)
    monkeypatch.setattr(
        win32file, "GetOverlappedResult",
        lambda handle, overlapped, wait: (_ for _ in ()).throw(
            pywintypes.error(ERROR_OPERATION_ABORTED, "GetOverlappedResult", "aborted")))

    with pytest.raises(PipeReadTimeout):
        client._read_message(object(), 1.0)

    assert len(cancelled) == 1, "CancelIo должен быть вызван ровно один раз"