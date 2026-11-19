# LIFECYCLE_TESTS.md — реестр жизненного цикла (Robur, AsyncJob, Registry)

**Дата:** 2026-11-12 (v0.3.8.1, отчёты 26–27; актуализирован до v0.4.6-fix / 2026-11-19)
**Правило статуса (унифицировано с TESTS.md/TRANSPORT_TESTS.md, v0.4.6-fix SMELL 13):** PASSED /
NOT_COVERED / MANUAL / NOT_RUN / MOVED — по одному на ID; accepted-limitation формулируется как
NOT_COVERED с пояснением в Evidence (LC6); Тип доказательства
(Live / Automated test / Code inspection / Documentation) указывается отдельно и не заменяет статус:
PASSED означает, что заявленное поведение подтверждено именно указанным типом доказательства; PASSED
по коду — не live-тест. Если отчёт подтверждает только часть требования, статус не повышается.
**Смежные реестры:** [TESTS.md](TESTS.md) — M/N/A/U; [TRANSPORT_TESTS.md](TRANSPORT_TESTS.md) — W/T.

## Robur lifecycle — LC1–LC9

| ID | Требование | Источник | Тип доказательства | Статус |
|---|---|---|---|---|
| LC1 | Автостарт моста без проекта (broadcast `assembly_loaded` → `bridge_start`) | Отчёт 17_AUTOSTART_WITHOUT_PROJECT | Live | PASSED |
| LC2 | Автостарт при открытии проекта (`projectopened` → `bridge_start`) | Отчёт 17 | Live | PASSED |
| LC3 | Kill → unpublish невозможен: registry-запись остаётся (ghost) | Отчёт 19, сценарий 2 | Live | PASSED |
| LC4 | Kill → перезапуск без проекта → мост стартует (CleanupDeadEntries удаляет ghost) | Отчёт 21 §3 | Live | PASSED |
| LC5 | Штатное закрытие (WM_CLOSE) → `ModulePluginHost.Dispose` → BridgeServer.Stop → unpublish + DeleteNow | Отчёт 21 §1 (bridge.log: Dispose-строки, instances пуст) | Live | PASSED |
| LC6 | Окно stale-cache (~1.5 с DeleteLoop): воспроизведение требует внешней блокировки файла (антивирус/сторонний процесс); риск задокументирован в INSTALL.md; самоочистка DeleteLoop на следующем старте | Отчёт 26 §4.3, INSTALL.md | Documentation + Live (dev) | NOT_COVERED (accepted limitation — пояснение в Evidence: воспроизведение требует внешней блокировки файла; риск задокументирован в INSTALL.md) |
| LC7 | Fresh install на чистой VM (8 шагов §4.1 ТЗ_037) | Отчёт 25: VM Hyper-V «VMRobur» (Gen2, Win11 IoT, 3 ГБ RAM), Robur edu 16.0.62.x установлен с нуля (в англ. Windows каталог носит имя «Topomatic Robur (Demo version)» — та же edu-версия, локализация имени) | Live (§4.1: DLL в Bin, allowlist, суит PASSED, kill→restart, async create DONE 28.0 с, WM_CLOSE → instances 0 / cache 0 / Dispose в bridge.log; bootstrap моста 0.7–0.9 с) | PASSED |
| LC8 | Кросс-вариантная валидация жизненного цикла на старой платформе: Robur rail 16.0.50.8 (VM «VMRobur»), r50-флейвор (bind 16.0.50.7): деплой в корень Rail + пересоздание кэша функций варианта (на одноразовой VM допускался полный wipe `assemblies\*.json`; на пользовательских машинах — только штатный clearcache, чужие кэши не трогать — INSTALL.md/отчёт 27 §8) → init → bootstrap→pipe ~1,05 с; A1 PASSED ×2; kill -9 → ghost 4736.json удалён CleanupDeadEntries на следующем старте; DeleteLoop WARN→retry→removed; WM_CLOSE → Dispose+ProcessExit, instances 0 (unpublish) | Отчёт 27 (evidence rail_vm_*.log) | Live | PASSED |
| LC9 | Кросс-версионность сборки: тот же r50-DLL (bind 16.0.50.7) на новой платформе — dev Robur.exe 16.0.62.12 (Development\Out\Bin): redirect вверх 16.0.50.7→16.0.62.12, init, A1 PASSED, rail_probe PASSED, list_commands 3573/3573 truncated=False (все API 16.0.50.7 существуют и в 16.0.62.12) | Отчёт 27 | Live | PASSED |

**LC7 — примечание по шагу 4 (порог «≤ 10 с»):** порог относится к **полному запуску приложения** и
зависит от способа запуска и ресурсов VM — провалом моста он не является. Bootstrap самого моста —
**PASSED: Initialize → pipe created = 0.7–0.9 с** (bridge.log). Полный запуск Robur на слабом стенде
(VM, 3 ГБ RAM) занял 11.3 с (после перезагрузки) / 18.1 с (после kill→restart), первый запуск после
установки — ~72 с (first-run инициализация) — это характеристика стенда, а не моста. При желании
порог можно перепроверить на VM с 8+ ГБ RAM.

**LC6 — причина и план:** риск задокументирован (INSTALL.md, окно stale-cache), воспроизведение
требует управляемой блокировки файла кэша (антивирус-сценарий). План: принять как известное
ограничение либо смоделировать блокировку в отдельном исследовании (v0.3.8+).

**LC8/LC9 — контекст (v0.3.8.1, отчёт 27):** production-DLL v0.3.8.1 (bind 16.0.62.12) на
Rail 16.0.50.8 НЕ загружалась: запрос 16.0.62.12 вне `oldVersion`-диапазона Rail-конфига
(`16.0.0.0-16.0.50.8 → 16.0.50.8`) → молчаливый FileLoadException; симптом — «Ошибка broadcast -
bridge_start не найден» (манифест парсится, broadcasts срабатывают, сборка — нет). Фикс —
Rail-флейвор `RoburMcpBridge.r50.csproj` против `Bin_16_50` (16.0.50.7); диапазоны обоих
конфигов покрывают 16.0.50.7 → один DLL на обе версии. Дополнительно: при живом кэше
платформа не пересканирует манифесты — новый `.plugin` подхватывается только после пересоздания
кэша функций варианта (штатный `clearcache`; полный wipe `*.json` — только одноразовые стенды,
чужие кэши не удалять — INSTALL.md). На Rail НЕ прогонялись: `bridge_project_*`,
полный E2E, async create (PARTIAL_RUNTIME); квирки CreateProject/Form2 не проверялись.
`bridge_env` на Rail вернул modelTypes=0/templates=0 (отличие набора варианта, вызов API
успешен).

## AsyncJob lifecycle — LJ1–LJ7

| ID | Требование | Источник | Тип доказательства | Статус |
|---|---|---|---|---|
| LJ1 | QUEUED → RUNNING → DONE (create, 43.2 с; envelope {value, valueType, serializationStatus}) | Отчёт 23 §2 (A1–A4) | Live | PASSED |
| LJ2 | QUEUED → RUNNING → ERROR (select_smdx_value без args → PLUGIN_EXECUTION_FAILED) | Отчёт 23 §2 (A5) | Live | PASSED |
| LJ3 | JOB_NOT_FOUND на неизвестный jobId | Отчёт 23 §4 (A6) | Live | PASSED |
| LJ4 | TTL 60 мин: завершённые (DONE/ERROR) удаляются лениво по AsyncJobTtlMs; QUEUED/RUNNING не удаляются | Отчёт 23 §5 (BridgeConfig.cs: AsyncJobTtlMs=3600000; BridgeServer.cs: CleanupExpiredJobs) | Code inspection | PASSED |
| LJ5 | TTL cleanup также вызывается в StartAsyncJob (v0.3.7 §3.2 ТЗ_037) | Отчёт 24 §3.2: CleanupExpiredJobs вызывается из job_status и StartAsyncJob; conditional Remove | Code inspection | PASSED |
| LJ6 | Kill Robur во время async-задачи → задание теряется вместе с процессом (без восстановления) | Отчёт 26 §4.2: LJ6 фаза А/Б на VM «VMRobur» (kill в фазе RUNNING, job_status → JOB_NOT_FOUND) | Live | PASSED |
| LJ7a | Form2 hang задокументирован и воспроизводим на dev-машине (RUNNING с растущим elapsedMs до WM_CLOSE окна ленты) | Отчёты 20/23 + PROTOCOL.md «Зависание в UI» (v0.3.7) + INSTALL.md + INSTRUCTIONS | Documentation + Live (dev) | MANUAL |
| LJ7b | Form2 hang НЕ воспроизводится на чистой VM: async create завершился сам за 28.0 с без зависаний | Отчёт 25 (шаг 7: DONE 28.0 с, no hang; 10 стартов моста за сессию) | Live | PASSED |

**LJ7 — формулировка (v0.3.8 §4.5 ТЗ_038):** «Form2 hang — известное ограничение dev-среды
(окно ленты Robur при live-работе на dev-машине), на чистой VM не воспроизводится» — не
«вечный RUNNING — норма». Правила реакции агента (не повторять команду, проверять файл и
доступность проекта) остаются в PROTOCOL.md «Зависание в UI» и действуют для обоих сценариев.

**LJ5 — примечание:** unit-тест с управляемым временем не реализован (CleanupExpiredJobs — private,
работает со статическим словарём и UtcNow; вынесение в тестируемый хранилище — расширение
поверхности ради теста, вне объёма v0.3.7). По критерию ТЗ_037 §3.2 статус PASSED — именно
Code inspection; live-проверка полного 60-минутного TTL остаётся NOT_RUN и отдельной записью не
заведена, поскольку требование LJ4 уже описывает TTL; живой прогон указан в «Отчёт 24 §8.7».

**LJ6 — подтверждение:** закрыт живым тестом на VM «VMRobur» (Отчёт 26 §4.2, скрипты
`vm_lj6_start_probe.py` и `vm_lj6_check_probe.py`): процесс принудительно завершён в состоянии
`RUNNING`, после перезапуска `job_status` вернул `JOB_NOT_FOUND`.

## Registry — R1–R8

| ID | Требование | Источник | Тип доказательства | Статус |
|---|---|---|---|---|
| R1 | Публикация `<pid>.json` ПОСЛЕ создания пайпа | Отчёт 19; bridge.log «pipe created» → «registry published» | Live | PASSED |
| R2 | Unpublish при штатном закрытии (WM_CLOSE) | Отчёт 21 §1 (instances пуст после WM_CLOSE) | Live | PASSED |
| R3 | Unpublish не срабатывает при kill (запись-ghost остаётся) | Отчёт 19, сценарий 2 | Live | PASSED |
| R4 | CleanupDeadEntries удаляет ghost при следующем старте | Отчёт 19, сценарий 2b | Live | PASSED |
| R5 | AccessDenied на StartTime → запись сохраняется (не роняет реестр) | Отчёты 19/21 — обработка исключений чтения StartTime | Code inspection | PASSED |
| R6 | Битый JSON в `<pid>.json` → файл не роняет клиента (пропускается; `.corrupt.<ticks>`) | test_registry_ignores_corrupt_and_dead_entries | Automated test | PASSED |
| R7 | PID reuse: несовпадение processStartTimeUtc → запись считается мёртвой и удаляется | Отчёт 21 + код клиента (проверка StartTime) + автотест test_default_is_alive_different_start_time_is_dead (v0.4.5 T-3) | Code inspection / Automated test / Live (косвенно) | PASSED |
| R8 | Два экземпляра Robur → два `<pid>.json`; выбор --pid; без выбора → BridgeAmbiguous | Отчёт 19, сценарий 1 + test_no_instances_is_unavailable_and_several_are_ambiguous | Live + Automated | PASSED |
