// RoburMcpBridge — BridgeServer (v0.4.6; pipe-сервер: протокол v1, санитайзер, классификатор, async-задачи, реестр-цикл)
using System.IO;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Text;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Topomatic.ApplicationPlatform;



namespace RoburMcpBridge
{
    internal enum TaskExecutionState { QUEUED, RUNNING, COMPLETED, FAILED, SKIPPED }
    internal enum ClientWaitState
    {
        PENDING, RETURNED,
        TIMED_OUT_NOT_STARTED, TIMED_OUT_RUNNING,
        COMPLETED_AFTER_TIMEOUT, CLIENT_DISCONNECTED
    }


    internal static class BridgeServer
    {
        private static readonly object Sync = new object();
        private static Thread _bootstrapThread;
        private static CancellationTokenSource _cts;
        private static NamedPipeServerStream _activePipe;
        private static volatile string _state = "stopped";
        private static bool _exitHooked;
        // Б1: Interlocked-гейт занятости execute (0 = свободно, 1 = команда выполняется)
        private static int _executeBusy;

        // v0.3.6: реестр async-задач. job_status читает отсюда напрямую (без UiDispatcher,
        // без _executeBusy). Очистка — ленивая в job_status: завершённые живут AsyncJobTtlMs.
        internal static readonly ConcurrentDictionary<string, AsyncJobState> AsyncJobs =
            new ConcurrentDictionary<string, AsyncJobState>(StringComparer.Ordinal);

        public static string State { get { return _state; } }

        public static void Start()
        {
            lock (Sync)
            {
                BridgeLog.Info("start requested; alive=" + (_bootstrapThread != null && _bootstrapThread.IsAlive) + "; state=" + _state);
                if (_bootstrapThread != null && _bootstrapThread.IsAlive)
                {
                    return;
                }

                _cts = new CancellationTokenSource();
                _state = "starting";
                CancellationToken token = _cts.Token;
                CancellationTokenSource bootstrappingCts = _cts;
                _bootstrapThread = new Thread(() => BootstrapAndServe(token, bootstrappingCts));
                _bootstrapThread.IsBackground = true;
                _bootstrapThread.Name = "RoburMcpBootstrap";

                if (!_exitHooked)
                {
                    AppDomain.CurrentDomain.ProcessExit += (s, e) =>
                    {
                        // Отладка Dispose-пути: видно в bridge.log, отработал ли fallback
                        BridgeLog.Info("ProcessExit -> BridgeServer.Stop");
                        Stop();
                    };
                    _exitHooked = true;
                }

                _bootstrapThread.Start();

                // Код загружен -> удаляем кэш регистрации, чтобы и следующий старт
                // Robur грузил сборку (иначе Initialize/bridge_start не вызовутся).
                PluginCache.InvalidateOnce();
            }
        }

        public static void Stop()
        {
            // ТЗ v0.4.4 M-5: lock не держится во время Join (lock-inversion), _cts
            // обнуляется/Dispose под lock, UnpublishEntry — после завершения потока
            // и только если ЭТОТ поток всё ещё числится (гонка с быстрым рестартом
            // не удаляет <pid>.json нового экземпляра).
            Thread thread;
            CancellationTokenSource cts;
            lock (Sync)
            {
                thread = _bootstrapThread;
                cts = _cts;
                _cts = null;

                try { cts?.Cancel(); } catch { }
                try { _activePipe?.Close(); } catch { }
                _state = "stopped";
            }

            // ТЗ v0.4.6 CRITICAL 1: если поток НЕ завершился за 3000 мс (длинный
            // синхронный Execute в UI) — НЕ dispose cts и НЕ сбрасывать _bootstrapThread:
            // живой ServerLoopAsync обращается к token (CreateLinkedTokenSource,
            // Task.Delay, token.Register) и упал бы с ObjectDisposedException, а
            // повторный Start() запустил бы второй ServerLoopAsync на том же пайпе.
            bool exited = true;
            if (thread != null && thread != Thread.CurrentThread && thread.IsAlive)
            {
                try { exited = thread.Join(3000); } catch { exited = !thread.IsAlive; }
            }

            if (exited)
            {
                // ТЗ v0.4.6-fix SMELL 5: cts диспозится ЕДИНСТВЕННЫМ владельцем —
                // finally BootstrapAndServe (поток гарантированно стартовал); Stop
                // только unpublish + null
                lock (Sync)
                {
                    if (_bootstrapThread == thread)
                    {
                        RegistryManager.UnpublishEntry();
                        _bootstrapThread = null;
                    }
                }
            }

            // Уже после остановки: путь сборки известен всегда, кэш можно удалить.
            PluginCache.DeleteNow();
        }

        private static void BootstrapAndServe(CancellationToken token, CancellationTokenSource cts)
        {
            try
            {
                BridgeLog.Info("bootstrap: start");
                bool ready = WaitForUiReady(BridgeConfig.UiReadyTimeoutMs, token);
                BridgeLog.Info("bootstrap: ui ready=" + ready);
                if (!ready || token.IsCancellationRequested)
                {
                    _state = "failed_ui_not_ready";
                    return;
                }

                // Сначала создаем пайп, потом публикуем реестр
                // (Реализация ServerLoopAsync)
                _state = "running";
                BridgeLog.Info("bootstrap: server loop");
                ServerLoopAsync(token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                _state = "stopped";
                BridgeLog.Info("bootstrap: canceled");
            }
            catch (Exception ex)
            {
                _state = "failed";
                BridgeLog.Error("bootstrap", ex);
            }
            finally
            {
                // Реестр не должен переживать остановленный мост (ghost <pid>.json).
                // ТЗ v0.4.4 M-5: очистка только если ЭТОТ поток ещё числится — иначе
                // гонка с новым экземпляром (быстрый рестарт) удаляла его <pid>.json.
                lock (Sync)
                {
                    if (_bootstrapThread == Thread.CurrentThread)
                    {
                        RegistryManager.UnpublishEntry();
                        // ТЗ v0.4.6-fix SMELL 5: переживший Stop() поток сам снимает себя
                        // с учёта (иначе ссылка на мёртвый Thread висит до следующего Start)
                        _bootstrapThread = null;
                    }
                }
                if (token.IsCancellationRequested) _state = "stopped";

                // ТЗ v0.4.6-fix SMELL 5: cts диспозит ЕДИНСТВЕННЫЙ владелец — этот finally
                // (поток гарантированно стартовал; Stop dispose не делает)
                try { cts?.Dispose(); } catch { }
            }
        }

        private static bool WaitForUiReady(int timeoutMs, CancellationToken token)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs && !token.IsCancellationRequested)
            {
                try
                {
                    // ТЗ v0.4.6-fix CRITICAL 1: Post при остановке моста возвращает CANCELED
                    // (не бросает) — без явной проверки CANCELED каждый круг досыпал
                    // UiReadyRetryIntervalMs (500 мс) перед проверкой token
                    UiDispatchStatus readyStatus = UiDispatcher.Post(
                        delegate { }, BridgeConfig.UiReadyAttemptTimeoutMs, token);
                    if (readyStatus == UiDispatchStatus.COMPLETED)
                    {
                        UiDispatcher.MarkUiReady();
                        return true;
                    }
                    if (readyStatus == UiDispatchStatus.CANCELED)
                    {
                        return false;
                    }
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
                catch
                {
                    // Игнорируем временные ошибки готовности UI (v0.4.6-fix: восстановлено —
                    // «MainForm handle is not created yet» при раннем bridge_start ронял
                    // bootstrap, BridgeUnavailableException — транзиент)
                }

                // ТЗ v0.4.6-fix SMELL 7: WaitOne по token — отмена выходит немедленно,
                // не досыпая полные 500 мс
                if (token.WaitHandle.WaitOne(BridgeConfig.UiReadyRetryIntervalMs))
                {
                    return false;
                }
            }
            return false;
        }

        private static async Task ServerLoopAsync(CancellationToken token)
        {
            bool registryPublished = false;
            int registryPublishAttempts = 0;

            while (!token.IsCancellationRequested)
            {
                NamedPipeServerStream pipe = null;
                try
                {
                    PipeSecurity ps = new PipeSecurity();
                    // ТЗ v0.4.4 M-7: WindowsIdentity — IDisposable, оборачиваем в using
                    using (WindowsIdentity wi = WindowsIdentity.GetCurrent())
                    {
                        SecurityIdentifier sid = wi.User;
                        ps.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));
                    }
                    // Б7: сетевые клиенты не допускаются (NetworkSid Deny).
                    // WorldSid по этому пункту не добавляем.
                    SecurityIdentifier networkSid = new SecurityIdentifier(WellKnownSidType.NetworkSid, null);
                    ps.AddAccessRule(new PipeAccessRule(networkSid, PipeAccessRights.FullControl, AccessControlType.Deny));
                    pipe = new NamedPipeServerStream(
                        BridgeConfig.PipeName,
                        PipeDirection.InOut,
                        NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Message,
                        PipeOptions.Asynchronous,
                        4096,
                        4096,
                        ps
                    );

                    lock (Sync)
                    {
                        // v0.4.4-fix #5: Stop() мог отменить token между созданием пайпа и
                        // публикацией — не оставляем _activePipe на отменённом пайпе
                        if (token.IsCancellationRequested)
                        {
                            pipe.Dispose();
                            pipe = null;
                            break;
                        }

                        _activePipe = pipe;
                    }

                    // Запрет №22: реестр публикуется только ПОСЛЕ создания пайпа,
                    // иначе клиент увидит запись и получит "файл не найден" при подключении.
                    // ТЗ v0.4.0 H3: PublishEntry возвращает bool; при неудаче — burst-повторы
                    // (3 × 1 с) прямо здесь: без записи в реестре клиент не подключится, и
                    // следующая итерация цикла не наступит; далее повтор на каждой итерации.
                    if (!registryPublished)
                    {
                        if (registryPublishAttempts == 0)
                        {
                            BridgeLog.Info("pipe created: " + BridgeConfig.PipeName);
                        }

                        for (int attempt = 1; attempt <= 3 && !registryPublished; attempt++)
                        {
                            // v0.4.4-fix #5: при Stop() не публикуем запись в реестр —
                            // мёртвая запись вводила бы клиентов в заблуждение
                            if (token.IsCancellationRequested)
                            {
                                break;
                            }

                            registryPublishAttempts++;
                            registryPublished = RegistryManager.PublishEntry();
                            if (!registryPublished)
                            {
                                BridgeLog.Warn("registry publish failed (attempt " + registryPublishAttempts + ") — retrying in 1 s");
                                // ТЗ v0.4.4 M-7: await вместо sync-Wait (async-метод), с токеном
                                await Task.Delay(1000, token).ConfigureAwait(false);
                            }
                        }
                    }

                    var waitTask = Task.Factory.FromAsync(
                        pipe.BeginWaitForConnection,
                        pipe.EndWaitForConnection,
                        null
                    );

                    // ТЗ v0.4.1 H-пред (v0.4.0 H3, остаток): при неудачной публикации
                    // реестра burst-повторы конечны, а без записи в реестр клиент не
                    // подключится — цикл стоял бы на WaitForConnection навсегда. Таймаут
                    // ожидания возвращает управление в цикл: итерация повторит PublishEntry.
                    // ТЗ v0.4.4 M-7: связанный CTS — timeoutTask отменяется сразу после
                    // WhenAny (не висит на 30 с после подключения клиента)
                    using (CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        Task timeoutTask = Task.Delay(BridgeConfig.WaitForConnectionTimeoutMs, timeoutCts.Token);
                        Task completed = await Task.WhenAny(waitTask, timeoutTask).ConfigureAwait(false);
                        timeoutCts.Cancel();

                        if (completed != waitTask)
                        {
                            // таймаут: клиент не пришёл — закрываем пайп, цикл повторит
                            // публикацию и создаст новый пайп.
                            // ТЗ v0.4.2 L-1: сбрасываем _activePipe до continue (иначе ссылка
                            // на disposed pipe переживает итерацию); L-2: поглощаем waitTask
                            // (unobserved exception после Dispose пайпа).
                            if (!token.IsCancellationRequested && !registryPublished)
                            {
                                BridgeLog.Warn("no client within " + BridgeConfig.WaitForConnectionTimeoutMs +
                                    " ms — republishing registry on next iteration");
                            }
                            lock (Sync)
                            {
                                if (_activePipe == pipe)
                                {
                                    _activePipe = null;
                                }
                            }
                            try { pipe.Dispose(); } catch { }
                            try { await waitTask.ConfigureAwait(false); } catch { }
                            pipe = null;
                            if (token.IsCancellationRequested) break;
                            continue;
                        }
                    }

                    using (token.Register(() => { try { pipe.Close(); } catch { } }))
                    {
                        await waitTask.ConfigureAwait(false);
                    }

                    if (token.IsCancellationRequested) break;

                    // K2: клиент обслуживается последовательно, _activePipe сбрасывается
                    // в finally только после завершения сессии.
                    await ProcessClientAsync(pipe, token).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    if (pipe != null)
                    {
                        try { pipe.Dispose(); } catch { }
                    }
                    if (token.IsCancellationRequested) break;
                    BridgeLog.Error("ServerLoopAsync", ex);
                    try
                    {
                        await Task.Delay(500, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
                finally
                {
                    lock (Sync)
                    {
                        if (_activePipe == pipe)
                        {
                            _activePipe = null;
                        }
                    }
                }
            }
        }

        private static async Task ProcessClientAsync(NamedPipeServerStream pipe, CancellationToken token)
        {
            using (pipe)
            {
                try
                {
                    // Если метод вызван до подключения клиента (автономный вызов/тесты),
                    // дожидаемся соединения. В ServerLoopAsync труба уже подключена.
                    if (!pipe.IsConnected)
                    {
                        try
                        {
                            await Task.Factory.FromAsync(
                                pipe.BeginWaitForConnection,
                                pipe.EndWaitForConnection,
                                null).ConfigureAwait(false);
                        }
                        catch (InvalidOperationException)
                        {
                            // Клиент успел подключиться между проверкой и ожиданием.
                            if (!pipe.IsConnected) throw;
                        }
                    }

                    // K1/H3: сообщение собирается целиком. Граница сообщения — IsMessageComplete
                    // (режим PipeTransmissionMode.Message), а не '\n' и не размер одного Read.
                    byte[] chunk = new byte[64 * 1024];

                    while (!token.IsCancellationRequested)
                    {
                        string reqJson;
                        // ТЗ v0.4.4 M-7: MemoryStream — IDisposable
                        using (MemoryStream ms = new MemoryStream())
                        {
                        bool tooLarge = false;

                        while (true)
                        {
                            int bytesRead = await pipe.ReadAsync(chunk, 0, chunk.Length, token).ConfigureAwait(false);
                            if (bytesRead <= 0)
                            {
                                // Клиент закрыл соединение
                                return;
                            }

                            if (!tooLarge && ms.Length + bytesRead > BridgeConfig.MaxMessageBytes)
                            {
                                // H3: остаток кадра не вычитываем — сразу ответ и закрытие,
                                // иначе сервер читает мегабайты впустую (и держит клиента).
                                tooLarge = true;
                                ms.SetLength(0);
                                break;
                            }

                            ms.Write(chunk, 0, bytesRead);

                            bool complete;
                            try
                            {
                                complete = pipe.IsMessageComplete;
                            }
                            catch (IOException)
                            {
                                return;
                            }

                            if (complete) break;
                        }

                        // H3: превышение лимита — структурный ответ и закрытие соединения
                        if (tooLarge)
                        {
                            string frameError = BuildErrorResponse(
                                "FRAME_TOO_LARGE",
                                "FrameTooLarge",
                                "Request exceeds " + BridgeConfig.MaxMessageBytes + " bytes",
                                null);
                            byte[] frameBytes = BridgeConfig.Utf8.GetBytes(frameError);
                            await pipe.WriteAsync(frameBytes, 0, frameBytes.Length, token).ConfigureAwait(false);
                            await pipe.FlushAsync(token).ConfigureAwait(false);
                            return;
                        }

                        reqJson = BridgeConfig.Utf8.GetString(ms.ToArray()).Trim(' ', '\t', '\r', '\n', '\uFEFF');

                        }
                        if (reqJson.Length == 0) continue;

                        string responseJson;
                        try
                        {
                            responseJson = HandleRequest(reqJson, token);
                        }
                        // ТЗ v0.4.6-fix W2: остановку моста (list_commands пробрасывает OCE)
                        // не превращаем в INTERNAL_ERROR с requestId: null — выходим по
                        // отмене на pipe.WriteAsync
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            // M3: не оставляем unobserved task exception
                            BridgeLog.Error("HandleRequest", ex);
                            responseJson = BuildErrorResponse(
                                "INTERNAL_ERROR",
                                "InternalError",
                                "Internal bridge error while handling request",
                                null);
                        }

                        byte[] respBytes = BridgeConfig.Utf8.GetBytes(responseJson);
                        await pipe.WriteAsync(respBytes, 0, respBytes.Length, token).ConfigureAwait(false);
                        await pipe.FlushAsync(token).ConfigureAwait(false);

                        // Б9 (вариант A): один запрос = одно соединение.
                        // ТЗ v0.4.6 W5: WaitForPipeDrain() удалён — синхронный FlushFileBuffers
                        // без таймаута в async Task ставил весь пайп-сервер навечно, если
                        // клиент не вычитал ответ (локальный DoS); после FlushAsync и
                        // закрытия серверного handle клиент дочитывает из буфера канала.
                        return;
                    }
                }
                catch (OperationCanceledException)
                {
                    // Штатная остановка моста
                }
                catch (IOException)
                {
                    // Клиент отключился (CLIENT_DISCONNECTED)
                }
                catch (Exception ex)
                {
                    BridgeLog.Error("ProcessClientAsync", ex);
                }
            }
        }

        private static string BuildErrorResponse(string code, string type, string message, object requestId, bool diagnostic = false, string executionState = null)
        {
            // Б6: лимиты заданы фабрикой; полезная нагрузка ошибки плоская — сбой здесь практический
            // невозможен, а защитный fallback делал бы рекурсию BuildErrorResponse.
            JavaScriptSerializer serializer = BridgeJson.CreateSerializer();
            return serializer.Serialize(new Dictionary<string, object>
            {
                { "protocolVersion", BridgeConfig.ProtocolVersion },
                { "requestId", requestId },
                { "status", "error" },
                {
                    "error", new Dictionary<string, object>
                    {
                        { "code", code },
                        { "type", type },
                        { "message", message },
                        { "diagnostic", diagnostic }
                    }
                },
                { "result", null },
                { "executionState", executionState }
            });
        }

        // v0.3.9 (ТЗ_039 §3): точный type для структурированных кодов bridge-команд —
        // один маппинг для sync- и async-веток execute вместо дублированных тернарников.
        /// <summary>
        /// ТЗ v0.4.6-fix CRITICAL 1: строгая целочисленность (int/long) для
        /// protocolVersion/timeoutMs — Convert.ToInt32 принимал bool/string/дробные.
        /// Вынесен в internal static для unit-тестов без зависимости от allowlist.
        /// </summary>
        internal static bool IsStrictInteger(object raw)
        {
            return raw is int || raw is long;
        }

        /// <summary>
        /// ТЗ v0.4.6-fix (аудит раунд 3): валидация timeoutMs (тип + диапазон) вынесена
        /// из HandleRequest в internal static — unit-тесты без зависимости от allowlist
        /// (гейт Allowlist.Load стоит до проверки timeoutMs). Возвращает null при
        /// валидном значении (requested заполнен), иначе — текст ошибки для INVALID_ARGS.
        /// </summary>
        internal static string ValidateTimeoutMs(object rawTimeout, out int requested)
        {
            requested = BridgeConfig.ExecuteTimeoutMs;
            if (!IsStrictInteger(rawTimeout))
            {
                return "timeoutMs must be an integer";
            }
            int parsed;
            try
            {
                parsed = Convert.ToInt32(rawTimeout, CultureInfo.InvariantCulture);
            }
            catch (Exception)
            {
                return "timeoutMs must be an integer";
            }
            if (parsed < 1000 || parsed > BridgeConfig.MaxExecuteTimeoutMs)
            {
                return "timeoutMs must be between 1000 and " + BridgeConfig.MaxExecuteTimeoutMs;
            }
            requested = parsed;
            return null;
        }

        private static string ErrorTypeForCode(string code)
        {
            switch (code)
            {
                case "PROJECT_NOT_FOUND": return "ProjectNotFound";
                case "PROJECT_NOT_OPENED": return "ProjectNotOpened";
                case "PROJECT_OPEN_FAILED": return "ProjectOpenFailed";      // ТЗ v0.4.0 M4
                case "PROJECT_CREATE_FAILED": return "ProjectCreateFailed";  // ТЗ v0.4.0 M4
                case "PROJECT_NOT_TRUSTED": return "ProjectNotTrusted";      // ТЗ v0.4.0 L3
                case "PROJECT_FOLDER_CONFLICT": return "ProjectFolderConflict"; // ТЗ v0.4.1 M-8
                case "PATH_TOO_LONG": return "PathTooLong";                  // ТЗ v0.4.1 H-5
                case "PROJECT_CLOSE_FAILED": return "ProjectCloseFailed"; // v0.4.3
                case "ITEM_NOT_FOUND": return "ItemNotFound";
                case "ITEM_AMBIGUOUS": return "ItemAmbiguous";
                case "ACTIVATE_FAILED": return "ActivateFailed";             // ТЗ v0.4.0 M5
                case "SAVE_FAILED": return "SaveFailed";
                case "MODEL_CREATE_FAILED": return "ModelCreateFailed";
                case "UI_BUSY": return "UiBusy";                             // ТЗ v0.4.0 M9
                case "INVALID_ARGS": return "InvalidArguments";              // ТЗ v0.4.5 L-2
                case "BRIDGE_UNAVAILABLE": return "BridgeUnavailable";       // ТЗ v0.4.5 L-2
                default: return "CommandError";
            }
        }

        /// <summary>
        /// ТЗ v0.4.4 M-1: сериализация job_status вынесена из HandleRequest — State
        /// читается один раз (Volatile.Read) вместо 4 независимых чтений (гонка
        /// Queued→Running→Done давала разорванные поля), сериализация обёрнута в
        /// try/catch: переполнение MaxJsonLength раньше возвращало INTERNAL_ERROR
        /// с requestId: null.
        /// </summary>
        internal static string SerializeJobStatus(AsyncJobState job, object reqIdObj, DateTime nowUtc, bool diagnostic)
        {
            // State всегда пишется Interlocked.Exchange (барьер есть) — CS0420 шумовой
#pragma warning disable CS0420
            int state = Volatile.Read(ref job.State);
#pragma warning restore CS0420
            long elapsedMs = (long)((state >= AsyncJobState.Done ? job.CompletedUtc : nowUtc) - job.StartedUtc).TotalMilliseconds;
            if (elapsedMs < 0) elapsedMs = 0;

            object jobResult;
            string jobExecState;
            if (state == AsyncJobState.Queued || state == AsyncJobState.Running)
            {
                jobResult = new Dictionary<string, object>
                {
                    { "state", state == AsyncJobState.Queued ? "QUEUED" : "RUNNING" },
                    { "startedUtc", job.StartedUtc.ToString("o", CultureInfo.InvariantCulture) },
                    { "elapsedMs", elapsedMs }
                };
                jobExecState = state == AsyncJobState.Running ? "TIMED_OUT_RUNNING" : null;
            }
            else if (state >= AsyncJobState.Done)
            {
                jobResult = new Dictionary<string, object>
                {
                    { "state", state == AsyncJobState.Done ? "DONE" : "ERROR" },
                    { "envelope", job.Envelope },
                    { "code", job.ErrorCode },
                    { "type", job.ErrorType },
                    { "message", job.ErrorMessage },
                    { "elapsedMs", elapsedMs }
                };
                // ТЗ v0.4.6 CRITICAL 2 + v0.4.6-fix CRITICAL 2: executionState из
                // job.ExecutionState; State == Done считается COMPLETED всегда (legacy/
                // дефолт ExecutionState == -1 — например, unit-фикстуры — не должен
                // давать FAILED), sanitizer-сбой при реально выполненной команде
                // (State == Error + ExecCompleted) тоже COMPLETED
                jobExecState = (state == AsyncJobState.Done || job.ExecutionState == AsyncJobState.ExecCompleted)
                    ? "COMPLETED"
                    : "FAILED";
            }
            else
            {
                jobResult = new Dictionary<string, object> { { "state", "QUEUED" } };
                jobExecState = null;
            }

            try
            {
                return BridgeJson.Serialize(new Dictionary<string, object>
                {
                    { "protocolVersion", BridgeConfig.ProtocolVersion },
                    { "requestId", reqIdObj },
                    { "status", "ok" },
                    { "error", null },
                    { "result", jobResult },
                    { "executionState", jobExecState }
                });
            }
            catch (Exception ex)
            {
                BridgeLog.Error("SerializeJobStatus", ex);
                return BuildErrorResponse(
                    "RESULT_SERIALIZATION_FAILED",
                    "ResultSerializationFailed",
                    "Job result could not be serialized",
                    reqIdObj,
                    diagnostic,
                    jobExecState);
            }
        }

        private static string HandleRequest(string jsonLine, CancellationToken token)
        {
            // Б6: лимиты фабрики; RecursionLimit 100 — разбор запроса не должен падать на глубине.
            JavaScriptSerializer serializer = BridgeJson.CreateSerializer();

            // Б8: различаем невалидный JSON (INVALID_JSON) и корень не-объект (BAD_REQUEST).
            object parsed;
            try
            {
                parsed = serializer.DeserializeObject(jsonLine);
            }
            catch (Exception)
            {
                return BuildErrorResponse(
                    "INVALID_JSON",
                    "InvalidJson",
                    "Failed to parse JSON request",
                    null);
            }

            Dictionary<string, object> req = parsed as Dictionary<string, object>;
            if (req == null)
            {
                return BuildErrorResponse(
                    "BAD_REQUEST",
                    "BadRequest",
                    "Request root must be a JSON object",
                    null);
            }

            // Б8: requestId обязателен — непустая строка.
            object reqIdObj = req.ContainsKey("requestId") ? req["requestId"] : null;
            if (!(reqIdObj is string) || ((string)reqIdObj).Length == 0)
            {
                return BuildErrorResponse(
                    "BAD_REQUEST",
                    "BadRequest",
                    "requestId is required and must be a non-empty string",
                    null);
            }

            bool diagnostic = req.ContainsKey("diagnostic") && req["diagnostic"] is bool && (bool)req["diagnostic"];

            // Б8: protocolVersion обязателен — целое число.
            if (!req.ContainsKey("protocolVersion") || req["protocolVersion"] == null)
            {
                return BuildErrorResponse(
                    "BAD_REQUEST",
                    "BadRequest",
                    "protocolVersion is required",
                    reqIdObj,
                    diagnostic);
            }

            int protoVer;
            // ТЗ v0.4.6 CRITICAL 3: строгий тип — Convert.ToInt32 принимал bool/string/
            // дробные (Convert.ToInt32(true) == 1), ломая контракт; симметрично L-1 v0.4.5
            // на стороне Python
            object rawVer = req["protocolVersion"];
            if (!IsStrictInteger(rawVer))
            {
                return BuildErrorResponse(
                    "BAD_REQUEST",
                    "BadRequest",
                    "protocolVersion must be an integer",
                    reqIdObj,
                    diagnostic);
            }
            try
            {
                protoVer = Convert.ToInt32(rawVer, CultureInfo.InvariantCulture);
            }
            catch
            {
                return BuildErrorResponse(
                    "BAD_REQUEST",
                    "BadRequest",
                    "protocolVersion must be an integer",
                    reqIdObj,
                    diagnostic);
            }

            if (protoVer != BridgeConfig.ProtocolVersion)
            {
                return BuildErrorResponse(
                    "PROTOCOL_VERSION_MISMATCH",
                    "ProtocolVersionMismatch",
                    "Unsupported protocol version: " + protoVer,
                    reqIdObj,
                    diagnostic);
            }

            // M2: V1-совместимость (method/command) удалена полностью — только action/uid.
            // Б8: action обязателен — непустая строка; неизвестный обрабатывается в конце (UNKNOWN_ACTION).
            string action = req.ContainsKey("action") ? req["action"] as string : null;
            if (string.IsNullOrEmpty(action))
            {
                return BuildErrorResponse(
                    "BAD_REQUEST",
                    "BadRequest",
                    "action is required",
                    reqIdObj,
                    diagnostic);
            }

            if (action == "ping")
            {
                return serializer.Serialize(new Dictionary<string, object>
                {
                    { "protocolVersion", BridgeConfig.ProtocolVersion },
                    { "requestId", reqIdObj },
                    { "status", "ok" },
                    { "error", null },
                    {
                        "result", new Dictionary<string, object>
                        {
                            { "message", "pong" },
                            // ТЗ v0.4.6-fix SMELL 6: кешированный pid
                            { "pid", BridgeConfig.CurrentPid },
                            { "bridgeVersion", BridgeConfig.BridgeVersion },
                            { "protocolVersion", BridgeConfig.ProtocolVersion },
                            { "pipeName", BridgeConfig.PipeName },
                            // Q2 (аудит v0.3.9): capabilities — признак уровня фич, а не каталог
                            // команд (catalog = list_commands, source=registry). Добавлен флаг
                            // группы project_tools, чтобы агент не считал project_* недоступными.
                            { "capabilities", new string[] { "ping", "version", "list_commands", "execute", "job_status", "project_tools" } }
                        }
                    },
                    { "executionState", null }
                });
            }

            if (action == "version")
            {
                return serializer.Serialize(new Dictionary<string, object>
                {
                    { "protocolVersion", BridgeConfig.ProtocolVersion },
                    { "requestId", reqIdObj },
                    { "status", "ok" },
                    { "error", null },
                    {
                        "result", new Dictionary<string, object>
                        {
                            { "version", BridgeConfig.BridgeVersion },
                            { "bridgeVersion", BridgeConfig.BridgeVersion },
                            { "protocolVersion", BridgeConfig.ProtocolVersion },
                            // ТЗ v0.4.6-fix SMELL 6: кешированный pid
                            { "pid", BridgeConfig.CurrentPid },
                        }
                    },
                    { "executionState", null }
                });
            }

            if (action == "list_commands")
            {
                // C1 + О1: единственный источник — GetTasks("functions") в UI-потоке.
                // Fallback на JSON-кэши удалён (смешивал команды road/rail/pipes без разбора).
                List<KeyValuePair<string, string>> tasks = null;
                bool uiBusy = false;
                try
                {
                    tasks = UiDispatcher.Invoke(new Func<List<KeyValuePair<string, string>>>(() => {
                        IApplicationHost h = ApplicationHost.Current;
                        if (h == null || h.Plugins == null) return null;

                        KeyValuePair<string, string>[] raw = h.Plugins.GetTasks("functions");
                        if (raw == null) return null;

                        List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
                        foreach (KeyValuePair<string, string> t in raw)
                        {
                            // GetTasks возвращает KeyValuePair<assembly, uid> — нужен Value (uid)
                            if (!string.IsNullOrEmpty(t.Value))
                            {
                                list.Add(new KeyValuePair<string, string>(t.Key, t.Value));
                            }
                        }
                        return list;
                    }), BridgeConfig.CommandTimeoutMs, token);
                }
                // ТЗ v0.4.0 M9 + ТЗ v0.4.6-fix SMELL 6: BridgeUnavailableException (UI
                // занят/недоступен) и прочие сбои GetTasks ведут одинаково — честный
                // UI_BUSY вместо «пустого каталога»; OperationCanceledException (остановка
                // моста, из Invoke после v0.4.6-fix CRITICAL 1) не глотается; мёртвый
                // catch (TimeoutException) удалён — Invoke бросает BridgeUnavailableException
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    BridgeLog.Error("list_commands(runtime)", ex);
                    uiBusy = true;
                }

                if (uiBusy)
                {
                    return BuildErrorResponse(
                        "UI_BUSY",
                        "UiBusy",
                        "plugin registry is not reachable right now (UI thread busy or unavailable) — retry shortly",
                        reqIdObj,
                        diagnostic,
                        null);
                }

                HashSet<string> allow = Allowlist.Load();

                // Дедупликация по uid (первая сборка выигрывает) + детерминированный порядок:
                // сначала собственные команды моста, затем остальные по алфавиту.
                // Иначе хвост словаря (>3000 UID) прячет bridge_*.
                Dictionary<string, string> byUid = new Dictionary<string, string>(StringComparer.Ordinal);
                if (tasks != null)
                {
                    foreach (KeyValuePair<string, string> t in tasks)
                    {
                        if (!byUid.ContainsKey(t.Value)) byUid[t.Value] = t.Key;
                    }
                }

                // Снимок assembly делается ДО удаления собственных команд из словаря,
                // иначе у bridge_start/bridge_status в ответе assembly = null.
                Dictionary<string, string> assemblyByUid = new Dictionary<string, string>(byUid, StringComparer.Ordinal);

                List<string> ordered = new List<string>();
                foreach (string own in new string[] { "bridge_start", "bridge_status" })
                {
                    if (byUid.Remove(own)) ordered.Add(own);
                }

                List<string> rest = new List<string>(byUid.Keys);
                rest.Sort(StringComparer.Ordinal);
                // v0.3.5 (п.4): allowed=true первыми (по алфавиту), затем остальные —
                // allowlist-команды доступны клиенту даже при обрезке по MaxListedCommands.
                List<string> allowedFirst = new List<string>();
                List<string> notAllowed = new List<string>();
                foreach (string uidEntry in rest)
                {
                    if (allow.Contains(uidEntry)) allowedFirst.Add(uidEntry);
                    else notAllowed.Add(uidEntry);
                }
                ordered.AddRange(allowedFirst);
                ordered.AddRange(notAllowed);

                bool truncated = false;
                int total = ordered.Count;
                if (ordered.Count > BridgeConfig.MaxListedCommands)
                {
                    ordered = ordered.GetRange(0, BridgeConfig.MaxListedCommands);
                    truncated = true;
                }

                List<object> commands = new List<object>(ordered.Count);
                foreach (string uidEntry in ordered)
                {
                    string assembly;
                    assemblyByUid.TryGetValue(uidEntry, out assembly);
                    commands.Add(new Dictionary<string, object>
                    {
                        { "uid", uidEntry },
                        { "assembly", assembly },
                        { "allowed", allow.Contains(uidEntry) }
                    });
                }

                List<string> warnings = new List<string>();
                if (total == 0)
                {
                    warnings.Add("plugin registry is empty");
                }

                Dictionary<string, object> resultDict = new Dictionary<string, object>
                {
                    { "status", "ok" },
                    { "source", "registry" },
                    { "complete", !truncated },
                    { "executionAvailabilityVerified", false },
                    { "total", total },
                    { "count", commands.Count },
                    { "truncated", truncated },
                    { "warnings", warnings },
                    { "commands", commands }
                };

                // ТЗ v0.4.4 M-4: сериализация списка команд обёрнута в try/catch —
                // переполнение MaxJsonLength раньше давало INTERNAL_ERROR с requestId: null
                try
                {
                    return serializer.Serialize(new Dictionary<string, object>
                    {
                        { "protocolVersion", BridgeConfig.ProtocolVersion },
                        { "requestId", reqIdObj },
                        { "status", "ok" },
                        { "error", null },
                        { "result", resultDict },
                        { "executionState", null }
                    });
                }
                catch (Exception ex)
                {
                    BridgeLog.Error("list_commands serialize", ex);
                    return BuildErrorResponse(
                        "RESULT_SERIALIZATION_FAILED",
                        "ResultSerializationFailed",
                        "Command list could not be serialized",
                        reqIdObj,
                        diagnostic);
                }
            }

            if (action == "job_status")
            {
                // v0.3.6: start/poll — состояние async-задачи. Читает AsyncJobs напрямую:
                // без UiDispatcher и без _executeBusy (это не execute); sequential accept
                // (request-per-connection) обслуживает его короткими запросами, пока UI
                // занят длинной командой.
                string jobId = req.ContainsKey("jobId") ? req["jobId"] as string : null;
                if (string.IsNullOrEmpty(jobId))
                {
                    return BuildErrorResponse("BAD_REQUEST", "BadRequest", "jobId is required", reqIdObj, diagnostic);
                }

                // v0.3.7 (§3.2 ТЗ_037): TTL-очистка вынесена в CleanupExpiredJobs —
                // вызывается и здесь, и в StartAsyncJob (иначе при отсутствии опросов
                // AsyncJobs растёт бесконечно).
                DateTime nowUtc = DateTime.UtcNow;
                CleanupExpiredJobs(nowUtc);

                AsyncJobState job;
                if (!AsyncJobs.TryGetValue(jobId, out job))
                {
                    return BuildErrorResponse("JOB_NOT_FOUND", "JobNotFound", "unknown or expired jobId", reqIdObj, diagnostic);
                }

                // ТЗ v0.4.4 M-1: State читается ОДИН раз (Volatile.Read) — раньше 4
                // независимых чтения при переходе Queued→Running→Done давали разорванные
                // поля; сериализация обёрнута в try/catch (переполнение MaxJsonLength
                // возвращало INTERNAL_ERROR с requestId: null).
                return SerializeJobStatus(job, reqIdObj, nowUtc, diagnostic);
            }

            if (action == "execute")
            {
                // M2: V1-совместимость (command) удалена — только uid
                string uid = req.ContainsKey("uid") ? req["uid"] as string : null;
                if (string.IsNullOrEmpty(uid))
                {
                    // Б8: код INVALID_REQUEST удалён — только BAD_REQUEST
                    return BuildErrorResponse("BAD_REQUEST", "BadRequest", "uid is required", reqIdObj, diagnostic);
                }

                // О2: execute разрешён только для UID из allowlist.
                // v0.3.5 (п.5): путь allowlist не раскрываем (security — имя пользователя).
                if (!Allowlist.Load().Contains(uid))
                {
                    return BuildErrorResponse(
                        "NOT_ALLOWED",
                        "NotAllowed",
                        "command not in allowlist",
                        reqIdObj,
                        diagnostic);
                }

                // M1: args необязателен; отсутствие/null = пустой список.
                // JavaScriptSerializer отдаёт JSON-массив как object[], поэтому принимаем и Array.
                ArrayList argsList = new ArrayList();
                if (req.ContainsKey("args") && req["args"] != null)
                {
                    object rawArgs = req["args"];
                    if (rawArgs is ArrayList)
                    {
                        argsList = (ArrayList)rawArgs;
                    }
                    else if (rawArgs is Array)
                    {
                        argsList = new ArrayList((Array)rawArgs);
                    }
                    else
                    {
                        // ТЗ v0.4.4 L-6: diagnostic прокидывается и здесь
                        return BuildErrorResponse(
                            "INVALID_ARGS",
                            "InvalidArguments",
                            "Argument list must be an array",
                            reqIdObj,
                            diagnostic);
                    }
                }

                if (argsList.Count > BridgeConfig.MaxArgs)
                {
                    // ТЗ v0.4.4 L-6: diagnostic прокидывается и здесь
                    return BuildErrorResponse(
                        "TOO_MANY_ARGS",
                        "TooManyArguments",
                        "Arguments count exceeds limit of " + BridgeConfig.MaxArgs,
                        reqIdObj,
                        diagnostic);
                }

                // Б8: каждый элемент args — плоский скаляр; вложенные объекты/массивы → INVALID_ARGS.
                // JavaScriptSerializer даёт из JSON только перечисленные типы + ArrayList/Dictionary.
                object[] invokeArgs = new object[argsList.Count];
                for (int i = 0; i < argsList.Count; i++)
                {
                    object item = argsList[i];
                    if (item == null || item is string || item is bool || item is int || item is long || item is double || item is float)
                    {
                        invokeArgs[i] = item;
                        continue;
                    }
                    if (item is decimal)
                    {
                        // Б8: decimal приводится к double явно, не оставляем как decimal
                        invokeArgs[i] = (double)(decimal)item;
                        continue;
                    }
                        return BuildErrorResponse(
                        "INVALID_ARGS",
                        "InvalidArguments",
                        "args[" + i + "] must be a scalar (string, number, boolean or null); nested objects and arrays are rejected",
                        reqIdObj,
                        diagnostic);
                }

                // v0.3.6: async execute (start/poll). Немедленный ответ {jobId, state=QUEUED};
                // делегат ставится в UI-очередь без ожидания. BRIDGE_BUSY не используется:
                // async-задача не занимает гейт (sync execute по-прежнему доступен, UI
                // сериализует их естественным образом). timeoutMs для async игнорируется.
                bool isAsync = req.ContainsKey("async") && req["async"] is bool && (bool)req["async"];
                if (isAsync)
                {
                    return StartAsyncJob(reqIdObj, diagnostic, uid, invokeArgs, serializer);
                }

                // Таймаут можно поднять на один запрос (создание/открытие проекта
                // идёт дольше 60 с: распаковка шаблона + загрузка модели).
                int executeTimeoutMs = BridgeConfig.ExecuteTimeoutMs;
                if (req.ContainsKey("timeoutMs") && req["timeoutMs"] != null)
                {
                    // ТЗ v0.4.6-fix (аудит раунд 3): тип + диапазон — через internal
                    // ValidateTimeoutMs (unit без allowlist-зависимости)
                    string timeoutError = ValidateTimeoutMs(
                        req["timeoutMs"], out int requested);
                    if (timeoutError != null)
                    {
                        return BuildErrorResponse(
                            "INVALID_ARGS",
                            "InvalidArguments",
                            timeoutError,
                            reqIdObj,
                            diagnostic);
                    }

                    executeTimeoutMs = requested;
                }

                // B1 State machine & Execution (R1: без Task.Run, без EndInvoke)
                // Б1: Interlocked-гейт — один execute за раз; параллельный запрос → BRIDGE_BUSY
                // (safe-to-retry, клиент уже знает этот код). После TIMED_OUT_RUNNING гейт
                // освобождается: повтор всё равно запрещён контрактом ("не повторять"), а
                // вечно занятый гейт при зависшей команде блокировал бы мост навсегда.
                if (Interlocked.CompareExchange(ref _executeBusy, 1, 0) != 0)
                {
                    return BuildErrorResponse(
                        "BRIDGE_BUSY",
                        "BridgeBusy",
                        "Another command is currently executing; it is safe to retry later",
                        reqIdObj,
                        diagnostic);
                }

                TaskExecutionState taskState = TaskExecutionState.QUEUED;
                ClientWaitState clientState = ClientWaitState.PENDING;

                object rawResult = null;
                Exception executionEx = null;

                object[] executeResult = new object[1];
                try
                {
                    UiDispatchStatus status = UiDispatcher.Post(
                        () => {
                            IApplicationHost h = ApplicationHost.Current;
                            if (h == null || h.Plugins == null)
                            {
                                throw new BridgeUnavailableException("Plugins manager is not available");
                            }
                            executeResult[0] = h.Plugins.Execute(uid, invokeArgs);
                        },
                        executeTimeoutMs,
                        token);

                    switch (status)
                    {
                        case UiDispatchStatus.COMPLETED:
                            rawResult = executeResult[0];
                            taskState = TaskExecutionState.COMPLETED;
                            clientState = ClientWaitState.RETURNED;
                            break;

                        case UiDispatchStatus.TIMED_OUT_RUNNING:
                            taskState = TaskExecutionState.RUNNING;
                            clientState = ClientWaitState.TIMED_OUT_RUNNING;
                            executionEx = new TimeoutException(
                                "Command execution timed out after " + executeTimeoutMs + "ms");
                            break;

                        case UiDispatchStatus.TIMED_OUT_NOT_STARTED:
                            taskState = TaskExecutionState.QUEUED;
                            clientState = ClientWaitState.TIMED_OUT_NOT_STARTED;
                            executionEx = new TimeoutException(
                                "Command was not started within " + executeTimeoutMs + "ms");
                            break;

                        default:
                            taskState = TaskExecutionState.FAILED;
                            clientState = ClientWaitState.CLIENT_DISCONNECTED;
                            executionEx = new OperationCanceledException("Bridge is stopping");
                            break;
                    }
                }
                catch (Exception ex)
                {
                    executionEx = ex;
                    taskState = TaskExecutionState.FAILED;
                    clientState = ClientWaitState.RETURNED;
                }
                finally
                {
                    Interlocked.Exchange(ref _executeBusy, 0);
                }

                // B1: маппинг состояния; каждая ветка таймаута выставляет clientState явно.
                // ТЗ v0.4.0 L1: CLIENT_DISCONNECTED проверяется ДО FAILED — иначе ветка
                // default (клиент ушёл) репортилась как FAILED и была недостижима.
                string execStateStr;
                if (clientState == ClientWaitState.CLIENT_DISCONNECTED) execStateStr = "CLIENT_DISCONNECTED";
                else if (taskState == TaskExecutionState.COMPLETED) execStateStr = "COMPLETED";
                else if (taskState == TaskExecutionState.FAILED) execStateStr = "FAILED";
                else if (taskState == TaskExecutionState.QUEUED) execStateStr = "TIMED_OUT_NOT_STARTED";
                else if (taskState == TaskExecutionState.RUNNING) execStateStr = "TIMED_OUT_RUNNING";
                else execStateStr = "INTERNAL_ERROR";

                if (executionEx != null)
                {
                    // v0.3.7 (§3.1 ТЗ_037): inline-классификатор заменён вызовом общего
                    // ClassifyExecutionException (тот же порядок: MessageException →
                    // OperationCanceled → FileNotFound → ArgumentException-"not found" →
                    // обёртка Robur → Timeout → BridgeUnavailable → INTERNAL_ERROR).
                    // Б4: классификация строго по типу (с обходом базовых типов), без
                    // exMsg.Contains — любое совпадение подстроки даёт ложный код.
                    string code;
                    string type;
                    string message;
                    ClassifyExecutionException(executionEx, uid, out code, out type, out message);
                    if (diagnostic)
                    {
                        // H4: полный текст (stack trace, аргументы) — только при diagnostic=true
                        message = executionEx.ToString() + " [diagnostic: true]";
                    }

                    return BuildErrorResponse(code, type, message, reqIdObj, diagnostic, execStateStr);
                }

                // Структурированная ошибка от bridge-команды (bonus): Robur оборачивает исключения
                // [cmd]-методов в обфусцированную обёртку (имя типа в runtime нечитаемо), поэтому
                // точные коды отдаются не через throw, а результатом {status:"error", code, message}.
                if (rawResult is IDictionary errDict &&
                    errDict.Contains("status") &&
                    string.Equals(errDict["status"] as string, "error", StringComparison.Ordinal) &&
                    errDict.Contains("code"))
                {
                    string errCode = (errDict["code"] ?? "INTERNAL_ERROR").ToString();
                    string errType = ErrorTypeForCode(errCode);
                    string errMsg = errDict.Contains("message") && errDict["message"] != null
                        ? errDict["message"].ToString()
                        : "Command '" + uid + "' failed";
                    return BuildErrorResponse(errCode, errType, errMsg, reqIdObj, diagnostic, "COMPLETED");
                }

                // B2 + О3: конверт результата {value, valueType, serializationStatus}
                // ТЗ v0.4.0 H4.1: сбой санитайзера — RESULT_SERIALIZATION_FAILED с
                // executionState COMPLETED (команда реально выполнилась), не INTERNAL_ERROR.
                Dictionary<string, object> resultEnvelope;
                try
                {
                    resultEnvelope = BuildResultEnvelope(rawResult);
                }
                catch (Exception ex)
                {
                    BridgeLog.Error("BuildResultEnvelope", ex);
                    return BridgeJson.Serialize(new Dictionary<string, object>
                    {
                        { "protocolVersion", BridgeConfig.ProtocolVersion },
                        { "requestId", reqIdObj },
                        { "status", "error" },
                        {
                            "error", new Dictionary<string, object>
                            {
                                { "code", "RESULT_SERIALIZATION_FAILED" },
                                { "type", "ResultSerializationFailed" },
                                { "message", "Command '" + uid + "' completed, but its result could not be sanitized" },
                                { "diagnostic", diagnostic }
                            }
                        },
                        { "result", null },
                        { "executionState", "COMPLETED" }
                    });
                }

                // Б6: явный лимит длины JSON и отдельный код при сбое сериализации.
                try
                {
                    return BridgeJson.Serialize(new Dictionary<string, object>
                    {
                        { "protocolVersion", BridgeConfig.ProtocolVersion },
                        { "requestId", reqIdObj },
                        { "status", "ok" },
                        { "error", null },
                        { "result", resultEnvelope },
                        { "executionState", execStateStr }
                    });
                }
                catch (Exception ex)
                {
                    BridgeLog.Error("SerializeResult", ex);
                    return BridgeJson.Serialize(new Dictionary<string, object>
                    {
                        { "protocolVersion", BridgeConfig.ProtocolVersion },
                        { "requestId", reqIdObj },
                        { "status", "error" },
                        {
                            "error", new Dictionary<string, object>
                            {
                                { "code", "RESULT_SERIALIZATION_FAILED" },
                                { "type", "ResultSerializationFailed" },
                                { "message", "Command '" + uid + "' completed, but its result could not be serialized" },
                                { "diagnostic", diagnostic }
                            }
                        },
                        { "result", null },
                        { "executionState", "COMPLETED" }
                    });
                }
            }

            return BuildErrorResponse(
                "UNKNOWN_ACTION",
                "UnknownAction",
                "Unknown action: " + action,
                reqIdObj,
                diagnostic);
        }

        /// <summary>
        /// v0.3.6: async execute (start/poll). Ставит делегат в UI-очередь без ожидания,
        /// немедленно отвечает {jobId, state=QUEUED}. Вызывается только из execute-ветки
        /// после валидации uid/allowlist/args (та же валидация, что у sync).
        /// </summary>
        private static string StartAsyncJob(object reqIdObj, bool diagnostic, string uid, object[] invokeArgs, JavaScriptSerializer serializer)
        {
            string jobId = Guid.NewGuid().ToString("N");
            AsyncJobState job = new AsyncJobState();
            job.Diagnostic = diagnostic;

            MethodInvoker del = delegate
            {
                Interlocked.Exchange(ref job.State, AsyncJobState.Running);
                try
                {
                    IApplicationHost h = ApplicationHost.Current;
                    if (h == null || h.Plugins == null)
                    {
                        throw new BridgeUnavailableException("Plugins manager is not available");
                    }
                    object rawResult = h.Plugins.Execute(uid, invokeArgs);

                    // Структурированная ошибка bridge-команды ({status:error, code, message}) —
                    // тот же контракт, что sync execute: не конверт, а код ошибки
                    // (PROJECT_NOT_FOUND / PROJECT_NOT_TRUSTED и т.п.).
                    IDictionary errDict = rawResult as IDictionary;
                    if (errDict != null && errDict.Contains("status") &&
                        string.Equals(errDict["status"] as string, "error", StringComparison.Ordinal) &&
                        errDict.Contains("code"))
                    {
                        job.ErrorCode = (errDict["code"] ?? "INTERNAL_ERROR").ToString();
                        job.ErrorType = ErrorTypeForCode(job.ErrorCode);
                        job.ErrorMessage = errDict.Contains("message") && errDict["message"] != null
                            ? errDict["message"].ToString()
                            : "Command '" + uid + "' failed";
                        job.ExecutionState = AsyncJobState.ExecFailed;
                        // v0.3.8 (§3.0 ТЗ_038): publishing-семантика — ВСЕ метаданные (в т.ч.
                        // CompletedUtc) записываются ДО volatile-публикации State. Иначе в
                        // микросекундном окне между State=Done и finally CompletedUtc=UtcNow
                        // CleanupExpiredJobs видел State>=Done и CompletedUtc=MinValue →
                        // (UtcNow-MinValue) >> TTL → задача удалялась, клиент получал
                        // JOB_NOT_FOUND на успешную операцию.
                        job.CompletedUtc = DateTime.UtcNow;
                        Interlocked.Exchange(ref job.State, AsyncJobState.Error);
                    }
                    else
                    {
                        // ТЗ v0.4.0 H4.1: сбой санитайзера в async — ERROR с
                        // RESULT_SERIALIZATION_FAILED и COMPLETED-семантикой выполнения,
                        // не INTERNAL_ERROR от общего классификатора.
                        try
                        {
                            job.Envelope = BuildResultEnvelope(rawResult);
                        }
                        catch (Exception sanEx)
                        {
                            BridgeLog.Error("BuildResultEnvelope(async)", sanEx);
                            job.ErrorCode = "RESULT_SERIALIZATION_FAILED";
                            job.ErrorType = "ResultSerializationFailed";
                            job.ErrorMessage = "Command '" + uid + "' completed, but its result could not be sanitized";
                            // ТЗ v0.4.6 CRITICAL 2: команда РЕАЛЬНО выполнилась (сбой только
                            // санитайзера) — COMPLETED-семантика, как в sync execute; иначе
                            // агент считает, что команда не выполнилась (создание проекта
                            // уже произошло!)
                            job.ExecutionState = AsyncJobState.ExecCompleted;
                            job.CompletedUtc = DateTime.UtcNow;                      // ← ДО State (§3.0)
                            Interlocked.Exchange(ref job.State, AsyncJobState.Error); // ← публикация
                            return;
                        }
                        job.ExecutionState = AsyncJobState.ExecCompleted;
                        job.CompletedUtc = DateTime.UtcNow;                          // ← ДО State (§3.0)
                        Interlocked.Exchange(ref job.State, AsyncJobState.Done);     // ← публикация
                    }
                }
                catch (Exception ex)
                {
                    // Классификация — единая с sync-веткой (v0.3.7 §3.1).
                    string code, type, message;
                    ClassifyExecutionException(ex, uid, out code, out type, out message);
                    if (diagnostic)
                    {
                        // Как в sync: diagnostic=true отдаёт полный ex.ToString()
                        message = ex.ToString() + " [diagnostic: true]";
                    }
                    job.ErrorCode = code;
                    job.ErrorType = type;
                    job.ErrorMessage = message;
                    job.ExecutionState = AsyncJobState.ExecFailed;
                    job.CompletedUtc = DateTime.UtcNow;                              // ← ДО State (§3.0)
                    Interlocked.Exchange(ref job.State, AsyncJobState.Error);        // ← публикация
                }
                // v0.3.8 (§3.0 ТЗ_038): finally { job.CompletedUtc = ... } удалён —
                // CompletedUtc теперь в каждой ветке завершения ДО публикации State.
            };

            // v0.3.7 (§3.2 ТЗ_037): TTL-очистка также перед регистрацией новой задачи —
            // агент может не опрашивать job_status, тогда без этого вызова AsyncJobs рос бы.
            CleanupExpiredJobs(DateTime.UtcNow);

            // Регистрация ДО BeginInvoke: job_status может опрашивать сразу после ответа.
            AsyncJobs[jobId] = job;
            try
            {
                ISynchronizeInvoke sync = UiDispatcher.ResolveSync();
                sync.BeginInvoke(del, null);
            }
            catch (Exception ex)
            {
                AsyncJobState removed;
                AsyncJobs.TryRemove(jobId, out removed);
                BridgeLog.Error("async execute: BeginInvoke failed", ex);
                return BuildErrorResponse(
                    "BRIDGE_UNAVAILABLE",
                    "BridgeUnavailable",
                    "UI dispatch failed: " + ex.Message,
                    reqIdObj,
                    diagnostic);
            }

            return serializer.Serialize(new Dictionary<string, object>
            {
                { "protocolVersion", BridgeConfig.ProtocolVersion },
                { "requestId", reqIdObj },
                { "status", "ok" },
                { "error", null },
                {
                    "result", new Dictionary<string, object>
                    {
                        { "jobId", jobId },
                        { "state", "QUEUED" }
                    }
                },
                { "executionState", null }
            });
        }

        /// <summary>
        /// v0.3.7 (§3.2 ТЗ_037): TTL-очистка завершённых заданий (DONE/ERROR), у которых
        /// CompletedUtc старше AsyncJobTtlMs. QUEUED/RUNNING по TTL не удаляются никогда —
        /// только с процессом моста. Conditional Remove удаляет именно прочитанный экземпляр:
        /// если ключ был заменён более новой записью, она не пострадает.
        /// v0.3.8 (§3.0 ТЗ_038): guard CompletedUtc != MinValue — защита-in-depth на случай,
        /// если будущая ветка завершения выставит State без CompletedUtc: MinValue дало бы
        /// (UtcNow-MinValue) >> TTL и мгновенное удаление только что завершённой задачи;
        /// с guard'ом такая задача просто проживёт дольше TTL, но не потеряется.
        /// </summary>
        private static void CleanupExpiredJobs(DateTime nowUtc)
        {
            foreach (KeyValuePair<string, AsyncJobState> kv in AsyncJobs)
            {
                AsyncJobState stale = kv.Value;
                if (stale.State >= AsyncJobState.Done &&
                    stale.CompletedUtc != DateTime.MinValue &&
                    (nowUtc - stale.CompletedUtc).TotalMilliseconds > BridgeConfig.AsyncJobTtlMs)
                {
                    ((ICollection<KeyValuePair<string, AsyncJobState>>)AsyncJobs)
                        .Remove(new KeyValuePair<string, AsyncJobState>(kv.Key, stale));
                }
            }
        }

        /// <summary>
        /// v0.3.7 (§3.1 ТЗ_037): единый классификатор исключений выполнения для sync и async.
        /// Порядок: MessageException → OperationCanceled → FileNotFound →
        /// ArgumentException-"not found" → обёртка Robur ("Plugin executing exception:") →
        /// Timeout → BridgeUnavailable → INTERNAL_ERROR. diagnostic применяется снаружи
        /// (в sync: ex.ToString() + " [diagnostic: true]" при diagnostic=true).
        /// </summary>
        private static void ClassifyExecutionException(Exception executionEx, string uid, out string code, out string type, out string message)
        {
            string exMsg = executionEx.Message ?? "";
            string safeMessage = "Command '" + uid + "' failed";

            if (HasTypeInHierarchy(executionEx, "MessageException"))
            {
                // ТЗ v0.4.5-fix M-64: uid-ветка убрана — MessageException от mkitem/mkfolder
                // НЕДОСТИЖИМ здесь (Robur оборачивает исключения [cmd] в Exception0
                // "Plugin executing exception:"), перехват перенесён в Module.cs
                // (ProjectCreateModelCore/ProjectCreateFolderCore + TryFindMessageException).
                // MessageException вне mkitem/mkfolder (например, в BeginUpdate) —
                // стабильно COMMAND_LOCKED_OR_REJECTED.
                code = "COMMAND_LOCKED_OR_REJECTED";
                type = "CommandLockedOrRejected";
                message = TruncateText(exMsg, 2000);
                return;
            }
            if (executionEx is OperationCanceledException)
            {
                code = "COMMAND_CANCELLED";
                type = "CommandCancelled";
                message = TruncateText(exMsg, 2000);
                return;
            }
            if (executionEx is FileNotFoundException)
            {
                // ТЗ v0.4.0 L5: PROJECT_NOT_FOUND — только для project_*-команд, где «файл
                // не найден» осмыслен (проект/шаблон); для generic [cmd] это не проектный
                // контекст → PLUGIN_EXECUTION_FAILED (как и прочие сбои Robur-обёртки).
                if (uid != null && uid.StartsWith("bridge_project_", StringComparison.Ordinal))
                {
                    code = "PROJECT_NOT_FOUND";
                    type = "ProjectNotFound";
                    message = TruncateText(exMsg, 2000);
                    return;
                }
                code = "PLUGIN_EXECUTION_FAILED";
                type = "PluginExecutionFailed";
                message = safeMessage;
                return;
            }
            if (executionEx.GetType() == typeof(ArgumentException) && exMsg.Contains("not found"))
            {
                code = "COMMAND_NOT_FOUND";
                type = "CommandNotFound";
                message = exMsg;
                return;
            }
            if (exMsg.StartsWith("Plugin executing exception:", StringComparison.Ordinal))
            {
                code = "PLUGIN_EXECUTION_FAILED";
                type = "PluginExecutionFailed";
                message = safeMessage;
                return;
            }
            if (executionEx is TimeoutException)
            {
                code = "COMMAND_TIMEOUT";
                type = "CommandTimeout";
                message = exMsg;
                return;
            }
            if (executionEx is BridgeUnavailableException)
            {
                code = "BRIDGE_UNAVAILABLE";
                type = "BridgeUnavailable";
                message = exMsg;
                return;
            }
            code = "INTERNAL_ERROR";
            type = "InternalError";
            message = safeMessage;
        }

        private sealed class SanitizeState
        {
            public readonly HashSet<object> Active = new HashSet<object>();
            public int Count;
            // О3: признаки для serializationStatus конверта результата
            public bool Truncated;
            public bool Unsupported;
            // ТЗ v0.4.1 M-1: кумулятивный бюджет UTF-8 байтов строк — 5000 × 64 KiB
            // иначе дают ~320 MB и падение на сериализации.
            public long Bytes;
        }

        // Б4: проверка типа исключения по всей цепочке базовых типов
        private static bool HasTypeInHierarchy(Exception ex, string typeName)
        {
            for (Type t = ex.GetType(); t != null; t = t.BaseType)
            {
                if (string.Equals(t.Name, typeName, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static string TruncateText(string text, int maxLength)
        {
            // ТЗ v0.4.1 L-6: усечённый текст помечается маркером (агент видит, что сообщение
            // неполное), а не обрезается молча.
            if (text == null || text.Length <= maxLength) return text;
            return text.Substring(0, maxLength) + "[Truncated]";
        }

        /// <summary>
        /// О3: result execute — конверт {value, valueType, serializationStatus}.
        /// valueType — полное имя типа исходного объекта ДО sanitize; serializationStatus:
        /// ok — примитив/коллекция/словарь/известный тип, truncated — сработал бюджет или
        /// глубина, unsupported — неизвестный тип (внутри value лежит {valueType,
        /// serializationStatus: "unsupported"} с указанием места).
        /// </summary>
        private static Dictionary<string, object> BuildResultEnvelope(object rawResult)
        {
            SanitizeState state = new SanitizeState();
            object value = SanitizeObjectRecursive(rawResult, 0, state);
            string status = state.Unsupported ? "unsupported" : (state.Truncated ? "truncated" : "ok");
            return new Dictionary<string, object>
            {
                { "value", value },
                { "valueType", rawResult == null ? null : rawResult.GetType().FullName },
                { "serializationStatus", status }
            };
        }

        private static object SanitizeObjectRecursive(object obj, int depth, SanitizeState state)
        {
            if (obj == null) return null;

            // B2: глобальный бюджет элементов на весь ответ, а не на каждую коллекцию
            if (++state.Count > BridgeConfig.MaxSerializeItems)
            {
                state.Truncated = true;
                return "[Truncated]";
            }

            // ТЗ v0.4.0 H4.2 + v0.4.1 M-1 + v0.4.4 H-4: предел длины строки и кумулятивный
            // бюджет UTF-8 байтов. Ранний return s (до бюджетной проверки) обходил
            // MaxSerializedBytes для набора длинных строк; суррогатная пара UTF-16 на
            // границе charLimit резалась пополам — ломая UTF-8-кодирование.
            if (obj is string)
            {
                string s = (string)obj;
                // ТЗ v0.4.6-fix SMELL 9: усечение ДО подсчёта байтов (UTF-8 длина всегда
                // >= s.Length; helper сам проверяет суррогатную пару на границе)
                s = TruncateStringSafe(s, state);
                int byteCount = Encoding.UTF8.GetByteCount(s);

                state.Bytes += byteCount;
                if (state.Bytes > BridgeConfig.MaxSerializedBytes)
                {
                    state.Truncated = true;
                    return "[Truncated]";
                }
                return s;
            }

            if (obj is bool || obj is byte || obj is sbyte || obj is short || obj is ushort || obj is int || obj is uint || obj is long || obj is ulong)
            {
                return obj;
            }

            // B2: DateTime/Guid/enum — по чётким правилам, а не "unsupported"
            if (obj is DateTime)
            {
                return ((DateTime)obj).ToString("o", CultureInfo.InvariantCulture);
            }

            if (obj is Guid)
            {
                return ((Guid)obj).ToString("D");
            }

            Type objType = obj.GetType();
            if (objType.IsEnum)
            {
                return obj.ToString();
            }

            if (obj is float)
            {
                float f = (float)obj;
                if (float.IsNaN(f)) return "NaN";
                if (float.IsPositiveInfinity(f)) return "Infinity";
                if (float.IsNegativeInfinity(f)) return "-Infinity";
                return f;
            }

            if (obj is double)
            {
                double d = (double)obj;
                if (double.IsNaN(d)) return "NaN";
                if (double.IsPositiveInfinity(d)) return "Infinity";
                if (double.IsNegativeInfinity(d)) return "-Infinity";
                return d;
            }

            if (obj is decimal) return obj;

            if (depth >= BridgeConfig.MaxSerializeDepth)
            {
                state.Truncated = true;
                return "[Max Depth Reached]";
            }

            if (obj is byte[])
            {
                byte[] bytes = (byte[])obj;
                if (bytes.Length <= 1024)
                {
                    // ТЗ v0.4.4 M-4: Base64 (до 1368 символов) учитывается в бюджете
                    string b64 = Convert.ToBase64String(bytes);
                    state.Bytes += b64.Length;
                    if (state.Bytes > BridgeConfig.MaxSerializedBytes)
                    {
                        state.Truncated = true;
                        return "[Truncated]";
                    }
                    return b64;
                }
                // ТЗ v0.4.0 H4.3: усечение байтового массива — тоже Truncated (N2).
                state.Truncated = true;
                return "[ByteArray " + bytes.Length + " bytes]";
            }

            // Проверка на циклы по текущей ветке обхода
            bool track = !objType.IsValueType;
            if (track)
            {
                if (state.Active.Contains(obj))
                {
                    state.Truncated = true;
                    return "[Cyclic Reference]";
                }
                state.Active.Add(obj);
            }

            try
            {
                if (obj is Array)
                {
                    Array arr = (Array)obj;
                    if (arr.Length > BridgeConfig.MaxSerializeItems)
                    {
                        state.Truncated = true;
                        return "[Array Truncated]";
                    }
                    List<object> list = new List<object>();
                    foreach (object item in arr)
                    {
                        // ТЗ v0.4.4 M-4: бюджет (элементы/байты) проверяется в цикле —
                        // иначе длинный Array/IList обходил MaxSerializedBytes
                        if (state.Count >= BridgeConfig.MaxSerializeItems ||
                            state.Bytes > BridgeConfig.MaxSerializedBytes)
                        {
                            state.Truncated = true;
                            // ТЗ v0.4.6 W8: не дублировать маркер — предыдущий элемент мог
                            // вернуть "[Truncated]" при исчерпании бюджета внутри себя
                            if (list.Count == 0 ||
                                !string.Equals(list[list.Count - 1] as string, "[Truncated]", StringComparison.Ordinal))
                            {
                                list.Add("[Truncated]");
                            }
                            break;
                        }
                        list.Add(SanitizeObjectRecursive(item, depth + 1, state));
                    }
                    return list.ToArray();
                }

                if (obj is IList)
                {
                    IList ilist = (IList)obj;
                    if (ilist.Count > BridgeConfig.MaxSerializeItems)
                    {
                        state.Truncated = true;
                        return "[List Truncated]";
                    }
                    List<object> list = new List<object>();
                    foreach (object item in ilist)
                    {
                        // ТЗ v0.4.4 M-4: бюджет в цикле (Array/IList симметрично)
                        if (state.Count >= BridgeConfig.MaxSerializeItems ||
                            state.Bytes > BridgeConfig.MaxSerializedBytes)
                        {
                            state.Truncated = true;
                            // ТЗ v0.4.6 W8: не дублировать маркер (см. Array-ветку)
                            if (list.Count == 0 ||
                                !string.Equals(list[list.Count - 1] as string, "[Truncated]", StringComparison.Ordinal))
                            {
                                list.Add("[Truncated]");
                            }
                            break;
                        }
                        list.Add(SanitizeObjectRecursive(item, depth + 1, state));
                    }
                    return list;
                }

                if (obj is IDictionary)
                {
                    IDictionary idict = (IDictionary)obj;
                    Dictionary<string, object> dict = new Dictionary<string, object>();
                    int count = 0;
                    // ТЗ v0.4.6-fix (аудит раунд 3, SMELL 6): счётчик следующего суффикса —
                    // ЛОКАЛЬНЫЙ словарь ветки (не глобальный SanitizeState), запись ДО
                    // дописывания суффикса: lookup по базовому ключу даёт O(1) на запись,
                    // O(N) суммарно вместо O(N²)
                    Dictionary<string, int> suffixNext = new Dictionary<string, int>(StringComparer.Ordinal);
                    // резерв суффикса — худший случай " #5000" (6 символов при Max=5000)
                    int suffixReserve = 6;
                    int maxBaseLen = BridgeConfig.MaxStringLength - suffixReserve;
                    foreach (DictionaryEntry entry in idict)
                    {
                        // ТЗ v0.4.0 H4.4/N17: было `count++ > Max` — пропускало Max+1 элементов
                        // (off-by-one); плюс усечение словаря не выставляло Truncated (N2).
                        // v0.4.4-fix #3: бюджет — ДО каждой записи (count/state.Count/state.Bytes),
                        // ключ входит в байтовый бюджет (длинные ключи не обходят лимит).
                        if (count >= BridgeConfig.MaxSerializeItems ||
                            state.Count >= BridgeConfig.MaxSerializeItems ||
                            state.Bytes > BridgeConfig.MaxSerializedBytes)
                        {
                            state.Truncated = true;
                            break;
                        }
                        count++;
                        // ТЗ v0.4.6 W8: ToString() на не-примитивном ключе запрещён
                        // (PROTOCOL-инвариант: ToString() по CAD-объектам не вызывается;
                        // исключение в ToString() обрушило бы весь envelope) — тип вместо
                        // значения; ключ ограничивается MaxStringLength.
                        // v0.4.6-fix W3: decimal/DateTime — IsPrimitive == false, но значение
                        // легально; DateTime в "o"-формате
                        string keyStr;
                        object k = entry.Key;
                        if (k == null)
                        {
                            keyStr = "null";
                        }
                        else if (k is string || k.GetType().IsPrimitive || k is decimal || k is Guid || k is Enum)
                        {
                            keyStr = Convert.ToString(k, CultureInfo.InvariantCulture) ?? "null";
                        }
                        else if (k is DateTime dt)
                        {
                            keyStr = dt.ToString("o", CultureInfo.InvariantCulture);
                        }
                        else
                        {
                            keyStr = "[" + k.GetType().FullName + "]";
                        }
                        keyStr = TruncateStringSafe(keyStr, state);
                        // ТЗ v0.4.6-fix SMELL 9: два не-примитивных ключа одного типа
                        // ("[Тип]") или два длинных ключа с общим префиксом (усечение до
                        // MaxStringLength) перезаписывали друг друга — уникализация суффиксом.
                        // ТЗ v0.4.6-fix SMELL 6 (раунд 3): счётчик следующего суффикса — в
                        // локальном словаре (O(1) вместо O(N²) при 5000 коллизий); основа
                        // обрезается так, чтобы ключ+суффикс не превышали MaxStringLength
                        if (dict.ContainsKey(keyStr))
                        {
                            // основа обрезается с резервом под " #5000" + проверкой
                            // суррогатной пары на границе (v0.4.6-fix раунд 3)
                            string baseKey = keyStr;
                            if (baseKey.Length > maxBaseLen)
                            {
                                int cut = maxBaseLen;
                                if (cut > 0 && char.IsHighSurrogate(baseKey[cut - 1]))
                                {
                                    cut--;
                                }
                                baseKey = baseKey.Substring(0, cut);
                            }
                            int suffix = suffixNext.ContainsKey(baseKey) ? suffixNext[baseKey] : 1;
                            while (dict.ContainsKey(baseKey + " #" + suffix))
                            {
                                suffix++;
                            }
                            suffixNext[baseKey] = suffix + 1;
                            keyStr = baseKey + " #" + suffix;
                        }
                        state.Bytes += Encoding.UTF8.GetByteCount(keyStr);
                        if (state.Bytes > BridgeConfig.MaxSerializedBytes)
                        {
                            state.Truncated = true;
                            break;
                        }
                        dict[keyStr] = SanitizeObjectRecursive(entry.Value, depth + 1, state);
                    }
                    return dict;
                }
            }
            finally
            {
                if (track)
                {
                    state.Active.Remove(obj);
                }
            }

            // Неизвестный тип по спецификации B2
            state.Unsupported = true;
            return new Dictionary<string, object>
            {
                { "valueType", objType.FullName },
                { "serializationStatus", "unsupported" }
            };
        }

        /// <summary>
        /// ТЗ v0.4.6-fix W3: усечение строки до MaxStringLength с проверкой суррогатной
        /// пары на границе (одинокий высокий суррогат не остаётся — строгий UTF-8 не
        /// ломается). Общий для ветки string и ключей IDictionary; выставляет
        /// state.Truncated при фактическом усечении.
        /// </summary>
        private static string TruncateStringSafe(string s, SanitizeState state)
        {
            if (s.Length <= BridgeConfig.MaxStringLength)
            {
                return s;
            }
            int charLimit = BridgeConfig.MaxStringLength;
            if (char.IsHighSurrogate(s[charLimit - 1]))
            {
                charLimit--;
            }
            state.Truncated = true;
            return s.Substring(0, charLimit) + "[Truncated]";
        }
    }
}
