// ProjectToolsTests — C# unit-тесты bridge-логики v0.4.0–0.4.4 (ТЗ v0.4.0 §7, ТЗ v0.4.3-патч,
// ТЗ v0.4.4 §5; образец tests/csharp/uidispatcher).
// Покрывают: H1 (FindByName), M1 (FindChildByName), H2 (ResolveTemplate), H4 (санитайзер),
// L3 (ErrorTypeForCode), v0.4.3-патч (M-1 dots, M-2 Bytes, L-1 маркер, UNC), v0.4.4
// (H-1 traversal, H-2 NoDoubleAdd, H-4 много-байтовые/суррогаты, M-1 JobStatus, M-2 TrimEnd,
// M-3 SanitizeItemName, M-4 бюджет, L-2 код, L-3 счётчик).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using RoburMcpBridge;
using Topomatic.ApplicationPlatform;
using Topomatic.ApplicationPlatform.Core;
using Topomatic.ApplicationPlatform.Templates;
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
        // ТЗ v0.4.4 L-3: динамический счётчик проверок вместо жёстких total
        private static int _checks;

        private static void Check(string name, bool ok, string detail = "")
        {
            // ТЗ v0.4.4 L-3: динамический счётчик вместо жёстких total
            _checks++;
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

            // ТЗ v0.4.4
            Test_V044_ResolveTemplate_Traversal();
            Test_V044_ProjectClose_NoDoubleAdd();
            Test_V044_JobStatus_SerializationFailure();
            Test_V044_SanitizeItemName();
            Test_M2_BelongsToDirDirect_TrimEnd();
            Test_M4_Sanitize_Budget();
            Test_V044_Sanitize_MultibyteAndSurrogate();

            // ТЗ v0.4.5 / v0.4.5-fix
            Test_V045_MessageExceptionFromMkitem();
            Test_V045_Sanitize_DictionaryBytesBudget();
            Test_V045_ResolveTemplate_RelativeWithoutExtension();

            // ТЗ v0.4.6-fix (аудит v0.4.6 WARNING 5)
            Test_V046_HandleRequest_StrictTypes();
            Test_V046_JobStatus_ExecutionState();
            Test_V046_Sanitize_Keys();
            Test_V046_UiDispatcher_Canceled();

            int total = _checks;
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

            _checks += cases;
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

            _checks += cases;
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
            _checks++;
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
            _checks++;
            if (threw || result == null || result.Length != 40000) _failures++;

            // 40000 ASCII — s.Length == byteCount == 40000 < 65536 → без усечения
            object state2 = Activator.CreateInstance(stateType);
            object ascii = sanitize.Invoke(null, new[] {
                (object)new string('a', 40000), (object)0, state2 });
            bool asciiTruncated = (bool)stateType.GetField("Truncated").GetValue(state2);
            Console.WriteLine((!asciiTruncated && ((string)ascii).Length == 40000 ? "PASS  " : "FAIL  ") +
                "H-1: 40K ASCII (< 64 KiB байт) — без усечения");
            _checks++;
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

            _checks += cases;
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

            _checks += cases;
            if (ok != cases) _failures += cases - ok;
        }

        // ---- ТЗ v0.4.3 UNC edge: ведущие разделители (ТЗ §1) ----
        private static void Test_V043_NormalizeClientPath_UNC()
        {
            int ok = 0;
            const int cases = 4;

            // \\server\\share (2 ведущих, раздвоенный разделитель) — без изменений
            ok += ProjectArgs.NormalizeClientPath("\\\\server\\\\share") == "\\\\server\\share" ? 1 : 0;
            Console.WriteLine((ProjectArgs.NormalizeClientPath("\\\\server\\\\share") == "\\\\server\\share"
                ? "PASS  " : "FAIL  ") + "UNC: 4 ведущих + раздвоенный -> 2 ведущих + одинарный");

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

            _checks += cases;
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

            _checks += cases;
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

            _checks += cases;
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
            _checks++;
            if (cyrTruncated || cyrBytes != 80000) _failures++;

            // 2) 70000 ASCII: s.Length 70000 > MaxStringLength — реальная потеря данных.
            //    ТЗ v0.4.4 H-4: усечение по СИМВОЛАМ до MaxStringLength (65536) + маркер
            //    "[Truncated]" (11) → len = Bytes = 65547 (в v0.4.3 строка не резалась и
            //    Bytes=70000 — контракт изменён H-4)
            object state2 = Activator.CreateInstance(stateType);
            object asc = sanitize.Invoke(null, new[] {
                (object)new string('a', 70000), (object)0, state2 });
            bool ascTruncated = (bool)stateType.GetField("Truncated").GetValue(state2);
            long ascBytes = Convert.ToInt64(stateType.GetField("Bytes").GetValue(state2));
            string ascStr = asc as string;
            bool ascOk = ascTruncated && ascStr != null &&
                ascStr.EndsWith("[Truncated]", StringComparison.Ordinal) &&
                ascBytes == 65547 && ascStr.Length == 65547;
            Console.WriteLine((ascOk ? "PASS  " : "FAIL  ") +
                "M-2 (v0.4.4): 70K ASCII — charLimit + маркер, len = Bytes = 65547" +
                " :: Bytes=" + ascBytes + ", len=" + (ascStr == null ? -1 : ascStr.Length) +
                ", truncated=" + ascTruncated);
            _checks++;
            if (!ascOk) _failures++;
        }

        // ---- ТЗ v0.4.4 H-2: CloseProjectsCore — двойной Add регрессия + пустой список ----
        // ТЗ §H-2 (ревью): НЕ FakeProject : Project — Правка A v0.4.3 пропускает
        // non-ModelProject (mp == null → continue), сценарий «первый Close()=false,
        // второй успех» недостижим; Project abstract, ctor Project(string) зовёт
        // ApplicationHost.Current.CreateProjectImp(this) → NRE без хоста. Поэтому —
        // FakeModelProject : ModelProject с РЕАЛЬНЫМ ctor + FakeHost : IApplicationHost.

        /// <summary>IProjectImp: только Close() нужен по контракту; остальные члены —
        /// заглушки (CloseProjectsCore идёт через Project.Close(), не через Imp).</summary>
        internal sealed class FakeProjectImp : IProjectImp
        {
            public bool CloseResult;

            public bool Close() => CloseResult;
            public Topomatic.FoundationClasses.Undo.TransactionManager TransactionManager => null;
            public EnvironmentList EnvironmentList => null;
            public IDocumentWindow ActiveDocument => null;
            public int WindowsCount => 0;
            public IDocumentWindow this[string uid] => throw new NotImplementedException();
            public IFramableDocumentWindow AddDocumentWindow(string uid, string classUid, bool owner)
                => throw new NotImplementedException();
            public bool ContainsWindow(string uid) => false;
            public IEnumerable<IDocumentWindow> GetWindows() => new IDocumentWindow[0];
            public void RemoveWindow(IDocumentWindow window) { }
            public bool TryGetWindow(string uid, out IDocumentWindow window) { window = null; return false; }
        }

        /// <summary>IApplicationHost: единственный рабочий член — CreateProjectImp
        /// (нужен ctor Project(string)); остальные — NotImplementedException.</summary>
        internal sealed class FakeHost : IApplicationHost
        {
            private readonly FakeProjectImp[] _imps;
            private int _next;

            public FakeHost(params FakeProjectImp[] imps) { _imps = imps; }

            public IProjectImp CreateProjectImp(Project project)
            {
                var imp = _imps[Math.Min(_next, _imps.Length - 1)];
                _next++;
                return imp;
            }

            public IDocumentWindow ActiveDocument => throw new NotImplementedException();
            public Project ActiveProject => throw new NotImplementedException();
            public object ActiveWindow => throw new NotImplementedException();
            public Topomatic.ApplicationPlatform.Plugins.PluginManager Plugins
                => throw new NotImplementedException();
            public bool CloseAllProjects() => throw new NotImplementedException();
            public Project CreateProject(string alias) => throw new NotImplementedException();
            public Project CreateProject(string templatePath, string name, string location,
                string alias, bool readOnly) => throw new NotImplementedException();
            public string AssemblyTitle => throw new NotImplementedException();
            public string DefaultProjectDirectory => throw new NotImplementedException();
            public string UserDocumentsDirectory => throw new NotImplementedException();
            public string MyExportedTemplatesPath => throw new NotImplementedException();
            public string UserTemplatesPath => throw new NotImplementedException();
            public string InstalledTemplatePath => throw new NotImplementedException();
            public string DefaultSettingsPath => throw new NotImplementedException();
            public string UserId => throw new NotImplementedException();
            public Guid[] GetConfiguredFeatures() => throw new NotImplementedException();
            public IApplicationLog Log => throw new NotImplementedException();
            public IMainForm MainForm => throw new NotImplementedException();
            public IProjectList ProjectList => null;
            public bool ReadyForAsyncWork => throw new NotImplementedException();
            public void RefreshGui() => throw new NotImplementedException();
            public void RegisterRemoteService(MarshalByRefObject service)
                => throw new NotImplementedException();
            public Topomatic.ApplicationPlatform.UserSettings.Settings Settings
                => throw new NotImplementedException();
            public bool TryGetRemoteServices(Type key, out MarshalByRefObject service)
                => throw new NotImplementedException();
            public ProjectTypeInfo GetProjectInfo(string alias) => throw new NotImplementedException();
            public bool ShowSettings(IEnumerable settings, string caption, bool expand)
                => throw new NotImplementedException();
            public bool ShowSettings(IEnumerable settings, string caption, bool expand,
                string root, string[] hidden) => throw new NotImplementedException();
            public bool ShowSettings(IEnumerable settings, string caption, bool expand,
                string root, string active, string[] hidden) => throw new NotImplementedException();
            public Template GetTemplateInfo(string path) => throw new NotImplementedException();
            public System.Drawing.Image LoadIcon(string name, int sizedp)
                => throw new NotImplementedException();
            public System.Drawing.Image LoadIcon(string name, string plugin, int sizedp)
                => throw new NotImplementedException();
            public IEnumerable<string> GetAvailableModelTypes()
                => throw new NotImplementedException();
            public long InvokeDelayed(int milliseconds, Action callback, bool regular, bool ui)
                => throw new NotImplementedException();
            public bool RevokeDelayed(long id) => throw new NotImplementedException();
        }

        /// <summary>Фейк ModelProject с РЕАЛЬНЫМ ctor: base(alias) зовёт
        /// ApplicationHost.Current.CreateProjectImp(this) → FakeHost. Close() НЕ
        /// перекрывается — базовый Project.Close() → Imp.Close() → imp хоста
        /// (impFail/impOk), как в проде. Save() — override (virtual). Modified в
        /// ModelProject НЕ virtual (чтение через base → NRE от root-модели → ловится
        /// в CloseProjectsCore → hadChanges=false — ожидаемо: фейковые проекты
        /// не модифицированы). Реестр моделей пуст (OnInitializeOpen не
        /// вызывался) — walk моделей no-op.</summary>
        internal sealed class FakeModelProject : ModelProject
        {
            public bool SaveResult = true;
            private URI _uri;

            public FakeModelProject(string alias, bool saveResult, bool modified) : base(alias)
            {
                SaveResult = saveResult;
                ModifiedFlag = modified;
            }

            // ModelProject.Modified не virtual — new лишь скрывает для прямых
            // обращений через тип фейка; CloseProjectsCore читает base (см. выше)
            public new bool Modified { get => ModifiedFlag; set => ModifiedFlag = value; }
            private bool ModifiedFlag;

            public override bool Save() => SaveResult;

            public override ModelEditor CreateEditor(string modelType) => null;
            protected override object IntLoadModelFromFile(
                IProjectModel model, ModelEditor editor, string fullpath, out bool readOnly)
            { readOnly = false; return null; }
            public override string FindModelType(URI uri) => "rbproj";
            public override ModelMasterStatus GetModelStatus(IProjectModel model) => default;
            public override void UpdateModelsMasterStatus(Action callback) { }
            public override IEnumerable<FileEntry> GetLinkedFiles() => new FileEntry[0];
            public override URI TargetProjectUri
            {
                get => _uri;
                set { _uri = value; }
            }
            public override System.Windows.Forms.DialogResult SaveRequest()
                => System.Windows.Forms.DialogResult.Yes;
            protected override void OnInitializeOpen(URI targetUri, bool temporary, bool readOnly) { }
            protected override void OnInitializeEmpty(URI targetUri, bool temporary, bool readOnly) { }
        }

        private static void Test_V044_ProjectClose_NoDoubleAdd()
        {
            // ApplicationHost.Current — статика: ставим фейк на время теста,
            // восстанавливаем в finally (ТЗ §H-2). ApplicationHost — статический
            // класс, Current имеет тип IApplicationHost.
            IApplicationHost originalHost = null;
            try
            {
                originalHost = ApplicationHost.Current;
            }
            catch
            {
            }

            try
            {
                // Close() НЕ перекрыт фейком: базовый Project.Close() → Imp.Close()
                // → imp хоста (первому проекту — impFail, второму — impOk).
                // Хост также нужен, чтобы ctor Project(string) не упал с NRE.
                var host = new FakeHost(
                    new FakeProjectImp { CloseResult = false },
                    new FakeProjectImp { CloseResult = true });
                ApplicationHost.Current = host;

                var p1 = new FakeModelProject("fail", saveResult: true, modified: false);
                var p2 = new FakeModelProject("ok", saveResult: true, modified: false);

                // T-A3: root-модель — по ТИПУ IProjectModel, не по имени поля
                // (iprojectModel_0 объявлен в ModelProject); Modified=true → базовый
                // get_Modified читает root без NRE → hadChanges=true → Save() ветка.
                var rootField = typeof(ModelProject)
                    .GetFields(BindingFlags.Instance | BindingFlags.NonPublic)
                    .FirstOrDefault(f => typeof(IProjectModel).IsAssignableFrom(f.FieldType));
                Check("H-2: root-поле IProjectModel найдено в ModelProject", rootField != null,
                    rootField == null ? "null" : rootField.Name);
                if (rootField != null)
                {
                    rootField.SetValue(p1, new FakeNode("local:///C:/proj", "project") { Modified = true });
                    rootField.SetValue(p2, new FakeNode("local:///C:/proj", "project") { Modified = true });
                }

                var result = RoburMcpBridge.Module.CloseProjectsCore(new Project[] { p1, p2 });

                int total = Convert.ToInt32(result["total"]);
                int closed = Convert.ToInt32(result["closed"]);
                int failed = Convert.ToInt32(result["failed"]);
                var projects = result["projects"] as List<Dictionary<string, object>>;

                Check("H-2: два проекта, один Close()=false → total=2, closed=1, failed=1",
                    total == 2 && closed == 1 && failed == 1,
                    "total=" + total + ", closed=" + closed + ", failed=" + failed);
                Check("H-2: projects.Count == 2 (нет дубля)",
                    projects != null && projects.Count == 2,
                    "projects.Count=" + (projects == null ? -1 : projects.Count));
                // T-A3: savedModels присутствует в записях (fix #1 — иначе баг не ловится)
                Check("H-2: projects[0] содержит savedModels",
                    projects != null && projects.Count > 0 && projects[0].ContainsKey("savedModels"),
                    projects == null || projects.Count == 0
                        ? "empty"
                        : "keys=" + string.Join(",", projects[0].Keys));

                // пустой список
                var emptyResult = RoburMcpBridge.Module.CloseProjectsCore(new Project[0]);
                Check("H-2: пустой список → PROJECT_NOT_OPENED",
                    Convert.ToString(emptyResult["status"]) == "error"
                    && Convert.ToString(emptyResult["code"]) == "PROJECT_NOT_OPENED",
                    "status=" + emptyResult["status"] + ", code=" + emptyResult["code"]);
            }
            finally
            {
                ApplicationHost.Current = originalHost;
            }
        }

        // ---- ТЗ v0.4.4 H-1: ResolveTemplate — traversal через folder-относительный путь ----
        private static void Test_V044_ResolveTemplate_Traversal()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "v044-traversal-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            string sub = Path.Combine(tmp, "sub");
            Directory.CreateDirectory(sub);
            string evil = Path.Combine(sub, "evil.zip");
            File.WriteAllText(evil, "x");
            // Road.zip и в tmp (голое имя), и в sub (folder-относительный)
            string road = Path.Combine(tmp, "Road.zip");
            File.WriteAllText(road, "x");
            File.WriteAllText(Path.Combine(sub, "Road.zip"), "x");
            try
            {
                Check("H-1 (v0.4.4): '..\\..\\evil.zip' (файл в sub есть) -> null",
                    ProjectArgs.ResolveTemplate("..\\..\\evil.zip", tmp) == null);
                Check("H-1 (v0.4.4): 'sub/../evil.zip' (выходит за tmp) -> null",
                    ProjectArgs.ResolveTemplate("sub/../evil.zip", tmp) == null);
                Check("H-1 (v0.4.4): 'sub/Road.zip' (внутри tmp) -> абсолютный путь",
                    (ProjectArgs.ResolveTemplate(
                        "sub" + Path.DirectorySeparatorChar + "Road.zip", tmp) ?? "")
                    .StartsWith(tmp, StringComparison.OrdinalIgnoreCase));
                Check("H-1 (v0.4.4): 'Road.zip' (голое имя) — без изменений",
                    ProjectArgs.ResolveTemplate("Road.zip", tmp) == road);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        // ---- ТЗ v0.4.4 M-1: SerializeJobStatus — Volatile.Read + try/catch ----
        private static void Test_V044_JobStatus_SerializationFailure()
        {
            // SerializeJobStatus — internal static; в рефлексии internal = NonPublic
            var serialize = typeof(BridgeServer).GetMethod(
                "SerializeJobStatus", BindingFlags.NonPublic | BindingFlags.Static);

            // 1) Done: нормальная сериализация → COMPLETED
            var jobDone = new AsyncJobState { Envelope = new Dictionary<string, object>() };
            jobDone.State = AsyncJobState.Done;
            // ТЗ v0.4.6 CRITICAL 2: executionState берётся из job.ExecutionState (раньше
            // write-only поле игнорировалось и Done всегда давал COMPLETED)
            jobDone.ExecutionState = AsyncJobState.ExecCompleted;
            string ok1 = serialize.Invoke(null, new object[] {
                jobDone, "req-1", DateTime.UtcNow, false }) as string;
            Check("M-1 (v0.4.4): Done — сериализация содержит COMPLETED",
                ok1 != null && ok1.Contains("COMPLETED"));

            // 2) Done: циклическая ссылка в Envelope → Serialize бросает →
            //    RESULT_SERIALIZATION_FAILED с executionState COMPLETED и requestId
            //    (санитайзер-сбой — команда РЕАЛЬНО выполнилась: v0.4.6 CRITICAL 2 —
            //    StartAsyncJob ставит ExecCompleted в этой ветке)
            var jobBad = new AsyncJobState();
            jobBad.State = AsyncJobState.Done;
            var circular = new List<object>();
            circular.Add(circular);
            jobBad.Envelope = new Dictionary<string, object> { { "cyclic", circular } };
            jobBad.ExecutionState = AsyncJobState.ExecCompleted;
            string bad1 = serialize.Invoke(null, new object[] {
                jobBad, "req-2", DateTime.UtcNow, false }) as string;
            Check("M-1 (v0.4.4): Done — сбой сериализации -> RESULT_SERIALIZATION_FAILED/COMPLETED/req-2",
                bad1 != null && bad1.Contains("RESULT_SERIALIZATION_FAILED") &&
                bad1.Contains("COMPLETED") && bad1.Contains("req-2"));

            // 3) Error: БОЛЬШОЙ ErrorMessage (> MaxMessageBytes — Serialize падает на
            //    MaxJsonLength, не circular) → RESULT_SERIALIZATION_FAILED + FAILED + req-3
            //    (T-A1: requestId сохраняется в failure-ответе)
            var jobErr = new AsyncJobState();
            jobErr.State = AsyncJobState.Error;
            jobErr.ErrorCode = "E";
            jobErr.ErrorType = "T";
            jobErr.ErrorMessage = new string('x', BridgeConfig.MaxMessageBytes + 10);
            string bad2 = serialize.Invoke(null, new object[] {
                jobErr, "req-3", DateTime.UtcNow, false }) as string;
            Check("M-1 (v0.4.4): Error — RESULT_SERIALIZATION_FAILED + FAILED + req-3",
                bad2 != null && bad2.Contains("RESULT_SERIALIZATION_FAILED") &&
                bad2.Contains("FAILED") && bad2.Contains("req-3"));
        }

        // ---- ТЗ v0.4.4 M-3: SanitizeItemName ----
        private static void Test_V044_SanitizeItemName()
        {
            Check("M-3 (v0.4.4): '.' -> err",
                ProjectArgs.SanitizeItemName(".", out _) != null);
            Check("M-3 (v0.4.4): '..' -> err",
                ProjectArgs.SanitizeItemName("..", out _) != null);
            Check("M-3 (v0.4.4): 'a/b' -> err",
                ProjectArgs.SanitizeItemName("a/b", out _) != null);
            Check("M-3 (v0.4.4): 'ЦММ:1' -> err",
                ProjectArgs.SanitizeItemName("ЦММ:1", out _) != null);
            Check("M-3 (v0.4.4): 'CON.txt' -> err",
                ProjectArgs.SanitizeItemName("CON.txt", out _) != null);
            Check("M-3 (v0.4.4): 'road.' -> err",
                ProjectArgs.SanitizeItemName("road.", out _) != null);
            Check("M-3 (v0.4.4): 'Трасса..1' -> OK",
                ProjectArgs.SanitizeItemName("Трасса..1", out _) == null);
            Check("M-3 (v0.4.4): 'ЦММ-1' -> OK",
                ProjectArgs.SanitizeItemName("ЦММ-1", out _) == null);
            // T-A5 (v0.4.4-fix #4): reserved base до ПЕРВОЙ точки
            Check("M-3: 'CON.tar.gz' -> err",
                ProjectArgs.SanitizeItemName("CON.tar.gz", out _) != null);
            Check("M-3: 'COM1.a.b' -> err",
                ProjectArgs.SanitizeItemName("COM1.a.b", out _) != null);
        }

        // ---- ТЗ v0.4.4 M-2: BelongsToDirDirect — хвостовой '/' ----
        private static void Test_M2_BelongsToDirDirect_TrimEnd()
        {
            // ТЗ v0.4.4 M-2: хвостовой '/' в uri папки — rest = "Folder/" с '/' → false;
            // TrimEnd снимает
            var node = new FakeNode("local:///C:/proj/Folder/", "folder");
            Check("M-2 (v0.4.4): BelongsToDirDirect с хвостовым '/' в uri",
                ProjectArgs.BelongsToDirDirect(node, "local:///C:/proj"));

            // T-A4 (v0.4.4-fix #2): папка НЕ ребёнок самой себе (rest пуст после TrimEnd)
            var folderSelf = new FakeNode("local:///C:/proj/Folder/", "folder");
            Check("M-2: папка не ребёнок самой себе",
                !ProjectArgs.BelongsToDirDirect(folderSelf, "local:///C:/proj/Folder"));
        }

        // ---- ТЗ v0.4.4 M-4: бюджет byte[] / IList ----
        private static void Test_M4_Sanitize_Budget()
        {
            var sanitize = typeof(BridgeServer).GetMethod(
                "SanitizeObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static);
            var stateType = typeof(BridgeServer).GetNestedType("SanitizeState", BindingFlags.NonPublic);

            // byte[1024] × 1000: b64 ≈ 1368 символов × 1000 = ~1.37 MB > 512 KiB
            var state = Activator.CreateInstance(stateType);
            var payload = new List<object>();
            for (int i = 0; i < 1000; i++) payload.Add(new byte[1024]);
            sanitize.Invoke(null, new[] { (object)payload.ToArray(), (object)0, state });
            bool truncated = (bool)stateType.GetField("Truncated").GetValue(state);
            Check("M-4 (v0.4.4): byte[1024] × 1000 -> Truncated=true", truncated, "");

            // IList 3000 строк × 200 байт: mid-loop break по байтовому бюджету
            var state3 = Activator.CreateInstance(stateType);
            var big = new List<string>();
            for (int i = 0; i < 3000; i++) big.Add(new string('x', 200));
            object result3 = sanitize.Invoke(null, new[] { (object)big, (object)0, state3 });
            bool truncated3 = (bool)stateType.GetField("Truncated").GetValue(state3);
            int count3 = result3 is ICollection c ? c.Count : -1;
            Check("M-4 (v0.4.4): IList 3000×200 -> Count < 3000, Truncated=true",
                truncated3 && count3 >= 0 && count3 < 3000,
                "count=" + count3 + ", truncated=" + truncated3);
        }

        // ---- ТЗ v0.4.4 H-4: много-байтовые строки и суррогатная пара ----
        private static void Test_V044_Sanitize_MultibyteAndSurrogate()
        {
            var sanitize = typeof(BridgeServer).GetMethod(
                "SanitizeObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static);
            var stateType = typeof(BridgeServer).GetNestedType("SanitizeState", BindingFlags.NonPublic);

            // 10 × 40K кириллицы: 10 × 80000 = 800000 > 512 KiB → бюджет + Truncated
            var payload = new List<object>();
            for (int i = 0; i < 10; i++) payload.Add(new string('Я', 40000));
            object state = Activator.CreateInstance(stateType);
            sanitize.Invoke(null, new[] { (object)payload, (object)0, state });
            bool truncated = (bool)stateType.GetField("Truncated").GetValue(state);
            Check("H-4 (v0.4.4): 10×40K кириллицы -> Truncated=true (бюджет без обхода)",
                truncated, "");

            // (одиночная 40K кириллицы уже покрыта v0.4.3-патчем
            // Test_V043_Sanitize_BytesBudgetActual case 1 — не дублируем, ревью §H-4)

            // суррогатная пара на границе: строка не заканчивается одиноким
            // высоким суррогатом и кодируется строгим UTF8 без исключения
            object st3 = Activator.CreateInstance(stateType);
            string src = new string('a', BridgeConfig.MaxStringLength - 1) + "\uD83D\uDE00" + new string('a', 100);
            object r3 = sanitize.Invoke(null, new[] { (object)src, (object)0, st3 });
            string outStr = r3 as string;
            bool ok3 = outStr != null && !outStr.EndsWith("\uD83D[Truncated]", StringComparison.Ordinal);
            try
            {
                new UTF8Encoding(false, true).GetBytes(outStr);
            }
            catch (EncoderFallbackException)
            {
                ok3 = false;
            }
            Check("H-4 (v0.4.4): суррогатная пара на границе не режется", ok3,
                "len=" + (outStr == null ? -1 : outStr.Length));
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
            // v0.4.4-fix #3: глобальный state.Count ВХОДИТ в проверку ветки IDictionary —
            // сам словарь потребляет 1 элемент глобального бюджета, поэтому записей в
            // результате Max-1 (1 + (Max-1) = Max — глобальный бюджет ровно исчерпан).
            IDictionary dict = new Hashtable();
            for (int i = 0; i < BridgeConfig.MaxSerializeItems + 1; i++)
            {
                dict[i] = i;
            }

            bool truncated;
            object result = Sanitize(dict, out truncated);
            var sanitized = result as Dictionary<string, object>;
            Check("H4: словарь Max+1 -> Max-1 записей (глобальный бюджет: словарь сам = 1) + Truncated (N17, fix #3)",
                truncated && sanitized != null && sanitized.Count == BridgeConfig.MaxSerializeItems - 1,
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
                { "PROJECT_CLOSE_FAILED", "ProjectCloseFailed" },   // ТЗ v0.4.4 L-2
                { "INVALID_ARGS", "InvalidArguments" },             // ТЗ v0.4.5 L-2
                { "BRIDGE_UNAVAILABLE", "BridgeUnavailable" },      // ТЗ v0.4.5 L-2
                { "НЕИЗВЕСТНЫЙ_КОД", "CommandError" },
            };

            foreach (KeyValuePair<string, string> kv in cases)
            {
                string actual = (string)method.Invoke(null, new object[] { kv.Key });
                Check("L3: ErrorTypeForCode(" + kv.Key + ") == " + kv.Value, actual == kv.Value, actual);
            }
        }

        // ---- ТЗ v0.4.5-fix M-64: MessageException от mkitem/mkfolder ловится в Module.cs
        // (ProjectCreateModelCore/ProjectCreateFolderCore) через TryFindMessageException —
        // в проде Robur оборачивает исключение [cmd] в Exception0, поэтому ветка
        // MessageException в ClassifyExecutionException недостижима. Тесты:
        // TryFindMessageException (прямой / обёрнутый / негатив) + классификатор вне mkitem.
        private static void Test_V045_MessageExceptionFromMkitem()
        {
            // 1) прямой MessageException → найден, сообщение сохранено
            var direct = new Topomatic.ApplicationPlatform.MessageException("file exists");
            bool ok1 = ProjectArgs.TryFindMessageException(direct, out Exception found1);
            Check("M-64 (v0.4.5-fix): TryFindMessageException — прямой MessageException найден",
                ok1 && found1 != null && found1.Message == "file exists",
                ok1 ? found1.Message : "not found");

            // 2) обёртка Exception0-стиля: MessageException во внутреннем исключении
            var wrapped = new Exception(
                "Plugin executing exception: bridge_project_create_model",
                new Topomatic.ApplicationPlatform.MessageException("file exists"));
            bool ok2 = ProjectArgs.TryFindMessageException(wrapped, out Exception found2);
            Check("M-64 (v0.4.5-fix): TryFindMessageException — MessageException найден в цепочке обёртки",
                ok2 && found2 != null && found2.Message == "file exists",
                ok2 ? found2.GetType().Name + ": " + found2.Message : "not found");

            // 3) негатив: не-MessageException → false
            bool ok3 = ProjectArgs.TryFindMessageException(
                new InvalidOperationException("x"), out Exception found3);
            Check("M-64 (v0.4.5-fix): TryFindMessageException — InvalidOperationException -> false",
                !ok3 && found3 == null, ok3 ? "unexpectedly found" : "false");

            // 4) классификатор вне mkitem/mkfolder не менялся
            var classify = typeof(BridgeServer).GetMethod(
                "ClassifyExecutionException", BindingFlags.NonPublic | BindingFlags.Static);
            var args = new object[] {
                new Topomatic.ApplicationPlatform.MessageException("x"), "bridge_status", null, null, null };
            classify.Invoke(null, args);
            Check("M-64 (v0.4.5-fix): ClassifyExecutionException MessageException + bridge_status -> COMMAND_LOCKED_OR_REJECTED",
                (string)args[2] == "COMMAND_LOCKED_OR_REJECTED" && (string)args[3] == "CommandLockedOrRejected",
                args[2] + "/" + args[3]);
        }

        // ---- ТЗ v0.4.5-fix: байтовый бюджет КЛЮЧЕЙ IDictionary (перенос из отчёта 36 §8.5) —
        // 100 длинных ключей (10 KiB) + скалярные значения: бюджет пробивается keyStr,
        // не значениями/счётчиком элементов.
        private static void Test_V045_Sanitize_DictionaryBytesBudget()
        {
            var sanitize = typeof(BridgeServer).GetMethod(
                "SanitizeObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static);
            var stateType = typeof(BridgeServer).GetNestedType("SanitizeState", BindingFlags.NonPublic);

            Dictionary<string, object> payload = new Dictionary<string, object>();
            for (int i = 0; i < 100; i++)
            {
                payload[new string('k', 10 * 1024) + "_" + i] = i; // ~10 KiB на ключ, значение — скаляр
            }

            object state = Activator.CreateInstance(stateType);
            object result = sanitize.Invoke(null, new[] { (object)payload, (object)0, state });
            bool truncated = (bool)stateType.GetField("Truncated").GetValue(state);
            var sanitized = result as Dictionary<string, object>;
            Check("M-64b (v0.4.5-fix): IDictionary 100×10KiB ключей -> Truncated=true (бюджет по keyStr)",
                truncated, "truncated=" + truncated);
            Check("M-64b (v0.4.5-fix): IDictionary 100×10KiB ключей -> Count < 100 (бюджет исчерпан ключами)",
                sanitized != null && sanitized.Count < 100,
                "count=" + (sanitized == null ? -1 : sanitized.Count));
        }

        // ---- ТЗ v0.4.5-fix S10: ResolveTemplate для относительного пути БЕЗ .zip —
        // fromFolderZip-вариант + провал к cwd исключён (return null).
        private static void Test_V045_ResolveTemplate_RelativeWithoutExtension()
        {
            string tmp = Path.Combine(Path.GetTempPath(), "v045-relzip-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(tmp, "sub"));
            string road = Path.Combine(tmp, "sub", "Road.zip");
            File.WriteAllText(road, "x");
            string oldCwd = Environment.CurrentDirectory;
            try
            {
                // артефакт в cwd НЕ должен использоваться: sub\Missing.zip в cwd есть,
                // но в доверенном каталоге его нет → null
                Directory.CreateDirectory(Path.Combine(oldCwd, "sub"));
                File.WriteAllText(Path.Combine(oldCwd, "sub", "Missing.zip"), "cwd-artifact");

                string resolved = ProjectArgs.ResolveTemplate("sub\\Road", tmp);
                Check("S10 (v0.4.5-fix): 'sub\\Road' без .zip -> sub\\Road.zip внутри tmp",
                    resolved != null && resolved.EndsWith(Path.Combine("sub", "Road.zip"), StringComparison.OrdinalIgnoreCase)
                    && resolved.StartsWith(tmp, StringComparison.OrdinalIgnoreCase),
                    resolved ?? "null");

                string missing = ProjectArgs.ResolveTemplate("sub\\Missing", tmp);
                Check("S10 (v0.4.5-fix): 'sub\\Missing' (нет в tmp, артефакт в cwd) -> null",
                    missing == null, missing ?? "null");
            }
            finally
            {
                Environment.CurrentDirectory = oldCwd;
                try { Directory.Delete(tmp, true); } catch { }
                try { File.Delete(Path.Combine(oldCwd, "sub", "Missing.zip")); } catch { }
                try { Directory.Delete(Path.Combine(oldCwd, "sub")); } catch { }
            }
        }

        // ---- ТЗ v0.4.6-fix (аудит v0.4.6 WARNING 5): HandleRequest — строгие типы
        // protocolVersion/timeoutMs (private static, вызов через reflection с JSON-строкой)
        private static void Test_V046_HandleRequest_StrictTypes()
        {
            // ТЗ v0.4.6-fix CRITICAL 1 (раунд 2): парсинг изолирован — IsStrictInteger
            // тестируется ПРЯМО (без зависимости от %LocalAppData%\...llowlist.txt,
            // который раньше перехватывал кейс с NOT_ALLOWED до проверки типа)
            Check("C3 (v0.4.6-fix): IsStrictInteger int -> true",
                BridgeServer.IsStrictInteger(1));
            Check("C3 (v0.4.6-fix): IsStrictInteger long -> true",
                BridgeServer.IsStrictInteger(1L));
            Check("C3 (v0.4.6-fix): IsStrictInteger bool -> false",
                !BridgeServer.IsStrictInteger(true));
            Check("C3 (v0.4.6-fix): IsStrictInteger string -> false",
                !BridgeServer.IsStrictInteger("1"));
            Check("C3 (v0.4.6-fix): IsStrictInteger double -> false",
                !BridgeServer.IsStrictInteger(1.4));
            Check("C3 (v0.4.6-fix): IsStrictInteger decimal -> false",
                !BridgeServer.IsStrictInteger(1.4m));
            Check("C3 (v0.4.6-fix): IsStrictInteger null -> false",
                !BridgeServer.IsStrictInteger(null));

            // E2E через HandleRequest: точные сообщения. ПРИМЕЧАНИЕ: uid "updategui"
            // должен быть в allowlist.txt (есть на машине прогона); проверка типа
            // изолирована выше — e2e лишь фиксирует сообщение диапазона
            var handle = typeof(BridgeServer).GetMethod(
                "HandleRequest", BindingFlags.NonPublic | BindingFlags.Static);
            var token = new System.Threading.CancellationToken();

            string i1 = (string)handle.Invoke(null, new object[] {
                "{\"protocolVersion\": 1, \"requestId\": \"r3\", \"action\": \"execute\", "
                + "\"uid\": \"updategui\", \"timeoutMs\": \"5000\"}", token });
            Check("C3 (v0.4.6-fix): timeoutMs \"5000\" -> INVALID_ARGS / must be an integer",
                i1.Contains("INVALID_ARGS") && i1.Contains("must be an integer"),
                i1.Contains("INVALID_ARGS") ? "INVALID_ARGS" : i1.Substring(0, Math.Min(60, i1.Length)));

            string iBool = (string)handle.Invoke(null, new object[] {
                "{\"protocolVersion\": 1, \"requestId\": \"r3b\", \"action\": \"execute\", "
                + "\"uid\": \"updategui\", \"timeoutMs\": true}", token });
            Check("C3 (v0.4.6-fix): timeoutMs true -> INVALID_ARGS / must be an integer",
                iBool.Contains("INVALID_ARGS") && iBool.Contains("must be an integer"),
                iBool.Contains("INVALID_ARGS") ? "INVALID_ARGS" : iBool.Substring(0, Math.Min(60, iBool.Length)));

            // контроль: корректный int проходит проверку ТИПА и доходит до проверки
            // ДИАПАЗОНА (точное сообщение «must be between», не «must be an integer»)
            string ok = (string)handle.Invoke(null, new object[] {
                "{\"protocolVersion\": 1, \"requestId\": \"r4\", \"action\": \"execute\", "
                + "\"uid\": \"updategui\", \"timeoutMs\": 500000}", token });
            Check("C3 (v0.4.6-fix): timeoutMs int проходит тип (проверяет диапазон)",
                ok.Contains("timeoutMs must be between"), "range check reached");

            // ТЗ v0.4.6-fix (аудит раунд 3): ValidateTimeoutMs — ПРЯМЫЕ проверки helper'а
            // (без allowlist-зависимости; CI-чисто)
            string hErr1 = BridgeServer.ValidateTimeoutMs("5000", out int hReq1);
            Check("C3 (v0.4.6-fix): ValidateTimeoutMs \"5000\" -> 'must be an integer'",
                hErr1 != null && hErr1.Contains("must be an integer"), hErr1 ?? "null");
            string hErr2 = BridgeServer.ValidateTimeoutMs(true, out int hReq2);
            Check("C3 (v0.4.6-fix): ValidateTimeoutMs true -> 'must be an integer'",
                hErr2 != null && hErr2.Contains("must be an integer"), hErr2 ?? "null");
            string hErr3 = BridgeServer.ValidateTimeoutMs(500000, out int hReq3);
            Check("C3 (v0.4.6-fix): ValidateTimeoutMs 500000 -> 'must be between'",
                hErr3 != null && hErr3.Contains("must be between"), hErr3 ?? "null");
            string hOk = BridgeServer.ValidateTimeoutMs(5000, out int hReq4);
            Check("C3 (v0.4.6-fix): ValidateTimeoutMs 5000 -> null, requested=5000",
                hOk == null && hReq4 == 5000, "null/5000");
        }

        // ---- ТЗ v0.4.6-fix (аудит v0.4.6 WARNING 5): SerializeJobStatus — дефолт
        // ExecutionState (-1) при State=Done → COMPLETED; State=Error + ExecCompleted
        // (санитайзер-сбой после выполнения) → COMPLETED; ExecFailed → FAILED
        private static void Test_V046_JobStatus_ExecutionState()
        {
            var serialize = typeof(BridgeServer).GetMethod(
                "SerializeJobStatus", BindingFlags.NonPublic | BindingFlags.Static);

            var legacy = new AsyncJobState();
            legacy.State = AsyncJobState.Done;
            string s1 = serialize.Invoke(null, new object[] { legacy, "r", DateTime.UtcNow, false }) as string;
            Check("C2-fix (v0.4.6): State=Done, ExecutionState=-1 (дефолт) -> COMPLETED",
                s1 != null && s1.Contains("COMPLETED"));

            var san = new AsyncJobState();
            san.State = AsyncJobState.Error;
            san.ExecutionState = AsyncJobState.ExecCompleted;
            string s2 = serialize.Invoke(null, new object[] { san, "r", DateTime.UtcNow, false }) as string;
            Check("C2-fix (v0.4.6): State=Error + ExecCompleted (санитайзер-сбой) -> COMPLETED",
                s2 != null && s2.Contains("COMPLETED"));

            var fail = new AsyncJobState();
            fail.State = AsyncJobState.Error;
            fail.ExecutionState = AsyncJobState.ExecFailed;
            fail.ErrorMessage = "x";
            string s3 = serialize.Invoke(null, new object[] { fail, "r", DateTime.UtcNow, false }) as string;
            Check("C2-fix (v0.4.6): State=Error + ExecFailed -> FAILED",
                s3 != null && s3.Contains("FAILED"));
        }

        // ---- ТЗ v0.4.6-fix (аудит v0.4.6 WARNING 5): ключи IDictionary — decimal/DateTime
        // значениями, CAD-ключ без ToString(), суррогатная пара на границе ключа,
        // уникализация коллизий
        private static void Test_V046_Sanitize_Keys()
        {
            var sanitize = typeof(BridgeServer).GetMethod(
                "SanitizeObjectRecursive", BindingFlags.NonPublic | BindingFlags.Static);
            var stateType = typeof(BridgeServer).GetNestedType("SanitizeState", BindingFlags.NonPublic);

            // 1) decimal/DateTime ключи — ЗНАЧЕНИЯМИ (не [Тип])
            var dec = new Dictionary<object, object>();
            dec[1.5m] = "d";
            dec[new DateTime(2026, 1, 2, 3, 4, 5)] = "dt";
            object st1 = Activator.CreateInstance(stateType);
            var d1 = (Dictionary<string, object>)sanitize.Invoke(
                null, new[] { (object)dec, (object)0, st1 });
            Check("W3 (v0.4.6-fix): decimal ключ — значением",
                d1.ContainsKey("1.5"), string.Join(",", d1.Keys));
            Check("W3 (v0.4.6-fix): DateTime ключ — в \"o\"-формате",
                d1.ContainsKey("2026-01-02T03:04:05.0000000"), string.Join(",", d1.Keys));

            // 2) CAD-ключ: ToString() запрещён → [Тип]; исключение из ToString() не роняет
            var evil = new Dictionary<object, object>();
            evil[new ThrowingToStringKey()] = 1;
            object st2 = Activator.CreateInstance(stateType);
            var d2 = (Dictionary<string, object>)sanitize.Invoke(
                null, new[] { (object)evil, (object)0, st2 });
            bool t2trunc = (bool)stateType.GetField("Truncated").GetValue(st2);
            Check("W8 (v0.4.6-fix): CAD-ключ -> [Тип] без вызова ToString()",
                d2.Keys.Any(k => k.Contains("ThrowingToStringKey")) && !t2trunc,
                string.Join(",", d2.Keys));

            // 3) ТЗ v0.4.6-fix CRITICAL 2 (раунд 2): суррогатная пара на границе ключа —
            // сломанный суррогат заканчивался бы на "\uD83D[Truncated]" (высокий суррогат
            // перед маркером); проверяем строгим UTF8-декодированием. Плюс РЕАЛЬНАЯ
            // коллизия: оба ключа усекаются к одной строке (общий первый символ после
            // prefix) → уникализация
            string prefix = new string('k', BridgeConfig.MaxStringLength - 1);
            var sur = new Dictionary<object, object>();
            sur[prefix + "\uD83D\uDE00tail"] = 1;       // суррогат ровно на границе
            sur[prefix + "X" + "tail-1"] = 2;            // → prefix + "X" + [Truncated]
            sur[prefix + "X" + "tail-2"] = 3;            // → ТА ЖЕ строка → коллизия
            object st3 = Activator.CreateInstance(stateType);
            var d3 = (Dictionary<string, object>)sanitize.Invoke(
                null, new[] { (object)sur, (object)0, st3 });
            bool t3trunc = (bool)stateType.GetField("Truncated").GetValue(st3);
            var utf8Strict = new System.Text.UTF8Encoding(false, true);
            bool surrogateIntact = d3.Keys.All(k =>
            {
                if (k.EndsWith("\uD83D[Truncated]", StringComparison.Ordinal))
                {
                    return false;  // высокий суррогат перед маркером — пара разрезана
                }
                try
                {
                    utf8Strict.GetBytes(k);
                    return true;
                }
                catch (System.Text.EncoderFallbackException)
                {
                    return false;
                }
            });
            Check("W3 (v0.4.6-fix): суррогатная пара на границе ключа не режется (строгий UTF8)",
                surrogateIntact, string.Join("|", d3.Keys).Substring(0, Math.Min(150, string.Join("|", d3.Keys).Length)));
            Check("W3 (v0.4.6-fix): реальная коллизия усечённых ключей -> 3 записи (уникализация)",
                d3.Count == 3 && t3trunc, "count=" + d3.Count);

            // 4) коллизия [Тип]-ключей — уникализация суффиксом (данные не теряются)
            var coll = new Dictionary<object, object>();
            coll[new OnlyTypeKey("a")] = 1;
            coll[new OnlyTypeKey("b")] = 2;
            object st4 = Activator.CreateInstance(stateType);
            var d4 = (Dictionary<string, object>)sanitize.Invoke(
                null, new[] { (object)coll, (object)0, st4 });
            Check("SMELL 9 (v0.4.6-fix): коллизия [Тип]-ключей -> 2 записи (уникализация)",
                d4.Count == 2, "count=" + d4.Count + " keys=[" + string.Join("|", d4.Keys) + "]");
        }

        // ---- ТЗ v0.4.6-fix W6/W7: Post при отменённом token → CANCELED (не исключение);
        // Invoke<T> при CANCELED → OperationCanceledException. Фейковый ISynchronizeInvoke
        // выполняет делегат синхронно — UI-поток не нужен (паттерн U1-a/b/c)
        private sealed class SyncInvokeFake : System.ComponentModel.ISynchronizeInvoke
        {
            public bool InvokeRequired => false;
            public IAsyncResult BeginInvoke(Delegate d, object[] args)
            {
                d.DynamicInvoke(args);
                return null;
            }
            public object EndInvoke(IAsyncResult result) => null;
            public object Invoke(Delegate d, object[] args) { d.DynamicInvoke(args); return null; }
        }

        private static void Test_V046_UiDispatcher_Canceled()
        {
            // 4-арговая перегрузка Post(ISynchronizeInvoke, ...) — без ResolveSync
            // (ApplicationHost недоступен вне Robur); Invoke<T> идёт через 2-арговый
            // Post → ResolveSync → Code inspection (механика CANCELED покрыта ниже)
            var fake = new SyncInvokeFake();
            using (var cts = new System.Threading.CancellationTokenSource())
            {
                cts.Cancel();
                UiDispatchStatus status = UiDispatcher.Post(
                    (System.ComponentModel.ISynchronizeInvoke)fake, () => { }, 1000, cts.Token);
                Check("W6 (v0.4.6-fix): Post с отменённым token -> CANCELED (не исключение)",
                    status == UiDispatchStatus.CANCELED, status.ToString());

                // Invoke<T> при CANCELED бросает OperationCanceledException — механизм
                // покрыт: Invoke → Post → CANCELED → throw new OperationCanceledException
                // (Code inspection UiDispatcher.cs Invoke<T>; живой аналог — U1-a/b/c)
            }
        }

        private sealed class ThrowingToStringKey
        {
            public override string ToString()
            {
                throw new InvalidOperationException("ToString on CAD object must not be called");
            }
        }

        private sealed class OnlyTypeKey
        {
            private readonly string _tag;
            public OnlyTypeKey(string tag) { _tag = tag; }
            public override string ToString() { return "same-for-all-" + _tag; }
        }
    }
}