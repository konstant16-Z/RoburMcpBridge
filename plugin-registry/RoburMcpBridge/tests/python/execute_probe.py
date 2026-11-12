import sys

from robur_mcp.bridge_client import PipeBridgeClient, BridgeRejected, BridgeUnavailable

client = PipeBridgeClient.from_env()

for uid in ("updategui", "bridge_status", "definitely_not_a_command"):
    try:
        resp = client.call("execute", uid=uid, args=[])
        print("OK  ", uid, "->", str(resp.get("result"))[:160], "state=", resp.get("executionState"))
    except BridgeRejected as exc:
        print("REJ ", uid, "->", exc.code, "|", exc.message[:120])
    except BridgeUnavailable as exc:
        print("UNAV", uid, "->", exc)
