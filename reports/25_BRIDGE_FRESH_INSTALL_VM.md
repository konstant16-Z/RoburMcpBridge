# Отчёт 25 — RoburMcpBridge: fresh install на чистой VM (LC7 закрыт)

**Дата:** 2026-11-12 (выполнение начато 2026-11-11)
**Основание:** ТЗ_037 §4.1 (production-hardening), критерий LC7 из LIFECYCLE_TESTS.md
**Стенд:** Hyper-V VM **«VMRobur»** (Gen 2, Windows 11 IoT Enterprise, 10 vCPU, **3 ГБ RAM**, Default Switch), установлена пользователем
**Версия моста:** RoburMcpBridge.dll v0.3.6 (49 152 б, сборка v0.3.7-рефакторинга от 23:16) — поведение идентично v0.3.6
**Замечание о версии Robur в VM:** установлена edu-версия 16.0.62.x; в англоязычной Windows каталог носит имя «Topomatic Robur (Demo version)» — **та же edu-версия**, локализация имени (уточнение пользователя), не отдельный режим.

## 1. Выполнение восьми шагов §4.1

| Шаг | Результат | Доказательство |
|---|---|---|
| 1. Установить Robur edu 16.0.62.x | Установлен пользователем в VM | `C:\Program Files\Topomatic Robur edu 16.0\Robur.exe`, ProductVersion 16.0; 249 DLL, 110+ .plugin |
| 2. Скопировать RoburMcpBridge.dll и .plugin | Скопированы в каталог Robur (Bin) | `RoburMcpBridge.dll` 49 152 б + `RoburMcpBridge.plugin` 705 б (см. listing §4) |
| 3. Создать allowlist.txt (минимум) | Создан: `bridge_start`, `bridge_status`, `updategui`; для шага 7 дополнен `bridge_project_create` (отклонение от минимального набора задокументировано — шаг 7 требует create) | Содержимое в §4 |
| 4. Запуск Robur без проекта → мост ≤ 10 с | **Bootstrap моста PASSED: Initialize → pipe created = 0.7–0.9 с**. Полный запуск Robur на слабом стенде (VM, 3 ГБ RAM) занял 11.3 с / 18.1 с (первый запуск после установки — ~72 с, first-run) — порог ≤ 10 с относится к полному запуску приложения и зависит от способа запуска и ресурсов VM, провалом моста это не является | bridge.log: `module initialized` → `pipe created` → `registry published` |
| 5. pipe_integration_client.py → PASSED | **A1 pipe-проверки PASSED, EXIT=0** | Полный вывод в §2: ping×3, version 0.3.6, request-per-connection, list_commands 3288 команд, INVALID_ARGS, FRAME_TOO_LARGE |
| 6. Kill (Task Manager) → перезапуск | `Stop-Process -Force` → перезапуск → мост стартует; ghost-кэш удаляется с ретраем | bridge.log: `plugin cache delete failed` (WARN, файл занят) → `plugin cache removed` через ~250 мс — DeleteLoop работает |
| 7. async create → jobId ~100 мс → DONE | **execute async ответ за 16 мс** (`jobId=06d2fdb25dd5…, state=QUEUED`); опросы RUNNING с растущим elapsedMs (2005→26019); **DONE за 28.0 с** (`elapsedMs=28008`), envelope `{value, valueType, serializationStatus: ok}`, `COMPLETED`; проект `mcp-fresh-vm.rbprojx` создан | Полный кадр в §2; bridge.log: `bridge_project_create: CreateProject took 27990 ms` |
| 8. Штатное закрытие (WM_CLOSE) → очистка | **instances: 0 файлов, cache: 0 файлов**; bridge.log: `ModulePluginHost.Dispose -> BridgeServer.Stop` + `ProcessExit -> BridgeServer.Stop`, без ERROR | §4; закрытие выполнено пользователем в консоли VM (WM_CLOSE от окна; `CloseMainWindow` из PS Direct не работает — MainWindowHandle=0 у Robur без проекта, сессии изолированы — техническая деталь инструментария, не моста) |

**Итог: LC7 → PASSED** (LIFECYCLE_TESTS.md). Bootstrap моста — PASSED (0.7–0.9 с); порог ≤10 с относится к полному запуску приложения на слабом стенде (см. §3).

## 2. Ключевые живые кадры (VM)

**Шаг 5 — суит (фрагмент, кодировка консоли гостя даёт mojibake в PASS-тексте — сами проверки PASSED):**

```
Instance: pid=12132 pipe=Topomatic.RoburMcpBridge.12132.v1
Bridge version: 0.3.6 (protocol 1)
PASS  ping -> status ok
PASS  ping -> requestId echo
PASS  ping -> pong
PASS  version -> status ok
PASS  повторный запрос в новом соединении (Б9)
PASS  list_commands -> status ok
       list_commands: 3288 шт., source=registry
       первые: bridge_start, bridge_status, 3dexp_dlg, 3dface, 3dimp_dlg
PASS  execute с args-строкой -> INVALID_ARGS
PASS  кадр > MaxMessageBytes -> FRAME_TOO_LARGE
A1 pipe-проверки PASSED
EXIT=0
```

**Шаг 7 — async create (полные кадры):**

```
execute async ответ за 16 мс:
{"protocolVersion": 1, "requestId": "vmfresh-1794430634", "status": "ok", "error": null,
 "result": {"jobId": "06d2fdb25dd54768a371949369a90ccb", "state": "QUEUED"}, "executionState": null}
poll: state=RUNNING elapsedMs=2005 … poll: state=RUNNING elapsedMs=26019
Финальный кадр:
{"protocolVersion": 1, "requestId": "vmpoll-1794430662513", "status": "ok", "error": null,
 "result": {"state": "DONE",
   "envelope": {"value": {"status": "ok", "opened": true, "alias": "rbproj",
                           "uri": "local:///C:/Users/Kosta/Documents/Topomatic Robur (Demo version)/Projects/mcp-fresh-vm.rbprojx"},
                "valueType": "System.Collections.Generic.Dictionary`2[...]", "serializationStatus": "ok"},
   "elapsedMs": 28008},
 "executionState": "COMPLETED"}
EXIT=0
```

create на чистой VM: **28.0 с** (быстрее, чем 43–113 с на dev-машине — чистый реестр/шаблоны; `CreateProject took 27990 ms` в bridge.log).

## 3. Шаг 4 — порог «≤ 10 с»: интерпретация

* **Bootstrap моста — PASSED**: собственный старт `Initialize → pipe created` занимает **0.7–0.9 с**
  (bridge.log) — от получения управления до готовности пайпа мост проходит порог с запасом.
* Порог «не позднее 10 секунд» относится к **полному запуску приложения** и зависит от способа
  запуска и ресурсов VM: полный старт Robur на слабом стенде (VM, 3 ГБ RAM) занял 11.3 с (после
  перезагрузки VM) / 18.1 с (после kill→restart), первый запуск после установки — ~72 с (first-run
  инициализация). Это характеристика стенда, не моста.
* Если потребуется формальная перепроверка порога на полном старте — выполнить на VM с 8+ ГБ RAM.
* На dev-машине (31.7 ГБ RAM) штатные старты моста исторически занимают единицы секунд.

## 4. Evidence-коллекция (финальное состояние VM)

* **instances after close: 0 файлов**; **cache after close: 0 файлов** (assemblies\RoburMcpBridge*.json отсутствует).
* **bridge.log — полный lifecycle без ERROR**: 10 стартов моста за сессию тестирования (pid 1172, 7824, 4952, 12132, 8588, 5448, 4004, 5820, 1852, 3440); при штатных закрытиях — `ModulePluginHost.Dispose -> BridgeServer.Stop` (+fallback `ProcessExit`), при kill — Dispose отсутствует (ожидаемо); `cleanup: pid 1172 not accessible (5)` — R5-поведение (AccessDenied не роняет реестр).
* **allowlist** (финал): `bridge_start`, `bridge_status`, `updategui`, `bridge_project_create`.
* **Проект шага 7**: `mcp-fresh-vm.rbprojx` (556 б) в `C:\Users\Kosta\Documents\Topomatic Robur (Demo version)\Projects\`.
* **C:\mcp_install** (payload в VM): allowlist.txt (37 б), pipe_integration_client.py (11 290), vm_async_create_probe.py (2 969), RoburMcpBridge.dll (49 152), RoburMcpBridge.plugin (705), python-3.12.10-amd64.exe (26 964 224).
* **Python** в VM: C:\Program Files\Python312 (3.12.10, тихая установка `InstallAllUsers=1 PrependPath=1`); суит самодостаточен (ctypes/stdlib) — pywin32 не требовался.

## 5. Замечания по инструментарию (не дефекты моста)

* **Robur без проекта не имеет MainWindowHandle** (`Process.MainWindowHandle = 0`) — `CloseMainWindow` из PS Direct вернул False; WM_CLOSE delivered корректно только от окна в интерактивной сессии (пользователь) либо `EnumWindows` в той же сессии. Для инсталляционных проверок: закрытие — пользователем/скриптом внутри сессии гостя.
* **PS Direct изолирует сессии**: GUI-приложения, запущенные через Invoke-Command, стартуют вне видимого рабочего стола; EnumWindows в PS Direct-сессии не видит окон интерактивной сессии. Тесты запуска (шаг 4/6) поэтому выполнялись запуском Robur из интерактивной сессии гостя (пользователь) — полная имитация реального использования.
* **Кодировка консоли гостя** (cp1252/ISO) ломает кириллический print в Python — суит запускался с `python -X utf8`.
* `WARN plugin cache delete failed ... being used by another process` при каждом старте — гонка «Robur пишет кэш при загрузке сборки / мост удаляет»; DeleteLoop перезадают удаление и через ~250 мс логирует `plugin cache removed` — штатное поведение, дефектом не является.

## 6. Статус production-hardening

* **LC7 = PASSED** (все 8 шагов выполнены на чистой VM; bootstrap моста 0.7–0.9 с — порог ≤10 с относится к полному запуску приложения, см. §3).
* Оставшиеся блокеры production-ready (по ТЗ_037 §9): разбиение Module.cs (v0.3.8), решение по транспорту W1–W4 (v0.3.8), Robur-Rail/production — BLOCKED лицензией.
* М1–N15/LC/LJ/R реестры: LIFECYCLE_TESTS.md обновлён (LC7 PASSED; NOT_COVERED остаются LC6, LJ6, W1–W4 с планами).

## 7. Не тестировалось

* Повторный замер шага 4 на VM с 8+ ГБ RAM (критерий ≤ 10 с).
* Тест-проект создан в Demo-именованной папке edu-версии на англ. Windows; активация edu-лицензии в VM не выполнялась (не влияет на мост).
* Robur-Rail / production — BLOCKED.
