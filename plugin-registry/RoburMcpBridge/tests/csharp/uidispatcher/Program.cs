using System;
using System.ComponentModel;
using System.Threading;
using System.Linq;
using RoburMcpBridge;

namespace UiDispatcherTests
{
    /// <summary>
    /// Simple test runner without NUnit - just tests the UiDispatcher logic directly.
    /// </summary>
    class Program
    {
        static int failures = 0;

        static void Main(string[] args)
        {
            Console.WriteLine("=== UiDispatcher U1 Tests ===\n");

            Console.WriteLine("U1-a: TimedOutQueuedDelegate_IsSkippedWhenEventuallyDispatched");
            Test_TimedOutQueuedDelegate_IsSkippedWhenEventuallyDispatched();

            Console.WriteLine("\nU1-b: DelegateStartedThenTimeout_IsTimedOutRunning_AndCompletesExactlyOnce");
            Test_DelegateStartedThenTimeout_CompletesExactlyOnce();

            Console.WriteLine("\nU1-c: SuccessfulDispatch_ExecutesDelegate");
            Test_SuccessfulDispatch_ExecutesDelegate();

            Console.WriteLine("\n=== TTL-guard tests (v0.3.8 §3.0 ТЗ_038) ===\n");
            Console.WriteLine("U2-a: TtlGuard_MinValueCompletedUtc_NotRemoved");
            Test_TtlGuard_MinValueCompletedUtc_NotRemoved();

            Console.WriteLine("\nU2-b: TtlGuard_ExpiredJob_Removed");
            Test_TtlGuard_ExpiredJob_Removed();

            Console.WriteLine("\nU2-c: TtlGuard_RunningJob_NeverRemovedByTtl");
            Test_TtlGuard_RunningJob_NeverRemovedByTtl();

            Console.WriteLine($"\n=== Results: {(failures == 0 ? "ALL PASSED" : failures + " FAILED")} ===");
            Environment.Exit(failures);
        }

        static void Assert(bool condition, string testName, string message)
        {
            if (condition)
            {
                Console.WriteLine($"  [PASS] {testName}");
            }
            else
            {
                Console.WriteLine($"  [FAIL] {testName}: {message}");
                failures++;
            }
        }

        static void Test_TimedOutQueuedDelegate_IsSkippedWhenEventuallyDispatched()
        {
            Console.WriteLine("Test: TimedOutQueuedDelegate_IsSkippedWhenEventuallyDispatched");

            var sync = new QueuedSynchronizeInvoke();
            int executions = 0;

            // Post with timeout=0 (immediate timeout)
            var status = UiDispatcher.Post(
                sync,
                () => Interlocked.Increment(ref executions),
                timeoutMs: 0,
                CancellationToken.None);

            Assert(status == UiDispatchStatus.TIMED_OUT_NOT_STARTED,
                "Status = TIMED_OUT_NOT_STARTED",
                $"Got {status}");

            // Now simulate UI thread becoming available and processing the queue
            sync.DispatchPending();

            // The late delegate should have been skipped
            Assert(executions == 0,
                "Late delegate skipped (executions == 0)",
                $"Got {executions}");
        }

        static void Test_DelegateStartedThenTimeout_CompletesExactlyOnce()
        {
            // U1-b: делегат НАЧАЛ выполняться (захватил DispatchBox: Pending→Completed),
            // блокируется на событии; Wait(1000) истекает → TIMED_OUT_RUNNING
            // (не TIMED_OUT_NOT_STARTED: CompareExchange возвращает Completed != Pending).
            // После освобождения — ровно одно завершение (ожидание не выполняет action).
            var release = new ManualResetEvent(false);
            var started = new ManualResetEvent(false);
            int executions = 0;

            var sync = new ThreadedSynchronizeInvoke();

            var status = UiDispatcher.Post(
                sync,
                () =>
                {
                    started.Set();              // делегат начал выполняться
                    release.WaitOne(10000);     // и блокируется — имитация долгой команды
                    Interlocked.Increment(ref executions);
                },
                timeoutMs: 1000,
                CancellationToken.None);

            Assert(status == UiDispatchStatus.TIMED_OUT_RUNNING,
                "Status = TIMED_OUT_RUNNING",
                $"Got {status}");

            release.Set();      // «UI» освободился — делегат завершается
            Thread.Sleep(300);  // даём фоновому потоку дойти до Increment

            Assert(executions == 1,
                "Exactly one completion (executions == 1)",
                $"Got {executions}");
        }

        static void Test_SuccessfulDispatch_ExecutesDelegate()
        {
            Console.WriteLine("Test: SuccessfulDispatch_ExecutesDelegate");

            var sync = new ImmediateSynchronizeInvoke();
            int executions = 0;

            var status = UiDispatcher.Post(
                sync,
                () => Interlocked.Increment(ref executions),
                timeoutMs: 5000,
                CancellationToken.None);

            Assert(status == UiDispatchStatus.COMPLETED,
                "Status = COMPLETED",
                $"Got {status}");

            Assert(executions == 1,
                "Delegate executed (executions == 1)",
                $"Got {executions}");
        }

        // ---- v0.3.8 §3.0 ТЗ_038: TTL-guard (race fix) ----
        // CleanupExpiredJobs — private static, работает со статическим AsyncJobs и UtcNow.
        // Тест через reflection подставляет задания в реальный словарь (изолированный
        // тестовый процесс) и вызывает приватный метод; «fake время» — сдвиг CompletedUtc.

        static object GetAsyncJobsDict()
        {
            var asm = typeof(UiDispatcher).Assembly;
            var serverType = asm.GetType("RoburMcpBridge.BridgeServer");
            var jobsField = serverType.GetField("AsyncJobs",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            return jobsField.GetValue(null);
        }

        static object MakeJob(int state, DateTime completedUtc)
        {
            var asm = typeof(UiDispatcher).Assembly;
            var jobType = asm.GetType("RoburMcpBridge.AsyncJobState");
            var job = Activator.CreateInstance(jobType);
            jobType.GetField("State").SetValue(job, state);
            jobType.GetField("CompletedUtc").SetValue(job, completedUtc);
            return job;
        }

        static void InvokeCleanup(DateTime nowUtc)
        {
            var asm = typeof(UiDispatcher).Assembly;
            var serverType = asm.GetType("RoburMcpBridge.BridgeServer");
            var method = serverType.GetMethod("CleanupExpiredJobs",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            method.Invoke(null, new object[] { nowUtc });
        }

        static bool DictContains(object dict, string key)
        {
            var contains = dict.GetType().GetMethod("ContainsKey", new[] { typeof(string) });
            return (bool)contains.Invoke(dict, new object[] { key });
        }

        static void DictAdd(object dict, string key, object job)
        {
            var tryAdd = dict.GetType().GetMethods()
                .First(m => m.Name == "TryAdd" && m.GetParameters().Length == 2);
            tryAdd.Invoke(dict, new[] { key, job });
        }
        // AsyncJobState-константы: Queued=0, Running=1, Done=2, Error=3
        const int JobStateQueued = 0;
        const int JobStateRunning = 1;
        const int JobStateDone = 2;

        static void Test_TtlGuard_MinValueCompletedUtc_NotRemoved()
        {
            Console.WriteLine("Test: TtlGuard_MinValueCompletedUtc_NotRemoved");

            object dict = GetAsyncJobsDict();
            const string key = "ttl-guard-minvalue";
            DictAdd(dict, key, MakeJob(JobStateDone, DateTime.MinValue));

            InvokeCleanup(DateTime.UtcNow);

            Assert(DictContains(dict, key),
                "MinValue + State=Done NOT removed by TTL cleanup (race guard works)",
                "job was removed - guard broken");
        }

        static void Test_TtlGuard_ExpiredJob_Removed()
        {
            Console.WriteLine("Test: TtlGuard_ExpiredJob_Removed");

            object dict = GetAsyncJobsDict();
            const string key = "ttl-guard-expired";
            DictAdd(dict, key, MakeJob(JobStateDone, DateTime.UtcNow.AddMinutes(-61)));

            InvokeCleanup(DateTime.UtcNow);

            Assert(!DictContains(dict, key),
                "Done + CompletedUtc -61min removed (normal TTL path)",
                "job still present - cleanup broken");
        }

        static void Test_TtlGuard_RunningJob_NeverRemovedByTtl()
        {
            Console.WriteLine("Test: TtlGuard_RunningJob_NeverRemovedByTtl");

            object dict = GetAsyncJobsDict();
            const string key = "ttl-guard-running";
            DictAdd(dict, key, MakeJob(JobStateRunning, DateTime.MinValue));

            InvokeCleanup(DateTime.UtcNow);

            Assert(DictContains(dict, key),
                "Running job never removed by TTL",
                "running job was removed");
        }
    }

    /// <summary>
    /// Fake ISynchronizeInvoke that stores delegates but does NOT execute them in BeginInvoke.
    /// </summary>
    public class QueuedSynchronizeInvoke : ISynchronizeInvoke
    {
        private readonly System.Collections.Generic.List<Delegate> _queued = new System.Collections.Generic.List<Delegate>();

        public bool InvokeRequired => true;

        public IAsyncResult BeginInvoke(Delegate method, object[] args)
        {
            _queued.Add(method);
            return new CompletedAsyncResult();
        }

        public object EndInvoke(IAsyncResult result) => null;

        public object Invoke(Delegate method, object[] args)
        {
            throw new NotSupportedException();
        }

        public void DispatchPending()
        {
            foreach (var d in _queued)
            {
                try { d.DynamicInvoke(null); } catch { }
            }
            _queued.Clear();
        }

        private class CompletedAsyncResult : IAsyncResult
        {
            public object AsyncState => null;
            public WaitHandle AsyncWaitHandle => new ManualResetEvent(true);
            public bool CompletedSynchronously => true;
            public bool IsCompleted => true;
        }
    }

    /// <summary>
    /// ISynchronizeInvoke, исполняющий делегат на фоновом потоке (имитация UI,
    /// который уже взял делегат в работу). Используется в U1-b.
    /// </summary>
    public class ThreadedSynchronizeInvoke : ISynchronizeInvoke
    {
        public bool InvokeRequired => true;

        public IAsyncResult BeginInvoke(Delegate method, object[] args)
        {
            var thread = new Thread(() =>
            {
                try { method.DynamicInvoke(args); }
                catch { }
            });
            thread.IsBackground = true;
            thread.Start();
            return new CompletedAsyncResult();
        }

        public object EndInvoke(IAsyncResult result) => null;

        public object Invoke(Delegate method, object[] args) => method.DynamicInvoke(args);

        private class CompletedAsyncResult : IAsyncResult
        {
            public object AsyncState => null;
            public WaitHandle AsyncWaitHandle => new ManualResetEvent(true);
            public bool CompletedSynchronously => true;
            public bool IsCompleted => true;
        }
    }

    /// <summary>
    /// ISynchronizeInvoke that executes delegates immediately.
    /// </summary>
    public class ImmediateSynchronizeInvoke : ISynchronizeInvoke
    {
        public bool InvokeRequired => false;

        public IAsyncResult BeginInvoke(Delegate method, object[] args)
        {
            method.DynamicInvoke(args);
            return new CompletedAsyncResult();
        }

        public object EndInvoke(IAsyncResult result) => null;

        public object Invoke(Delegate method, object[] args) => method.DynamicInvoke(args);

        private class CompletedAsyncResult : IAsyncResult
        {
            public object AsyncState => null;
            public WaitHandle AsyncWaitHandle => new ManualResetEvent(true);
            public bool CompletedSynchronously => true;
            public bool IsCompleted => true;
        }
    }
}
