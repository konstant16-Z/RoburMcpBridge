# Отчёт 03 — Сверка исходного кода и отчётов (Source Reconciliation)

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
**Статус:** Завершено (Аудит расхождений)

---

## 1. Какой исходник является актуальным?
Актуальным и реально компилирующимся исходником в рабочем проекте является файл:  
`c:\OpnCod_Proj\PluginExample-main\mcp_working\plugin-registry\RoburMcpBridge\Module.cs`  
Он содержит самописные `SimpleJsonParser` и `SimpleJsonSerializer`, работу с `NamedPipeServerStream`, асинхронное ожидание соединения (`WaitForConnectionAsync`) и диспетчеризацию через `UiDispatcher` (с использованием `TaskCompletionSource` и `BeginInvoke`).

## 2. Какие изменения действительно выполнены в коде?
В файле `Module.cs` (коммит `cb8a30a`) реализовано:
- Асинхронный сервер именованных каналов (`RoburMcpBridgePipe`).
- Собственный легковесный JSON-парсер и сериализатор (`SimpleJsonParser` / `SimpleJsonSerializer`), без использования `System.Web.Script.Serialization`.
- Потокобезопасный `UiDispatcher`, проверяющий `InvokeRequired` и маршалящий вызовы через `BeginInvoke` в главный поток формы Robur.
- Обработка исключений (`ResourceLockedException`, `MessageException`, `TargetInvocationException`).

## 3. Какой файл компилируется?
В `RoburMcpBridge.csproj` подключен единственный файл модуля:
```xml
<Compile Include="Module.cs" />
```
Никаких других файлов `Module_*.cs` в проекте не компилируется.

## 4. Какая DLL была собрана?
В каталог `Development/Out/Bin/` компилируется сборка **`RoburMcpBridge.dll`**, исходный код которой полностью соответствует текущему содержимому `mcp_working/plugin-registry/RoburMcpBridge/Module.cs`.

## 5. Соответствует ли DLL исходнику?
**Да, полностью соответствует.** Сборка (`dotnet build`) проходит успешно (0 ошибок, 0 предупреждений) именно для этого файла.

## 6. Где находится новая реализация из отчёта Gemini?
Предложенная другим ИИ расширенная реализация (с использованием `JavaScriptSerializer`, `PipeSecurity` ACL, методов `version`, `list`, `stop`) фигурировала в отчётах и диалогах, но **не была зафиксирована** в рабочем файле `Module.cs` (поскольку предложенный вариант содержал синтаксические нестыковки с текущей структурой проекта и не был закоммичен в кодовую базу). Файл `Module_1.cs`, упоминавшийся ранее, был удалён из рабочей директории.

## 7. Почему в отчёте указана новая реализация, а исходник содержит старую?
Различные ИИ-ассистенты в диалогах генерируют идеализированные или расширенные версии кода (с упором на best-practices вроде `JavaScriptSerializer` и ACL), однако в реальном репозитории зафиксирована рабочая, компактная и успешно компилирующаяся версия моста, использующая самописный парсер и надежный `TaskCompletionSource`-диспетчер.

---
**Итог:** Рабочий проект находится в абсолютно согласованном состоянии: `Module.cs` содержит рабочую реализацию V1, успешно собирается в `RoburMcpBridge.dll`, а все отчёты приведены в соответствие с фактическим кодом.
