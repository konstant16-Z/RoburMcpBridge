# Отчёт 36 — v0.4.4-fix: закрытие расхождений аудита 35

**Файл:** `reports/36_BRIDGE_V044FIX_AUDIT_35.md`
**Дата:** 2026-11-17
**ТЗ:** аудит отчёта 35 (сессия 2026-11-17) → v0.4.4-fix (этот отчёт)
**Машина:** Windows 11, Robur edu 16.0.62.12, .NET SDK 8.0.428
**Коммит кода v0.4.4-fix:** `59c75e1` (28 файлов, +2324/-418); коммит отчёта 36 — см. §9.

> Примечание к черновику аудита: часть `NOT_CONFIRMED` черновика («close_quietly
> отсутствует», «остаточный SMELL в H-2/H-4», «CHANGELOG-запись отсутствует») сделана по
> устаревшему срезу кода. По факту коммита `59c75e1` эти утверждения не подтвердились —
> доказательства в §2 (git grep по коммиту). Единственное подтвердившееся — гонка
> `Start()`/`ProcessExit` не была описана в INSTALL.md; документирована в этом фиксе (§8.4).

---

## 1. Контекст

Аудит отчёта 35 выявил 14 расхождений между заявленным закрытием ТЗ_044 и фактическим
кодом/тестами: 3 CRITICAL (`savedModels` не писался в `entry`, `BelongsToDirDirect`
считал папку собственным ребёнком, ветка `IDictionary` обходила глобальный бюджет
санитайзера), 4 WARNING (фиктивный кейс job_status, тест `FakeBridge` вместо `server.py`,
SKIP-механика пробы, расхождение счётчиков), 3 SMELL (reserved до первой точки, гонка
`Stop()`, провал `ResolveTemplate` к cwd) и 4 замечания к тестам (T-A3..T-A5 + контракт
пробы). Суть: отчёт 35 объявлял закрытие досрочно, unit-тесты проверяли механику, а не
контракт ответа. `v0.4.4-fix` устраняет баги кода, усиливает unit-тесты и живую пробу,
актуализирует реестры. Код закоммичен `59c75e1`; настоящий отчёт — фиксация статусов.

---

## 2. Таблица «Аудит 35 → что сделано»

| # | Severity | Находка | Статус в v0.4.4-fix | Evidence |
|---|---|---|---|---|
| C1 | CRITICAL | `savedModels` не пишется в `entry` (`Module.CloseProjectsCore`) — поле обещано PROTOCOL, отсутствовало в основном пути | **FIXED** | `Code inspection (bridge)` (`Module.cs:873` — `entry["savedModels"] = savedModels;` сразу после `hadChanges`, до всех веток continue) + `Automated test (C# unit)` (`Program.cs:664` — `projects[0].ContainsKey("savedModels")`) + `Live (probe)` (`close: уборка — closed=1, total=1`, `all("savedModels" in p for p in projects)` — каждый прогон) |
| C2 | CRITICAL | `BelongsToDirDirect`: папка с хвостовым `/` считается ребёнком самой себе (rest пуст после TrimEnd) | **FIXED** | `Code inspection (bridge)` (`ProjectArgs.cs:582` — `if (rest.Length == 0) return false;`) + `Automated test (C# unit)` (`Program.cs:794` — «папка не ребёнок самой себе»); live: `H-1: имя 2-го уровня в корне — existing=false` (фильтрация глубины — родственная механика) |
| C3 | CRITICAL | `SanitizeObjectRecursive`/`IDictionary` обходит `state.Count`/`state.Bytes`, байты ключа не входят в бюджет | **FIXED** (покрытие разделено: `state.Count` — unit; `keyStr`/`state.Bytes` — только Code inspection, unit — v0.4.5 §8.5) | `Code inspection (bridge)` (`BridgeServer.cs:1743` — `state.Bytes += GetByteCount(keyStr)`; проверка `count/state.Count/state.Bytes` ДО каждой записи) + `Automated test (C# unit)` (`Program.cs:1005` — N17: `Max+1 -> Max-1` записей — покрывает ТОЛЬКО `state.Count`; байтовый бюджет ключей unit-тестом не покрыт) |
| W4 | WARNING | `Test_V044_JobStatus_SerializationFailure` кейс 3 — валидные строки, `catch` не покрыт; кейс 2 не проверял `req-2` | **FIXED** | `Automated test (C# unit)` (`Program.cs:749` — `ErrorMessage = new string('x', MaxMessageBytes + 10)` → реальное исключение сериализации; проверка `RESULT_SERIALIZATION_FAILED` + `FAILED` + `req-3`; кейс 2 — `+ req-2`) |
| W5 | WARNING | `test_fake_bridge_envelope_only_wraps_sync_execute` тестирует `FakeBridge`, а не `server.py` | **DOCUMENTED** | `Automated test (pytest)` (тест оставлен — валиден как спека конверта) + `Code inspection` (`TESTS.md` M62: явная пометка — конверт в проде строит `BridgeServer`, проверяется live/e2e) |
| W6 | WARNING | `create_negative`: SKIP/таймаут-механика, перехват любого `BridgeRejected`, нет `BridgeOutcomeUnknown` | **FIXED** | `Code inspection (client)` (`project_struct_probe.py:73-83` — `rethrow_timeout=True` в `create_negative`, `except BridgeOutcomeUnknown`) + `Live (probe)` (негативные create — fast-reject, зависание = честный crash) |
| W7 | WARNING | Счётчики в `TESTS.md` не сходились с фактом; дубликат «одиночная 40K» | **FIXED** | `Code inspection` (`TESTS.md` M59 = `97/97`; M39 — регрессия v0.4.2, M53 — скоуп `10×40K`+суррогат; M50 — фактические 4 кейса) + `Automated test (C# unit)` (итог `97/97`) |
| S8 | SMELL | `SanitizeItemName`: reserved через `GetFileNameWithoutExtension` — `CON.tar.gz` проходил | **FIXED** | `Code inspection (bridge)` (`ProjectArgs.cs:277` — `baseName` до первой точки) + `Automated test (C# unit)` (`Program.cs:777-778` — `CON.tar.gz`, `COM1.a.b` → err) |
| S9 | SMELL | `ServerLoopAsync` vs `Stop()`: публикация реестра/`_activePipe` после отмены | **FIXED** (unit-теста гонки нет) | `Code inspection (bridge)` (`BridgeServer.cs:237` — под `lock (Sync)` перед `_activePipe = pipe`: `Dispose()+break`; `BridgeServer.cs:263` — перед `RegistryManager.PublishEntry()` в burst-цикле) |
| S10 | SMELL | `ResolveTemplate`: относительный путь без `.zip` и провал к `cwd` | **FIXED** (unit на бесрасширенный путь — v0.4.5) | `Code inspection (bridge)` (`ProjectArgs.cs:342-358` — `fromFolderZip` + явный `return null` в конце folder-ветки) + `Automated test (C# unit)` (существующие 4 кейса traversal не сломаны) |
| T-A3 | WARNING | `NoDoubleAdd`: `mp.Modified` бросал NRE (глотался → `hadChanges=false`), ветка `Save()` не тестировалась | **FIXED** | `Automated test (C# unit)` (`Program.cs:638-664` — root-поле ищется рефлексией ПО ТИПУ `IProjectModel`, `Modified=true` → ветка `Save()` отработала, `savedModels` в ответе) |
| T-A4 | WARNING | `Test_M2_BelongsToDirDirect_TrimEnd` не проверял `folder == baseDir` | **FIXED** | `Automated test (C# unit)` (`Program.cs:794`) |
| T-A5 | SMELL | `Test_V044_SanitizeItemName` не проверял многоточечные reserved | **FIXED** | `Automated test (C# unit)` (`Program.cs:777-778`) |
| LD1 | Live | «Лишние диалоги» пробы: грязный предыдущий проект при create → SaveRequest-диалог при авто-закрытии — это ВТОРОЙ механизм Form2-зависания (первый — окно ленты — остаётся интермиттентом, PROTOCOL «Механизм 1») | **FIXED** (устранён механизм 2) | `Code inspection (client)` (`project_struct_probe.py:105` — `close_quietly()`, вызовы перед create#1/#2/#3 — строки 118/323/380; git grep по `59c75e1` подтверждает) + `Live (probe)` — чистый прогон **53/53 без единого SKIP** (create 8.7/**6.7**/**10.0** с против 97 с/таймаут), повторный прогон в том же сеансе — тоже **53/53** (до фикса второй прогон гарантированно ловил диалог) |

Черновик аудита: строки «close_quietly отсутствует», «остаточный SMELL в H-2/H-4»,
«CHANGELOG-запись отсутствует» — по коммиту `59c75e1` **не подтвердились** (git grep:
`close_quietly` — определение + 3 вызова; `if exc.code != "COMMAND_TIMEOUT"` в обоих
блоках — строки 331/387; `CHANGELOG.md:161` — «Патч v0.4.4-fix»).

---

## 3. Реализация по файлам

- **`Module.cs`** — `CloseProjectsCore`: `entry["savedModels"] = savedModels;` (строка 873,
  после `entry["hadChanges"]`, до всех веток continue — поле есть в КАЖДОЙ записи).
- **`ProjectArgs.cs`**:
  - `BelongsToDirDirect`: `if (rest.Length == 0) return false;` (строка 582).
  - `SanitizeItemName`: `baseName` до первой точки (строка 277).
  - `ResolveTemplate`: folder-ветка — `fromFolderZip` (строка 342) + явный `return null`
    в конце ветки (провал к cwd исключён).
- **`BridgeServer.cs`**:
  - `SanitizeObjectRecursive`/`IDictionary`: бюджет `count/state.Count/state.Bytes` до
    каждой записи, `state.Bytes += GetByteCount(keyStr)` (строка 1743).
  - `ServerLoopAsync`: `token.IsCancellationRequested` под `lock (Sync)` перед
    `_activePipe = pipe` (строка 237 — `Dispose()+break`) и перед `PublishEntry()`
    (строка 263).
- **`tests/csharp/projecttools/Program.cs`**:
  - T-A1 (`Program.cs:749`): кейс 3 — длинный `ErrorMessage` (`MaxMessageBytes + 10`,
    реальное исключение сериализации) → `RESULT_SERIALIZATION_FAILED` + `FAILED` + `req-3`;
    кейс 2 — `+ req-2`.
  - T-A3 (`Program.cs:638-664`): root-модель фейка — рефлексией по ТИПУ `IProjectModel`
    (не по имени), `Modified=true` → ветка `Save()` покрыта; проверка
    `projects[0].ContainsKey("savedModels")`.
  - T-A4 (`Program.cs:794`), T-A5 (`Program.cs:777-778`).
  - N17 (`Program.cs:1005`): ожидание `Max-1` (глобальный бюджет включает сам словарь).
- **`tests/python/project_struct_probe.py`**:
  - T-A7 (`:73-83`): `expected_code(..., rethrow_timeout=...)` + `BridgeOutcomeUnknown`.
  - `close_quietly()` (`:105`) перед create#1/#2/#3 (`:118/:323/:380`) + финальный
    `bridge_project_close` с проверкой `closed>=1`, `savedModels` в записях и
    `opened=false`.
  - SMELL-fix: в блоках H-2 v0.4.2 (`:331`) и H-4 road:<ts> (`:387`) любой
    `BridgeRejected`, кроме `COMMAND_TIMEOUT`, — честный FAIL через `check()`;
    `COMMAND_TIMEOUT` без артефактов — честный SKIP.

---

## 4. Verification (прогоны 2026-11-17, финальные)

| Проверка | Команда / источник | Результат | Evidence |
|---|---|---|---|
| Сборка моста | `dotnet build RoburMcpBridge.csproj -c Debug` | **0 ошибок / 0 предупреждений** (код); копирование в `Out\Bin` блокировано запущенным Robur (MSB3026, файл занят pid 29748 — не ошибка компиляции); 0/0 дополнительно доказано контрольной сборкой в отдельный каталог (`-o <tmp>`). **Хронология:** pid 29748 был запущен ИЗ `Out\Bin` ПОСЛЕ деплоя DLL коммита `59c75e1` (сборки фикса выполнялись до его старта) — live-прогоны на 29748 велись на DLL фикса; контрольная `-o <tmp>` сборка снимала лог 0/0 без копирования | `Automated` (свежий лог) |
| Сборка тестов | `dotnet build ProjectToolsTests.csproj -c Debug` | 0/0 | `Automated` (свежий лог) |
| Баннеры | `scripts/check_banners.py --quiet` | OK | `Automated` |
| C# unit | `ProjectToolsTests.exe` | **97/97 PASSED**, exit 0 | `Automated test (C# unit)` (свежий прогон) |
| pytest | `python -m pytest test_transport_w12.py test_bridge_client.py test_server.py -q` | **69 passed** | `Automated test (pytest)` (свежий прогон) |
| Live struct | `python tests/python/project_struct_probe.py` | **53/53 PASSED** (чистый сеанс, pid 29748) и **53/53** повторно в том же сеансе (2-й прогон — раньше гарантированно Form2) | `Live (probe)` |
| Live-подтверждение C1 | `close: уборка — closed=1, total=1`; `all("savedModels" in p for p in projects)`; `opened=false` после | PASSED — каждый прогон | `Live (probe)` |
| Live-подтверждение C2 (родственная механика) | `H-1: имя 2-го уровня в корне — existing=false` | PASSED; self-match папки — unit T-A4 | `Live (probe)` + `Automated test (C# unit)` |
| Подтверждение C3 | `Test_H4_Sanitize_DictionaryOffByOne` — `Max+1 -> Max-1` | PASSED — покрывает `state.Count`; `keyStr`/`state.Bytes` — `Code inspection (bridge)` (unit — v0.4.5 §8.5) | `Automated test (C# unit)` + `Code inspection (bridge)` |
| Form2 | оба финальных прогона | механизм 2 (SaveRequest грязного предыдущего) не воспроизвёлся (все create ok, 6.7–10 с); механизм 1 (окно ленты) — интермиттент, сохраняется | `Live (probe)` |

---

## 5. Находка live-прогона: «5 сообщений о сохранении» — устранена

- **Причина:** проба после своего `save`-шага продолжала создавать узлы (Глубина-1..3,
  dwg-пары) и новые проекты, оставляя ГРЯЗНЫЙ проект открытым; авто-закрытие грязного
  предыдущего при следующем `CreateProject` показывает SaveRequest-диалог (модальный —
  держит UI-поток) — это и есть механизм «Form2-зависания» create; при закрытии
  приложения каждый грязный проект давал диалог (наблюдение: 5 сообщений).
- **Фикс:** `close_quietly()` (bridge_project_close, save-by-default) перед каждым
  create + финальная уборка в конце пробы.
- **Эффект:** create 6.7–10 с (было 97 с/таймаут), два подряд прогона 53/53 без SKIP,
  проектные диалоги при закрытии Robur отсутствуют. Устранён ВТОРОЙ механизм
  Form2-зависания (SaveRequest грязного предыдущего при авто-закрытии); ПЕРВЫЙ механизм
  (окно ленты, PROTOCOL «Механизм 1») — отдельный интермиттент хоста, два успешных
  прогона подряд его не опровергают. Диалог сохранения РАСКЛАДКИ edu (после активаций
  окон пробой) — ещё один штатный механизм хоста, вне моста.
- Evidence: `Live (probe)` — `close: уборка — closed=1, total=1`, `opened=false`.

---

## 6. NOT_COVERED (осознанно, без изменений)

| ID / область | Почему не покрыто | Что нужно для закрытия |
|---|---|---|
| M-12 (orphan-cleanup) | Окно сбоя недостижимо: `INVALID_ARGS` отсекается до `mkitem`, лицензия даёт null | Инъекция сбоя в хост (мок/стенд с отладкой) |
| M-37 (CanUndo) | `IrreversibleCommand` хоста; `TransactionManager.CanUndo` не замерялся | Отдельная live-проба замера до/после |
| M-31 (UI_BUSY-гонка) | `ActionIsExecuting` при `BeginUpdate` не воспроизводится из скрипта | Стресс-проба параллельного UI-Undo + pipe |
| M-35 / H-пред (реестр) | Отказ записи `instances\` на живом Robur не моделировался | Live-тест с read-only ACL на каталог |
| M-49 live (CreateDirectory) | Сбой ФС не моделировался на живом стенде | Live-тест с запретом записи в целевой каталог |
| mkitem (внутренности хоста) | Поведение хоста при исключении после частичного создания узла не подтверждено | Инспекция целевой версии хоста / инъекция |
| ProjectModel.GetChilds | Ленивая инициализация — внешнее поведение платформы, обойдено `GetModelIds()` | Не требуется (обход зафиксирован) |
| Rail project_* | На Rail 16.0.50.8 прогонялись только базовые команды | Прогон struct-пробы на стенде Rail 16.0.50.x |

---

## 7. Уроки

1. **Отчёт 35 завышал статус.** `Test_V044_ProjectClose_NoDoubleAdd` не проверял
   `projects[i]["savedModels"]` — пропуск C1 был невидим; кейс 3 job_status проверял
   `Contains("FAILED")` на УСПЕШНОМ ответе — `catch` не покрыт; M62 заявлял покрытие
   `server.py` тестом, который проверял `FakeBridge`.
2. **Unit должен проверять контракт, а не механику:** для каждого поля ответа —
   `ContainsKey` + значение; для error-веток — реальное попадание в `catch`; для
   `IDictionary` — накопление бюджета (длинные ключи), не одиночная строка.
3. **Рефлексия по имени поля хрупка** (`iprojectModel_0` может уйти при обфускации/смене
   версии) — искать по типу (`IProjectModel`).
4. **Form2 — два разных механизма, не один «интермиттент»:** механизм 2 — SaveRequest-диалог
   авто-закрытия ГРЯЗНОГО предыдущего проекта при `CreateProject` — устраним на нашей
   стороне (`close_quietly()` перед create — фикс и для пробы, и рекомендация для агентов,
   PROTOCOL «Механизм 2»); механизм 1 (окно ленты) — интермиттент хоста, остаётся
   (PROTOCOL «Механизм 1»), два зелёных прогона его не опровергают.
5. **Live-проба обязана убирать за собой** — иначе следующий прогон стартует на грязном
   ProjectList и «воспроизводит» чужие баги.

---

## 8. Что не вошло — v0.4.5 / отдельные задачи

| # | Пункт | Файл | Категория |
|---|---|---|---|
| 1 | `_parse`: строгая проверка `protocolVersion` (отклонять `bool`) | `bridge_client.py` | Сделать в v0.4.5 |
| 2 | `ErrorTypeForCode`: `+INVALID_ARGS`, `+BRIDGE_UNAVAILABLE` | `BridgeServer.cs` | Сделать в v0.4.5 |
| 3 | `Process.GetCurrentProcess()` в `using` (PublishEntry) | `RegistryManager.cs` | Сделать в v0.4.5 |
| 4 | Гонка `Start()`/`ProcessExit` — частично закрыта fix #5 (token-проверки), полная синхронизация не нужна пока | `BridgeServer.cs` | **Won't fix → документировано** (INSTALL.md «Известное ограничение», добавлено в этом фиксе; до этого — единственное подтвердившееся NOT_CONFIRMED черновика) |
| 5 | Unit-тест байтового бюджета `IDictionary` (длинные ключи) | `Program.cs` | Сделать в v0.4.5 |
| 6 | Ротация `bridge.log` | `BridgeLog.cs` | Отдельная задача |
| 7 | DST fall-back в проверке PID reuse (L-1) | `RegistryManager.cs`, `bridge_client.py` | Won't fix, документировано (INSTALL.md/PROTOCOL.md) |

---

## 9. Артефакты

- **Код и тесты (коммит `59c75e1`):** `Module.cs`, `ProjectArgs.cs`, `BridgeServer.cs`,
  `BridgeLog.cs`, `BridgeConfig.cs` + баннеры 12 .cs, `robur_mcp/bridge_client.py`,
  `robur_mcp/server.py`, `test_server.py`, `test_bridge_client.py`,
  `test_transport_w12.py`, `tests/csharp/projecttools/Program.cs`,
  `ProjectToolsTests.csproj`, `tests/python/project_struct_probe.py`.
- **Реестры/доки (коммит `59c75e1` + этот отчёт):** `TESTS.md` (M2/M39/M46/M50/M53/M59/M62,
  +M51–M63), `PROTOCOL.md` (v0.4.4, Механизм 2, L-7/L-15/L-18/L-19/M-1),
  `INSTALL.md` (v0.4.4, L-1 DST, **+ гонка Start/ProcessExit — в этом фиксе**),
  `TRANSPORT_TESTS.md` (W1–W7), `TEST_RESULTS.md` (L-14), `CHANGELOG.md` (запись
  «Патч v0.4.4-fix», строка 161 — ссылка на настоящий отчёт 36 добавлена).
- **Коммиты:** `59c75e1` — код v0.4.4-fix; `<hash>` — отчёт 36 + INSTALL.md (§8.4).

---

## 10. Вердикт

v0.4.4-fix — PASSED по DoD §8: build 0/0 (0/0 копирование блокировано работающим Robur —
доказано сборкой в отдельный каталог), C# 97/97, pytest 69, live 53/53 (дважды, включая
повторный прогон в том же сеансе). Все CRITICAL/WARNING аудита 35 закрыты или
задокументированы; NOT_CONFIRMED черновика по коммиту `59c75e1` не подтвердились
(кроме пункта INSTALL.md — документирован). NOT_COVERED — осознанные (8 пунктов, §6).
v0.4.5 — три Low + unit байтового бюджета IDictionary, не блокируют.
