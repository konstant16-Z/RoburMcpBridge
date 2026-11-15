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
            Console.WriteLine("=== ProjectTools unit tests (ТЗ v0.4.0 §7 + ТЗ v0.4.1 §7) ===\n");

            Test_H1_FindByName_AmbiguousReturnsNull();
            Test_H1_FindByName_SingleMatchReturnsNode();
            Test_M1_FindChildByName_ExpectedModelType();
            Test_H2_ResolveTemplate_Containment();
            Test_H4_Sanitize_LongStringTruncated();
            Test_H4_Sanitize_ByteArrayTruncated();
            Test_H4_Sanitize_DictionaryOffByOne();
            Test_L3_ErrorTypeForCode_NewCodes();

            // ТЗ v0.4.1
            Test_H4_SanitizeProjectName();
            Test_H1_BelongsToDirDirect();
            Test_M1_Sanitize_StringBytesBudget();

            // ТЗ v0.4.2
            Test_H1_Sanitize_MultibyteString();
            Test_H2_IsInsideDirOrEqual();
            Test_M2_Sanitize_ReservedWithExtension();
            Test_V042_NormalizeClientPath();

            // ТЗ v0.4.3
            Test_V043_Sanitize_ReservedMultiDot();
            Test_V043_Sanitize_BytesBudgetActual();
            Test_V043_NormalizeClientPath_UNC();

            int total = 22;
            Console.WriteLine();
            Console.WriteLine("PASSED: " + (total - _failures) + "/" + total + ", FAILED: " + _failures);
            return _failures == 0 ? 0 : 1;
        }

        // ---- ТЗ v0.4.1 H-4: SanitizeProjectName ----
        private static void Test_H4_SanitizeProjectName()
        {
            int ok = 0;
            const int cases = 9;

            string err1 = ProjectArgs.SanitizeProjectName("..", BridgeConfig.MaxProjectNameLength, out _);
            ok += err1 != null ? 1 : 0;
            Console.WriteLine((err1 != null ? "PASS  " : "FAIL  ") + "H-4: '..' -> INVALID_ARGS :: " + (err1 ?? "null"));

            string err2 = ProjectArgs.SanitizeProjectName("a..b/..", BridgeConfig.MaxProjectNameLength, out _);
            ok += err2 != null ? 1 : 0;
            Console.WriteLine((err2 != null ? "PASS  " : "FAIL  ") + "H-4: сегмент '..' -> INVALID_ARGS");

            string err3 = ProjectArgs.SanitizeProjectName("CON", BridgeConfig.MaxProjectNameLength, out _);
            ok += err3 != null ? 1 : 0;
            Console.WriteLine((err3 != null ? "PASS  " : "FAIL  ") + "H-4: reserved CON -> INVALID_ARGS");

            string err4 = ProjectArgs.SanitizeProjectName(new string('x', BridgeConfig.MaxProjectNameLength + 1),
                BridgeConfig.MaxProjectNameLength, out _);
            ok += err4 != null ? 1 : 0;
            Console.WriteLine((err4 != null ? "PASS  " : "FAIL  ") + "H-4: имя длиннее MaxProjectNameLength -> INVALID_ARGS");

            string sn5;
            string err5 = ProjectArgs.SanitizeProjectName("road:1*2?", BridgeConfig.MaxProjectNameLength, out sn5);
            ok += err5 == null && sn5 == "road_1_2_" ? 1 : 0;
            Console.WriteLine((err5 == null && sn5 == "road_1_2_" ? "PASS  " : "FAIL  ") +
                "H-4: ':*?' -> '_' :: " + sn5);

            string sn6;
            string err6 = ProjectArgs.SanitizeProjectName("проект.", BridgeConfig.MaxProjectNameLength, out sn6);
            ok += err6 == null && sn6 == "проект_" ? 1 : 0;
            Console.WriteLine((err6 == null && sn6 == "проект_" ? "PASS  " : "FAIL  ") +
                "H-4: хвостовая точка -> '_' :: " + sn6);

            string sn7;
            string err7 = ProjectArgs.SanitizeProjectName("road/1", BridgeConfig.MaxProjectNameLength, out sn7);
            ok += err7 == null && sn7 == "road_1" ? 1 : 0;
            Console.WriteLine((err7 == null && sn7 == "road_1" ? "PASS  " : "FAIL  ") +
                "H-4: '/' -> '_' :: " + sn7);

            string sn8;
            string err8 = ProjectArgs.SanitizeProjectName("  нормальное имя  ", BridgeConfig.MaxProjectNameLength, out sn8);
            ok += err8 == null && sn8 == "нормальное имя" ? 1 : 0;
            Console.WriteLine((err8 == null && sn8 == "нормальное имя" ? "PASS  " : "FAIL  ") +
                "H-4: trim по краям :: '" + sn8 + "'");

            string err9 = ProjectArgs.SanitizeProjectName("///", BridgeConfig.MaxProjectNameLength, out _);
            ok += err9 != null ? 1 : 0;
            Console.WriteLine((err9 != null ? "PASS  " : "FAIL  ") + "H-4: пустое после санитизации -> INVALID_ARGS");

            if (ok != cases) _failures += cases - ok;
        }

        // ---- ТЗ v0.4.1 H-1: BelongsToDirDirect (только прямые дети) ----
        private static void Test_H1_BelongsToDirDirect()
        {
            int ok = 0;
            const int cases = 4;
            string baseDir = "local:///C:/proj";

            var direct = new FakeNode("local:///C:/proj/Модели", "folder");
            var nested = new FakeNode("local:///C:/proj/Модели/ЦММ/Eg.sfcx", "dtm");
            var other = new FakeNode("local:///C:/proj-evil/x", "dtm");
            var twoSeg = new FakeNode("local:///C:/proj/Модели/ЦММ", "folder");

            ok += ProjectArgs.BelongsToDirDirect(direct, baseDir) ? 1 : 0;
            Console.WriteLine((ProjectArgs.BelongsToDirDirect(direct, baseDir) ? "PASS  " : "FAIL  ") +
                "H-1: прямой ребёнок проходит");

            ok += !ProjectArgs.BelongsToDirDirect(nested, baseDir) ? 1 : 0;
            Console.WriteLine((!ProjectArgs.BelongsToDirDirect(nested, baseDir) ? "PASS  " : "FAIL  ") +
                "H-1: узел 3-го уровня НЕ прямой ребёнок (раньше матчился — H-1)");

            ok += !ProjectArgs.BelongsToDirDirect(other, baseDir) ? 1 : 0;
            Console.WriteLine((!ProjectArgs.BelongsToDirDirect(other, baseDir) ? "PASS  " : "FAIL  ") +
                "H-1: соседний каталог ('proj-evil') не проходит");

            ok += !ProjectArgs.BelongsToDirDirect(twoSeg, baseDir) ? 1 : 0;
            Console.WriteLine((!ProjectArgs.BelongsToDirDirect(twoSeg, baseDir) ? "PASS  " : "FAIL  ") +
                "H-1: узел 2-го уровня НЕ прямой ребёнок корня");

            if (ok != cases) _failures += cases - ok;
        }

        // ---- ТЗ v0.4.1 M-1: кумулятивный бюджет байтов ----
        private static void Test_M1_Sanitize_StringBytesBudget()
        {
            // 100 строк по 10 KiB = ~1 MB > MaxSerializedBytes (512 KiB) → Truncated=true
            List<object> payload = new List<object>();
            for (int i = 0; i < 100; i++)
            {
                payload.Add(new string('x', 10 * 1024));
            }

            var sanitize = typeof(BridgeServer).GetMethod(
                "SanitizeObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static);
            var stateType = typeof(BridgeServer).GetNestedType("SanitizeState", BindingFlags.NonPublic);
            object state = Activator.CreateInstance(stateType);
            sanitize.Invoke(null, new[] { (object)payload, (object)0, state });
            bool truncated = (bool)stateType.GetField("Truncated").GetValue(state);

            Console.WriteLine((truncated ? "PASS  " : "FAIL  ") +
                "M-1: 100×10 KiB строк -> кумулятивный бюджет превышен, Truncated=true");
            if (!truncated) _failures++;
        }

        // ---- ТЗ v0.4.2 H-1: усечение МНОГО-байтовых строк (кириллица: байты > символов) ----
        private static void Test_H1_Sanitize_MultibyteString()
        {
            var sanitize = typeof(BridgeServer).GetMethod(
                "SanitizeObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static);
            var stateType = typeof(BridgeServer).GetNestedType("SanitizeState", BindingFlags.NonPublic);

            // 40000 кириллических символов = 80000 байт > 65536; раньше Substring(0, 65536)
            // на строке длиной 40000 бросал ArgumentOutOfRangeException
            object state = Activator.CreateInstance(stateType);
            string result = null;
            bool threw = false;
            try
            {
                result = (string)sanitize.Invoke(null, new[] {
                    (object)new string('Я', 40000), (object)0, state });
            }
            catch (Exception ex)
            {
                threw = true;
                Console.WriteLine("FAIL  H-1: 40K кириллицы бросил исключение: " + ex.InnerException?.Message);
            }

            // ТЗ v0.4.3 L-1/M-2: полные проверки перенесены в Test_V043_Sanitize_BytesBudgetActual;
            // здесь — регрессия исходного краха: без исключения на много-байтовых строках.
            Console.WriteLine((!threw && result != null && result.Length == 40000 ? "PASS  " : "FAIL  ") +
                "H-1: 40K кириллицы — без исключения, данные полны" +
                (threw ? "" : " :: len=" + result.Length));
            if (threw || result == null || result.Length != 40000) _failures++;

            // 40000 ASCII — s.Length == byteCount == 40000 < 65536 → без усечения
            object state2 = Activator.CreateInstance(stateType);
            object ascii = sanitize.Invoke(null, new[] {
                (object)new string('a', 40000), (object)0, state2 });
            bool asciiTruncated = (bool)stateType.GetField("Truncated").GetValue(state2);
            Console.WriteLine((!asciiTruncated && ((string)ascii).Length == 40000 ? "PASS  " : "FAIL  ") +
                "H-1: 40K ASCII (< 64 KiB байт) — без усечения");
            if (asciiTruncated) _failures++;
        }

        // ---- ТЗ v0.4.2 H-2: IsInsideDirOrEqual (сценарий 3.6: folder == имя проекта) ----
        private static void Test_H2_IsInsideDirOrEqual()
        {
            int ok = 0;
            const int cases = 4;

            ok += ProjectArgs.IsInsideDirOrEqual("C:\\Projects\\road1", "C:\\Projects\\road1") ? 1 : 0;
            Console.WriteLine((ProjectArgs.IsInsideDirOrEqual("C:\\Projects\\road1", "C:\\Projects\\road1")
                ? "PASS  " : "FAIL  ") + "H-2: равные пути -> true (3.6: folder = имя проекта)");

            ok += ProjectArgs.IsInsideDirOrEqual("C:\\Projects\\road1\\file", "C:\\Projects\\road1") ? 1 : 0;
            Console.WriteLine((ProjectArgs.IsInsideDirOrEqual("C:\\Projects\\road1\\file", "C:\\Projects\\road1")
                ? "PASS  " : "FAIL  ") + "H-2: вложенный -> true");

            ok += !ProjectArgs.IsInsideDirOrEqual("C:\\Projects-evil\\x", "C:\\Projects") ? 1 : 0;
            Console.WriteLine((!ProjectArgs.IsInsideDirOrEqual("C:\\Projects-evil\\x", "C:\\Projects")
                ? "PASS  " : "FAIL  ") + "H-2: 'Projects-evil' не проходит префикс 'Projects'");

            bool strictEqual = ProjectArgs.IsInsideDir("C:\\Projects\\road1", "C:\\Projects\\road1");
            ok += !strictEqual ? 1 : 0;
            Console.WriteLine((!strictEqual ? "PASS  " : "FAIL  ") +
                "H-2: строгий IsInsideDir равенство не проходит (различие методов сохранено)");

            if (ok != cases) _failures += cases - ok;
        }

        // ---- ТЗ v0.4.2 (регрессия live-находки): NormalizeClientPath ----
        private static void Test_V042_NormalizeClientPath()
        {
            int ok = 0;
            const int cases = 8;

            // регрессия live-находки: удвоенные бэкслеши (из JSON) → одинарные
            ok += ProjectArgs.NormalizeClientPath("C:\\\\Projects\\\\road1") == "C:\\Projects\\road1" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("C:\\\\Projects\\\\road1") == "C:\\Projects\\road1"
                ? "PASS  " : "FAIL  ") + "N: 'C:\\\\Projects\\\\road1' -> 'C:\\Projects\\road1'");

            // нормальный путь — без изменений
            ok += ProjectArgs.NormalizeClientPath("C:\\Projects\\road1") == "C:\\Projects\\road1" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("C:\\Projects\\road1") == "C:\\Projects\\road1"
                ? "PASS  " : "FAIL  ") + "N: нормальный путь без изменений");

            // forward slashes → backslash
            ok += ProjectArgs.NormalizeClientPath("C:/Projects/road1") == "C:\\Projects\\road1" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("C:/Projects/road1") == "C:\\Projects\\road1"
                ? "PASS  " : "FAIL  ") + "N: 'C:/Projects/road1' -> 'C:\\Projects\\road1'");

            // UNC с «перестаранием» (4 ведущих) → ровно два ведущих
            ok += ProjectArgs.NormalizeClientPath("\\\\\\\\server\\\\share") == "\\\\server\\share" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("\\\\\\\\server\\\\share") == "\\\\server\\share"
                ? "PASS  " : "FAIL  ") + "N: UNC '\\\\\\\\server\\\\share' -> '\\\\server\\share'");

            // null / пустая — без изменений и без исключений
            ok += ProjectArgs.NormalizeClientPath(null) == null ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath(null) == null ? "PASS  " : "FAIL  ") +
                "N: null -> null");

            ok += ProjectArgs.NormalizeClientPath("") == "" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("") == "" ? "PASS  " : "FAIL  ") +
                "N: '' -> ''");

            // граничные: без исключений
            ok += ProjectArgs.NormalizeClientPath("C:") == "C:" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("C:") == "C:" ? "PASS  " : "FAIL  ") +
                "N: 'C:' без изменений");

            ok += ProjectArgs.NormalizeClientPath("C:\\\\a") == "C:\\a" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("C:\\\\a") == "C:\\a" ? "PASS  " : "FAIL  ") +
                "N: 'C:\\\\a' -> 'C:\\a'");

            if (ok != cases) _failures += cases - ok;
        }

        // ---- ТЗ v0.4.3 UNC edge: ведущие разделители (ТЗ §1) ----
        private static void Test_V043_NormalizeClientPath_UNC()
        {
            int ok = 0;
            const int cases = 6;

            // \\server\\share (2 ведущих, раздвоенный разделитель) — без изменений
            ok += ProjectArgs.NormalizeClientPath("\\\\server\\\\share") == "\\\\server\\share" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("\\\\server\\\\share") == "\\\\server\\share"
                ? "PASS  " : "FAIL  ") + "UNC: 4 ведущих + раздвоенный -> 2 ведущих + одинарный");

            // \\a\\b (2 ведущих) — без изменений
            ok += ProjectArgs.NormalizeClientPath("\\a\\b") == "\\a\\b" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("\\a\\b") == "\\a\\b"
                ? "PASS  " : "FAIL  ") + "UNC: 2 ведущих — без изменений");

            // \\server (2 ведущих, без share) — без изменений
            ok += ProjectArgs.NormalizeClientPath("\\server") == "\\server" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("\\server") == "\\server"
                ? "PASS  " : "FAIL  ") + "UNC: 2 ведущих без share — без изменений");

            // \\server (2 ведущих, без share) — без изменений
            ok += ProjectArgs.NormalizeClientPath("\\\\server") == "\\\\server" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("\\\\server") == "\\\\server"
                ? "PASS  " : "FAIL  ") + "UNC: 2 ведущих без share — без изменений");

            // C:\a\\b (двойной mid-path) → C:\a\b
            ok += ProjectArgs.NormalizeClientPath("C:\\a\\\\b") == "C:\\a\\b" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("C:\\a\\\\b") == "C:\\a\\b"
                ? "PASS  " : "FAIL  ") + "UNC: двойной mid-path -> одинарный");

            // C:\a\b (нормальный) — без изменений
            ok += ProjectArgs.NormalizeClientPath("C:\\a\\b") == "C:\\a\\b" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("C:\\a\\b") == "C:\\a\\b"
                ? "PASS  " : "FAIL  ") + "UNC: нормальный путь — без изменений");

            if (ok != cases) _failures += cases - ok;
        }

        // ---- ТЗ v0.4.2 M-2: reserved с расширением (CON.txt → INVALID_ARGS) ----
        private static void Test_M2_Sanitize_ReservedWithExtension()
        {
            int ok = 0;
            const int cases = 5;

            foreach (string name in new[] { "CON.txt", "con.TXT", "COM1.zip", "NUL" })
            {
                string err = ProjectArgs.SanitizeProjectName(name, BridgeConfig.MaxProjectNameLength, out _);
                ok += err != null ? 1 : 0;
                Console.WriteLine((err != null ? "PASS  " : "FAIL  ") +
                    "M-2: '" + name + "' -> INVALID_ARGS");
            }

            string sn;
            string errOk = ProjectArgs.SanitizeProjectName("CONSOLE", BridgeConfig.MaxProjectNameLength, out sn);
            ok += errOk == null && sn == "CONSOLE" ? 1 : 0;
            Console.WriteLine((errOk == null ? "PASS  " : "FAIL  ") +
                "M-2: 'CONSOLE' (не reserved) -> OK :: " + sn);

            if (ok != cases) _failures += cases - ok;
        }

        // ---- ТЗ v0.4.3 M-1: reserved с несколькими точками (base до первой точки) ----
        private static void Test_V043_Sanitize_ReservedMultiDot()
        {
            int ok = 0;
            const int cases = 4;

            foreach (string name in new[] { "CON.tar.gz", "COM1.a.b" })
            {
                string err = ProjectArgs.SanitizeProjectName(name, BridgeConfig.MaxProjectNameLength, out _);
                ok += err != null ? 1 : 0;
                Console.WriteLine((err != null ? "PASS  " : "FAIL  ") +
                    "M-1: '" + name + "' -> INVALID_ARGS");
            }

            foreach (string name in new[] { "CONSOLE.x", "COM10.tar" })
            {
                string err = ProjectArgs.SanitizeProjectName(name, BridgeConfig.MaxProjectNameLength, out _);
                ok += err == null ? 1 : 0;
                Console.WriteLine((err == null ? "PASS  " : "FAIL  ") +
                    "M-1: '" + name + "' (не reserved) -> OK");
            }

            if (ok != cases) _failures += cases - ok;
        }

        // ---- ТЗ v0.4.3 M-2/L-1: кумулятивный бюджет — фактический вклад входа ----
        private static void Test_V043_Sanitize_BytesBudgetActual()
        {
            var sanitize = typeof(BridgeServer).GetMethod(
                "SanitizeObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static);
            var stateType = typeof(BridgeServer).GetNestedType("SanitizeState", BindingFlags.NonPublic);

            // 1) 40K кириллицы: byteCount = 80000 > 65536, но s.Length (40000) <= лимита —
            //    данные ПОЛНЫ, маркера и Truncated нет; Bytes = фактический byteCount (80000),
            //    а не Math.Min (65536) — раньше недооценивался (ТЗ v0.4.3 M-2)
            object state = Activator.CreateInstance(stateType);
            object cyr = sanitize.Invoke(null, new[] {
                (object)new string('Я', 40000), (object)0, state });
            bool cyrTruncated = (bool)stateType.GetField("Truncated").GetValue(state);
            long cyrBytes = Convert.ToInt64(stateType.GetField("Bytes").GetValue(state));
            Console.WriteLine((!cyrTruncated && cyrBytes == 80000 && ((string)cyr).Length == 40000
                ? "PASS  " : "FAIL  ") +
                "M-2: 40K кириллицы — Bytes=80000 (фактический), без маркера" +
                " :: Bytes=" + cyrBytes + ", truncated=" + cyrTruncated);
            if (cyrTruncated || cyrBytes != 80000) _failures++;

            // 2) 70000 ASCII: byteCount = 70000 > 65536 — реальная потеря данных:
            //    усечение по символам + маркер + Bytes = 70000
            object state2 = Activator.CreateInstance(stateType);
            object asc = sanitize.Invoke(null, new[] {
                (object)new string('a', 70000), (object)0, state2 });
            bool ascTruncated = (bool)stateType.GetField("Truncated").GetValue(state2);
            long ascBytes = Convert.ToInt64(stateType.GetField("Bytes").GetValue(state2));
            string ascStr = asc as string;
            Console.WriteLine((ascTruncated && ascStr != null &&
                ascStr.EndsWith("[Truncated]", StringComparison.Ordinal) &&
                ascBytes == 70000 ? "PASS  " : "FAIL  ") +
                "M-2: 70K ASCII — маркер при реальном усечении, Bytes=70000" +
                " :: Bytes=" + ascBytes + ", truncated=" + ascTruncated);
            if (!ascTruncated || ascBytes != 70000) _failures++;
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
