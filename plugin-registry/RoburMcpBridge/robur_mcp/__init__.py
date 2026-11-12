"""Robur MCP: внешний MCP-сервер и клиент внутреннего Pipe-протокола RoburMcpBridge.

Запуск: python -m robur_mcp.server [--pipe ИМЯ]
"""

from .bridge_client import (
    BridgeAmbiguous,
    BridgeClient,
    BridgeOutcomeUnknown,
    BridgeProtocolError,
    BridgeRejected,
    BridgeUnavailable,
    PipeBridgeClient,
)

__all__ = [
    "BridgeAmbiguous",
    "BridgeClient",
    "BridgeOutcomeUnknown",
    "BridgeProtocolError",
    "BridgeRejected",
    "BridgeUnavailable",
    "PipeBridgeClient",
]
