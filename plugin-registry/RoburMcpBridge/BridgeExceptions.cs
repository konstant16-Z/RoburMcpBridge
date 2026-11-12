// RoburMcpBridge — BridgeExceptions (v0.3.8; разбиение Module.cs по ТЗ_038 §3.1 — только перемещение)
using System;



namespace RoburMcpBridge
{
    internal class BridgeUnavailableException : InvalidOperationException
    {
        public BridgeUnavailableException(string message) : base(message) { }
    }
}
