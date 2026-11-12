// RoburMcpBridge — AsyncJobState (v0.3.8; разбиение Module.cs по ТЗ_038 §3.1 — только перемещение)
using System;



namespace RoburMcpBridge
{
    internal sealed class AsyncJobState
    {
        public const int Queued = 0;
        public const int Running = 1;
        public const int Done = 2;
        public const int Error = 3;

        // executionState ответа job_status: 0 = COMPLETED (DONE), 1 = FAILED (ERROR)
        public const int ExecCompleted = 0;
        public const int ExecFailed = 1;

        public volatile int State = Queued;
        public volatile object Envelope;            // BuildResultEnvelope при DONE
        public volatile int ExecutionState = -1;
        public string ErrorCode;                    // только при ERROR
        public string ErrorType;
        public string ErrorMessage;
        public DateTime StartedUtc = DateTime.UtcNow;
        public DateTime CompletedUtc;               // валиден при State >= Done
        public bool Diagnostic;                     // diagnostic исходного запроса
    }
}
