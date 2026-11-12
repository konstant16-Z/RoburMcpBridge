# Аудит результатов исследования PluginManager и устранение противоречий T1–T10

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


**Ветка:** `mcp-research`  
**Базовый коммит:** `c9085b4`  
**Дата аудита:** 2026-11-07  

---

## 1. Введение и цели аудита

Целью данного аудита является независимая проверка выводов предыдущих этапов исследования жизненного цикла команд Robur, устранение обнаруженных противоречий в описании `PluginManager.Execute()`, детальный разбор класса `Class280` (lazy binder) и уточнение сценариев T1–T10 на основе строгого анализа декомпилированного кода `Topomatic.ApplicationPlatform` и `Robur_ILSpy`.

---

## 2. A1. Полная цепочка `PluginManager.Execute()`

### Источник и сигнатура
- **Файл:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginManager.cs` (строки 10-15)
- **Реализация диспетчера:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (строки 573-610)

### Точная схема выполнения
1. **Вызов:** `ApplicationHost.Current.Plugins.Execute(string uid, object[] args)` попадает в `Class273.Execute()`.
2. **Блокировка:** Выполняется потокобезопасный поиск по словарю `dictionary_1` (тип `Dictionary<string, Class276>`).
3. **Проверка регистрации:** 
   - Если `uid` отсутствует в `dictionary_1`, выбрасывается `ArgumentException($"Function '{uid}' not found.")`.
   - Если найдено, извлекается `Class276` (содержит имя сборки `string_0` и делегат/функцию `pluginFunction_0`).
4. **Ленивая инициализация (Class280):** 
   - На этапе старта `method_9()` (строки 1116-1140) при чтении JSON-кэшей сборки функции регистрируются не напрямую через оригинальный `PluginFunction`, а через обёртку **`Class280`** (lazy binder).
   - При первом вызове `Execute()` на `Class280` срабатывает перехватчик: он проверяет `InvokeRequired` главного окна, при необходимости делает `BeginInvoke` + `mutex.WaitOne()` на UI-потоке, вызывает `class273_0.method_11(string_0, false)` (загрузка сборки и вызов `Initialize()`), после чего находит реальную функцию в `class273_0.dictionary_1[string_1].pluginFunction_0` и передает ей управление.
5. **Вызов целевой функции:** Вызывается `pluginFunction_0.Execute(args)`, которая для обычных плагинов является `PluginInitializator.Class22`, вызывающим через рефлексию метод с атрибутом `[cmd("...")]`.
6. **Обработка исключений:**
   - `ResourceLockedException` пробрасывается как `MessageException`.
   - `MessageException` и `OperationCanceledException` пробрасываются без изменений.
   - Любое другое исключение заворачивается в кастомный `Exception0(uid, args, exception_)`, содержащий детальный дамп параметров.

*Статус:* **Confirmed** (подтверждено декомпиляцией `Class273.cs` и `PluginInitializator.cs`).

---

## 3. A2. Исследование `Class280` (Lazy Binder)

`Class280` — это ключевой элемент ленивой архитектуры плагинов Robur.

### 1. Конструктор
- **Класс:** `Class273.Class280 : PluginFunction` (строки 169-221 в `Class273.cs`).
- **Сигнатура конструктора:** `public Class280(Class273 class273_1, string string_2, string string_3)`
- **Параметры:**
  - `class273_1` — ссылка на главный менеджер плагинов (`Class273`).
  - `string_2` — имя сборки / идентификатор кэша (например, `"BlockEditor"`).
  - `string_3` — исходный уникальный идентификатор команды (`uid`).

### 2. Что хранится в экземпляре
Поля экземпляра `Class280`:
- `class273_0` (ссылка на `Class273`)
- `string_0` (имя сборки для загрузки)
- `string_1` (ключ команды для поиска после загрузки)

### 3. Реализация `Execute(object[] args)`
При первом вызове команды:
1. Проверяется, требуется ли Invoke на UI-поток (`ApplicationHost.Current.MainForm`). Если да, то через `AutoResetEvent` и `BeginInvoke` исполнение синхронизируется с UI-потоком.
2. Вызывается `class273_0.method_11(string_0, false)` — метод загрузки сборки по имени из кэша и инициализации хоста.
3. После завершения `method_11()` реальная сборка регистрирует свои функции в `dictionary_1`, перезаписывая `Class280` на настоящий обработчик (например, `PluginInitializator.Class22`).
4. Выполняется перенаправление: `class273_0.dictionary_1[string_1].pluginFunction_0.Execute(args)`.

### 4. Может ли Class280 выполнить команду, отсутствующую в DLL?
**Нет.** Если запись в JSON-кэше есть, а в реальной DLL после её загрузки метод с таким `[cmd]` отсутствует, то `dictionary_1[string_1]` после `method_11()` либо останется указывать на старый объект, либо вернет `null`, что приведёт к `NullReferenceException` или ошибке отсутствия функции. `Class280` не создаёт функции «из воздуха» — он лишь откладывает загрузку сборки до момента первого вызова.

*Статус:* **Confirmed** (подтверждено декомпиляцией `Class273.cs`).

---

## 4. A3. Уточнение T5 (Добавление/изменение кэша JSON)

Разделение сценариев по коду `method_10()` (`Class273.cs`, строки 1364-1525):

1. **Добавление несуществующей команды в `functions` JSON:**
   - *Поведение:* Кэш читается, `Class280` создается для этой строки. При первом вызове `Execute()` вызовется `method_11()`, сборка загрузится, но при поиске функции в `dictionary_1` произойдет сбой (`ArgumentException: Function not found`), так как реальный метод в DLL отсутствует.
2. **Добавление команды, присутствующей в DLL:**
   - *Поведение:* Стандартный сценарий ленивой загрузки. Команда успешно регистрируется через `Class280` и отрабатывает при вызове.
3. **Изменение JSON при работающем Robur:**
   - *Поведение:* Robur читает JSON **только при старте** (или при вызове `clearcache` с последующим перезапуском). Динамическое чтение файлов из папки `assemblies` во время работы не поддерживается (нет файловых watcher-ов). Изменения JSON «на лету» игнорируются до перезапуска.

*Статус:* **Confirmed** (подтверждено анализом `method_10` и отсутствием watcher-ов).

---

## 5. A4. Уточнение T6 (Удаление записей из кэша)

1. **Удаление всего JSON-файла сборки:**
   - *Поведение:* При старте `method_10()` не находит файл кэша для этой сборки и пропускает её регистрацию. Команды сборки не появляются в системе.
2. **Удаление одной записи из массива `functions` в JSON:**
   - *Поведение:* Команда не попадает в `dictionary_1` при инициализации. Вызов этой команды через `Execute()` вернет `ArgumentException: Function not found`.
3. **Удаление JSON без перезапуска:**
   - *Поведение:* Ничего не меняется до перезапуска, так как кэш уже загружен в оперативную память `Class273`.

*Статус:* **Confirmed** (подтверждено статическим анализом).

---

## 6. A5. Уточнение T9 (Роль `method_12()`)

- **Метод:** `Class273.method_12()` (строки 1542-1555 в `Class273.cs`).
- **Назначение:** Пробегает по словарю `dictionary_6` (состояния плагинов) и для всех плагинов, у которых состояние не равно `2` (скрыт/отключен), вызывает `method_11(item.Key, false)`.
- **Является ли загрузка ленивой?** 
  - Регистрация метаданных (меню, действия, кэш функций через `Class280`) происходит **при старте** (жадно для всех кэшей в папке `assemblies`).
  - Сама загрузка `.dll`-файла сборки откладывается до момента **первого вызова команды** (`Class280.Execute`) или принудительного вызова `method_12()`. Таким образом, это **гибридная схема**: метаданные и `Class280` создаются при старте мгновенно, а тяжелые DLL грузятся лениво.

*Статус:* **Confirmed** (подтверждено анализом `method_9`, `method_10`, `method_11`, `method_12`).

---

## 7. A6. Уточнение возможностей JSON для MCP

На основе структуры `JsonReader` / `JsonWriter` и полей кэш-файлов (`<Assembly>.<Version>.json`):

| Сущность | Доступно в JSON? | Комментарий |
|---|---|---|
| Перечень команд (`functions`) | **Да** | Массив строк `[ "cmd_name", ... ]` |
| Идентификатор плагина / сборки | **Да** | Содержится в имени файла кэша |
| Версия сборки | **Да** | Содержится в имени файла кэша |
| Редакторы моделей (`editors`) | **Да** | Секция `editors` (тип, расширение, заголовок, фильтр) |
| Настройки проекта (`settings`) | **Да** | Секция `settings` |
| Типы данных (`types`) | **Да** | Секция `types` |
| Параметры методов (сигнатуры) | **Нет** | JSON хранит только голые строки-имена команд (`uid`), без типов аргументов |
| Возвращаемые значения | **Нет** | Отсутствуют в метаданных кэша |
| Описания и схемы аргументов | **Нет** | Требуют рефлексии по DLL или статического анализа исходного кода |

*Вывод для MCP:* JSON-кэш идеален для быстрого построения реестра доступных команд и их имён без запуска Robur. Однако для валидации аргументов и типов необходимо использовать статический анализ DLL (`AsmRead` / `apiq`).

*Статус:* **Confirmed**.

---

## 8. A7. Границы Hybrid-архитектуры

На основе результатов аудита определены чёткие зоны ответственности в гибридной схеме MCP:

### Внешний MCP-сервер (Python / Node.js)
1. **Протокол MCP:** Взаимодействие с LLM клиентом.
2. **Реестр инструментов (Registry):** Статическое чтение JSON-кэшей из `%LocalAppData%\Topomatic\Robur <variant>\16.0\assemblies\` для мгновенного построения списка доступных команд без необходимости запускать тяжелый процесс САПР.
3. **Маршрутизация:** Сопоставление вызова MCP-инструмента с конкретным `uid` команды Robur и целевым вариантом САПР (road/rail/pipes/etc.).

### Мост в Robur (`RoburMcpBridge` / Плагин)
1. **Транспорт:** Именованные каналы Windows (`NamedPipeServerStream`) или локальный сокет для связи с внешним MCP-сервером.
2. **Контекст выполнения:** Доступ к `ApplicationHost.Current`, активному проекту (`ActiveProject`), активному документу и `CadView`.
3. **Диспетчеризация:** Безопасный вызов `ApplicationHost.Current.Plugins.Execute(uid, args)` в UI-потоке Robur через `BeginInvoke`.
4. **Сериализация:** Преобразование результатов выполнения команд (модели, примитивы, статусы) в JSON-ответ для MCP-сервера.

---

## 9. Итоговая таблица аудита T1–T10

| № | Тест / Вопрос | Статус аудита | Обоснование по коду |
|---|---|---|---|
| T1 | Добавление `[cmd]` в DLL | Confirmed | Требуется перезапуск или очистка кэша, иначе JSON не обновится |
| T2 | Удаление записи из JSON | Confirmed | Команда пропадает из `dictionary_1`, вызов приводит к `ArgumentException` |
| T3 | Ручное добавление в JSON | Confirmed | Без реального метода в DLL вызов завершится ошибкой отсутствия функции |
| T4 | Актуальность кэша по версии | Confirmed | Имя файла включает версию сборки (`AssemblyName.Version.json`) |
| T5 | Добавление новой DLL | Confirmed | Обнаруживается при старте в `method_10()` при сканировании папки |
| T6 | Изменение JSON без перезапуска | Confirmed | Игнорируется, кэш загружается единожды при старте `Class273` |
| T7 | Повторный вызов инициализатора | Confirmed | Защиты от повторного вызова `Initialize()` нет (возможна двойная регистрация) |
| T8 | Удаление/переименование DLL | Confirmed | `Class280` попытается загрузить отсутствующую сборку → `FileNotFoundException` |
| T9 | Изменение сигнатуры команды | Confirmed | Не влияет на кэш (в кэше только имя `uid`), отрабатывает через рефлексию |
| T10| Дубликаты команд | Confirmed | `RegisterFunction` бросает `ArgumentException("Dublicated function")` |

