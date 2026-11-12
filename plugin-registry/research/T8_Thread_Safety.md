# T8: Lazy Init Thread Safety

## Execution Context

**All plugin commands execute on UI thread.**

Evidence:
1. `method_4()` (action execution) → `MainForm.BeginInvoke(action)`
2. `method_1()` / `method_2()` (menu handlers) → called from UI events
3. `PluginInitializator.Class22.Execute()` → called from `PluginManager.Execute()`
4. `ApplicationHost.Current.MainForm.BeginInvoke` used throughout

## PluginManager.Execute() Thread Safety

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 573-610)

```csharp
public override object Execute(string uid, object[] args)
{
    Class276 value = null;
    lock (this)  // ← LOCK on PluginManager instance
    {
        if (!dictionary_1.TryGetValue(uid, out value))
            value = null;
    }
    
    if (value != null && value.pluginFunction_0 != null)
    {
        try
        {
            return value.pluginFunction_0.Execute(args);
        }
        catch (ResourceLockedException ex) { throw new MessageException(ex.Message); }
        catch (MessageException ex) { throw ex; }
        catch (OperationCanceledException ex) { throw ex; }
        catch (Exception exception_) 
        { 
            throw new Exception0(uid, args, exception_); 
        }
    }
    throw new ArgumentException($"Function '{uid}' not found.");
}
```

### Lock Analysis

- **Lock scope:** Only around dictionary lookup (`dictionary_1.TryGetValue`)
- **Lock released:** Before `pluginFunction_0.Execute(args)`
- **Lock object:** `this` (PluginManager = Class273 instance)
- **No lock during execution** - command runs without PluginManager lock

### Implications

| Scenario | Safe? | Notes |
|----------|-------|-------|
| Concurrent Execute() same UID | ⚠️ | Command itself must be thread-safe |
| Concurrent Execute() different UID | ✅ | Different Class22 instances |
| Execute() during lazy init | ⚠️ | Race: lazy init may not complete |
| Execute() from background thread | ❌ | **Command runs on caller's thread!** |

### Critical Finding: Execute() Does NOT Marshal to UI Thread

```csharp
// PluginManager.Execute() - NO BeginInvoke!
public override object Execute(string uid, object[] args)
{
    // ... lookup ...
    return value.pluginFunction_0.Execute(args);  // Runs on CALLER'S THREAD
}
```

**But** `PluginInitializator.Class22.Execute()` calls:
```csharp
public override object Execute(object[] args)
{
    this.pluginInitializator_0.ActivateWindow(...);  // Uses ApplicationHost.Current
    if (!this.pluginInitializator_0.BeforeExecute(...)) return false;
    // ... MethodInfo.Invoke on pluginInitializator_0 (Module instance) ...
}
```

And `Module` (user plugin) typically accesses:
- `ApplicationHost.Current.ActiveProject`
- `ApplicationHost.Current.CadView`
- UI controls

**All of which require UI thread.**

### Where Marshaling Happens

1. **Menu actions** → `method_4()` → `MainForm.BeginInvoke()`
2. **Broadcast** → synchronous but called from UI handlers
3. **InvokeAction** → `MainForm.BeginInvoke()`
4. **Direct Execute()** → **NO marshaling!**

### Race Condition: Lazy Init + Execute

**Scenario:**
```
Thread A (UI):    User clicks menu → GenerateMenu → Execute("cmd")
Thread B (BG):    MCP calls Execute("cmd")

Timeline:
1. Thread A: dictionary_1.TryGetValue("cmd") → null
2. Thread B: dictionary_1.TryGetValue("cmd") → null
3. Thread A: method_11() starts loading assembly
4. Thread B: method_11() starts loading assembly (DUPLICATE!)
5. Thread A: writes JSON, registers in dictionary_1
6. Thread B: writes JSON (overwrites), registers (overwrites)
7. Thread A: executes command
8. Thread B: executes command
```

**Lock in method_11()?** Let's check:

```csharp
private void method_11(string string_0, bool bool_1)
{
    List<string> list = new List<string>();
    try
    {
        method_10(string_0, bool_1, list);  // NO LOCK!
    }
    finally
    {
        for (int i = 0; i < list.Count; i++)
        {
            ((PluginManager)this).Broadcast("assembly_loaded", ...);
        }
    }
}
```

**NO LOCK in method_11()!** Only `method_9()` (initial load) has no lock either.

### Dictionary Initialization (method_9)

```csharp
public void method_9(string[] string_0)
{
    // Called once at startup
    foreach (string item in string_0)  // plugin keys from .plugin files
    {
        method_11(item, bool_1: false);
    }
}
```

### Thread-Safe Pattern for MCP

```csharp
public class RoburCommandExecutor
{
    private readonly PluginManager _pluginManager;
    private readonly IMainForm _mainForm;
    
    public RoburCommandExecutor()
    {
        _pluginManager = (PluginManager)ApplicationHost.Current.Plugins;
        _mainForm = ApplicationHost.Current.MainForm;
    }
    
    public Task<T> ExecuteAsync<T>(string command, object[] args = null)
    {
        var tcs = new TaskCompletionSource<T>();
        
        _mainForm.BeginInvoke((Action)(() =>
        {
            try
            {
                var result = _pluginManager.Execute(command, args);
                tcs.SetResult((T)result);
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        }));
        
        return tcs.Task;
    }
    
    public T Execute<T>(string command, object[] args = null)
    {
        // If already on UI thread, execute directly
        if (_mainForm.InvokeRequired)
        {
            return ExecuteAsync<T>(command, args).GetAwaiter().GetResult();
        }
        else
        {
            return (T)_pluginManager.Execute(command, args);
        }
    }
}
```

### Thread Safety Summary

| Component | Thread-Safe? | Mechanism |
|-----------|--------------|-----------|
| `dictionary_1` (commands) | ✅ Read | `lock(this)` on read |
| `dictionary_1` (commands) | ⚠️ Write | Only during init (single-threaded) |
| `method_11` (lazy load) | ❌ | No lock, duplicate loads possible |
| `PluginFunction.Execute` | ❌ | Runs on caller's thread |
| `Class22.Execute` | ❌ | Assumes UI thread |
| `MainForm.BeginInvoke` | ✅ | Marshals to UI thread |

### Recommendations for MCP

1. **Always marshal to UI thread** before calling `Execute()`
2. **Use `MainForm.InvokeRequired` + `BeginInvoke`** pattern
3. **Don't call Execute() concurrently** for same command
4. **Lazy init is not thread-safe** - ensure single-threaded startup
5. **Background thread = use `ExecuteAsync` wrapper**

### Testing Thread Safety

```csharp
// Test: concurrent Execute from background threads
Parallel.For(0, 100, i => 
{
    try 
    {
        ApplicationHost.Current.Plugins.Execute("test_cmd", new object[] { i });
    }
    catch (Exception ex)
    {
        // Expected: cross-thread UI access exceptions
        Console.WriteLine($"Thread {i}: {ex.GetType().Name}");
    }
});
```

Expected: Most will fail with cross-thread exceptions unless command is pure logic.

### Fix for Thread Safety (if modifying Robur)

```csharp
// In PluginManager.Execute():
public override object Execute(string uid, object[] args)
{
    // Marshal to UI thread if needed
    var mainForm = ApplicationHost.Current.MainForm;
    if (mainForm != null && mainForm.InvokeRequired)
    {
        var tcs = new TaskCompletionSource<object>();
        mainForm.BeginInvoke((Action)(() =>
        {
            try { tcs.SetResult(ExecuteInternal(uid, args)); }
            catch (Exception ex) { tcs.SetException(ex); }
        }));
        return tcs.Task.Result;  // Blocks caller until done
    }
    return ExecuteInternal(uid, args);
}
```
