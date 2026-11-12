# T1: PluginManager.Execute() API Analysis

## Public Interface (PluginManager abstract class)

**File:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginManager.cs`

```csharp
public abstract class PluginManager
{
    // Primary signature - executes command by UID with arguments
    public abstract object Execute(string uid, object[] args);

    // Convenience overload - no arguments
    public object Execute(string uid) => this.Execute(uid, (object[]) null);

    // Broadcast to multiple plugins
    public abstract void Broadcast(string uid, string[] registers, object[] args);

    // Menu generation
    public void GenerateMenu(string uid, string[] registers, MenuAction root)
    {
        this.GenerateMenu(uid, registers, (string[]) null, root);
    }
    public abstract void GenerateMenu(string uid, string[] registers, string[] ctx, MenuAction root);

    // Task registry
    public abstract KeyValuePair<string, string>[] GetTasks(string uid);

    // Invoke action from .plugin manifest
    public abstract void InvokeAction(string uid, string plugin);
}
```

## Implementation (Class273 - internal PluginManager)

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 573-610)

```csharp
public override object Execute(string uid, object[] args)
{
    Class276 value = null;
    lock (this)
    {
        if (!dictionary_1.TryGetValue(uid, out value))
        {
            value = null;
        }
    }
    if (value != null && value.pluginFunction_0 != null)
    {
        try
        {
            return value.pluginFunction_0.Execute(args);
        }
        catch (ResourceLockedException ex)
        {
            throw new MessageException(ex.Message);
        }
        catch (MessageException ex)
        {
            throw ex;
        }
        catch (OperationCanceledException ex)
        {
            throw ex;
        }
        catch (Exception exception_)
        {
            throw new Exception0(uid, args, exception_);
        }
    }
    throw new ArgumentException($"Function '{uid}' not found.");
}
```

### Key Characteristics

| Aspect | Detail |
|--------|--------|
| **Thread Safety** | `lock (this)` on dictionary lookup |
| **Return Type** | `object` - caller must cast |
| **Arguments** | `object[] args` - null allowed (treated as empty) |
| **Not Found** | Throws `ArgumentException` with message |
| **Wrapping** | Most exceptions wrapped in `Exception0` (includes uid + args) |
| **Special Exceptions** | `ResourceLockedException` → `MessageException`; `MessageException` and `OperationCanceledException` rethrown as-is |

## Call Chain

```
ApplicationHost.Current.Plugins.Execute("uid", args[])
    ↓
PluginManager.Execute(string uid, object[] args)  [Class273]
    ↓
dictionary_1[uid] → Class276 { string_0 (assembly), pluginFunction_0 }
    ↓
PluginFunction.Execute(object[] args)  [Class22 : PluginFunction]
    ↓
Class22.Execute(args)
    ├─ ActivateWindow(ValidateWindow(cmd, window))
    ├─ BeforeExecute(cmd, args) → bool (false = cancel, returns false)
    ├─ MethodInfo.GetParameters() inspection
    ├─ MethodInfo.Invoke(this, args) with parameter adaptation
    └─ TargetInvocationException → unwrap InnerException
```

## Parameter Adaptation (Class22.Execute)

**File:** `Tools/Decomp/.../PluginInitializator.cs` (lines 94-115)

```csharp
public override object Execute(object[] args)
{
    // 1. Window activation/validation
    this.pluginInitializator_0.ActivateWindow(
        w => this.pluginInitializator_0.ValidateWindow(this.string_0, w));
    
    // 2. Pre-execution hook
    if (!this.pluginInitializator_0.BeforeExecute(this.string_0, args))
        return (object) false;  // <-- Returns boxed false on cancel
    
    // 3. Parameter inspection & adaptation
    ParameterInfo[] parameters = this.methodInfo_0.GetParameters();
    try
    {
        if (parameters == null || parameters.Length == 0)
            return this.methodInfo_0.Invoke(this.pluginInitializator_0, null);
        
        if (parameters.Length != 1)
            return this.methodInfo_0.Invoke(this.pluginInitializator_0, args);
        
        if (parameters[0].ParameterType != typeof(object[]))
            return this.methodInfo_0.Invoke(this.pluginInitializator_0, args);
        
        // Single object[] parameter - wrap args array
        return this.methodInfo_0.Invoke(this.pluginInitializator_0, 
            new object[1] { (object) args });
    }
    catch (TargetInvocationException ex)
    {
        if (ex.InnerException != null)
            throw ex.InnerException;  // Unwrap for caller
        throw ex;
    }
}
```

### Supported Command Signatures

| Signature | Example | Adaptation |
|-----------|---------|------------|
| `void Cmd()` | `[cmd("x")] void X()` | `Invoke(obj, null)` |
| `void Cmd(object[] args)` | `[cmd("x")] void X(object[] args)` | `Invoke(obj, args)` |
| `T Cmd(object[] args)` | `[cmd("x")] object X(object[] args)` | `Invoke(obj, args)` |
| `void Cmd(string prms)` | `[cmd("x")] void X(string prms)` | `Invoke(obj, args)` — args passed directly |
| `void Cmd(SpecialType t)` | `[cmd("x")] void X(TemplateProcessor t)` | `Invoke(obj, args)` — args passed directly |

> **Critical:** The adapter only wraps into `new object[] { args }` when the method has **exactly one parameter of type `object[]`**. All other signatures receive `args` directly.

## Exception Types Thrown to Caller

| Exception | When |
|-----------|------|
| `ArgumentException` | Command UID not registered |
| `Exception0` | Any unhandled exception from command (wraps uid + args + inner) |
| `MessageException` | Resource locked or explicitly thrown by command |
| `OperationCanceledException` | User cancelled operation |
| `TargetInvocationException` | Only if InnerException is null (rare) |

## Exception0 Structure

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 106-125)

```csharp
public class Exception0 : Exception
{
    public Exception0(string string_0, object[] object_0, Exception exception_0)
        : base(smethod_0(string_0, object_0, exception_0), null)
    { }

    private static string smethod_0(string string_0, object[] object_0, Exception exception_0)
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("Plugin executing exception:");
        sb.Append("uid: ").AppendLine(string_0);
        if (object_0 != null)
        {
            for (int i = 0; i < object_0.Length; i++)
            {
                sb.Append(i + 1).Append("): ");
                sb.AppendLine(object_0[i]?.ToString() ?? "null");
            }
        }
        sb.AppendLine(exception_0.ToString());
        return sb.ToString();
    }
}
```

**Message format:**
```
Plugin executing exception:
uid: command_name
1): arg1_value
2): arg2_value
...
System.Exception: Original exception message
   at Original.Stack.Trace
```

## Return Value Conventions

| Command Returns | Execute() Returns | Caller Sees |
|-----------------|-------------------|-------------|
| `void` | `null` | `null` |
| `bool` (from `BeforeExecute` returning false) | `false` (boxed) | `(object)false` |
| `T` (any type) | `T` (boxed if value type) | `object` - cast required |
| `Exception` thrown | Never returns | Exception propagates |

> **Note:** Commands returning `bool` from `BeforeExecute=false` are indistinguishable from commands that explicitly `return false;`. Caller must know command contract.

## Usage Patterns in Examples

```csharp
// Fire-and-forget (return ignored)
ApplicationHost.Current.Plugins.Execute("mkitem", new object[] { folder, "pointsmodel" });

// With return value
var name = ApplicationHost.Current.Plugins.Execute("getname", new object[] { m }) as string;

// No args
ApplicationHost.Current.Plugins.Execute("some_command");
```

## Summary for MCP Integration

1. **Call via** `ApplicationHost.Current.Plugins.Execute(uid, args)`
2. **Pass** `object[]` (can be `null` for no args)
3. **Expect** `object` return - cast to expected type
4. **Catch** `ArgumentException` (not found), `Exception0` (execution error), `MessageException` (user-facing), `OperationCanceledException`
5. **Thread** - Must be called from UI thread (uses `ApplicationHost.Current`, `CadView`, window activation)
5. **Parameter adaptation** is automatic but limited - prefer `object[] args` or `string prms` signatures for MCP commands