# Отчёт 09 — Патч v0.3.1 (Устранение критических дефектов K3 и K4)

**Дата:** 2026-11-10  
**Статус:** Реализовано, проверено сборкой (`0 errors, 0 warnings`)

---

## 1. Сводка исправлений в v0.3.1 (`Module.cs`)

### К3. Унификация пути реестра экземпляров (Registry Path)
- **Проблема:** Ранее использовался `Application.LocalUserAppDataPath`, который в среде Робур автоматически подставлял версию (`.../Topomatic/Robur <variant>/16.0/...`), из-за чего внешний Python-клиент не мог найти активные экземпляры пайпов.
- **Решение:** Путь реестра экземпляров и файлов блокировок переведён на общий уровень:
  ```csharp
  string baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Topomatic", "RoburMcpBridge");
  ```
  Это гарантирует, что и C#-плагин внутри Робур, и внешний Python MCP-сервер пишут/читают метаданные из единой директории `.../Topomatic/RoburMcpBridge/instances/`.

### К4. Исправление безопасности пайпа (PipeSecurity ACL)
- **Проблема:** Добавление правила `AccessControlType.Deny` для `WorldSid` (Everyone) приводило к блокировке доступа для легитимного текущего пользователя из-за приоритета `Deny` над `Allow` в модели безопасности Windows.
- **Решение:** Удалено правило `Deny` для `WorldSid`. Оставлено строгое разрешение доступа (`PipeAccessRights.FullControl`, `AccessControlType.Allow`) только для текущего активного пользователя через `WindowsIdentity.GetCurrent().User`.

---

## 2. Результаты сборки
- **Команда:** `dotnet build mcp_working/plugin-registry/RoburMcpBridge/RoburMcpBridge.csproj -c Debug`
- **Результат:** **Сборка успешна** (0 ошибок, 0 предупреждений).
- **Бинарники:** Обновлены в `Development/Out/Bin/RoburMcpBridge.dll`.
