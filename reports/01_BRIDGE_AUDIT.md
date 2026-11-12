# Отчёт 01 — Аудит UI Dispatcher и жизненного цикла Bridge (`01_BRIDGE_AUDIT.md`)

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
**Объект аудита:** `mcp_working/plugin-registry/RoburMcpBridge/Module.cs`  
**Статус:** `AUDIT_COMPLETED` (исходный код не изменен в соответствии с заданием)

---

## 1. Что уже реализовано

1. **Фоновый поток Named Pipe Server:**
   - Запускается в фоновом потоке `RoburMcpPipeServer` (свойство `IsBackground = true`), что предотвращает зависание процесса Robur при выгрузке.
   - Использует `NamedPipeServerStream` с режимом `PipeTransmissionMode.Message` и `PipeOptions.Asynchronous`.
2. **Базовая проверка UI-потока:**
   - Наличие проверки `mainForm.InvokeRequired` перед вызовом `mainForm.Invoke(...)`.
3. **Обработка исключений:**
   - Базовый перехват исключений на уровне `HandleRequest` и в цикле работы пайпа.

---

## 2. Что отсутствует (критические пробелы)

1. **Универсальность вызова (`uid` и `args`):**
   - В текущей реализации (`Module.cs`, строки 105-115) вместо переданных из JSON параметров `uid` и `args` жестко прописан вызов `"updategui"` (`ApplicationHost.Current.Plugins.Execute("updategui")`). Динамическая передача `uid` и аргументов `args` не реализована.
2. **Использование `BeginInvoke` вместо `Invoke`:**
   - В текущем коде используется синхронный `Invoke(...)`. Хотя это гарантирует выполнение в UI-потоке, при длительных операциях или блокировках UI это может приводить к взаимным блокировкам (deadlock) между потоком пайпа и главным потоком приложения. Требуется асинхронный `BeginInvoke` в комбинации с `TaskCompletionSource` и `AutoResetEvent`.
3. **Безопасная сериализация результатов:**
   - Результаты приводятся к строке через `.ToString()`, что не является полноценной JSON-сериализацией (может давать некорректный формат для сложных объектов, списков, чисел или булевых значений).
4. **Таймауты и отмена:**
   - Отсутствуют таймауты на ожидание выполнения команды (`Task.Delay` / `TaskWaitTimeout`), а также `CancellationTokenSource` для корректной отмены зависших операций.
5. **Управление жизненным циклом (`Dispose`):**
   - В `Module` отсутствует метод выгрузки (`Dispose` или переопределение методов очистки), останавливающий фоновый поток пайпа (`_isRunning = false`) и закрывающий дескрипторы при выгрузке плагина или закрытии Robur.

---

## 3. Обнаруженные ошибки (Bugs & Risks)

1. **Риск Deadlock:** Синхронный `mainForm.Invoke` из потока сервера пайпа, который ждет ответа от клиента, может привести к взаимоблокировке, если UI-поток ожидает завершения фоновой задачи.
2. **Утечка потока при выгрузке:** При вызове команды `clearcache` или перезагрузке плагинов старый поток пайпа продолжит работать в фоне, удерживая порт/пайп, что приведёт к `IOException` (Address already in use / Pipe busy) при попытке повторной инициализации.
3. **Синтаксическая опечатка в JSON-ответе:** В `Module.cs` (строка 136) в конце JSON-строки ошибочно добавлена точка с запятой (`};`), что нарушает стандарт JSON:
   ```csharp
   return $"{{\"status\":\"ok\",\"result\":{(result != null ? "\"" + result.ToString() + "\"" : "null")}}};"; // Ошибка: лишняя точка с запятой в конце
   ```

---

## 4. Необходимые изменения (План рефакторинга)

1. **Динамический вызов:** Заменить жесткий `"updategui"` на парсинг `uid` и `args` из входящего JSON-запроса.
2. **Асинхронный паттерн с `BeginInvoke` и `TaskCompletionSource`:**
   - Использовать `BeginInvoke` с делегатом, который выполняет `Plugins.Execute(uid, args)` и сохраняет результат/ошибку через `TaskCompletionSource` с таймаутом.
3. **Корректный Lifecycle (`IDisposable` / `PluginInitializator` hooks):**
   - Добавить остановку фонового потока (`_isRunning = false`, закрытие `NamedPipeServerStream`).
4. **Исправление синтаксиса JSON:** Удалить лишнюю точку с запятой в возвращаемом ответе.

---

## 5. Ссылки на файлы и строки в текущей реализации (`Module.cs`)

- Запуск потока пайпа: `Module.cs`, строки 31–43 (`StartPipeServer`, `PipeServerWorker`).
- Обработка запросов и жесткий вызов `updategui`: `Module.cs`, строки 82–138 (`HandleRequest`).
- Отсутствие метода `Dispose`: класс `Module` не реализует очистку ресурсов.
