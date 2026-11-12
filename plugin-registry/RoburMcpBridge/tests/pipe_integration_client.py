"""
Интеграционный клиент RoburMcpBridge (A1).

Формат обмена — message-based Named Pipe, БЕЗ '\n':
  * сервер создаёт пайп с PipeTransmissionMode.Message;
  * клиент переводит свой конец в PIPE_READMODE_MESSAGE;
  * одно сообщение = один WriteFile / один ReadFile (до IsMessageComplete).

Discovery — через реестр экземпляров:
  %LOCALAPPDATA%\\Topomatic\\RoburMcpBridge\\instances\\<pid>.json

Использование:
  python pipe_integration_client.py                # найти живой экземпляр по реестру
  python pipe_integration_client.py --pipe <name>  # подключиться к конкретному пайпу
  python pipe_integration_client.py --pid 1234

Коды возврата: 0 — всё прошло, 1 — провал, 2 — нет живого экземпляра (NOT_RUN).
"""

import ctypes
import ctypes.wintypes as wintypes
import glob
import json
import os
import sys
import time

k32 = ctypes.WinDLL("kernel32", use_last_error=True)

GENERIC_READ = 0x80000000
GENERIC_WRITE = 0x40000000
OPEN_EXISTING = 3
PIPE_READMODE_MESSAGE = 0x00000002
ERROR_MORE_DATA = 234
ERROR_BROKEN_PIPE = 109
ERROR_PIPE_BUSY = 231
INVALID_HANDLE_VALUE = ctypes.c_void_p(-1).value
MAX_MESSAGE = 1024 * 1024

k32.CreateFileW.restype = wintypes.HANDLE
k32.CreateFileW.argtypes = [
    wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p,
    wintypes.DWORD, wintypes.DWORD, wintypes.HANDLE,
]
k32.SetNamedPipeHandleState.argtypes = [
    wintypes.HANDLE, ctypes.POINTER(wintypes.DWORD),
    ctypes.c_void_p, ctypes.c_void_p,
]
k32.WriteFile.argtypes = [
    wintypes.HANDLE, ctypes.c_char_p, wintypes.DWORD,
    ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p,
]
k32.ReadFile.argtypes = [
    wintypes.HANDLE, ctypes.c_char_p, wintypes.DWORD,
    ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p,
]
k32.CloseHandle.argtypes = [wintypes.HANDLE]


class PipeClient(object):
    def __init__(self, pipe_name, timeout=5.0):
        self.pipe_name = pipe_name
        self.handle = None
        self.timeout = timeout
        self._connect(timeout)

    def _connect(self, timeout):
        path = r"\\.\pipe" + "\\" + self.pipe_name
        deadline = time.time() + timeout
        last_err = None
        while time.time() < deadline:
            h = k32.CreateFileW(path, GENERIC_READ | GENERIC_WRITE, 0, None,
                                OPEN_EXISTING, 0, None)
            if h not in (INVALID_HANDLE_VALUE, None):
                last_err = None
                break
            last_err = ctypes.get_last_error()
            if last_err in (ERROR_PIPE_BUSY, 2):  # busy / not created yet
                time.sleep(0.05)
                continue
            break
        if last_err is not None or h in (INVALID_HANDLE_VALUE, None):
            raise OSError("CreateFile failed for %s (winerror=%s)" % (path, last_err))

        mode = wintypes.DWORD(PIPE_READMODE_MESSAGE)
        if not k32.SetNamedPipeHandleState(h, ctypes.byref(mode), None, None):
            err = ctypes.get_last_error()
            k32.CloseHandle(h)
            raise OSError("SetNamedPipeHandleState(PIPE_READMODE_MESSAGE) failed: %s" % err)

        self.handle = h

    def send(self, payload):
        data = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        if len(data) > MAX_MESSAGE:
            # намеренно превышаем лимит: сервер обязан ответить FRAME_TOO_LARGE
            data = data + b" " * (MAX_MESSAGE + 64 - len(data))
        written = wintypes.DWORD(0)
        ok = k32.WriteFile(self.handle, data, len(data), ctypes.byref(written), None)
        if not ok:
            raise OSError("WriteFile failed: %s" % ctypes.get_last_error())

    def recv(self):
        buf = ctypes.create_string_buffer(65536)
        chunks = []
        total = 0
        while True:
            read = wintypes.DWORD(0)
            ok = k32.ReadFile(self.handle, buf, len(buf), ctypes.byref(read), None)
            if read.value:
                chunks.append(buf.raw[:read.value])
                total += read.value
            if ok:
                break
            err = ctypes.get_last_error()
            if err == ERROR_MORE_DATA:
                if total > MAX_MESSAGE:
                    raise OSError("response exceeds %d bytes" % MAX_MESSAGE)
                continue
            if err == ERROR_BROKEN_PIPE:
                raise OSError("pipe closed by server")
            raise OSError("ReadFile failed: %s" % err)
        return json.loads(b"".join(chunks).decode("utf-8"))

    def call(self, payload):
        # Б9 (вариант A): одно соединение = один запрос; мост сам отключается после
        # ответа (WaitForPipeDrain -> Disconnect), поэтому каждое обращение открывает
        # новый хэндл. Держать соединение open между call() нельзя: WriteFile вернёт 232.
        if self.handle is None:
            self._connect(self.timeout)
        try:
            self.send(payload)
            return self.recv()
        finally:
            self.close()

    def close(self):
        if self.handle:
            k32.CloseHandle(self.handle)
            self.handle = None


def registry_dir():
    return os.path.join(os.environ.get("LOCALAPPDATA", ""),
                        "Topomatic", "RoburMcpBridge", "instances")


def load_instances():
    result = []
    for path in glob.glob(os.path.join(registry_dir(), "*.json")):
        try:
            with open(path, "r", encoding="utf-8") as f:
                entry = json.load(f)
            entry["_path"] = path
            result.append(entry)
        except Exception as ex:
            print("WARN: битый registry-файл %s: %s" % (path, ex))
    return result


def pid_alive(pid):
    # OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION)
    k32.OpenProcess.restype = wintypes.HANDLE
    k32.OpenProcess.argtypes = [wintypes.DWORD, wintypes.BOOL, wintypes.DWORD]
    h = k32.OpenProcess(0x1000, False, int(pid))
    if not h:
        return False
    k32.CloseHandle(h)
    return True


def pick_instance(explicit_pipe, explicit_pid):
    if explicit_pipe:
        return {"pipeName": explicit_pipe, "pid": explicit_pid, "_path": None}

    instances = load_instances()
    if not instances:
        return None

    alive = [i for i in instances if pid_alive(i.get("pid", -1))]
    if explicit_pid is not None:
        alive = [i for i in alive if int(i.get("pid", -1)) == int(explicit_pid)]
    if not alive:
        return None

    alive.sort(key=lambda i: i.get("pid", 0), reverse=True)
    return alive[0]


def expect(condition, message, failures):
    if condition:
        print("PASS  " + message)
    else:
        failures.append(message)
        print("FAIL  " + message)


def main():
    explicit_pipe = None
    explicit_pid = None
    args = sys.argv[1:]
    for i, a in enumerate(args):
        if a == "--pipe" and i + 1 < len(args):
            explicit_pipe = args[i + 1]
        if a == "--pid" and i + 1 < len(args):
            explicit_pid = int(args[i + 1])

    print("Registry: " + registry_dir())
    inst = pick_instance(explicit_pipe, explicit_pid)
    if inst is None:
        print("NOT_RUN: живых экземпляров Robur с мостом не найдено.")
        print("         Запустите Robur с RoburMcpBridge.plugin и откройте проект.")
        return 2

    print("Instance: pid=%s pipe=%s" % (inst.get("pid"), inst.get("pipeName")))
    if inst.get("bridgeVersion"):
        print("Bridge version: %s (protocol %s)" % (inst.get("bridgeVersion"), inst.get("protocolVersion")))

    failures = []
    client = PipeClient(inst["pipeName"])
    try:
        r = client.call({"protocolVersion": 1, "requestId": "a1-ping", "action": "ping"})
        expect(r.get("status") == "ok", "ping -> status ok", failures)
        expect(r.get("requestId") == "a1-ping", "ping -> requestId echo", failures)
        expect((r.get("result") or {}).get("message") == "pong", "ping -> pong", failures)

        r = client.call({"protocolVersion": 1, "requestId": "a1-version", "action": "version"})
        expect(r.get("status") == "ok", "version -> status ok", failures)
        print("       version = %s" % (r.get("result") or {}).get("version"))

        # Б9 (вариант A): каждый запрос в новом соединении — requestId не должен съезжать
        r = client.call({"protocolVersion": 1, "requestId": "a1-ping-2", "action": "ping"})
        expect(r.get("requestId") == "a1-ping-2", "повторный запрос в новом соединении (Б9)", failures)

        r = client.call({"protocolVersion": 1, "requestId": "a1-list", "action": "list_commands"})
        expect(r.get("status") == "ok", "list_commands -> status ok", failures)
        cmds = (r.get("result") or {}).get("commands") or []
        source = (r.get("result") or {}).get("source")
        print("       list_commands: %d шт., source=%s" % (len(cmds), source))
        if cmds:
            uids = [c.get("uid") if isinstance(c, dict) else c for c in cmds[:5]]
            print("       первые: %s" % ", ".join(uids))
        expect(all("." not in (c.get("uid") if isinstance(c, dict) else c) for c in cmds[:20]),
               "list_commands возвращает UID, а не имена сборок", failures)

        r = client.call({"protocolVersion": 1, "requestId": "a1-badargs", "action": "execute",
                         "uid": "bridge_status", "args": "oops"})
        expect((r.get("error") or {}).get("code") == "INVALID_ARGS",
               "execute с args-строкой -> INVALID_ARGS", failures)

        r = client.call({"protocolVersion": 1, "requestId": "a1-status", "action": "execute",
                         "uid": "bridge_status"})
        print("       bridge_status -> status=%s state=%s" % (r.get("status"), (r.get("result") or {})))

        # H3: кадр больше 1 MiB -> FRAME_TOO_LARGE и закрытие соединения
        print("       отправка кадра > 1 MiB ...")
        if client.handle is None:
            client._connect(client.timeout)
        client.send({"protocolVersion": 1, "action": "ping", "padding": "x" * (MAX_MESSAGE + 1024)})
        try:
            r = client.recv()
            code = (r.get("error") or {}).get("code")
            expect(code == "FRAME_TOO_LARGE", "кадр > MaxMessageBytes -> FRAME_TOO_LARGE", failures)
        except OSError as ex:
            failures.append("кадр > MaxMessageBytes: соединение закрыто без ответа (%s)" % ex)
            print("FAIL  кадр > MaxMessageBytes: %s" % ex)
    finally:
        client.close()

    print("")
    if failures:
        print("FAILED: %d проверок" % len(failures))
        for f in failures:
            print("  - " + f)
        return 1
    print("A1 pipe-проверки PASSED")
    return 0


if __name__ == "__main__":
    sys.exit(main())
