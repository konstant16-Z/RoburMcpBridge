"""
Проба async bridge_project_create для fresh-install VM (шаг 7 плана ТЗ_037 §4.1).
Самодостаточна: только ctypes/stdlib, без robur_mcp и pywin32.

Запуск: python vm_async_create_probe.py [имя_проекта]
  * обнаружение экземпляра — реестр %LOCALAPPDATA%\\Topomatic\\RoburMcpBridge\\instances
  * execute async:true -> {jobId, state:QUEUED}; замер времени ответа
  * опрос job_status раз в 2 c до DONE/ERROR (лимит 300 c)
  * печать финального кадра и elapsedMs
Коды возврата: 0 — DONE, 1 — провал, 2 — нет живого экземпляра.
"""
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from pipe_integration_client import PipeClient, load_instances, pid_alive, registry_dir


def main() -> int:
    instances = load_instances()
    live = [i for i in instances if pid_alive(int(i.get("pid", 0)))]
    if not live:
        print("NOT_RUN: нет живого экземпляра моста в", registry_dir())
        return 2

    inst = live[0]
    pipe_name = inst.get("pipeName")
    print("Instance: pid=%s pipe=%s" % (inst.get("pid"), pipe_name))

    client = PipeClient(pipe_name)
    name = sys.argv[1] if len(sys.argv) > 1 else "mcp-fresh-vm"

    t0 = time.time()
    resp = client.call({
        "protocolVersion": 1,
        "requestId": "vmfresh-%d" % int(t0),
        "action": "execute",
        "uid": "bridge_project_create",
        "args": [name],
        "async": True,
    })
    start_ms = (time.time() - t0) * 1000.0
    print("execute async ответ за %.0f мс:" % start_ms)
    print(json.dumps(resp, ensure_ascii=False))

    if resp.get("status") != "ok":
        print("FAILED: async старт не вернул ok")
        return 1
    job_id = (resp.get("result") or {}).get("jobId")
    if not job_id:
        print("FAILED: jobId отсутствует")
        return 1

    deadline = time.time() + 300
    final = None
    while time.time() < deadline:
        time.sleep(2)
        r = client.call({
            "protocolVersion": 1,
            "requestId": "vmpoll-%d" % int(time.time() * 1000),
            "action": "job_status",
            "jobId": job_id,
        })
        state = (r.get("result") or {}).get("state")
        print("poll: state=%s elapsedMs=%s" % (state, (r.get("result") or {}).get("elapsedMs")))
        if state in ("DONE", "ERROR"):
            final = r
            break

    if final is None:
        print("FAILED: таймаут 300 с — state не DONE/ERROR (см. PROTOCOL.md «Зависание в UI»)")
        return 1

    print("Финальный кадр:")
    print(json.dumps(final, ensure_ascii=False))
    return 0 if (final.get("result") or {}).get("state") == "DONE" else 1


if __name__ == "__main__":
    sys.exit(main())
