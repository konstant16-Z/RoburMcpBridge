# T5: Session Restore - method_12()

## Overview

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 1542-1555)

```csharp
public void method_12()
{
    Dictionary<string, Enum21> dictionary = new Dictionary<string, Enum21>(dictionary_6);
    foreach (KeyValuePair<string, Enum21> item in dictionary)
    {
        if (item.Value != (Enum21)2)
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

## dictionary_6 - Assembly Load States

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (around line 1179)

```csharp
switch (item.Value.method_6())
{
    case (Enum21)0:
        // Not loaded yet
        break;
    case (Enum21)1:
        // Loading/loaded successfully
        break;
    case (Enum21)2:
        // Failed/Disabled - SKIP in method_12()
        break;
}
```

### Enum21 Values (inferred)

| Value | Name | Meaning |
|-------|------|---------|
| 0 | `NotLoaded` | Assembly not yet loaded (lazy) |
| 1 | `Loaded` | Assembly loaded, commands registered |
| 2 | `Failed` / `Disabled` | Load failed or explicitly disabled |

## method_12() Logic

```csharp
public void method_12()
{
    // Snapshot current load states
    var snapshot = new Dictionary<string, Enum21>(dictionary_6);
    
    foreach (var item in snapshot)
    {
        // ONLY restore assemblies that were NOT failed (state != 2)
        if (item.Value != (Enum21)2)
        {
            try
            {
                // Trigger lazy load for this assembly
                method_11(item.Key, bool_1: false);
            }
            catch (Exception)
            {
                // Swallow ALL exceptions - continue with other assemblies
            }
        }
    }
}
```

**Key behaviors:**
1. **Snapshots first** - iterates over copy, not live dictionary
2. **Skips failed assemblies** - state 2 assemblies not retried
3. **Silent failures** - any exception during restore is caught and ignored
4. **Calls method_11(assemblyName, false)** - normal lazy load path

## When Is method_12() Called?

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` - search for calls to method_12()

```csharp
// In Class273, searching for method_12() calls...
// Found in: Class139 (main form/command handler) 
// Likely called during: Project open, Application startup completion
```

**Typical call sites (inferred):**
- After `ApplicationHost.Current` is fully initialized
- When a project is opened/activated
- When "restore session" or similar UI action triggered
- Not called on fresh startup (first run loads via method_9)

## Session Restore Flow

```
Application Start
    ↓
method_9(pluginPaths[]) - initial plugin discovery
    ↓
For each plugin:
    method_11(name, false) - attempt load
    → On success: state = 1, commands in dictionary_1
    → On fail: state = 2, commands NOT in dictionary_1
    ↓
[User works...]
    ↓
Project Open / Session Restore
    ↓
method_12()
    ↓
For each plugin with state != 2:
    method_11(name, false) - re-attempt load
    → Re-registers commands if JSON cache valid
    → Updates state to 1
    ↓
Commands available again
```

## JSON Cache Role in Restore

**method_11()** (lines 1526-1540) reads JSON cache:

```csharp
private void method_11(string string_0, bool bool_1)
{
    List<string> list = new List<string>();
    try
    {
        method_10(string_0, bool_1, list);  // ← Reads JSON, queues assembly loads
    }
    finally
    {
        foreach (string text in list)
        {
            ((PluginManager)this).Broadcast("assembly_loaded", 
                new string[1] { text }, new object[1] { text });
        }
    }
}
```

**method_10()** reads the `.json` file written by `Class281.method_0()` and re-registers:
- Functions → `dictionary_0` → `dictionary_1` (Class276 wrappers)
- Types → `dictionary_5`
- Loaders, Editors, Settings, Tasks

**Result:** Commands become available WITHOUT re-running `PluginInitializator.Initialize()`

## MCP Implications

### For MCP Session Management

| Scenario | Behavior | MCP Action |
|----------|----------|------------|
| Fresh Robur start | method_9 → method_11 per plugin | Wait for initialization |
| Robur restart (same variant) | method_12() auto-runs on project open | Commands may appear asynchronously |
| Variant switch (road→rail) | Different `assemblies/` folder | New cache, full method_9 |
| cleacache command | Deletes `assemblies/` folder | Next start = fresh method_9 |

### Detecting Restored Commands

```csharp
// Commands from JSON cache have NO PluginInitializator instance
// Class276.pluginFunction_0 is still valid but:
// - Class22.pluginInitializator_0 may be stale or null
// - BeforeExecute/ValidateWindow may not work correctly

// Safe check:
var exists = ApplicationHost.Current.Plugins is PluginManager pm 
    && pm.method_3("command_name");  // Checks dictionary_1
```

### Command Availability Timing

```csharp
// Don't assume commands available immediately after Robur start
// Wait for: method_12() completion OR explicit method_11()

// Polling approach:
for (int i = 0; i < 30; i++)  // 30 seconds max
{
    if (PluginExists("my_cmd")) break;
    await Task.Delay(1000);
}
```

### Variant Isolation

```
%LocalAppData%\Topomatic\Robur road\16.0\assemblies\*.json   ← Road variant
%LocalAppData%\Topomatic\Robur rail\16.0\assemblies\*.json   ← Rail variant  
%LocalAppData%\Topomatic\Robur pipes\16.0\assemblies\*.json  ← Pipes variant
```

**Each variant has independent cache** - method_12() only restores for CURRENT variant.

## Method_13() - Project Settings Restore

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 1557-1590)

```csharp
public void method_13(Project project_0, bool bool_1)
{
    HashSet<string> hashSet = (bool_1 ? new HashSet<string>() : null);
    foreach (KeyValuePair<string, Class278> item in dictionary_7)
    {
        if (project_0.Settings.ContainsKey(item.Key)) continue;
        
        string text = item.Value.string_1;
        if (text != null && dictionary_6.TryGetValue(text, out var value) 
            && value == (Enum21)2)
        {
            text = null;  // Assembly failed - skip
        }
        
        if (text == null)
        {
            // Execute settings provider command
            object obj = ((PluginManager)this).Execute(item.Value.string_0, 
                new object[1] { project_0 });
            if (obj != null && !project_0.Settings.ContainsKey(item.Key))
                project_0.Settings[item.Key] = obj;
        }
        else if (bool_1)
        {
            hashSet.Add(text);  // Defer assembly load
        }
    }
    
    if (!bool_1) return;
    
    // Load deferred assemblies
    foreach (string item2 in hashSet)
        method_11(item2, bool_1: false);
}
```

**Project settings restore** - loads per-project settings, may trigger assembly loads.

## Summary

| Aspect | Detail |
|--------|--------|
| **Trigger** | Project open / session restore (not fresh start) |
| **Scope** | Only assemblies with state != 2 (Failed) |
| **Mechanism** | Reads JSON cache via method_10 → method_11 |
| **Errors** | Silent (caught and ignored) |
| **Commands** | Re-registered from JSON, no re-Initialize() |
| **Variant** | Per-variant independent cache |
| **Timing** | Asynchronous (BeginInvoke in method_4) |
