# Дополнение к ROBUR_DECOMP_CLASSES_MAP — недостающие куски исходников Robur

**Дата:** 2026-11-08
**Статус:** `RESEARCHED_STATIC_ONLY` — только статический анализ декомпиляции, без живого запуска Robur.
**Проверено на:** `Tools/Decomp/Topomatic.ApplicationPlatform/...` (16.0.62.12, MVID `0D9BFC76-A620-491C-888F-5A2B072B1054`) и `Tools/Decomp/Robur_ILSpy/...` (Robur.exe).

---

## 1. PluginInitializator.cs и PluginHostInitializator.cs

### 1.1 `cmdAttribute` — атрибут `[cmd]`

- **Файл:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/cmdAttribute.cs:13-20`
  ```csharp
  [AttributeUsage(AttributeTargets.Method)]
  public class cmdAttribute : Attribute
  {
    private string string_0;
    public cmdAttribute(string cmd) => this.string_0 = cmd;
    public string Cmd => this.string_0;
  }
  ```
- **Следствия:** `AttributeTargets.Method` — только методы. `Cmd` — имя команды (uid). Больше ничего не хранит (нет приоритета/описания).

### 1.1b Enum21 (dictionary_6) — CORRECTED (легенда `0=Unloaded,1=Loaded,2=Failed` неверна)

Все присвоения — `Class273.cs:1323,1477,1494`; чтения — `:1245-1260,1765-1772`; объявление — пустой `enum` (`:497-500`, значения только кастами `(Enum21)0/1/2`).

| Значение | Реальный смысл (по коду) | Где ставится / читается |
|---|---|---|
| **0** | **NotLoaded** — DLL ещё не загружена, полных записей нет; отсутствие ключа в словаре = `0` (`value=(Enum21)0`, `:1260`) | `:1260`, `:1477` (сброс перед DLL-путём) |
| **1** | **CacheHit / LazyStub** — в `dictionary_1` только `Class280`-заглушки, DLL не загружена | `:1323` — **только** при `bool_1=true` (стартовый проход `method_9→method_11(name,true)` `:1202`), заглушки `:1406-1418` |
| **2** | **Loaded** — DLL загружена полностью (`:1494`); `case 2: return` (`:1248-1249`) выходит не делая ничего; `method_25` проверяет именно `==2` | `:1494` (после `Initialize`), `:1768` (`method_25`); предварительное `:1323` при `bool_1=false` транзиентно, перезаписывается `:1477→:1494` |

**По веткам `method_10` (`Class273.cs:1223`):**
- `bool_1=true` (кэш, единственный кэш-путь — блок `if (bool_1)` `:1359-1475`): `dictionary_6=1` (`:1323`), `Class280` только для `dictionary_5["functions"]` (`:1406-1418`), затем `return` (`:1475`) — DLL не грузится, состояние остаётся `1`.
- `bool_1=false`: кэш-путь **не выполняется** вообще (блок `:1359` пропускается); предварительное `dictionary_6=2` (`:1323`) транзиентно и тут же перезаписывается: `dictionary_6=0` (`:1477`) → DLL-путь → после `Initialize` → `dictionary_6=2` (`:1494`), реальные функции заменяют заглушки. **Никаких `Class280` при `bool_1=false` не создаётся.**
- Стартовый проход `method_9` → `method_11(name,true)` (`:1202`) — единственный вызывающий с `bool_1=true`; все ленивые вызовы (`Class280.Execute` `:195,216`, `method_12` `:1552`, `method_13` `:1594`) — с `bool_1=false`, т.е. сразу DLL-путь.
- `method_12` (`:1543-1558`) догружает только `dictionary_6 != 2` — т.е. `0` и `1`, пропуская `2`.

> Легенда в `ROBUR_DECOMP_CLASSES_MAP.md` и в `output.md` / `verification.md` (T9) «`1`=Loaded, `2`=Failed» — исправлена на эту.

### 1.2 `PluginInitializator.Initialize(PluginFactory)` — базовый Initialize()

- **Файл:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs:60-74`
  ```csharp
  public virtual void Initialize(PluginFactory factory)
  {
    foreach (MethodInfo method in this.GetType().GetMethods(
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.InvokeMethod))
      foreach (object attr in method.GetCustomAttributes(false))
        if (attr is cmdAttribute)
        {
          string cmd = ((cmdAttribute)attr).Cmd;
          factory.RegisterFunction(cmd, (PluginFunction)new Class22(cmd, method, this));
          break; // один метод — одна команда
        }
  }
  ```
- **Что делает:** сканирует **только собственный тип модуля** (`this.GetType()`), все instance-методы (public+non-public). Для каждого с `[cmd]` создаёт `Class22` и регистрирует. Нет защиты от дублей — последнее `RegisterFunction` побеждает (см. `Class281.RegisterFunction`).
- **Override-точка:** `Initialize` — `virtual`. Переопределение в туториалах обычно не нужно; достаточно методов с `[cmd]`.

### 1.3 `Class22` — обёртка `[cmd]`-метода

- **Файл:** `.../Plugins/PluginInitializator.cs:76-118`
  - Поля: `string_0` = cmd, `methodInfo_0` = MethodInfo, `pluginInitializator_0` = владелец.
  - `Execute(object[] args)` (:94-117): 
    1. `ActivateWindow(ValidateWindow)` (:94);
    2. `BeforeExecute(cmd, args)` — если `false`, возвращает `false` (:95-96);
    3. Рефлексивный `Invoke`: 0 параметров → `Invoke(null)`; 1 параметр типа `object[]` → `Invoke(new object[]{args})`; иначе `Invoke(args)` (:97-109);
    4. `TargetInvocationException` разворачивается в `InnerException` (:111-116).
- **Важно для MCP:** Bridge вызывает **не** `Class22` напрямую, а `PluginManager.Execute(uid, args)` → `Class280` → `Class22`. Поэтому `BeforeExecute/ValidateWindow` срабатывают всегда.

### 1.4 `PluginHostInitializator` — есть ли у хоста `IDisposable`?

- **Файл:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginHostInitializator.cs:13-22`
  ```csharp
  public abstract class PluginHostInitializator : GInterface3
  {
    protected abstract Type[] GetTypes();
    public virtual void Initialize(PluginFactory factory) { ... Activator.CreateInstance(types[i]) ... }
  }
  ```
- **Ответ: нет.** Базовый `PluginHostInitializator` **не** реализует `IDisposable`, `GInterface3` тоже не `IDisposable` (см. `Plugins/GInterface3.cs` — маркерный интерфейс без `Dispose`). 
- **Но:** конкретный хост Robur **`Class91 : PluginHostInitializator, IDisposable`** (`Tools/Decomp/Robur_ILSpy/Class91.cs:5`). Он сам добавляет `IDisposable` для выгрузки главного окна/тулбаров. Плагины-хосты (туториальные) `IDisposable` не имеют — `Class273.Dispose()` (:1599) диспоузит только то, что `PluginInitializator` положил в `list_0` через `if (val3 is IDisposable)`.

### 1.5 Кто создаёт `Class91` и когда вызывается `Host.Initialize`

- **Файл:** `Tools/Decomp/Robur_ILSpy/Class273.cs:1116-1127` (`Class273.method_9`):
  ```csharp
  Class91 @class = new Class91();
  Class281 class2 = new Class281(this);
  ((PluginHostInitializator)@class).Initialize((PluginFactory)class2);
  class2.method_0(null, null); // JSON не пишем (null,null)
  list_0.Add(@class);          // Class91.Dispose() при выходе
  ```
- **Вывод:** встроенный хост Robur инициализируется **при старте** внутри `method_9` (вызов `method_9` — из точки входа приложения Robur, в декомпеляции `Robur_ILSpy` прямого вызова `method_9` не видно — вероятно, из `Program.Main`/инициализатора, не попавшего в выборку; искать по `new Class273` / созданию `ApplicationHost` в `Robur_ILSpy`).

---

## 2. `method_12(` и `method_13(` — кто вызывает и когда

### 2.1 `Enum21` — состояния сборки

- **Файл:** `Tools/Decomp/Robur_ILSpy/Class273.cs:497-498` — `private enum Enum21 { }` (пустой в декомпиляции из-за обфускации значений).
- **Значения по использованию:**
  - `0` — `NotLoaded`/не загружена (`dictionary_6[string_0] = (Enum21)0` :1260, :1477);
  - `1` — `Loading`/загружается (`(bool_1 ? (Enum21)1 : (Enum21)2)` :1323; `method_10` при `bool_1:true` ставит `1` до загрузки);
  - `2` — `Loaded`/загружена (`:1494`, проверка `value == (Enum21)2` в `method_13:1571` и `method_25:1768`).
- `dictionary_6` — `Dictionary<string, Enum21>` (:514).

### 2.2 `method_12()` — восстановление всех не-загруженных сборок

- **Файл:** `Tools/Decomp/Robur_ILSpy/Class273.cs:1543-1558`
  ```csharp
  public void method_12() {
    foreach (var item in new Dictionary<string,Enum21>(dictionary_6))
      if (item.Value != (Enum21)2)            // != FullyLoaded: догрузить 0 и 1-stub
        try { method_11(item.Key, false); } catch { }  // молча глотает ошибки
  }
  ```
- **Вызывающие:** в `Robur_ILSpy` **прямых вызовов `((Class273)Plugins).method_12()` не найдено** (только вызовы `method_12()` у других типов: `Class86`, `Class139` — это другие классы, не `Class273`). 
- **Вывод:** `method_12` — **публичный API восстановления сессии** (публичный метод `PluginManager`), вызываемый из внешней точки (вероятно, из инициализации `ApplicationHost`/главной формы при восстановлении сессии/перезапуске, в выборке не попал). Семантика: «донагрузи всё, что было загружено в прошлой сессии (Enum!=Loaded), игнорируя ошибки».
- **Для MCP:** `method_12` — кандидат для «прогрева» после старта Robur, но статус — `UNVERIFIABLE` без живого трейса (кто реально зовёт).

### 2.3 `method_13(Project, bool)` — инициализация настроек проекта

- **Файл:** `Tools/Decomp/Robur_ILSpy/Class273.cs:1560-1596`
  - Перебирает `dictionary_7` (settings: `Class278{string_0=func, string_1=assembly}`);
  - если `project.Settings` уже содержит ключ — пропускает;
  - если сборка ещё не `Loaded` (Enum==2 проверка :1571) и `bool_1==true` — собирает в `hashSet`, потом `method_11(item2,false)` (:1591-1594);
  - иначе `Execute(item.Value.string_0, new object[]{project})` → `Settings[key]=obj` (:1576-1582).
- **Вызывающие (найдены в декомпеляции):**
  1. `Tools/Decomp/Robur_ILSpy/Class285.cs:463` — `Class285.method_5` (инициализация открытия проекта `OnInitializeOpen`): `method_13(method_2(), false)` — при открытии существующего проекта.
  2. `Tools/Decomp/Robur_ILSpy/Class285.cs:508` — `Class285.method_6` (`OnInitializeEmpty`): `method_13(method_2(), false)` — при создании пустого проекта.
  3. `Tools/Decomp/Robur_ILSpy/Class139.cs:4749` — `Broadcast("generate_options")` + `method_13(val, true)` — при генерации опций/настроек (с догрузкой сборок).
- **Когда:** при открытии/создании проекта и при генерации настроек. **Не** при старте приложения.

---

## 3. `Class232` и `Class237` — что возвращает `method_2()` (версия в имени кэша)

### 3.1 `Class237` — запись сборки в `.plugin`

- **Файл:** `Tools/Decomp/Robur_ILSpy/Class237.cs:4-34`
  ```csharp
  internal class Class237 : Class235 {
    string string_0;   // method_1() — имя/путь сборки?
    Version version_0; // method_2() — Version
    bool bool_0;       // method_3()
    string[] string_1; // method_4()
  }
  ```
- **`method_2()` возвращает `System.Version version_0`** (:30-33) — именно она подставляется в имя JSON-кэша: `string_0 + "." + string_1 + ".json"`, где `string_1 = value2.method_2().ToString()` (`Class273.method_10`, :1364-1372; запись — `Class281.method_0`, :331).
- **Пример:** `BlockEditor.16.0.62.12.json` — `16.0.62.12` = `Assembly.GetName().Version` сборки плагина (Robur 16.0.62.12).

### 3.2 `Class232` — парсер `.plugin`

- **Файл:** `Tools/Decomp/Robur_ILSpy/Class232.cs:1` — `internal class Class232`.
- Парсит JSON-манифест: секции `assemblies` (→ `Class237`), `actions` (→ `Class236`), `contexts`, `menubars`, `toolbars`, `broadcasts`, `hotkeys`, `environments`, `variables`, `configurations`, `dynamics` и т.д.
- `method_2()` у **`Class232`** — не версия; у `Class232` методы `method_19()` (имя плагина), `method_22()` (приоритет), `method_26()` (словарь `Class237`), `method_27()` (actions `Class236`), `method_28()` (contexts `Class251`), `method_29()` (toolwindows `Class245`), `method_30()` (broadcasts `Class239`). **Версия берётся из `Class237.method_2()`**, не из `Class232`.

---

## 4. `Class139` — `clearcache` и соседние команды

- **Файл:** `Tools/Decomp/Robur_ILSpy/Class139.cs` — главный класс команд Robur (сотни `[cmd]`).
- **`clearcache`** (:4322-4327):
  ```csharp
  [cmd("clearcache")]
  private void method_101() {
    Directory.Delete(Path.Combine(Application.LocalUserAppDataPath, "assemblies"), recursive: true);
  }
  ```
  Удаляет `%LocalAppData%\Topomatic\<ProductName>\<Version>\assemblies\` целиком. Не перезагружает сборки (невозможно в AppDomain), только инвалидирует JSON-кэш на следующий старт.
- **Соседние команды (по порядку в файле):**
  - `:4300` `[cmd("select_smdx_value")]` (method_100) — выбор типа SMDX;
  - `:4329` `[cmd("canotatiove_scale")]` (method_102) — масштаб аннотаций;
  - `:4360` `[cmd("list_anotatiove_scales")]` — список масштабов;
  - `:4376` `[cmd("ai_selall")]`, `:4386` `[cmd("erase")]`, `:4408` `[cmd("id")]`, `:4421` `[cmd("area")]` — CAD-команды.
- **Контекст:** `Class139` — `PluginInitializator` главного хоста (наследник через цепочку `Class139 : ... : PluginInitializator`), поэтому все его `[cmd]` регистрируются через `Class22`.

---

## 5. `IMainForm`

- **Файл:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/IMainForm.cs:18-32`
  ```csharp
  public interface IMainForm : ISynchronizeInvoke, IWin32Window {
    ICommonWindows CommonWindows { get; }
    void SelectObjects(IEnumerable collection, bool display, SelectMode mode);
    bool IsHandleCreated { get; }
    IAsyncResult BeginInvoke(Delegate method);
    object Invoke(Delegate method);
    void Activate();
    void OrganizeWindows(params KeyValuePair<string, RectangleF>[] windows);
    void ShowNotifyMessage(string title, string message, int timeout);
  }
  ```
- **Наследники:** `ISynchronizeInvoke` (⇒ `InvokeRequired`, `BeginInvoke`, `Invoke`) и `IWin32Window` (⇒ `Handle`). Поэтому в Bridge можно делать и `InvokeRequired`, и `BeginInvoke`, и `Invoke` — всё есть на интерфейсе.
- **Доступ:** `ApplicationHost.Current.MainForm` (`IApplicationHost.cs:61`), `ApplicationHost.Current.Plugins` (`IApplicationHost.cs:26`).
- **Реализация:** `Class86` (`Tools/Decomp/Robur_ILSpy/Class86.cs`) — конкретная главная форма Robur.

---

## 6. Сводка статусов

| Пункт | Статус | Основание |
|---|---|---|
| `[cmd]` = `cmdAttribute` | `IMPLEMENTED_AND_TESTED` (статика) | `cmdAttribute.cs:13` |
| `PluginInitializator.Initialize` = скан типа | `IMPLEMENTED_AND_TESTED` (статика) | `PluginInitializator.cs:60` |
| `Class22` = обёртка `[cmd]` | `IMPLEMENTED_AND_TESTED` (статика) | `PluginInitializator.cs:76` |
| У хоста `IDisposable` нет (база), есть у `Class91` | `IMPLEMENTED_AND_TESTED` (статика) | `PluginHostInitializator.cs:13`, `Class91.cs:5` |
| `method_12` — кто вызывает | `UNVERIFIABLE` | прямых вызовов в выборке нет |
| `method_13` — 3 вызывающих | `IMPLEMENTED_AND_TESTED` (статика) | `Class285.cs:463,508`, `Class139.cs:4749` |
| `Class237.method_2()` = `Version` | `IMPLEMENTED_AND_TESTED` (статика) | `Class237.cs:30` |
| `clearcache` = Delete assemblies | `IMPLEMENTED_AND_TESTED` (статика) | `Class139.cs:4322` |
| `IMainForm : ISynchronizeInvoke, IWin32Window` | `IMPLEMENTED_AND_TESTED` (статика) | `IMainForm.cs:18` |

**Правило:** ни один пункт выше не считается интеграционным тестом Robur — только статический анализ декомпиляции.
