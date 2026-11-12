# Unit Tests for RoburMcpBridge Protocol & Logic

Автономный набор юнит-тестов (`test_bridge_unit.py`), проверяющий корректность протокола и логику моста без необходимости запуска САПР Робур.

## Запуск тестов
```bash
python3 RoburMcpBridge/plugin-registry/RoburMcpBridge/tests/test_bridge_unit.py
```

## Покрываемые сценарии:
1. **`test_json_correctness`** — корректность сериализации/десериализации JSON-протокола.
2. **`test_special_characters_strings`** — обработка строк со специальными символами (`\n`, `\t`, кавычки, юникод, слеши).
3. **`test_arrays_and_dictionaries`** — корректность вложенных структур (словари, списки, смешанные типы).
4. **`test_large_messages`** — стресс-тест больших сообщений (~20 тысяч элементов в массиве).
5. **`test_timeout_simulation_before_start`** — симуляция таймаута ожидания старта / ресурса.
6. **`test_timeout_during_execution`** — симуляция прерывания долго выполняющейся команды по таймауту.
7. **`test_server_stop_while_waiting`** — корректная остановка фонового потока сервера во время ожидания входящих подключений.
