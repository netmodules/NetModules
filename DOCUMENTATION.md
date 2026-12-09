# NetModules - Complete Developer Documentation

> **Version:** 1.4.x  
> **Target Frameworks:** .NET 6.0, .NET 8.0, .NET 10.0  
> **License:** MIT - Copyright © 2026 John Earnshaw, [NetModules Ltd](https://netmodules.net/)  
> **Repository:** [https://github.com/netmodules/NetModules](https://github.com/netmodules/NetModules)  
> **NuGet Package:** [https://www.nuget.org/packages/NetModules](https://www.nuget.org/packages/NetModules)

---

## Table of Contents

1. [Architecture & Design Philosophy](#1-architecture--design-philosophy)
2. [Core Building Blocks](#2-core-building-blocks)
3. [Events Deep Dive](#3-events-deep-dive)
4. [Modules Deep Dive](#4-modules-deep-dive)
5. [ModuleHost & Event Dispatch Pipeline](#5-modulehost--event-dispatch-pipeline)
6. [Built-In Events & Helpers](#6-built-in-events--helpers)
7. [Collectible Assembly Unloading, Live Updates & Dependency Resolution](#7-collectible-assembly-unloading-live-updates--dependency-resolution)
8. [Nested ModuleHosts & Directory Layout](#8-nested-modulehosts--directory-layout)
9. [Sample Projects Walkthrough](#9-sample-projects-walkthrough)
10. [Best Practices & Troubleshooting](#10-best-practices--troubleshooting)

---

## 1. Architecture & Design Philosophy

### Lego-Style Modular Applications

NetModules is designed around a simple idea: **software should snap together like Lego bricks**. Rather than building a monolith where services hold direct compile-time references to one another, a NetModules application consists of three clean layers:

1. **Core Host (`ModuleHost`)** - Discovers, loads, unloads, and coordinates Modules and Events. It owns no domain logic of its own.
2. **Event Libraries (`*.Events.dll`)** - Lightweight contract assemblies defining strongly typed `Event<I, O>` classes, `IEventInput` inputs, and `IEventOutput` outputs. Event libraries contain **no implementation logic** and **no dependency on any Module**.
3. **Module Libraries (`*.Module.dll`)** - Self-contained plugin assemblies implementing `Module`. Each Module declares which Events it can handle, processes them, and raises other Events through `this.Host` whenever it needs external data or services.

```mermaid
flowchart TB
    subgraph Contracts["Event Contract Assemblies (No Module Dependencies)"]
        E1["LoggingEvent\n(Built-in)"]
        E2["GetSettingEvent\n(Built-in)"]
        E3["Custom.Events.dll"]
    end

    subgraph Host["ModuleHost (Mediator & Lifecycle Manager)"]
        EC["EventCollection\n(Collectible Event ALCs)"]
        MC["ModuleCollection\n(Collectible Module ALCs)"]
    end

    subgraph Modules["Independent Module Bricks"]
        M1["Logging Module"]
        M2["Settings Module"]
        M3["Business Module"]
        M4["Live Updater Module"]
    end

    Host --- EC
    Host --- MC
    M1 -.->|"Handles"| E1
    M2 -.->|"Handles"| E2
    M3 -.->|"Raises E1, E2, E3\nvia this.Host.Handle()"| Host
    M4 -.->|"Unloads / Updates / Reloads"| Host
```

### Deferred Responsibility

When Module A requires data (e.g., a database record, a configuration setting, or a rendered PDF), Module A **does not know**:
- Which Module will provide the data,
- Whether one or multiple Modules will inspect or participate in the request,
- Where the data comes from (memory cache, SQL, REST API, or local file).

Module A simply creates an Event with its `Input` payload and sends it to `Host.Handle(e)` (or `Host.TryHandle(e, out _)` / `Host.HandleAsync(e, ct)`). A separate responsible Module handles it, populates `Output`, and sets `e.Handled = true`.

Swapping a local JSON store for PostgreSQL, or swapping console logging for cloud telemetry, requires **replacing only the responsible Module assembly**-zero changes to the rest of your codebase.

---

## 2. Core Building Blocks

| Type | Namespace | Role |
| :--- | :--- | :--- |
| `ModuleHost` / `IModuleHost` | `NetModules` / `NetModules.Interfaces` | Central host that discovers/manages Events and Modules and dispatches Events. Implements `IDisposable`. |
| `Module` / `IModule` | `NetModules` / `NetModules.Interfaces` | Base class for all plugins. Declares `CanHandle`, `Handle`, lifecycle hooks, `Log`, and `GetSetting`. |
| `ModuleAttribute` / `IModuleAttribute` | `NetModules` / `NetModules.Interfaces` | Required attribute decorating concrete `Module` classes with metadata, priorities, dependencies, and load flags. |
| `Event<I, O>` / `IEvent<I, O>` / `IEvent` | `NetModules` / `NetModules.Interfaces` | Strongly typed event carrying `Input`, `Output`, `Name`, `Meta`, and `Handled`. |
| `CancellableEvent<I, O>` / `ICancellable` | `NetModules` / `NetModules.Interfaces` | Event carrying a cooperative `CancellationToken`. |
| `UnhandledEvent<I, O>` / `IUnhandledEvent` | `NetModules` / `NetModules.Interfaces` | Broadcast event whose `Handled` property always returns `false` so every eligible handler receives it. |
| `ISensitiveEvent` | `NetModules.Interfaces` | Marker interface telling `ModuleHost` to log only `Event.Name` (omitting sensitive Input/Output) during trace/error logging. |
| `EventHandlerAttribute` | `NetModules.Attributes` | Restricts handling, pre-handling, and post-handling of an Event strictly to named Modules. |
| `EventName` / `ModuleName` | `NetModules` | Immutable, strongly typed string wrapper structs with implicit `string` conversions and equality operators. |
| `ModuleCollection` / `IModuleCollection` | `NetModules.Classes` / `NetModules.Interfaces` | Manages discovered `IModuleContainer`s, priority ordering, loading, unloading, reloading, and pre/post-handler lookup. |
| `ModuleContainer` / `IModuleContainer` | `NetModules.Classes` / `NetModules.Interfaces` | Wraps a single discovered Module's path, metadata, collectible `AssemblyLoader`, and live `Module` instance. |
| `EventCollection` / `IEventCollection` | `NetModules.Classes` / `NetModules.Interfaces` | Discovers, instantiates, and manages collectible `AssemblyLoader`s for Event assemblies. |
| `CollectibleAssemblyLoadContext` & `AssemblyLoader` | `NetModules.Classes` | Stream-based, zero-file-lock collectible `AssemblyLoadContext`s with dependency resolution and custom callback hooks. |
| `EventExtensions` | `NetModules` | Extension methods (`GetMeta`, `SetMeta`, `WithMeta`, `HasMeta`, `RemoveMeta`, etc.) for working with `IEvent.Meta`. |

---

## 3. Events Deep Dive

### Standard Request/Response Events (`Event<I, O>`)

Every Event must implement `IEvent<I, O>` where `I : IEventInput` and `O : IEventOutput`, have a **public parameterless constructor**, and provide a unique `EventName`:

```csharp
using System;
using NetModules;
using NetModules.Interfaces;

[Serializable]
public struct GetUserInput : IEventInput
{
    public Guid UserId { get; set; }
}

[Serializable]
public struct GetUserOutput : IEventOutput
{
    public string DisplayName { get; set; }
    public string Email { get; set; }
}

[Serializable]
public class GetUserEvent : Event<GetUserInput, GetUserOutput>
{
    public override EventName Name { get; } = "MyCompany.Users.GetUserEvent";
}
```

> **Tip:** Using `struct` for `IEventInput` and `IEventOutput` reduces null-reference checks and keeps event payloads lightweight. If an Event requires no input or no output, use the built-in `EmptyEventInput` or `EmptyEventOutput` structs from `NetModules.Events`.

### Broadcast Events (`UnhandledEvent<I, O>`)

Normal Events stop propagating as soon as a Module sets `e.Handled = true`. If you want **every** loaded Module interested in an Event to receive it (such as logging, telemetry, or pub/sub notifications), inherit from `UnhandledEvent<I, O>`:

```csharp
public class OrderPlacedEvent : UnhandledEvent<OrderPlacedInput, EmptyEventOutput>
{
    public override EventName Name { get; } = "MyCompany.Orders.OrderPlacedEvent";
}
```

`UnhandledEvent<I, O>` overrides `Handled` to always return `false` and implements `IUnhandledEvent`, guaranteeing full broadcast propagation.

### Cancellable Events (`CancellableEvent<I, O>`)

For long-running or asynchronous work, inherit from `CancellableEvent<I, O>`:

```csharp
public class ExportReportEvent : CancellableEvent<ExportReportInput, ExportReportOutput>
{
    public override EventName Name { get; } = "MyCompany.Reports.ExportReportEvent";
}
```

When dispatched via `host.HandleAsync(e, cancellationToken)`, `ModuleHost` automatically attaches `cancellationToken` via `SetCancelToken(cancellationToken)` if not already set. Inside your Module's `Handle(IEvent e)`, check `exportEvent.CancellationToken.ThrowIfCancellationRequested()` or `IsCancellationRequested` cooperatively.

### Sensitive Events (`ISensitiveEvent`)

If an Event carries passwords, tokens, PII, or secrets, implement `ISensitiveEvent`:

```csharp
public class AuthenticateUserEvent : Event<AuthInput, AuthOutput>, ISensitiveEvent
{
    public override EventName Name { get; } = "MyCompany.Auth.AuthenticateUserEvent";
}
```

When `ModuleHost` emits trace or error logs for an `ISensitiveEvent`, it logs only `e.Name` instead of the event object itself.

### Strict Handler Routing (`[EventHandler]`)

Decorate an Event with `[EventHandler("Namespace.ModuleClassName", ...)]` to restrict which Modules are allowed to **pre-handle**, **handle**, or **post-handle** that Event:

```csharp
using NetModules.Attributes;

[EventHandler("MyCompany.Security.VaultModule")]
public class ReadSecretEvent : Event<ReadSecretInput, ReadSecretOutput>, ISensitiveEvent
{
    public override EventName Name { get; } = "MyCompany.Security.ReadSecretEvent";
}
```

Even if another Module returns `true` from `CanHandle(e)` (e.g., a catch-all Module), `ModuleCollection` will exclude it unless its `ModuleName` appears in `[EventHandler]`.

### Event Metadata (`IEvent.Meta` & `EventExtensions`)

Every `IEvent` carries a `Dictionary<string, object> Meta` for cross-cutting metadata (correlation IDs, error details, timing, flags). Use `EventExtensions`:

```csharp
e.WithMeta("correlationId", Guid.NewGuid())
 .WithMeta("retryCount", 1);

if (e.HasMeta("retryCount"))
{
    int retries = e.GetMeta<int>("retryCount", defaultValue: 0);
}

e.SetMeta("status", "ok", forceOverwrite: true);
e.RemoveMeta("retryCount");
```

`ModuleHost` and `ModuleCollection` automatically populate two **protected** metadata keys that cannot be overwritten via `SetMeta`:
- `"id"` - Unique event tracking ID (`Guid.NewGuid().ToString("N")`) used while the event is listed in `Host.EventsInProgress`.
- `"handlers"` - A `Dictionary<string, string>` mapping each handling `ModuleName` to its execution `TimeSpan` string.

### Dynamic Event Instantiation (`Host.Events`)

When working purely by event name (e.g., deserializing events from a message queue or RPC layer), `IEventCollection` can instantiate concrete Events dynamically:

```csharp
IEvent evt = host.Events.GetSolidEventFromName("MyCompany.Users.GetUserEvent");
IList<EventName> knownNames = host.Events.GetKnownEvents();
IList<Type> knownTypes = host.Events.GetKnownEventTypes();
```

---

## 4. Modules Deep Dive

### Creating a Module

Every Module inherits from `Module` (or implements `IModule`) and **must** be decorated with `[Module]`:

```csharp
using NetModules;
using NetModules.Interfaces;

[Module(
    Description = "Handles user lookup requests.",
    AdditionalInformation = new[] { "Requires a configured database connection string." },
    Dependencies = new[] { "MyCompany.Config.SettingsModule" },
    LoadFirst = false,
    LoadPriority = 10,
    HandlePriority = 0,
    AutoLoad = true)]
public class UserModule : Module
{
    public override bool CanHandle(IEvent e) => e is GetUserEvent;

    public override void Handle(IEvent e)
    {
        if (e is GetUserEvent userEvent)
        {
            var connStr = GetSetting<string>("ConnectionString", "Data Source=app.db");
            // Query user...
            userEvent.Output = new GetUserOutput { DisplayName = "Ada Lovelace", Email = "ada@example.com" };
            userEvent.Handled = true;
        }
    }
}
```

### `[Module]` Attribute Properties

| Property | Type | Default | Description |
| :--- | :--- | :--- | :--- |
| `Name` | `ModuleName` | *(Auto-assigned)* | Automatically set to `"{Namespace}.{TypeName}"` during discovery. |
| `Version` | `Version` | *(Auto-assigned)* | Automatically read from the defining assembly's `AssemblyVersion`. |
| `Description` | `string` | `null` | Human-readable summary of the Module's purpose. |
| `AdditionalInformation` | `string[]` | `[]` | Optional usage notes or documentation strings. |
| `Dependencies` | `string[]` | `[]` | List of `ModuleName`s this Module depends on. Missing dependencies emit a `Warning` log during `LoadModules`. |
| `AutoLoad` | `bool` | `true` | If `false`, the Module is skipped by `LoadModules(null)` and must be loaded explicitly via `LoadModule(name)` or `LoadModules(list)`. |
| `LoadFirst` | `bool` | `false` | Primary modules (`LoadFirst = true`) complete both `OnLoading()` and `OnLoaded()` before secondary modules start loading (ideal for logging & settings modules). |
| `LoadPriority` | `short` | `0` | Ascending load order within primary or secondary groups. Lower values load first. |
| `HandlePriority` | `short` | `0` | Ascending event-handling order. Lower values receive events first. Because `ModuleCollection` inherits `List<IModule>`, runtime order can even be rearranged dynamically! |

### Module Lifecycle Callbacks

```mermaid
stateDiagram-v2
    [*] --> Discovered: ImportModules()
    Discovered --> Initialized: LoadModules() -> Container.InitializeModule()
    Initialized --> Loading: OnLoading()
    Loading --> Loaded: Loaded = true -> OnLoaded()
    Loaded --> Ready: OnAllModulesLoaded()
    Ready --> Ready: CanHandle() / Handle()
    Ready --> Unloading: UnloadModules() -> OnUnloading()
    Unloading --> Unloaded: Loaded = false -> OnUnloaded()
    Unloaded --> Deinitialized: Container.DeinitializeModule() -> ALC.Unload()
    Deinitialized --> Initialized: LoadModules() (Fresh ALC from disk)
```

1. **`OnLoading()`** - Initialize internal state, open connections, or call dependencies that were loaded with `LoadFirst = true` or a lower `LoadPriority`. Do **not** raise events from the Module's constructor (`Host` is not yet assigned during construction).
2. **`OnLoaded()`** - Invoked immediately after `Loaded = true`.
3. **`OnAllModulesLoaded()`** - Invoked on every loaded Module once all targeted Modules in the batch have completed `OnLoading()` and `OnLoaded()`. Safe for cross-module startup coordination.
4. **`OnUnloading()`** - Stop background threads/timers, flush buffers, and release unmanaged resources before the Module is deactivated.
5. **`OnUnloaded()`** - Final cleanup after `Loaded = false`. Avoid invoking other Modules here.

### Event Pre-Handlers and Post-Handlers

Any Module can also implement `IEventPreHandler<T>` and/or `IEventPostHandler<T>` (where `T` is a specific Event type, a base class, or `IEvent` for all Events):

```csharp
public class AuditModule : Module, IEventPreHandler<IEvent>, IEventPostHandler<IEvent>
{
    public override bool CanHandle(IEvent e) => false;
    public override void Handle(IEvent e) { }

    public void OnBeforeHandle(IEvent e)
    {
        // Inspect or enrich event before handlers execute
    }

    public void OnHandled(IEvent e)
    {
        // Inspect outcome, timing metadata (e.GetMeta("handlers")), etc.
    }
}
```

> **Note:** Always implement the **generic** `IEventPreHandler<T>` / `IEventPostHandler<T>` interface rather than the non-generic base interface so `ModuleCollection` can match the target Event type `T`.

---

## 5. ModuleHost & Event Dispatch Pipeline

### Dispatch Methods

| Method | Signature | Behavior |
| :--- | :--- | :--- |
| `CanHandle` | `bool CanHandle(IEvent e)` | Returns `true` if any loaded Module can handle `e`. |
| `CanHandleAsync` | `Task<bool> CanHandleAsync(IEvent e)` | Asynchronous wrapper around `CanHandle`. |
| `Handle` | `void Handle(IEvent e)` | Full pipeline: trace logs, tracks in `EventsInProgress`, runs pre-handlers, priority-ordered handlers until `e.Handled == true`, records `"handlers"` timing metadata, runs post-handlers, logs uncaught exceptions. |
| `TryHandle` | `bool TryHandle<E>(E inEvent, out E outEvent)` | Calls `Handle(inEvent)`, assigns `outEvent`, and returns `inEvent.Handled`-convenient inside `if (...)` blocks. |
| `HandleAsync` | `Task<IEvent> HandleAsync(IEvent e, CancellationToken ct)` | Runs `Handle(e)` asynchronously and wires `ct` into `ICancellable` events. |

### Monitoring In-Flight Events & Avoiding Ghost Events

- **`Host.EventsInProgress`** exposes an `IReadOnlyDictionary<string, IEvent>` of every Event currently being processed by `ModuleHost.Handle`.
- **Never call `module.Handle(e)` directly.** Bypassing `ModuleHost.Handle(e)` creates a **"ghost event"** that skips trace logging, `EventsInProgress` tracking, pre-handlers, post-handlers, and exception logging.

---

## 6. Built-In Events & Helpers

### `LoggingEvent` (`Module.Log` / `Host.Log`)

Both `Module` and `ModuleHost` provide a built-in `Log(LoggingEvent.Severity severity, params object[] arguments)` helper that wraps your arguments in a `LoggingEvent` (prepending the raising `ModuleName` or `ApplicationName` at index `0`).

- `LoggingEvent` inherits from `UnhandledEvent<LoggingEventInput, EmptyEventOutput>`, so **multiple** logging Modules (console, file, database, cloud) can all handle the same log entry simultaneously.
- Severity levels: `Trace (-1)`, `Debug (0)`, `Information (1)`, `Notice (2)`, `Warning (3)`, `Error (4)`, `Critical (5)`, `Alert (= Critical)`, `Emergency (= Alert)`.
- If no logging Module is loaded, `Log(...)` fails silently without throwing or looping.

### `GetSettingEvent` (`Module.GetSetting<T>`)

Modules can retrieve typed configuration values without knowing where configuration lives (JSON file, environment variables, database, Azure Key Vault):

```csharp
int timeoutSeconds = GetSetting<int>("TimeoutSeconds", @default: 30);
bool debugMode = GetSetting<bool>("DebugMode", @default: false, suppressLogMessage: true);
```

`Module.GetSetting<T>` raises a `GetSettingEvent` populated with `ModuleName` and `SettingName`, automatically handles `IConvertible` conversions and case-insensitive `Enum.TryParse`, and falls back to `@default` (logging a warning/error unless suppressed) if unhandled.

---

## 7. Collectible Assembly Unloading, Live Updates & Dependency Resolution

### How NetModules Avoids File Locks & Enables True Unloading

In .NET, calling `AssemblyLoadContext.LoadFromAssemblyPath(path)` locks the `.dll` file on Windows until the `AssemblyLoadContext` is garbage collected, and loading into `AssemblyLoadContext.Default` prevents unloading for the entire lifetime of the process.

NetModules solves both problems with `CollectibleAssemblyLoadContext` and `AssemblyLoader`:

1. **Zero-Lock Shadow Loading (`LoadFromAssemblyPathWithoutLock` & `LoadUnmanagedDllFromPathWithoutLock`)** - External managed Module/Event assemblies (and optional `.pdb` symbols) are read from `FileStream`s into `MemoryStream`s and loaded via `LoadFromStream`, closing all `FileStream` handles immediately. Unmanaged/native DLLs are streamed into isolated per-context shadow copy files and freed on unload. Original file paths are retained so **DLLs on disk are never locked on Windows** and can be overwritten live.
2. **Automatic `ModuleHost` Resolver Wiring (`ConfigureDependencyResolvers`)** - During construction, `ModuleHost` automatically applies its default shadow-loading `ResolveDependency` and `ResolveUnmanagedDependency` callbacks via `SetDependencyResolver` and `SetUnmanagedDependencyResolver`, and attaches `AssemblyLoader.AttachDefaultResolvingHandler()`. Derived `ModuleHost` classes can override `ConfigureDependencyResolvers()`, `ResolveDependency(...)`, or `ResolveUnmanagedDependency(...)`.
3. **Tracked Original Paths** - Because `LoadFromStream` assemblies report an empty `Assembly.Location`, `CollectibleAssemblyLoadContext` tracks each managed assembly's and unmanaged library's original file path internally so `Module.WorkingDirectory`, `IModuleContainer.Path`, and `IEventCollection.GetEventAssemblyLocations()` continue to work transparently.
4. **Collectible Isolation vs. Shared Contracts**:
   - **Host-shared assemblies** (the `NetModules` core assembly, BCL/runtime assemblies, and any assemblies statically referenced by your host executable's `GetReferencedAssemblies()` or already in `AssemblyLoadContext.Default`) always resolve to `AssemblyLoadContext.Default` so CLR type identity (`is`, `typeof()`, `IsAssignableFrom`) matches everywhere.
   - **Dynamically discovered Event assemblies** (not statically referenced by the host) are loaded into collectible `AssemblyLoader`s owned by `EventCollection` and registered as shared collectible loaders. All Modules resolve references to those Event assemblies to the **exact same `Assembly` instance**, so cross-module Event matching (`e is MyCustomEvent`) works seamlessly while remaining 100% unloadable.
   - **Dynamically discovered Module assemblies** are each loaded into their own collectible `AssemblyLoader` owned by `ModuleContainer`. During discovery, `ModuleContainer` stores only the module's full type name (`string`) rather than pinning a `System.Type` reference, and clears `Module`, `ModuleType`, and `LoadContext` on `DeinitializeModule()`.
5. **Safe Unloading** - `AssemblyLoader.Unload()` uses atomic guards (`Interlocked.Exchange`), unsubscribes events, unregisters from the active and shared loader registries, frees shadow-copied native handles, clears internal assembly caches, and calls `base.Unload()` once-avoiding re-entrant unloads or finalizer corruption (`PrepareForAssemblyLoadContextRelease`).

### Live Updater Module Workflow

A live updater Module running inside your host application can update other Modules (and Event assemblies) without restarting the host:

#### Updating a Module Assembly Only

```csharp
ModuleName target = "MyCompany.Plugins.PricingModule";

// 1. Stop and unload the target module and its collectible AssemblyLoadContext
Host.Modules.UnloadModule(target);

// 2. Replace the DLL (and optional PDB) on disk - file is not locked!
File.Copy(stagedDllPath, existingDllPath, overwrite: true);

// 3. Reload the module (creates a fresh collectible AssemblyLoader and refreshes ModuleAttributes/Version)
Host.Modules.LoadModule(target);

// 4. Optional: encourage GC to reclaim the previous unloaded AssemblyLoadContext immediately
GC.Collect();
GC.WaitForPendingFinalizers();
GC.Collect();
```

#### Updating an Event Assembly + Dependent Modules

Because loaded Modules hold compiled references to Event types, unload dependent Modules before unloading Event assemblies:

```csharp
// 1. Unload all modules that reference the Event assembly being updated
Host.Modules.UnloadModules(dependentModuleNames);

// 2. Unload all collectible Event assemblies
Host.Events.UnloadEvents();

// 3. Overwrite Event DLL(s) and updated Module DLL(s) on disk
File.Copy(stagedEventsDll, targetEventsDll, overwrite: true);
File.Copy(stagedModuleDll, targetModuleDll, overwrite: true);

// 4. Re-import Events first, then import any newly added Modules and reload Modules
Host.Events.ImportEvents();
Host.Modules.ImportModules();
Host.Modules.LoadModules(dependentModuleNames);
```

> **Important for Live Updaters:** Ensure neither your host app nor other Modules retain strong references to instances, delegates, static caches, background threads, or `Type` objects from an unloaded Module or Event assembly. While any strong reference exists, the .NET GC cannot finalize the unloaded `CollectibleAssemblyLoadContext` (though disk files still remain unlocked).

### Dependency Resolution Order & Custom Callbacks

When a Module or Event assembly resolves a managed dependency, `AssemblyLoader.Load(AssemblyName)` checks in this order:

1. **Per-instance callback**: `loader.DependencyResolver` (`Func<AssemblyLoadContext, AssemblyName, Assembly>`)
2. **Global callback**: `ModuleHost.SetDependencyResolver(...)` / `AssemblyLoader.SetDependencyResolver(...)`
3. **Already loaded in the same `AssemblyLoader`**
4. **`AssemblyLoadContext.Default`** (already loaded assemblies & host-referenced assemblies)
5. **Active shared collectible loaders** (dynamically loaded Event assemblies)
6. **`AssemblyDependencyResolver`** (`.deps.json` alongside the assembly - loaded via `LoadFromAssemblyPathWithoutLock`)
7. **Directory probing** (assembly's directory and parent directory for `.dll` / `.exe` - loaded via `LoadFromAssemblyPathWithoutLock`)
8. **CLR default fallback** (for .NET BCL/runtime assemblies)

Native/unmanaged DLLs follow an analogous pipeline with `loader.UnmanagedDependencyResolver` and `ModuleHost.SetUnmanagedDependencyResolver(...)`.

#### Hooking Up Custom & `AppDomain` Callbacks

```csharp
// Wire AppDomain AssemblyResolve and TypeResolve into NetModules' shadow-loading resolvers
AppDomain.CurrentDomain.AssemblyResolve += ModuleHost.ResolveAssembly;
AppDomain.CurrentDomain.TypeResolve += ModuleHost.ResolveType;

// Override the global managed dependency hook (applied automatically by ModuleHost by default)
ModuleHost.SetDependencyResolver((loadContext, assemblyName) =>
{
    string candidate = Path.Combine(sharedPluginDepsDir, $"{assemblyName.Name}.dll");
    if (File.Exists(candidate) && loadContext is CollectibleAssemblyLoadContext collectible)
    {
        return collectible.LoadFromAssemblyPathWithoutLock(candidate);
    }

    return null;
});

// Override the global native DLL hook (applied automatically by ModuleHost by default)
ModuleHost.SetUnmanagedDependencyResolver((loadContext, libraryName) =>
{
    string nativePath = Path.Combine(nativeLibsDir, libraryName);
    if (File.Exists(nativePath) && loadContext is CollectibleAssemblyLoadContext collectible)
    {
        return collectible.LoadUnmanagedDllFromPathWithoutLock(nativePath);
    }

    return IntPtr.Zero;
});
```

---

## 8. Single-File Publishing (`<PublishSingleFile>true</PublishSingleFile>`) & Nested ModuleHosts

### Single-File Deployment Support

NetModules natively supports .NET single-file publishing (`<PublishSingleFile>true</PublishSingleFile>`), where `Assembly.Location` returns an empty string for bundled assemblies:

- **Automatic Executable-Location Working Directory**: When running from a single-file bundle, `ModuleHost.WorkingDirectory` and `Module.WorkingDirectory` (for bundled modules) automatically resolve from the launched single-file executable's directory on disk (`Environment.ProcessPath`, falling back to `AppContext.BaseDirectory`)—even if the process is launched from a different current working directory or uses self-extraction (`IncludeAllContentForSelfExtract`).
- **Explicit Override**: You can also supply a custom working directory explicitly via the `ModuleHost(Uri workingDirectory, string[] args = null)` constructor or by overriding `WorkingDirectory`.
- **Bundled + External Plugin Discovery**: `TypeManager` discovers both **bundled** Modules/Events packed inside the single-file `.exe` (via `AssemblyLoadContext.Default` and `TRUSTED_PLATFORM_ASSEMBLIES`) **and** **external** loose Module/Event `.dll` files placed alongside the `.exe` (or in depth-1 subdirectories), which continue to shadow-load into collectible `AssemblyLoader`s with zero file locks.

### Nested ModuleHosts & Directory Layout

By default, `ModuleHost` scans `WorkingDirectory` and **1 subdirectory level deep** (`directoryDepth: 1`). This supports clean folder isolation and even **Modules that are themselves `ModuleHost`s** with their own private child Modules:

```text
MyApplication/
├── MyApplication.exe              # Host executable (references NetModules.dll only)
├── NetModules.dll
├── Events/                        # Depth 1 - discovered by root ModuleHost
│   ├── MyApp.Orders.Events.dll
│   └── MyApp.Billing.Events.dll
├── Logging/                       # Depth 1 - discovered by root ModuleHost
│   └── MyApp.ConsoleLogging.dll
├── Orders/                        # Depth 1 - discovered by root ModuleHost
│   ├── MyApp.Orders.Module.dll    # (Can itself host a child ModuleHost!)
│   └── SubModules/                # Depth 2 - hidden from root ModuleHost, discovered by Orders' child host!
│       └── MyApp.Orders.TaxPlugin.dll
└── Updater/                       # Depth 1 - Live updater Module
    └── MyApp.LiveUpdater.dll
```

---

## 9. Sample Projects Walkthrough

- **[`NetModules.ChatBot.Events`](https://github.com/netmodules/NetModules/tree/main/NetModules.ChatBot.Events)** - Demonstrates the recommended Event-only assembly pattern (`ChatModuleEvent`, `ChatModuleEventInput`, `ChatModuleEventOutput`).
- **[`NetModules.ChatBot`](https://github.com/netmodules/NetModules/tree/main/NetModules.ChatBot)** - Implements `ChatModule` with `AutoLoad = false`, `LoadFirst = true`, self-dependency check, and `IEventPreHandler<ChatModuleEvent>` / `IEventPostHandler<ChatModuleEvent>`.
- **[`NetModules.BasicConsoleLogging`](https://github.com/netmodules/NetModules/tree/main/NetModules.BasicConsoleLogging)** - Demonstrates handling `LoggingEvent` (`LoadFirst = true`), color-coding by severity, and switching off `Trace` logs inside `OnAllModulesLoaded()`.
- **[`NetModules.TestApplication`](https://github.com/netmodules/NetModules/tree/main/NetModules.TestApplication)** - Hosts `BasicModuleHost`, loads modules, demonstrates `GetSolidEventFromName`, `CanHandleAsync`, `HandleAsync`, and interactive runtime commands (`unload modules`, `load modules`, `gc.collect()`).
- **[`NetModules.TestCancellableEvent`](https://github.com/netmodules/NetModules/tree/main/NetModules.TestCancellableEvent)** - Demonstrates `CancellableEvent<EmptyEventInput, EmptyEventOutput>`, `[EventHandler("NetModules.TestCancellableEvent.CancellableEventModule")]`, `CancellationTokenSource.CancelAfter(5000)`, and `host.TryHandle<CancellableEventModuleEvent>(...)`.

---

## 10. Best Practices & Troubleshooting

1. **Separate Events from Modules** - Keep `IEvent` classes in dedicated `*.Events` assemblies. When a debugger is attached, `ModuleCollection` logs a helpful warning if a Module assembly also exports concrete Events.
2. **Avoid Compile-Time References to Dynamic Plugins** - If you want a Module or Event assembly to be collectible and live-updatable, do **not** reference its types directly in your host executable's C# code (otherwise the CLR loads it into `AssemblyLoadContext.Default`). Communicate through `IEvent` / `Host.Events.GetSolidEventFromName(...)` or keep the shared Event contracts in a separate dynamically loaded Event assembly.
3. **Never Bypass `ModuleHost.Handle`** - Always dispatch via `Host.Handle`, `Host.TryHandle`, or `Host.HandleAsync` to avoid ghost events.
4. **Dispose `ModuleHost` on Shutdown** - Use `using var host = new MyModuleHost();` or call `host.Dispose()` so all Modules receive `OnUnloading()` / `OnUnloaded()` deterministically before process exit.
5. **Clean Up Background Resources in `OnUnloading()`** - Cancel tokens, stop timers, dispose streams, and unregister external event handlers inside `OnUnloading()` so collectible `AssemblyLoadContext`s have zero remaining roots and can be collected cleanly by GC.
6. **Check `CopyLocalLockFileAssemblies`** - When testing plugin discovery from NuGet packages in a host project, set `<CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>` if you want referenced package DLLs copied to the output directory for discovery.
