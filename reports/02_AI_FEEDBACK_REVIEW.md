# Review of External AI Feedback on RoburMcpBridge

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


**Дата аудита:** 2026-11-07  
**Статус:** Анализ замечаний и план инкорпорации

---

## 1. Разбор замечаний другого ИИ

### 1.1 BOM и переводы строк в Named Pipe
- **Замечание:** `Encoding.UTF8` пишет BOM (`EF BB BF`) в начало потока, если `CanSeek == false`. `WriteLine` пишет `\r\n` вместо `\n`.
- **Оценка:** Абсолютно справедливое замечание для `StreamWriter`. Решение: использовать `UTF8Encoding(false)` (без BOM) и явную запись через `\n`.

### 1.2 Самописный JSON-парсер и десериализация
- **Замечание:** Самописный парсер хрусток при обработке вложенных структур, экранирования (`\`, `"`, `\n`) и локали (точки/запятые в `double`). Предложено использовать `System.Web.Extensions` (`JavaScriptSerializer`).
- **Оценка:** Верно. В среде .NET Framework 4.8 `System.Web.Script.Serialization.JavaScriptSerializer` доступен из коробки (`System.Web.Extensions.dll`), что исключает внешние зависимости и решает проблемы экранирования и парсинга типов.

### 1.3 Проверка UI-потока (`IsHandleCreated`)
- **Замечание:** `InvokeRequired == false` до того, как у формы создан Handle. Предложено проверять `IsHandleCreated` / `InvokeRequired`.
- **Оценка:** Важное уточнение для WinForms.

### 1.4 Безопасность Named Pipe (ACL)
- **Замечание:** Отсутствие ACL на пайпе, отсутствие лимитов на размер кадра (Readline без ограничений).
- **Оценка:** Полезно для production-уровня. Использование `PipeSecurity` с доступом только текущему пользователю (`PipeAccessRule`) защищает пайп.

### 1.5 Таймауты и состояние `BRIDGE_BUSY`
- **Замечание:** Блокировка потока Pipe навсегда без таймаута, риск параллельного выполнения команд.
- **Оценка:** Введение таймаута выполнения и флага занятости предотвращает зависание пайпа и гонки потоков.

---

## 2. План внедрения исправлений в `Module.cs`
1. Переключить сериализацию/десериализацию на `System.Web.Script.Serialization.JavaScriptSerializer`.
2. Настроить `UTF8Encoding(false)` для потока Pipe (без BOM).
3. Добавить проверку `IsHandleCreated` для UI-диспетчеризации.
4. Добавить базовый ACL для Named Pipe (`PipeSecurity`).
5. Внедрить таймауты и защиту от параллельного выполнения.
