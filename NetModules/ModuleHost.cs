/*
    The MIT License (MIT)

    Copyright (c) 2026 John Earnshaw, NetModules Ltd.
    Repository Url: https://github.com/netmodules/netmodules/

    Permission is hereby granted, free of charge, to any person obtaining a copy
    of this software and associated documentation files (the "Software"), to deal
    in the Software without restriction, including without limitation the rights
    to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
    copies of the Software, and to permit persons to whom the Software is
    furnished to do so, subject to the following conditions:

    The above copyright notice and this permission notice shall be included in
    all copies or substantial portions of the Software.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
    IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
    FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
    AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
    LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
    OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
    THE SOFTWARE.
 */

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using NetModules.Interfaces;
using NetModules.Classes;
using NetModules.Events;

namespace NetModules
{
    /// <summary>
    /// <see cref="ModuleHost"/> implements the <see cref="IModuleHost"/> interface and is designed to be inherited in your own project.
    /// Functionality is included to discover and load modules from assemblies located within <see cref="ModuleHost.WorkingDirectory"/> and
    /// one subdirectory level deep via <see cref="ModuleHost.Modules"/> and <see cref="IModuleCollection.LoadModules(IList{ModuleName})"/>.
    /// It is possible to implement your own <see cref="IModuleHost"/> or extend <see cref="ModuleHost"/> if required.
    /// </summary>
    public abstract class ModuleHost : IModuleHost, IDisposable
    {
        readonly ModuleCollection _ModuleCollection;
        readonly EventCollection _EventCollection;
        readonly Dictionary<string, IEvent> _EventsInProgress;
        readonly ReadOnlyDictionary<string, IEvent> _ReadOnlyEventsInProgress;
        readonly object _shadowLoadersLock = new object();
        readonly List<AssemblyLoader> _shadowDependencyLoaders = new List<AssemblyLoader>();
        private bool _installedDefaultManagedResolver;
        private bool _installedDefaultUnmanagedResolver;
        private bool _disposed;

        /// <summary>
        /// Creates a new instance of <see cref="ModuleHost"/>. When using startup arguments in your application, you can pass them
        /// through to <see cref="ModuleHost"/> so they can be inspected by any <see cref="Module"/> that may require them.
        /// </summary>
        /// <param name="args">Optional startup arguments to expose to hosted modules via <see cref="Arguments"/>.</param>
        public ModuleHost(string[] args = null)
            : this(null, args)
        {
        }

        /// <summary>
        /// Creates a new instance of <see cref="ModuleHost"/> with an explicit <paramref name="workingDirectory"/> override
        /// (useful for custom plugin directories, sandboxing, or explicit single-file deployment overrides).
        /// </summary>
        /// <param name="workingDirectory">
        /// Optional working directory <see cref="Uri"/> used to discover modules, events, and dependencies.
        /// When <see langword="null"/>, automatically resolves from the host assembly's directory—or from the
        /// launched executable's directory when running as a single-file published app (<c>PublishSingleFile=true</c>).
        /// </param>
        /// <param name="args">Optional startup arguments to expose to hosted modules via <see cref="Arguments"/>.</param>
        public ModuleHost(Uri workingDirectory, string[] args = null)
        {
            if (workingDirectory != null)
            {
                _WorkingDirectory = workingDirectory;
            }

            if (args != null)
            {
                Arguments = args;
            }
            else
            {
                Arguments = new List<string>();
            }

            ConfigureDependencyResolvers();

            var eventCollection = new EventCollection(this);
            var moduleCollection = new ModuleCollection(this);

            // Create the events tracking list and a readonly wrapper to pass in the IModuleHost.EventsInProgress property.
            // We do this here since Host starts throwing a few LoggingEvent events into the system while importing and
            // loading, etc...
            _EventsInProgress = new Dictionary<string, IEvent>();
            _ReadOnlyEventsInProgress = new ReadOnlyDictionary<string, IEvent>(_EventsInProgress);

            eventCollection.ImportEvents();
            moduleCollection.ImportModules();

            _EventCollection = eventCollection;
            _ModuleCollection = moduleCollection;
        }


        /// <summary>
        /// Finalizes this <see cref="ModuleHost"/> instance and attempts to unload any remaining modules and events.
        /// </summary>
        ~ModuleHost()
        {
            Dispose(disposing: false);
        }

        /// <summary>
        /// Unloads all hosted modules, shadow dependency loaders, and collectible event assemblies, and suppresses finalization.
        /// </summary>
        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Releases hosted modules, shadow dependency loaders, and event assemblies managed by this <see cref="ModuleHost"/>.
        /// </summary>
        /// <param name="disposing">
        /// <see langword="true"/> when called from <see cref="Dispose()"/>;
        /// <see langword="false"/> when called from the finalizer.
        /// </param>
        protected virtual void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            try
            {
                _ModuleCollection?.UnloadModules(null);
                _EventCollection?.UnloadEvents();

                List<AssemblyLoader> loadersToUnload;
                lock (_shadowLoadersLock)
                {
                    loadersToUnload = new List<AssemblyLoader>(_shadowDependencyLoaders);
                    _shadowDependencyLoaders.Clear();
                }

                foreach (var loader in loadersToUnload)
                {
                    if (loader != null && loader.IsCollectible)
                    {
                        loader.Unload();
                    }
                }

                if (_installedDefaultManagedResolver
                    && ReferenceEquals(AssemblyLoader.GlobalDependencyResolver?.Target, this))
                {
                    SetDependencyResolver(null);
                }

                if (_installedDefaultUnmanagedResolver
                    && ReferenceEquals(AssemblyLoader.GlobalUnmanagedDependencyResolver?.Target, this))
                {
                    SetUnmanagedDependencyResolver(null);
                }
            }
            catch
            {
                // Avoid throwing exceptions during disposal or finalization.
            }
        }

        /// <summary>
        /// Configures NetModules' default shadow-loading managed and unmanaged dependency resolvers via
        /// <see cref="SetDependencyResolver(Func{AssemblyLoadContext, AssemblyName, Assembly})"/> and
        /// <see cref="SetUnmanagedDependencyResolver(Func{AssemblyLoadContext, string, IntPtr})"/>, and attaches
        /// <see cref="AssemblyLoader.AttachDefaultResolvingHandler"/>.
        /// Override this method in a derived <see cref="ModuleHost"/> to customize resolver registration.
        /// </summary>
        protected virtual void ConfigureDependencyResolvers()
        {
            if (AssemblyLoader.GlobalDependencyResolver == null)
            {
                SetDependencyResolver(ResolveDependency);
                _installedDefaultManagedResolver = true;
            }

            if (AssemblyLoader.GlobalUnmanagedDependencyResolver == null)
            {
                SetUnmanagedDependencyResolver(ResolveUnmanagedDependency);
                _installedDefaultUnmanagedResolver = true;
            }

            AssemblyLoader.AttachDefaultResolvingHandler();
        }

        /// <summary>
        /// Default shadow-loading managed dependency resolver applied by <see cref="ConfigureDependencyResolvers"/>.
        /// Searches <see cref="WorkingDirectory"/> and one subdirectory level deep for matching managed DLLs and loads them
        /// from memory streams with file handles closed immediately while retaining original file paths on disk.
        /// </summary>
        /// <param name="context">The <see cref="AssemblyLoadContext"/> requesting dependency resolution.</param>
        /// <param name="assemblyName">The <see cref="AssemblyName"/> of the dependency to resolve.</param>
        /// <returns>The shadow-loaded <see cref="Assembly"/> if found; otherwise, <see langword="null"/>.</returns>
        protected virtual Assembly ResolveDependency(AssemblyLoadContext context, AssemblyName assemblyName)
        {
            if (_disposed || assemblyName == null || string.IsNullOrWhiteSpace(assemblyName.Name))
            {
                return null;
            }

            // Preserve CLR type identity for host-shared contracts (NetModules, BCL, entry-referenced assemblies).
            if (AssemblyLoader.IsHostSharedAssembly(assemblyName.Name))
            {
                return null;
            }

            // Avoid duplicating assemblies already loaded in the requesting context or shared Event loaders.
            if (context is AssemblyLoader requestingLoader && requestingLoader.TryGetLocalAssembly(assemblyName.Name) != null)
            {
                return null;
            }

            if (AssemblyLoader.FindInSharedLoaders(assemblyName.Name) != null)
            {
                return null;
            }

            string candidatePath = FindDependencyFile(assemblyName.Name, new[] { ".dll", ".exe" }, includeNativeRuntimePaths: false);
            if (string.IsNullOrEmpty(candidatePath))
            {
                return null;
            }

            try
            {
                // Verify it is a managed PE assembly before attempting to shadow-load.
                AssemblyName.GetAssemblyName(candidatePath);

                if (context is CollectibleAssemblyLoadContext collectible && !collectible.IsUnloaded)
                {
                    return collectible.LoadFromAssemblyPathWithoutLock(candidatePath);
                }

                // When resolving for AssemblyLoadContext.Default or AppDomain.AssemblyResolve, shadow-load into a
                // tracked collectible AssemblyLoader so no OS file handle lock is held and the original path is retained.
                var shadowLoader = new AssemblyLoader(new Uri(candidatePath), keepAlive: false);
                var loaded = shadowLoader.Load();
                if (loaded != null)
                {
                    shadowLoader.RegisterAsShared();
                    lock (_shadowLoadersLock)
                    {
                        _shadowDependencyLoaders.Add(shadowLoader);
                    }

                    return loaded;
                }

                shadowLoader.Unload();
            }
            catch
            {
                // Ignore native binaries or unresolvable candidates and fall back to default resolution.
            }

            return null;
        }

        /// <summary>
        /// Default shadow-loading unmanaged (native) dependency resolver applied by <see cref="ConfigureDependencyResolvers"/>.
        /// Searches <see cref="WorkingDirectory"/>, one subdirectory level deep, and standard <c>runtimes/&lt;rid&gt;/native</c>
        /// folders for matching native libraries and loads them via shadow copy so the original file on disk is never locked on Windows.
        /// </summary>
        /// <param name="context">The <see cref="AssemblyLoadContext"/> requesting native library resolution.</param>
        /// <param name="unmanagedDllName">The requested unmanaged library name.</param>
        /// <returns>The loaded native library handle if found; otherwise, <see cref="IntPtr.Zero"/>.</returns>
        protected virtual IntPtr ResolveUnmanagedDependency(AssemblyLoadContext context, string unmanagedDllName)
        {
            if (_disposed || string.IsNullOrWhiteSpace(unmanagedDllName))
            {
                return IntPtr.Zero;
            }

            string candidatePath = FindNativeDependencyFile(unmanagedDllName);
            if (string.IsNullOrEmpty(candidatePath))
            {
                return IntPtr.Zero;
            }

            try
            {
                if (context is CollectibleAssemblyLoadContext collectible && !collectible.IsUnloaded)
                {
                    return collectible.LoadUnmanagedDllFromPathWithoutLock(candidatePath);
                }

                string shadowPath = CollectibleAssemblyLoadContext.CreateShadowCopyFile(candidatePath);
                if (!string.IsNullOrEmpty(shadowPath) && NativeLibrary.TryLoad(shadowPath, out IntPtr handle))
                {
                    return handle;
                }
            }
            catch
            {
                // Fall back to default native resolution.
            }

            return IntPtr.Zero;
        }

        private string FindNativeDependencyFile(string unmanagedDllName)
        {
            var extensions = new List<string>();
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                extensions.Add(".dll");
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                extensions.Add(".dylib");
            }
            else
            {
                extensions.Add(".so");
            }

            string found = FindDependencyFile(unmanagedDllName, extensions, includeNativeRuntimePaths: true);
            if (!string.IsNullOrEmpty(found))
            {
                return found;
            }

            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                && !unmanagedDllName.StartsWith("lib", StringComparison.OrdinalIgnoreCase))
            {
                return FindDependencyFile("lib" + unmanagedDllName, extensions, includeNativeRuntimePaths: true);
            }

            return null;
        }

        private string FindDependencyFile(string baseName, IEnumerable<string> extensions, bool includeNativeRuntimePaths)
        {
            if (string.IsNullOrWhiteSpace(baseName))
            {
                return null;
            }

            if (File.Exists(baseName))
            {
                return Path.GetFullPath(baseName);
            }

            string workingDir = null;
            try
            {
                var wd = WorkingDirectory;
                if (wd != null && wd.IsFile)
                {
                    workingDir = Path.GetFullPath(wd.LocalPath);
                }
            }
            catch
            {
                workingDir = null;
            }

            if (string.IsNullOrEmpty(workingDir) || !Directory.Exists(workingDir))
            {
                workingDir = AssemblyTools.GetSingleFileWorkingDirectory();
            }

            var searchDirs = new List<string> { workingDir };
            try
            {
                searchDirs.AddRange(Directory.GetDirectories(workingDir));
            }
            catch
            {
                // Ignore inaccessible subdirectories.
            }

            if (includeNativeRuntimePaths)
            {
                string rid = GetCurrentRuntimeIdentifier();
                if (!string.IsNullOrEmpty(rid))
                {
                    string runtimeNative = Path.Combine(workingDir, "runtimes", rid, "native");
                    if (Directory.Exists(runtimeNative))
                    {
                        searchDirs.Add(runtimeNative);
                    }
                }
            }

            string trimmedName = baseName;
            foreach (var ext in extensions)
            {
                if (trimmedName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                {
                    trimmedName = trimmedName.Substring(0, trimmedName.Length - ext.Length);
                    break;
                }
            }

            foreach (var dir in searchDirs)
            {
                string direct = Path.Combine(dir, baseName);
                if (File.Exists(direct))
                {
                    return Path.GetFullPath(direct);
                }

                foreach (var ext in extensions)
                {
                    string withExt = Path.Combine(dir, trimmedName + ext);
                    if (File.Exists(withExt))
                    {
                        return Path.GetFullPath(withExt);
                    }
                }
            }

            return null;
        }

        private static string GetCurrentRuntimeIdentifier()
        {
            string os = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "win"
                : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "osx"
                : RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "linux"
                : null;

            if (os == null)
            {
                return null;
            }

            string arch = RuntimeInformation.ProcessArchitecture switch
            {
                Architecture.X64 => "x64",
                Architecture.X86 => "x86",
                Architecture.Arm64 => "arm64",
                Architecture.Arm => "arm",
                _ => null
            };

            return arch != null ? $"{os}-{arch}" : null;
        }

        /// <summary>
        /// Registers a global managed assembly dependency resolution callback used by NetModules' <see cref="AssemblyLoader"/>
        /// when resolving dependencies for module and event assemblies. Pass <see langword="null"/> to clear the callback.
        /// </summary>
        /// <param name="resolver">
        /// A callback receiving the requesting <see cref="AssemblyLoadContext"/> and <see cref="AssemblyName"/> and returning
        /// the resolved <see cref="Assembly"/>, or <see langword="null"/> to fall back to default resolution.
        /// </param>
        public static void SetDependencyResolver(Func<AssemblyLoadContext, AssemblyName, Assembly> resolver)
        {
            AssemblyLoader.SetDependencyResolver(resolver);
        }

        /// <summary>
        /// Registers a global unmanaged (native) DLL resolution callback used by NetModules' <see cref="AssemblyLoader"/>.
        /// Pass <see langword="null"/> to clear the callback.
        /// </summary>
        /// <param name="resolver">
        /// A callback receiving the requesting <see cref="AssemblyLoadContext"/> and unmanaged library name and returning
        /// a native library handle, or <see cref="IntPtr.Zero"/> to fall back to default resolution.
        /// </param>
        public static void SetUnmanagedDependencyResolver(Func<AssemblyLoadContext, string, IntPtr> resolver)
        {
            AssemblyLoader.SetUnmanagedDependencyResolver(resolver);
        }

        /// <summary>
        /// Callback compatible with <see cref="AppDomain.AssemblyResolve"/> that resolves assemblies from active
        /// NetModules collectible loaders or shadow-loads them from disk without holding file locks.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="args">The <see cref="ResolveEventArgs"/> describing the assembly to resolve.</param>
        /// <returns>The resolved <see cref="Assembly"/> if found; otherwise, <see langword="null"/>.</returns>
        public static Assembly ResolveAssembly(object sender, ResolveEventArgs args)
        {
            return AssemblyLoader.ResolveAppDomainAssembly(sender, args);
        }

        /// <summary>
        /// Callback compatible with <see cref="AppDomain.TypeResolve"/> that locates the <see cref="Assembly"/>
        /// defining the requested type across active NetModules collectible loaders and <see cref="AssemblyLoadContext.Default"/>.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="args">The <see cref="ResolveEventArgs"/> describing the type name to resolve.</param>
        /// <returns>The <see cref="Assembly"/> defining the requested type if found; otherwise, <see langword="null"/>.</returns>
        public static Assembly ResolveType(object sender, ResolveEventArgs args)
        {
            return AssemblyLoader.ResolveAppDomainType(sender, args);
        }


        /// <summary>
        /// The <see cref="IModuleCollection"/> contains any discovered <see cref="Module"/> types and methods to invoke instances
        /// of loaded modules.
        /// </summary>
        public virtual IModuleCollection Modules
        {
            get
            {
                return _ModuleCollection;
            }
        }


        /// <summary>
        /// The <see cref="IEventCollection"/> contains all known <see cref="IEvent"/> types and contains methods that can instantiate
        /// them.
        /// </summary>
        public virtual IEventCollection Events
        {
            get
            {
                return _EventCollection;
            }
        }


        /// <summary>
        /// If any arguments are passed to the <see cref="ModuleHost"/> while invoking its constructor, these arguments will be added to
        /// this property so that <see cref="Module"/> instances can inspect them for directives.
        /// </summary>
        public virtual IList<string> Arguments { get; } = new List<string>();


        Uri _WorkingDirectory;

        /// <summary>
        /// Returns the system directory from where this <see cref="ModuleHost"/> instance is running. This is useful for loading other
        /// resources or creating files and writing data alongside the <see cref="ModuleHost"/> instance.
        /// </summary>
        public virtual Uri WorkingDirectory
        {
            get
            {
                if (_WorkingDirectory == null)
                {
                    _WorkingDirectory = AssemblyTools.GetPathToAssembly(GetType());
                }

                return _WorkingDirectory;
            }
        }

        string _ApplicationName;

        /// <summary>
        /// Returns the invoking application name via <see cref="System.Reflection"/>.GetCallingAssembly().
        /// </summary>
        public virtual string ApplicationName
        {
            get
            {
                if (_ApplicationName == null)
                {
                    _ApplicationName = System.Reflection.Assembly.GetCallingAssembly().GetName().Name;
                }

                return _ApplicationName;
            }
        }


        /// <summary>
        /// Any <see cref="IEvent"/> passed to <see cref="ModuleHost.Handle(IEvent)"/> will be added to this dictionary
        /// and removed once it has been processed. This property allows other <see cref="IModule"/> instances to monitor
        /// events within the system. Any ghost events will not be visible here. Ghost events are <see cref="IEvent"/>
        /// instances that are passed to <see cref="Module.Handle(IEvent)"/> directly. Ghost events are not recommended.
        /// </summary>
        public virtual IReadOnlyDictionary<string, IEvent> EventsInProgress {
            get
            {
                return _ReadOnlyEventsInProgress;
            }
        }


        /// <summary>
        /// Checks whether any loaded <see cref="IModule"/> can handle the specified <see cref="IEvent"/>.
        /// Always prefer dispatching and checking events through <see cref="IModuleHost"/> rather than invoking
        /// <see cref="Module.Handle(IEvent)"/> directly, as direct invocation creates untracked ghost events.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> instance to check.</param>
        /// <returns><see langword="true"/> if at least one loaded module can handle <paramref name="e"/>; otherwise, <see langword="false"/>.</returns>
        public virtual bool CanHandle(IEvent e)
        {
            if (_ModuleCollection != null)
            {
                return _ModuleCollection.CanHandle(e);
            }

            return false;
        }


        /// <summary>
        /// Asynchronously checks whether any loaded <see cref="IModule"/> can handle the specified <see cref="IEvent"/>.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> instance to check.</param>
        /// <returns>A task returning <see langword="true"/> if at least one loaded module can handle <paramref name="e"/>; otherwise, <see langword="false"/>.</returns>
        public virtual async Task<bool> CanHandleAsync(IEvent e)
        {
            return await Task.Run(() => CanHandle(e));
        }


        /// <summary>
        /// Dispatches an <see cref="IEvent"/> through all applicable pre-handlers, loaded module handlers (in priority order
        /// until <see cref="IEvent.Handled"/> is <see langword="true"/>), and post-handlers, while tracking the event in
        /// <see cref="EventsInProgress"/>.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> instance to process.</param>
        public virtual void Handle(IEvent e)
        {
            // We don't want to do any trace logging here if the event type is LoggingEvent as this will
            // cause a LoggingEvent trace loop (StackOverflowException)...
            var isLoggingEvent = e is LoggingEvent;

            if (!isLoggingEvent)
            {
                Log(LoggingEvent.Severity.Trace
                    , Constants._ModuleHostEventReceived
                    , e is ISensitiveEvent ? e.Name : e);
            }

            // We generate a unique ID for the event and add it to the IEvent.Meta dictionary. This unique ID can be used to
            // Track and monitor the event during the handling process through the exposed EventsInProgress property.
            var id = GenerateEventId(e);
            e.SetMetaValueInternal(Constants._MetaId, id, false, true);

            lock (_EventsInProgress)
            {
                _EventsInProgress.Add(id, e);

                if (!isLoggingEvent)
                {
                    Log(LoggingEvent.Severity.Trace
                    , string.Format(Constants._ModuleHostTotalEventsInStack
                    , _EventsInProgress.Count));
                }
            }

            // Added try/finally block to ensure that events that throw an exception are still removed from the EventsInProgress
            // list. A try block without the catch will bubble any exceptions thrown.
            try
            {
                // Pass the event over to the ModuleCollection for handling. This keeps things more readable in this class.
                if (_ModuleCollection != null)
                {
                    _ModuleCollection.Handle(e);
                }
            }
            catch(Exception ex)
            {
                // If an exception is thrown while handling an event, we attempt to log the exception and the event that caused it.
                // If the current event is a LoggingEvent, we don't want to log the exception as this may cause a loop.
                if (!isLoggingEvent)
                {
                    Log(LoggingEvent.Severity.Error
                        , Constants._ModuleHostEventException
                        , e is ISensitiveEvent ? e.Name : e
                        , ex);

                }
            }
            finally
            {
                if (!isLoggingEvent)
                {
                    Log(LoggingEvent.Severity.Trace
                        , Constants._ModuleHostEventProcessed, string.Format(Constants._ModuleHostEventHandled, e is IUnhandledEvent ? "Unhandleable" : e.Handled)
                        , e is ISensitiveEvent ? e.Name : e);
                }

                // Once the event is completed we need to remove it from the EventsInProgress list.
                lock (_EventsInProgress)
                {
                    _EventsInProgress.Remove(id);

                    if (!isLoggingEvent)
                    {
                        Log(LoggingEvent.Severity.Trace
                        , string.Format(Constants._ModuleHostTotalEventsInStack
                        , _EventsInProgress.Count));
                    }
                }
            }
        }


        /// <summary>
        /// Dispatches <paramref name="inEvent"/> via <see cref="Handle(IEvent)"/>, outputs the processed event via
        /// <paramref name="outEvent"/>, and returns whether <see cref="IEvent.Handled"/> was set to <see langword="true"/>.
        /// </summary>
        /// <param name="inEvent">The <see cref="IEvent"/> instance to handle.</param>
        /// <param name="outEvent">The same <see cref="IEvent"/> instance after handling.</param>
        /// <returns><see langword="true"/> if the event was marked as handled; otherwise, <see langword="false"/>.</returns>
        public virtual bool TryHandle(IEvent inEvent, out IEvent outEvent)
        {
            Handle(inEvent);
            outEvent = inEvent;
            return inEvent.Handled;
        }

        /// <summary>
        /// Dispatches a strongly typed event via <see cref="Handle(IEvent)"/>, outputs the processed event via
        /// <paramref name="outEvent"/>, and returns whether <see cref="IEvent.Handled"/> was set to <see langword="true"/>.
        /// </summary>
        /// <typeparam name="E">The concrete event type implementing <see cref="IEvent"/>.</typeparam>
        /// <param name="inEvent">The event instance to handle.</param>
        /// <param name="outEvent">The same event instance after handling.</param>
        /// <returns><see langword="true"/> if the event was marked as handled; otherwise, <see langword="false"/>.</returns>
        public virtual bool TryHandle<E>(E inEvent, out E outEvent) where E: IEvent
        {
            Handle(inEvent);
            outEvent = inEvent;
            return inEvent.Handled;
        }


        /// <summary>
        /// Asynchronously dispatches an <see cref="IEvent"/> for handling. If <paramref name="e"/> implements
        /// <see cref="ICancellable"/>, the provided <paramref name="cancellationToken"/> is assigned to it before execution.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> instance to handle.</param>
        /// <param name="cancellationToken">A token used to request cancellation of asynchronous handling.</param>
        /// <returns>A task returning the processed <see cref="IEvent"/> instance.</returns>
        public virtual async Task<IEvent> HandleAsync(IEvent e, CancellationToken cancellationToken)
        {
            return await Task.Run(() =>
            {
                if (e is ICancellable c && c.CancellationToken != cancellationToken)
                {
                    c.SetCancelToken(cancellationToken);
                }

                Handle(e);
                return e;
            }, cancellationToken);
        }


        /// <summary>
        /// Internal method for generating a unique event id.
        /// </summary>
        private string GenerateEventId(IEvent e)
        {
            return Guid.NewGuid().ToString("N");
        }

        /// <summary>
        /// Raises a <see cref="LoggingEvent"/> with the specified <paramref name="severity"/> and <paramref name="arguments"/>
        /// and dispatches it through <see cref="Handle(IEvent)"/>. If no loaded module handles <see cref="LoggingEvent"/>,
        /// logging fails silently to prevent recursive logging loops.
        /// </summary>
        /// <param name="severity">The severity level of the log entry.</param>
        /// <param name="arguments">One or more objects or messages to include in the log entry.</param>
        public virtual void Log(LoggingEvent.Severity severity, params object[] arguments)
        {
            /*
             * This overridable method creates a LoggingEvent, populates its properties and passes it to the Handle method for handling.
             * If a module does not exist to handle an IEvent of type LoggingEvent logging will fail silently. If we were to attempt
             * logging of a failed LoggingEvent we would create an infinite loop of logging fails... I hear StackOverflowException.
             */

            if (arguments != null && arguments.Length > 0)
            {
                // We insert the application name at index 0 of the arguments array, and raise a LoggingEvent
                // so that it can processed by any LoggingEvent event handlers.
                var loggingEvent = new LoggingEvent
                {
                    Input = new LoggingEventInput
                    {
                        Severity = severity,
                        Arguments = arguments.ToList()
                    }
                };

                loggingEvent.Input.Arguments.Insert(0, ApplicationName);
                Handle(loggingEvent);
            }
        }
    }
}
