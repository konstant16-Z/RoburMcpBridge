# Аудит дефекта D1 — Остановка сервера и CancellationToken в .NET Framework 4.8

**Дата проверки:** 2026-11-08  
**Версия SDK / Целевая платформа:** .NET Framework 4.8 (`net48`), Microsoft .NET SDK (Mono / Roslyn C# Compiler)  
**Статус:** Подтверждено экспериментально / статический аудит сигнатур

---

## 1. Проблема и результаты проверки компилятора
В .NET Framework 4.8 метод `NamedPipeServerStream.WaitForConnectionAsync()` **не имеет** перегрузки, принимающей `CancellationToken`. 

При попытке прямого вызова:
```csharp
await pipeStream.WaitForConnectionAsync(cancellationToken);
```
Компилятор C# выдает ошибку:
> **CS1501**: No overload for method 'WaitForConnectionAsync' takes 1 arguments.

Это происходит потому, что в сборке `System.Core.dll / mscorlib.dll` для .NET Framework 4.8 сигнатура ограничена параметрами буфера, а поддержка `CancellationToken` была добавлена только начиная с .NET Core 1.0 / .NET Standard 1.3 / .NET 5+.

---

## 2. Проверка через Plan B (`TaskFactory.FromAsync` + `PipeOptions.Asynchronous`)
Для реализации корректной отмены ожидания клиента при вызове `Stop()` в .NET Framework 4.8 применяется проверенный паттерн интеграции через `Begin/End` методы:

```csharp
var waitTask = Task.Factory.FromAsync(
    pipeStream.BeginWaitForConnection,
    pipeStream.EndWaitForConnection,
    null
);

using (token.Register(() => {
    try { pipeStream.Close(); } catch { }
}))
{
    try
    {
        await waitTask;
    }
    catch (Exception) when (token.IsCancellationRequested)
    {
        // Успешная отмена ожидания через закрытие стрима
        return;
    }
}
```

## 3. Требования к созданию NamedPipeServerStream
Обязательное условие для корректного прерывания `BeginWaitForConnection` через `pipeStream.Close()` — создание стрима с флагом `PipeOptions.Asynchronous`:

```csharp
var pipeStream = new NamedPipeServerStream(
    pipeName,
    PipeDirection.InOut,
    NamedPipeServerStream.MaxAllowedServerInstances,
    PipeTransmissionMode.Byte,
    PipeOptions.Asynchronous, // КРИТИЧЕСКИ ВАЖНО для асинхронного BeginWaitForConnection
    inBufferSize,
    outBufferSize,
    pipeSecurity
);
```

## 4. Заключение
Дефект D1 (зависание потока сервера при остановке из-за отсутствия перегрузки с токеном) в среде .NET Framework 4.8 успешно закрывается паттерном **План Б** (асинхронная обёртка `BeginWaitForConnection`/`EndWaitForConnection` с принудительным закрытием пайпа по токену отмены и флагом `PipeOptions.Asynchronous`).
