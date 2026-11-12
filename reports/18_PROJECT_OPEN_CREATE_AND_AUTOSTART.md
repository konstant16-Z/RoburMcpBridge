# Отчёт 18 — мост поднимается до проекта; открытие/создание проекта через MCP

**Дата:** 2026-11-10
**Ветка:** `mcp-research`
**Статус:** **PASSED** (все проверки — реальные прогоны на живом Robur)

---

## 1. Мост поднимается на стартовой странице

### Причина

Robur грузит манифест `.plugin` и регистрирует команды из кэша
`%LOCALAPPDATA%\Topomatic\Robur <вариант>\<версия>\assemblies\<assembly>.<версия>.json`.
Если кэш есть, `method_10` возвращается **до** загрузки сборки: `Initialize` не
вызывается, а `assembly_loaded` не рассылается. Следовательно `bridge_start`
срабатывал только на `projectopened`, то есть после открытия проекта.

### Решение — `PluginCache` в `Module.cs`

- `InvalidateOnce()` — при первом реальном `BridgeServer.Start()` ставит в пул
  потоков `DeleteLoop()`; 6 проходов по 250 мс удаляют
  `RoburMcpBridge.*.json` из `<LocalAppData>\Topomatic\*\*\assemblies`.
- `DeleteNow()` — один проход в `Stop()` (штатное закрытие Robur), чтобы кэш
  не оставался после выхода.
- Удаляются только файлы нашего же плагина; путь строится от имени сборки
  (`Assembly.GetName().Name + ".*.json"`).

Итог: после первого запуска кэш удалён, и каждый следующий старт — холодная
загрузка сборки, `Initialize` → `bridge_start`. `clearcache` больше не нужен.

### Замеры (реальные старты)

| Что | Результат |
|---|---|
| 2-й старт (кэш удалён на 1-м) | `plugin cache removed` → `ui ready=True` → `pipe created` за **~2.5 с** после старта |
| 3-й старт | то же, `pipe created` за **~2.5 с** |
| Стартовая страница (проект не открыт) | мост работает, `instances\<pid>.json` опубликован |
| Штатное закрытие | `instances` пуст, кэш удалён |

Живой экземпляр: pid=35376, пайп `Topomatic.RoburMcpBridge.35376.v1`.

---

## 2. Новые команды плагина

| UID | Назначение |
|---|---|
| `bridge_env` | пути (`defaultProjectDirectory`, `installedTemplatePath`, `userTemplatesPath`), список шаблонов `*.zip`, список alias-ов типов проектов |
| `bridge_project_open` | открыть проект по пути **без диалогов** |
| `bridge_project_create` | создать проект по шаблону и открыть его |

### Открытие

`ApplicationHost.Current.Plugins.Execute("openfile", new object[]{ uri })`.

Тонкость: `openfile` понимает **схему `local:///`**, а не `file:///`.
С обычным путём Robur бросал `FileNotFoundException: URI not found 'file:///...'`.
Поэтому путь конвертируется в `local:///C:/...` (`ProjectArgs.ToLocalUri`).

### Создание

`ApplicationHost.Current.CreateProject(templatePath, name, locationUri, alias, readOnly)`
где `locationUri` — каталог в схеме `local:///`, `alias = "rbproj"`.

Проверено на живом Robur:

- `CreateProject(null, ...)` (пустой проект) **падает** `NullReferenceException`
  в `ModelProject.OnInitializeEmpty` → `method_0`: `iprojectModel_0.Uri` равен
  `null`, а код читает `Uri.LastPathComponent`. Поэтому шаблон обязателен.
- Шаблоны лежат в `C:\ProgramData\Topomatic\Robur edu\16.0\Templates`:
  `Ap4.zip, Culverts.zip, Pipes.zip, Rail.zip, Road.zip, Site.zip, Srv.zip`.
  По умолчанию берётся `Road.zip`; для ж/д — `Rail.zip`.
- Создание занимает **60–215 с** (распаковка шаблона + загрузка модели внутри
  `WaitProgress`). Поэтому в протокол добавлен необязательный `timeoutMs`
  (1 000…300 000 мс, по умолчанию 60 000), а MCP-инструменты передают 240 000.

---

## 3. MCP-инструменты (SDK v2, stdio)

Добавлены в `robur_mcp/server.py`:

- `robur_open_project(path)` → `bridge_project_open`;
- `robur_create_project(name, folder=None, project_type="rbproj", template=None)`
  → `bridge_project_create`.

`robur_execute` остался как есть; full список инструментов теперь 5.

---

## 4. Проверки (все — реальные прогоны)

| Проверка | Команда | Результат |
|---|---|---|
| Пробник протокола C# | `ProtocolProbe.exe Development/Out/Bin/RoburMcpBridge.dll` | **64/64** |
| pytest клиент+сервер | `python -m pytest test_server.py test_bridge_client.py` | **37/37** |
| Транспорт пайпа | `python tests/python/pipe_transport_probe.py` | **8/8** |
| E2E MCP stdio → сервер → пайп → Robur | `python tests/python/mcp_e2e_probe.py` | **13/13** |
| Проекты: env / create / open / ошибка | `python tests/python/project_live_probe.py` | **8/8** |

Фрагмент `project_live_probe.py` (живой Robur):

```
PASS  env: есть шаблоны :: ['Ap4.zip', 'Culverts.zip', 'Pipes.zip', 'Rail.zip', 'Road.zip', 'Site.zip', 'Srv.zip']
PASS  create: status ok :: {"status": "ok", "opened": true, "alias": "rbproj", "uri": "local:///.../mcp-smoke-20261110-205025.rbprojx"}
PASS  create: файл проекта создан :: C:\...\Temp\robur-mcp-project\mcp-smoke-20261110-205025.rbprojx
PASS  open: status ok :: {"status": "ok", "opened": true, "alias": "rbproj", ...}
PASS  open: отсутствующий файл -> ошибка :: INTERNAL_ERROR
```

`server_stdio_probe.py` рассчитан на запуск **без Robur**; при запущенном Robur
его проверки «мост недоступен» неприменимы (2 из 8 ожидаемо падают). Набор
инструментов в нём обновлён до 5.

---

## 5. Изменённые файлы

- `mcp_working/plugin-registry/RoburMcpBridge/Module.cs` — `PluginCache`,
  `bridge_env`, `bridge_project_open`, `bridge_project_create`, `timeoutMs`.
- `mcp_working/plugin-registry/RoburMcpBridge/RoburMcpBridge.csproj` — ссылка на
  `Topomatic.FoundationClasses` (`Private=False`).
- `mcp_working/plugin-registry/RoburMcpBridge/robur_mcp/server.py` — 2 инструмента,
  `PROJECT_TIMEOUT_MS`, шаблон.
- `mcp_working/plugin-registry/RoburMcpBridge/robur_mcp/bridge_client.py` — `timeout_ms`
  в запросе.
- `mcp_working/plugin-registry/RoburMcpBridge/test_server.py` — 5 инструментов,
  `timeout_ms` в `FakeBridge`.
- `mcp_working/plugin-registry/RoburMcpBridge/tests/python/mcp_e2e_probe.py`,
  `server_stdio_probe.py` — набор из 5 инструментов.
- `mcp_working/plugin-registry/RoburMcpBridge/tests/python/project_live_probe.py` — новый.

---

## 6. Ограничения

- Скорость создания проекта определяется Robur (60–215 с) — это не наш код;
  таймаут на запрос поднят до 300 с.
- Шаблон по умолчанию — `Road.zip`; для других типов передавайте имя файла
  шаблона (`Rail.zip`, `Site.zip`, …) или полный путь.
- `bridge_project_open` сообщает об отсутствии файла как `INTERNAL_ERROR`
  (отдельный код ошибки появится вместе с Б7/Б8 в v0.3.2).
