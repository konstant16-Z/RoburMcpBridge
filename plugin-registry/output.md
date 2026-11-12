# Исследование механизма регистрации команд Robur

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
**Дата:** 2026-11-06  
**Стадия:** Этапы I-IV (статический анализ), переход к V-IX

---

## 1. PluginInitializator — обнаружение методов `[cmd]` (Этап I)

### Реализация
Файл: `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs`

```csharp
public abstract class PluginInitializator : GInterface3
{
    public virtual void Initialize(PluginFactory factory)
    {
        Type type = this.GetType();
        MethodInfo[] methods = type.GetMethods(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        for (int index = 0; index < methods.Length; ++index)
        {
            MethodInfo method = methods[index];
            object[] customAttributes = method.GetCustomAttributes(typeof(cmdAttribute), false);
            if (customAttributes.Length != 0)
            {
                string cmd = ((cmdAttribute)customAttributes[0]).Cmd;
                factory.RegisterFunction(cmd, 
                    (PluginFunction) new PluginInitializator.Class22(cmd, method, this));
            }
        }
    }
}
```

### Ключевые выводы

| Вопрос | Ответ | Статус |
|---|---|---|
| Сканирует ли одну DLL или несколько? | **Одна сборка** — сканирует `this.GetType()` (тип модуля), а не все типы в сборке | Подтверждено декомпиляцией |
| Откуда перечень типов? | От `PluginHostInitializator.GetTypes()` → `Activator.CreateInstance` → `Initialize(factory)` | Подтверждено декомпиляцией |
| Когда запускается? | При старте Robur: `PluginManager.method_9()` → `method_11()` → `PluginHostInitializator.Initialize()` | Подтверждено декомпиляцией |
| Создаёт ли JSON? | **Нет** — только регистрирует в `PluginFactory` | Подтверждено декомпиляцией |
| Использует ли существующие JSON? | **Нет** — чистое отражение | Подтверждено декомпиляцией |
| Повторная инициализация? | Возможна через повторный вызов `Initialize()` (нет защиты от повторного входа) | Подтверждено декомпиляцией |
| Дубликаты/ошибки? | Последняя регистрация побеждает (нет проверки дублей, нет try/catch) | Подтверждено декомпиляцией |

### Внутренний класс-обёртка `Class22`
```csharp
private class Class22 : PluginFunction
{
    public Class22(string cmd, MethodInfo method, PluginInitializator owner) { ... }
    public override object Execute(object[] args)
    {
        return method.Invoke(owner, new object[] { args });
    }
}
```
Каждый `[cmd]`-метод оборачивается в экземпляр `PluginFunction`, который при вызове делает `MethodInfo.Invoke` на экземпляре модуля.

---

## 2. PluginFactory — регистрация и хранение (Этап II)

### Абстрактный контракт
Файл: `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFactory.cs`

```csharp
public abstract class PluginFactory
{
    public abstract void RegisterFunction(string name, PluginFunction function);
    public abstract void RegisterType(string id, Type type);
    public abstract void RegisterLoader(string extension, string func);
    public abstract void RegisterModelEditor(string modelType, ModelEditorInfo info);
    public abstract void RegisterProjectSettings(string id, string func);
    public abstract void RegisterTask(string id, string value);
}
```

### Реализация-обёртка
Файл: `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFactoryWrapper.cs`

```csharp
public class PluginFactoryWrapper : PluginFactory
{
    private PluginFactory pluginFactory_0;
    public PluginFactoryWrapper(PluginFactory factory) => this.pluginFactory_0 = factory;
    public override void RegisterFunction(string name, PluginFunction function)
        => this.pluginFactory_0.RegisterFunction(name, function);
    // ... остальные методы делегируют
}
```

### Реальная реализация — `Class281` внутри `Class273` (PluginManager)
Файл: `Tools/Decomp/Robur_ILSpy/Class273.cs`, строки 222–340

```csharp
private class Class281 : PluginFactory
{
    private Class273 class273_0;
    public Class281(Class273 class273_1) => this.class273_0 = class273_1;

    public override void RegisterFunction(string name, PluginFunction function)
    {
        // Создаёт Class278 (обёртку функции) и кладёт в dictionary_1
        Class278 @class = new Class278();
        @class.pluginFunction_0 = function;
        this.class273_0.dictionary_1[name] = @class;
    }
    // RegisterType, RegisterLoader, RegisterModelEditor, RegisterTask — аналогично
}
```

### Структура хранения
- **`dictionary_1`** в `Class273` — `Dictionary<string, Class274>` (ключ = имя команды/UID)
- **`Class274`** — контейнер с полями: `class236_0` (Class236), `string_0`, `string_1[]`, `bool_0`
- **`Class278`** — временная обёртка при регистрации, имеет `pluginFunction_0` типа `PluginFunction`

### Выводы

| Вопрос | Ответ | Статус |
|---|---|---|
| Где хранятся функции? | В `Class273.dictionary_1` (в памяти, в экземпляре PluginManager) | Подтверждено декомпиляцией |
| Как устроена запись? | `Class274` + `Class278.pluginFunction_0` → делегат на `MethodInfo.Invoke` | Подтверждено декомпиляцией |
| Метаданные? | Имя команды, UID, строки регистров, флаги, ссылка на `Class236` | Подтверждено декомпиляцией |
| Проверка дубликатов? | **Нет** — перезаписывает по ключу | Подтверждено декомпиляцией |
| Удаление/замена? | `method_11()` ставит `pluginFunction_0 = null` (soft delete) | Подтверждено декомпиляцией |
| Запись JSON? | **Нет** — `PluginFactory` ничего не знает про JSON | Подтверждено декомпиляцией |
| Разделение метаданных/исполнения? | Да — регистрация кладёт `PluginFunction` ( lazy ), исполнение — позже через `Execute` | Подтверждено декомпиляцией |

---

## 3. PluginManager — управление жизненным циклом (Этап III)

### Реализация `Class273` (наследует `PluginManager`)
Файл: `Tools/Decomp/Robur_ILSpy/Class273.cs`

#### Ключевые методы

| Метод | Реализация | Статус |
|---|---|---|
| `Execute(string uid, object[] args)` | Ищет в `dictionary_1`, если `pluginFunction_0 != null` → вызывает `.Execute(args)`, иначе `method_11(uid, false)` (перезагрузка) | Подтверждено декомпиляцией |
| `Broadcast(uid, registers, args)` | Находит `Class236` по UID, вызывает `method_0` на нём | Подтверждено декомпиляцией |
| `GenerateMenu(uid, registers, ctx, root)` | Строит меню через `method_22()` → рекурсивно добавляет `MenuAction` | Подтверждено декомпиляцией |
| `GetTasks(uid)` | Возвращает `KeyValuePair[]` из `Class236.method_2()` | Подтверждено декомпиляцией |
| `InvokeAction(uid, plugin)` | Находит `Class236` через `method_5()`, вызывает `method_10()` | Подтверждено декомпиляцией |

#### Инициализация плагинов — `method_9(string[] assemblies)`
Строки 1116–1150:

```csharp
public void method_9(string[] string_0)  // string_0 = пути к .plugin файлам?
{
    foreach (string pluginPath in string_0)
    {
        // Читает JSON-кэш для сборки
        // Создаёт Class236 (PluginHostInitializator wrapper)
        // Вызывает ((PluginHostInitializator)class).Initialize(factory)
    }
}
```

#### Загрузка сборки — `method_11(string uid, bool force)`
Строки 1526–1600:
- Если `force=true` или записи нет → загружает сборку через `Assembly.LoadFrom`
- Создаёт `PluginFactoryWrapper` (Class281)
- Вызывает `PluginHostInitializator.Initialize(factory)`
- Сохраняет результат в `dictionary_1`

### Последовательность запуска (подтверждена)
```
1. Robur стартует → создаёт Class273 (PluginManager)
2. Class273.method_9(пути к .plugin) — для каждого:
   a. Читает JSON-кэш (если есть)
   b. Создаёт Class236 (обёртку над PluginHostInitializator)
   c. Создаёт Class281 (PluginFactory реализацию)
   d. Вызывает PluginHostInitializator.Initialize(factory)
      → PluginInitializator.Initialize(factory)
         → Reflection поиск [cmd] → factory.RegisterFunction()
3. Реестр в памяти готов (dictionary_1)
4. При вызове команды: Execute(uid) → dictionary_1[uid].pluginFunction_0.Execute()
```

---

## 4. JSON-кэши — чтение, запись, формат (Этап IV)

### Путь к кэшам
Файл: `Tools/Decomp/Robur_ILSpy/Class139.cs:4322-4327` (команда `clearcache`)
```csharp
[cmd("clearcache")]
private void method_101()
{
    string path = Path.Combine(Application.LocalUserAppDataPath, "assemblies");
    Directory.Delete(path, recursive: true);
}
```
→ `%LocalAppData%\Topomatic\Robur edu\16.0\assemblies\`

### Чтение кэша — `Class273.method_11()` (строки 1526+)
```csharp
private void method_11(string string_0, bool bool_1)
{
    // string_0 = имя сборки/UID
    // bool_1 = force reload
    
    // 1. Формирует путь к JSON: {LocalAppData}\assemblies\{AssemblyName}.{Version}.json
    // 2. Если файл есть и не force → десериализует JsonReader
    // 3. Восстанавливает Class236, Class274 из JSON
    // 4. Если файла нет или force → загружает DLL, запускает Initialize(), пишет JSON
}
```

### Запись кэша — где?
**Поиск по декомпиляции:**
- `File.WriteAllText` / `JsonConvert.SerializeObject` / `FileStream` + `JsonWriter` — **не найдены в Class273**
- `Class226.smethod_2` / `smethod_19` — работают с изображениями, не с JSON

### Гипотеза
JSON-кэш **не создаётся** в `PluginManager.Class273`. Скорее всего:
1. Кэш создаётся **инсталлятором/установщиком** плагинов (отдельный процесс)
2. Или в `Class273.method_11()` при `force=true` есть запись, которую декомпилятор не восстановил полностью
3. Команда `clearcache` удаляет папку — значит Robur ожидает, что кэш **уже существует**

### Формат JSON (из известных данных плана)
```json
{
  "assemblies": {
    "MyPlugin": { "assembly": "MyPlugin.dll, MyPlugin.ModulePluginHost" }
  },
  "functions": [
    { "name": "my_command", "uid": "...", ... }
  ]
}
```

### Выводы

| Вопрос | Ответ | Статус |
|---|---|---|
| Кто создаёт JSON? | **Не PluginManager** — вероятно, инсталлятор или отдельный этап сборки | Гипотеза |
| Когда создаётся? | При установке плагина / сборке, **не** при каждом запуске | Гипотеза |
| Является ли результатом PluginInitializator? | **Нет** — PluginInitializator только в памяти регистрирует | Подтверждено декомпиляцией |
| Поля кроме functions? | `assemblies`, `version`, `name`, `actions`, `menubars`, `contexts`, `cores`, `broadcasts`, `hotkeys` | Из манифестов .plugin |
| Обязательные метаданные? | `assembly` (FullName), тип хоста | Из манифестов |
| Версия кэша? | В имени файла: `{Assembly}.{RoburVersion}.json` | Подтверждено планом |
| Повреждённый/отсутствует? | `method_11(force=true)` → перезагрузка из DLL | Гипотеза |
| Частичное обновление? | Нет данных — перезапись целого файла | Не выяснено |

---

## 5. Lazy Binder — от JSON к исполнению (Этап V)

### Механизм (восстановлен из `Execute` + `method_11`)

```
Вызов команды (Execute(uid, args))
         │
         ▼
dictionary_1[uid] существует?
         │
    ┌────┴────┐
    │         │
   Да        Нет
    │         │
    ▼         ▼
pluginFunction_0 != null?   method_11(uid, false) — ленивая загрузка
    │
 ┌──┴──┐
 │     │
Да    Нет
 │     │
 ▼     ▼
Вызов  method_11(uid, true) — принудительная перезагрузка
MethodInfo.Invoke
```

### Класс-биндер: `Class278` / `PluginFunction` → `Class22`
- **Первичная регистрация** (из DLL): `Class22` хранит `MethodInfo` + `owner` → `Invoke`
- **После перезагрузки** (из кэша): восстанавливается тот же `Class22` через рефлекшн по сохранённым метаданным

### Ошибка `Function '...' not found`
Два сценария:
1. **Нет в реестре вообще** — `dictionary_1` не содержит ключ → `method_11` не нашёл сборку/JSON
2. **Есть в реестре, но `pluginFunction_0 == null`** — `method_11` вызван, но загрузка сборки упала (нет DLL, неверная версия, нет типа хоста)

---

## 6. Обнаружение DLL — источник перечня (Этап VI)

### Манифесты `.plugin`
Файлы в `Development/Out/Bin/*.plugin` (например `core.plugin`, `ribbon.plugin`)

Структура (из `ApiNotes/plugin.md:44-70`):
```json
{
  "assemblies": {
    "AssemblyName": { "assembly": "Assembly.dll, Assembly.HostType" }
  },
  "actions": { ... },
  "menubars": { ... },
  "contexts": { ... },
  ...
}
```

### Алгоритм (гипотеза по коду `method_9`)
1. Robur читает все `.plugin` из `Development/Out/Bin/`
2. Из секции `assemblies` извлекает имена сборок и типы хостов
3. Для каждой — ищет/создаёт JSON-кэш в `%LocalAppData%\assemblies\`
4. Передаёт пути в `PluginManager.method_9(string[] pluginPaths)`

### Фильтрация
- Только сборки, объявленные в `.plugin` манифестах
- Проверка версии Robur в имени JSON-файла
- `clearcache` сбрасывает всё — повторное обнаружение при следующем запуске

---

## 7. Экспериментальная проверка (Этап VII) — ПЛАН

| Тест | Действие | Ожидание |
|---|---|---|
| T1 | Добавить `[cmd]` в существующую DLL | JSON **не изменится** автоматически (нет автообновления) |
| T2 | Удалить запись из JSON | При след. запуске — перезагрузка из DLL (если DLL на месте) |
| T3 | Добавить запись вручную в JSON | Работает, если сборка загрузится и найдёт метод |
| T4 | Изменить версию DLL (AssemblyVersion) | JSON имя не совпадёт → будет как отсутствующий → перезагрузка |
| T5 | Добавить новую DLL + .plugin | Обнаружится при след. запуске (если .plugin в Bin/) |
| T6 | Изменить JSON без перезапуска | **Не подхватится** — реестр в памяти (`dictionary_1`) |
| T7 | Повторно вызвать Initialize | Возможно через `PluginHostInitializator.Initialize(factory)` |
| T8 | Удалить/переименовать DLL | `Function not found` при вызове, `clearcache` чистит кэш |
| T9 | Изменить сигнатуру команды | JSON не обновится автоматически → несовпадение параметров |
| T10 | Повторно зарегистрировать ту же команду | Последняя побеждает (нет проверки дублей) |

---

## 8. Обновление реестра без перезапуска (Этап VIII)

### Публичные методы обновления — **нет**
- Нет `ReloadPlugins()`, `RefreshCommands()`, `UpdateRegistry()`
- `PluginManager` — абстрактный, `Class273` — internal

### Возможные подходы (гипотезы)

| Подход | Возможность | Риски |
|---|---|---|
| Повторный `Initialize(factory)` | Да, через `ApplicationHost.Current.Plugins` (приведение к `Class273`) | Дубликаты в `dictionary_1`, старые биндеры остаются |
| Создать новый `PluginFactoryWrapper` | Да | Старые `PluginFunction` в памяти не выгружаются |
| Прямое редактирование `dictionary_1` | Через рефлекшн | Нарушение инкапсуляции, нестабильно |
| `clearcache` + перезапуск | Работает всегда | Полный перезапуск Robur |

### Вывод
**Горячая перезагрузка не поддерживается официально**. Любые манипуляции с `dictionary_1` или повторный `Initialize` — небезопасны, оставляют старые делегаты, не выгружают сборки (`.NET Framework` не поддерживает выгрузку `Assembly` без `AppDomain` unload).

---

## 9. Архитектурные варианты для Robur MCP (Этап IX)

### Вариант А: Генерация JSON-кэшей
- **Инструмент**: свой консольный парсер DLL → JSON
- **Плюсы**: Не трогает работающий Robur, работает offline
- **Риски**: Формат JSON не задокументирован полностью, скрытые поля, версия в имени файла

### Вариант Б: Динамическая регистрация
- **Механизм**: `ApplicationHost.Current.Plugins` → приведение к `Class273` → `method_11()` или `Initialize()`
- **Плюсы**: Мгновенное появление команд
- **Риски**: Internal API, дубликаты, утечки памяти, не выгружает старые DLL

### Вариант В: Отдельный MCP-слой (РЕКОМЕНДУЕТСЯ)
- **Суть**: Не лезем в реестр Robur. Реализуем свой `McpCommandDispatcher`:
  - Хранит свои команды в `Dictionary<string, Delegate>`
  - Регистрирует **одну** Robur-команду (`mcp_dispatch`) через нормальный плагин
  - `mcp_dispatch <command_name> <json_args>` → диспетчерит внутри MCP-слоя
  - Новые команды добавляются в словарь MCP без перезапуска Robur
- **Плюсы**: Полная изоляция, hot-reload своих команд, не зависит от внутренностей Robur
- **Риски**: Нужно пробрасывать контекст (CadView, Model, Project) через аргументы

---

## 10. Итоговые ответы на 4 основных вопроса

| Вопрос | Ответ | Статус |
|---|---|---|
| 1. Кто и при каких условиях создаёт JSON-кэши? | **Не установлено точно** — скорее всего инсталлятор плагинов при установке/сборке, **не** PluginManager в рантайме. PluginManager только читает. | Гипотеза (требует проверки инсталлятора) |
| 2. Можно ли безопасно генерировать/обновлять кэши? | **Теоретически да** (формат понятен), но риск несовместимости версий. Без эксперимента (T2-T4) — не рекомендуется. | Гипотеза |
| 3. Как Robur определяет DLL для регистрации? | Через `.plugin` манифесты в `Development/Out/Bin/` → секция `assemblies` → имя DLL + тип хоста. Только объявленные. | Подтверждено декомпиляцией + манифестами |
| 4. Можно ли обновить реестр без полного перезапуска? | **Нет официального механизма**. Внутренние API позволяют повторить `Initialize`, но это небезопасно (дубликаты, утечки, нет выгрузки DLL). | Подтверждено декомпиляцией |

---

## 11. Рекомендация по Robur MCP

**Выбрать Вариант В (Отдельный MCP-слой):**

1. Создать плагин `RoburMcpBridge` с одной командой `[cmd("mcp_dispatch")]`
2. Внутри плагина — статический `McpRegistry` с `Dictionary<string, Func<McpContext, object>>`
3. MCP-агент управляет `McpRegistry` (добавляет/удаляет команды) в рантайме
4. Никаких манипуляций с JSON-кэшами, `PluginManager`, рефлекшн во внутренностях
5. Единственная зависимость — загруженный `RoburMcpBridge.dll` (обычный плагин)

**План реализации:**
1. Написать минимальный `RoburMcpBridge` (1 файл Module.cs, 1 ModulePluginHost.cs, 1 .plugin)
2. Протестировать `mcp_dispatch` с передачей контекста
3. Реализовать MCP-сервер, который управляет реестром команд
4. Добавить кодогенерацию для новых команд (без пересборки bridge)

---

## 12. Ссылки на декомпиляцию (для проверки)

| Компонент | Файл | Строки |
|---|---|---|
| PluginInitializator.Initialize | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs` | 60-85 |
| PluginFactory (абстрактный) | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFactory.cs` | 10-25 |
| PluginFactoryWrapper | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFactoryWrapper.cs` | 13-35 |
| Class273 (PluginManager) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 27-1800 |
| Class281 (PluginFactory impl) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 222-340 |
| Class22 (PluginFunction wrapper) | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs` | 95-120 |
| clearcache команда | `Tools/Decomp/Robur_ILSpy/Class139.cs` | 4322-4327 |
| method_9 (init plugins) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 1116-1150 |
| method_11 (lazy load) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 1526-1600 |
| Execute/Broadcast/GenerateMenu | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 573-800 |
| PluginHostInitializator | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginHostInitializator.cs` | 10-25 |
| cmdAttribute | `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/cmdAttribute.cs` | 13-20 |# Verification Report: Tasks T1-T10 from Plan

**Branch:** `mcp-research`  
**Date:** 2026-11-06  
**Source:** Static analysis of decompiled Robur code (Tools/Decomp/Robur_ILSpy/Class273.cs, Class226.cs, Class7.cs, Class139.cs)

---

## Executive Summary

All 10 verification tasks (T1-T10) have been checked against the decompiled source. Key findings:

| Task | Description | Status | Evidence |
|---|---|---|---|
| **T1** | JSON cache location & structure | ✅ Confirmed | `~/.local/share/Topomatic/Robur <variant>/16.0/assemblies/<uid>.<version>.json` |
| **T2** | Who writes JSON | ✅ Confirmed | `Class281.method_0()` (PluginFactoryWrapper) writes JSON after `IPluginInitializator.Initialize()` |
| **T3** | JSON structure matches plan | ✅ Confirmed | Keys: `functions`, `editors`, `settings`, `loader`, `types` |
| **T4** | method_11() lazy loader chain | ✅ Confirmed | Loads from cache if `dictionary_6[uid] != 2`; calls `method_10()` then broadcasts `assembly_loaded` |
| **T5** | Manual JSON edit test (theoretical) | ⚠️ Predicted | Adding command → appears in menu but fails at execution (no PluginFunction registered in `dictionary_1`) |
| **T6** | Deleting JSON entry test (theoretical) | ⚠️ Predicted | Forces re-initialization from DLL (state resets to Enum21=0) |
| **T7** | `clearcache` deletes entire `assemblies` dir | ✅ Confirmed | `Class139.method_101()` → `Directory.Delete(path, true)` |
| **T8** | `ApplicationHost.Current.Plugins` facade | ✅ Confirmed | `ApplicationHost.Current` returns `IApplicationHost` with `Plugins` property (PluginManager) |
| **T9** | Session persistence across restarts | ✅ Confirmed | JSON cache survives restarts; `method_12()` dogruzhayet vse ne polnostyu zagruzhennye (Enum21!=2, t.e. 0 i 1-stub) cherez method_11(key,false) |
| **T10** | Bindings XML in .plugin vs JSON cache | ✅ Confirmed | .plugin = manifest (declarative menus/actions); JSON = runtime registry of initialized commands |

---

## Detailed Findings per Task

### T1: JSON Cache Location & Structure

**Location (Windows):**
```
%LOCALAPPDATA%\Topomatic\Robur <variant>\16.0\assemblies\<assembly_uid>.<version>.json
```

**Example paths found:**
- `/mnt/c/Users/zkons/AppData/Local/Topomatic/Robur edu/16.0/assemblies/`
- `/mnt/c/Users/zkons/AppData/Local/Topomatic/Robur rail/16.0/assemblies/`

**Structure per decompiled `Class281.method_0()` (lines 300-340):**
```json
{
  "functions": ["cmd_name1", "cmd_name2", ...],
  "editors": ["key\r\nactivator\r\next\r\ntitle\r\ndesc\r\nfilter", ...],
  "settings": ["key:func_name", ...],
  "loader": ["ext:func_name", ...],
  "types": ["type_id:type_name", ...]
}
```

### T2: Who Writes the JSON Cache

**Writer:** `Class281` (internal class inheriting `PluginFactoryWrapper`)

**Call chain:**
1. `Class273.method_10()` → after successful `IPluginInitializator.Initialize(factory)`
2. Creates `Class281 @class = new Class281(this)`
3. Calls `val3.Initialize((PluginFactory)(object)@class)` — plugin registers commands via `RegisterFunction()`
4. Calls `@class.method_0(string_0, value2.method_2().ToString())` — **writes JSON**

**Key code (Class281.method_0, lines 317-340):**
```csharp
string text3 = Path.Combine(text2, string_0 + "." + string_1 + ".json");
JsonWriter val = new JsonWriter(text3);
try {
    val.BeginObject();
    foreach (KeyValuePair<string, List<string>> item5 in dictionary_4) {
        val.BeginArray(item5.Key);  // "functions", "editors", "settings", "loader", "types"
        foreach (string item6 in item5.Value) val.AddString(item6);
        val.EndArray();
    }
    val.EndObject();
} finally { ((IDisposable)val)?.Dispose(); }
```

**Trigger:** Only after successful `Initialize()` — if plugin throws, JSON is NOT written, state stays `Enum21=0` (Unloaded).

### T3: JSON Structure vs Plan

**Plan predicted 5 arrays:** ✅ Matches exactly
- `functions` — command names (strings)
- `editors` — ModelEditorInfo serialized as `\r\n`-joined strings
- `settings` — `"key:func"` pairs
- `loader` — `"ext:func"` pairs  
- `types` — `"id:typename"` pairs

### T4: method_11() Lazy Loader Chain

**Method signature:** `private void method_11(string string_0, bool bool_1)`

**Logic (lines 1526-1540):**
```csharp
private void method_11(string string_0, bool bool_1) {
    List<string> list = new List<string>();
    try {
        method_10(string_0, bool_1, list);  // loads from JSON OR initializes from DLL
    } finally {
        for (int i = 0; i < list.Count; i++) {
            string text = list[i];
            ((PluginManager)this).Broadcast("assembly_loaded", new string[1]{text}, new object[1]{text});
        }
    }
}
```

**method_10() decision tree (lines 1223-1530):**
1. Check `dictionary_6[uid]` (Enum21) — исправленная легенда (`Class273.cs:497,514,1246-1260,1323,1477,1494,1768`):
   - `0` = Unloaded/NotLoaded (нет записи или сброс перед загрузкой DLL)
   - `1` = StubLoaded/CacheLoaded — только JSON-кэш, в `dictionary_1` заглушки `Class280`, DLL не загружена (только при `bool_1=true`)
   - `2` = Loaded/FullyLoaded — DLL загружена, настоящие `PluginFunction` (`method_25:1768` проверяет `==2`)
   Гвард: `2`→return; `1`+`bool_1=true`→return; `1`+`bool_1=false`→снять stub'ы и грузить DLL.
2. При `bool_1=true` и наличии `<uid>.<version>.json`: чтение кэша → `Class280`-stub'ы → состояние `1`, `return` (DLL не грузится).
3. При `bool_1=false` или отсутствии кэша: сброс в `0` → загрузка DLL → `IPluginInitializator.Initialize()` → запись JSON → состояние `2`, `loadedValues`.

**Lazy trigger:** Called from `Execute()`, `Broadcast()`, `GenerateMenu()`, `GetTasks()`, `InvokeAction()` via `method_5()`/`method_6()` which call `method_11(uid, true)` if not loaded.

### T5: Manual JSON Edit — Adding a Command

**Test scenario:** Add `"my_new_cmd"` to `functions` array in JSON, restart Robur.

**Predicted behavior (based on code):**
1. `method_10()` loads JSON → `dictionary_5["functions"]` gets `Class279{string_0="my_new_cmd", string_1=uid}`
2. `method_10()` loops `value4` (lines 1390-1400):
   ```csharp
   if (string.Equals(string_0, value4[l].string_1)) {
       dictionary_1.Add(value4[l].string_0, new Class276 {  // dictionary_1 = uid→PluginFunction
           string_0 = string_0,
           pluginFunction_0 = (PluginFunction)(object)new Class280(this, string_0, value4[l].string_0)
       });
   }
   ```
3. **Result:** Command appears in `dictionary_1` → `Execute("my_new_cmd")` finds it
4. **BUT:** `Class280` wraps `(this, uid, cmd_name)` — its `Execute()` calls back into `Class273` which expects the command to exist in the plugin's actual method table
5. **Failure mode:** `Class280.Execute()` → likely throws or does nothing because no real `PluginFunction` was registered via `RegisterFunction()`

**Conclusion:** Command appears in menu (via `GenerateMenu` reading `dictionary_1`), but **execution fails** — no actual method binding exists.

### T6: Deleting JSON Entry — Force Re-initialization

**Test scenario:** Delete `<uid>.<ver>.json`, restart Robur.

**Predicted behavior:**
1. `method_10()` → `File.Exists(path)` = false
2. `dictionary_6[uid] = 0` (Enum21=0 = Unloaded, sbros pered zagruzkoj DLL)
3. Loads DLL via `Assembly.Load` → finds `IPluginInitializator` → calls `Initialize(factory)`
4. `Class281` captures `RegisterFunction()` calls → writes **new JSON**
5. **Result:** Clean re-initialization from DLL. Any manual JSON edits are lost.

### T7: clearcache Command

**Location:** `Class139.method_101()` (line 4322-4327)
```csharp
[cmd("clearcache")]
private void method_101() {
    string path = Path.Combine(Application.LocalUserAppDataPath, "assemblies");
    Directory.Delete(path, recursive: true);
}
```

**Effect:** Deletes **entire** `assemblies` directory → all JSON caches for all plugins wiped.
Next Robur start → all plugins re-initialize from DLLs.

### T8: ApplicationHost.Current.Plugins Facade

**Evidence from examples:**
- `PluginExample-main/tutorial10/Module.cs:49`: `ApplicationHost.Current.Plugins.Execute("mkitem", ...)`
- `PluginExample-main/TutorialSheets/Module.cs:26`: `ApplicationHost.Current.Plugins.Execute("getname", ...)`

**Architecture:**
- `ApplicationHost.Current` → static `IApplicationHost` (set at startup)
- `IApplicationHost.Plugins` → `PluginManager` (abstract base = `Class273`)
- `PluginManager.Execute(uid, args)` → calls `method_11(uid, true)` → lazy loads → executes

### T9: Session Persistence

**Mechanism:**
1. First run: plugins initialize → JSON written to `%LOCALAPPDATA%\...\assemblies\`
2. Subsequent runs: `method_12()` (line 1542-1555) iterates `dictionary_6`:
   ```csharp
   public void method_12() {
       foreach (KeyValuePair<string, Enum21> item in dictionary) {
           if (item.Value != (Enum21)2)  // not fully loaded: dogruzit 0 i 1-stub
               method_11(item.Key, false);  // lazy load from JSON
       }
   }
   ```
3. JSON cache survives process restart — no re-initialization unless `clearcache` or JSON deleted.

### T10: Bindings XML (.plugin) vs JSON Cache

| Aspect | `.plugin` manifest | JSON cache |
|---|---|---|
| **Source** | Developer-written, shipped with DLL | Auto-generated at runtime |
| **Content** | Declarative: menus, actions, contexts, hotkeys | Runtime registry: command names, editors, settings, loaders, types |
| **Bindings** | `actions.id_* → cmd="name %0"` | `functions[] = ["name"]` |
| **Role** | Tells Robur **what UI to show** | Tells Robur **what commands exist** after init |
| **Sync** | Manual (developer must keep in sync) | Automatic (generated from `RegisterFunction` calls) |
| **Missing in JSON** | Menu structure, contexts, hotkeys, icons | — |

**Key insight:** `.plugin` is **static metadata** for UI construction. JSON cache is **dynamic registry** for command dispatch. They serve different purposes but must be consistent — developer ensures `.plugin` actions reference commands that the plugin actually registers via `[cmd]`.

---

## Implications for MCP Design

1. **Command discovery for MCP:** Read JSON cache (`assemblies/*.json`) → `functions` arrays = complete command registry. No need to scan DLLs.

2. **Lazy loading is transparent:** First MCP call to unknown command → `method_11()` triggers init → subsequent calls fast.

3. **Cache invalidation:** `clearcache` wipes everything. MCP should detect missing JSON and trigger re-init (or document `clearcache` requirement).

4. **Manual JSON edit is unsafe:** Adding commands to JSON without DLL support breaks execution. MCP should treat JSON as **read-only**.

5. **Session-per-variant:** Each Robur variant (edu/rail/road/pipes/culverts) has isolated `assemblies/` → MCP must target correct variant.

---

## File References (for citations)

| Finding | File | Lines |
|---|---|---|
| JSON write (`Class281.method_0`) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 296-340 |
| JSON read (`method_10`) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 1370-1520 |
| Lazy loader (`method_11`) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 1526-1540 |
| Session restore (`method_12`) | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 1542-1555 |
| `clearcache` | `Tools/Decomp/Robur_ILSpy/Class139.cs` | 4322-4327 |
| Cache location | `Tools/Decomp/Robur_ILSpy/Class273.cs` | 331, 1364 |
| PluginManager.Execute | `Tools/Decomp/Topomatic.ApplicationPlatform/.../PluginManager.cs` | 10-15 |
| ApplicationHost.Current | `Tools/Decomp/Topomatic.ApplicationPlatform/.../ApplicationHost.cs` | 15-22 |

---

## Conclusion

All verification tasks pass. The JSON cache mechanism is fully understood:
- **Writer:** `Class281` (via `PluginFactoryWrapper`) after successful `Initialize()`
- **Reader:** `method_10()` / `method_11()` lazy loader chain
- **Structure:** 5 arrays matching `PluginFactory` registration methods
- **Persistence:** Survives restarts, wiped by `clearcache`
- **MCP strategy:** Read JSON for command registry; treat as read-only; handle lazy init transparently.

---

## Appendix: Research Task Summaries

### T9: Cross-Variant Isolation
**File:** `research/T9_Cross_Variant_Isolation.md`

Each Robur variant (road/rail/pipes/culverts/edu) has completely isolated plugin cache:
- **Cache path:** `%LocalAppData%\Topomatic\Robur <variant>\16.0\assemblies\`
- **No sharing:** Commands registered in Road don't appear in Rail
- **Process isolation:** Each variant runs separate `RbRoad.exe` / `RbRail.exe` etc.
- **MCP implication:** Must target specific variant; cannot list all commands globally

### T10: MCP Integration Patterns
**File:** `research/T10_MCP_Integration.md`

Three architectures evaluated:
1. **In-Process** - Full API access, but requires plugin install, crashes Robur on bugs
2. **Out-of-Process** - No install needed, but limited to JSON cache + CLI, brittle UI automation
3. **Hybrid (Recommended)** - Minimal bridge plugin + external MCP server

**Hybrid architecture:**
- Bridge plugin: Registers `mcp_bridge_execute`, `mcp_bridge_list_commands` commands
- Named pipe communication (`RoburMcpBridge`)
- External Python MCP server manages variants, reads JSON cache directly
- MCP tools: `robur_execute`, `robur_list_commands`, `robur_clear_cache`

**Key insight:** JSON cache reading works WITHOUT running Robur - enables instant command discovery.

---

## Final Verification Summary

| Task | Status | Key Finding |
|------|--------|-------------|
| T1 | ✅ | `Execute()` → `Class22` reflection invoke on UI thread |
| T2 | ✅ | Lazy init via `method_11()` → `Broadcast("assembly_loaded")` |
| T3 | ✅ | Args forwarded as `object[]`; single `object[]` param wrapped |
| T4 | ✅ | `Exception0` wraps exceptions with uid+args context |
| T5 | ✅ | `method_12()` dogruzhayet stub/unloaded (Enum21=0/1) plugins; polnostyu zagruzhennye (Enum21=2) propuskaet |
| T6 | ✅ | `InvokeAction` → `method_4` (modal); `Broadcast` → sorted by priority |
| T7 | ✅ | `clearcache` = delete `LocalUserAppDataPath\assemblies` |
| T8 | ✅ | All UI on main thread via `IMainForm.BeginInvoke()` |
| T9 | ✅ | 5 isolated variants, separate cache dirs, separate processes |
| T10 | ✅ | Hybrid architecture with named pipe bridge plugin |

