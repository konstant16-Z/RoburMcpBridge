# T4: Error Handling & Exception0

## Exception0 - Primary Error Wrapper

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 106-125)

```csharp
public class Exception0 : Exception
{
    public Exception0(string string_0, object[] object_0, Exception exception_0)
        : base(smethod_0(string_0, object_0, exception_0), null)
    {
    }

    private static string smethod_0(string string_0, object[] object_0, Exception exception_0)
    {
        StringBuilder stringBuilder = new StringBuilder();
        stringBuilder.AppendLine("Plugin executing exception:");
        stringBuilder.Append("uid: ");
        stringBuilder.AppendLine(string_0);
        if (object_0 != null)
        {
            for (int i = 0; i < object_0.Length; i++)
            {
                stringBuilder.Append(i + 1);
                stringBuilder.Append("): ");
                if (object_0[i] != null)
                    stringBuilder.AppendLine(object_0[i].ToString());
                else
                    stringBuilder.AppendLine("null");
            }
        }
        stringBuilder.AppendLine(exception_0.ToString());
        return stringBuilder.ToString();
    }
}
```

## Exception Hierarchy in Execute()

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 573-610)

```csharp
public override object Execute(string uid, object[] args)
{
    Class276 value = null;
    lock (this)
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
        catch (ResourceLockedException ex)
        {
            throw new MessageException(ex.Message);
        }
        catch (MessageException ex)
        {
            throw ex;  // Re-throw unchanged
        }
        catch (OperationCanceledException ex)
        {
            throw ex;  // Re-throw unchanged
        }
        catch (Exception exception_)
        {
            throw new Exception0(uid, args, exception_);  // ← ALL OTHERS WRAPPED
        }
    }
    throw new ArgumentException($"Function '{uid}' not found.");
}
```

## Exception Categories

| Exception Type | Source | Handling | MCP Visible As |
|----------------|--------|----------|----------------|
| `ArgumentException` | Command not in `dictionary_1` | Thrown immediately | Command not found |
| `ResourceLockedException` | File/project locked | Wrapped → `MessageException` | User-facing message |
| `MessageException` | Business logic error | Re-thrown unchanged | User-facing message |
| `OperationCanceledException` | User cancelled | Re-thrown unchanged | Cancellation signal |
| `TargetInvocationException` | Command method threw | Unwrapped in `Class22` | Original exception |
| **Any other** | Unexpected error | **Wrapped in `Exception0`** | **`Exception0` with full context** |

## Exception0 Message Format

```
Plugin executing exception:
uid: my_command
1): arg1_value
2): arg2_value
System.NullReferenceException: Object reference not set to an instance of an object.
   at MyPlugin.Module.MyCmd(Object[] args) in Module.cs:line 42
```

**Key properties for MCP:**
- `uid` - command name that failed
- Full args dump (indexed 1-based)
- Full stack trace of original exception
- `InnerException` is **null** (base constructor passes `null`)

## Class22 Exception Handling (Command Method Level)

**File:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs` (lines 108-115)

```csharp
try
{
    return this.methodInfo_0.Invoke(this.pluginInitializator_0, adaptedArgs);
}
catch (TargetInvocationException ex)
{
    if (ex.InnerException != null)
        throw ex.InnerException;  // ← Unwraps TargetInvocationException
    throw ex;
}
```

**Result:** Command method exceptions bubble up as their **original type**, not `TargetInvocationException`.

## Broadcast Error Handling

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 614-660)

```csharp
public override void Broadcast(string uid, string[] registers, object[] args)
{
    // ... builds list of handlers ...
    foreach (Class239 item in list)
    {
        // ... evaluates conditions ...
        try
        {
            ((PluginManager)this).Execute(string_, args);  // ← Can throw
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
```

**Broadcast errors are LOGGED, not thrown** - one handler failure doesn't stop others.

## Menu Action Error Handling

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 950-1020, in `method_4`)

```csharp
try
{
    ((PluginManager)this).Execute(string_2, array);
}
catch (ResourceLockedException ex)
{
    MessageDlg.Show(ex.Message, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
}
catch (MessageException ex)
{
    MessageDlg.Show(ex.Message, MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
}
catch (OperationCanceledException)
{
    // Silent
}
finally
{
    // Cleanup
}
((PluginManager)this).Execute("updategui");
```

**Menu actions show dialogs** - UI-friendly error presentation.

## InvokeAction Error Handling

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 1023-1030)

```csharp
public override void InvokeAction(string uid, string plugin)
{
    Class236 @class = method_5(uid, out var string_, ref plugin, bool_1: true);
    if (@class != null)
    {
        method_4(@class, string_, plugin, bool_1: true);  // ← Uses method_4 (has dialogs)
    }
    // Silent if action not found
}
```

## MCP Error Handling Strategy

### Catching Execute() Errors

```csharp
try
{
    var result = ApplicationHost.Current.Plugins.Execute("my_cmd", args);
}
catch (ArgumentException ex) when (ex.Message.Contains("not found"))
{
    // Command doesn't exist (not loaded or typo)
}
catch (MessageException ex)
{
    // Business logic error - user-facing message
    // ex.Message is localized user message
}
catch (OperationCanceledException)
{
    // User cancelled or operation cancelled
}
catch (Exception0 ex)
{
    // Unexpected error - full diagnostic info in ex.Message
    // Parse: ex.Message contains uid, args, stack trace
    // Original exception: ex.GetBaseException() may help
}
catch (Exception ex)
{
    // Should not happen (all wrapped), but safety net
}
```

### Distinguishing Error Types

```csharp
// Check for specific exception types in order:
if (ex is ArgumentException) => "Command not found"
else if (ex is MessageException) => "Expected error (locked, validation, etc.)"
else if (ex is OperationCanceledException) => "Cancelled"
else if (ex is Exception0) => "Bug/unexpected - log full details"
else => "Unknown error type"
```

### Exception0 Parsing for Diagnostics

```csharp
if (ex is Exception0 ex0)
{
    var lines = ex0.Message.Split('\n');
    var uidLine = lines.FirstOrDefault(l => l.StartsWith("uid: "));
    var uid = uidLine?.Substring(5).Trim();
    
    var argsLines = lines.Where(l => Regex.IsMatch(l, @"^\d+\): ")).ToList();
    // argsLines contain "1): value", "2): value", etc.
}
```

## Logging in Robur

```csharp
LogWriter val = new LogWriter(
    new TaskIdentity("Context", new object[] { contextData }),
    (ILoggerListener)(object)Logger.Current);
val.Write("Message", (TaskLevel)0);  // 0=Info, 1=Warning, 2=Error
```

**MCP can use same Logger** for integration with Robur's log system.

## Summary for MCP

| Error Type | Recoverable? | User Action | MCP Action |
|------------|--------------|-------------|------------|
| Not found | Yes (load plugin) | Install/enable plugin | Retry after load |
| MessageException | Yes | Read message | Show to user |
| OperationCanceled | Yes | Retry or abort | Clean up |
| Exception0 | No (bug) | Report | Log full details, don't retry |
| ResourceLocked | Yes (wait) | Wait for unlock | Retry with backoff |
