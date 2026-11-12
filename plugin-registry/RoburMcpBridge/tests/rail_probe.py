# rail_probe.py - version-compatibility probe for RoburMcpBridge on an older
# Robur variant (Rail). Self-contained: imports PipeClient / pick_instance from
# pipe_integration_client.py in the same directory. ASCII-only output so the
# probe survives cp1252 guest consoles without -X utf8.
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from pipe_integration_client import PipeClient, pick_instance  # noqa: E402


def frame(rid, **kw):
    d = {"protocolVersion": 1, "requestId": rid}
    d.update(kw)
    return d


def main():
    inst = pick_instance(None, None)
    if inst is None:
        print("NOT_RUN: no live bridge instance in registry")
        return 2
    print("instance: pid=%s pipe=%s bridgeVersion=%s protocol=%s" % (
        inst.get("pid"), inst.get("pipeName"),
        inst.get("bridgeVersion"), inst.get("protocolVersion")))

    client = PipeClient(inst["pipeName"])
    failures = []

    def expect(cond, msg):
        print(("PASS  " if cond else "FAIL  ") + msg)
        if not cond:
            failures.append(msg)

    try:
        # 1. ping / handshake
        r = client.call(frame("rail-ping", action="ping"))
        expect(r.get("status") == "ok" and (r.get("result") or {}).get("message") == "pong",
               "ping -> pong (protocol handshake works)")

        # 2. version
        r = client.call(frame("rail-ver", action="version"))
        print("info    version action = %s" % (r.get("result") or {}).get("version"))

        # 3. list_commands (host Plugins.GetTasks("functions"))
        r = client.call(frame("rail-list", action="list_commands"))
        res = r.get("result") or {}
        cmds = res.get("commands") or []
        uids = [c.get("uid") if isinstance(c, dict) else c for c in cmds]
        bridge_uids = [u for u in uids if isinstance(u, str) and u.startswith("bridge_")]
        allowed = [c.get("uid") for c in cmds if isinstance(c, dict) and c.get("allowed")]
        print("info    list_commands: total=%s returned=%s source=%s truncated=%s" % (
            res.get("total"), len(cmds), res.get("source"), res.get("truncated")))
        print("info    bridge_* uids: %s" % bridge_uids)
        print("info    updategui in list: %s; allowed count: %s" % (
            "updategui" in uids, len(allowed)))
        expect(r.get("status") == "ok" and len(cmds) > 0,
               "list_commands returns commands (GetTasks works)")

        # 4. execute updategui (UI thread via ISynchronizeInvoke.BeginInvoke)
        r = client.call(frame("rail-upd", action="execute", uid="updategui", args=[]))
        print("info    updategui: status=%s executionState=%s error=%s" % (
            r.get("status"), r.get("executionState"), r.get("error")))
        expect(r.get("status") == "ok",
               "execute updategui -> ok (UiDispatcher BeginInvoke works)")

        # 5. bridge_env (GetAvailableModelTypes / InstalledTemplatePath)
        r = client.call(frame("rail-env", action="execute", uid="bridge_env", args=[]))
        if r.get("status") == "ok":
            env = r.get("result") or {}
            if isinstance(env, dict):
                print("info    bridge_env keys=%s" % sorted(env.keys()))
                print("info    bridge_env: modelTypes=%s templates=%s" % (
                    len(env.get("modelTypes") or []), len(env.get("templates") or [])))
            expect(True, "execute bridge_env -> ok (ApplicationHost API works)")
        else:
            err = r.get("error") or {}
            print("info    bridge_env error: %s | %s" % (err.get("code"), (err.get("message") or "")[:200]))
            expect(False, "execute bridge_env -> ok (ApplicationHost API works)")

        # 6. classifier: failing host command -> wrapper prefix "Plugin executing exception:"
        r = client.call(frame("rail-fail", action="execute", uid="select_smdx_value", args=[]))
        code = (r.get("error") or {}).get("code")
        msg = (r.get("error") or {}).get("message") or ""
        print("info    select_smdx_value(no args): code=%s message=%s" % (code, msg[:160]))
        if code == "PLUGIN_EXECUTION_FAILED":
            print("PASS    classifier: PLUGIN_EXECUTION_FAILED (wrapper prefix recognized)")
        elif code == "COMMAND_NOT_FOUND":
            print("WARN    select_smdx_value absent on this platform (host cmd set differs)")
        else:
            print("WARN    unexpected code=%s (record for report)" % code)

        # 7. allowlist enforcement (default deny)
        r = client.call(frame("rail-notal", action="execute", uid="no_such_cmd_xyz", args=[]))
        expect((r.get("error") or {}).get("code") == "NOT_ALLOWED",
               "unknown uid not in allowlist -> NOT_ALLOWED")

        # 8. args shape validation (B8)
        r = client.call(frame("rail-badargs", action="execute", uid="bridge_status", args="oops"))
        expect((r.get("error") or {}).get("code") == "INVALID_ARGS",
               "args as string -> INVALID_ARGS")
    finally:
        client.close()

    print("")
    if failures:
        print("FAILED: %d check(s)" % len(failures))
        for f in failures:
            print("  - " + f)
        return 1
    print("RAIL PROBE PASSED")
    return 0


if __name__ == "__main__":
    sys.exit(main())
