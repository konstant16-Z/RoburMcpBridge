# Отчёт 27 — RoburMcpBridge на старой платформе Rail 16.0.50.8 + кросс-версионность r50-флейвора

**Дата:** 2026-11-12 · **База:** v0.3.8.1 (коммит `ca14b13`, ветка mcp-research) · **Стенд:** VM Hyper-V «VMRobur» (8 ГБ RAM) + host dev Bin (Robur.exe 16.0.62.12)

## 1. Задача

Rail-вариант BLOCKED лицензией на текущую версию. Валидация моста на **старой Rail** (16.0.50.8, VM)
по 5-шаговому плану: версия → grep API → quick load test → A1/E2E-пробы → kill-safe + Dispose →
классификация (PARTIAL_RUNTIME / VERSION_INCOMPATIBLE / BLOCKED) и INSTALL.md «Проверено на версиях».

## 2. Корневая причина первого провала: strong-name binding по версии платформы

Симптом пользователя: **«Ошибка broadcast - bridge_start не найден»** при старте Rail с
production-DLL v0.3.8.1.

Цепь разбора:
1. `RoburMcpBridge.dll` не в списке модулей процесса RbRail (modules-enum через PS Direct), registry
   пуст, bridge.log — ни одной записи от Rail. Стаб `roburmcpbridge.16.0.50.8.json` в кэше
   `assemblies\` отсутствует при 75 стабах нативных плагинов.
2. Эксперимент с 4 диагностическими манифестами (BOM/no-BOM × минимальный/полный + BOM-копия
   оригинала, ключи rbtest1–4) на одной DLL: **ни один не принят** — содержание манифеста не при чём.
3. Ошибка «broadcast - bridge_start не найден» от пользователя доказала: **манифест парсится и
   `broadcasts` срабатывают**, но команды нет → сборка не загружается.
4. Reflection: DLL просит `Topomatic.ApplicationPlatform/Topomatic.FoundationClasses` **16.0.62.12**
   (PublicKeyToken e252492115b01327). VM Rail несёт платформу **16.0.50.8**, её `RbRail.exe.config`
   редиректит `oldVersion="16.0.0.0-16.0.50.8"` — запрос 16.0.62.12 **выше диапазона** →
   молчаливый FileLoadException. На edu (16.0.62.12, точное совпадение) проблем нет.

Попутные находки: кэш `assemblies\*.json` — это **кэши функций** (`{"functions": [...]}`) на сборку;
при живом кэше платформа не пересканирует манифесты (новый `.plugin` невидим — правило чистки в
INSTALL.md); BOM/кодировка/`menubars` манифеста ни при чём (noBOM+кириллица у natives работает).

## 3. Фикс: Rail-флейвор r50

`RoburMcpBridge.r50.csproj` — те же исходники, ссылки на `Development\Out\Bin_16_50\`
(платформа 16.0.50.7), `AssemblyName=RoburMcpBridge`, выход `obj\v0381r50\`. Продакшн-сборка
edu не затронута. **Сборка 0 ошибок 0 предупреждений** — все API моста существуют в 16.0.50.7
(`ApplicationHost.Current`, `IMainForm.IsHandleCreated`/`ISynchronizeInvoke.BeginInvoke`,
`GetTasks("functions")`, `FileManager.HasDrive`, `GetAvailableModelTypes`/`InstalledTemplatePath`).
Reflection подтвердила: REF = 16.0.50.7 у обеих сборок.

Запрошенная 16.0.50.7 лежит **внутри** oldVersion-диапазонов обоих вариантов:
Rail `16.0.0.0-16.0.50.8 → 16.0.50.8` (вниз), edu `16.0.0.0-16.0.62.29 → 16.0.62.12` (вверх).

## 4. Шаги валидации на Rail 16.0.50.8 (VM, разделение труда: пользователь запускает/закрывает Rail в консоли VM, замеры через PS Direct)

| Шаг | Результат |
|---|---|
| 0. Версия | `RbRail.exe` = **16.0.50.8** (единственный exe в Rail-каталоге VM), платформа `Topomatic.ApplicationPlatform` = 16.0.50.8; раскладка плоская (89 `.plugin` в корне) |
| 1. grep API | список version-sensitive API (Module.cs, UiDispatcher.cs, BridgeServer.cs) — закрыт компиляцией против 16.0.50.7 |
| 2. Quick load | после чистки кэша: `module initialized` → bootstrap → **pipe за ~1,05 с**; стаб `RoburMcpBridge.16.0.50.8.json` создан платформой и удалён DeleteLoop (WARN→retry→removed); registry: `bridgeVersion 0.3.8, product "Robur rail"`; broadcast-ошибка исчезла |
| 3. A1 pipe | **PASSED** (дважды: после первого запуска и после kill-safe рестарта) |
| 4. rail_probe | **PASSED**: list_commands **2444/2444** truncated=False source=registry (меньше edu 3573 — меньше модулей у Rail-варианта, не сбой); `updategui` → COMPLETED (UiDispatcher работает); `bridge_env` → ok (modelTypes=0/templates=0 — отличие набора варианта); классификатор: `select_smdx_value` без args → **PLUGIN_EXECUTION_FAILED** (обёртка «Plugin executing exception:» та же на старой платформе); NOT_ALLOWED; INVALID_ARGS; FRAME_TOO_LARGE |
| 5. Kill-safe | kill -9 → ghost `4736.json` остался → ручной перезапуск → CleanupDeadEntries удалил ghost, новый pid 5376, A1+probe PASSED. WM_CLOSE (крестик) → `ModulePluginHost.Dispose → BridgeServer.Stop` + `ProcessExit` в bridge.log, **instances пусто** (unpublish), кэш моста удалён |

## 5. Кросс-версионный тест: r50-DLL на новой платформе (dev Robur.exe 16.0.62.12, host Development\Out\Bin)

r50-DLL подложена в dev Bin (production-DLL byte-identical с `obj/v0381` — восстановление тривиально).
Запуск dev Robur 16.0.62.12: init → pipe, registry `Robur edu`, **A1 PASSED + rail_probe PASSED,
list_commands 3573/3573 truncated=False** — редирект вверх `16.0.50.7 → 16.0.62.12` работает.

**Вывод: один r50-DLL покрывает обе платформы** (вниз по редиректу Rail, вверх по редиректу edu).
Production-статус остаётся за v0.3.8.1 (bind 16.0.62.12); замена production на r50 — отдельное
решение (байты DLL различаются метаданными ссылок).

## 6. Классификация

**PARTIAL_RUNTIME** — и фактически сильнее: транспорт, протокол (Б8/Б9/FRAME_TOO_LARGE),
dispatcher (`updategui` COMPLETED), ApplicationHost API (`bridge_env`), классификатор обёртки,
allowlist, жизненный цикл (init/kill-safe/Dispose/unpublish/DeleteLoop) — всё PASSED на 16.0.50.8.
NOT_VERIFIED на Rail: `bridge_project_open/create` (CreateProject/Form2-квирки), полный E2E,
async create. Production-ready-claim v0.3.8.1 для edu не меняется.

## 7. Обновлённые документы

* INSTALL.md: раздел «Флейвор сборки под другую платформу» + «Проверено на версиях Robur»
  (замена «BLOCKED»), правило пересоздания кэша функций при деплое на новый вариант
  (штатный clearcache; wipe — только одноразовые стенды).
* LIFECYCLE_TESTS.md: LC8 (Rail lifecycle) PASSED, LC9 (кросс-версия) PASSED + контекст-примечание.
* TRANSPORT_TESTS.md, TESTS.md: секции кросс-версионного подтверждения (новых ID не требуется).
* tests/rail_probe.py — новая самодостаточная проба (ctypes, ASCII-вывод, пригодна для VM cp1252).

## 8. Правила, зафиксированные кампанией

1. DLL моста bind'ится к версии платформы сборки; целевой вариант должен покрывать её
   `oldVersion`-диапазоном. Сборка против 16.0.50.7 — рабочий знаменатель для 16.0.50.x–16.0.62.x.
2. При живом кэше `assemblies\*.json` платформа не пересканирует манифесты. Нюанс безопасности
   развёртывания: полный wipe `*.json` стирает кэши функций 75–115 нативных плагинов — допустим
   **только на одноразовых стендах** (в кампании отчёта — disposable VM); на пользовательских
   машинах чужие кэши не удалять (правило INSTALL.md). Для DLL-обновления (манифест уже известен)
   достаточно удаления `RoburMcpBridge*.json`; для первичного деплоя **нового** манифеста нужен
   штатный `clearcache` платформы — удаление только своего стаба перескан не запускает, пока у
   плагина нет собственного стаба (наблюдение 21:03: 75 чужих стабов живы → наш манифест не
   обработан вовсе).
3. Манифест не менять «против старой платформы»: schema (assemblies/broadcasts/actions/menubars)
   одинакова на 16.0.50.8 и 16.0.62.12; BOM/кодировка нерелевантны.
4. Ошибка «broadcast: <cmd> не найден» при старте варианта = сборка плагина не загрузилась
   (binding/зависимости), манифест валиден — диагностировать modules-enum процесса.

```
Итог: Rail 16.0.50.8 = PARTIAL_RUNTIME (все базовые PASSED, project-команды NOT_VERIFIED)
Кросс-версия r50 = edu 16.0.62.12 PASSED (полный список 3573 UID)
v0.3.8.1 production-ready для edu — в силе
```

## 9. Дополнение (тот же вечер): Linux-прогон W1–W3

`test_transport_w12.py` — **2/2 PASSED** в WSL2 Ubuntu (Python 3.14.4, pytest 9.0.2; pywin32
отсутствует — сработали кроссплатформенные стабы `_install_win32_stubs()` из ТЗ_038.1 §1.1):
`test_write_cancel_io_timeout_raises_pipe_write_partial`,
`test_read_cancel_io_timeout_raises_pipe_read_timeout`. Измерение «Linux/CI NOT_RUN»
(отчёт 26.1) закрыто live — последняя непокрытая размерность тестов транспорта снята.
TRANSPORT_TESTS.md дополнен.
