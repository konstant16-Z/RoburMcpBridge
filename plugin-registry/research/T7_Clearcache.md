# T7: cleacache - Cache Invalidation Mechanism

## cleacache Command

**File:** `Tools/Decomp/Robur_ILSpy/Class139.cs` (lines 4322-4327)

```csharp
[cmd("clearcache")]
private void method_101()
{
    string path = Path.Combine(Application.LocalUserAppDataPath, "assemblies");
    Directory.Delete(path, recursive: true);
}
```

### What It Does

1. Gets `%LocalAppData%\Topomatic\Robur <variant>\16.0\assemblies\`
2. **Deletes the entire directory recursively**
3. All JSON cache files removed
4. All assembly load state lost

### Triggering cleacache

```csharp
// From plugin/command line:
ApplicationHost.Current.Plugins.Execute("clearcache");

// Or via command line in Robur:
// > clearcache
```

### When to Use cleacache

| Situation | Why cleacache |
|-----------|---------------|
| Plugin DLL updated | Old JSON references old types |
| Plugin added/removed | Cache has stale assembly list |
| Command signature changed | JSON has old parameter info |
| "Plugin not loading" | Cache may have failed-state lock |
| Switching Robur versions | 16.0 vs 16.50 cache incompatible |

### Effect on Running Robur

**clearcache does NOT:**
- Unload already-loaded assemblies (impossible in .NET Framework)
- Remove commands from `dictionary_1` (in-memory)
- Restart Robur

**clearcache DOES:**
- Prevent future lazy loads (method_11 will fail to find JSON)
- Force fresh `method_9()` on next restart
- Clear failed-state (Enum21=2) so retries possible

### Post-clearcache State

```
Before clearcache:
  assemblies/
    MyPlugin.16.0.62.12.json    ← commands, types, loaders
    AnotherPlugin.16.0.62.12.json
  dictionary_6["MyPlugin"] = 1 (Loaded)
  dictionary_1["my_cmd"] = Class276 → Class22 → Module.Method

After clearcache:
  assemblies/  ← GONE
  dictionary_6["MyPlugin"] = 1 (still in memory!)
  dictionary_1["my_cmd"] = Class276 (still works!)

Next Robur restart:
  method_9() called
  method_11() for each plugin
  JSON not found → method_10() fails → method_11() fails
  PluginInitializator.Initialize() runs fresh
  New JSON written
```

### Cache Location Per Variant

```
%LocalAppData%\Topomatic\Robur road\16.0\assemblies\
%LocalAppData%\Topomatic\Robur rail\16.0\assemblies\
%LocalAppData%\Topomatic\Robur pipes\16.0\assemblies\
%LocalAppData%\Topomatic\Robur culverts\16.0\assemblies\
%LocalAppData%\Topomatic\Robur edu\16.0\assemblies\
```

Each variant **completely isolated** - cleacache only affects current variant.

### Programmatic Cache Clear (MCP)

```csharp
// Option 1: Execute cleacache command
ApplicationHost.Current.Plugins.Execute("clearcache");

// Option 2: Direct directory delete (faster, no UI)
var path = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "Topomatic", "Robur road", "16.0", "assemblies");
if (Directory.Exists(path))
    Directory.Delete(path, true);

// Option 3: Delete specific plugin cache
var pluginCache = Path.Combine(path, "MyPlugin.16.0.62.12.json");
if (File.Exists(pluginCache))
    File.Delete(pluginCache);
```

### Cache Invalidation Detection

```csharp
// Check if cache exists for plugin
var cachePath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "Topomatic", "Robur road", "16.0", "assemblies",
    $"MyPlugin.{version}.json");

bool cacheExists = File.Exists(cachePath);
DateTime cacheTime = cacheExists ? File.GetLastWriteTime(cachePath) : DateTime.MinValue;
DateTime dllTime = File.GetLastWriteTime("MyPlugin.dll");

bool cacheStale = dllTime > cacheTime;
```

### MCP Recommendations

1. **Never call cleacache automatically** - user should control this
2. **Detect stale cache** - compare DLL vs JSON timestamps
3. **Warn user** - "Plugin DLL newer than cache, run cleacache?"
4. **Provide MCP command** - `robur_clear_cache(variant?)`
5. **Variant-aware** - clear only target variant's cache

### Cache File Naming

Format: `{AssemblyName}.{Version}.json`

Examples:
- `BlockEditor.16.0.62.12.json`
- `RailModelImporter.16.0.62.12.json`
- `tutorial1.16.0.62.12.json`

Version from `Assembly.GetName().Version` - matches Robur build version.

### JSON Cache Content (Recap)

```json
{
  "functions": ["cmd1", "cmd2"],
  "types": ["typeId:Full.Type.Name"],
  "loaders": ["ext:funcName"],
  "editors": ["modelType\nActivator\nExt\nTitle\nDesc\nFilter"],
  "settings": ["settingId:funcName"],
  "tasks": ["taskId:value"]
}
```

**6 arrays** matching 6 `PluginFactory.Register*` methods.

### Edge Cases

| Scenario | Behavior |
|----------|----------|
| cleacache while plugin running | In-memory commands still work, next restart fails |
| Delete single JSON | That plugin won't lazy-load, others fine |
| Corrupt JSON | method_10 throws → state=2 (Failed) → skipped on restore |
| Version mismatch (16.0 vs 16.50) | Different folder, no conflict |
| Network drive %LocalAppData% | Works but slow IO affects startup |
