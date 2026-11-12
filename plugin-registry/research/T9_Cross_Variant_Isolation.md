# T9: Cross-Variant Isolation

## Robur Variants

Each Robur "product" is a separate variant with isolated configuration:

| Variant | Folder Name | Typical Use |
|---------|-------------|-------------|
| Robur road | `Robur road` | Auto roads design |
| Robur rail | `Robur rail` | Railway design |
| Robur pipes | `Robur pipes` | Pipeline design |
| Robur culverts | `Robur culverts` | Culvert design |
| Robur edu | `Robur edu` | Educational version |

## Isolation Mechanism

### 1. Separate %LocalAppData% Folders

```
%LocalAppData%\Topomatic\Robur road\16.0\assemblies\
%LocalAppData%\Topomatic\Robur rail\16.0\assemblies\
%LocalAppData%\Topomatic\Robur pipes\16.0\assemblies\
%LocalAppData%\Topomatic\Robur culverts\16.0\assemblies\
%LocalAppData%\Topomatic\Robur edu\16.0\assemblies\
```

Each variant has **completely independent**:
- JSON cache (`assemblies/`)
- User settings (registry)
- Recent files
- Window layouts
- License state

### 2. Separate Registry Keys

```csharp
// ApplicationHost.Current.UserAppDataRegistryWithoutVersion
// Software\Topomatic\Robur road
// Software\Topomatic\Robur rail
// etc.

// CommonAppDataRegistryWithoutVersion32
// Software\Wow6432Node\Topomatic\Robur\MSIL
// (shared for machine-wide settings)
```

### 3. Shared Binaries, Isolated State

**Shared (in Development/Out/Bin/ or installed):**
- Core DLLs (`Topomatic.*.dll`)
- Built-in plugins (`*.plugin`, `*.dll`)
- Executables (`Robur.exe`, `RbRail.exe`, etc.)

**Isolated (per variant):**
- User plugin cache
- Project templates
- Custom settings
- `.plugin` files in user folders

### 4. Variant Detection

```csharp
// From ApplicationHost
string productName = Application.ProductName;  // "Robur road", "Robur rail", etc.
string version = Application.ProductVersion;   // "16.0.62.12"

// From Class273 (PluginManager)
string cachePath = Path.Combine(
    Application.LocalUserAppDataPath, "assemblies");
// LocalUserAppDataPath = %LocalAppData%\Topomatic\<ProductName>\<Version>
```

### 5. .plugin Files Location

**System-wide (shared):**
```
Development/Out/Bin/*.plugin
C:\Program Files\Topomatic\Robur 16.0\Bin\*.plugin
```

**User-specific (per variant):**
```
%AppData%\Topomatic\Robur road\16.0\*.plugin
%AppData%\Topomatic\Robur rail\16.0\*.plugin
```

User `.plugin` files **override** system ones for same assembly key.

## Cross-Variant Plugin Compatibility

### Same DLL, Different Variants

```csharp
// MyPlugin.dll built for .NET Framework 4.8
// Can be loaded by ANY variant if:
// - References only Topomatic.ApplicationPlatform (shared)
// - Doesn't use variant-specific APIs (Road/Rail specific)
```

### Variant-Specific APIs

| Namespace | Variant | Note |
|-----------|---------|------|
| `Topomatic.Alg.Road` | road only | `RoadAlignment`, `RoadPlan` |
| `Topomatic.Alg.Rail` | rail only | `RailAlignment`, `Tray` |
| `Topomatic.Culverts` | culverts only | `Culvert`, `SheetTableNames` |
| `Topomatic.Pipes` | pipes only | Pipeline objects |

**If plugin references `Topomatic.Alg.Rail`:**
- Works in Robur rail ✅
- **Fails to load** in Robur road ❌ (FileNotFoundException)

### Conditional Loading Pattern

```csharp
public class Module : PluginInitializator
{
    public override void Initialize(PluginFactory factory)
    {
        base.Initialize(factory);
        
        // Check variant at runtime
        var product = ApplicationHost.Current?.ProductName ?? "";
        bool isRail = product.Contains("rail", StringComparison.OrdinalIgnoreCase);
        bool isRoad = product.Contains("road", StringComparison.OrdinalIgnoreCase);
        
        if (isRail)
        {
            factory.RegisterFunction("rail_cmd", new MyRailFunction());
        }
        if (isRoad)
        {
            factory.RegisterFunction("road_cmd", new MyRoadFunction());
        }
        // Common commands always registered
        factory.RegisterFunction("common_cmd", new MyCommonFunction());
    }
}
```

## MCP Multi-Variant Support

### Targeting Specific Variant

```csharp
public enum RoburVariant
{
    Road,
    Rail,
    Pipes,
    Culverts,
    Edu
}

public class RoburVariantContext
{
    public RoburVariant Variant { get; }
    public string LocalAppDataPath { get; }
    public string AssembliesCachePath { get; }
    
    public RoburVariantContext(RoburVariant variant)
    {
        Variant = variant;
        string variantName = variant switch
        {
            RoburVariant.Road => "Robur road",
            RoburVariant.Rail => "Robur rail",
            RoburVariant.Pipes => "Robur pipes",
            RoburVariant.Culverts => "Robur culverts",
            RoburVariant.Edu => "Robur edu",
            _ => throw new ArgumentException()
        };
        
        LocalAppDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Topomatic", variantName, "16.0");
            
        AssembliesCachePath = Path.Combine(LocalAppDataPath, "assemblies");
    }
    
    public IEnumerable<string> GetPluginCacheFiles()
    {
        if (Directory.Exists(AssembliesCachePath))
        {
            return Directory.GetFiles(AssembliesCachePath, "*.json");
        }
        return Enumerable.Empty<string>();
    }
    
    public void ClearCache()
    {
        if (Directory.Exists(AssembliesCachePath))
        {
            Directory.Delete(AssembliesCachePath, true);
        }
    }
}
```

### Detecting Running Variant

```csharp
// If running INSIDE Robur process:
var productName = ApplicationHost.Current?.ProductName; // "Robur road"
var variant = productName switch
{
    var p when p.Contains("road") => RoburVariant.Road,
    var p when p.Contains("rail") => RoburVariant.Rail,
    var p when p.Contains("pipes") => RoburVariant.Pipes,
    var p when p.Contains("culvert") => RoburVariant.Culverts,
    var p when p.Contains("edu") => RoburVariant.Edu,
    _ => throw new InvalidOperationException($"Unknown variant: {productName}")
};
```

### Registry Access Per Variant

```csharp
public RegistryKey GetVariantUserRegistry(RoburVariant variant)
{
    string variantName = variant switch
    {
        RoburVariant.Road => "Robur road",
        RoburVariant.Rail => "Robur rail",
        RoburVariant.Pipes => "Robur pipes",
        RoburVariant.Culverts => "Robur culverts",
        RoburVariant.Edu => "Robur edu",
        _ => throw new ArgumentException()
    };
    
    return Registry.CurrentUser.OpenSubKey(
        $@"Software\Topomatic\{variantName}\{Application.ProductVersion}", 
        writable: true);
}
```

## Cross-Variant Communication

### NOT Possible Directly

- Separate processes (each Robur = separate process)
- Separate AppDomains (not used - single AppDomain)
- Separate memory spaces
- No shared memory / IPC built-in

### Workarounds

| Method | Description |
|--------|-------------|
| File-based | Write to shared folder, poll/FSWatcher |
| Registry | Shared `CommonAppDataRegistry` (machine-wide) |
| Named pipes | Custom IPC |
| Database | SQLite/PostgreSQL shared |
| COM/Automation | If exposed |

### MCP Architecture for Multi-Variant

```csharp
public class RoburMcpServer
{
    private readonly Dictionary<RoburVariant, RoburProcess> _processes = new();
    
    public async Task StartVariant(RoburVariant variant)
    {
        if (_processes.ContainsKey(variant)) return;
        
        var exePath = FindRoburExe(variant); // Robur.exe / RbRail.exe etc.
        var process = new RoburProcess(variant, exePath);
        await process.StartAsync();
        _processes[variant] = process;
    }
    
    public async Task<CommandResult> ExecuteCommand(
        RoburVariant variant, 
        string command, 
        object[] args)
    {
        var process = _processes[variant];
        return await process.ExecuteCommandAsync(command, args);
    }
    
    public void ClearCache(RoburVariant variant)
    {
        new RoburVariantContext(variant).ClearCache();
    }
    
    public VariantInfo GetVariantInfo(RoburVariant variant)
    {
        var ctx = new RoburVariantContext(variant);
        return new VariantInfo
        {
            Variant = variant,
            CachePath = ctx.AssembliesCachePath,
            PluginCount = ctx.GetPluginCacheFiles().Count(),
            CacheExists = Directory.Exists(ctx.AssembliesCachePath)
        };
    }
}
```

## Summary: Isolation Guarantees

| Resource | Isolation Level |
|----------|-----------------|
| JSON cache | **Full** - separate folders |
| Registry settings | **Full** - separate keys |
| Loaded assemblies | **Process** - separate processes |
| Static fields | **Process** - separate processes |
| File handles | **Process** - separate processes |
| UI state | **Process** - separate windows |
| License | **Per variant** - separate activation |

**No cross-contamination possible** between variants running simultaneously.

## MCP Implications

1. **Must target specific variant** - can't "broadcast" to all
2. **Cache clearing is per-variant** - `clearcache` only affects current
3. **Plugin discovery per-variant** - scan variant's `assemblies/` folder
4. **Process management per-variant** - each needs own Robur.exe instance
5. **Commands are variant-scoped** - "rail_cmd" doesn't exist in road variant
