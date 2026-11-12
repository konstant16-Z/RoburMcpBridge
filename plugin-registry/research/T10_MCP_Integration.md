# T10: MCP Integration Patterns

## Overview

Based on complete analysis of Robur's command lifecycle, here are patterns for integrating with Robur via MCP (Model Context Protocol).

## Architecture Decision: In-Process vs Out-of-Process

### Option A: In-Process (Plugin inside Robur)

```
┌─────────────────────────────────────┐
│           Robur Process             │
│  ┌─────────────────────────────┐   │
│  │  MCP Server (C# Plugin)     │   │
│  │  - Listens on named pipe    │   │
│  │  - Calls PluginManager.Execute()   │
│  │  - Returns JSON results     │   │
│  └─────────────────────────────┘   │
└─────────────────────────────────────┘
                │
         Named Pipe / TCP
                │
┌─────────────────────────────────────┐
│        MCP Client (Python/Node)     │
└─────────────────────────────────────┘
```

**Pros:**
- Direct access to `ApplicationHost.Current`
- No serialization for complex objects
- Full API access
- Real-time events

**Cons:**
- Plugin must be installed in Robur
- Crashes Robur if buggy
- Version coupling
- Single variant per process

### Option B: Out-of-Process (Automation)

```
┌─────────────────────────────────────┐
│        External MCP Server          │
│  - Manages Robur process lifecycle  │
│  - Sends keystrokes / UI Automation │
│  - Reads JSON cache directly        │
└─────────────────────────────────────┘
                │
         Process Management
                │
┌─────────────────────────────────────┐
│        Robur Process(es)            │
└─────────────────────────────────────┘
```

**Pros:**
- No plugin installation needed
- Can control multiple variants
- Isolated from Robur crashes
- Language agnostic

**Cons:**
- Limited to JSON cache + CLI
- No real-time object access
- UI automation brittle
- Slower

### Option C: Hybrid (Recommended)

```
┌─────────────────────────────────────┐
│        External MCP Server          │
│  - Process management               │
│  - JSON cache reading               │
│  - Command queue                    │
└─────────────────────────────────────┘
                │
        Named Pipe / TCP
                │
┌─────────────────────────────────────┐
│    Minimal In-Process Plugin        │
│  - Receives commands                │
│  - Calls PluginManager.Execute()    │
│  - Returns serializable results     │
│  - Pushes events                    │
└─────────────────────────────────────┘
```

## Recommended: Hybrid Architecture

### 1. Minimal Bridge Plugin

```csharp
// RoburMcpBridge/Module.cs
using Topomatic.ApplicationPlatform;
using Topomatic.ApplicationPlatform.Plugins;
using System;
using System.Collections.Generic;
using System.IO.Pipes;
using System.Text.Json;
using System.Threading.Tasks;

internal partial class Module : PluginInitializator
{
    private NamedPipeServerStream _pipeServer;
    private Task _listenTask;
    private readonly Dictionary<string, Func<object[], object>> _commands = new();
    
    public override void Initialize(PluginFactory factory)
    {
        base.Initialize(factory);
        
        // Register bridge commands
        factory.RegisterFunction("mcp_bridge_execute", new McpBridgeExecute(this));
        factory.RegisterFunction("mcp_bridge_list_commands", new McpBridgeListCommands(this));
        factory.RegisterFunction("mcp_bridge_get_variant", new McpBridgeGetVariant(this));
        
        // Start pipe server
        StartPipeServer();
    }
    
    private void StartPipeServer()
    {
        _pipeServer = new NamedPipeServerStream("RoburMcpBridge", 
            PipeDirection.InOut, 1, PipeTransmissionMode.Message);
        
        _listenTask = Task.Run(async () =>
        {
            while (true)
            {
                try
                {
                    await _pipeServer.WaitForConnectionAsync();
                    await HandleConnectionAsync(_pipeServer);
                    _pipeServer.Disconnect();
                    _pipeServer = new NamedPipeServerStream("RoburMcpBridge", 
                        PipeDirection.InOut, 1, PipeTransmissionMode.Message);
                }
                catch (Exception ex)
                {
                    // Log, continue
                }
            }
        });
    }
    
    private async Task HandleConnectionAsync(NamedPipeServerStream pipe)
    {
        using var reader = new StreamReader(pipe);
        using var writer = new StreamWriter(pipe) { AutoFlush = true };
        
        string requestJson = await reader.ReadLineAsync();
        var request = JsonSerializer.Deserialize<McpRequest>(requestJson);
        
        object result;
        try
        {
            result = ExecuteCommand(request.Command, request.Args);
        }
        catch (Exception ex)
        {
            result = new { error = ex.Message, type = ex.GetType().Name };
        }
        
        var response = new McpResponse { Result = result, Id = request.Id };
        await writer.WriteLineAsync(JsonSerializer.Serialize(response));
    }
    
    public object ExecuteCommand(string command, object[] args)
    {
        var pluginManager = (PluginManager)ApplicationHost.Current.Plugins;
        return pluginManager.Execute(command, args);
    }
    
    // Commands for external MCP
    [cmd("mcp_list_cached_commands")]
    public string ListCachedCommands(string prms)
    {
        // Read from JSON cache directly
        var cachePath = Path.Combine(
            Application.LocalUserAppDataPath, "assemblies");
        // ... parse all JSON files ...
        return JsonSerializer.Serialize(commandList);
    }
}

public class McpBridgeExecute : PluginFunction
{
    private readonly Module _module;
    public McpBridgeExecute(Module module) { _module = module; }
    
    public override object Execute(object[] args)
    {
        string command = args[0] as string;
        object[] cmdArgs = args.Length > 1 ? args[1] as object[] : null;
        return _module.ExecuteCommand(command, cmdArgs);
    }
}

// ... similar for ListCommands, GetVariant
```

### 2. External MCP Server (Python)

```python
# mcp_server.py
import json
import asyncio
import subprocess
from pathlib import Path
from typing import Any, Dict, List, Optional
from dataclasses import dataclass

@dataclass
class RoburVariant:
    name: str
    exe_path: str
    cache_path: Path
    process: Optional[subprocess.Popen] = None
    pipe: Optional[asyncio.StreamReader] = None

class RoburMcpServer:
    def __init__(self):
        self.variants: Dict[str, RoburVariant] = {}
        self._discover_variants()
    
    def _discover_variants(self):
        base = Path.home() / "AppData" / "Local" / "Topomatic"
        variant_map = {
            "road": "Robur road",
            "rail": "Robur rail", 
            "pipes": "Robur pipes",
            "culverts": "Robur culverts",
            "edu": "Robur edu"
        }
        
        for key, folder in variant_map.items():
            cache = base / folder / "16.0" / "assemblies"
            exe = self._find_exe(folder)
            if exe:
                self.variants[key] = RoburVariant(key, exe, cache)
    
    def _find_exe(self, variant_folder: str) -> Optional[str]:
        # Search in Program Files, Dev folder, etc.
        pass
    
    async def start_variant(self, variant: str) -> bool:
        v = self.variants[variant]
        if v.process and v.process.poll() is None:
            return True
        
        v.process = subprocess.Popen([v.exe_path])
        # Wait for pipe to become available
        await asyncio.sleep(2)
        return await self._connect_pipe(variant)
    
    async def _connect_pipe(self, variant: str) -> bool:
        # Connect to named pipe
        pass
    
    async def execute(self, variant: str, command: str, args: List[Any] = None) -> Any:
        v = self.variants[variant]
        if not v.pipe:
            await self.start_variant(variant)
        
        request = {"id": 1, "command": command, "args": args or []}
        # Send via pipe, wait for response
        pass
    
    def list_commands(self, variant: str) -> List[Dict]:
        """Read from JSON cache directly - no Robur process needed!"""
        v = self.variants[variant]
        commands = []
        for json_file in v.cache_path.glob("*.json"):
            with open(json_file) as f:
                data = json.load(f)
                for func in data.get("functions", []):
                    commands.append({"name": func, "source": json_file.stem})
        return commands
    
    def clear_cache(self, variant: str):
        """Equivalent to `clearcache` command"""
        import shutil
        v = self.variants[variant]
        if v.cache_path.exists():
            shutil.rmtree(v.cache_path)
        v.cache_path.mkdir(parents=True, exist_ok=True)
```

### 3. MCP Protocol Implementation

```python
# mcp_protocol.py
from mcp.server import Server
from mcp.types import Tool, TextContent

server = Server("robur-mcp")

@server.list_tools()
async def list_tools() -> List[Tool]:
    return [
        Tool(
            name="robur_execute",
            description="Execute a Robur command",
            inputSchema={
                "type": "object",
                "properties": {
                    "variant": {"type": "string", "enum": ["road", "rail", "pipes", "culverts", "edu"]},
                    "command": {"type": "string"},
                    "args": {"type": "array", "items": {}}
                },
                "required": ["variant", "command"]
            }
        ),
        Tool(
            name="robur_list_commands",
            description="List available commands from JSON cache",
            inputSchema={
                "type": "object",
                "properties": {
                    "variant": {"type": "string", "enum": ["road", "rail", "pipes", "culverts", "edu"]}
                },
                "required": ["variant"]
            }
        ),
        Tool(
            name="robur_clear_cache",
            description="Clear plugin cache (like `clearcache` command)",
            inputSchema={
                "type": "object",
                "properties": {
                    "variant": {"type": "string", "enum": ["road", "rail", "pipes", "culverts", "edu"]}
                },
                "required": ["variant"]
            }
        ),
    ]

@server.call_tool()
async def call_tool(name: str, arguments: dict) -> List[TextContent]:
    variant = arguments["variant"]
    
    if name == "robur_execute":
        result = await mcp_server.execute(variant, arguments["command"], arguments.get("args"))
        return [TextContent(type="text", text=json.dumps(result, indent=2))]
    
    elif name == "robur_list_commands":
        commands = mcp_server.list_commands(variant)
        return [TextContent(type="text", text=json.dumps(commands, indent=2))]
    
    elif name == "robur_clear_cache":
        mcp_server.clear_cache(variant)
        return [TextContent(type="text", text=f"Cache cleared for {variant}")]
```

## Key Integration Points

### 1. Command Execution Flow

```
MCP Client → MCP Server → Named Pipe → Bridge Plugin → PluginManager.Execute()
                                                              ↓
                                              PluginInitializator.Class22.Execute()
                                                              ↓
                                              Module.Method(args) [UI Thread]
                                                              ↓
                                              Return value → JSON → Pipe → Client
```

### 2. JSON Cache Reading (No Process Needed)

```
MCP Client → MCP Server → Read ~/.local/share/Topomatic/<variant>/16.0/assemblies/*.json
                                                              ↓
                                              Parse functions[], types[], loaders[], etc.
                                                              ↓
                                              Return command registry
```

### 3. Lazy Initialization Handling

```python
async def execute_with_lazy_init(self, variant: str, command: str, args: List):
    # First try direct execute
    try:
        return await self.execute(variant, command, args)
    except Exception as e:
        if "not found" in str(e).lower():
            # Command might need lazy init - try triggering it
            # via menu generation or invoke action
            await self.execute(variant, "updategui", [])
            await asyncio.sleep(0.5)
            return await self.execute(variant, command, args)
        raise
```

### 4. Error Handling

```csharp
// In bridge plugin - wrap all exceptions
public override object Execute(object[] args)
{
    try
    {
        return _module.ExecuteCommand(command, cmdArgs);
    }
    catch (ArgumentException ex) when (ex.Message.Contains("not found"))
    {
        return new { error = "COMMAND_NOT_FOUND", command = command };
    }
    catch (MessageException ex)
    {
        return new { error = "USER_MESSAGE", message = ex.Message };
    }
    catch (ResourceLockedException ex)
    {
        return new { error = "RESOURCE_LOCKED", message = ex.Message };
    }
    catch (OperationCanceledException)
    {
        return new { error = "CANCELLED" };
    }
    catch (Exception ex)
    {
        return new { 
            error = "EXCEPTION", 
            type = ex.GetType().Name,
            message = ex.Message,
            stackTrace = ex.StackTrace
        };
    }
}
```

## Deployment

### 1. Install Bridge Plugin

```
# Build
msbuild RoburMcpBridge.csproj /p:Configuration=Release

# Deploy to all variants
copy RoburMcpBridge.dll "%LocalAppData%\Topomatic\Robur road\16.0\"
copy RoburMcpBridge.plugin "%LocalAppData%\Topomatic\Robur road\16.0\"
# Repeat for rail, pipes, culverts, edu
```

### 2. .plugin Manifest

```json
{
  "assemblies": {
    "RoburMcpBridge": {
      "assembly": "RoburMcpBridge.dll, RoburMcpBridge.ModulePluginHost"
    }
  }
}
```

### 3. Run MCP Server

```bash
python mcp_server.py
# Or as systemd/Windows service
```

## Testing Checklist

- [ ] Bridge plugin loads in all 5 variants
- [ ] Named pipe connects successfully
- [ ] `Execute()` works for simple commands
- [ ] `Execute()` works for commands with dialog (async)
- [ ] JSON cache reading works without Robur running
- [ ] `clearcache` clears correct variant
- [ ] Multiple variants can run simultaneously
- [ ] Error responses are serialized correctly
- [ ] Large return values handled (streaming?)
- [ ] Timeout handling for hung commands

## Performance Targets

| Operation | Target |
|-----------|--------|
| List commands (cache) | < 50ms |
| Execute simple command | < 200ms |
| Execute command with dialog | < 5s (user dependent) |
| Start variant process | < 10s |
| Switch variant | < 1s (if running) |

## Security Considerations

- Named pipe: restrict to same user (default)
- No authentication (local only)
- Commands run with user's Robur permissions
- Bridge plugin has full Robur API access
- Consider: command allowlist/blocklist in bridge

## Future Enhancements

1. **Event streaming** - push `Broadcast` events to MCP clients
2. **Object references** - return handles for complex objects
3. **Batch execution** - transaction-like multi-command
4. **File watching** - auto-reload on plugin changes
5. **Health checks** - monitor Robur process health
