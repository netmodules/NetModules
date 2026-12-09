![NetModules - Modular, Event-Driven Building Blocks for .NET](https://raw.githubusercontent.com/netmodules/NetModules/main/assets/banner.png)
[![NuGet](https://img.shields.io/nuget/v/NetModules.svg?style=flat-square&logo=nuget&color=004880)](https://www.nuget.org/packages/NetModules/) [![Downloads](https://img.shields.io/nuget/dt/NetModules.svg?style=flat-square&logo=nuget&color=0078D4)](https://www.nuget.org/packages/NetModules) [![Stars](https://img.shields.io/github/stars/netmodules/NetModules?style=flat-square&logo=github)](https://github.com/netmodules/NetModules) [![License](https://img.shields.io/badge/License-MIT-green?style=flat-square)](https://tldrlegal.com/license/mit-license) [![Frameworks](https://img.shields.io/badge/.NET-6.0%20%7C%208.0%20%7C%2010.0-512BD4?style=flat-square&logo=dotnet)](https://dotnet.microsoft.com/) [![NetModules](https://img.shields.io/badge/Organization-NetModules%20Ltd-0EA5E9.svg)](https://github.com/netmodules)

# NetModules

### Snap-Together, Event-Driven Building Blocks for Modular .NET Applications

**Build applications like Lego bricks.**  
Snap independent **Modules** together around strongly typed **Events**, route requests through a central **ModuleHost**, and hot-unload or live-update plugins at runtime-without tight coupling or file locks.

[Quick Start](#-quick-start) • [Architecture](#-what-is-netmodules) • [Live Unloading](#-hot-unloading--live-updates) • [Full Documentation](https://github.com/netmodules/NetModules/blob/main/DOCUMENTATION.md) • [Examples](#-included-examples)

---

## 🧩 What Is NetModules?

**NetModules** is an open-source, cross-platform **.NET** framework for constructing scalable, event-driven, plugin-based applications using a **deferred-responsibility** architecture.

Think of your application as a set of **interlocking Lego bricks**:

- Every **Module** is a self-contained brick with a single responsibility (logging, storage, authentication, AI chat, payments, UI, live updating, etc.).
- Modules **never call each other directly**. Instead, when the core application-or any Module-needs data or wants work performed, it creates a strongly typed **Event** (with `Input` parameters) and dispatches it to the **ModuleHost**.
- The **ModuleHost** discovers which loaded **Module(s)** can handle that Event type, routes it through any pre-handlers, executes eligible handlers in priority order until the Event is marked `Handled`, populates the Event's `Output`, and runs any post-handlers.

### Why Deferred Responsibility?

Imagine your application currently logs to the console or a local file. Six months later, you decide to stream logs to Elasticsearch, Datadog, or a database.

With NetModules, **you don't touch a single existing Module**. Every Module keeps raising `LoggingEvent` (or calling `Log(...)`). You simply drop in a new logging Module DLL-or swap out the old one live-and the entire application immediately gains the new capability.

```mermaid
flowchart LR
    App["Core App / Requesting Module"] -->|"1. Raise Event&lt;Input, Output&gt;"| Host["ModuleHost"]
    Host -->|"2. OnBeforeHandle"| Pre["Pre-Handlers"]
    Pre -->|"3. Priority-Ordered Dispatch"| M1["Module A\n(CanHandle = true)"]
    M1 -->|"If !Handled"| M2["Module B\n(CanHandle = true)"]
    M1 -->|"If Handled = true"| Post["Post-Handlers"]
    M2 -->|"4. OnHandled"| Post
    Post -->|"5. Return Event with Output"| App
```

---

## ✨ Key Features

- **🧱 True Lego-Style Modularity** - Decouple contracts (`Event` assemblies) from implementations (`Module` assemblies) so features can be added, swapped, reordered, or removed without recompiling the core app.
- **📨 Strongly Typed Request/Response Events** - `Event<TInput, TOutput>` carries structured inputs, outputs, and extensible metadata (`Meta`) between completely isolated modules.
- **🎯 Priority, Broadcast & Strict Routing** - Control load order (`LoadFirst`, `LoadPriority`), execution order (`HandlePriority`), broadcast events (`UnhandledEvent<I, O>`), cancellable work (`CancellableEvent<I, O>`), sensitive-data redaction (`ISensitiveEvent`), and strict handler allow-lists (`[EventHandler]`).
- **🔍 Pre- & Post-Handling Hooks** - Intercept, enrich, audit, or time any event before and after dispatch with `IEventPreHandler<T>` and `IEventPostHandler<T>`.
- **♻️ Collectible Assembly Unloading & Zero File Locks** - External Module and Event assemblies are loaded into collectible `AssemblyLoadContext`s from memory streams so Windows/Linux file handles are **never locked**-enabling a **live updater Module** inside the running app to unload, overwrite, and reload DLLs at runtime.
- **🔌 Built-In & Custom Dependency Resolution** - Automatically resolves `.deps.json` dependencies, shared host contracts, and shared collectible Event assemblies-with explicit callback hooks (`ModuleHost.SetDependencyResolver` / `AssemblyLoader.SetDependencyResolver`) when you need custom resolution.
- **🌐 Cross-Platform .NET** - Multi-targeted for **.NET 6.0**, **.NET 8.0**, and **.NET 10.0** on Windows, Linux, and macOS.

---

## 📦 Installation

NetModules is available on [NuGet](https://www.nuget.org/packages/NetModules).

**Using the .NET CLI:**
```bash
dotnet add package NetModules
```

**Using the Visual Studio Package Manager Console:**
```powershell
Install-Package NetModules
```

---

## 🚀 Quick Start

> **Best Practice:** Place your **Events** in a lightweight class library (e.g., `MyApp.Weather.Events.dll`) separate from your **Modules** (`MyApp.Weather.Module.dll`). That way, any Module can raise a `WeatherEvent` without taking a dependency on the Module that implements it!

### 1. Declare an Event (Contract Brick)

```csharp
using NetModules;
using NetModules.Interfaces;

public struct WeatherEventInput : IEventInput
{
    public string City { get; set; }
}

public struct WeatherEventOutput : IEventOutput
{
    public double TemperatureCelsius { get; set; }
    public string Summary { get; set; }
}

public class WeatherEvent : Event<WeatherEventInput, WeatherEventOutput>
{
    // Use a globally unique reverse-DNS / namespace-style event name.
    public override EventName Name { get; } = "MyApp.Weather.WeatherEvent";
}
```

### 2. Implement a Module (Behavior Brick)

```csharp
using NetModules;
using NetModules.Interfaces;

[Module(
    Description = "Provides current weather data for requested cities.",
    HandlePriority = 0,
    LoadPriority = 0)]
public class WeatherModule : Module
{
    public override bool CanHandle(IEvent e) => e is WeatherEvent;

    public override void Handle(IEvent e)
    {
        if (e is WeatherEvent weather)
        {
            // Fetch or compute data using weather.Input
            weather.Output = new WeatherEventOutput
            {
                TemperatureCelsius = 19.5,
                Summary = $"Partly cloudy in {weather.Input.City}"
            };

            // Mark Handled = true to stop propagation to lower-priority handlers
            weather.Handled = true;
        }
    }
}
```

### 3. Boot a `ModuleHost` and Dispatch Events

```csharp
using NetModules;

public class AppModuleHost : ModuleHost
{
    public AppModuleHost(string[] args = null) : base(args) { }
}

// 1. Initialize host (automatically discovers Event and Module assemblies)
using var host = new AppModuleHost(args);

// 2. Load discovered modules in priority order
host.Modules.LoadModules();

// 3. Dispatch an event with TryHandle (or Handle / HandleAsync)
var request = new WeatherEvent
{
    Input = new WeatherEventInput { City = "London" }
};

if (host.TryHandle(request, out var result))
{
    Console.WriteLine($"{result.Output.Summary} ({result.Output.TemperatureCelsius}°C)");
}
```

Inside any loaded `Module`, `this.Host` gives direct access to the hosting `IModuleHost`-so Modules can seamlessly raise Events to collaborate with any other loaded Module without knowing which Module will fulfill the request.

---

## ♻️ Hot Unloading & Live Updates

NetModules uses `CollectibleAssemblyLoadContext` and `AssemblyLoader` to load external Module and Event DLLs into memory streams (`LoadFromStream`)-meaning **no OS file lock is held on `.dll` or `.pdb` files**, and assemblies can be cleanly unloaded from memory so a live updater Module can replace them in place:

```csharp
// 1. Unload a module (invokes OnUnloading/OnUnloaded and unloads its collectible ALC)
host.Modules.UnloadModule("MyApp.Weather.WeatherModule");

// 2. Optional: if updating Event contracts too, unload dependent modules first, then:
// host.Events.UnloadEvents();

// 3. Overwrite MyApp.Weather.Module.dll (and/or Events DLL) on disk - no file lock!
File.Copy(downloadedUpdatePath, targetDllPath, overwrite: true);

// 4. Reload updated Events (if unloaded) and Module
// host.Events.ImportEvents();
host.Modules.LoadModule("MyApp.Weather.WeatherModule");
```

### Shadow-Loading Dependency Resolution Hookup

`ModuleHost` automatically applies shadow-loading managed and unmanaged dependency resolvers via `ConfigureDependencyResolvers()` (`SetDependencyResolver` / `SetUnmanagedDependencyResolver`), reading DLLs via `FileStream`, closing file handles immediately, and retaining original file paths on disk so Windows never locks module, event, or native DLLs.

You can also hook `AppDomain` resolution callbacks or register custom overrides:

```csharp
// Wire AppDomain AssemblyResolve and TypeResolve into NetModules' shadow-loading resolvers
AppDomain.CurrentDomain.AssemblyResolve += ModuleHost.ResolveAssembly;
AppDomain.CurrentDomain.TypeResolve += ModuleHost.ResolveType;

// Or override the global managed dependency resolver callback
ModuleHost.SetDependencyResolver((context, assemblyName) =>
{
    var customPath = Path.Combine(customLibFolder, $"{assemblyName.Name}.dll");
    if (File.Exists(customPath) && context is CollectibleAssemblyLoadContext collectible)
    {
        return collectible.LoadFromAssemblyPathWithoutLock(customPath);
    }

    return null; // Fall back to NetModules' built-in resolution
});
```

See the [Full Documentation](https://github.com/netmodules/NetModules/blob/main/DOCUMENTATION.md#7-collectible-assembly-unloading-live-updates--dependency-resolution) for complete details on GC collection, native DLL hooks, and live-updater best practices.

---

## 📂 Included Examples

This repository ships with runnable examples demonstrating core NetModules patterns:

| Project | Description |
| :--- | :--- |
| **[NetModules](https://github.com/netmodules/NetModules/tree/main/NetModules)** | The core NetModules framework class library (`net6.0;net8.0;net10.0`). |
| **[NetModules.ChatBot.Events](https://github.com/netmodules/NetModules/tree/main/NetModules.ChatBot.Events)** | Standalone Event contract library (`ChatModuleEvent`, `ChatModuleEventInput`, `ChatModuleEventOutput`). |
| **[NetModules.ChatBot](https://github.com/netmodules/NetModules/tree/main/NetModules.ChatBot)** | Example chatbot Module demonstrating `[Module]`, `AutoLoad = false`, `LoadFirst`, and `IEventPreHandler`/`IEventPostHandler`. |
| **[NetModules.BasicConsoleLogging](https://github.com/netmodules/NetModules/tree/main/NetModules.BasicConsoleLogging)** | Example Module handling the built-in broadcast `LoggingEvent` with color-coded console output. |
| **[NetModules.TestApplication](https://github.com/netmodules/NetModules/tree/main/NetModules.TestApplication)** | Interactive console app hosting the chatbot & logger, with commands (`unload modules`, `load modules`, `gc.collect()`). |
| **[NetModules.TestCancellableEvent](https://github.com/netmodules/NetModules/tree/main/NetModules.TestCancellableEvent)** | Demonstrates `CancellableEvent<I, O>`, `[EventHandler]` strict routing, `TryHandle<E>`, and `CancellationToken` handling. |

---

## 📖 Documentation

Read the complete developer guide and architecture reference in **[DOCUMENTATION.md](https://github.com/netmodules/NetModules/blob/main/DOCUMENTATION.md)**, covering:

- Architectural Principles & Nested `ModuleHost`s
- Events (`Event<I, O>`, `CancellableEvent<I, O>`, `UnhandledEvent<I, O>`, `ISensitiveEvent`, Metadata)
- Modules, Attributes, Priorities & Lifecycle Callbacks
- Pre-Handlers, Post-Handlers & Strict Event Routing
- Built-In Events (`LoggingEvent` & `GetSettingEvent`)
- Collectible Assembly Unloading, Live Updater Architecture & Dependency Callbacks

---

## 🤝 Contributing

Contributions, bug reports, and feature ideas are welcome!

1. Fork [netmodules/NetModules](https://github.com/netmodules/NetModules).
2. Create a feature branch and make your improvements.
3. Ensure the solution builds cleanly with full XML documentation.
4. Open a pull request or start a discussion on the [GitHub Issues](https://github.com/netmodules/NetModules/issues) board.

---

## 📄 License

NetModules is open-source software licensed under the **MIT License**.  
Copyright © 2026 John Earnshaw, **[NetModules Ltd](https://netmodules.net/)**.
