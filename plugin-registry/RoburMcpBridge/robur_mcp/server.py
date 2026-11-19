"""Внешний MCP-сервер Robur на MCP Python SDK v2 (STDIO) поверх внутреннего Pipe-протокола RoburMcpBridge.

Запуск:  python -m robur_mcp.server [--pipe ИМЯ]        (или:  mcp run robur_mcp/server.py)
Зависимости: mcp>=2,<3, pywin32 и psutil (Windows). Версию Python взять со страницы Installation документации SDK.

На stdout писать нельзя (там идёт протокол): логи только в stderr. Подмену sys.stdout не применять.
(Пометка «НЕ ЗАПУСКАЛСЯ. UNVERIFIED» из v0.3.5 снята — сервер в проде с v0.3.7, live-прогоны в отчётах 11–37.)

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
    "whether <defaultProjectDirectory>/<sanitizedName>/<sanitizedName>.rbprojx exists "
    "(defaultProjectDirectory from bridge_env, sanitizedName from the create response). If the file exists, "
    "verify that the project is actually open and accessible in Robur before treating the operation as "
    "completed; if this cannot be verified, report an uncertain outcome and do not retry automatically. "
    "If state=QUEUED with elapsedMs > 60000, the UI thread may be busy with another command or a modal "
    "dialog. Keep polling robur_job_status; do not retry the original command. If the state persists "
    "beyond 300000 ms, inspect the Robur UI and investigate a possible modal-dialog block. "
    "Project structure (v0.3.9): robur_get_active_project reports what is open; robur_list_models gives "
    "the project tree with pathid chains — use pathids to address items in robur_activate_item, "
    "robur_create_model and robur_create_folder. In robur_list_models, total counts every node of the "
    "tree (folders and root included) while count is after the model_type filter. robur_create_model "
    "accepts dtm and application/dwg only (document extension .sfcx/.dwp is appended automatically; "
    "road/rail/culvert models are created from the Robur UI); it is NOT idempotent, so do not retry "
    "after an unknown outcome; when the requested name is taken INSIDE A FOLDER it creates <name>(1) "
    "and reports deduplicated=true (not an error) — at the PROJECT ROOT auto-dedup does NOT work: "
    "a taken name returns MODEL_CREATE_FAILED (host 'file exists'), pick another name or create in "
    "a subfolder. robur_create_folder is idempotent: it returns the existing "
    "node with existing=true instead of duplicating; a name occupied by a non-folder item is "
    "rejected (INVALID_ARGS). robur_activate_item: plan models get planLayerActivated=true; drawings "
    "get editorWindowActivated=true (their window is brought to front — plan-layer activation does "
    "not apply to them). robur_open_project and robur_create_project only accept locations inside "
    "Robur's trusted storages (PROJECT_NOT_TRUSTED otherwise). robur_close_project closes the "
    "project headlessly (unsaved changes are saved first; afterwards robur_get_active_project "
    "reports opened=false). After robur_save_project, verify the "
    "modified flag via robur_get_active_project instead of retrying blindly. Concurrency (v0.4.0): a "
    "synchronous robur_execute monopolizes the bridge — ping/job_status/list_commands wait until it "
    "finishes or times out; TIMED_OUT_RUNNING does NOT guarantee the command was cancelled, it may "
    "still be running — for non-idempotent commands (project create, create_model) do not rely on "
    "the timeout as a cancel. Project folder convention (v0.4.1): a project lives in "
    "<folder>/<name>/<name>.rbprojx — after a create timeout, look for <folder>/<sanitizedName>/ "
    "and <folder>/<sanitizedName>/<sanitizedName>.rbprojx (sanitizedName is in the create response; "
    "when nameChanged=true the folder/file carry sanitizedName, NOT the requested name). "
    "PROJECT_FOLDER_CONFLICT means the subfolder exists and is not empty — do not retry into it; "
    "PATH_TOO_LONG means the name/path must be shortened."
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

        The project is created inside a subfolder named after the project (<folder>/<name>/<name>.rbprojx) so project files do not mix with other projects; the response carries requestedName, sanitizedName (invalid filename characters replaced with '_'), nameChanged, projectFolder, folderExisted and the expected Robur backup path (backupPath) — use sanitizedName in paths when nameChanged=true. Errors: PROJECT_FOLDER_CONFLICT (subfolder exists and is not empty — e.g. an incomplete project after a timeout; do NOT retry into it), PATH_TOO_LONG. bridge_project_create takes 28-120 s. Synchronous mode (default) may exceed MCP client timeouts (Claude Desktop 60 s, Cursor 60 s). Prefer async_=True: returns {jobId, state=QUEUED} immediately; poll with robur_job_status every 1-3 s."""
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

    # ---- v0.3.9: project_* tools — структура открытого проекта (ТЗ_039 §4) ----

    @mcp.tool()
    def robur_get_active_project() -> dict[str, Any]:
        """Reads what is currently open in Robur: {opened, alias, uri, modified, modelType}. Safe to call any time; opened=false means Robur is on the start page."""
        return _call(
            bridge,
            "execute",
            idempotent=True,
            read_timeout=QUICK_READ_TIMEOUT,
            uid="bridge_project_get_active",
            args=[],
            # ТЗ v0.4.6 CRITICAL 4: согласованность таймаутов — read_timeout 15 с при
            # timeout_ms 240000 держал _executeBusy до 4 минут после BridgeOutcomeUnknown
            # (повторный вызов → BRIDGE_BUSY, остальные sync-команды заблокированы)
            timeout_ms=10000,
        )

    @mcp.tool()
    def robur_list_models(
        model_type: Annotated[
            str | None,
            Field(
                description=(
                    "Optional exact model type filter, e.g. dtm, rail, road, folder, application/dwg. "
                    "Omit to list every node of the project tree."
                )
            ),
        ] = None,
    ) -> dict[str, Any]:
        """Lists nodes of the open project tree as [{pathid, name, modelType, uri, parentUri, childCount, opened}]. pathid is the ':'-chain used to address items in other project tools.

        total counts EVERY node of the tree (folders and the project root included); count is the number of entries returned after the model_type filter. A big total with a small count is normal — it is not data loss."""
        cleaned = model_type.strip() if isinstance(model_type, str) and model_type.strip() else None
        return _call(
            bridge,
            "execute",
            idempotent=True,
            read_timeout=PROJECT_READ_TIMEOUT,
            uid="bridge_project_list_models",
            args=[cleaned],
            timeout_ms=PROJECT_TIMEOUT_MS,
        )

    @mcp.tool()
    def robur_activate_item(
        pathid_or_name: Annotated[
            str,
            Field(
                description=(
                    "Either a pathid (contains ':') from robur_list_models or an exact item name "
                    "(file name or human name, case-insensitive). Ambiguous names are rejected."
                )
            ),
        ],
    ) -> dict[str, Any]:
        """Makes a project tree item current. Plan models (road/rail/dtm): opens the item and switches the plan-window layer (planLayerActivated=true) so model-specific tools see it. Drawings and other document models: their editor window is brought to front (editorWindowActivated=true) — headless plan-layer activation does not apply to them. Changes the active context. Response fields: newlyOpened — the item was opened by this call; isOpen — the item is open now (after activation). Error: ACTIVATE_FAILED when neither activation path was confirmed (the item may still have been opened — check isOpen semantics via robur_list_models)."""

        target = (pathid_or_name or "").strip()
        if not target:
            raise ToolError("'pathid_or_name' must be a non-empty string.")
        log.info("robur_activate_item target=%s", target)
        return _call(
            bridge,
            "execute",
            idempotent=False,
            read_timeout=PROJECT_READ_TIMEOUT,
            uid="bridge_project_activate_item",
            args=[target],
            timeout_ms=PROJECT_TIMEOUT_MS,
        )

    @mcp.tool()
    def robur_close_project() -> dict[str, Any]:
        """Closes ALL open Robur projects without any dialog (a second call reports PROJECT_NOT_OPENED). For each project with unsaved changes the changes are SAVED first (default — save, not discard; a save failure leaves that project open). Response: {closed: <count>, saved, failed, total, projects: [{alias, uri, hadChanges, saved, savedModels, closed, error?}]}. After this call robur_get_active_project reports opened=false."""

        log.info("robur_close_project")
        return _call(
            bridge,
            "execute",
            idempotent=False,
            read_timeout=PROJECT_READ_TIMEOUT,
            uid="bridge_project_close",
            args=[],
            timeout_ms=PROJECT_TIMEOUT_MS,
        )

    @mcp.tool()
    def robur_save_project() -> dict[str, Any]:
        """Saves the open project (same as Ctrl+S). Do not retry automatically after a timeout: the save may still complete — check robur_get_active_project (modified flag) first."""
        log.info("robur_save_project")
        return _call(
            bridge,
            "execute",
            idempotent=False,
            read_timeout=PROJECT_READ_TIMEOUT,
            uid="bridge_project_save",
            args=[],
            timeout_ms=PROJECT_TIMEOUT_MS,
        )

    @mcp.tool()
    def robur_create_model(
        model_type: Annotated[
            str,
            Field(
                description=(
                    "Model type for the new node: 'dtm' (terrain surface) or 'application/dwg' (drawing). "
                    "Unknown types are rejected "
                    "(INVALID_ARGS); a null result means a failed license check (MODEL_CREATE_FAILED)."
                )
            ),
        ],
        folder_pathid: Annotated[
            str | None,
            Field(description="Folder pathid from robur_list_models. Omit to create in the project root."),
        ] = None,
        preferred_name: Annotated[
            str | None,
            Field(description="Preferred node name; duplicates get a (1), (2)... suffix automatically."),
        ] = None,
    ) -> dict[str, Any]:
        """Creates a new model node in the open project tree. Allowed types: dtm (terrain surface, .sfcx) and application/dwg (drawing, .dwp). Not idempotent: a retry after an unknown outcome may create a duplicate.

        The document extension is appended automatically when missing (a bare name would create a node without the document). If the name is taken INSIDE A FOLDER, the node is created as <name>(1) — deduplicated=true, not an error. At the PROJECT ROOT auto-dedup does not work (host limitation): a taken name returns MODEL_CREATE_FAILED — pick another name or create in a subfolder. Other model types (road, rail, culvert...) are created from the Robur UI."""
        cleaned_type = (model_type or "").strip()
        if not cleaned_type:
            raise ToolError("'model_type' must be a non-empty string.")
        folder = folder_pathid.strip() if isinstance(folder_pathid, str) and folder_pathid.strip() else None
        name = preferred_name.strip() if isinstance(preferred_name, str) and preferred_name.strip() else None
        log.info("robur_create_model type=%s folder=%s", cleaned_type, folder)
        return _call(
            bridge,
            "execute",
            idempotent=False,
            read_timeout=PROJECT_READ_TIMEOUT,
            uid="bridge_project_create_model",
            args=[folder, cleaned_type, name],
            timeout_ms=PROJECT_TIMEOUT_MS,
        )

    @mcp.tool()
    def robur_create_folder(
        name: Annotated[str, Field(description="Folder name to create.")],
        parent_pathid: Annotated[
            str | None,
            Field(description="Parent folder pathid from robur_list_models. Omit to create in the project root."),
        ] = None,
    ) -> dict[str, Any]:
        """Creates a folder node in the open project tree. Idempotent: an existing folder with the same name in the same parent is returned with existing=true instead of duplicating."""
        cleaned = (name or "").strip()
        if not cleaned:
            raise ToolError("'name' must be a non-empty string.")
        parent = parent_pathid.strip() if isinstance(parent_pathid, str) and parent_pathid.strip() else None
        log.info("robur_create_folder name=%s parent=%s", cleaned, parent)
        return _call(
            bridge,
            "execute",
            idempotent=True,
            read_timeout=PROJECT_READ_TIMEOUT,
            uid="bridge_project_create_folder",
            args=[parent, cleaned],
            timeout_ms=PROJECT_TIMEOUT_MS,
        )

    return mcp


# Модуль-уровневые объекты нужны для `mcp run` / `mcp dev`; подключение к Pipe при создании не выполняется.
_client = PipeBridgeClient.from_env()
mcp = build_server(_client)


def _resolve_pipe_target(parser: argparse.ArgumentParser, options: argparse.Namespace) -> None:
    """ТЗ v0.4.6 W12: --pid/--pipe взаимоисключающие (add_mutually_exclusive_group);
    --pid обязан быть положительным (0 давал False и молча игнорировался, -1 уходил в
    поиск трубы \\\\.\\pipe\\-1). Вынесено из main() для unit-тестов (v0.4.6-fix)."""
    if options.pid is not None:
        if options.pid <= 0:
            parser.error("--pid must be positive")
        _client.explicit_pipe = str(options.pid)
    elif options.pipe:
        _client.explicit_pipe = options.pipe


def main() -> None:
    parser = argparse.ArgumentParser(description="Robur MCP server (STDIO)")
    pipe_group = parser.add_mutually_exclusive_group()
    pipe_group.add_argument("--pid", type=int, help="PID запущенного Robur (альтернатива --pipe)")
    pipe_group.add_argument("--pipe", help="Имя Pipe моста (по умолчанию: переменная ROBUR_MCP_PIPE, затем реестр экземпляров)")
    options = parser.parse_args()
    _resolve_pipe_target(parser, options)

    logging.basicConfig(
        level=os.environ.get("ROBUR_MCP_LOG", "INFO"),
        stream=sys.stderr,
        format="%(asctime)s %(name)s %(levelname)s %(message)s",
    )
    mcp.run()  # STDIO по умолчанию


if __name__ == "__main__":
    main()
