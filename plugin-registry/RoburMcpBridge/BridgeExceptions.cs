// RoburMcpBridge — BridgeExceptions (v0.4.5; исключения моста (без изменений с ТЗ_038))
using System;



namespace RoburMcpBridge
{
    internal class BridgeUnavailableException : InvalidOperationException
    {
        public BridgeUnavailableException(string message) : base(message) { }
    }
}
