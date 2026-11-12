# Дополнение к отчёту 00 (00_RESEARCH_ADDENDUM.md) — UI Thread, Lifecycle, и аудит Bridge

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


**Статус выводов:** Статический анализ (`RESEARCHED_STATIC_ONLY`), без изменения исходного кода и настроек проекта.  
**Базовые файлы декомпиляции:**  
- `Tools/Decomp/Robur_ILSpy/Class273.cs`
- `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs`
- `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginHostInitializator.cs`

---

## A1. Полная цепочка исполнения команды в UI-потоке

### Анализ классов `Class280`, `Class273`, `PluginInitializator.Class22`
Диспетчер функций плагинов использует двухфазную структуру:
1. При старте или первичной индексации функции регистрируются через обертку `Class280` (если сборка ещё не загружена в память процесса).
2. После загрузки сборки в словарь `dictionary_1` подставляется реальный `PluginFunction` (экземпляр `PluginInitializator.Class22` или аналог).

---

### Сценарий 1: Команда ещё не загружена (в словаре `Class280`)

1. **Исходный поток:** Произвольный фоновый поток (например, поток Named Pipe Server в Bridge).
2. **Вызов `PluginManager.Execute(uid, args)`:** Попадает в метод `Class280.Execute(object[] args)` (`Class273.cs`).
3. **Проверка потока:** Выполняется проверка `((ISynchronizeInvoke)ApplicationHost.Current.MainForm).InvokeRequired`.
   - Если вызвано из фонового потока (`true`):
     - Создается синхронизирующий примитив `AutoResetEvent mutex = new AutoResetEvent(false);`.
     - Формируется делегат `Action`, внутри которого вызывается `class273_0.method_11(string_0, false)` (загрузка сборки и инициализация), обернутый в `try-finally { mutex.Set(); }`.
     - Вызывается **`ApplicationHost.Current.MainForm.BeginInvoke(action)`** (асинхронный маршалинг в UI-поток).
     - Фоновый поток вызывает **`mutex.WaitOne()`** и блокируется до завершения выполнения в UI-потоке.
   - Если вызвано из UI-потока (`false`):
     - Напрямую вызывается `class273_0.method_11(string_0, false)` без BeginInvoke/WaitOne.
4. **Продолжение `Class280.Execute()` после `WaitOne()`:**
   - После того как `mutex.Set()` сработает в UI-потоке, фоновый поток разблокируется.
   - Выполняется строка: `return class273_0.dictionary_1[string_1].pluginFunction_0.Execute(args);`.
   - ⚠️ **Критический нюанс:** `pluginFunction_0.Execute(args)` вызывается **в том же потоке, из которого был вызван `Class280.Execute()`** (т.е. в фоновом потоке Named Pipe), ЕСЛИ `dictionary_1` уже содержит реальный обработчик (`Class22`), который внутри себя вызывает `MethodInfo.Invoke` без дополнительной проверки `InvokeRequired`.

---

### Сценарий 2: DLL уже загружена (в словаре реальный обработчик `PluginInitializator.Class22`)

1. **Исходный поток:** Произвольный фоновый поток (Named Pipe Server).
2. **Вызов `PluginManager.Execute(uid, args)`:** Попадает напрямую в `PluginInitializator.Class22.Execute(object[] args)` (без прохождения через `Class280`).
3. **Выполнение в `Class22.Execute()`:**
   - Вызывается `this.pluginInitializator_0.ActivateWindow(...)`.
   - Вызывается `this.pluginInitializator_0.BeforeExecute(...)`.
   - Напрямую вызывается **`this.methodInfo_0.Invoke(this.pluginInitializator_0, args)`** через рефлексию.
4. **Поток выполнения целевого метода `[cmd]`:** Выполняется **в текущем потоке вызывающего** (в фоновом потоке Named Pipe), так как `MethodInfo.Invoke` не выполняет автоматического маршалинга в UI-поток!

---

### Однозначный вывод по вызову из фонового потока Named Pipe
❌ **Нельзя безопасно вызывать `ApplicationHost.Current.Plugins.Execute()` непосредственно из фонового потока Named Pipe Server.**  
Хотя `Class280` частично маршалит первичную загрузку (`method_11`) через `BeginInvoke`, сам вызов `pluginFunction_0.Execute()` (и метод рефлексии `MethodInfo.Invoke`) выполняются в вызывающем потоке. Если метод плагина взаимодействует с UI, чертежами, моделями или окнами Robur (что является нормой для САПР), выполнение в фоновом потоке приведёт к `InvalidOperationException` (Cross-thread operation), повреждению состояния памяти или падению приложения.

### Правильный способ вызова из Bridge:
Любой вызов `Plugins.Execute` со стороны фонового потока Named Pipe Server в плагине Bridge **должен быть принудительно обёрнут** в маршалинг на главный UI-поток Robur:
```csharp
var mainForm = ApplicationHost.Current.MainForm as System.Windows.Forms.Form;
if (mainForm != null && mainForm.InvokeRequired)
{
    return mainForm.Invoke(new Func<object>(() => ApplicationHost.Current.Plugins.Execute(uid, args)));
}
else
{
    return ApplicationHost.Current.Plugins.Execute(uid, args);
}
```

---

## A2. Доступность `ModulePluginHost`

### Анализ реализации
- В декомпилированных сборках и официальных туториалах хост-класс (например, `ModulePluginHost`) наследуется от `PluginHostInitializator` и всегда объявляется как `public`.
- Механизм загрузки в `PluginHostInitializator.Initialize(PluginFactory factory)`:
  ```csharp
  Type[] types = this.GetTypes();
  for (int index = 0; index < types.Length; ++index)
      ((GInterface3) Activator.CreateInstance(types[index])).Initialize(factory);
  ```
- Для создания экземпляра хоста используется `Activator.CreateInstance(types[index])`, что требует наличия **публичного конструктора без параметров** (по умолчанию неявного).
- Класс хоста должен быть `public`, так как загрузчик плагинов обращается к нему извне сборки плагина по полному имени (`Assembly.GetType` / `Activator.CreateInstance`).
- **Вывод:** Объявление `ModulePluginHost` как `public` — это жесткое требование среды выполнения Robur, а не просто соглашение туториалов.

---

## A3. `Dispose` и жизненный цикл

### Исследование вызовов `Dispose`
1. **`Class273.Dispose()`:** Реализует интерфейс `IDisposable`. В декомпилированном коде `Class273.Dispose()` очищает внутренние коллекции и списки загруженных сборок (`list_0`).
   - Вызывается при закрытии приложения или выгрузке менеджерской подсистемы.
2. **`PluginHostInitializator` и `Module` (`PluginInitializator`):**
   - В базовых классах `PluginInitializator` и `PluginHostInitializator` **нет** обязательной реализации интерфейса `IDisposable`.
   - Объекты модулей создаются динамически через `Activator.CreateInstance` при инициализации сборок и живут в памяти до завершения работы процесса Robur (или до сброса кэша `clearcache`).
3. **События завершения проекта / приложения:**
   - Внутри платформы Robur управление жизненным циклом проектных данных строится на событиях моделей и проектов (`Project`, `Model`), но универсального глобального события `ApplicationShuttingDown` для плагинов на уровне `PluginInitializator` не задокументировано.
   - Для плагина-моста `RoburMcpBridge` это означает, что фоновые ресурсы (например, Named Pipe Server) должны управляться явно внутри плагина и быть готовыми к завершению процесса ОС.

---

## A4. Фоновые потоки Bridge (Рекомендации по управлению)

На основании установленного жизненного цикла предложена безопасная схема управления фоновым Named Pipe Server в плагине `RoburMcpBridge`:

1. **Запуск:** В методе `Initialize(PluginFactory factory)` модуля плагина запускается фоновый `Task` с токеном отмены (`CancellationTokenSource`).
2. **Остановка / Отмена:** При выгрузке приложения или повторной инициализации вызывается `CancellationTokenSource.Cancel()`.
3. **Освобождение Pipe:** В блоке `finally` фоновой задачи вызывается `pipeServer.Dispose()`, а клиентские дескрипторы закрываются.
4. **Завершение процесса:** Так как Robur завершает работу принудительно, фоновый поток должен быть помечен как фоновый (`IsBackground = true`), чтобы не блокировать закрытие процесса Windows, если `Dispose` не успел отработать.

---

## A5. Согласование ссылок на исходники

Для обеспечения абсолютной воспроизводимости все ссылки в отчётах и документации зафиксированы по состоянию на версию декомпиляции:
- **Базовый файл:** `Tools/Decomp/Robur_ILSpy/Class273.cs`
- **Сборка:** `Topomatic.ApplicationPlatform` (Version: `16.0.62.12`)
- **Ключевые строки в `Class273.cs`:**
  - `method_9`: строка ~1116 (`public void method_9(string[] string_0)`)
  - `method_10`: строка ~1223 (`private void method_10(string string_0, bool bool_1, List<string> loadedValues)`)
  - `method_11`: строка ~1526 (`private void method_11(string string_0, bool bool_1)`)
  - `method_12`: строка ~1542 (`public void method_12()`)
  - `Class280`: строка ~169 (`private class Class280 : PluginFunction`)

---

## Рекомендации для Stage 2 / Bridge (Итог аудита)

1. **Обязательный UI-маршалинг в Bridge:** Все вызовы `ApplicationHost.Current.Plugins.Execute()` из фонового потока сервера Named Pipe должны выполняться через `IMainForm.BeginInvoke` (или `Form.Invoke` с проверкой `InvokeRequired`).
2. **Управление потоком Pipe:** Использовать `CancellationTokenSource` и `IsBackground = true` для фонового потока Named Pipe Server.
3. **Публичный хост:** Строго соблюдать требование `public class ModulePluginHost : PluginHostInitializator`.
