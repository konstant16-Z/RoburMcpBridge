# Test Results — Шаг 2 (Сборка и проверка)

**Дата:** 2026-11-07  
**Статус:** Успешно собрано (`dotnet build`)

---

## 1. Сборка проекта
- **Команда сборки:** `dotnet build RoburMcpBridge/plugin-registry/RoburMcpBridge/RoburMcpBridge.csproj -c Debug`
- **Результат:** 0 ошибок, 0 предупреждений.
- **Артефакты скопированы в `Development/Out/Bin/`:**
  - `RoburMcpBridge.dll`
  - `RoburMcpBridge.pdb`
  - `RoburMcpBridge.plugin`

---

## 2. Инструкция для ручного тестирования (Эмуляция / Интеграция)
1. Запустить целевой вариант Robur (`RbRoad.exe` / `RbRail.exe` из соответствующего каталога `Out/Bin/`).
2. При необходимости выполнить команду `clearcache` в командной строке Robur для пересчета кэша плагинов.
3. Убедиться, что плагин `RoburMcpBridge` загрузился: имя пайпа `Topomatic.RoburMcpBridge.<pid>.v1`
   (по экземпляру процесса; запись реестра — `%LOCALAPPDATA%\Topomatic\RoburMcpBridge\instances\<pid>.json`;
   v0.4.4 L-14: старые `\\.\pipe\RoburMcpBridgePipe` и `mcp_client.py` устарели).
4. Запустить тестовый клиент:
   ```bash
   python RoburMcpBridge/plugin-registry/RoburMcpBridge/tests/python/pipe_transport_probe.py
   ```
   (клиентский слой — `robur_mcp.bridge_client`; для MCP e2e — `tests/python/mcp_e2e_probe.py`).
5. Проверить ответы `ping` и `execute`.
