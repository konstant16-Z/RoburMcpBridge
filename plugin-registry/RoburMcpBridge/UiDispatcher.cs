// RoburMcpBridge — UiDispatcher (v0.4.6; W6: Post возвращает CANCELED при отмене токена)
using System;
using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Topomatic.ApplicationPlatform;
using Topomatic.ApplicationPlatform.Plugins;



namespace RoburMcpBridge
{
    public static class UiDispatcher
    {
        private static readonly ManualResetEventSlim UiReadyEvent = new ManualResetEventSlim(false);

        /// <summary>
        /// Публикует состояние готовности UI-потока.</summary>
        public static void MarkUiReady()
        {
            UiReadyEvent.Set();
        }

        public static void ResetUiReady()
        {
            UiReadyEvent.Reset();
        }

        public static bool WaitUiReady(int timeoutMs, CancellationToken token)
        {
            return UiReadyEvent.Wait(timeoutMs, token);
        }

        /// <summary>
        /// Маршалит делегат в UI-поток с ограничением ожидания (R1): состояние — Interlocked
        /// 0/1/2, ожидание — ManualResetEventSlim с токеном, без Task.Run и без EndInvoke.
        /// Если UI-поток выполнит делегат после отказа вызывающего, работа не выполняется
        /// (поздний делегат → SKIPPED).
        /// </summary>
        public static UiDispatchStatus Post(Action action, int timeoutMs, CancellationToken token)
        {
            return Post(ResolveSync(), action, timeoutMs, token);
        }

        /// <summary>
        /// Синхронный вариант с результатом (execute/list_commands): тот же Post,
        /// но значение забирается из замыкания. Таймаут и отмена — общие.
        /// </summary>
        public static T Invoke<T>(Func<T> func, int timeoutMs, CancellationToken token)
        {
            T value = default(T);
            UiDispatchStatus status = Post(() => { value = func(); }, timeoutMs, token);
            // ТЗ v0.4.6-fix CRITICAL 1: отмену репортим OperationCanceledException —
            // иначе list_commands ловит её как BridgeUnavailableException → UI_BUSY
            // (ложный ответ при остановке моста)
            if (status == UiDispatchStatus.CANCELED)
            {
                throw new OperationCanceledException("UI dispatch canceled", token);
            }
            if (status != UiDispatchStatus.COMPLETED)
            {
                throw new BridgeUnavailableException("UI dispatch: " + status);
            }
            return value;
        }

        public static UiDispatchStatus Post(ISynchronizeInvoke sync, Action action, int timeoutMs, CancellationToken token)
        {
            if (sync == null) throw new BridgeUnavailableException("ISynchronizeInvoke is null");
            if (action == null) throw new ArgumentNullException("action");

            DispatchBox box = new DispatchBox();
            Interlocked.Exchange(ref box.State, DispatchBox.Pending);

            MethodInvoker del = delegate
            {
                // Поздний делегат: вызывающий уже отказался от результата — не работаем.
                if (Interlocked.CompareExchange(ref box.State, DispatchBox.Completed, DispatchBox.Pending)
                    != DispatchBox.Pending)
                {
                    return;
                }

                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    box.Error = ex;
                }
                finally
                {
                    box.Signal.Set();
                }
            };

            try
            {
                sync.BeginInvoke(del, null);
            }
            catch (ObjectDisposedException ex)
            {
                throw new BridgeUnavailableException("Host window is disposed: " + ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                throw new BridgeUnavailableException("Invoke is not possible: " + ex.Message);
            }

            bool signaled;
            try
            {
                signaled = box.Signal.Wait(timeoutMs, token);
            }
            catch (OperationCanceledException)
            {
                // Блокируем запуск, если UI-поток ещё не начал делегат.
                Interlocked.CompareExchange(ref box.State, DispatchBox.Completed, DispatchBox.Pending);
                // ТЗ v0.4.6 W6: отмену репортим статусом CANCELED (а не исключением) —
                // иначе HandleRequest ловит её в общем catch и репортит FAILED вместо
                // CLIENT_DISCONNECTED (ветки CANCELED/CLIENT_DISCONNECTED становились
                // недостижимыми)
                return UiDispatchStatus.CANCELED;
            }

            if (!signaled)
            {
                bool notStarted =
                    Interlocked.CompareExchange(ref box.State, DispatchBox.Completed, DispatchBox.Pending)
                    == DispatchBox.Pending;
                return notStarted
                    ? UiDispatchStatus.TIMED_OUT_NOT_STARTED
                    : UiDispatchStatus.TIMED_OUT_RUNNING;
            }

            if (box.Error != null)
            {
                ExceptionDispatchInfo.Capture(box.Error).Throw();
            }

            return UiDispatchStatus.COMPLETED;
        }

        /// <summary>
        /// Проверяет доступность UI-потока и возвращает его ISynchronizeInvoke.</summary>
        public static ISynchronizeInvoke ResolveSync()
        {
            IApplicationHost host = ApplicationHost.Current;
            if (host == null) throw new BridgeUnavailableException("ApplicationHost.Current is null");

            IMainForm mainForm = host.MainForm as IMainForm;
            if (mainForm == null) throw new BridgeUnavailableException("MainForm is not IMainForm");

            if (!mainForm.IsHandleCreated)
            {
                throw new BridgeUnavailableException("MainForm handle is not created yet");
            }

            ISynchronizeInvoke sync = mainForm as ISynchronizeInvoke;
            if (sync == null) throw new BridgeUnavailableException("MainForm is not ISynchronizeInvoke");

            return sync;
        }

        private sealed class DispatchBox
        {
            public const int Idle = 0;
            public const int Pending = 1;
            public const int Completed = 2;

            public int State = Idle;
            public readonly ManualResetEventSlim Signal = new ManualResetEventSlim(false);
            public Exception Error;
        }
    }

    public enum UiDispatchStatus
    {
        COMPLETED,
        TIMED_OUT_NOT_STARTED,
        TIMED_OUT_RUNNING,
        CANCELED
    }
}
