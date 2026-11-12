# Карта декомпилированных классов ядра Robur (Decomp Class Map)

## Источники — декомпиляция Robur (file:line)

> Все классы ниже — **обфусцированные имена** из ILSpy-дампа `Robur.exe`. Путь — от корня репо.

| Класс / метод | Файл:строка | Роль |
|---|---|---|
| `Class273 : PluginManager, IDisposable` | `Tools/Decomp/Robur_ILSpy/Class273.cs:27` | Реализация PluginManager в Robur |
| `Class273.Execute(uid, args)` | `Tools/Decomp/Robur_ILSpy/Class273.cs:573` | Поиск в `dictionary_1` + вызов `Class276.pluginFunction_0.Execute` |
| `Class273.method_9(string[])` | `Tools/Decomp/Robur_ILSpy/Class273.cs:1116` | Старт: `Class91`+`Class281`, затем парсинг `.plugin` (Class232) |
| `Class273.method_10(assembly, bool, loaded)` | `Tools/Decomp/Robur_ILSpy/Class273.cs:1223` | Загрузка/перезагрузка сборки, чтение JSON-кэша, fallback `Execute(loader)` → `Class281.Initialize` → `Class281.method_0` |
| `Class273.method_11(assembly, bool)` | `Tools/Decomp/Robur_ILSpy/Class273.cs:1526` | Ленивая загрузка + `Broadcast("assembly_loaded")` |
| `Class273.method_12()` | `Tools/Decomp/Robur_ILSpy/Class273.cs:1543` | Восстановление ранее загруженных сборок при старте |
| `Class280 : PluginFunction` (ленивый биндер) | `Tools/Decomp/Robur_ILSpy/Class273.cs:169` | `Execute` → `method_11(assembly)` в UI-потоке (`BeginInvoke`+`AutoResetEvent`), затем `dictionary_1[cmd].pluginFunction_0.Execute` (строка 218) |
| `Class281 : PluginFactory` (временная фабрика) | `Tools/Decomp/Robur_ILSpy/Class273.cs:222` | `RegisterFunction/RegisterType/RegisterLoader/RegisterModelEditor/RegisterProjectSettings/RegisterTask`; `method_0` (строка ~296) пишет JSON-кэш в `%LocalAppData%/Topomatic/Robur*/16.0/assemblies/<asm>.<ver>.json` |
| `Class276` (запись функции) | `Tools/Decomp/Robur_ILSpy/Class273.cs:141` | `{ string_0 = assembly; pluginFunction_0 }` — словарь `dictionary_1` |
| `Class277` (запись редактора) | `Tools/Decomp/Robur_ILSpy/Class273.cs:148` | `{ string_0 = assembly; modelEditorInfo_0 }` — словарь `dictionary_2` |
| `Class278` (запись settings) | `Tools/Decomp/Robur_ILSpy/Class273.cs:155` | `{ string_1 = assembly; string_0 = func }` — словарь `dictionary_7` |
| `Class279` (запись tasks) | `Tools/Decomp/Robur_ILSpy/Class273.cs:162` | `{ string_1 = assembly; string_0 = value }` — словарь `dictionary_5` |
| `Class274` (запись action/macro) | `Tools/Decomp/Robur_ILSpy/Class273.cs:29` | `{ class236_0; string_0 = register; string_1 = args; bool_0 }` — `dictionary_0` через Class232 |
| `Class275` (запись динамического меню) | `Tools/Decomp/Robur_ILSpy/Class273.cs:99` | `{ string_0; object_0 }` |
| `Exception0 : Exception` | `Tools/Decomp/Robur_ILSpy/Class273.cs:106` | Обёртка исключений `Execute`: `"Plugin executing exception: uid: ..."` |
| `Class91 : PluginHostInitializator, IDisposable` | `Tools/Decomp/Robur_ILSpy/Class91.cs:5` | Построенный хост Robur; `GetTypes()` возвращает типы модулей хоста |
| `Class7 : PluginFactoryWrapper` | `Tools/Decomp/Robur_ILSpy/Class7.cs:5` | Обёртка фабрики; `RegisterFunction` оборачивает функцию в `Class9` (метка времени); fallback — заглушка `Class10` (строка 35) |
| `Class139` — `[cmd("clearcache")] method_101` | `Tools/Decomp/Robur_ILSpy/Class139.cs:4322` | `Directory.Delete(%LocalAppData%/Topomatic/Robur*/16.0/assemblies, recursive:true)` |
| `Class232` (парсер `.plugin`) | `Tools/Decomp/Robur_ILSpy/Class232.cs:1` | `method_27()` — actions, `method_28()` — broadcasts, `method_29()` — cores, `method_30()` — dynamics |
| `Class22 : PluginFunction` | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs:76` | Обёртка `[cmd]`-метода: `Execute` (строка 92) → `ActivateWindow/ValidateWindow/BeforeExecute` → `MethodInfo.Invoke` |
| `PluginInitializator.Initialize(factory)` | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs:60` | Reflection по `GetMethods()` → `cmdAttribute.Cmd` → `factory.RegisterFunction(cmd, new Class22(...))` |
| `PluginHostInitializator.Initialize(factory)` | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginHostInitializator.cs:16` | `Activator.CreateInstance(GetTypes()[i]).Initialize(factory)` |
| `PluginFactory` / `PluginManager` (абстрактные) | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFactory.cs:13` / `.../PluginManager.cs:13` | Контракты `RegisterFunction` / `Execute(uid, args)` |


**Назначение:** Полный реестр внутренних обфусцированных классов ядра Robur (`Robur.exe` и `Topomatic.ApplicationPlatform.dll`), задействованных в механизме регистрации, кэширования, ленивой загрузки и исполнения плагинов.

Все пути указаны относительно корня репозитория (`/mnt/c/OpnCod_Proj/PluginExample-main/` / `C:\OpnCod_Proj\PluginExample-main\`).

---

## 1. Сводная таблица классов

| Класс | Назначение / Роль | Файл в репозитории | Диапазон строк | Роли и наследование |
|---|---|---|---|---|
| **`Class273`** | Главный менеджер плагинов Robur (`PluginManager`) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 27–1836 | `PluginManager, IDisposable` |
| **`Class280`** | **Ленивый биндер команд** (Lazy command binder) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 169–220 | Вложенный private класс в `Class273`, наследник `PluginFunction` |
| **`Class281`** | **Фабрика плагинов и генератор JSON-кэша** | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 222–443 | Вложенный private класс в `Class273`, наследник `PluginFactory` |
| **`Class276`** | Элемент реестра команд (`dictionary_1`) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 141–146 | Вложенный private класс в `Class273` (`pluginFunction_0`, `string_0`) |
| **`Class277`** | Элемент реестра редакторов моделей (`dictionary_2`) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 148–153 | Вложенный public класс в `Class273` (`modelEditorInfo_0`, `string_0`) |
| **`Class278`** | Элемент реестра настроек проекта (`dictionary_7`) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 155–160 | Вложенный public класс в `Class273` (`string_0`, `string_1`) |
| **`Class279`** | Элемент кэша задач/секций (`dictionary_5`) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 162–167 | Вложенный private класс в `Class273` (`string_0`, `string_1`) |
| **`Class274`** | Контекст элемента меню/действия UI | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 29–97 | Вложенный public класс в `Class273` |
| **`Class275`** | Контекст динамического элемента меню | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 99–104 | Вложенный public класс в `Class273` |
| **`Exception0`** | Исключение исполнения команды плагина | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 106–139 | Вложенный public класс в `Class273`, наследник `Exception` |
| **`Class22`** | **Обертка `[cmd]`-метода модуля** | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs` | 76–118 | Вложенный private класс в `PluginInitializator`, наследник `PluginFunction` |
| **`Class139`** | Системные и сервисные команды Robur (в т.ч. `clearcache`) | `Tools/Decomp/Robur_ILSpy/Class139.cs` | 1–5700 (строки 4322–4327 для `clearcache`) | Наследник `PluginInitializator` |
| **`Class91`** | Системный хост инициализации ядра Robur | `Tools/Decomp/Robur_ILSpy/Class91.cs` | 5–25 | `PluginHostInitializator, IDisposable` |
| **`Class7`** | Защитная обертка фабрики плагинов (проверка триала/лицензии) | `Tools/Decomp/Robur_ILSpy/Class7.cs` | 5–90 | Наследник `PluginFactoryWrapper` |
| **`Class232`** | Представление манифеста `.plugin` в памяти | `Tools/Decomp/Robur_ILSpy/Class232.cs` | 1–4160 | Внутренний класс ядра Robur |
| **`Class236`** | Описание команды/экшена из манифеста (`actions`) | `Tools/Decomp/Robur_ILSpy/Class236.cs` | 1–95 | Наследник `Class235` |
| **`Class251`** | Описание динамического меню из манифеста | `Tools/Decomp/Robur_ILSpy/Class251.cs` | 1–45 | Наследник `Class235` |
| **`Class245`** | Описание тулбара / док-окна из манифеста | `Tools/Decomp/Robur_ILSpy/Class245.cs` | 1–65 | Наследник `Class235` |
| **`Class226`** | Утилиты: парсинг Diesel, вызовы макросов, загрузка иконок | `Tools/Decomp/Robur_ILSpy/Class226.cs` | 1–1050 | Статический вспомогательный класс |
| **`PluginInitializator`** | Базовый класс модуля плагина | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs` | 15–74 | Базовый класс для пользовательских `Module` |
| **`PluginHostInitializator`** | Базовый класс хоста плагина | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginHostInitializator.cs` | 12–24 | Базовый класс для `ModulePluginHost` |
| **`PluginManager`** | Абстрактный фасад управления плагинами | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginManager.cs` | 13–31 | Базовый абстрактный класс для `Class273` |
| **`PluginFactory`** | Абстрактная фабрика регистрации компонентов | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFactory.cs` | 13–26 | Базовый класс для `Class281` |
| **`PluginFactoryWrapper`** | Декоратор/обертка фабрики | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFactoryWrapper.cs` | 13–50 | Базовый класс для `Class7` |
| **`PluginFunction`** | Абстрактная вызываемая функция плагина | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFunction.cs` | 10–13 | Базовый класс для `Class280`, `Class22` |
| **`ApplicationHost`** | Статический глобальный фасад приложения | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/ApplicationHost.cs` | 15–56 | Статический класс, `ApplicationHost.Current` |

---

## 2. Детальный разбор ключевых классов

### 2.1. `Class280` — Ленивый биндер команд
- **Файл:** `Tools/Decomp/Robur_ILSpy/Class273.cs`
- **Строки:** 169–220
- **Исходный код:**
```csharp
private class Class280 : PluginFunction
{
    private Class273 class273_0;
    private string string_0; // Assembly name (e.g. "BlockEditor")
    private string string_1; // Function UID (e.g. "block_editor_edit")

    public Class280(Class273 class273_1, string string_2, string string_3)
    {
        class273_0 = class273_1;
        string_0 = string_2;
        string_1 = string_3;
    }

    public override object Execute(object[] args)
    {
        if (((ISynchronizeInvoke)ApplicationHost.Current.MainForm).InvokeRequired)
        {
            AutoResetEvent mutex = new AutoResetEvent(initialState: false);
            try
            {
                Action action = delegate
                {
                    try
                    {
                        class273_0.method_11(string_0, bool_1: false);
                    }
                    finally
                    {
                        mutex.Set();
                    }
                };
                ApplicationHost.Current.MainForm.BeginInvoke((Delegate)action);
                mutex.WaitOne();
                mutex.Close();
            }
            finally
            {
                if (mutex != null)
                {
                    ((IDisposable)mutex).Dispose();
                }
            }
        }
        else
        {
            class273_0.method_11(string_0, bool_1: false);
        }
        return class273_0.dictionary_1[string_1].pluginFunction_0.Execute(args);
    }
}
```
- **Механизм работы:**
  1. При чтении JSON-кэша (`method_10`) команды не загружаются из DLL. Вместо реальных обработчиков в `dictionary_1` создаются экземпляры `Class280`.
  2. При первом вызове команды через `PluginManager.Execute(uid, args)` управление передаётся в `Class280.Execute(args)`.
  3. `Class280` проверяет `InvokeRequired`. Если вызов идёт из фонового потока, он через `MainForm.BeginInvoke` маршалит вызов `method_11(string_0, false)` в главный поток UI и ждёт по `AutoResetEvent`.
  4. Метод `method_11` загружает сборку плагина, инстанцирует `PluginHostInitializator`, вызывает `Initialize()`, который заменяет заглушку в `dictionary_1[string_1]` на реальный обработчик `PluginInitializator.Class22`.
  5. После этого `Class280` в последней строке вызывает уже заменённый реальный обработчик:
     `return class273_0.dictionary_1[string_1].pluginFunction_0.Execute(args);`.
  6. Последующие вызовы этой же команды идут напрямую в `Class22`, минуя `Class280`.

---

### 2.2. `Class281` — Фабрика плагинов и запись JSON-кэша
- **Файл:** `Tools/Decomp/Robur_ILSpy/Class273.cs`
- **Строки:** 222–443
- **Методы регистрации:**
  - `RegisterFunction(string name, PluginFunction function)`: строки 249–256 — сохраняет функцию в `dictionary_0`. Бросает исключение `"Dublicated function '{name}'"`, если имя уже зарегистрировано в `Class273.dictionary_1`.
  - `RegisterLoader(string extension, string func)`: строки 258–261 — сохраняет в `dictionary_3`.
  - `RegisterType(string id, Type type)`: строки 263–266 — сохраняет сериализуемый тип в `dictionary_5`.
  - `RegisterModelEditor(string modelType, ModelEditorInfo info)`: строки 268–284 — сохраняет в `dictionary_1`.
  - `RegisterProjectSettings(string id, string func)`: строки 286–294 — сохраняет в `dictionary_2`.
  - `RegisterTask(string id, string value)`: строки 296–304 — сохраняет в `dictionary_4`.
- **Запись кэша (`method_0`):** строки 306–380:
  ```csharp
  string text2 = Path.Combine(Application.LocalUserAppDataPath, "assemblies");
  if (!Directory.Exists(text2)) Directory.CreateDirectory(text2);
  string text3 = Path.Combine(text2, string_0 + "." + string_1 + ".json");
  JsonWriter val = new JsonWriter(text3);
  ```
  Формирует файл `%LocalAppData%\Topomatic\Robur <variant>\16.0\assemblies\<assembly>.<version>.json`.

---

### 2.3. `Class273` — Главный менеджер плагинов Robur
- **Файл:** `Tools/Decomp/Robur_ILSpy/Class273.cs`
- **Строки:** 27–1836
- **Ключевые внутренние словари:**
  - `dictionary_0` (`Dictionary<string, Class232>`): загруженные манифесты плагинов.
  - `dictionary_1` (`Dictionary<string, Class276>`): реестр функций (UID -> `pluginFunction_0`). Строка 504.
  - `dictionary_2` (`Dictionary<string, Class277>`): редакторы моделей. Строка 506.
  - `dictionary_3` (`Dictionary<string, string>`): загрузчики сборок по расширениям. Строка 508.
  - `dictionary_4` (`Dictionary<string, string>`): динамические типы. Строка 510.
  - `dictionary_5` (`Dictionary<string, List<Class279>>`): задачи и списки секций. Строка 512.
  - `dictionary_6` (`Dictionary<string, Enum21>`): состояния сборок — **`0` = NotLoaded**, **`1` = CacheHit+Class280-заглушки** (только при `bool_1=true`, `Class273.cs:1323`), **`2` = Loaded** (полная DLL-загрузка `Class273.cs:1494`; `case 2: return` `:1248`; проверка `method_25:1765-1772`). Строка объявления 514. **Не** «`2`=Failed». См. SUPPLEMENT §1.1b.
  - `dictionary_7` (`Dictionary<string, Class278>`): настройки проекта. Строка 516.
- **Ключевые методы:**
  - `Execute(string uid, object[] args)`: строки 573–612 — точка входа исполнения команды.
  - `Broadcast(string uid, string[] registers, object[] args)`: строки 614–661.
  - `GenerateMenu(...)`: строки 663–778.
  - `method_4(Class236, ...)`: строки 910–1020 — модальный запуск команды с прерыванием действий CAD (`CadView.TerminateActions`).
  - `method_9(string[] string_0)`: строки 1116–1221 — инициализация диспетчера при старте Robur.
  - `method_10(string string_0, bool bool_1, List<string> loadedValues)`: строки 1223–1524 — чтение JSON-кэша или загрузка через `IPluginInitializator`.
  - `method_11(string string_0, bool bool_1)`: строки 1526–1540 — ленивая загрузка конкретной сборки с генерацией широковещательного события `assembly_loaded`.
  - `method_12()`: строки 1542–1558 — восстановление сессии и предзагрузка активных плагинов.
  - `Dispose()`: строки 1585–1618 — выгрузка и освобождение ресурсов.

---

### 2.4. `Class22` — Обертка `[cmd]`-метода
- **Файл:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs`
- **Строки:** 76–118
- **Исходный код:**
```csharp
private class Class22 : PluginFunction
{
    private string string_0; // Command name
    private MethodInfo methodInfo_0; // MethodInfo [cmd]
    private PluginInitializator pluginInitializator_0; // Instance of Module

    public Class22(string string_1, MethodInfo methodInfo_1, PluginInitializator pluginInitializator_1)
    {
        this.string_0 = string_1;
        this.methodInfo_0 = methodInfo_1;
        this.pluginInitializator_0 = pluginInitializator_1;
    }

    public override object Execute(object[] args)
    {
        this.pluginInitializator_0.ActivateWindow(
            (Func<IDocumentWindow, bool>) (idocumentWindow_0 => 
                this.pluginInitializator_0.ValidateWindow(this.string_0, idocumentWindow_0)));
        if (!this.pluginInitializator_0.BeforeExecute(this.string_0, args))
            return (object) false;
        ParameterInfo[] parameters = this.methodInfo_0.GetParameters();
        try
        {
            if (parameters == null || parameters.Length == 0)
                return this.methodInfo_0.Invoke((object) this.pluginInitializator_0, (object[]) null);
            if (parameters.Length != 1)
                return this.methodInfo_0.Invoke((object) this.pluginInitializator_0, args);
            if (parameters[0].ParameterType != typeof (object[]))
                return this.methodInfo_0.Invoke((object) this.pluginInitializator_0, args);
            return this.methodInfo_0.Invoke((object) this.pluginInitializator_0, new object[1] { (object) args });
        }
        catch (TargetInvocationException ex)
        {
            if (ex.InnerException != null) throw ex.InnerException;
            throw ex;
        }
    }
}
```

---

### 2.5. `Class139` — Команда `clearcache`
- **Файл:** `Tools/Decomp/Robur_ILSpy/Class139.cs`
- **Строки:** 4322–4327
- **Исходный код:**
```csharp
[cmd("clearcache")]
private void method_101()
{
    string path = Path.Combine(Application.LocalUserAppDataPath, "assemblies");
    Directory.Delete(path, recursive: true);
}
```

---

## 3. Ссылки на публичные классы SDK

| Класс | Файл | Описание |
|---|---|---|
| `ApplicationHost` | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/ApplicationHost.cs` | Предоставляет `ApplicationHost.Current` (строка 19), доступ к реестру |
| `PluginInitializator` | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs` | Базовый класс модуля (строки 15–74), содержит свойства `CadView`, методы `ActivateWindow`, `ValidateWindow`, `BeforeExecute`, `Initialize` |
| `PluginHostInitializator` | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginHostInitializator.cs` | Базовый класс хоста (строки 12–24), `GetTypes()`, `Initialize()` |
| `PluginManager` | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginManager.cs` | Интерфейс вызова: `Execute(uid, args)` (строка 15), `Broadcast` (строка 19), `GenerateMenu` (строка 21) |
| `PluginFactory` | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFactory.cs` | Абстрактная фабрика (строки 13–26): `RegisterFunction`, `RegisterType`, `RegisterLoader`, `RegisterModelEditor`, `RegisterProjectSettings`, `RegisterTask` |
| `cmdAttribute` | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/cmdAttribute.cs` | Атрибут `[cmd("name")]` (строки 12–20), свойство `Cmd` |

---

## 7. Дополнение: недостающие куски (см. `ROBUR_DECOMP_SUPPLEMENT.md`)

- `cmdAttribute` — `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/cmdAttribute.cs:13` — `AttributeTargets.Method`, поле `Cmd`.
- `PluginInitializator.Initialize` — `Plugins/PluginInitializator.cs:60` — скан `this.GetType()`, регистрация `Class22`.
- `Class22` — `Plugins/PluginInitializator.cs:76` — обёртка `[cmd]`-метода (`Execute:94`, `BeforeExecute:95`).
- `PluginHostInitializator` **без** `IDisposable` — `Plugins/PluginHostInitializator.cs:13`; `IDisposable` добавляет только `Class91` (`Robur_ILSpy/Class91.cs:5`).
- `method_12()` — `Class273.cs:1543` — догрузка всех сборок, **не** полностью загруженных (`Enum21 != 2`, т.е. `0` или `1`-stub) через `method_11(key, false)`; прямых вызовов в выборке нет (`UNVERIFIABLE`).
- `method_13()` — `Class273.cs:1560` — настройки проекта; вызывающие: `Class285.cs:463,508`, `Class139.cs:4749` (см. SUPPLEMENT §2.3).
- `Class237.method_2()` → `Version` — `Robur_ILSpy/Class237.cs:30` — версия в имени JSON-кэша.
- `Class232` — `Robur_ILSpy/Class232.cs:1` — парсер `.plugin` (у него `method_2()` не версия).
- `clearcache` — `Robur_ILSpy/Class139.cs:4322` — `Delete(assemblies, recursive:true)`; соседи: `:4300 select_smdx_value`, `:4329 canotatiove_scale`, `:4360 list_anotatiove_scales`.
- `IMainForm` — `Topomatic.ApplicationPlatform/IMainForm.cs:18` — `: ISynchronizeInvoke, IWin32Window` (`BeginInvoke`, `Invoke`, `Handle`); реализация — `Class86`.
