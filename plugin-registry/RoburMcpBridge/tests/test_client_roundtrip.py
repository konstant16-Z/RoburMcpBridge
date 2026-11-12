import unittest
import json

class TestClientProtocolRoundtrip(unittest.TestCase):
    def test_json_correctness(self):
        data = {"action": "execute", "uid": "test_cmd", "args": [1, "abc", True, None]}
        serialized = json.dumps(data)
        deserialized = json.loads(serialized)
        self.assertEqual(deserialized, data)

    def test_special_characters_strings(self):
        special_str = "Line1\nLine2\tTabbed \"Quotes\" \\ Backslash \\u0422\u0435\u0441\u0442"
        data = {"action": "execute", "uid": "cmd", "args": [special_str]}
        serialized = json.dumps(data, ensure_ascii=False)
        deserialized = json.loads(serialized)
        self.assertEqual(deserialized["args"][0], special_str)

    def test_arrays_and_dictionaries(self):
        complex_data = {
            "nested": {"a": [1, 2, 3], "b": {"c": 4}},
            "list": [{"id": 1}, {"id": 2}]
        }
        serialized = json.dumps(complex_data)
        deserialized = json.loads(serialized)
        self.assertEqual(deserialized, complex_data)

    def test_utf8_byte_length_measurement(self):
        # Проверяем измерение размера в UTF-8 байтах, а не символах (кириллица, спецсимволы)
        text = "ТестБайтов🎉"
        utf8_bytes = text.encode('utf-8')
        self.assertGreater(len(utf8_bytes), len(text))
        
        # Эмуляция проверки лимита MaxMessageBytes
        MAX_BYTES = 10
        self.assertGreater(len(utf8_bytes), MAX_BYTES)

if __name__ == '__main__':
    unittest.main()
