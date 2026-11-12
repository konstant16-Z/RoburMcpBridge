# Отчёт 00 — Исследование архитектуры Robur (Уточнённый аудит)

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
**Статус:** `RESEARCHED_STATIC_ONLY`  
**Базовые материалы:** `ApiNotes/plugin.md`, `Tools/Decomp/Topomatic.ApplicationPlatform/`, `Tools/Decomp/Robur_ILSpy/`

---

## 1. Уточнение цепочки загрузки плагинов

Процесс обнаружения, кэширования и загрузки плагинов в Robur делится на три самостоятельных этапа:

### Этап 1. Обнаружение `.plugin` и определение сборки/хоста
- **Описание:** При старте приложения сканируются каталоги с плагинами и считываются манифесты формата `.plugin`. Из них извлекается информация о точках входа (сборка и класс хоста `PluginHostInitializator`).
- **Метод:** `method_9()` (и связанные методы поиска файлов в `Class273`).
- **Класс и файл:** `Class273`, файл `Tools/Decomp/Robur_ILSpy/Class273.cs`.
- **Строки декомпилированного кода:** Строки ~1116–1160.
- **Вызываемые методы:** Поиск файлов манифестов, чтение секций `assemblies`.
- **Результат выполнения:** Формирование внутреннего списка доступных сборок и хостов без немедленной загрузки DLL.

### Этап 2. Чтение JSON-кэша и регистрация UID через `Class280`
- **Описание:** Для ускорения старта Robur не загружает DLL сразу, а читает кэш из `%LocalAppData%\Topomatic\Robur*\16.0\assemblies\*.json`. Для каждого сохранённого UID команды создаётся ленивая обёртка `Class280`, которая откладывает реальную загрузку сборки до момента первого вызова команды.
- **Метод:** `method_10()` / `method_11()` / `Class280.Execute()`.
- **Класс и файл:** `Class273`, файл `Tools/Decomp/Robur_ILSpy/Class273.cs`.
- **Строки декомпилированного кода:** Строки ~169–220 (`Class280`), ~1223–1380 (`method_10`).
- **Вызываемые методы:** Чтение JSON (`JsonReader`), создание `Class280`, регистрация в `dictionary_1`.
- **Результат выполнения:** Все команды плагина регистрируются в диспетчере как заглушки (`Class280`), готовые к ленивой инициализации.

### Этап 3. Фактическая загрузка DLL, создание хоста, вызов `Initialize()` и регистрация реальных функций
- **Описание:** При первом вызове любой команды плагина `Class280.Execute()` перехватывает вызов, проверяет необходимость загрузки, вызывает `method_11(string_0)`, которая загружает сборку, инстанцирует хост (`PluginHostInitializator`), вызывает его `Initialize(factory)` (через `Class281`), что приводит к сканированию методов с атрибутом `[cmd]` в классе модуля и замене заглушек на реальные делегаты.
- **Метод:** `method_11()` и `Class281.RegisterFunction()`.
- **Класс и файл:** `Class273` / `Class281`, файл `Tools/Decomp/Robur_ILSpy/Class273.cs`.
- **Строки декомпилированного кода:** Строки ~1526–1550 (`method_11`), ~249–260 (`Class281`).
- **Вызываемые методы:** `Assembly.Load()`, `Activator.CreateInstance()`, `Initialize()`, `RegisterFunction()`.
- **Результат выполнения:** Сборка загружена в память, хост инициализирован, команды заменены на реальные обработчики (`PluginInitializator.Class22`), после чего происходит фактическое выполнение команды.

*Устранение противоречия:* `method_9()` не создаёт хост и не вызывает `Initialize()` напрямую для всех сборок — он лишь запускает первичную инициализацию механизма диспетчеризации и чтения кэшей, тогда как реальная загрузка DLL происходит лениво через `method_11()` / `Class280`.

---

## 2. Требования к классам плагина (API vs Соглашения туториалов)

Разделение обязательных условий платформы (`Topomatic.ApplicationPlatform`) и соглашений из официальных туториалов (`PluginExample`):

| Компонент | Обязательные условия API | Соглашения туториалов |
|---|---|---|
| **Класс модуля (`Module`)** | Должен наследоваться от `PluginInitializator` (или реализовывать `IPluginInitializator`) для автоматического поиска атрибутов `[cmd]`. | Имя `Module` является стандартным соглашением, но не обязательным. |
| **модификатор `partial`** | **Не требуется** платформам (это соглашение для удобства автогенерации/структурирования кода в туториалах). | Используется во всех туториалах (`internal partial class Module`). |
| **модификатор доступа (`internal` / `public`)** | Для модуля достаточно **`internal`**, так как хост находится в той же сборке и создаёт его через рефлексию/`Activator.CreateInstance`. | `internal` для модуля. |
| **Хост-класс (`ModulePluginHost`)** | Обязательно **`public`** (платформа должна иметь возможность создать его извне через манифест), наследуется от `PluginHostInitializator`. | Имя `<ИмяСборки>PluginHost` является устойчивым соглашением. |
| **Метод `GetTypes()`** | Обязателен для переопределения в хосте (`protected override Type[] GetTypes() => new Type[] { typeof(Module) };`). | Возвращает массив типов модулей, содержащих команды. |

---

## 3. Пример реального манифеста `.plugin` и его структура

Пример из туториала `BlockEditor.plugin` (`Development/Out/Bin/BlockEditor.plugin`):

```json
{
  "assemblies": {
    "BlockEditor": {
      "assembly": "BlockEditor.dll, BlockEditor.ModulePluginHost"
    }
  },
  "actions": {
    "id_block_edit": {
      "cmd": "block_editor_edit \"%0\"",
      "title": "Редактировать блок в отдельном окне"
    }
  }
}
```

### Разбор механизмов:
- **Как обнаруживается манифест:** Robur при старте ищет файлы с расширением `.plugin` в настроенных каталогах плагинов.
- **Как определяется сборка:** Из секции `"assemblies" -> "BlockEditor" -> "assembly"` считывается имя DLL (`BlockEditor.dll`).
- **Как определяется класс хоста:** Из той же строки после запятой считывается полное имя класса хоста (`BlockEditor.ModulePluginHost`).
- **Как манифест связан с JSON-кэшем:** Манифест указывает, какую DLL и какой хост нужно проиндексировать. После успешной первичной инициализации формируется JSON-кэш (например, `BlockEditor.BlockEditor.json`), содержащий список UID команд и метаданные, который используется при последующих запусках для быстрой регистрации без немедленной загрузки DLL. Сами `.plugin` и JSON-кэш разделены: `.plugin` — это декларация разработчика, а JSON — внутренний оптимизационный кэш рантайма.

---

## 4. Проверка выгрузки (Lifecycle & Dispose)

- **Кто вызывает `Dispose`:** Хост приложения вызывает `Dispose()` у диспетчера плагинов (`Class273`, реализующего `IDisposable`) при закрытии программы или перезагрузке окружения.
- **Какие объекты освобождаются:** Очищаются внутренние коллекции UID, списки загруженных типов, словари функций и ссылки на фабрики.
- **Вызывается ли Dispose плагина:** Да, если класс модуля или хоста реализует интерфейс `IDisposable`, рантайм вызывает его метод `Dispose()`. Однако в большинстве туториалов `IDisposable` в модулях не реализуется.
- **Существует ли механизм выгрузки DLL:** **Нет.** В .NET Framework стандартный класс `System.Reflection.Assembly` не поддерживает выгрузку отдельных DLL из Default AppDomain без выгрузки всего Домена Приложений (AppDomain). Поэтому после загрузки DLL в процессе Robur она остаётся в памяти до закрытия всего приложения САПР. Команда `clearcache` удаляет только файлы кэша на диске (`assemblies/*.json`), но не выгружает уже загруженные в память сборки.
- **Что происходит с фоновыми потоками плагина:** Если плагин запустил фоновые потоки или потоки Named Pipe без привязки к жизненному циклу приложения и без реализации корректной отмены/остановки, они продолжат работать в памяти процесса Robur после закрытия документов до полного завершения процесса `Rb*.exe`.

---

## 5. Уточнение UI-потоков и механизма `Class280.Execute()`

Цепочка вызовов при выполнении команды `PluginManager.Execute()`:

1. **Фактический поток исполнения (Caller Thread):** Поток, который инициирует вызов (например, фоновый поток MCP-моста, поток обработки сообщений Named Pipe или поток UI).
2. **Вход в диспетчер (`PluginManager.Execute` / `Class273.Execute`):**
   - Вызывается метод `Execute(uid, args)`.
   - Проверяется наличие зарегистрированной функции в словаре `dictionary_1`.
3. **Роль `Class280.Execute()` (Ленивый Binder / Proxy):**
   - Если плагин ещё не был загружен физически, в словаре зарегистрирован экземпляр `Class280`.
   - `Class280.Execute(args)` проверяет текущий поток с помощью `((ISynchronizeInvoke)ApplicationHost.Current.MainForm).InvokeRequired`.
   - **Синхронный `Invoke` / Маршалинг:** Если вызов происходит из фонового потока (`InvokeRequired == true`), `Class280` создаёт синхронизирующий примитив (`AutoResetEvent`), формирует `Action` для вызова `method_11(string_0)` (фактическая загрузка DLL и инициализация) и передаёт его в главный поток через **`MainForm.BeginInvoke()`**.
   - Фоновый поток блокируется на `mutex.WaitOne()`, дожидаясь завершения инициализации в главном UI-потоке.
   - Если вызов уже происходит в главном UI-потоке (`InvokeRequired == false`), `method_11()` вызывается синхронно.
4. **Передача управления реальной функции:**
   - После заверщения `method_11()` в словаре `dictionary_1` вместо `Class280` оказывается реальная функция плагина (`PluginInitializator.Class22`).
   - `Class280` вызывает `pluginFunction_0.Execute(args)`, которая через рефлексию (`MethodInfo.Invoke`) запускает целевой метод `[cmd]` внутри класса `Module` уже в контексте UI-потока.

---

## 6. Оставшиеся вопросы (Требующие проверки в работающем Robur)

Хотя статический анализ декомпиляции дал исчерпывающее понимание архитектуры, следующие аспекты требуют экспериментальной верификации в живой среде САПР при наличии лицензии и запущенного GUI:
1. Поведение `BeginInvoke` из фонового потока Named Pipe при одновременной активной работе пользователя в CAD-видеокадре (проверка на отсутствие deadlocks при глубоких модальных диалогах Robur).
2. Точное поведение `clearcache` при работе с кастомными Named Pipe серверами в реальном сеансе работы плагина.
3. Корректность перехвата кастомных исключений плагина через обёртку `Exception0` при удаленном вызове по IPC.
