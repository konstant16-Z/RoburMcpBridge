// RoburMcpBridge — BridgeJson (v0.4.4; JavaScriptSerializer-фабрика (без изменений с ТЗ_038))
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
