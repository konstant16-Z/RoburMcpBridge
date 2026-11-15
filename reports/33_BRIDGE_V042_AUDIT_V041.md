# Отчёт 33 — v0.4.2: исправление находок аудита v0.4.1 (ТЗ v0.4.2)

**Дата:** 2026-11-15
**ТЗ:** ТЗ v0.4.2 «исправление находок аудита v0.4.1» (H-1/H-2, M-1/M-2, L-1…L-8; Appendix B — вне объёма)
**Машина:** Windows 11 (без WSL), Robur edu 16.0.62.12, .NET SDK 8.0.428
**Коммит:** v0.3.9→v0.4.0 — `28a2fd7`; v0.4.1 — в рабочем дереве; v0.4.2 — отдельным коммитом после приёмки.

---

## 0. Контекст

Аудит v0.4.1 (ТЗ v0.4.2) нашёл: падение санитайзера на много-байтовых строках, поломку
сценария 3.6 containment-страховкой, неверный `backupPath`, reserved с расширением и пачку
Low. Цель — закрыть их, не трогая протокол/транспорт/allowlist. Дополнительно (вне ТЗ, по
запросу пользователя): **инфраструктура проверки баннеров версий** (см. §3).

## 1. Реализация по файлам

### BridgeServer.cs
- **H-1**: усечение строк ПО СИМВОЛАМ — `charLimit = Math.Min(s.Length, MaxStringLength)`;
  `Substring(0, 65536)` на строке из 40000 кириллических символов (80000 байт) раньше бросал
  `ArgumentOutOfRangeException` → `RESULT_SERIALIZATION_FAILED` на выполненной команде.
- **L-3**: консервативность `state.Bytes` при усечении — зафиксирована комментарием.
- **L-1/L-2**: в timeout-ветке `WaitForConnection` — сброс `_activePipe` до `continue`
  (stale-ссылка на disposed pipe) и поглощение `waitTask` (unobserved exception).

### ProjectArgs.cs
- **H-2**: `IsInsideDirOrEqual(fullPath, dirPath)` — равенство легально (сценарий 3.6
  «folder уже оканчивается на имя проекта»); `IsInsideDir` остался строгим (шаблоны).
- **M-2**: reserved-имена Windows проверяются по `Path.GetFileNameWithoutExtension` —
  `CON.txt`/`com1.zip` резолвятся в устройство так же, как `CON`.

### Module.cs
- **H-2**: `CreateProjectCore` — containment через `IsInsideDirOrEqual`.
- **M-1**: `backupPath` — от ФАКТИЧЕСКОЙ папки проекта (`fullFolder`), а не от
  `fullFolderTail` (путь выходил на уровень выше — v0.4.1 считал от папки-родителя).
- **L-5**: `activate_item` — `opened` → `newlyOpened` («открыто этим вызовом») + новое поле
  `isOpen` (фактическое состояние после активации, `IsModelOpened`).

### BridgeConfig.cs
- `BridgeVersion = "0.4.2"`.

### Дополнительно (live-находка верификации): NormalizeClientPath

Live-прогон v0.4.2 поймал: клиентские пути с удвоенными бэкслешами mid-path
("C:\a\\b") роняют net48 `Path.GetFullPath` (ArgumentException →
PLUGIN_EXECUTION_FAILED — в 11:51-прогоне это был первый сбой create).
`ProjectArgs.NormalizeClientPath` схлопывает серии \ и / в один \ (UNC-префикс
из двух ведущих сохраняется; «перестарание» \server\share → \server\share —
edge case аудита закрыт заодно). Применён в create/open. C# unit: 8 кейсов
(в составе Test_V042_NormalizeClientPath). Высокая находка аудита по литералу
`'''` — артефакт копирования: на диске `''` (repr и байт-дамп подтверждены).

### Инфраструктура баннеров (по запросу пользователя)
- `scripts/check_banners.py`: баннер каждого .cs (кроме tests/) обязан совпадать с
  `BridgeVersion` из BridgeConfig.cs.
- Подключено: csproj Target `CheckBanners` (BeforeBuild, Exec python) + git pre-commit hook.
- **Цель поймала реальный рассинхрон на первой же сборке v0.4.2** (BridgeVersion 0.4.2 при
  баннерах 0.4.1 — 9 файлов) — работа механизма подтверждена негативным тестом.

## 2. Верификация

| Уровень | Сьют | Результат |
|---|---|---|
| Сборка | RoburMcpBridge.csproj + ProjectToolsTests.csproj | 0 / 0 (CheckBanners OK) |
| pytest | test_server + test_bridge_client + test_transport_w12 | **54 PASSED** (+2) |
| C# unit | ProjectToolsTests | **14/14 PASSED** (+3 блока ТЗ v0.4.2) |
| Live pipe | A1 | **PASSED** |
| Live struct | project_struct_probe.py | **46 PASS**; 1 FAIL — H-2 live заблокирован Form2 (см. §3), 2 SKIP |
| MCP e2e | mcp_e2e_probe.py | **19/19 PASSED** |
| ping | bridgeVersion | `0.4.2` |

**Целевая live-проверка H-2/M-1** (прицельный прогон, первый create сеанса — Form2 не мешает):
`create_project(name=h2same-<ts>, folder=<Projects>\h2same-<ts>)` → `status: ok`,
`projectFolder = <folder>` **без дубля подпапки** (H-2), `folderExisted: False`,
`backupPath = <folder>.~backup` — **сиблинг фактической папки** (M-1), проект на диске
`<folder>/<name>.rbprojx` ✓.

## 3. Форм2-зависание второго create сеанса (наблюдение)

Стабильный паттерн живых прогонов: **первый** `bridge_project_create` сеанса проходит,
**второй и последующие** в большинстве прогонов зависают >240 с; в части зависаний проект
создан на диске, в части — нет (зависание на разных стадиях). На чистой VM не
воспроизводилось (LJ7a/LJ7b, отчёт 25). Следствие для проб: все create-проверки
Form2-толерантны (ответ → проверки полей; `COMMAND_TIMEOUT` → проверка по диску или SKIP).
Для агентов: после `TIMED_OUT_RUNNING` — НЕ повторять; проверять диск по конвенции
`<folder>/<sanitizedName>/…`. Полное решение — вне объёма (Appendix B: M10 v0.4.0 желательное
отложено).

## 4. NOT_COVERED / Appendix B

- `mkitem`, `ProjectModel.GetChilds` — не декомпилированы (M26 — Live only).
- **M-12/N5–N7** (хостовые CreateModel/CreateFolder) — как в v0.4.0/v0.4.1.
- **M-37** (CanUndo), **M-31 live** (гонка с UI-Undo), **H-пред live** (отказ записи реестра) —
  NOT_COVERED (воспроизведение недоступно).
- **H-2 live в полном struct-пробе** — Form2-зависимость; закрыт прицельным live-прогоном.
- N8, N22, конкурентная обработка, ротация bridge.log, `bridge_stop`, `project_delete_item` —
  вне объёма.
- Rail 16.0.50.8: `project_*` — NOT_RUN.

## 5. Вердикт

**v0.4.2 — выполнена по ТЗ, DoD §8 закрыт:** сборка 0/0, pytest 54, C# unit 14/14, live A1 +
struct 46 PASS (1 Form2-FAIL задокументирован и закрыт прицельным прогоном) + e2e 19/19;
инфраструктура баннеров добавлена и проверена негативным тестом. Готово к коммиту после
приёмки пользователем (предлагается: v0.4.1 + v0.4.2 двумя коммитами либо одним — по выбору).
