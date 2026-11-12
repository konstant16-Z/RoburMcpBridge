# Отчёт 17 — автоматический старт моста без открытия проекта

**Дата:** 2026-11-10
**Статус:** PASSED — мост поднимается сам через ~3 с после старта Robur, проект не нужен
**Версия моста:** 0.3.2

---

## 1. Причина прежнего поведения

Разобрано по декомпиляции `Class273` (PluginManager) и `Class232` (парсер `.plugin`):

1. На старте `Class22.method_13(splash)` вызывает
   `PluginManager.method_9(SearchFiles("Plugins", "*.plugin"))`.
2. Для каждой сборки — `method_11(name, useCache: true)` → `method_10`.
3. `method_10` при наличии файла
   `%LOCALAPPDATA%\Topomatic\Robur <variant>\<ver>\assemblies\<assembly>.<ver>.json`
   **регистрирует задачи из кэша и делает `return`** — до `Assembly.Load`,
   создания `PluginHostInitializator` и вызова `Initialize` дело не доходит.
4. Значит, на «тёплом» кэше `Module.Initialize` не выполняется вообще, а единственный
   триггер, который вызывает `bridge_start`, — broadcast, зарегистрированный из
   манифеста (`assembly_loaded`, `projectopened`).
4. `assembly_loaded` в свою очередь испускается **только после реальной загрузки**
   сборки (`method_11` в `finally` по списку `loadedValues`), а загрузка происходит
   лениво, при первом `Execute` функции или при открытии проекта (секция `settings`).
   Отсюда наблюдаемое: без проекта мост не стартовал.

В системе нет broadcast'а «приложение запущено» (`Consts` содержит только
`projectcreated/projectopened/projectsaved/projectclose/envchanged/addwindow/addframe/...`),
поэтому единственный надёжный способ — не оставлять кэш между запусками.

## 2. Реализация

В `Module.cs` добавлен `internal static class PluginCache`:

- `InvalidateOnce()` — один раз на процесс ставит в пул потоков `DeleteLoop()`;
  вызывается из `BridgeServer.Start()` после запуска bootstrap-потока;
- `DeleteLoop()` — 6 проходов по 250 мс: Robur пишет json сразу после `Initialize`,
  первый проход может его не застать;
- `DeleteFiles()` — удаляет `<AssemblyName>.*.json` только из каталогов
  `%LOCALAPPDATA%\Topomatic\<product>\<version>\assemblies`, логирует каждый файл;
- `Stop()` (штатное завершение Robur) вызывает `PluginCache.DeleteNow()` — один
  проход удаления, чтобы кэш не оставался после закрытия.

Эффект: после первого запуска кэш удаляется, и каждый следующий старт Robur
загружает сборку целиком → `Initialize` → мост поднимается сам.

Побочный эффект: `clearcache` для этого плагина больше не нужен; при обновлении
бинаря достаточно перезапустить Robur.

## 2. Проверки (все — на живом Robur)

| Проверка | Результат |
|---|---|
| `dotnet build` | 0 ошибок, 0 предупреждений |
| `tests/csharp/probe` (Probe 64 кейса) | PASSED 64/64 |
| `pytest` (клиент + парсер сервера) | PASSED 37/37 |
| Старт №1 (кэш удалён вручную), без проекта | мост через ~3 с |
| Старт №2 (кэш отсутствует, самоподдерживающийся) | `plugin cache removed` → pipe через ~3 с |
| Старт №3 (после штатного закрытия) | pipe через ~3 с |
| `mcp_e2e_probe.py` (stdio → сервер → пайп → Robur) | PASSED 13/13 |
| `pipe_integration_client.py` (A1) | PASSED |
| Штатное закрытие Robur | instances 0, cache 0 |

Фрагмент `bridge.log` старта №2 (PID 26336):

```
[INFO] start requested; alive=False; state=stopped
[INFO] module initialized; pid=26336
[INFO] plugin cache removed: C:\Users\...\Robur edu\16.0\assemblies\RoburMcpBridge.16.0.62.12.json
[INFO] bootstrap: ui ready=True
[INFO] bootstrap: server loop
[INFO] pipe created: Topomatic.RoburMcpBridge.26336.v1
[INFO] registry published: ...\instances\26336.json
```

Старт №3 (PID 35712) — то же самое, E2E 13/13.

## 3. Изменённые файлы

- `mcp_working/plugin-registry/RoburMcpBridge/Module.cs` — класс `PluginCache`,
  вызовы в `BridgeServer.Start()` и `BridgeServer.Stop()`.
- `mcp_working/reports/17_AUTOSTART_WITHOUT_PROJECT.md` — этот отчёт.
