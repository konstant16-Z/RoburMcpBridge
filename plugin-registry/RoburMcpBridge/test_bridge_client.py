"""Тесты PipeBridgeClient и выбора экземпляра Robur. Не требуют Windows и Robur: win32-вызовы и часы подменены."""
import json
import os
import sys
import tempfile

import pytest

from robur_mcp.bridge_client import (
    ERROR_FILE_NOT_FOUND,
    ERROR_PIPE_BUSY,
    PROTOCOL_VERSION,
    BridgeAmbiguous,
    BridgeOutcomeUnknown,
    BridgeProtocolError,
    BridgeRejected,
    BridgeUnavailable,
    PipeBridgeClient,
    PipeOpenError,
    PipeReadError,
    PipeReadTimeout,
    PipeWriteError,
    PipeWritePartial,
    _default_is_alive,
    _parse_utc,
    list_live_instances,
    resolve_pipe_name,
)

PIPE = "Topomatic.RoburMcpBridge.4242.v1"
ERROR_ACCESS_DENIED = 5


def ok_message(request, result=None, state="COMPLETED"):
    return json.dumps(
        {"protocolVersion": PROTOCOL_VERSION, "requestId": request["requestId"], "status": "ok",
         "result": result if result is not None else {"status": "pong"}, "error": None, "executionState": state}
    ).encode("utf-8")


def error_message(request_id, code, message="x", state=None, error_type="BridgeError"):
    return json.dumps(
        {"protocolVersion": PROTOCOL_VERSION, "requestId": request_id, "status": "error", "result": None,
         "error": {"code": code, "type": error_type, "message": message, "diagnostic": False}, "executionState": state}
    ).encode("utf-8")


class ScriptedPipe(PipeBridgeClient):
    """Сценарий: действия для resolve/open/write/read; время виртуальное, sleep продвигает его."""

    def __init__(self, names=(), opens=(), writes=(), reads=()):
        super().__init__(connect_timeout=10.0, read_timeout=5.0, retry_interval=1.0)
        self.t = 0.0
        self.names, self.opens, self.writes, self.reads = list(names), list(opens), list(writes), list(reads)
        self.open_calls = self.write_calls = self.read_calls = self.close_calls = 0
        self.last_payload = b""

    def _now(self):
        return self.t

    def _sleep(self, seconds):
        self.t += seconds

    def _resolve_name(self):
        action = self.names.pop(0) if self.names else PIPE
        if isinstance(action, Exception):
            raise action
        return action

    def _open(self, name):
        self.open_calls += 1
        action = self.opens.pop(0) if self.opens else "ok"
        if action != "ok":
            raise PipeOpenError(action, "scripted")
        return object()

    def _write(self, handle, data):
        self.write_calls += 1
        self.last_payload = data
        action = self.writes.pop(0) if self.writes else "ok"
        if action == "fail":
            raise PipeWriteError("scripted")
        if action == "partial":
            raise PipeWritePartial("scripted")

    def _read_message(self, handle, timeout):
        self.read_calls += 1
        action = self.reads.pop(0) if self.reads else "ok"
        if action == "timeout":
            raise PipeReadTimeout()
        if action == "broken":
            raise PipeReadError("broken")
        if callable(action):
            return action(self.request())
        return ok_message(self.request())

    def _close(self, handle):
        self.close_calls += 1

    def request(self):
        return json.loads(self.last_payload.decode("utf-8"))


# ── повторы и политика «не повторять после записи» ─────────────────────────────────────────────────────


def test_retries_open_until_pipe_appears():
    pipe = ScriptedPipe(opens=[ERROR_FILE_NOT_FOUND, ERROR_PIPE_BUSY])
    assert pipe.call("ping")["result"] == {"status": "pong"}
    assert pipe.open_calls == 3
    assert pipe.t == 2.0


def test_gives_up_after_connect_timeout_without_sending():
    pipe = ScriptedPipe(opens=[ERROR_FILE_NOT_FOUND] * 100)
    with pytest.raises(BridgeUnavailable):
        pipe.call("ping")
    assert pipe.write_calls == 0


def test_non_transient_open_error_is_not_retried():
    pipe = ScriptedPipe(opens=[ERROR_ACCESS_DENIED])
    with pytest.raises(BridgeUnavailable):
        pipe.call("ping")
    assert pipe.open_calls == 1


def test_waits_for_instance_to_appear():
    pipe = ScriptedPipe(names=[BridgeUnavailable("none yet"), BridgeUnavailable("none yet")])
    assert pipe.call("ping")["result"] == {"status": "pong"}
    assert pipe.open_calls == 1 and pipe.t == 2.0


def test_ambiguous_instances_are_not_retried():
    pipe = ScriptedPipe(names=[BridgeAmbiguous("two instances")])
    with pytest.raises(BridgeAmbiguous):
        pipe.call("ping")
    assert pipe.t == 0.0


def test_failed_write_reconnects_and_sends_again():
    pipe = ScriptedPipe(writes=["fail"])
    assert pipe.call("ping")["result"] == {"status": "pong"}
    assert pipe.open_calls == 2 and pipe.write_calls == 2


def test_partial_write_is_unknown_outcome_and_never_retried():
    pipe = ScriptedPipe(writes=["partial"])
    with pytest.raises(BridgeOutcomeUnknown):
        pipe.call("execute", uid="x", args=[])
    assert pipe.write_calls == 1 and pipe.open_calls == 1


def test_read_timeout_never_retries():
    pipe = ScriptedPipe(reads=["timeout"])
    with pytest.raises(BridgeOutcomeUnknown):
        pipe.call("execute", uid="x", args=[])
    assert pipe.open_calls == 1 and pipe.write_calls == 1 and pipe.read_calls == 1


def test_read_error_after_send_never_retries():
    pipe = ScriptedPipe(reads=["broken"])
    with pytest.raises(BridgeOutcomeUnknown):
        pipe.call("execute", uid="x", args=[])
    assert pipe.write_calls == 1


def test_handle_is_closed_on_every_path():
    pipe = ScriptedPipe(reads=["timeout"])
    with pytest.raises(BridgeOutcomeUnknown):
        pipe.call("ping")
    assert pipe.close_calls == 1


# ── формат запроса ─────────────────────────────────────────────────────────────────────────────────────


def test_request_envelope_has_no_newline_and_keeps_unicode():
    pipe = ScriptedPipe()
    pipe.call("execute", uid="cmd", args=["Привет", 1, None])
    assert b"\n" not in pipe.last_payload
    request = pipe.request()
    assert request["protocolVersion"] == PROTOCOL_VERSION
    assert request["action"] == "execute"
    assert request["uid"] == "cmd"
    assert request["args"] == ["Привет", 1, None]
    assert request["requestId"]
    assert "diagnostic" not in request


def test_optional_fields_are_omitted_and_diagnostic_only_when_true():
    pipe = ScriptedPipe()
    pipe.call("ping")
    assert set(pipe.request()) == {"protocolVersion", "requestId", "action"}
    pipe.call("execute", uid="x", args=None, diagnostic=True)
    request = pipe.request()
    assert request["diagnostic"] is True and "args" not in request


def test_bool_and_int_stay_distinct_in_payload():
    # N15 (ТЗ rev.6): bool и int не сливаются ни на уровне Python, ни в сыром JSON-кадре
    pipe = ScriptedPipe()
    pipe.call("execute", uid="cmd", args=[True, 1, False, 0])
    request = pipe.request()
    assert request["args"] == [True, 1, False, 0]
    assert request["args"][0] is True and request["args"][2] is False
    raw = json.loads(pipe.last_payload.decode("utf-8"))
    assert raw["args"] == [True, 1, False, 0]
    assert "true" in pipe.last_payload.decode("utf-8") and "false" in pipe.last_payload.decode("utf-8")


def test_from_env_defaults_connect_timeout_at_least_90(monkeypatch):
    # N14 (ТЗ rev.6) + ТЗ v0.4.4 T-3: переменные окружения машины изолируются —
    # проверяются именно дефолты
    monkeypatch.delenv("ROBUR_MCP_CONNECT_TIMEOUT", raising=False)
    monkeypatch.delenv("ROBUR_MCP_READ_TIMEOUT", raising=False)
    client = PipeBridgeClient.from_env()
    assert client.connect_timeout >= 90.0
    assert client.read_timeout >= 65.0


# ── ТЗ v0.4.4 T-3: _default_is_alive (psutil / разница времени старта) ─────────────────────────────────


def test_default_is_alive_without_psutil_trusts_entry(monkeypatch):
    # без psutil запись доверенная: живость проверится при подключении
    import builtins

    real_import = builtins.__import__

    def fake_import(name, *args, **kwargs):
        if name == "psutil":
            raise ImportError("stub: psutil отсутствует")
        return real_import(name, *args, **kwargs)

    monkeypatch.setattr(builtins, "__import__", fake_import)
    entry = {"pid": 4242, "processStartTimeUtc": "2026-11-08T12:34:56.7890123Z"}
    assert _default_is_alive(entry) is True


def _install_fake_psutil(monkeypatch, create_time=None, raise_error=False):
    """Подмена sys.modules['psutil']: Error и Process одного модуля,
    чтобы except psutil.Error в _default_is_alive ловил наш класс."""

    class FakePsutil:
        class Error(Exception):
            pass

    class _FakeProc:
        def __init__(self, ct):
            self._ct = ct

        def create_time(self):
            return self._ct

    def _process(pid):
        if raise_error:
            raise FakePsutil.Error("no such process")
        return _FakeProc(create_time)

    FakePsutil.Process = staticmethod(_process)
    monkeypatch.setitem(sys.modules, "psutil", FakePsutil())
    return FakePsutil


def test_default_is_alive_matching_start_time_is_alive(monkeypatch):
    # ТЗ v0.4.4 T-3: create_time совпадает с processStartTimeUtc (±1.5 c) — жив
    expected = _parse_utc("2026-11-08T12:34:56.7890123Z")
    _install_fake_psutil(monkeypatch, create_time=expected + 0.5)
    entry = {"pid": 4242, "processStartTimeUtc": "2026-11-08T12:34:56.7890123Z"}
    assert _default_is_alive(entry) is True


def test_default_is_alive_different_start_time_is_dead(monkeypatch):
    # ТЗ v0.4.4 T-3: другой запуск процесса (перезапуск, pid переиспользован) — мёртв
    _install_fake_psutil(monkeypatch, create_time=_parse_utc("2026-11-08T12:34:56.7890123Z") + 60)
    entry = {"pid": 4242, "processStartTimeUtc": "2026-11-08T12:34:56.7890123Z"}
    assert _default_is_alive(entry) is False


def test_default_is_alive_psutil_error_and_bad_entry_are_dead(monkeypatch):
    # ТЗ v0.4.4 T-3: psutil.Error (процесс не найден) и битая запись → не жив
    _install_fake_psutil(monkeypatch, raise_error=True)
    entry = {"pid": 4242, "processStartTimeUtc": "2026-11-08T12:34:56.7890123Z"}
    assert _default_is_alive(entry) is False
    assert _default_is_alive({"pid": 4242}) is False  # нет processStartTimeUtc


# ── ТЗ v0.4.4 T-3: resolve_pipe_name с числовым pid ────────────────────────────────────────────────────


def test_resolve_pipe_name_numeric_pid_registry_and_fallback():
    # ТЗ v0.4.4 T-3: --pipe "4242": в реестре — полное имя из записи живого
    # экземпляра; вне реестра — имя по формату моста
    with tempfile.TemporaryDirectory() as directory:
        write_entry(directory, 4242)
        assert resolve_pipe_name("4242", {}, directory, lambda e: True) == \
            "Topomatic.RoburMcpBridge.4242.v1"
    assert resolve_pipe_name(
        "4242", {}, os.path.join(tempfile.gettempdir(), "no_such_robur_registry_dir"), lambda e: True
    ) == "Topomatic.RoburMcpBridge.4242.v1"


# ── ТЗ v0.4.4 T-3: конверт запроса — async/jobId/timeoutMs ─────────────────────────────────────────────


def test_call_passes_async_job_id_and_timeout_ms_in_payload():
    pipe = ScriptedPipe()
    pipe.call("job_status", job_id="abc123", timeout_ms=5000)
    request = pipe.request()
    assert request["jobId"] == "abc123"
    assert request["timeoutMs"] == 5000
    assert "async" not in request

    pipe2 = ScriptedPipe()
    pipe2.call("execute", uid="cmd", async_=True, timeout_ms=60000)
    request2 = pipe2.request()
    assert request2["async"] is True
    assert request2["timeoutMs"] == 60000
    assert "jobId" not in request2


# ── ТЗ v0.4.4 T-3: исчерпание deadline при повторных PipeWriteError ────────────────────────────────────


def test_repeated_write_errors_exhaust_deadline_into_unavailable():
    # Каждый PipeWriteError — reconnect; после исчерпания connect-deadline —
    # BridgeUnavailable (а не бесконечный цикл)
    pipe = ScriptedPipe(writes=["fail"] * 100)
    with pytest.raises(BridgeUnavailable):
        pipe.call("ping")
    assert pipe.t >= pipe.connect_timeout
    assert pipe.write_calls >= 2  # было несколько попыток, не одна


# ── ТЗ v0.4.4 M-6: read_timeout=0.0 валиден ────────────────────────────────────────────────────────────


def test_read_timeout_zero_is_passed_through_not_defaulted():
    # M-6: `or` подменял 0.0 дефолтом; теперь 0.0 доходит до _read_message
    seen = {}

    class ZeroReadPipe(ScriptedPipe):
        def _read_message(self, handle, timeout):
            seen["timeout"] = timeout
            return ok_message(self.request())

    pipe = ZeroReadPipe()
    pipe.call("ping", read_timeout=0.0)
    assert seen["timeout"] == 0.0


# ── разбор ответа ──────────────────────────────────────────────────────────────────────────────────────


def test_ok_response_returns_result_and_execution_state():
    pipe = ScriptedPipe(reads=[lambda r: ok_message(r, {"value": 13, "valueType": "System.Int64"}, "COMPLETED")])
    response = pipe.call("execute", uid="x", args=[])
    assert response == {"result": {"value": 13, "valueType": "System.Int64"}, "executionState": "COMPLETED"}


def test_error_response_becomes_rejected_with_state_and_type():
    pipe = ScriptedPipe(reads=[lambda r: error_message(r["requestId"], "COMMAND_TIMEOUT", "late", "TIMED_OUT_NOT_STARTED", "BridgeException")])
    with pytest.raises(BridgeRejected) as info:
        pipe.call("execute", uid="x", args=[])
    assert info.value.code == "COMMAND_TIMEOUT"
    assert info.value.details["executionState"] == "TIMED_OUT_NOT_STARTED"
    assert info.value.details["errorType"] == "BridgeException"


def test_request_id_mismatch_is_protocol_error():
    pipe = ScriptedPipe(reads=[lambda r: error_message("other", "X")])
    with pytest.raises(BridgeProtocolError):
        pipe.call("ping")


def test_null_request_id_is_allowed_only_for_parse_errors():
    for code in ("INVALID_JSON", "FRAME_TOO_LARGE"):
        pipe = ScriptedPipe(reads=[lambda r, c=code: error_message(None, c)])
        with pytest.raises(BridgeRejected) as info:
            pipe.call("ping")
        assert info.value.code == code


def test_null_request_id_for_other_codes_is_protocol_error():
    pipe = ScriptedPipe(reads=[lambda r: error_message(None, "COMMAND_NOT_FOUND")])
    with pytest.raises(BridgeProtocolError):
        pipe.call("ping")


def test_null_request_id_on_success_is_protocol_error():
    pipe = ScriptedPipe(reads=[lambda r: json.dumps(
        {"protocolVersion": PROTOCOL_VERSION, "requestId": None, "status": "ok", "result": {}}).encode()])
    with pytest.raises(BridgeProtocolError):
        pipe.call("ping")


def test_non_json_wrong_version_and_unknown_status_are_protocol_errors():
    cases = [
        lambda r: b"not json",
        lambda r: json.dumps({"protocolVersion": 2, "requestId": r["requestId"], "status": "ok"}).encode(),
        lambda r: json.dumps({"protocolVersion": 1, "requestId": r["requestId"], "status": "weird"}).encode(),
    ]
    for case in cases:
        pipe = ScriptedPipe(reads=[case])
        with pytest.raises(BridgeProtocolError):
            pipe.call("ping")


def test_protocol_version_true_is_protocol_error():
    # ТЗ v0.4.5 L-1: True == 1 в Python — bool protocolVersion раньше проходил проверку
    pipe = ScriptedPipe(reads=[lambda r: json.dumps(
        {"protocolVersion": True, "requestId": r["requestId"], "status": "ok", "result": {}}).encode()])
    with pytest.raises(BridgeProtocolError):
        pipe.call("ping")


def test_bom_in_response_is_tolerated():
    pipe = ScriptedPipe(reads=[lambda r: b"\xef\xbb\xbf" + ok_message(r)])
    assert pipe.call("ping")["result"] == {"status": "pong"}


# ── реестр экземпляров и выбор Pipe ────────────────────────────────────────────────────────────────────


def write_entry(directory, pid, pipe=None, start="2026-11-08T12:34:56.7890123Z", filename=None):
    entry = {"pid": pid, "processStartTimeUtc": start, "pipeName": pipe or f"Topomatic.RoburMcpBridge.{pid}.v1",
             "protocolVersion": 1, "bridgeVersion": "0.2.2", "product": "Robur edu"}
    with open(os.path.join(directory, filename or f"{pid}.json"), "w", encoding="utf-8") as handle:
        json.dump(entry, handle)


def test_registry_reads_only_files_named_pid_json():
    with tempfile.TemporaryDirectory() as directory:
        write_entry(directory, 100)
        write_entry(directory, 101, filename="101.json.tmp.abc")
        write_entry(directory, 102, filename="notes.json")
        write_entry(directory, 103, filename="abc.json")
        found = list_live_instances(directory, is_alive=lambda e: True)
    assert [e["pid"] for e in found] == [100]


def test_registry_rejects_untrusted_pipe_names():
    with tempfile.TemporaryDirectory() as directory:
        write_entry(directory, 200, pipe="Topomatic.RoburMcpBridge.999.v1")      # pid не совпадает
        write_entry(directory, 201, pipe="evil_pipe")                             # посторонний формат
        write_entry(directory, 202, pipe="Topomatic.RoburMcpBridge.202.v1\\..")   # мусор в имени
        write_entry(directory, 203)
        found = list_live_instances(directory, is_alive=lambda e: True)
    assert [e["pid"] for e in found] == [203]


def test_registry_ignores_corrupt_and_dead_entries():
    with tempfile.TemporaryDirectory() as directory:
        with open(os.path.join(directory, "300.json"), "w", encoding="utf-8") as handle:
            handle.write("{not json")
        write_entry(directory, 301)
        write_entry(directory, 302)
        found = list_live_instances(directory, is_alive=lambda e: e["pid"] != 301)
    assert [e["pid"] for e in found] == [302]


def test_missing_registry_directory_means_no_instances():
    assert list_live_instances(os.path.join(tempfile.gettempdir(), "no_such_robur_registry_dir"), is_alive=lambda e: True) == []


def test_pipe_name_priority_explicit_then_env_then_registry():
    with tempfile.TemporaryDirectory() as directory:
        write_entry(directory, 400)
        alive = lambda e: True
        assert resolve_pipe_name("explicit", {"ROBUR_MCP_PIPE": "from_env"}, directory, alive) == "explicit"
        assert resolve_pipe_name(None, {"ROBUR_MCP_PIPE": "from_env"}, directory, alive) == "from_env"
        assert resolve_pipe_name(None, {}, directory, alive) == "Topomatic.RoburMcpBridge.400.v1"


def test_no_instances_is_unavailable_and_several_are_ambiguous():
    with tempfile.TemporaryDirectory() as directory:
        with pytest.raises(BridgeUnavailable):
            resolve_pipe_name(None, {}, directory, lambda e: True)
        write_entry(directory, 500)
        write_entry(directory, 501)
        with pytest.raises(BridgeAmbiguous):
            resolve_pipe_name(None, {}, directory, lambda e: True)


def test_start_time_with_seven_fraction_digits_and_z_is_parsed():
    # Формат "o" из C# даёт 7 знаков после точки и суффикс Z.
    assert _parse_utc("2026-11-08T12:34:56.7890123Z") == _parse_utc("2026-11-08T12:34:56.789012")
    assert _parse_utc("2026-11-08T12:34:56Z") == _parse_utc("2026-11-08T12:34:56")
