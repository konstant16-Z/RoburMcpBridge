# T6: InvokeAction & Broadcast

## InvokeAction

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 1023-1030)

```csharp
public override void InvokeAction(string uid, string plugin)
{
    Class236 @class = method_5(uid, out var string_, ref plugin, bool_1: true);
    if (@class != null)
    {
        method_4(@class, string_, plugin, bool_1: true);
    }
    // Silent no-op if action not found
}
```

### method_5() - Action Lookup

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 1032-1058)

```csharp
public Class236 method_5(string string_0, out string[] string_1, ref string string_2, bool bool_1)
{
    string_0 = Class226.smethod_16(string_0, out string_1);
    if (string_2 != null && dictionary_0.TryGetValue(string_2, out var value) 
        && value.method_27().TryGetValue(string_0, out var value2))
    {
        return value2;
    }
    int num = string_0.IndexOf('.');
    if (num < 0)
    {
        foreach (Class232 value3 in dictionary_0.Values)
        {
            if (value3.method_27().TryGetValue(string_0, out value2))
                return value2;
        }
        return null;
    }
    string_2 = string_0.Substring(0, num);
    string_0 = string_0.Substring(num + 1);
    if (dictionary_0.TryGetValue(string_2, out value) 
        && value.method_27().TryGetValue(string_0, out value2))
    {
        return value2;
    }
    return null;
}
```

**Key points:**
- Parses `"plugin.action"` format (splits on '.')
- Searches `dictionary_0` (Class232 = loaded assembly/module)
- `method_27()` returns `IDictionary<string, Class236>` - actions dictionary
- Falls back to global search if no plugin prefix
- Returns `Class236` (action metadata) or null

### method_4() - Action Execution

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 950-1022)

```csharp
public void method_4(Class236 class236_0, string[] string_0, string string_1, bool bool_1)
{
    Action action = delegate
    {
        string string_2 = class236_0.method_1();
        DieselEngine dieselEngine_ = new DieselEngine();
        if (Class226.smethod_0(dieselEngine_, ref string_2, string_0, string_1))
        {
            string_2 = Class226.smethod_16(string_2, out var string_3);
            if (!string.IsNullOrEmpty(string_2))
            {
                object[] array = string_3 == null ? null : 
                    string_3.Select(s => (object)s).ToArray();
                
                if (string_2[0] == '@')
                {
                    // @ = run once, queue if busy
                    try { ((PluginManager)this).Execute(string_2.Substring(1), array); }
                    catch (ResourceLockedException ex) { MessageDlg.Show(ex.Message); }
                    catch (MessageException ex) { MessageDlg.Show(ex.Message); }
                    ((PluginManager)this).Execute("updategui");
                }
                else
                {
                    Class274 item = new Class274 { ... };
                    if (class274_0 == null)  // class274_0 = current running action
                    {
                        try
                        {
                            CadView.TerminateActions(false);
                            class274_0 = item;
                            if (string_2[0] == '#') string_2 = string_2.Substring(1);
                            ((PluginManager)this).Execute(string_2, array);
                        }
                        catch (ResourceLockedException ex) { MessageDlg.Show(ex.Message); }
                        catch (MessageException ex) { MessageDlg.Show(ex.Message); }
                        catch (OperationCanceledException) { }
                        finally { class274_0 = null; }
                        // ... frame handling ...
                        ((PluginManager)this).Execute("updategui");
                        // Process queued actions
                    }
                    else
                    {
                        // Queue for later
                        list_1.Add(item);
                        if (string_2[0] != '#') CadView.TerminateActions(true);
                    }
                }
            }
        }
    };
    IMainForm mainForm = ApplicationHost.Current.MainForm;
    if (mainForm != null) mainForm.BeginInvoke((Delegate)action);
}
```

### Action Prefixes

| Prefix | Meaning | Behavior |
|--------|---------|----------|
| `@` | Run once | Executes immediately, shows dialog on error, runs `updategui` after |
| `#` | Modal/blocking | Strips `#`, runs in current action slot, queues others |
| (none) | Normal | Runs in action slot, queues if another action running |

### Action Queue System

- `class274_0` = currently executing action (single-threaded)
- `list_1` = queue of pending actions
- `@` prefix bypasses queue (runs immediately but still on UI thread via BeginInvoke)
- `#` prefix runs in action slot (replaces current if any?)
- Normal actions queue behind `class274_0`

---

## Broadcast

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 614-660)

```csharp
public override void Broadcast(string uid, string[] registers, object[] args)
{
    List<Class239> list = new List<Class239>();
    foreach (Class232 value2 in dictionary_0.Values)
    {
        if (value2.method_30().TryGetValue(uid, out var value))
        {
            list.AddRange(value);
        }
    }
    if (list.Count <= 0) return;
    
    DieselEngine dieselEngine_ = new DieselEngine();
    list.Sort((a, b) => -a.method_1().CompareTo(b.method_1()));  // Priority desc
    
    foreach (Class239 item in list)
    {
        string[] array = item.method_2();
        if (array == null) continue;
        for (int num = 0; num < array.Length; num++)
        {
            string string_ = array[num];
            if (Class226.smethod_0(dieselEngine_, ref string_, registers, 
                item.method_0().method_19()) && !string.IsNullOrEmpty(string_))
            {
                try
                {
                    ((PluginManager)this).Execute(string_, args);
                }
                catch (Exception ex)
                {
                    LogWriter val = new LogWriter(
                        new TaskIdentity("Broadcast", new object[1] { array[num] }),
                        (ILoggerListener)(object)Logger.Current);
                    val.Clear();
                    val.Write($"Broadcast execution error '{array[num]}' '{ex.Message}'", (TaskLevel)0);
                }
            }
        }
    }
}
```

### Broadcast Data Structures

- `dictionary_0` - loaded assemblies (Class232)
- `method_30()` returns `IDictionary<string, IList<Class239>>` - broadcast handlers by UID
- `Class239` - broadcast handler entry
  - `method_0()` → parent Class232 (assembly)
  - `method_1()` → priority (int, higher = first)
  - `method_2()` → string[] of command UIDs to execute

### Broadcast Flow

```
Broadcast("my_event", registers, args)
    ↓
Collect all Class239 from all assemblies where key == "my_event"
    ↓
Sort by priority DESC (highest first)
    ↓
For each handler:
    For each command UID in handler's command list:
        Evaluate condition via Class226.smethod_0(dieselEngine, ref cmd, registers, context)
        If condition true and cmd not empty:
            Execute(cmd, args)  // ← Errors logged, not thrown
```

### Condition Evaluation

`Class226.smethod_0()` evaluates a Diesel expression (Robur's expression language):
- `registers` - string[] of register names/values
- `context` - additional context from `method_19()` of parent assembly
- Returns `bool` - whether to execute the command

### Broadcast Error Handling

- **Individual command errors are LOGGED only** (TaskLevel 0 = Info)
- **Broadcast continues** after failed command
- **No exception propagation** to caller

### Broadcast vs Execute

| Aspect | Execute() | Broadcast() |
|--------|-----------|-------------|
| Target | Single command UID | Multiple commands via event UID |
| Arguments | Passed directly | Same args to all commands |
| Errors | Thrown (Exception0, etc.) | Logged, suppressed |
| Return value | Object | void |
| Sync/Async | Synchronous | Synchronous (but on UI thread) |
| Conditions | None | Diesel expressions per handler |

---

## MCP Integration Notes

### Calling InvokeAction from MCP

```csharp
// InvokeAction is for UI-triggered actions (buttons, menu items)
// It runs on UI thread via BeginInvoke
ApplicationHost.Current.Plugins.InvokeAction("plugin.action_name", "plugin_id");
// Returns void, errors shown via MessageDlg
```

### Calling Broadcast from MCP

```csharp
// Broadcast for event-driven architecture
ApplicationHost.Current.Plugins.Broadcast("project_opened", 
    new[] { "project_path" }, 
    new object[] { projectPath });
// Fire-and-forget, errors logged
```

### Subscribing to Broadcast (Plugin Side)

In `.plugin` manifest:
```json
{
  "broadcasts": {
    "my_custom_event": {
      "priority": 100,
      "commands": ["my_plugin.handle_event"]
    }
  }
}
```

Or via `PluginFactory.RegisterTask("broadcast", ...)` - need to verify format.

### Thread Safety

Both `InvokeAction` and `Broadcast` marshal to UI thread via `MainForm.BeginInvoke()`:
- Safe to call from background threads
- Execution is asynchronous (returns before action runs)
- No direct way to await completion

### Testing Commands via Broadcast

```csharp
// Can use broadcast to test command chains
ApplicationHost.Current.Plugins.Broadcast("test_event", 
    new string[0], new object[0]);
```
