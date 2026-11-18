# INSTALL.md — сборка и развёртывание RoburMcpBridge (v0.4.5)

## Состав

* Исходный код плагина (12 файлов: `Module.cs`, `BridgeServer.cs`, `UiDispatcher.cs` и др.) + `RoburMcpBridge.csproj` / `RoburMcpBridge.r50.csproj` (net48, `<LangVersion>8.0</LangVersion>`)
* `RoburMcpBridge.plugin` — манифест (broadcasts `assembly_loaded`/`projectopened` → `bridge_start`, actions, menubars)
* `robur_mcp/` — внешний MCP-сервер (Python, STDIO, MCP SDK v2) + `bridge_client.py`
* `tests/python/` — пробы для живого Robur; `test_server.py`, `test_bridge_client.py` — pytest без Robur

## Сборка

```powershell
# Вариант 1: в штатный Bin (Robur должен быть ЗАКРЫТ — DLL блокируется процессом)
msbuild RoburMcpBridge.csproj -restore -p:Configuration=Debug

# Вариант 2: в отдельный каталог (Robur запущен; затем скопировать после закрытия)
msbuild RoburMcpBridge.csproj -restore -p:Configuration=Debug `
  '-p:OutputPath=C:\...\RoburMcpBridge\obj\v038\' '-p:AppendTargetFrameworkToOutputPath=false'

# Копирование результата Варианта 2 в Bin (Robur должен быть закрыт):
Copy-Item obj\v038\RoburMcpBridge.dll, obj\v038\RoburMcpBridge.plugin -Destination <каталог Robur>\Development\Out\Bin\
```

Результат: 0 Errors / 0 Warnings. Успешная сборка ≠ работающий мост: живая приёмка — `A1`.

## Развёртывание

1. `RoburMcpBridge.dll` и `RoburMcpBridge.plugin` — в `Development\Out\Bin\` (каталог запуска Robur).
2. **Allowlist (О2, обязателен):** `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\allowlist.txt` —
   по одному UID на строку, `#` — комментарий. **Нет файла → `NOT_ALLOWED` для любой команды.**
   *Минимальный набор для базового MCP* (ping/version/list_commands/execute):
   `bridge_start`, `bridge_status`, `updategui`.
   *Для проб с проектами* — bonus, не в исходном ТЗ (отчёты 18/20), команды меняют
   состояние — добавлять осознанно: `bridge_env`, `bridge_project_open`, `bridge_project_create`.
   *v0.3.9, project_* tools* — команды меняют структуру проекта, добавлять осознанно:
   `bridge_project_get_active`, `bridge_project_list_models`, `bridge_project_activate_item`,
   `bridge_project_save`, `bridge_project_create_model`, `bridge_project_create_folder`.
   *v0.4.3*: `bridge_project_close` — headless-закрытие с автосохранением (без диалога).
   `project_delete_item` (удаление элементов проекта) **не портирован** — destructive,
   в allowlist v0.3.9 не входит (ТЗ v0.3.9 §6).
   *Scope allowlist (v0.4.0 L8): ограничивает только pipe-клиента моста; выполнение
   `[cmd]`-команд внутри Robur (меню, hotkeys, другие плагины) allowlist не ограничивает.*
3. MCP-сервер: `python -m robur_mcp.server` (зависимости: `mcp>=2,<3`, `pywin32`, `psutil`).
   Выбор экземпляра Robur: `--pid <pid>` | `--pipe <имя>` | переменная `ROBUR_MCP_PIPE`;
   при нескольких живых Robur без выбора — `BridgeAmbiguous`.
   *Trust-check (v0.4.0 M3): `bridge_project_open` и `bridge_project_create` принимают
   только расположения внутри доверенных хранилищ Robur (`FileManager.HasDrive`);
   из `%TEMP%`/Downloads → `PROJECT_NOT_TRUSTED`.*
4. Манифест `RoburMcpBridge.plugin` содержит `menubars` только для корня `rbproj` —
   пункты меню «MCP» видны в проектах типа rbproj (v0.4.0 L9). Для остальных вариантов
   (road/rail/pipes/culverts) мост работает без меню: команды доступны через pipe/MCP,
   `bridge_start` стартует по broadcast `assembly_loaded`.

## Проверка после установки

Основная проверка — суит pipe-интеграций (не только лог):

```powershell
cd <репо>\RoburMcpBridge\plugin-registry\RoburMcpBridge
python tests\pipe_integration_client.py
```

Ожидание: `A1 pipe-проверки PASSED` (ping/version/request-per-connection/
list_commands/INVALID_ARGS/FRAME_TOO_LARGE). Быстрая альтернатива одной командой:

```powershell
python -c "import sys; sys.path.insert(0,'.'); from robur_mcp.bridge_client import PipeBridgeClient; r=PipeBridgeClient.from_env().call('ping')['result']; print(r['pid'], r['bridgeVersion'])"
```

Вторично (что именно смотреть в `bridge.log`): `module initialized`, `pipe created`,
`registry published` — но их наличие не заменяет суит.

## Кэш плагинов Robur (главная ловушка)

Доступность `[cmd]`-команд определяется кэшем
`%LOCALAPPDATA%\Topomatic\Robur <вариант>\<версия>\assemblies\<Сборка>.<версия>.json`:
старт Robur читает кэш и регистрирует команды; реальная загрузка DLL и перезапись кэша — при
первом вызове. Новая `[cmd]` невидима, пока сборка не загружалась; устаревший кэш — частая
причина «Initialize не вызывается» / «Function not found».

**Процедура обновления моста (Kill/обновление):**

1. Закрыть Robur **штатно** (WM_CLOSE: `CloseMainWindow` или `taskkill` без `/F`) — при закрытии
   `ModulePluginHost.Dispose` → BridgeServer.Stop → registry-запись удаляется (проверено 2026-11-11,
   bridge.log содержит `ModulePluginHost.Dispose`). **Не** завершать процесс `Stop-Process`/`taskkill /F`:
   это kill — unpublish невозможен, `<pid>.json` останется (клиент отфильтрует по времени,
   мост подчистит на следующем старте). Мост также удаляет СВОЙ `RoburMcpBridge.*.json`
   на старте/стопе (`PluginCache.InvalidateOnce`/`DeleteNow`); kill → перезапуск без проекта —
   мост стартует (проверено 2026-11-11).
   Известное ограничение (v0.4.4 L-1, Won't fix): защита от переиспользования PID сверяет
   `processStartTimeUtc` без учёта DST fall-back — в час осеннего перевода часов (1 раз в год)
   живой экземпляр может быть ошибочно отвергнут как чужой; обход — перезапуск Robur.
   Известное ограничение (v0.4.4-fix, **won't fix**): теоретическая гонка
   `BridgeServer.Start()` (bootstrap-поток) с `ProcessExit` при быстром закрытии Robur сразу
   после старта. v0.4.4-fix #5 частично закрывает: `token.IsCancellationRequested`
   проверяется перед `_activePipe = pipe` и перед `PublishEntry()` — публикация реестра
   после Stop() не происходит. Остаточное окно (перезапись `_bootstrapThread` между
   `new Thread(...)` и `_bootstrapThread.Start()`) принято как known limitation:
   воспроизведение требует закрытия Robur ровно в микросекунду между этими операциями.
2. Скопировать новую DLL в Bin.
3. Запустить Robur: `broadcasts: assembly_loaded` → `bridge_start` → Pipe → registry `<pid>.json`.
4. Лог-проверка: `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\bridge.log` — строки `module initialized`,
   `pipe created`; `instances\<pid>.json` появился.
5. **Функциональная проверка (обязательная — «pipe created в логе» ≠ «мост отвечает»):**

   ```powershell
   python tests\pipe_integration_client.py    # из каталога RoburMcpBridge\plugin-registry\RoburMcpBridge
   ```

   Ожидание: `A1 pipe-проверки PASSED` (ping, version, list_commands, execute, FRAME_TOO_LARGE).
   `NOT_RUN` — мост не стартовал (раздел «Кэш плагинов Robur»); `FAILED` — смотреть bridge.log.
   Без этого шага проблема проявится только при подключении MCP-клиента.

Если после обновления команда не находится (`COMMAND_NOT_FOUND`) — штатная очистка кэша
командой Robur `clearcache` в командной строке Robur, затем перезапуск. Ручное удаление
`RoburMcpBridge.*.json` — только как запасной вариант; мост делает это сам (`PluginCache.DeleteLoop`
с повторами ~1.5 c). **Не** удалять чужие `*.json` в `assemblies\` — это кэши других плагинов.

**Окно stale-cache (остаточный риск):** при аварийном завершении Robur во время очистки
кэша или при невозможности удалить файл (блокировка антивирусом/сторонним процессом)
устаревший `RoburMcpBridge.*.json` может сохраниться: Robur зарегистрирует команды из
старого кэша вместо актуального Initialize, и мост не загрузится. Если мост не поднимает
Pipe — проверьте наличие и дату кэша `RoburMcpBridge.*.json` в каталоге `assemblies\`;
при необходимости удалите только кэш моста и перезапустите Robur.

Уточнение: опасен только кэш с **другим набором команд** (отчёт 14). Если набор uid'ов
тот же, `projectopened` запустит мост **через заглушку** (Class280: команды из кэша
регистрируются как ленивые, DLL грузится при первом `Invoke`), даже если `DeleteLoop`
не успел удалить кэш. Имя файла кэша — `<Сборка>.<версия платформы>.json` (версия
хоста, одна для всех плагинов) и не меняется при обновлении DLL моста.

## Миграция с версий до v0.3.2 (обязательно при апгрейде старой установки)

Версии **до v0.3.2 не чистили свой кэш** — в `assemblies\` может остаться стейл-кэш,
который маскирует загрузку новой DLL (та самая ловушка из отчёта 14: «Initialize не
вызывается» / `Function not found` — она скрывала все провалы A1). Начиная с v0.3.2 мост
удаляет свой кэш сам на каждом старте/стопе, но при первом запуске **поверх старой
установки** сделайте вручную:

```powershell
# 1. Закрыть Robur штатно (WM_CLOSE, см. правило ниже)
# 2. Удалить ТОЛЬКО свои кэши (wildcard по всем вариантам Robur):
Get-ChildItem "$env:LOCALAPPDATA\Topomatic\Robur*\16.0\assemblies\RoburMcpBridge*.json" | Remove-Item -Force
# 3. Скопировать новую DLL в Bin, запустить Robur
```

Удалять только файлы `RoburMcpBridge*.json` — чужие кэши других плагинов не трогать.
После первого успешного старта на v0.3.2+ миграция закончена (дальше мост чистит сам,
стейл-кэш между сессиями невозможен по построению — отчёт 21).

## Флейвор сборки под другую платформу (Rail 16.0.50.x)

DLL моста привязывается strong-name к `Topomatic.ApplicationPlatform` / `Topomatic.FoundationClasses`
той версии, против которой собрана (production: 16.0.62.12). Вариант платформы грузит её только
если `oldVersion`-диапазон `bindingRedirect` в `<variant>.exe.config` **покрывает запрошенную
версию**; иначе — молчаливый FileLoadException: манифест парсится, `broadcasts` срабатывают,
но сборка не грузится → «Ошибка broadcast - bridge_start не найден».

Проверенное правило (отчёт 27): сборка против **16.0.50.7** (`Development\Out\Bin_16_50\`) работает
в обе стороны — на Rail 16.0.50.8 вниз (Rail-redirect `16.0.0.0-16.0.50.8 → 16.0.50.8`) и на
edu 16.0.62.12 вверх (edu-redirect `16.0.0.0-16.0.62.29 → 16.0.62.12`). Rail-флейвор:

```powershell
# те же исходники, ссылки на Bin_16_50, AssemblyName = RoburMcpBridge (имя файла то же)
MSBuild.exe RoburMcpBridge.r50.csproj -p:Configuration=Debug
# результат: obj\v0381r50\RoburMcpBridge.dll
```

Компиляция против 16.0.50.7 проходит 0 ошибок — все API моста существуют в старой платформе
(`ApplicationHost.Current`, `IMainForm`/`ISynchronizeInvoke`, `GetTasks`, `FileManager.HasDrive`,
`GetAvailableModelTypes`/`InstalledTemplatePath`).

Деплой на другой вариант: DLL+манифест — в **корень каталога установки** варианта (раскладка
плоская, как у edu). При живом кэше функций варианта
(`%LOCALAPPDATA%\Topomatic\<вариант>\16.0\assemblies\*.json`) платформа не пересканирует
манифесты, и новый `.plugin` остаётся невидимым. Порядок:
* DLL **обновляется**, манифест уже известен платформе — удалить только `RoburMcpBridge*.json`
  (правило «Миграция» выше; чужие кэши не трогать).
* Манифест **новый** (первый деплой на вариант) — нужен штатный `clearcache` платформы
  (host `[cmd]`): удаление только своего стаба перескан не запускает, пока у плагина ещё нет
  собственного стаба (наблюдение отчёта 27). Полный wipe `*.json` допустим только на
  одноразовых стендах (VM) — на пользовательских машинах чужие кэши не удалять.
Контроль: в кэше появится `<Assembly>.<версия платформы>.json`, DeleteLoop
моста удалит его — это норма.

## Проверено на версиях Robur

| Variant | Версия платформы | Сборка моста | Статус | Отчёт |
|---|---|---|---|---|
| Robur edu | 16.0.62.12 | **v0.4.5** (bind 16.0.62.12) | ✅ Актуальная: E2E 19/19, A1, struct 55/55 (project_* tools), close-all, kill-safe (ghost cleanup), Dispose/unpublish, fresh install (LC7) | 25–37 |
| Robur rail | 16.0.50.8 (VM «VMRobur») | r50-флейвор (bind 16.0.50.7) | ⚠️ PARTIAL_RUNTIME: A1 pipe ×2, rail_probe ×2 (updategui COMPLETED, bridge_env ok, классификатор, NOT_ALLOWED, INVALID_ARGS), kill-safe (ghost cleanup), Dispose/unpublish — PASSED; `bridge_project_*` НЕ проверено | 27 |
| Robur rail → edu (dev Bin) | 16.0.62.12 | **тот же r50-DLL** | ✅ Кросс-версия: A1 + rail_probe PASSED, list_commands 3573/3573 truncated=False — один r50-DLL покрывает обе платформы | 27 |
| Robur (production) | — | — | Не проверялся (стенд недоступен; bridge функционально одинаков на платформах с PluginManager) | — |

* Живые пробы edu (отчёты 12, 17, 18, 19): автостарт без проекта, открытие/создание проекта,
  штатное закрытие / kill -9 / двойной kill / два экземпляра / обрыв клиента / kill посреди
  запроса — PASSED, E2E 13/13, project probe 8/8.
* На production-вариантах при проблемах запускать с `ROBUR_MCP_TRACE=1` и прикладывать
  `bridge.log`. Код вариант-агностичен: `Application.LocalUserAppDataPath` + wildcard `Robur*`
  (grep по `'Robur edu'`, `'16\.0'`, `'16\.0\.62'` пуст).

## Расположение тестовых проектов (предупреждение о доверенных местах)

По умолчанию пробы (`project_live_probe.py`) создают тестовые проекты в
`%TEMP%\robur-mcp-project`. Robur показывает предупреждение о недоверенном
расположении. Чтобы его не было:

* расположить тестовые модели в доверенном месте, например задать
  `ROBUR_MCP_PROBE_DIR=C:\Projects\mcp-probes` (папка уже в доверенных), **или**
* один раз добавить тестовую папку как дополнительное хранилище в настройках
  Robur: **«Сервис → Настройка → Файлы»**.

Файл настроек Robur: `C:\Users\<user>\OneDrive\Документы\Топоматик Robur (Учебная версия)\Settings\CurrentSettings.rbsettings`
(Stg/XML) — ключа доверенных мест в нём НЕТ.

**Список доверенных хранилищ хранится в реестре Windows** (подтверждено 2026-11-11):

```
HKCU\Software\Topomatic\<вариант>\16.0\Environment   (REG_SZ: Drives)
```

`Drives` — элементы через `;`, каждый — пара «URI хранилища + локальный каталог-кэш»:

* `tfs://https/cloud.topomatic.ru/<id>` + `...\Roaming\Topomatic\<вариант>\16.0\projects\<id>` — облачное хранилище Topomatic Cloud;
* `local:///<каталог>` + `...\projects\local` — локальное хранилище (по умолчанию — `Documents\Топоматик Robur …\Projects`).

Список у каждого варианта свой (Robur edu / road / culverts / rail / pipes). Проекты
вне этих хранилищ (например, `%TEMP%`) вызывают предупреждение о недоверенном
расположении. Для проб: либо `ROBUR_MCP_PROBE_DIR` на подкаталог внутри доверенного
хранилища (например `...\Топоматик Robur (Учебная версия)\Projects\mcp-probes`),
либо добавить папку через **«Сервис → Настройка → Файлы»** (Robur впишет её в `Drives`).

Рекомендуемый дефолт проб: подкаталог внутри локального хранилища
(`...\Топоматик Robur (Учебная версия)\Projects\mcp-probes`). Замер 2026-11-11:
`CreateProject` из доверенной папки — 44 с (сам), из `%TEMP%` — 156–515 с
(может не вернуться до закрытия окна ленты — см. PROTOCOL.md).

## Известный баг Robur edu (CreateProject)

`bridge_project_create` может не возвращать управление, пока живо окно ленты
(`Form2`) и/или проект создаётся в недоверенном расположении: клиент получает
`COMMAND_TIMEOUT` с `executionState = TIMED_OUT_RUNNING`. **Повторять команду
после этого НЕЛЬЗЯ — будет создан второй проект.** Проект при этом создаётся и
открывается сразу: проверяйте факт по файлу или `robur_bridge_status`. В
доверенном хранилище (`Drives`, см. ниже) create возвращается сам за ~44 с.
Детали и замеры — PROTOCOL.md и отчёт 20 (раздел «Известное ограничение»).

## Диагностика

| Симптом | Где смотреть |
|---|---|
| Мост не стартует | `bridge.log`, `%TEMP%\roburmcp-bootstrap.log` (при `ROBUR_MCP_TRACE=1`) |
| **kill → перезапуск → мост не стартует** | вручную удалить свой кэш (команда из раздела «Миграция с версий до v0.3.2»), перезапустить; с v0.3.2 стейл-кэш невозможен по построению — если воспроизвелось, собрать доказательства (bridge.log + `ROBUR_MCP_TRACE=1`) и заводить баг |
| Клиент не находит Robur | `instances\<pid>.json` существует? pid жив? `bridge_status` |
| `NOT_ALLOWED` | allowlist.txt существует и содержит UID? |
| **`job_status` показывает `state=RUNNING` более 120 с на `bridge_project_create`** | известное ограничение Robur edu — окно ленты Form2. Проект мог быть создан, но это необходимо проверить: файл `<defaultProjectDirectory>/<sanitizedName>/<sanitizedName>.rbprojx` (v0.4.1 — конвенция подпапки; `sanitizedName` — из ответа create, `defaultProjectDirectory` и `projectFolderConvention` — из `bridge_env`), затем доступность проекта в Robur. Не повторять команду автоматически — повтор при непустой подпапке вернёт `PROJECT_FOLDER_CONFLICT`. См. PROTOCOL.md, «Зависание в UI» |
| **`job_status` показывает `state=QUEUED` более 60 с** | UI-поток занят (модальный диалог, sync execute или предыдущая async-задача). Продолжать опрос, не повторять команду. Если более 300 с — проверить UI и возможную блокировку Robur. См. PROTOCOL.md, «Зависание в UI» |
| `COMMAND_NOT_FOUND` при execute, но UID не в `list_commands` | норма: list_commands показывает только команды плагинов; host-команды (updategui, clearcache, …) в список не входят, но исполняются через execute, если в allowlist (PROTOCOL.md, «Scope list_commands») |
| `create` висит и завершается `TIMED_OUT_RUNNING` | известное ограничение Robur edu (см. PROTOCOL.md): CreateProject не возвращается, пока живо окно ленты (Form2); проект создан — НЕ повторять команду, проверьте `<defaultProjectDirectory>/<sanitizedName>/` (v0.4.1) |
| `RESULT_SERIALIZATION_FAILED` | норма для сложных CAD-объектов; используйте команды, возвращающие простые значения |
| Два Robur | клиент: `--pid`, иначе `BridgeAmbiguous` со списком pid |

### ROBUR_MCP_TRACE=1 — как включать

Трассировка загрузки пишется в `%TEMP%\roburmcp-bootstrap.log` (плюс штатный
`%LOCALAPPDATA%\Topomatic\RoburMcpBridge\bridge.log`). Переменную задать **до запуска
Robur**. Пользовательская переменная (рекомендуемый способ):

```powershell
# 1. Закрыть Robur.
# 2. Установить переменную окружения пользователя:
[Environment]::SetEnvironmentVariable('ROBUR_MCP_TRACE', '1', 'User')
# 3. Запустить Robur — трассировка идёт в %TEMP%\roburmcp-bootstrap.log и bridge.log.
# Отключение:
[Environment]::SetEnvironmentVariable('ROBUR_MCP_TRACE', $null, 'User')
```

Разовая альтернатива на сессию PowerShell (Robur запускать из этой же сессии):
`$env:ROBUR_MCP_TRACE = "1"`.
