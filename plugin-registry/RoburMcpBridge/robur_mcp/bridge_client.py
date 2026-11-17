"""Клиент внутреннего Pipe-протокола RoburMcpBridge (ТЗ ревизия 6, раздел 5).

Протокол: Named Pipe в режиме сообщений, одно соединение = один запрос = один ответ. Без символа новой строки.
Запрос: protocolVersion, requestId, action, uid/args (только execute), diagnostic (только true).
Ответ: protocolVersion, requestId, status (ok|error), result, error{code,type,message,diagnostic}, executionState.

Только Windows (pywin32, psutil). Модуль импортируется и без них: win32-вызовы ленивые, логика повторов и выбора
экземпляра проверяется тестами на любой ОС.

НЕ ЗАПУСКАЛСЯ в Robur. UNVERIFIED на Windows: перекрывающийся ввод-вывод (ReadFile/WriteFile с OVERLAPPED, CancelIo,
GetOverlappedResult, OVERLAPPED.hEvent), SetNamedPipeHandleState (см. тесты W1–W4 в ТЗ).

Ввод-вывод: дескриптор открывается с FILE_FLAG_OVERLAPPED, поэтому КАЖДЫЙ ReadFile/WriteFile обязан получать
OVERLAPPED. Чтение — одним вызовом в буфер MAX_RESPONSE_BYTES + 1: ERROR_MORE_DATA или заполненный буфер означают
«ответ слишком велик». По таймауту операция отменяется CancelIo и мы ДОЖИДАЕМСЯ завершения отмены, прежде чем
освободить событие и буфер.

Политика повторов:
  * нет Pipe или он занят — ждать и повторять до connect_timeout;
  * запись не удалась — запрос не доставлен, подключиться заново;
  * после успешной записи НИКОГДА не повторять: команда могла выполниться (BridgeOutcomeUnknown).
"""
from __future__ import annotations

import json
import os
import re
import time
import uuid
from datetime import datetime, timezone
from typing import Any, Callable, Protocol

PROTOCOL_VERSION = 1
PIPE_PREFIX = "\\\\.\\pipe\\"
PIPE_NAME_PATTERN = re.compile(r"^Topomatic\.RoburMcpBridge\.(\d+)\.v1$")
REGISTRY_FILE_PATTERN = re.compile(r"^\d+\.json$")
PARSE_ERROR_CODES = frozenset({"INVALID_JSON", "FRAME_TOO_LARGE"})
MAX_RESPONSE_BYTES = 4 * 1024 * 1024

ERROR_FILE_NOT_FOUND = 2
ERROR_PIPE_BUSY = 231
ERROR_MORE_DATA = 234
ERROR_OPERATION_ABORTED = 995
ERROR_IO_PENDING = 997


class BridgeError(Exception):
    """Базовая ошибка клиента моста."""


class BridgeUnavailable(BridgeError):
    """Соединения нет или запрос не доставлен: команда НЕ выполнялась, повтор безопасен."""


class BridgeAmbiguous(BridgeUnavailable):
    """Найдено несколько живых экземпляров Robur; нужно указать --pipe. Не повторяется автоматически."""


class BridgeOutcomeUnknown(BridgeError):
    """Запрос отправлен, ответа нет (таймаут или разрыв): команда могла выполниться."""


class BridgeProtocolError(BridgeError):
    """Ответ не соответствует протоколу."""


class BridgeRejected(BridgeError):
    """Мост ответил status = error."""

    def __init__(self, code: str, message: str, details: dict[str, Any] | None = None) -> None:
        super().__init__(f"{code}: {message}")
        self.code = code
        self.message = message
        self.details = details or {}


class PipeOpenError(Exception):
    def __init__(self, winerror: int, text: str = "") -> None:
        super().__init__(f"{winerror}: {text}")
        self.winerror = winerror


class PipeWriteError(Exception):
    """Запрос гарантированно не доставлен (записано 0 байт): можно подключиться заново."""


class PipeWritePartial(PipeWriteError):
    """Неизвестно, дошёл ли запрос (частичная запись или таймаут): повторять нельзя."""


class PipeReadError(Exception):
    pass


class PipeReadTimeout(Exception):
    pass


# ── выбор экземпляра Robur ──────────────────────────────────────────────────────────────────────────────


def default_registry_dir() -> str:
    base = os.environ.get("LOCALAPPDATA", "")
    return os.path.join(base, "Topomatic", "RoburMcpBridge", "instances")


def _parse_utc(text: str) -> float:
    """'2026-11-08T12:34:56.7890123Z' -> метка времени. Дробная часть обрезается до микросекунд (Python < 3.11)."""
    text = text.strip().rstrip("Z")
    if "." in text:
        head, frac = text.split(".", 1)
        text = head + "." + frac[:6].ljust(6, "0")
    return datetime.fromisoformat(text).replace(tzinfo=timezone.utc).timestamp()


def _default_is_alive(entry: dict[str, Any]) -> bool:
    try:
        import psutil
    except ImportError:
        return True  # без psutil доверяем записи; живость проверится при подключении
    try:
        expected = _parse_utc(entry["processStartTimeUtc"])
        return abs(psutil.Process(int(entry["pid"])).create_time() - expected) < 1.5
    except (psutil.Error, KeyError, ValueError, TypeError):
        return False


def list_live_instances(
    registry_dir: str | None = None,
    is_alive: Callable[[dict[str, Any]], bool] | None = None,
) -> list[dict[str, Any]]:
    """Читает только файлы вида <цифры>.json; временные и посторонние файлы игнорирует.

    Имя Pipe из файла — недоверенные данные: принимается только вида Topomatic.RoburMcpBridge.<pid>.v1,
    где pid совпадает с полем pid.
    """
    directory = registry_dir or default_registry_dir()
    alive = is_alive or _default_is_alive
    try:
        names = os.listdir(directory)
    except OSError:
        return []

    entries: list[dict[str, Any]] = []
    for name in sorted(names):
        if not REGISTRY_FILE_PATTERN.match(name):
            continue
        try:
            with open(os.path.join(directory, name), "r", encoding="utf-8-sig") as handle:
                entry = json.load(handle)
            match = PIPE_NAME_PATTERN.match(str(entry["pipeName"]))
            if match is None or int(match.group(1)) != int(entry["pid"]):
                continue
            _ = entry["processStartTimeUtc"]
        except (OSError, ValueError, KeyError, TypeError):
            continue
        if alive(entry):
            entries.append(entry)
    return entries


def resolve_pipe_name(
    explicit: str | None = None,
    env: dict[str, str] | None = None,
    registry_dir: str | None = None,
    is_alive: Callable[[dict[str, Any]], bool] | None = None,
) -> str:
    """Приоритет: аргумент --pipe, переменная ROBUR_MCP_PIPE, реестр экземпляров."""
    if explicit:
        value = explicit.strip()
        # Удобство: можно указать только pid вместо полного имени пайпа.
        if value.isdigit():
            for item in list_live_instances(registry_dir, is_alive):
                if str(item.get("pid")) == value:
                    return str(item["pipeName"])
            # Не найден в реестре: имя пайпа по формату моста.
            return "Topomatic.RoburMcpBridge." + value + ".v1"
        return value
    environment = os.environ if env is None else env
    from_env = environment.get("ROBUR_MCP_PIPE")
    if from_env:
        return from_env

    instances = list_live_instances(registry_dir, is_alive)
    if len(instances) == 1:
        return str(instances[0]["pipeName"])
    if len(instances) > 1:
        pids = ", ".join(str(item.get("pid")) for item in instances)
        raise BridgeAmbiguous(
            f"{len(instances)} running Robur instances were found (pid {pids}); "
            "specify one with --pipe, --pid or ROBUR_MCP_PIPE."
        )
    raise BridgeUnavailable("No running Robur instance with the bridge was found.")


# ── клиент ──────────────────────────────────────────────────────────────────────────────────────────────


class BridgeClient(Protocol):
    """Интерфейс, который видит MCP-сервер (в тестах подменяется фейком)."""

    def call(
        self,
        action: str,
        *,
        uid: str | None = None,
        args: list[Any] | None = None,
        diagnostic: bool = False,
        read_timeout: float | None = None,
        timeout_ms: int | None = None,
        async_: bool = False,
        job_id: str | None = None,
    ) -> dict[str, Any]:
        ...


class PipeBridgeClient:
    def __init__(
        self,
        explicit_pipe: str | None = None,
        connect_timeout: float = 90.0,
        read_timeout: float = 65.0,
        retry_interval: float = 1.0,
        write_timeout: float = 5.0,
    ) -> None:
        self.explicit_pipe = explicit_pipe
        self.connect_timeout = connect_timeout
        self.read_timeout = read_timeout  # больше таймаута выполнения на стороне моста (60 с)
        self.retry_interval = retry_interval
        self.write_timeout = write_timeout

    @classmethod
    def from_env(cls) -> "PipeBridgeClient":
        return cls(
            connect_timeout=float(os.environ.get("ROBUR_MCP_CONNECT_TIMEOUT", "90")),
            read_timeout=float(os.environ.get("ROBUR_MCP_READ_TIMEOUT", "65")),
        )

    # ── логика вызова (без win32, проверяется тестами) ──────────────────────────────────────────────────
    def call(
        self,
        action: str,
        *,
        uid: str | None = None,
        args: list[Any] | None = None,
        diagnostic: bool = False,
        read_timeout: float | None = None,
        timeout_ms: int | None = None,
        async_: bool = False,
        job_id: str | None = None,
    ) -> dict[str, Any]:
        request_id = uuid.uuid4().hex
        request: dict[str, Any] = {"protocolVersion": PROTOCOL_VERSION, "requestId": request_id, "action": action}
        if uid is not None:
            request["uid"] = uid
        if args is not None:
            request["args"] = args
        if diagnostic:
            request["diagnostic"] = True
        if timeout_ms is not None:
            request["timeoutMs"] = int(timeout_ms)
        if async_:  # v0.3.6: async execute (start/poll)
            request["async"] = True
        if job_id is not None:  # v0.3.6: job_status
            request["jobId"] = job_id
        payload = json.dumps(request, separators=(",", ":")).encode("utf-8")  # без '\n': граница — сообщение Pipe

        deadline = self._now() + self.connect_timeout
        while True:
            handle = self._connect(deadline)
            try:
                try:
                    self._write(handle, payload)
                except PipeWritePartial as exc:
                    raise BridgeOutcomeUnknown(f"The request may have been partially sent: {exc}") from exc
                except PipeWriteError as exc:
                    # Не доставлено ничего — подключиться заново.
                    self._close(handle)
                    handle = None
                    if self._now() >= deadline:
                        raise BridgeUnavailable(f"Could not send the request to the bridge: {exc}") from exc
                    self._sleep(self.retry_interval)
                    continue

                # Дальше повторов нет: запрос мог дойти до моста.
                try:
                    # ТЗ v0.4.4 M-6: read_timeout=0.0 — валидное значение (мгновенный
                    # не-блокирующий таймаут); `or` заменял его на дефолт
                    timeout = self.read_timeout if read_timeout is None else read_timeout
                    message = self._read_message(handle, timeout)
                except PipeReadTimeout as exc:
                    raise BridgeOutcomeUnknown("Timed out waiting for the bridge response.") from exc
                except PipeReadError as exc:
                    raise BridgeOutcomeUnknown(f"The bridge connection failed after the request was sent: {exc}") from exc
                return self._parse(message, request_id)
            finally:
                if handle is not None:
                    self._close(handle)

    def _connect(self, deadline: float) -> Any:
        while True:
            try:
                name = self._resolve_name()
                return self._open(name)
            except BridgeAmbiguous:
                raise
            except BridgeUnavailable as exc:
                # Экземпляр мог ещё не стартовать (первые секунды после запуска Robur): ждём до deadline.
                if self._now() < deadline:
                    self._sleep(self.retry_interval)
                    continue
                raise BridgeUnavailable(str(exc)) from exc
            except PipeOpenError as exc:
                transient = exc.winerror in (ERROR_FILE_NOT_FOUND, ERROR_PIPE_BUSY)
                if transient and self._now() < deadline:
                    self._sleep(self.retry_interval)
                    continue
                raise BridgeUnavailable(f"The Robur bridge pipe is not available ({exc}).") from exc

    def _resolve_name(self) -> str:
        return resolve_pipe_name(self.explicit_pipe)

    @staticmethod
    def _parse(message: bytes, request_id: str) -> dict[str, Any]:
        try:
            response = json.loads(message.decode("utf-8-sig"))
        except (UnicodeDecodeError, ValueError) as exc:
            raise BridgeProtocolError("The bridge returned a non-JSON response.") from exc
        # ТЗ v0.4.5 L-1: True == 1 в Python — {"protocolVersion": true} проходил проверку
        # `!= PROTOCOL_VERSION`; bool явно отклоняется
        proto_ver = response.get("protocolVersion") if isinstance(response, dict) else None
        if isinstance(proto_ver, bool) or proto_ver != PROTOCOL_VERSION:
            raise BridgeProtocolError("Unexpected protocol version in the bridge response.")

        error = response.get("error")
        error = error if isinstance(error, dict) else {}
        code = str(error.get("code")) if error.get("code") is not None else None
        status = response.get("status")

        returned_id = response.get("requestId")
        if returned_id is None:
            # requestId = null допустим только для ошибок разбора запроса.
            if status != "error" or code not in PARSE_ERROR_CODES:
                raise BridgeProtocolError("The bridge response has no requestId.")
        elif returned_id != request_id:
            raise BridgeProtocolError("requestId mismatch in the bridge response.")

        if status == "ok":
            return {"result": response.get("result"), "executionState": response.get("executionState")}
        if status == "error":
            raise BridgeRejected(
                code or "UNKNOWN",
                str(error.get("message", "")),
                {
                    "executionState": response.get("executionState"),
                    "errorType": error.get("type"),
                    "diagnostic": error.get("diagnostic"),
                },
            )
        raise BridgeProtocolError("Unknown status in the bridge response.")

    # ── часы (подменяются в тестах) ─────────────────────────────────────────────────────────────────────
    def _now(self) -> float:
        return time.monotonic()

    def _sleep(self, seconds: float) -> None:
        time.sleep(seconds)

    # ── win32 (только Windows) ──────────────────────────────────────────────────────────────────────────
    def _open(self, name: str) -> Any:
        import pywintypes
        import win32file
        import win32pipe

        try:
            handle = win32file.CreateFile(
                PIPE_PREFIX + name,
                win32file.GENERIC_READ | win32file.GENERIC_WRITE,
                0,
                None,
                win32file.OPEN_EXISTING,
                win32file.FILE_FLAG_OVERLAPPED,  # после этого OVERLAPPED обязателен для КАЖДОГО ReadFile/WriteFile
                None,
            )
        except pywintypes.error as exc:
            raise PipeOpenError(exc.winerror, exc.strerror) from exc
        try:
            # Режим сообщений на стороне чтения: иначе граница сообщения не видна.
            win32pipe.SetNamedPipeHandleState(handle, win32pipe.PIPE_READMODE_MESSAGE, None, None)
        except pywintypes.error as exc:
            handle.Close()
            raise PipeOpenError(exc.winerror, exc.strerror) from exc
        return handle

    @staticmethod
    def _complete(handle: Any, overlapped: Any, event: Any, timeout: float) -> int | None:
        """Ждёт завершения перекрывающейся операции; возвращает число байт или None при таймауте.

        Транспорт (v0.3.7, факт по коду): overlapped I/O — ReadFile/WriteFile с OVERLAPPED+event,
        ожидание WaitForSingleObject; по таймауту операция отменяется через win32file.CancelIo,
        затем GetOverlappedResult(TRUE) дожидается ERROR_OPERATION_ABORTED. Это НЕ polling через
        PeekNamedPipe: ТЗ rev.6 W1–W4 предполагали CancelIo (совпадает с реализацией), но
        автоматических тестов на overlapped-ветки нет (тесты W1–W4 не написаны — см.
        TRANSPORT_TESTS.md). Если для production потребуется иной механизм, решение и тесты —
        v0.3.8+. Транспортную реализацию в v0.3.7 не менять.

        По таймауту операция отменяется, и мы дожидаемся завершения отмены: событие и буфер нельзя освобождать,
        пока ядро может в них писать. Ошибки операции (pywintypes.error) пробрасываются вызывающему.
        """
        import pywintypes
        import win32api
        import win32event
        import win32file

        wait_res = win32event.WaitForSingleObject(event, int(max(timeout, 0.0) * 1000))
        if wait_res == win32event.WAIT_TIMEOUT:
            try:
                win32file.CancelIo(handle)
            except pywintypes.error:
                pass
            try:
                return win32file.GetOverlappedResult(handle, overlapped, True)
            except pywintypes.error as exc:
                # ТЗ v0.4.4 M-6: гонка отмены — операция успела завершиться, байты
                # валидны; исключение aborted игнорируем
                if exc.winerror != ERROR_OPERATION_ABORTED:
                    raise
                return None
        if wait_res == win32event.WAIT_FAILED:
            # ТЗ v0.4.4 M-6: WAIT_FAILED раньше уходил в блокирующий
            # GetOverlappedResult — теперь явная ошибка с кодом
            raise pywintypes.error(
                win32api.GetLastError(), "WaitForSingleObject", "wait failed")
        return win32file.GetOverlappedResult(handle, overlapped, True)

    def _write(self, handle: Any, data: bytes) -> None:
        import pywintypes
        import win32api
        import win32event
        import win32file

        event = win32event.CreateEvent(None, True, False, None)
        overlapped = pywintypes.OVERLAPPED()
        overlapped.hEvent = event
        try:
            try:
                win32file.WriteFile(handle, data, overlapped)
            except pywintypes.error as exc:
                if exc.winerror != ERROR_IO_PENDING:
                    raise PipeWriteError(f"{exc.winerror}: {exc.strerror}") from exc
            try:
                written = self._complete(handle, overlapped, event, self.write_timeout)
            except pywintypes.error as exc:
                # ТЗ v0.4.4 H-3: после ERROR_IO_PENDING запрос уже у ядра — сбой
                # завершения записи это PipeWritePartial (outcome unknown, повтор
                # неидемпотентной команды недопустим), а не PipeWriteError (retry)
                raise PipeWritePartial(f"{exc.winerror}: {exc.strerror}") from exc
            if written is None:
                # Неизвестно, сколько байт успело уйти и не прочитал ли мост всё сообщение: повторять нельзя.
                raise PipeWritePartial("write timed out")
            if written != len(data):
                if written > 0:
                    raise PipeWritePartial(f"partial write: {written} of {len(data)} bytes")
                raise PipeWriteError("nothing was written")
        finally:
            win32api.CloseHandle(event)

    def _read_message(self, handle: Any, timeout: float) -> bytes:
        import pywintypes
        import win32api
        import win32event
        import win32file

        buffer = win32file.AllocateReadBuffer(MAX_RESPONSE_BYTES + 1)
        event = win32event.CreateEvent(None, True, False, None)
        overlapped = pywintypes.OVERLAPPED()
        overlapped.hEvent = event
        try:
            try:
                win32file.ReadFile(handle, buffer, overlapped)
            except pywintypes.error as exc:
                if exc.winerror != ERROR_IO_PENDING:
                    raise PipeReadError(f"{exc.winerror}: {exc.strerror}") from exc
            try:
                received = self._complete(handle, overlapped, event, timeout)
            except pywintypes.error as exc:
                if exc.winerror == ERROR_MORE_DATA:
                    raise PipeReadError("response is too large") from exc
                raise PipeReadError(f"{exc.winerror}: {exc.strerror}") from exc
            if received is None:
                raise PipeReadTimeout()
            if received == 0:
                raise PipeReadError("the pipe was closed before a full response arrived")
            if received > MAX_RESPONSE_BYTES:
                raise PipeReadError("response is too large")
            return bytes(buffer[:received])
        finally:
            win32api.CloseHandle(event)

    def _close(self, handle: Any) -> None:
        try:
            handle.Close()
        except Exception:
            pass
