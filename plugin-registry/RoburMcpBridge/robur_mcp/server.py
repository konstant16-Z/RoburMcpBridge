"""Внешний MCP-сервер Robur на MCP Python SDK v2 (STDIO) поверх внутреннего Pipe-протокола RoburMcpBridge.

Запуск:  python -m robur_mcp.server [--pipe ИМЯ]        (или:  mcp run robur_mcp/server.py)
Зависимости: mcp>=2,<3, pywin32 и psutil (Windows). Версию Python взять со страницы Installation документации SDK.

НЕ ЗАПУСКАЛСЯ. UNVERIFIED: ToolError и MCPServer(..., instructions=...) взяты из примеров документации v2.
На stdout писать нельзя (там идёт протокол): логи только в stderr. Подмену sys.stdout не применять.

Ошибки: всё, на что агент может отреагировать, — ToolError (его текст видит модель). MCPError не используется:
по документации SDK он становится протокольной ошибкой, которую модель не видит.
"""
from __future__ import annotations

import argparse
import logging
import math
import os
import sys
from typing import Annotated, Any

from pydantic import Field

from mcp.server import MCPServer
from mcp.server.mcpserver.exceptions import ToolError

from .bridge_client import (
    BridgeAmbiguous,
    BridgeClient,
    BridgeOutcomeUnknown,
    BridgeProtocolError,
    BridgeRejected,
    BridgeUnavailable,
    PipeBridgeClient,
)

log = logging.getLogger("robur_mcp")

MAX_ARGS = 64
EXECUTE_READ_TIMEOUT = float(os.environ.get("ROBUR_MCP_EXECUTE_TIMEOUT", "65"))
QUICK_READ_TIMEOUT = 15.0

# Создание/открытие проекта дольше обычной команды: распаковка шаблона и
# загрузка модели; мост разрешает до 300000 мс на запрос.
PROJECT_TIMEOUT_MS = int(os.environ.get("ROBUR_MCP_PROJECT_TIMEOUT_MS", "240000"))
PROJECT_READ_TIMEOUT = float(os.environ.get("ROBUR_MCP_PROJECT_READ_TIMEOUT", "300"))

# Ответы моста, после которых команда гарантированно не выполнялась и повтор безопасен.
SAFE_RETRY_CODES = frozenset({"BRIDGE_BUSY", "BRIDGE_UNAVAILABLE"})

INSTRUCTIONS = (
    "Tools for a running Topomatic Robur instance. robur_list_commands shows registered command UIDs "
    "(presence does not guarantee they can run). robur_execute runs only UIDs from the bridge allowlist; "
    "side effects are unknown. If robur_execute reports that the outcome is unknown, do not retry it. "
    "robur_list_commands shows only plugin-registered UIDs; host commands like updategui may not appear. "
    "If a UID is in the allowlist, robur_execute will run it even when not listed. "
    "For long commands (e.g. bridge_project_create, 28-120 s) prefer robur_create_project(async_=True) "
    "or robur_execute with async_=True to get a jobId immediately, then poll robur_job_status every 1-3 s; "
    "finished jobs are kept for 60 minutes. "
    "If robur_job_status reports state=RUNNING with elapsedMs > 120000 for bridge_project_create, the "
    "operation may be blocked by a Robur edu UI dialog (Form2). Do NOT retry the create command. Check "
    "whether <name>.rbprojx exists in defaultProjectDirectory (from bridge_env). If the file exists, "
    "verify that the project is actually open and accessible in Robur before treating the operation as "
    "completed; if this cannot be verified, report an uncertain outcome and do not retry automatically. "
    "If state=QUEUED with elapsedMs > 60000, the UI thread may be busy with another command or a modal "
    "dialog. Keep polling robur_job_status; do not retry the original command. If the state persists "
    "beyond 300000 ms, inspect the Robur UI and investigate a possible modal-dialog block."
)


def validate_args(args: list[Any] | None) -> list[Any]:
    """Только простые значения: строки, bool, целые, конечные дробные, null. Вложенное мост не принимает."""
    if args is None:
        return []
    if not isinstance(args, list):
        raise ToolError("'args' must be an array.")
    if len(args) > MAX_ARGS:
        raise ToolError(f"Too many arguments (max {MAX_ARGS}).")
    for index, value in enumerate(args):
        if value is None or isinstance(value, (str, bool, int)):  # bool — подкласс int, порядок не важен для допуска
            continue
        if isinstance(value, float) and math.isfinite(value):
            continue
        raise ToolError(f"args[{index}]: only strings, numbers, booleans and null are supported.")
    return args


def _call(
    bridge: BridgeClient,
    action: str,
    *,
    idempotent: bool,
    read_timeout: float,
    uid: str | None = None,
    args: list[Any] | None = None,
    timeout_ms: int | None = None,
    async_: bool = False,
    job_id: str | None = None,
) -> dict[str, Any]:
    """Вызов моста; все ошибки превращаются в ToolError с советом по повтору."""
    try:
        response = bridge.call(
            action,
            uid=uid,
            args=args,
            read_timeout=read_timeout,
            timeout_ms=timeout_ms,
            async_=async_,
            job_id=job_id,
        )
        result = response.get("result")
        return result if isinstance(result, dict) else {"value": result}
    except BridgeRejected as exc:
        log.info("bridge rejected action=%s code=%s", action, exc.code)
        text = f"{exc.code}: {exc.message}"
        state = str(exc.details.get("executionState") or "").upper()
        if state == "TIMED_OUT_NOT_STARTED":
            text += " The command was not started and was cancelled; it is safe to retry."
        elif state == "TIMED_OUT_RUNNING":
            text += " The command is still running; the outcome is unknown. Do not retry."
        elif exc.code in SAFE_RETRY_CODES:
            text += " The command was not started; it is safe to retry later."
        raise ToolError(text) from exc
    except BridgeAmbiguous as exc:
        log.warning("bridge ambiguous: %s", exc)
        raise ToolError(
            "More than one Robur instance is running with the bridge. "
            "Pick one with the server option --pid <pid> or --pipe <pipe name>, or set ROBUR_MCP_PIPE. "
            "Nothing was executed."
        ) from exc
    except BridgeUnavailable as exc:
        log.warning("bridge unavailable action=%s: %s", action, exc)
        raise ToolError(
            "The Robur bridge is not available. Start Robur and wait for the bridge to start, then try again. "
            "The request was not executed, so retrying is safe."
        ) from exc
    except BridgeOutcomeUnknown as exc:
        log.warning("bridge outcome unknown action=%s: %s", action, exc)
        advice = "Retrying is safe." if idempotent else "The command may or may not have run. Do NOT retry automatically."
        raise ToolError(f"No response was received from the Robur bridge. {advice}") from exc
    except BridgeProtocolError as exc:
        log.error("bridge protocol error action=%s: %s", action, exc)
        raise ToolError("Unexpected response from the Robur bridge.") from exc


def build_server(bridge: BridgeClient) -> MCPServer:
    mcp = MCPServer("robur-mcp", instructions=INSTRUCTIONS)

    @mcp.tool()
    def robur_bridge_status() -> dict[str, Any]:
        """Checks the connection to the bridge inside a running Robur (process id, versions, capabilities)."""
        return _call(bridge, "ping", idempotent=True, read_timeout=QUICK_READ_TIMEOUT)

    @mcp.tool()
    def robur_list_commands() -> dict[str, Any]:
        """Lists commands known to the Robur plugin registry as {uid, assembly, allowed}. Only UIDs with allowed=true can be executed; presence alone does not guarantee execution."""
        return _call(bridge, "list_commands", idempotent=True, read_timeout=EXECUTE_READ_TIMEOUT)

    @mcp.tool()
    def robur_execute(
        uid: Annotated[str, Field(description="Robur command UID (must be in the bridge allowlist)")],
        args: Annotated[
            list[Any] | None,
            Field(description="Command arguments: strings, numbers, booleans or null only. Empty or null means no arguments."),
        ] = None,
        async_: Annotated[
            bool,
            Field(
                description=(
                    "Start/poll mode: return {jobId, state=QUEUED} immediately (<100 ms) instead of waiting "
                    "for completion; poll the jobId with robur_job_status. Recommended for long commands "
                    "(e.g. bridge_project_create, 44-215 s)."
                )
            ),
        ] = False,
    ) -> dict[str, Any]:
        """Executes one Robur command by UID through the plugin manager. Side effects depend on the command and are unknown in advance."""
        cleaned = (uid or "").strip()
        if not cleaned:
            raise ToolError("'uid' must be a non-empty string.")
        checked = validate_args(args)
        log.info("robur_execute uid=%s argc=%d async=%s", cleaned, len(checked), async_)  # значения аргументов в журнал не пишем
        return _call(
            bridge,
            "execute",
            idempotent=False,
            read_timeout=EXECUTE_READ_TIMEOUT,
            uid=cleaned,
            args=checked,
            async_=async_,
        )

    @mcp.tool()
    def robur_job_status(
        job_id: Annotated[
            str,
            Field(description="Job id returned by robur_execute with async_=True."),
        ],
    ) -> dict[str, Any]:
        """Polls the state of an async job: QUEUED/RUNNING (startedUtc, elapsedMs), DONE (result envelope), ERROR (code/type/message). Finished jobs are kept for 60 minutes; unknown or expired jobId reports JOB_NOT_FOUND."""
        cleaned = (job_id or "").strip()
        if not cleaned:
            raise ToolError("'job_id' must be a non-empty string.")
        return _call(
            bridge,
            "job_status",
            idempotent=True,
            read_timeout=QUICK_READ_TIMEOUT,
            job_id=cleaned,
        )

    @mcp.tool()
    def robur_open_project(
        path: Annotated[
            str,
            Field(description="Absolute path to an existing Robur project file (e.g. C:\\Projects\\road1.rbproj)."),
        ],
    ) -> dict[str, Any]:
        """Opens a project file in the running Robur without any dialog, the same as File > Open. Use it when Robur is on the start page."""
        target = (path or "").strip()
        if not target:
            raise ToolError("'path' must be a non-empty string.")
        log.info("robur_open_project path=%s", target)
        return _call(
            bridge,
            "execute",
            idempotent=False,
            read_timeout=PROJECT_READ_TIMEOUT,
            uid="bridge_project_open",
            args=[target],
            timeout_ms=PROJECT_TIMEOUT_MS,
        )

    @mcp.tool()
    def robur_create_project(
        name: Annotated[str, Field(description="Project name without extension, e.g. road1.")],
        folder: Annotated[
            str | None,
            Field(description="Absolute folder for the new project file. Omit to use Robur's default projects folder."),
        ] = None,
        project_type: Annotated[
            str,
            Field(description="Robur project type alias; the road project type is 'rbproj'."),
        ] = "rbproj",
        template: Annotated[
            str | None,
            Field(
                description=(
                    "Installed template file name, e.g. Road.zip or Rail.zip; "
                    "see robur_execute bridge_env for the list. Omit to use Road.zip."
                )
            ),
        ] = None,
        async_: Annotated[
            bool,
            Field(
                description=(
                    "Start/poll mode: return {jobId, state=QUEUED} immediately instead of waiting "
                    "for completion; poll the jobId with robur_job_status. Recommended: "
                    "bridge_project_create takes 28-120 s and may exceed MCP client timeouts."
                )
            ),
        ] = False,
    ) -> dict[str, Any]:
        """Creates a new empty Robur project and opens it, without any dialog. The project is not shown as a template dialogue; an empty project is created.

        bridge_project_create takes 28-120 s. Synchronous mode (default) may exceed MCP client timeouts (Claude Desktop 60 s, Cursor 60 s). Prefer async_=True: returns {jobId, state=QUEUED} immediately; poll with robur_job_status every 1-3 s."""
        cleaned = (name or "").strip()
        if not cleaned:
            raise ToolError("'name' must be a non-empty string.")
        alias = (project_type or "").strip() or "rbproj"
        location = folder.strip() if isinstance(folder, str) and folder.strip() else None
        chosen = template.strip() if isinstance(template, str) and template.strip() else None
        log.info("robur_create_project name=%s folder=%s type=%s template=%s async=%s", cleaned, location, alias, chosen, async_)
        return _call(
            bridge,
            "execute",
            idempotent=False,
            read_timeout=PROJECT_READ_TIMEOUT,
            uid="bridge_project_create",
            args=[cleaned, location, alias, chosen],
            timeout_ms=PROJECT_TIMEOUT_MS,
            async_=async_,
        )

    return mcp


# Модуль-уровневые объекты нужны для `mcp run` / `mcp dev`; подключение к Pipe при создании не выполняется.
_client = PipeBridgeClient.from_env()
mcp = build_server(_client)


def main() -> None:
    parser = argparse.ArgumentParser(description="Robur MCP server (STDIO)")
    parser.add_argument("--pid", type=int, help="PID запущенного Robur (альтернатива --pipe)")
    parser.add_argument("--pipe", help="Имя Pipe моста (по умолчанию: переменная ROBUR_MCP_PIPE, затем реестр экземпляров)")
    options = parser.parse_args()
    if options.pid:
        _client.explicit_pipe = str(options.pid)
    elif options.pipe:
        _client.explicit_pipe = options.pipe

    logging.basicConfig(
        level=os.environ.get("ROBUR_MCP_LOG", "INFO"),
        stream=sys.stderr,
        format="%(asctime)s %(name)s %(levelname)s %(message)s",
    )
    mcp.run()  # STDIO по умолчанию


if __name__ == "__main__":
    main()
