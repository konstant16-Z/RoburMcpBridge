# Review of Critical Defects (K1–K4) and Action Plan for v0.3.1

**Дата:** 2026-11-10  
**Статус:** Утверждено к немедленному устранению

---

## 1. Анализ критических дефектов K1–K4

### K1. Framing (Line-based vs Message-based)
- **Проблема:** Cаттелитный Python-клиент использует message-based пайп (`PIPE_READMODE_MESSAGE`), а C# `Module.cs` использует `StreamReader.ReadLineAsync()` (line-based), ожидая `\n`. Это приводит к взаимной блокировке (deadlock) при чтении запроса.
- **Решение:** Перевести чтение и запись в байтовый буфер без `StreamReader`/`StreamWriter`, читая сообщения целиком в соответствии с границами сообщений именованного канала (`Read`/`Write` в режиме `Message`).

### K2. Жизненный цикл `_activePipe`
- **Проблема:** `finally` сбрасывает `_activePipe = null` сразу при запуске fire-and-forget задачи, а не по её завершении.
- **Решение:** Убрать сброс из `finally` и перенести его в `.ContinueWith()` после завершения `ProcessClientAsync`.

### K3. Путь реестра экземпляров (Registry Path)
- **Проблема:** Использование `Application.LocalUserAppDataPath` приводит к добавлению версии к пути (`.../Robur <variant>/16.0/...`), в то время как Python ищет файлы в общем `.../Topomatic/RoburMcpBridge/instances/`.
- **Решение:** Использовать единый путь через `Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)` для обоих компонентов.

### K4. Безопасность пайпа (PipeSecurity ACL)
- **Проблема:** Добавление правила `AccessControlType.Deny` для `WorldSid` (Everyone) блокирует текущего пользователя из-за приоритета Deny в Windows ACL.
- **Решение:** Убрать правила `Deny`, оставить строго `Allow` для текущего SID (`WindowsIdentity.GetCurrent().User`).

---

## 2. План исправления
Все 4 критических дефекта (K1–K4) включаются в патч `v0.3.1` перед проведением реальных интеграционных испытаний.
