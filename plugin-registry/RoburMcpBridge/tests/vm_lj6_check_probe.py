# -*- coding: utf-8 -*-
"""LJ6 фаза B: после kill+restart Robur — job_status(старый jobId) → ожидаем JOB_NOT_FOUND."""
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from pipe_integration_client import PipeClient, load_instances, pid_alive  # noqa: E402


def main() -> int:
    with open(r"C:\mcp_install\lj6_jobid.txt") as f:
        job_id = f.read().strip()
    instances = [i for i in load_instances() if pid_alive(int(i.get("pid", 0)))]
    if not instances:
        print("VERDICT: no live instance - cannot check")
        return 2
    client = PipeClient(instances[0].get("pipeName"))
    r = client.call({
        "protocolVersion": 1,
        "requestId": "lj6c-1",
        "action": "job_status",
        "jobId": job_id,
    })
    print("job_status:", json.dumps(r, ensure_ascii=False))
    code = (r.get("error") or {}).get("code")
    print("VERDICT:", "PASSED (JOB_NOT_FOUND - jobs die with the process)" if code == "JOB_NOT_FOUND"
          else "FAILED (code=%s)" % code)
    return 0 if code == "JOB_NOT_FOUND" else 1


if __name__ == "__main__":
    sys.exit(main())
