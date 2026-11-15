// ProjectToolsTests — C# unit-тесты bridge-логики v0.4.0 (ТЗ v0.4.0 §7, образец tests/csharp/uidispatcher).
// Покрывают: H1 (FindByName — неоднозначность), M1 (FindChildByName — expectedModelType),
// H2 (ResolveTemplate — контейнмент InstalledTemplatePath), H4 (санитайзер — лимит строки,
// Truncated-флаги, off-by-one словаря), L3 (ErrorTypeForCode — новые коды).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using RoburMcpBridge;
using Topomatic.ApplicationPlatform.Core;
using Topomatic.FoundationClasses;

namespace ProjectToolsTests
{
    /// <summary>
    /// Минимальная заглушка IProjectModel: uri/modelType/дети — всё, что читают
    /// тестируемые функции. Остальные члены — NotImplementedException.
    /// </summary>
    internal sealed class FakeNode : IProjectModel
    {
        private readonly URI _uri;
        private readonly string _modelType;
        private readonly IProjectModel[] _childs;

        public FakeNode(string uri, string modelType, IProjectModel[] childs = null)
        {
            _uri = new URI(uri);
            _modelType = modelType;
            _childs = childs ?? new IProjectModel[0];
        }

        public ModelProject Project => null;
        public URI Uri => _uri;
        public string Hash => "";
        public object Model => null;
        public string ModelType => _modelType;
        public bool Modified { get; set; }
        public bool ReferencesModified { get; set; }
        public int Status => 0;
        public ResourceLockedException LockedException => null;
        public bool IsLockedWrite => false;

        public void LockWrite() { }
        public void UnlockWrite() { }
        public object LockRead() => null;
        public void LockReadAsync(Action<object, Exception> callback) { }
        public void Reload() { }
        public void TrimAccess() { }
        public IProjectModel[] GetChilds() => _childs;
        public IProjectModel Add(URI uri, string modelType) => null;
        public IProjectModel Add(URI uri) => null;
        public void Move(URI uri, int index) { }
        public void Remove(IProjectModel model, bool removeFile) { }
        public IAsyncResult Save(bool forced) => null;
    }

    internal static class Program
    {
        private static int _failures;

        private static void Check(string name, bool ok, string detail = "")
        {
            Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (detail.Length > 0 ? " :: " + detail : ""));
            if (!ok) _failures++;
        }

        public static int Main()
        {
            Console.WriteLine("=== ProjectTools unit tests (ТЗ v0.4.0 §7) ===\n");

            Test_H1_FindByName_AmbiguousReturnsNull();
            Test_H1_FindByName_SingleMatchReturnsNode();
            Test_M1_FindChildByName_ExpectedModelType();
            Test_H2_ResolveTemplate_Containment();
            Test_H4_Sanitize_LongStringTruncated();
            Test_H4_Sanitize_ByteArrayTruncated();
            Test_H4_Sanitize_DictionaryOffByOne();
            Test_L3_ErrorTypeForCode_NewCodes();

            Console.WriteLine();
            Console.WriteLine("PASSED: " + (8 - _failures) + "/8, FAILED: " + _failures);
            return _failures == 0 ? 0 : 1;
        }

        // ---- H1: неоднозначность по имени (ТЗ v0.4.0: FindModelByPathidOrName при
        // matches > 1 возвращает null; раньше первый узел затирал ITEM_AMBIGUOUS) ----
        private static void Test_H1_FindByName_AmbiguousReturnsNull()
        {
            List<IProjectModel> registry = new List<IProjectModel>
            {
                new FakeNode("local:///C:/proj/Папка/ЦММ", "dtm"),
                new FakeNode("local:///C:/proj/Чертежи/ЦММ", "application/dwg"),
            };
            int matches;
            IProjectModel node = ProjectArgs.FindByName(registry, "ЦММ", out matches);
            Check("H1: два узла с одним именем -> null, matches=2", node == null && matches == 2,
                "matches=" + matches + ", node=" + (node == null ? "null" : "not null"));

            int noMatch;
            IProjectModel none = ProjectArgs.FindByName(registry, "нет-такого", out noMatch);
            Check("H1: нет совпадений -> null, matches=0", none == null && noMatch == 0,
                "matches=" + noMatch);
        }

        private static void Test_H1_FindByName_SingleMatchReturnsNode()
        {
            var single = new FakeNode("local:///C:/proj/Папка/ЦММ", "dtm");
            List<IProjectModel> registry = new List<IProjectModel> { single };
            int matches;
            IProjectModel node = ProjectArgs.FindByName(registry, "ЦММ", out matches);
            Check("H1: один узел -> возвращён, matches=1", node == single && matches == 1,
                "matches=" + matches);
        }

        // ---- M1: FindChildByName с expectedModelType (модель не выдаётся за папку) ----
        private static void Test_M1_FindChildByName_ExpectedModelType()
        {
            var dtm = new FakeNode("local:///C:/proj/Папка/ЦММ", "dtm");
            var folder = new FakeNode("local:///C:/proj/Папка/Вложенная", "folder");
            List<IProjectModel> registry = new List<IProjectModel> { dtm, folder };
            string baseDir = "local:///C:/proj/Папка";

            IProjectModel byType = ProjectArgs.FindChildByName(registry, baseDir, "ЦММ", "folder");
            Check("M1: модель с именем ЦММ не возвращается как папка", byType == null,
                "expected null, got " + (byType == null ? "null" : byType.ModelType));

            IProjectModel realFolder = ProjectArgs.FindChildByName(registry, baseDir, "Вложенная", "folder");
            Check("M1: настоящая папка находится по типу", realFolder == folder);

            IProjectModel any = ProjectArgs.FindChildByName(registry, baseDir, "ЦММ", null);
            Check("M1: без expectedModelType — любой ребёнок по имени", any == dtm);

            IProjectModel otherDir = ProjectArgs.FindChildByName(
                registry, "local:///C:/proj/Другая", "ЦММ", null);
            Check("M1: узел из другого каталога не матчится", otherDir == null);
        }

        // ---- H2: ResolveTemplate — контейнмент InstalledTemplatePath ----
        private static void Test_H2_ResolveTemplate_Containment()
        {
            string dir = Path.Combine(Path.GetTempPath(), "projecttools-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string roadZip = Path.Combine(dir, "Road.zip");
                File.WriteAllText(roadZip, "placeholder");

                string resolved = ProjectArgs.ResolveTemplate("Road.zip", dir);
                Check("H2: голое имя в InstalledTemplatePath — разрешается",
                    resolved != null && resolved.Equals(roadZip, StringComparison.OrdinalIgnoreCase),
                    resolved ?? "null");

                string dotDot = ProjectArgs.ResolveTemplate("..\\evil.zip", dir);
                Check("H2: '..' вне каталога -> null (вызывающий даст INVALID_ARGS)", dotDot == null,
                    dotDot ?? "null");

                string absolute = ProjectArgs.ResolveTemplate("C:\\Windows\\evil.zip", dir);
                Check("H2: абсолютный путь вне каталога -> null", absolute == null, absolute ?? "null");

                string traverse = ProjectArgs.ResolveTemplate("sub\\..\\evil.zip", dir);
                Check("H2: обход через sub\\..\\evil.zip -> null", traverse == null, traverse ?? "null");

                string missing = ProjectArgs.ResolveTemplate("Missing.zip", dir);
                Check("H2: несуществующее голое имя -> null (не ищем по диску)", missing == null);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // ---- H4: санитайзер (private — через рефлексию) ----
        private static readonly MethodInfo SanitizeMethod = typeof(BridgeServer).GetMethod(
            "SanitizeObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly Type SanitizeStateType = typeof(BridgeServer).GetNestedType(
            "SanitizeState", BindingFlags.NonPublic);

        private static object Sanitize(object obj, out bool truncated)
        {
            object state = Activator.CreateInstance(SanitizeStateType);
            object result = SanitizeMethod.Invoke(null, new[] { obj, (object)0, state });
            truncated = (bool)SanitizeStateType.GetField("Truncated").GetValue(state);
            return result;
        }

        private static void Test_H4_Sanitize_LongStringTruncated()
        {
            bool truncated;
            object result = Sanitize(new string('x', BridgeConfig.MaxStringLength + 10), out truncated);
            string s = result as string;
            Check("H4: строка > MaxStringLength усечена с маркером, Truncated=true",
                truncated && s != null && s.Length == BridgeConfig.MaxStringLength + "[Truncated]".Length
                    && s.EndsWith("[Truncated]", StringComparison.Ordinal),
                "len=" + (s == null ? -1 : s.Length) + ", truncated=" + truncated);

            bool untouched;
            object small = Sanitize(new string('x', 10), out untouched);
            Check("H4: короткая строка без изменений", !untouched && ((string)small).Length == 10);
        }

        private static void Test_H4_Sanitize_ByteArrayTruncated()
        {
            bool truncated;
            object result = Sanitize(new byte[2000], out truncated);
            Check("H4: byte[] > 1024 -> маркер + Truncated=true (N2)",
                truncated && (result as string ?? "").StartsWith("[ByteArray ", StringComparison.Ordinal),
                "truncated=" + truncated + ", result=" + result);
        }

        private static void Test_H4_Sanitize_DictionaryOffByOne()
        {
            // N17: было count++ > Max — словарь из Max+1 элемента проходил целиком (5001
            // вместо 5000). Строго Max элементов + Truncated.
            IDictionary dict = new Hashtable();
            for (int i = 0; i < BridgeConfig.MaxSerializeItems + 1; i++)
            {
                dict[i] = i;
            }

            bool truncated;
            object result = Sanitize(dict, out truncated);
            var sanitized = result as Dictionary<string, object>;
            Check("H4: словарь Max+1 -> ровно Max элементов + Truncated=true (off-by-one N17)",
                truncated && sanitized != null && sanitized.Count == BridgeConfig.MaxSerializeItems,
                "count=" + (sanitized == null ? -1 : sanitized.Count) + ", truncated=" + truncated);

            bool notTruncated;
            IDictionary small = new Hashtable();
            for (int i = 0; i < 10; i++) small[i] = i;
            object smallResult = Sanitize(small, out notTruncated);
            Check("H4: маленький словарь без усечения", !notTruncated && ((Dictionary<string, object>)smallResult).Count == 10);
        }

        // ---- L3: ErrorTypeForCode — новые коды (private — рефлексия) ----
        private static void Test_L3_ErrorTypeForCode_NewCodes()
        {
            var method = typeof(BridgeServer).GetMethod(
                "ErrorTypeForCode", BindingFlags.NonPublic | BindingFlags.Static);

            var cases = new Dictionary<string, string>
            {
                { "UI_BUSY", "UiBusy" },
                { "PROJECT_OPEN_FAILED", "ProjectOpenFailed" },
                { "PROJECT_CREATE_FAILED", "ProjectCreateFailed" },
                { "PROJECT_NOT_TRUSTED", "ProjectNotTrusted" },
                { "ACTIVATE_FAILED", "ActivateFailed" },
                { "PROJECT_NOT_FOUND", "ProjectNotFound" },
                { "ITEM_AMBIGUOUS", "ItemAmbiguous" },
                { "НЕИЗВЕСТНЫЙ_КОД", "CommandError" },
            };

            foreach (KeyValuePair<string, string> kv in cases)
            {
                string actual = (string)method.Invoke(null, new object[] { kv.Key });
                Check("L3: ErrorTypeForCode(" + kv.Key + ") == " + kv.Value, actual == kv.Value, actual);
            }
        }
    }
}
