# T2: Lazy Initialization Chain (method_10 → method_11)

## Overview

Commands are **not loaded at startup**. They are loaded on-demand when first executed via `Execute()`. The chain:

```
PluginManager.Execute(uid, args)
    ↓
dictionary_1[uid] NOT FOUND
    ↓
method_11(assemblyName, bool_1: false)  -- lazy loader
    ↓
method_10(assemblyName, bool_1, loadedList)  -- JSON reader + assembly load
    ↓
Assembly.LoadFrom() + PluginHostInitializator.Initialize(factory)
    ↓
[cmd] methods registered → dictionary_1 populated
    ↓
Execute() retries → now FOUND → runs command
```

## method_11 - Lazy Loader Entry Point

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 1526-1540)

```csharp
private void method_11(string string_0, bool bool_1)
{
    List<string> list = new List<string>();
    try
    {
        method_10(string_0, bool_1, list);
    }
    finally
    {
        for (int i = 0; i < list.Count; i++)
        {
            string text = list[i];
            ((PluginManager)this).Broadcast("assembly_loaded", 
                new string[1] { text }, new object[1] { text });
        }
    }
}
```

### Behavior

| Parameter | Meaning |
|-----------|---------|
| `string_0` | Assembly name (e.g., "BlockEditor") |
| `bool_1` | `true` = force reload (used in session restore), `false` = normal lazy load |
| `list` | Output: assemblies successfully loaded (for broadcast) |

**Called from:**
- `Execute()` when command not found (line 195, 216) - `bool_1: false`
- `InvokeAction()` when action not found (line 1202) - `bool_1: true` (force)
- `method_12()` session restore (line 1552, 1594) - `bool_1: false`

## method_10 - JSON Reader + Assembly Loader

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 1223-1360)

### Signature

```csharp
private void method_10(string string_0, bool bool_1, List<string> loadedValues)
```

### Parameters

| Param | Description |
|-------|-------------|
| `string_0` | Assembly name (key in `dictionary_6`) |
| `bool_1` | Force reload flag |
| `loadedValues` | Output list of successfully loaded assembly names |

### Logic Flow

```csharp
// 1. Already loaded check (unless force)
if (!bool_1 && loadedValues.Contains(string_0))
    return;

// 2. Get assembly info from dictionary_6 (loaded from JSON at startup)
if (!dictionary_6.TryGetValue(string_0, out Enum21 enum21))
    return;  // Not in JSON cache → silently fail

// 3. Skip if state is "disabled" (Enum21 == 2)
if (enum21 == (Enum21)2)
    return;

// 4. Mark as loaded (prevents cycles)
loadedValues.Add(string_0);

// 5. Get assembly file info from dictionary_7 (also from JSON)
if (!dictionary_7.TryGetValue(string_0, out Class278 class278))
    return;

string assemblyFile = class278.string_1;  // e.g., "BlockEditor.dll"
string pluginHostType = class278.string_0;  // e.g., "BlockEditor.ModulePluginHost"

// 6. Load assembly
Assembly assembly = Assembly.LoadFrom(Path.Combine(assembliesPath, assemblyFile));

// 7. Get PluginHostInitializator type
Type type = assembly.GetType(pluginHostType);
if (type == null)
    return;

// 8. Create PluginFactoryWrapper (tracks registrations for THIS assembly)
Class281 factoryWrapper = new Class281((PluginFactory)this);

// 9. Instantiate host and initialize
object host = Activator.CreateInstance(type);
((GInterface3)host).Initialize(factoryWrapper);
//    ↑ This calls PluginHostInitializator.GetTypes() → Activator.CreateInstance(module)
//      → Module.Initialize(factory) → scans [cmd] → factory.RegisterFunction()

// 10. Persist registered commands to dictionary_1 (global command → assembly map)
factoryWrapper.method_0(assemblyName, pluginHostType);
//    ↑ See Class281.method_0 below
```

## Class281 - PluginFactoryWrapper for Assembly Tracking

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 222-340)

### Purpose

Wraps the global `PluginFactory` (`Class273` implements `PluginFactory`) to:
1. Track which assembly registered which command
2. Write updated JSON cache after successful initialization

### Key Methods

#### RegisterFunction (line 249-256)

```csharp
public override void RegisterFunction(string name, PluginFunction function)
{
    dictionary_0[name] = function;  // Local dict for this assembly
    ((PluginFactory)this).RegisterFunction(name, function);  // Global dict
}
```

#### method_0 - Commit to Global State + Write JSON (lines 296-340)

```csharp
public void method_0(string string_0, string string_1)
{
    // string_0 = assembly name, string_1 = plugin host type name
    
    if (string_1 != null)
    {
        // 1. Register tasks (editors, settings, loaders, types, functions)
        foreach (var item in dictionary_1)  // ModelEditorInfo
            ((PluginFactory)this).RegisterTask("editors", FormatEditor(item));
        foreach (var item in dictionary_2)  // settings
            ((PluginFactory)this).RegisterTask("settings", $"{item.Key}:{item.Value}");
        foreach (var item in dictionary_3)  // loaders
            ((PluginFactory)this).RegisterTask("loader", $"{item.Key}:{item.Value}");
        foreach (var item in dictionary_5)  // types
            ((PluginFactory)this).RegisterTask("types", $"{item.Key}:{item.Value}");
        foreach (var key in dictionary_0.Keys)  // functions
            ((PluginFactory)this).RegisterTask("functions", key);

        // 2. WRITE JSON CACHE
        string assembliesDir = Path.Combine(Application.LocalUserAppDataPath, "assemblies");
        if (!Directory.Exists(assembliesDir))
            Directory.CreateDirectory(assembliesDir);
        
        string jsonPath = Path.Combine(assembliesDir, string_0 + "." + string_1 + ".json");
        JsonWriter writer = new JsonWriter(jsonPath);
        try
        {
            writer.BeginObject();
            foreach (var item in dictionary_4)  // task categories → string lists
            {
                writer.BeginArray(item.Key);
                foreach (string s in item.Value)
                    writer.AddString(s);
                writer.EndArray();
            }
            writer.EndObject();
        }
        finally
        {
            ((IDisposable)writer)?.Dispose();
        }
    }

    // 3. Commit commands to global dictionary_1 (Class276 wrapper)
    foreach (var item in dictionary_4)  // tasks
    {
        if (!dictionary_5.TryGetValue(item.Key, out var list))
        {
            list = new List<Class279>();
            dictionary_5[item.Key] = list;
        }
        foreach (string cmd in item.Value)
            list.Add(new Class279 { string_0 = cmd, string_1 = string_0 });
    }
    dictionary_4.Clear();

    // 4. Commit functions to global dictionary_1
    foreach (var item in dictionary_0)
    {
        dictionary_1[item.Key] = new Class276
        {
            string_0 = string_0,           // assembly name
            pluginFunction_0 = item.Value  // PluginFunction wrapper
        };
    }
}
```

### Class276 - Command Entry in dictionary_1

```csharp
public class Class276
{
    public string string_0;        // Assembly name (e.g., "BlockEditor")
    public PluginFunction pluginFunction_0;  // The actual command wrapper
}
```

## JSON Cache Structure

### Per-Assembly JSON File

**Location:** `%LocalAppData%\Topomatic\Robur <variant>\16.0\assemblies\<AssemblyName>.<PluginHostType>.json`

**Example:** `BlockEditor.ModulePluginHost.json`

```json
{
  "editors": [
    "ModelEditorInfo1\r\nActivator\r\nExtension\r\nTitle\r\nDescription\r\nFilter"
  ],
  "settings": ["settingKey:settingFunc"],
  "loader": ["extension:func"],
  "types": ["typeId:TypeName"],
  "functions": ["cmd1", "cmd2", "cmd3"]
}
```

### In-Memory Dictionaries (Loaded at Startup)

| Dictionary | Source | Key | Value |
|------------|--------|-----|-------|
| `dictionary_6` | JSON files | Assembly name | `Enum21` (state: 0=loaded, 1=?, 2=disabled) |
| `dictionary_7` | JSON files | Assembly name | `Class278 { string_0=PluginHostType, string_1=AssemblyFile }` |
| `dictionary_4` | Built during init | Task category | `List<string>` (task entries) |
| `dictionary_0` | Built during init | Command name | `PluginFunction` (local to assembly) |
| `dictionary_1` | Global | Command name | `Class276 { assemblyName, PluginFunction }` |
| `dictionary_5` | Global | Task category | `List<Class279 { command, assemblyName }>` |

## Startup Loading (method_9)

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 1116-1150)

```csharp
public void method_9(string[] string_0)  // string_0 = .plugin files to process
{
    // 1. Parse .plugin manifests → populate dictionary_6, dictionary_7
    foreach (string pluginFile in string_0)
    {
        // ... JSON parsing of .plugin → assemblies section
        // dictionary_6[assemblyName] = state
        // dictionary_7[assemblyName] = Class278 { PluginHostType, AssemblyFile }
    }

    // 2. Load assemblies marked as "auto-load" (state != 2)
    foreach (var item in dictionary_6)
    {
        if (item.Value != (Enum21)2)  // Not disabled
        {
            method_11(item.Key, bool_1: false);  // Lazy load (but at startup)
        }
    }
}
```

## Session Restore (method_12)

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 1542-1555)

```csharp
public void method_12()
{
    Dictionary<string, Enum21> dictionary = new Dictionary<string, Enum21>(dictionary_6);
    foreach (KeyValuePair<string, Enum21> item in dictionary)
    {
        if (item.Value != (Enum21)2)  // Not disabled
        {
            try
            {
                method_11(item.Key, bool_1: false);
            }
            catch (Exception)
            {
            }
        }
    }
}
```

**Called when:** Project opened, to restore plugin state for that project.

## Key Findings for MCP

| Aspect | Implication |
|--------|-------------|
| **First Execute is slow** | Triggers assembly load + JSON parse + reflection scan |
| **Subsequent Executes are fast** | Direct dictionary lookup + delegate invoke |
| **JSON is source of truth** | `dictionary_6`/`dictionary_7` loaded once at startup from JSON files |
| **`clearcache` deletes JSON** | Forces re-scan of `.plugin` manifests on next startup |
| **Force reload** | `method_11(name, true)` - used by `InvokeAction`, not `Execute` |
| **No async** | All synchronous, blocks UI thread during load |
| **Error handling** | Failed loads caught silently in `method_12`; `Execute` throws `ArgumentException` if still not found |

## MCP Strategy

1. **Read JSON cache directly** for command registry (bypass lazy load for discovery)
2. **Pre-load assemblies** if needed via `method_11(name, false)` equivalent
3. **Handle first-call latency** - consider warming up critical commands
4. **Monitor `assembly_loaded` broadcast** for dynamic plugin loading