# Отчёт 34 — v0.4.3: bridge_project_close (close-all, save-by-default) + модельный уровень сохранения

**Дата:** 2026-11-15
**ТЗ:** запрос пользователя («закрывание без вопросов, по умолчанию — сохранить») + патч по аудиту v0.4.2 (ТЗ v0.4.3-патч)
**Машина:** Windows 11 (без WSL), Robur edu 16.0.62.12 (runtime — `Development/Out/Bin`), .NET SDK 8.0.428
**Evidence-типы:** Code inspection (bridge), Code inspection (client), Live (probe), Decompilation 16.0.62.12, Report 33
**Коммит:** v0.4.1+v0.4.2 — `cc5a97c`; v0.4.3 (close-all + model-walk + мелкие фиксы) — одним коммитом после приёмки.

---

## 0. Контекст

Пользовательская проблема: при закрытии проектов «весело» — Robur показывал диалоги
сохранения (2 запроса), а часть проектов оставалась открытой. Декомпиляция
`ModelProject.SaveRequest` дала точный механизм и два корня:

1. **Проектный уровень.** Диалог показывается только при `project.Modified == true` на
   момент Close (`SaveRequest`: `!Temporary && !Modified` → молча Yes; `Temporary` →
   молча Save; иначе — MessageDlg). Каждый `bridge_project_create`/`open` оставляет
   прежние проекты открытыми → накапливаются.
2. **Модельный уровень.** `Project.Save()` сохраняет только locked-write/local модели
   (декомпиляция `method_3`); произвольные изменённые модели при Close() получают
   SaveRequest-диалог по каждой.

## 1. Реализация

### Module.cs — `bridge_project_close` (close-all)
- **Все открытые проекты**: снимок `host.ProjectList` (закрытие мутирует список —
  итерируем копию), затем для каждого: Modified → `Save()`, далее `Close()`.
- По умолчанию — **СОХРАНИТЬ** (не discard); сбой сохранения → проект НЕ закрывается,
  `SAVE_FAILED` в его записи.
- Ответ: `{status, closed: <кол-во>, saved, failed, total, projects: [{alias, uri,
  hadChanges, saved, closed, savedModels, error?}]}`. Повтор (ничего не открыто) →
  `PROJECT_NOT_OPENED`.
- Коды: `PROJECT_NOT_OPENED`, `SAVE_FAILED`, `PROJECT_CLOSE_FAILED` (новый,
  в `ErrorTypeForCode`).

### Module.cs — модельный уровень сохранения (после наблюдения «2 запроса»)
- Обход реестра `GetRegistryModels(mp)` (`GetModelIds` — плоский реестр, см. отчёт 31):
  каждая модель с `Modified` → `node.Save(false)` (**до** `project.Save()`).
- Порядок критичен: `node.Save()` заново поднимал `project.Modified` после
  `project.Save()` — при старом порядке (project → модели → Close) Close() видел
  грязный проект → диалог. Теперь: модели → `project.Save()` (ставит `Modified=false`
  последним) → Close() → `SaveRequest` молча (`!Modified`).
- Счётчик `savedModels` в ответе; сбои сохранения отдельных моделей журнаруются
  (SaveRequest-диалог при закрытии в этом случае неизбежен — документировано).
- **L-4/L-5 унаследованы от v0.4.2**: `newlyOpened`/`isOpen` в activate_item.

### ProjectArgs.cs
- `NormalizeClientPath` переписан на подсчёт **ведущих** разделителей (ТЗ v0.4.3-патч
  UNC edge): 4+ ведущих → ровно два; 1 ведущий (rooted) — без изменений; двойной
  mid-path → одинарный. Прежняя версия давала `\\\server\share` (три ведущих).

### BridgeServer.cs / BridgeConfig.cs
- **M-1**: reserved-имена Windows по имени **до первой точки** — `CON.tar.gz` Windows
  резолвит в устройство так же, как `CON` (`GetFileNameWithoutExtension` давал
  «CON.tar» и промахивался).
- **M-2**: бюджет санитайзера — фактический вклад входа (`state.Bytes += byteCount`),
  а не `Math.Min(byteCount, MaxStringLength)` — много-байтовые строки 32–64K символов
  (80–131 KB) недооценивались, бюджет получал +65536.
- **L-1**: маркер `[Truncated]`/`Truncated=true` — только при реальном усечении по
  символам (`charLimit < s.Length`); для строк s.Length ≤ MaxStringLength данные полны.
- **L-2**: `Directory.CreateDirectory` → `PROJECT_CREATE_FAILED` с деталями.
- `BridgeVersion = "0.4.3"`.

### Python
- `robur_close_project` — новый инструмент (Tools 13), docstring с контрактом ответа.
- `test_server.py`: `test_close_project_passes_through` (multi-формат ответа).

## 2. Верификация

| Уровень | Сьют | Результат |
|---|---|---|
| Сборка | RoburMcpBridge.csproj + ProjectToolsTests.csproj | 0 / 0 (CheckBanners OK, v0.4.3) |
| pytest | test_server + test_bridge_client + test_transport_w12 | **54 PASSED** (+test_close_project_passes_through) |
| C# unit | ProjectToolsTests | **22/22 PASSED** (+M-1 dots ×4, M-2 Bytes ×2, UNC ×6) |
| Live pipe | A1 | **PASSED** |
| Live struct | project_struct_probe.py | **46 PASS** (1 Form2-FAIL — известный, задокументирован) |
| MCP e2e | mcp_e2e_probe.py | **19/19 PASSED** (Tools 13) |
| ping | bridgeVersion | `0.4.3` |

**Live-сценарий пользователя (воспроизведён и закрыт):**
1. Проект с несохранённой моделью (ЦММ через mkitem) → close за **916 мс** →
   `{closed:1, saved:1, savedModels:...}` — **диалога не было** (модальный диалог
   держал бы вызов до ответа пользователя).
2. Переоткрытие — созданные узлы на диске (сохранение подтвердилось).
3. Цикл «изменение → close (669 мс) → открыть другой проект» — без диалогов.
4. Повтор close → `PROJECT_NOT_OPENED`.

**Наблюдение по ProjectList (edu):** open/create **автоматически закрывают предыдущий**
проект — `ProjectList` содержит 1 запись (headless). Накопление открытых возникает в
UI-сеансах; close-all обходит список и закрывает всё, что в нём есть.

## 3. Регрессии/флейки

- **Разовый 18/19 в C# unit** — exe запустился во время записи свежего DLL предыдущей
  сборкой (гонка сборка→запуск в одной цепочке); 3 повторных прогона exit=0. Урок:
  разделять сборку моста и запуск unit-exe (зафиксировано в этом отчёте).
- **struct-проба H-2 live** — Form2-зависимость второго create (интермиттент,
  документирован в v0.4.2/v0.4.1); unit-покрытие IsInsideDirOrEqual сохранено.

## 4. NOT_COVERED

- **L-2 live** (отказ ФС при CreateDirectory) — недоступен.
- **Правка A (skip non-ModelProject) live** — в headless non-ModelProject не
  встречается (open/create закрывают предыдущий, ProjectList = 1 rbproj);
  Code inspection + декомпиляция Class285 (Topomatic.Robur): Close() → CanClose()
  (= true для base Project) — закрыл бы без сохранения.
- **Модельный Save(false) при отказе** — диалог SaveRequest в этом случае неизбежен
  (журналируется); live-воспроизведение недоступно.
- **M-12/N5–N7** (mkitem, хостовые CreateModel/CreateFolder) — как в v0.4.0–0.4.2.
- **M-37** (CanUndo), **M-31 live**, **H-пред live** — как в v0.4.2.
- Rail 16.0.50.8: `project_*` — NOT_RUN.

## 5. Документация

- PROTOCOL.md: close — close-all семантика + модельный уровень сохранения; код
  `PROJECT_CLOSE_FAILED`.
- INSTALL.md: allowlist 13 UID (v0.4.3), header v0.4.3.
- README.md: Tools 13.
- CHANGELOG.md: v0.4.3 — close-all + модельный уровень + патч-пункты M-1/M-2/L-1/L-2/
  UNC.
- TESTS.md: M46 (close, multi-формат), M47–M50 (патч) — PASSED.

## 6. Вердикт

**v0.4.3 — выполнена, DoD закрыт:** close-all с save-by-default verified live
(диалоги устранены — close 669–916 мс, без пауз; сохранённость подтверждена
переоткрытием), модельный уровень прикрывает наблюдённые «2 запроса», патч-пункты
M-1/M-2/L-1/L-2/UNC закрыты unit-тестами. Готово к коммиту (модельный walk + доки —
единственный не закоммиченный блок; close-фича и патч уже в `7147bb4`).
