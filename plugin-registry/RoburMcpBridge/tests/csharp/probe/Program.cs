// ProtocolProbe — реальные проверки протокола RoburMcpBridge без запуска Robur.
// Грузит собранную RoburMcpBridge.dll и вызывает приватные статические методы
// BridgeServer.HandleRequest / BridgeServer.SanitizeResult через рефлексию.
//
// Запуск:  dotnet run --project tests/csharp/probe -- <путь к RoburMcpBridge.dll>
// Код возврата: 0 — все проверки прошли, 1 — есть провалы.

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

internal static class ProtocolProbe
{
    private static int _passed;
    private static int _failed;
    private static MethodInfo _handleRequest;
    private static MethodInfo _sanitizeResult;

    private static int Main(string[] args)
    {
        string dllPath = args.Length > 0
            ? args[0]
            : Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                @"..\..\..\..\..\..\..\Development\Out\Bin\RoburMcpBridge.dll"));

        if (!File.Exists(dllPath))
        {
            Console.Error.WriteLine("FAIL: сборка не найдена: " + dllPath);
            return 1;
        }

        Console.WriteLine("Probe assembly: " + dllPath);
        Assembly asm = Assembly.LoadFrom(dllPath);
        Console.WriteLine("Loaded: " + asm.GetName().Name + " " + asm.GetName().Version);

        Type bridge = asm.GetType("RoburMcpBridge.BridgeServer", true);
        _handleRequest = bridge.GetMethod("HandleRequest", BindingFlags.NonPublic | BindingFlags.Static);
        _sanitizeResult = bridge.GetMethod("SanitizeResult", BindingFlags.NonPublic | BindingFlags.Static);

        if (_handleRequest == null || _sanitizeResult == null)
        {
            Console.Error.WriteLine("FAIL: не найдены HandleRequest/SanitizeResult");
            return 1;
        }

        // --- Протокол ---
        var ping = Send("{\"protocolVersion\":1,\"requestId\":\"r1\",\"action\":\"ping\"}");
        Check("ping.status == ok", Str(ping, "status") == "ok");
        Check("ping.protocolVersion == 1", Num(ping, "protocolVersion") == 1);
        Check("ping.requestId эхо", Str(ping, "requestId") == "r1");
        Check("ping.result.message == pong", Str((Dictionary<string, object>)ping["result"], "message") == "pong");
        var pingResult = (Dictionary<string, object>)ping["result"];
        Check("ping.result.pid — число", Num(pingResult, "pid") > 0);
        Check("ping.result.bridgeVersion == 0.3.2", Str(pingResult, "bridgeVersion") == "0.3.2");
        Check("ping.result.capabilities содержит execute",
            Flatten(pingResult).Contains("\"execute\""));

        var version = Send("{\"action\":\"version\"}");
        Check("version.result.version == 0.3.2",
            Str((Dictionary<string, object>)version["result"], "version") == "0.3.2");
        Check("version.result.bridgeVersion == 0.3.2",
            Str((Dictionary<string, object>)version["result"], "bridgeVersion") == "0.3.2");

        var badJson = Send("{ this is not json");
        Check("invalid json -> INVALID_JSON", Str(Err(badJson), "code") == "INVALID_JSON");
        Check("error.diagnostic присутствует и false", Err(badJson).ContainsKey("diagnostic") && !(bool)Err(badJson)["diagnostic"]);

        var badProto = Send("{\"protocolVersion\":2,\"action\":\"ping\"}");
        Check("protocolVersion 2 -> PROTOCOL_VERSION_MISMATCH",
            Str(Err(badProto), "code") == "PROTOCOL_VERSION_MISMATCH");

        var badProtoType = Send("{\"protocolVersion\":\"one\",\"action\":\"ping\"}");
        Check("protocolVersion не число -> INVALID_JSON",
            Str(Err(badProtoType), "code") == "INVALID_JSON");

        var unknown = Send("{\"action\":\"no_such_action\"}");
        Check("unknown action -> UNKNOWN_ACTION", Str(Err(unknown), "code") == "UNKNOWN_ACTION");

        // M2: V1-совместимость удалена
        var v1 = Send("{\"method\":\"ping\"}");
        Check("method:ping больше не работает (M2)", Str(Err(v1), "code") == "UNKNOWN_ACTION");

        // --- execute: валидация ---
        var noUid = Send("{\"action\":\"execute\"}");
        Check("execute без uid -> INVALID_REQUEST", Str(Err(noUid), "code") == "INVALID_REQUEST");

        var v1Uid = Send("{\"action\":\"execute\",\"command\":\"updategui\"}");
        Check("command:... больше не работает (M2)", Str(Err(v1Uid), "code") == "INVALID_REQUEST");

        var badArgs = Send("{\"action\":\"execute\",\"uid\":\"x\",\"args\":\"not-an-array\"}");
        Check("args не массив -> INVALID_ARGS", Str(Err(badArgs), "code") == "INVALID_ARGS");

        var tooMany = Send("{\"action\":\"execute\",\"uid\":\"x\",\"args\":[" + Repeat("\"a\"", 65) + "]}");
        Check("65 args -> TOO_MANY_ARGS", Str(Err(tooMany), "code") == "TOO_MANY_ARGS");

        // M1: args необязателен + JSON-массив (object[]) принимается.
        // Без Robur ожидаем BRIDGE_UNAVAILABLE, но НЕ INVALID_ARGS.
        var noArgs = Send("{\"action\":\"execute\",\"uid\":\"updategui\"}");
        string noArgsCode = Str(Err(noArgs), "code");
        Check("execute без args не даёт INVALID_ARGS (M1)", noArgsCode != "INVALID_ARGS");
        Check("execute без args -> BRIDGE_UNAVAILABLE вне Robur", noArgsCode == "BRIDGE_UNAVAILABLE");

        var arrayArgs = Send("{\"action\":\"execute\",\"uid\":\"updategui\",\"args\":[1,\"two\",true]}");
        Check("JSON-массив args принимается (object[])", Str(Err(arrayArgs), "code") == "BRIDGE_UNAVAILABLE");

        // H4: diagnostic=false не должен светить stack trace
        var noDiag = Send("{\"action\":\"execute\",\"uid\":\"updategui\"}");
        string noDiagMsg = Str(Err(noDiag), "message");
        Check("diagnostic=false: нет stack trace", noDiagMsg.IndexOf("   at ", StringComparison.Ordinal) < 0);
        Check("diagnostic=false: короткое сообщение", noDiagMsg.Length < 200);

        var diag = Send("{\"action\":\"execute\",\"uid\":\"updategui\",\"diagnostic\":true}");
        string diagMsg = Str(Err(diag), "message");
        Check("diagnostic=true помечает ответ", diagMsg.Contains("[diagnostic: true]"));
        Check("error.diagnostic == true при diagnostic=true", Err(diag).ContainsKey("diagnostic") && (bool)Err(diag)["diagnostic"]);

        // --- B2: SanitizeResult ---
        Check("sanitize: DateTime -> ISO-8601",
            (string)Sanitize(new DateTime(2026, 11, 10, 12, 0, 0, DateTimeKind.Utc)) ==
            "2026-11-10T12:00:00.0000000Z");

        Check("sanitize: Guid -> D-формат",
            (string)Sanitize(Guid.Parse("11111111-2222-3333-4444-555555555555")) ==
            "11111111-2222-3333-4444-555555555555");

        Check("sanitize: enum -> имя", (string)Sanitize(DayOfWeek.Monday) == "Monday");
        Check("sanitize: NaN -> строка", (string)Sanitize(double.NaN) == "NaN");
        Check("sanitize: byte[] -> Base64", (string)Sanitize(new byte[] { 1, 2, 3 }) == "AQID");

        var cyclic = new Dictionary<string, object>();
        cyclic["self"] = cyclic;
        Check("sanitize: цикл -> [Cyclic Reference]",
            Flatten(Sanitize(cyclic)).Contains("[Cyclic Reference]"));

        object deep = "leaf";
        for (int i = 0; i < 20; i++) deep = new Dictionary<string, object> { { "n", deep } };
        Check("sanitize: глубина -> [Max Depth Reached]",
            Flatten(Sanitize(deep)).Contains("[Max Depth Reached]"));

        var huge = new object[6000];
        for (int i = 0; i < huge.Length; i++) huge[i] = i;
        Check("sanitize: массив > лимита -> [Array Truncated]",
            (string)Sanitize(huge) == "[Array Truncated]");

        // Глобальный бюджет: 3000 маленьких списков по 4 элемента = 12000 > 5000
        var manyLists = new List<object>();
        for (int i = 0; i < 3000; i++)
        {
            manyLists.Add(new List<object> { 1, 2, 3, 4 });
        }
        Check("sanitize: глобальный бюджет -> [Truncated]",
            Flatten(Sanitize(manyLists)).Contains("[Truncated]"));

        Check("sanitize: неизвестный тип -> unsupported",
            Flatten(Sanitize(new ProbeUnknown())).Contains("\"serializationStatus\": \"unsupported\"")
            || Flatten(Sanitize(new ProbeUnknown())).Contains("unsupported"));

        Console.WriteLine();
        Console.WriteLine("--- Живой пайп (K1/H3) ---");
        MethodInfo processClient = bridge.GetMethod("ProcessClientAsync", BindingFlags.NonPublic | BindingFlags.Static);
        Check("live pipe: ProcessClientAsync найден", processClient != null);
        if (processClient != null) RunPipeTests(processClient);

        Console.WriteLine();
        Console.WriteLine("--- Реестр экземпляров (E1-E5) ---");
        RunRegistryTests(asm.GetType("RoburMcpBridge.RegistryManager", true));

        Console.WriteLine();
        Console.WriteLine("--- R1: UiDispatcher (U1-U4) ---");
        RunDispatchTests(asm.GetType("RoburMcpBridge.UiDispatcher", true));

        Console.WriteLine();
        Console.WriteLine("PASSED: " + _passed + ", FAILED: " + _failed);
        return _failed == 0 ? 0 : 1;
    }

    private sealed class ProbeUnknown
    {
        public int Value = 7;
    }

    private static string Repeat(string s, int n)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(s);
        }
        return sb.ToString();
    }

    private static object Sanitize(object value)
    {
        return _sanitizeResult.Invoke(null, new object[] { value });
    }

    private static string Flatten(object value)
    {
        JavaScriptSerializer serializer = new JavaScriptSerializer();
        serializer.RecursionLimit = 64;
        return serializer.Serialize(value);
    }

    private static Dictionary<string, object> Send(string json)
    {
        string response = (string)_handleRequest.Invoke(null, new object[] { json, CancellationToken.None });
        JavaScriptSerializer serializer = new JavaScriptSerializer();
        return serializer.Deserialize<Dictionary<string, object>>(response);
    }

    private static Dictionary<string, object> Err(Dictionary<string, object> response)
    {
        object err;
        if (response.TryGetValue("error", out err) && err is Dictionary<string, object>)
        {
            return (Dictionary<string, object>)err;
        }
        return new Dictionary<string, object>();
    }

    private static string Str(Dictionary<string, object> d, string key)
    {
        object v;
        return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
    }

    private static double Num(Dictionary<string, object> d, string key)
    {
        object v;
        return d.TryGetValue(key, out v) && v != null ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : double.NaN;
    }

    // ---------- R1: UiDispatcher ----------

    private static void RunDispatchTests(Type dispatcher)
    {
        MethodInfo post = null;
        foreach (MethodInfo m in dispatcher.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
        {
            ParameterInfo[] ps = m.GetParameters();
            if (m.Name == "Post" && ps.Length == 4 && ps[0].ParameterType == typeof(ISynchronizeInvoke))
            {
                post = m;
                break;
            }
        }

        Check("R1: UiDispatcher.Post(ISynchronizeInvoke,...) найден", post != null);
        if (post == null) return;

        CancellationToken none = CancellationToken.None;

        // U1: нормальный маршалинг
        FakeSync sync = new FakeSync();
        bool ran = false;
        object status = null;
        Task pump = Task.Run(() => { Thread.Sleep(150); sync.PumpOne(); });
        try
        {
            status = post.Invoke(null, new object[] { sync, new Action(() => { ran = true; }), 3000, none });
        }
        catch (Exception ex)
        {
            Check("U1: Post без исключения: " + ex.GetType().Name, false);
            return;
        }
        pump.Wait(5000);
        Check("U1: статус COMPLETED", Convert.ToString(status) == "COMPLETED");
        Check("U1: делегат выполнен", ran);

        // U2: поздний делегат — SKIPPED (работа не выполняется)
        FakeSync sync2 = new FakeSync();
        bool lateRan = false;
        object status2 = post.Invoke(null, new object[] { sync2, new Action(() => { lateRan = true; }), 150, none });
        Check("U2: статус TIMED_OUT_NOT_STARTED", Convert.ToString(status2) == "TIMED_OUT_NOT_STARTED");
        sync2.PumpOne();
        Check("U2: поздний делегат не выполнил работу", !lateRan);

        // U3: отмена до старта
        FakeSync sync3 = new FakeSync();
        bool cancelRan = false;
        CancellationTokenSource cts = new CancellationTokenSource();
        cts.Cancel();
        bool canceledThrown = false;
        try
        {
            post.Invoke(null, new object[] { sync3, new Action(() => { cancelRan = true; }), 3000, cts.Token });
        }
        catch (TargetInvocationException tie)
        {
            canceledThrown = tie.InnerException is OperationCanceledException;
        }
        sync3.PumpOne();
        Check("U3: отмена -> OperationCanceledException", canceledThrown);
        Check("U3: при отмене работа не выполнена", !cancelRan);

        // U4: исключение делегата пробрасывается, состояние не ломается
        FakeSync sync4 = new FakeSync();
        bool u4Thrown = false;
        Task pump4 = Task.Run(() => { Thread.Sleep(150); sync4.PumpOne(); });
        try
        {
            post.Invoke(null, new object[] { sync4, new Action(() => { throw new InvalidOperationException("boom"); }), 3000, none });
        }
        catch (TargetInvocationException tie)
        {
            u4Thrown = tie.InnerException is InvalidOperationException && tie.InnerException.Message == "boom";
            Check("U4: исходное исключение без обёртки", tie.InnerException != null && tie.InnerException.InnerException == null);
        }
        pump4.Wait(5000);
        Check("U4: исключение делегата проброшено", u4Thrown);
    }

    private sealed class FakeSync : ISynchronizeInvoke
    {
        private readonly Queue<KeyValuePair<Delegate, object[]>> _queue = new Queue<KeyValuePair<Delegate, object[]>>();

        public bool InvokeRequired { get { return true; } }

        public IAsyncResult BeginInvoke(Delegate method, object[] args)
        {
            lock (_queue) _queue.Enqueue(new KeyValuePair<Delegate, object[]>(method, args));
            return new FakeAsync();
        }

        public object EndInvoke(IAsyncResult result) { return null; }

        public object Invoke(Delegate method, object[] args) { return method.DynamicInvoke(args); }

        public void PumpOne()
        {
            KeyValuePair<Delegate, object[]> item;
            lock (_queue)
            {
                if (_queue.Count == 0) return;
                item = _queue.Dequeue();
            }
            item.Key.DynamicInvoke(item.Value);
        }
    }

    private sealed class FakeAsync : IAsyncResult
    {
        public object AsyncState { get { return null; } }
        public WaitHandle AsyncWaitHandle { get { return new ManualResetEvent(false); } }
        public bool CompletedSynchronously { get { return false; } }
        public bool IsCompleted { get { return false; } }
    }

    private static void Check(string name, bool ok)
    {
        if (ok)
        {
            _passed++;
            Console.WriteLine("PASS  " + name);
        }
        else
        {
            _failed++;
            Console.WriteLine("FAIL  " + name);
        }
    }

    // ---------- Живой пайп: настоящий ProcessClientAsync ----------

    private static void RunPipeTests(MethodInfo processClient)
    {
        string pipeName = "Topomatic.RoburMcpBridge.Probe." + Process.GetCurrentProcess().Id + ".v1";
        CancellationTokenSource cts = new CancellationTokenSource();
        NamedPipeServerStream server = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Message,
            PipeOptions.Asynchronous,
            4096,
            4096);

        Task session = null;

        try
        {
            using (NamedPipeClientStream client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
            {
                // Ждёт соединения сам ProcessClientAsync (WaitClientConnection), поэтому клиент
                // подключается после запуска сессии, без внешнего WaitForConnectionAsync.
                session = (Task)processClient.Invoke(null, new object[] { server, cts.Token });

                try { client.Connect(5000); } catch { }
                Check("live pipe: клиент подключился", client.IsConnected);
                if (!client.IsConnected)
                {
                    return;
                }

                // Без ReadMode=Message свойство IsMessageComplete бросает InvalidOperationException.
                client.ReadMode = PipeTransmissionMode.Message;
                Check("live pipe: клиент в режиме Message", client.ReadMode == PipeTransmissionMode.Message);

                // 1) Одно сообщение 100 КБ: сервер обязан собрать его из нескольких Read
                //    по IsMessageComplete, без '\n' и без обрезания.
                string pad = new string('x', 100000);
                string big = "{\"protocolVersion\":1,\"requestId\":\"big\",\"action\":\"ping\",\"pad\":\"" + pad + "\"}";
                if (!WriteMessage(client, big))
                {
                    Check("live pipe: сообщение 100 КБ записано", false);
                }
                else
                {
                    string resp = ReadMessage(client, 15000);
                    Check("live pipe: сообщение 100 КБ собрано из нескольких Read",
                        resp != null && Str(Parse(resp), "status") == "ok" && Str(Parse(resp), "requestId") == "big");
                }

                // 2) Два запроса в одном соединении (без переоткрытия).
                WriteMessage(client, "{\"protocolVersion\":1,\"requestId\":\"m1\",\"action\":\"ping\"}");
                string r1 = ReadMessage(client, 10000);
                WriteMessage(client, "{\"protocolVersion\":1,\"requestId\":\"m2\",\"action\":\"version\"}");
                string r2 = ReadMessage(client, 10000);
                Check("live pipe: 2 сообщения подряд в одном соединении",
                    r1 != null && r2 != null
                    && Str(Parse(r1), "requestId") == "m1"
                    && Str(Parse(r2), "requestId") == "m2");

                // 3) Ответ не содержит '\n' (message framing).
                Check("live pipe: ответ без '\\n'", r2 != null && r2.IndexOf('\n') < 0 && r2.IndexOf('\r') < 0);

                // 4) FRAME_TOO_LARGE: > MaxMessageBytes (1 048 576).
                string huge = "{\"protocolVersion\":1,\"action\":\"ping\",\"pad\":\"" + new string('y', 1100000) + "\"}";
                if (!WriteMessage(client, huge))
                {
                    Check("live pipe: слишком большое сообщение отправлено", false);
                }
                else
                {
                    string resp = ReadMessage(client, 30000);
                    Check("live pipe: >1 МБ -> FRAME_TOO_LARGE",
                        resp != null && Str(Err(Parse(resp)), "code") == "FRAME_TOO_LARGE");
                    Check("live pipe: после FRAME_TOO_LARGE соединение закрыто",
                        !client.IsConnected || ReadMessage(client, 3000) == null);
                }
            }
        }
        finally
        {
            try { cts.Cancel(); } catch { }
            if (session != null)
            {
                try { session.Wait(5000); } catch { /* уже проверено ниже */ }
                Check("live pipe: ProcessClientAsync завершился без ошибок", session.IsCompleted && !session.IsFaulted);
            }
            try { server.Dispose(); } catch { }
        }
    }

    private static bool WriteMessage(Stream stream, string json)
    {
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            Task t = Task.Run(() =>
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            });
            return t.Wait(30000);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string ReadMessage(Stream stream, int timeoutMs)
    {
        try
        {
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[64 * 1024];

            while (true)
            {
                Task<int> read = stream.ReadAsync(buf, 0, buf.Length);
                if (!read.Wait(timeoutMs)) return null;
                int n = read.Result;
                if (n <= 0) return ms.Length == 0 ? null : Encoding.UTF8.GetString(ms.ToArray());
                ms.Write(buf, 0, n);

                NamedPipeClientStream npc = stream as NamedPipeClientStream;
                if (npc == null) break;
                if (npc.IsMessageComplete) break;
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }
        catch (Exception ex)
        {
            Console.WriteLine("      [dbg] ReadMessage: " + ex.GetType().Name + ": " + ex.Message);
            return null;
        }
    }

    private static Dictionary<string, object> Parse(string json)
    {
        JavaScriptSerializer serializer = new JavaScriptSerializer();
        return serializer.Deserialize<Dictionary<string, object>>(json);
    }

    // ---------- Реестр экземпляров ----------

    private static void RunRegistryTests(Type registry)
    {
        MethodInfo publish = registry.GetMethod("PublishEntry", BindingFlags.Public | BindingFlags.Static);
        MethodInfo unpublish = registry.GetMethod("UnpublishEntry", BindingFlags.Public | BindingFlags.Static);
        MethodInfo registryPath = registry.GetMethod("GetRegistryPath", BindingFlags.NonPublic | BindingFlags.Static);

        if (publish == null || unpublish == null || registryPath == null)
        {
            Check("registry: методы RegistryManager доступны", false);
            return;
        }

        int pid = Process.GetCurrentProcess().Id;
        string path = (string)registryPath.Invoke(null, null);
        string dir = Path.GetDirectoryName(path);

        Check("E1: путь — %LOCALAPPDATA%\\Topomatic\\RoburMcpBridge\\instances",
            string.Equals(dir,
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Topomatic", "RoburMcpBridge", "instances"),
                StringComparison.OrdinalIgnoreCase));
        Check("E1: имя файла — <pid>.json", string.Equals(Path.GetFileName(path), pid + ".json"));

        publish.Invoke(null, null);

        Check("E1: публикация создала файл", File.Exists(path));

        Dictionary<string, object> entry = null;
        try
        {
            entry = Parse(File.ReadAllText(path, Encoding.UTF8));
        }
        catch { }

        Check("E2: поля pid/pipeName/processStartTimeUtc/protocolVersion",
            entry != null
            && Str(entry, "pid") == pid.ToString(CultureInfo.InvariantCulture)
            && !string.IsNullOrEmpty(Str(entry, "pipeName"))
            && !string.IsNullOrEmpty(Str(entry, "processStartTimeUtc"))
            && Str(entry, "protocolVersion") == "1");

        Check("E3: pipeName содержит pid и версию .v1",
            entry != null
            && Str(entry, "pipeName").Contains("." + pid + ".")
            && Str(entry, "pipeName").EndsWith(".v1"));

        DateTime startTime;
        Check("E3: processStartTimeUtc — валидный ISO-8601 UTC",
            entry != null
            && DateTime.TryParse(Str(entry, "processStartTimeUtc"), CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out startTime)
            && Math.Abs((DateTime.UtcNow - startTime.ToUniversalTime()).TotalSeconds) < 300);

        // E4: живая запись не удаляется сборщиком мусора
        MethodInfo cleanup = registry.GetMethod("CleanupDeadEntries", BindingFlags.NonPublic | BindingFlags.Static);
        if (cleanup != null)
        {
            cleanup.Invoke(null, null);
            Check("E4: CleanupDeadEntries не удаляет живой экземпляр", File.Exists(path));
        }

        unpublish.Invoke(null, null);
        Check("E5: UnpublishEntry удаляет файл", !File.Exists(path));

        // E4b: мёртвый pid удаляется
        string deadPath = Path.Combine(dir, "999999.json");
        try
        {
            File.WriteAllText(deadPath, "{\"pid\":999999,\"processStartTimeUtc\":\"2001-01-01T00:00:00.0000000Z\"}", Encoding.UTF8);
            if (cleanup != null) cleanup.Invoke(null, null);
            Check("E4b: запись с мёртвым pid удалена", !File.Exists(deadPath));
        }
        catch (Exception)
        {
            Check("E4b: запись с мёртвым pid удалена", false);
        }

        // E4c: повреждённый JSON переименовывается, а не удаляется
        try
        {
            File.WriteAllText(deadPath, "{ broken json", Encoding.UTF8);
            if (cleanup != null) cleanup.Invoke(null, null);
            Check("E4c: повреждённый JSON переименован в .corrupt.*",
                !File.Exists(deadPath) && Directory.GetFiles(dir, "999999.json.corrupt.*").Length > 0);
        }
        catch (Exception)
        {
            Check("E4c: повреждённый JSON переименован в .corrupt.*", false);
        }
        finally
        {
            foreach (string f in Directory.GetFiles(dir, "999999.json*")) File.Delete(f);
        }
    }
}

