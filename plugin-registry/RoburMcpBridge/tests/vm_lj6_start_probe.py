# -*- coding: utf-8 -*-
"""LJ6 фаза A: async create → дождаться RUNNING → сохранить jobId (kill последует извне)."""
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from pipe_integration_client import PipeClient, load_instances, pid_alive  # noqa: E402


def main() -> int:
    instances = [i for i in load_instances() if pid_alive(int(i.get("pid", 0)))]
    if not instances:
        print("NOT_RUN: no live instance")
        return 2
    client = PipeClient(instances[0].get("pipeName"))
    t0 = time.time()
    resp = client.call({
        "protocolVersion": 1,
        "requestId": "lj6-%d" % int(t0),
        "action": "execute",
        "uid": "bridge_project_create",
        "args": ["mcp-lj6"],
        "async": True,
    })
    print("start:", json.dumps(resp, ensure_ascii=False))
    if resp.get("status") != "ok":
        return 1
    job_id = resp["result"]["jobId"]
    state = None
    for _ in range(20):
        time.sleep(1)
        r = client.call({
            "protocolVersion": 1,
            "requestId": "lj6p-%d" % int(time.time() * 1000),
            "action": "job_status",
            "jobId": job_id,
        })
        state = (r.get("result") or {}).get("state")
        print("pre-kill poll:", state, (r.get("result") or {}).get("elapsedMs"))
        if state in ("RUNNING", "DONE", "ERROR"):
            break
    with open(r"C:\mcp_install\lj6_jobid.txt", "w") as f:
        f.write(job_id)
    print("jobId saved:", job_id, "| state at kill:", state)
    return 0 if state == "RUNNING" else 1


if __name__ == "__main__":
    sys.exit(main())
