// RoburMcpBridge — BridgeJson (v0.3.8; разбиение Module.cs по ТЗ_038 §3.1 — только перемещение)
using System.Web.Script.Serialization;



namespace RoburMcpBridge
{
    internal static class BridgeJson
    {
        // Б6: единая фабрика — MaxJsonLength = MaxMessageBytes и RecursionLimit заданы
        // на ВСЕХ экземплярах сериализатора (ответы, ошибки, разбор запросов, registry).
        public static JavaScriptSerializer CreateSerializer()
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            serializer.MaxJsonLength = BridgeConfig.MaxMessageBytes;
            serializer.RecursionLimit = BridgeConfig.JsonRecursionLimit;
            return serializer;
        }

        public static string Serialize(object payload)
        {
            return CreateSerializer().Serialize(payload);
        }
    }
}
