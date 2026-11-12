# T3: Argument Forwarding & Marshalling

## Execute() Parameter Handling

**File:** `Tools/Decomp/Robur_ILSpy/Class273.cs` (lines 573-610)

```csharp
public override object Execute(string uid, object[] args)
{
    // args can be null - treated as no arguments
    // Passed directly to PluginFunction.Execute(args)
}
```

## PluginFunction.Execute() Signatures

**File:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginFunction.cs`

```csharp
public abstract class PluginFunction
{
    public abstract object Execute(object[] args);
}
```

## Class22.Execute() - Parameter Adaptation Logic

**File:** `Tools/Decomp/Topomatic.ApplicationPlatform/Topomatic/ApplicationPlatform/Plugins/PluginInitializator.cs` (lines 94-115)

```csharp
public override object Execute(object[] args)
{
    // 1. Window validation
    this.pluginInitializator_0.ActivateWindow(
        w => this.pluginInitializator_0.ValidateWindow(this.string_0, w));
    
    // 2. Pre-execution hook
    if (!this.pluginInitializator_0.BeforeExecute(this.string_0, args))
        return (object) false;
    
    // 3. Parameter inspection
    ParameterInfo[] parameters = this.methodInfo_0.GetParameters();
    try
    {
        if (parameters == null || parameters.Length == 0)
            return this.methodInfo_0.Invoke(this.pluginInitializator_0, null);
        
        if (parameters.Length != 1)
            return this.methodInfo_0.Invoke(this.pluginInitializator_0, args);
        
        if (parameters[0].ParameterType != typeof(object[]))
            return this.methodInfo_0.Invoke(this.pluginInitializator_0, args);
        
        // ONLY this case wraps: single object[] parameter
        return this.methodInfo_0.Invoke(this.pluginInitializator_0, 
            new object[1] { (object) args });
    }
    catch (TargetInvocationException ex)
    {
        if (ex.InnerException != null)
            throw ex.InnerException;
        throw ex;
    }
}
```

## Marshalling Rules Summary

| Command Signature | args Passed to MethodInfo.Invoke |
|-------------------|----------------------------------|
| `void Cmd()` | `null` |
| `void Cmd(object[] args)` | `new object[] { args }` ← **wrapped** |
| `T Cmd(object[] args)` | `new object[] { args }` ← **wrapped** |
| `void Cmd(string s)` | `args` (direct - length must match) |
| `void Cmd(int i, string s)` | `args` (direct) |
| `void Cmd(TemplateProcessor tp)` | `args` (direct) |

## Type Conversion

| Source | Target | Behavior |
|--------|--------|----------|
| `object[]` | `object[]` | Direct (when wrapped) |
| `object[]` | `string` | Fails at runtime if args[0] not string |
| `object[]` | `int` | Fails at runtime |
| `object[]` | Custom type | Fails unless exact match |

**No automatic conversion** - args passed as-is. Command must handle type checking.

## Example: Calling from MCP

```csharp
// Command: [cmd("my_cmd")] void MyCmd(object[] args)
// Call:
var result = ApplicationHost.Current.Plugins.Execute("my_cmd", 
    new object[] { "string_arg", 42, new MyObject() });
// Inside command: args[0]="string_arg", args[1]=42, args[2]=MyObject

// Command: [cmd("simple")] void Simple(string name, int count)
// Call:
var result = ApplicationHost.Current.Plugins.Execute("simple", 
    new object[] { "hello", 5 });
// Inside command: name="hello", count=5

// Command: [cmd("noargs")] void NoArgs()
// Call:
var result = ApplicationHost.Current.Plugins.Execute("noargs", null);
// or
var result = ApplicationHost.Current.Plugins.Execute("noargs");
// Inside command: no parameters
```

## Return Value Marshalling

| Command Returns | Execute() Returns | Notes |
|-----------------|-------------------|-------|
| `void` | `null` | |
| `bool` (explicit) | `true`/`false` boxed | |
| `BeforeExecute=false` | `false` boxed | **Indistinguishable from explicit return false** |
| `string` | `string` | |
| `int` | `int` boxed | |
| Custom object | Same object reference | |
| Exception thrown | Never returns | Wrapped in `Exception0` |

## Critical: BeforeExecute Hook

```csharp
protected virtual bool BeforeExecute(string cmd, object[] args) => true;
```

- Return `false` → command cancelled, `Execute()` returns `boxed false`
- Can modify `args` array in-place (reference type)
- Runs **before** parameter adaptation
- Runs **after** window validation

## Window Validation Hook

```csharp
this.pluginInitializator_0.ActivateWindow(
    w => this.pluginInitializator_0.ValidateWindow(this.string_0, w));
```

```csharp
protected virtual bool ValidateWindow(string cmd, IDocumentWindow window) => true;
```

- Finds/activates appropriate window for command context
- Return `false` from `ValidateWindow` → window not activated (but command still runs)
- Uses `ApplicationHost.Current.ActiveProject` and document windows

## MCP Argument Passing Best Practices

1. **Always use `object[]`** for MCP command signatures - most flexible
2. **Document expected args** - no schema validation happens
3. **Handle null args** - commands may receive `null` instead of empty array
4. **Return structured data** - prefer `Dictionary<string, object>` or custom DTOs
5. **Use exceptions for errors** - don't return error codes; let `Exception0` wrap them

## Edge Cases

| Scenario | Behavior |
|----------|----------|
| `Execute("uid", null)` | `args` is null → `parameters.Length == 0` path or passed to `object[]` param |
| `Execute("uid")` (overload) | Same as `Execute("uid", null)` |
| More args than parameters | Extra args ignored (if not `object[]`) |
| Fewer args than parameters | `TargetInvocationException` → wrapped in `Exception0` |
| `args` contains nulls | Passed through - command must handle |
