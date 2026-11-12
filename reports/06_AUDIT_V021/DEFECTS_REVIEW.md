# Review of Defects and Architecture Audit (v0.2.1)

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


**Дата:** 2026-11-07  
**Статус:** Утверждено к реализации в версии `v0.3`

---

## 1. Сводная таблица дефектов и принятых мер (`v0.3`)

| № | Серьёзность | Описание дефекта | Исправление в v0.3 |
|---|---|---|---|
| **1** | Критично | `SanitizeResult` в потоке Pipe читает свойства Robur-объектов (межпоточный доступ). | Сериализация только из UI-потока в момент выполнения команды; глубина/бюджет строго ограничены. |
| **2** | Высокая | `TimedOutRunning` возвращает `status:"ok", result:null` вместо ошибки. | Бросать ошибку `EXECUTION_TIMEOUT` (команда запущена, но результат не получен вовремя). |
| **3** | Высокая | Отсутствие `[cmd]` у модуля приводит к тому, что при готовом кэше сборка не инициализируется. | Добавить `[cmd("mcp_bridge_start")]` и регистрацию команды в actions/plugin. |
| **4** | Высокая | `list_commands` возвращает зашитые заглушки вместо реальных задач. | Получать задачи через публичный API `ApplicationHost.Current.Plugins.GetTasks("functions")`. |
| **5** | Высокая | `Stop()` держит `lock(Sync)` во время `Join(2000)`, вызывая взаимную блокировку (deadlock). | Вынести `Join` вне критической секции `lock`. |
| **6** | Высокая | Byte-режим Pipe / разобранные буферизованные сообщения (проблема > 8КБ). | Побайтовый ограниченный читатель, поддержка потокового NDJSON в рамках одного соединения. |
| **7** | Высокая | Лимит сериализации (5000) на каждую коллекцию отдельно (взрывной рост). | Введение общего глобального бюджета элементов (`MaxTotalSerializedItems`) на весь граф результатов. |
| **8** | Средняя | `Exception0` раскрывает полный stack trace и аргументы. | Классификация ошибок, для `Exception0` и внутренних падений — безопасные коды без утечки стека. |
| **9** | Средняя | ACL пайпа разрешает Network, не ограничиваясь текущим пользователем. | Добавление явного `Deny` для `NetworkSid` и `WorldSid` в `PipeSecurity`. |
| **10** | Средняя | Приведение `MainForm as Form` вместо `ISynchronizeInvoke`. | Использование `ISynchronizeInvoke` и безопасной проверки `IsHandleCreated`. |
| **11** | Средняя | Ошибки сериализации результата выше 2 МБ молча глотаются. | Отправка клиенту явного ответа с ошибкой `RESULT_SERIALIZATION_FAILED`. |
| **12** | Средняя | Невалидные `args` игнорируются или вызывают сбои. | Строгая валидация типов аргументов, возвращать `BAD_REQUEST`. |
| **13** | Средняя | Отсутствие файлового логгирования (только `Trace`). | Добавление отказоустойчивого файлового лога в `%LocalAppData%\Topomatic\Robur\mcp_bridge.log`. |
| **14** | Низкая | Мелкие замечания (requestId, protocolVersion, утечки Process/Identity, и т.д.). | Учтено в итоговой кодовой базе v0.3. |

---

## 2. Ключевые архитектурные особенности v0.3
- **Сохранено:** `JavaScriptSerializer`, `PipeSecurity`, UTF-8 без BOM, общая структура моста.
- **Интегрировано:** Именование пайпа с PID процесса (`Topomatic.RoburMcpBridge.<PID>.v1`), клиентское сканирование пайпов по префиксу для поддержки мульти-инстансинга Robur.
