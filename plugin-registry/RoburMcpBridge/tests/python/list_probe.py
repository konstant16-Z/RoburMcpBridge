from robur_mcp.bridge_client import PipeBridgeClient

client = PipeBridgeClient.from_env()
resp = client.call("list_commands", read_timeout=65)
result = resp.get("result") or {}
commands = result.get("commands") or []
print("total:", result.get("total"), "count:", len(commands), "source:", result.get("source"),
      "truncated:", result.get("truncated"), "warnings:", result.get("warnings"))
# О1: команды — объекты {uid, assembly, allowed}; допускаем и старый строковый формат
uids = [c.get("uid") if isinstance(c, dict) else c for c in commands]
print("bridge in list:", [u for u in uids if "bridge" in u.lower()][:10])
print("first 5:", commands[:5])
not_allowed = [c.get("uid") for c in commands if isinstance(c, dict) and not c.get("allowed")]
print("not allowed (первые 5):", not_allowed[:5], "всего:", len(not_allowed))
