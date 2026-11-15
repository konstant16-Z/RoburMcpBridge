"""Тесты MCP-слоя без Robur: сервер в памяти (Client(server)) и фейковый мост. Требуют mcp>=2 и pytest с плагином anyio."""
import pytest

from mcp import Client

from robur_mcp.bridge_client import (
    BridgeAmbiguous,
    BridgeOutcomeUnknown,
    BridgeProtocolError,
    BridgeRejected,
    BridgeUnavailable,
)
from robur_mcp.server import build_server


@pytest.fixture
def anyio_backend():
    return "asyncio"


class FakeBridge:
    def __init__(self, handler):
        self.calls = []
        self.kwargs = []
        self._handler = handler

    def call(self, action, *, uid=None, args=None, diagnostic=False, read_timeout=None, timeout_ms=None, async_=False, job_id=None):
        self.calls.append((action, uid, args))
        self.kwargs.append({"async_": async_, "job_id": job_id, "timeout_ms": timeout_ms})
        return self._handler(action, uid, args)


def ok(result, state="COMPLETED"):
    return lambda action, uid, args: {"result": result, "executionState": state}


def raising(exc):
    def handler(action, uid, args):
        raise exc

    return handler


def text_of(result):
    return result.content[0].text


@pytest.mark.anyio
async def test_tools_are_listed():
    async with Client(build_server(FakeBridge(ok({})))) as client:
        tools = await client.list_tools()
    assert {tool.name for tool in tools.tools} == {
        "robur_bridge_status",
        "robur_list_commands",
        "robur_execute",
        "robur_open_project",
        "robur_create_project",
        "robur_job_status",
        # v0.3.9 (ТЗ_039 §4): project_* tools
        "robur_get_active_project",
        "robur_list_models",
        "robur_activate_item",
        "robur_save_project",
        "robur_create_model",
        "robur_create_folder",
        "robur_close_project",
    }


@pytest.mark.anyio
async def test_execute_passes_stripped_uid_and_args():
    bridge = FakeBridge(ok({"value": 13, "valueType": "System.Int64"}))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_execute", {"uid": " list_anotatiove_scales ", "args": [1, "a", None, True]})
    assert not result.is_error
    assert bridge.calls == [("execute", "list_anotatiove_scales", [1, "a", None, True])]


@pytest.mark.anyio
async def test_execute_without_args_sends_empty_list():
    bridge = FakeBridge(ok({"value": None, "valueType": "null"}))
    async with Client(build_server(bridge)) as client:
        await client.call_tool("robur_execute", {"uid": "updategui"})
    assert bridge.calls == [("execute", "updategui", [])]


@pytest.mark.anyio
async def test_async_flag_is_passed_through():
    bridge = FakeBridge(ok({"jobId": "abc123", "state": "QUEUED"}))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_execute", {"uid": "bridge_project_create", "args": [], "async_": True})
    assert not result.is_error
    assert bridge.calls == [("execute", "bridge_project_create", [])]
    assert bridge.kwargs[-1]["async_"] is True


@pytest.mark.anyio
async def test_create_project_async_flag_passes_through():
    # v0.3.8 §4.4 ТЗ_038: robur_create_project пробрасывает async_ в мост
    bridge = FakeBridge(ok({"jobId": "abc456", "state": "QUEUED"}))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_create_project", {"name": "road1", "async_": True})
    assert not result.is_error
    assert bridge.calls == [("execute", "bridge_project_create", ["road1", None, "rbproj", None])]
    assert bridge.kwargs[-1]["async_"] is True


@pytest.mark.anyio
async def test_close_project_passes_through():
    # v0.4.3: robur_close_project → bridge_project_close без аргументов
    bridge = FakeBridge(ok({
        "status": "ok", "closed": 2, "saved": 1, "failed": 0, "total": 2,
        "projects": [
            {"alias": "rbproj", "uri": "C:/p/a/a.rbprojx", "hadChanges": True, "saved": True, "closed": True},
            {"alias": "rbproj", "uri": "C:/p/b/b.rbprojx", "hadChanges": False, "saved": False, "closed": True},
        ],
    }))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_close_project", {})
    assert not result.is_error
    assert bridge.calls == [("execute", "bridge_project_close", [])]
    assert "closed" in text_of(result)


@pytest.mark.anyio
async def test_project_tools_pass_uid_and_args():
    # ТЗ_039 §4: шесть project_* tools — uid и позиционные args совпадают с контрактом §2
    bridge = FakeBridge(ok({"status": "ok"}))
    async with Client(build_server(bridge)) as client:
        await client.call_tool("robur_get_active_project", {})
        await client.call_tool("robur_list_models", {})
        await client.call_tool("robur_list_models", {"model_type": " dtm "})
        await client.call_tool("robur_activate_item", {"pathid_or_name": ":Модели:ЦММ1"})
        await client.call_tool("robur_save_project", {})
        await client.call_tool("robur_create_model", {"model_type": "dtm"})
        await client.call_tool(
            "robur_create_model",
            {"model_type": " dtm ", "folder_pathid": ":Модели", "preferred_name": " ЦММ1 "},
        )
        await client.call_tool("robur_create_folder", {"name": " Папка "})
    assert bridge.calls == [
        ("execute", "bridge_project_get_active", []),
        ("execute", "bridge_project_list_models", [None]),
        ("execute", "bridge_project_list_models", ["dtm"]),
        ("execute", "bridge_project_activate_item", [":Модели:ЦММ1"]),
        ("execute", "bridge_project_save", []),
        ("execute", "bridge_project_create_model", [None, "dtm", None]),
        ("execute", "bridge_project_create_model", [":Модели", "dtm", "ЦММ1"]),
        ("execute", "bridge_project_create_folder", [None, "Папка"]),
    ]


@pytest.mark.anyio
async def test_project_tools_validate_required_strings():
    # ТЗ_039 §4: пустые обязательные строки project_* tools отклоняются до вызова моста
    bridge = FakeBridge(ok({}))
    async with Client(build_server(bridge)) as client:
        activate = await client.call_tool("robur_activate_item", {"pathid_or_name": "   "})
        create_model = await client.call_tool("robur_create_model", {"model_type": "   "})
        create_folder = await client.call_tool("robur_create_folder", {"name": ""})
    assert activate.is_error and create_model.is_error and create_folder.is_error
    assert bridge.calls == []


@pytest.mark.anyio
async def test_ui_busy_is_tool_error_without_retry_advice():
    # ТЗ v0.4.0 M9/L10: UI_BUSY → ToolError, без «safe to retry» (код вне SAFE_RETRY_CODES)
    bridge = FakeBridge(raising(BridgeRejected("UI_BUSY", "ui thread busy")))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_list_commands", {})
    assert result.is_error and "UI_BUSY" in text_of(result)
    assert "safe to retry" not in text_of(result).lower()


@pytest.mark.anyio
async def test_activate_item_newly_opened_flag():
    # ТЗ v0.4.2 L-5: robur_activate_item пробрасывает newlyOpened/isOpen без изменений
    bridge = FakeBridge(ok({
        "status": "ok", "activated": True, "via": "editor-window",
        "newlyOpened": True, "isOpen": True,
        "planLayerActivated": False, "editorWindowActivated": True,
    }))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool(
            "robur_activate_item", {"pathid_or_name": ":Модели/Чертёж.dwp"})
    assert not result.is_error
    assert bridge.calls == [("execute", "bridge_project_activate_item", [":Модели/Чертёж.dwp"])]
    assert "newlyOpened" in text_of(result) and "isOpen" in text_of(result)


@pytest.mark.anyio
async def test_project_folder_conflict_and_path_too_long_are_tool_errors():
    # ТЗ v0.4.1 H-5/M-8: новые коды → ToolError, без «safe to retry»
    bridge = FakeBridge(raising(BridgeRejected("PROJECT_FOLDER_CONFLICT", "folder exists and is not empty")))
    async with Client(build_server(bridge)) as client:
        conflict = await client.call_tool("robur_create_project", {"name": "road1"})
    assert conflict.is_error and "PROJECT_FOLDER_CONFLICT" in text_of(conflict)
    assert "safe to retry" not in text_of(conflict).lower()

    bridge2 = FakeBridge(raising(BridgeRejected("PATH_TOO_LONG", "project path is too long (214 > 200)")))
    async with Client(build_server(bridge2)) as client:
        toolong = await client.call_tool("robur_create_project", {"name": "road1"})
    assert toolong.is_error and "PATH_TOO_LONG" in text_of(toolong)


@pytest.mark.anyio
async def test_create_project_passes_sanitized_response_through():
    # ТЗ v0.4.1 M-5/M-6: расширенный ответ create пробрасывается как есть
    bridge = FakeBridge(ok({
        "status": "ok", "opened": True, "alias": "rbproj",
        "requestedName": "road:1", "sanitizedName": "road_1",
        "nameChanged": True, "folderExisted": False,
        "projectFolder": "C:/p/road_1", "backupPath": "C:/p/road_1.~backup",
    }))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_create_project", {"name": "road:1"})
    assert not result.is_error
    assert bridge.calls == [("execute", "bridge_project_create", ["road:1", None, "rbproj", None])]
    assert "sanitizedName" in text_of(result)


@pytest.mark.anyio
async def test_project_open_create_failed_are_tool_errors():
    # ТЗ v0.4.0 M4: PROJECT_OPEN_FAILED / PROJECT_CREATE_FAILED → ToolError с кодом
    bridge = FakeBridge(raising(BridgeRejected("PROJECT_OPEN_FAILED", "openfile returned null")))
    async with Client(build_server(bridge)) as client:
        opened = await client.call_tool("robur_open_project", {"path": "C:\\x\\a.rbproj"})
    assert opened.is_error and "PROJECT_OPEN_FAILED" in text_of(opened)

    bridge2 = FakeBridge(raising(BridgeRejected("PROJECT_CREATE_FAILED", "CreateProject returned null")))
    async with Client(build_server(bridge2)) as client:
        created = await client.call_tool("robur_create_project", {"name": "road1"})
    assert created.is_error and "PROJECT_CREATE_FAILED" in text_of(created)


@pytest.mark.anyio
async def test_job_status_passes_job_id():
    bridge = FakeBridge(ok({"state": "DONE", "envelope": {"value": None}, "elapsedMs": 5}))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_job_status", {"job_id": " abc123 "})
    assert not result.is_error
    assert bridge.calls == [("job_status", None, None)]
    assert bridge.kwargs[-1]["job_id"] == "abc123"


@pytest.mark.anyio
async def test_list_commands_takes_no_parameters():
    bridge = FakeBridge(ok({"source": "registry", "commands": []}))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_list_commands", {})
    assert not result.is_error
    assert bridge.calls == [("list_commands", None, None)]


@pytest.mark.anyio
async def test_list_commands_passes_availability_flag():
    # M3 (ТЗ rev.6): robur_list_commands отдаёт executionAvailabilityVerified:false как есть
    bridge = FakeBridge(ok({
        "source": "registry",
        "executionAvailabilityVerified": False,
        "total": 0, "count": 0, "truncated": False,
        "commands": [],
    }))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_list_commands", {})
    assert not result.is_error
    assert "executionAvailabilityVerified" in text_of(result)


@pytest.mark.anyio
async def test_empty_uid_and_nested_args_are_rejected_before_calling_bridge():
    bridge = FakeBridge(ok({}))
    async with Client(build_server(bridge)) as client:
        empty = await client.call_tool("robur_execute", {"uid": "   "})
        nested = await client.call_tool("robur_execute", {"uid": "x", "args": [{"a": 1}]})
    assert empty.is_error and nested.is_error
    assert bridge.calls == []


@pytest.mark.anyio
async def test_rejected_becomes_tool_error_with_code():
    bridge = FakeBridge(raising(BridgeRejected("COMMAND_NOT_FOUND", "no such uid")))
    async with Client(build_server(bridge)) as client:
        result = await client.call_tool("robur_execute", {"uid": "nope"})
    assert result.is_error and "COMMAND_NOT_FOUND" in text_of(result)


@pytest.mark.anyio
async def test_retry_advice_follows_execution_state():
    cases = {
        "TIMED_OUT_NOT_STARTED": "safe to retry",
        "TIMED_OUT_RUNNING": "Do not retry",
    }
    for state, advice in cases.items():
        bridge = FakeBridge(raising(BridgeRejected("COMMAND_TIMEOUT", "late", {"executionState": state})))
        async with Client(build_server(bridge)) as client:
            result = await client.call_tool("robur_execute", {"uid": "x"})
        assert result.is_error and advice in text_of(result)


@pytest.mark.anyio
async def test_busy_and_unavailable_codes_say_retry_is_safe():
    for code in ("BRIDGE_BUSY", "BRIDGE_UNAVAILABLE"):
        bridge = FakeBridge(raising(BridgeRejected(code, "not now")))
        async with Client(build_server(bridge)) as client:
            result = await client.call_tool("robur_execute", {"uid": "x"})
        assert result.is_error and "safe to retry" in text_of(result)


@pytest.mark.anyio
async def test_unknown_outcome_warns_against_retry_for_execute_only():
    async with Client(build_server(FakeBridge(raising(BridgeOutcomeUnknown("t"))))) as client:
        execute = await client.call_tool("robur_execute", {"uid": "x"})
        listing = await client.call_tool("robur_list_commands", {})
    assert "Do NOT retry" in text_of(execute)
    assert "Retrying is safe" in text_of(listing)


@pytest.mark.anyio
async def test_ambiguous_bridge_asks_to_pick_one_instance():
    async with Client(build_server(FakeBridge(raising(BridgeAmbiguous("2 instances"))))) as client:
        result = await client.call_tool("robur_bridge_status", {})
    text = text_of(result)
    assert result.is_error
    assert "--pipe" in text
    assert "more than one robur instance" in text.lower()


@pytest.mark.anyio
async def test_unavailable_and_protocol_errors_do_not_leak_details():
    async with Client(build_server(FakeBridge(raising(BridgeUnavailable("pipe secret-name"))))) as client:
        unavailable = await client.call_tool("robur_bridge_status", {})
    async with Client(build_server(FakeBridge(raising(BridgeProtocolError("raw internal"))))) as client:
        protocol = await client.call_tool("robur_bridge_status", {})
    assert unavailable.is_error and "secret-name" not in text_of(unavailable)
    assert protocol.is_error and "raw internal" not in text_of(protocol)
