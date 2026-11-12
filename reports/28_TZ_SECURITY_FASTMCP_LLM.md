# Отчёт 28 — ТЗ: безопасность, производительность и FastMCP-шлюз для LLM

**Дата:** 2026-11-13
**ТЗ:** «На устранение уязвимостей, оптимизацию производительности и интеграцию модулей
Топоматик Robur с Python MCP SDK 2.0» (P0/P1/P2, DoD из §6)
**Коммиты** (ветка `mcp-research`, до пуша):

| Коммит | Фаза | Объём |
|---|---|---|
| `e968ef0` | P0 — безопасность и стабильность | 24 файла, +700/−190 |
| `af86e4e` | P2 — производительность и рефакторинг | 3 файла, +209/−58 |
| `220118e` | P1 — слои графики, `$defs/$ref`, FastMCP-шлюз | 7 файлов, +1070 |

Итого: 34 файла, +1979/−248. Плюс `c487904` (переименование
`NewPluginSystem/RailModelExporter/` → `PythonHost/`, подготовительный).

---

## 1. P0 — безопасность и стабильность (`e968ef0`)

### 1.1. Path Traversal / Arbitrary File Overwrite (ТЗ 1.1) — CRITICAL

Подтверждено разведкой: `_handle_cadastre_xml` клал **имена из данных SFCX**
(`ProxyProviders → Name`, читает `surfaceio_cadastre.py:59-62`) в
`os.path.join` + `shutil.copyfile` без санитизации; `_resolve_export_folder`
заменяла `\` и `/`, но не `..` — `model_name == ".."` уезжал на уровень выше.

**Новое:** `NewPluginSystem/plugins/_shared/rmepy_path_guard.py` — нарочно БЕЗ
System/pythonnet (офлайн-тестируемый):

- `SecurityError` — текст уже содержит префикс «SecurityError:»;
- `HeadlessAmbiguity` — несколько кандидатов в headless (ТЗ 3.2);
- `export_base()` — база рабочей зоны: env `ROBUR_EXPORT_BASE`, иначе
  `export_rail` рядом с Robur;
- `ensure_inside_base(path, base)` — realpath (раскрывает симлинки и `..`) +
  `os.path.commonpath` с `normcase` (регистр букв/диска на Windows не решает);
  равенство базе допустимо; ValueError commonpath (разные диски) = вне базы;
- `safe_subpath(target_dir, name, sanitize)` — basename → sanitize →
  контейнмент; возвращает `(dest, None)` | `(None, причина)`.

`rmepy_cmd.py` реэкспортирует имена (половина плагинов импортирует оттуда).

**Применение:**

| Место | Что изменено |
|---|---|
| `surfaceio_commands._handle_cadastre_xml` | новое `_safe_cadastre_dest` (basename → `make_valid_name` → контейнмент); отклонённая выписка идёт в `missing` с «SecurityError:…», копирование не выполняется; **source тоже строится от basename** — имя с traversal-паттерном указывало бы на произвольный файл машины (примитив чтения) |
| `rmepy_cmd._resolve_export_folder` | контейнмент итогового пути относительно `folder`, нарушение → `SecurityError` (перехватывается в `open_export` и отдаётся текстом ошибки) |
| `rmepy_cmd.open_export` | в headless аргумент-папка обязан лежать в `export_base()` |
| `rmepy_cmd.resolve_import_folder` | то же для папки импорта |

**Решение по сфере:** жёсткая база — только в headless (`ROBUR_TOOLBRIDGE=1`);
интерактивный выбор папки пользователем не ограничен (согласовано: иначе
сломались бы интерактивные экспорты поверхностей). Имена санитизируются всегда.

### 1.2. Гарантия снятия блокировки cad_view (ТЗ 1.2) — CRITICAL

Разведка: `unlock_and_invalidate(context)` стоял в конце `execute` БЕЗ
try/finally в **10 импорт-плагинах**; на путях ошибок (папка, ось, load_plan,
непустой план, ошибка import_plan) и при любом необработанном исключении
разблокировка не выполнялась. `cad_view.Lock()` сами плагины не зовут — экран
запирает хост Robur, отпираем мы.

**Правка:** во всех 10 (`rail_import_plan/_constructions/_drain/_extra/_full/
_model/_props/_sections/_transitions/_virage`) тело `execute` переименовано в
`_execute`, добавлена обёртка:

```python
def execute(context, arguments):
    try:
        return _execute(context, arguments)
    finally:
        unlock_and_invalidate(context)
```

`unlock_and_invalidate` идемпотентен (внутри try/except pass) — вызов на путях
без блокировки безопасен. Механическая замена скриптом с `ast.parse`-контролем
каждого файла (по правилу PORTING «проверяй результат по файлу»).

### 1.3. print() → _log (ТЗ 1.3)

Разведка: **148 вызовов print в 17 plugin.py** + 7 в `rmepy_cmd`, 1 в
`rmepy_railjson`, 1 в `rmepy_reflect`. Вывод print попадает в буфер хоста
(`PythonRuntime._RmepyWriter` → PluginLog), но не в `_diagnostics.log`, и при
сбое перехвата stdout теряется. `_log` пишет `_diagnostics.log` рядом с
`sys.executable` и полностью устойчив к `sys.stdout is None`.

**Правка:** AST-управляемая замена (по позициям Call-узлов, одноаргументные —
все 148; многоаргументных не нашлось) + вставка `from _shared.rmepy_cmd import
_log` там, где нет. В `rmepy_reflect` — **ленивый импорт внутри функции**:
rmepy_cmd сам тянет reflect через rmepy_common, импорт уровня файла дал бы
цикл. `plugins/test/plugin.py` не тронут (проба).

### 1.4. Несколько моделей в headless (ТЗ 3.2)

Было: `probe_export` при `len(found) > 1` печатал и возвращал `None` →
`resolve_import_folder` отдавал «В папке нет файла, который нужен импорту» —
дезинформация. Стало: в headless бросается `HeadlessAmbiguity`, перехватывается
в `resolve_import_folder`, вызывающему уходит

> `interaction_required: найдено несколько моделей (a.railx, b.railx). Уточните подпапку в arguments.`

Вне headless поведение прежнее (диалог, выбор человеком).

### 1.5. Попутно (ТЗ 4.4, часть): `axis.Plan` → фасад

`rail_import_plan/plugin.py:82` — `plan = read(axis, u"Plan")` + проверка None
(образец — `rail_import_full:99`). `rail_import_model` — в P2.

### Тесты P0

`NewPluginSystem/tests/tz_security_tests.py` — 21 тест, офлайн, с заглушками
System/Topomatic (заглушки ставятся ДО импорта `_shared`; регистрируются все
подмодули `Topomatic.Alg.*`, иначе `from Topomatic.Alg.Rail import …` падает —
MagicMock не пакет): контейнмент (внутри/равно/`..`/сосед/регистр/диск D:),
safe_subpath (нейтрализация traversal через basename, блок `..`, санитайзер),
headless-база (вне базы → SecurityError; внутри — ок; HeadlessAmbiguity →
interaction_required), probe_export (headless raises / интерактив None /
единственный кандидат), unlock-finally (**сбой солвера через мок-объект** —
`Unlock` вызван; error-путь; нет cad_view — безопасно). Подключены в
`run-tests.sh` отдельной секцией.

---

## 2. P2 — производительность и рефакторинг (`af86e4e`)

### 2.1. Однопроходный write_json_atomic (ТЗ 4.1)

Было (`rmepy_railjson.py:1510`): `_to_dotnet(_sorted_keys(_depythonize(...)))`
— обход дерева трижды: in place + **две полные копии** (Python-dict в
`_sorted_keys`, CLR-контейнеры в `_to_dotnet`), «миллионы временных
Dictionary». SortedDictionary на самом деле нигде не строился (порядок давала
сортировка ключей до конверсии).

**Стало:** `_build_clr(value, path, fixed)` — один рекурсивный проход, все
контракты прежней цепочки сохранены (история и обоснования — в его докстринге):

- сортировка ключей по **Python**-дереву до обёртки (чтение из CLR-слота
  возвращает PyObject — сортировать после нельзя; контракт эталона
  SortedDictionary(Ordinal) по всему дереву);
- Python dict → `Dictionary[String,SystemObject](StringComparer.Ordinal)` в
  отсортированном порядке вставки; CLR-словарь → Dictionary в порядке
  конструкции (бывший `_sorted_keys` внутрь CLR-контейнеров не спускался);
- списки → `GenericList[SystemObject]`; примитивы по правилу №1 PORTING:
  bool как есть, `System.Int64(x)` конструктором (Convert даёт PyObject и
  Self referencing loop), `System.Double(x)` (Convert.ToDouble гоняет через
  Single и теряет точность), `String(x)`;
- обёртки PyObject → `ToPython()` с регистрацией в `fixed`.

Отличие от дословной композиции — только оборона редких аварий: CLR-словарь
при ошибке ключа сохраняет остальные (сырое значение вместо отсутствующего
ключа), CLR-список при ошибке возвращается как есть — дальше работает отчёт
`_unserializable_paths`, как раньше. tmp-файл `.tmp-<GUID>` удаляется в
`except` (дополнение к 4.2). `_to_dotnet` сохранён — его импортирует
`rail_dump_variables`.

### 2.2. Кооперативная отмена (ТЗ 4.2)

`check_cancellation()` (`rmepy_common.py:424`, реестр
`Topomatic.ToolBridge.CancellationRegistry`) была определена и имела **0
вызовов**; хост-сторона (`PythonHost/RmepyTools.cs:264-271`) маркер
`operation_cancelled` уже маппила в `OperationCanceledException`.

**Правка:** новый `_cancel_if_requested(model_dir, what, i, count)` в
`rmepy_export.py`; в начале каждой итерации **обоих** циклов `export()`
(transitions и crosssections): при сигнале — удалить `*.tmp-*` под model_dir
рекурсивно, вернуть `operation_cancelled: экспорт прерван (секция N из M)`.
Сводные `transitions.json`/`crosssections.json` при отмене **не пишутся** —
прерванная выгрузка не должна выглядеть завершённой.

### 2.3. collect_for_each со Static (ТЗ 4.3)

Функция была мёртва **намеренно** (докстринг фиксировал расхождение с legacy:
статические `ForEachContour/ForEachNode/ForEachVolume(Predicate<T>, Action<T>)`
не видны при `_BIND = Public|Instance`; в legacy поля forEach* всегда 0).
Рецепт стенда: тип делегата из метаданных напрямую не вызываем
(`RuntimeType object is not callable`), работает `System.Action[elem_t](func)`,
метод зовётся статически с null-предикатом.

**Правка:** instance-путь (1 параметр-делегат) — прежний; статический путь —
новый: `GetMethod(name, Public|Static)` — **локальные флаги** (добавлять Static
в глобальный `_BIND` опасно: его используют поиск индексаторов и методов по
всему слою); делегат `System.Action[elem_t](collect_one)`, запасной путь
`Delegate.CreateDelegate(act_t, …)`; `m.Invoke(None, [None, action])`.
`ForEachRay` не существует — остаётся пустым. **Следствие:** экспортные файлы
секций теперь получат contours/nodes/volumes — намеренное расширение (ТЗ 4.3);
`port_parity` после этого — 0 FAIL (203/203), живая сверка с эталоном — при
следующем экспорте.

### 2.4. axis.Plan → фасад (ТЗ 4.4)

`rail_import_model/plugin.py` — 3 обращения `alignment.Plan` →
`read(alignment, u"Plan")` + проверка None. Дубли `is_bool`/`is_text`/
`_is_convertible_non_string` в `_shared` разведкой НЕ подтверждены (уже
централизованы re-export'ами через `rmepy_common`); реальная проблема —
**устаревшая копия в `Development/Out/Bin/plugins/_shared`** (deploy давно не
гонялся, там старый `is_bool` с дефектом int-ловушки) — устранена
`deploy.sh --no-build` в live-фазе.

---

## 3. P1 — слои, $defs/$ref, FastMCP-шлюз (`220118e`)

### 3.1. `RoburMcpBridge/gateway/robur_normalizer.py` (ТЗ 2.2)

Детерминированная дедупликация JSON, два прохода:

- **Проход 1:** обход дерева, каноническая сериализация поддеревьев
  (`json.dumps(sort_keys=True, separators=(',',':'), ensure_ascii=False)`),
  SHA-256 для узлов канонической длиной ≥ 40 байт, частоты; представитель —
  копия из канонической формы;
- **Проход 2:** частота ≥ 2 → корневой `"$defs": {"def_<sha256[:16]>": …}`
  (отсортирован по имени), замены `{"$ref": "#/$defs/def_<hash>"}`.

Гарантии: детерминизм (два прогона байт-в-байт); **без самоссылок** — значение
def строится заменой только в ДЕТЯХ представителя (иначе def превратился бы в
ссылку на себя); `expand()` восстанавливает дерево (deep-equality) и отвергает
чужие `$ref`/неизвестные имена. Корень-не-словарь пропускается (stats.skipped).

### 3.2. `RoburMcpBridge/gateway/robur_fastmcp_gateway.py` (ТЗ 3.1)

Сервис вне процесса Robur. **SDK:** Python MCP SDK 2.0 (`mcp==2.0.0`); в 2.0
эргономичный класс переименован — `mcp.server.fastmcp.FastMCP` больше не
существует, его преемник `mcp.server.mcpserver.MCPServer` (декоратор
`@server.tool()`, `run(transport="streamable-http")` — те же). Транспорт:
`http://127.0.0.1:8010/mcp` (порт — `--port`).

**Тулзы:**

| Тулза | Что делает |
|---|---|
| `get_rail_model_for_llm(export_dir)` | читает выгрузку `rail_export_json`, снимает тяжёлую графику, собирает `_geometry_metadata`, пишет sidecar, дедуплицирует, возвращает payload |
| `get_cross_section_details(export_dir, station)` | ближайшая секция по `Station` без поднятия всей модели |
| `get_graphics_manifest(export_dir)` | метаданные тяжёлого слоя (файл, JSON-путь, kind, count, bbox) без координат |

**Съём графики (ТЗ 2.1)** — по ФОРМЕ данных, не по именам ключей: список
≥16 элементов из словарей с числовыми `x`/`y` (точки контуров eg/red, узлы,
VisibleBoundaries, вершины CompoundLine); список троек `{a,b,c[,removed]}`
(треугольники TIN); строки-блобы > 64 КБ (base64-ситуация). Снятое → sidecar
`<выгрузка>/.graphics/graphics.bin` (pickle, протокол 4) + `manifest.json` с
полными сведениями. В payload — компактные `_geometry_metadata`
`{ref, kind, count}`; bbox и пути — только в манифест (детальный перечень в
каждом ref стоил бы ~10 КБ на выгрузку из 148 файлов). Ключи sidecar
короткие (`g0001…`); общий префикс rel-путей файлов выносится в
`files_prefix`; дублирующая `items`-сводка `crosssections.json` в payload не
попадает (пофайловые данные уже там; в файле на диске сводка цела).

**Аргументы** — Pydantic v2 (`ExportDirArg`, `SectionStationArg`); пути —
контейнмент относительно базы (`ROBUR_GATEWAY_EXPORT_BASE` / `--export-base`,
по умолчанию `./export_rail`), вне базы — `SecurityError`.

**Тяжёлое вне event loop (DoD ≤15 мс):** первый вариант на `asyncio.to_thread`
НЕ прошёл — p95 = 42 мс: длинные C-вызовы (json.dumps всего payload,
pickle.dump sidecar) держат GIL, цикл стоит. Итог: **ProcessPoolExecutor**
(один воркер, модульные picklable функции-воркеры) → прирост p95 **0.00 мс**
против калибровочной базы (джиттер таймера Windows ~11–26 мс учтён
замером без нагрузки + прогревом пула). Fallback — to_thread, если пул
недоступен.

---

## 4. Верификация

### 4.1. Офлайн-тесты (без Robur)

| Сюита | Тестов | Покрывает |
|---|---|---|
| `NewPluginSystem/tests/tz_security_tests.py` | 21 | контейнмент, санитизация выписок, headless-база, unlock-finally (мок со сбоем солвера), probe_export |
| `RoburMcpBridge/gateway/tests/test_normalizer.py` | 11 | ratio ≥10:1 на калибровке ~560→48 КБ, round-trip, детерминизм, guard'ы expand |
| `RoburMcpBridge/gateway/tests/test_payload_size.py` | 7 | payload ≤50 КБ (148 файлов + поверхность), графики в JSON нет, sidecar round-trip, контейнмент, секция по пикету |
| `RoburMcpBridge/gateway/tests/test_loop_latency.py` | 1 | прирост p95 ≤15 мс (факт 0.00 мс) |
| `NewPluginSystem/tests/py2names.py`, `undefined_names.py`, `shared_imports.py` | — | 654 импорта, Python-2 имена, определённость |

### 4.2. Live-фаза (2026-11-13, Robur закрыт)

| Проверка | Результат |
|---|---|
| `deploy.sh --no-build` | Bin/plugins обновлён (path_guard на месте); полный build не требовался — C# не менялся. Замечание: deploy.sh в Git Bash не находит msbuild («Поставьте mono») — для будущих сборок C# нужен msbuild в PATH |
| **Байт-паритет `_build_clr`** | проба `tz_parity_probe.py` (workspace): pythonnet в системном Python + `Assembly.LoadFrom(Bin/Newtonsoft.Json.dll)` (`clr.AddReferenceToFileAndPath` в pythonnet 3.x выпилен), заглушки Topomatic.*; **реальная выгрузка 57.railx: 49/49 JSON-файлов, 0 расхождений** |
| **Payload на реальных данных** | 57.railx → **28.4 КБ**, 56.railx → 27.4, 51.railx → 28.2 (DoD ≤50 ✓); семантика реальных выгрузок ~32 КБ (цель «527→45» — про крупные модели, механизм подтверждён); графика в sidecar, 8 записей метаданных |
| `port_parity.py` | exit 0, 203/203 функций, 0 FAIL |

---

## 5. Отступления от буквы ТЗ (все — осознанные)

1. **`mcp.server.fastmcp.FastMCP` не существует в SDK 2.0** — использован его
   преемник `MCPServer` (SDK 2.0.0, как требует заголовок ТЗ).
2. **База Export_Rail — только в headless** (согласовано): интерактивные
   экспорты поверхностей не зажаты.
3. **print→_log во всех 17 плагинах**, а не только rail_import_plan —
   критерий DoD про `_diagnostics.log` глобальный (согласовано).
4. **Дубли is_bool/is_text** в `_shared` отсутствовали — пункт 4.4 сведён к
   `axis.Plan`→фасад и обновлению Bin.
5. **`items`-сводка crosssections.json не попадает в payload** — 8 КБ чистого
   дублирования; в файле на диске цела.
6. **to_thread → ProcessPoolExecutor** — GIL делает to_thread бесполезным для
   CPU-bound (измерено), DoD по latency иначе недостижим.

## 6. Что осталось

1. **GUI-прогон** (критерий «Логирование»): запуск Robur + любой плагин
   пользователем — в `_diagnostics.log` не должно быть `AttributeError` (офлайн
   невоспроизводим).
2. **Живой экспорт после collect_for_each**: сверить секции с эталоном
   (contours/nodes/volumes теперь заполняются) и при необходимости обновить
   BASELINE `port_parity`.
3. **Пуш** 3+1 коммитов в `main`/`mcp-research` — по команде.
