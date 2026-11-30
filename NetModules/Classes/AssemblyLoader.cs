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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;

namespace NetModules.Classes
{
    /// <summary>
    /// A collectible <see cref="AssemblyLoadContext"/> designed for shadow-loading and unloading NetModules
    /// module and event assemblies without locking files on disk, while retaining original file paths and
    /// resolving shared contracts and managed/unmanaged dependencies.
    /// </summary>
    public class AssemblyLoader : CollectibleAssemblyLoadContext
    {
        private static readonly object StaticRegistryLock = new object();
        private static readonly List<WeakReference<AssemblyLoader>> ActiveLoaders = new List<WeakReference<AssemblyLoader>>();
        private static readonly List<WeakReference<AssemblyLoader>> SharedLoaders = new List<WeakReference<AssemblyLoader>>();
        private static readonly HashSet<string> HostReferencedAssemblyNames = BuildHostReferencedAssemblyNames();
        private static Func<AssemblyLoadContext, AssemblyName, Assembly> _globalDependencyResolver;
        private static Func<AssemblyLoadContext, string, IntPtr> _globalUnmanagedDependencyResolver;
        private static bool _defaultResolvingAttached;

        [ThreadStatic]
        private static HashSet<string> _resolvingAssemblies;

        [ThreadStatic]
        private static HashSet<string> _resolvingTypes;

        private readonly object _padlock = new object();
        private readonly Dictionary<string, Assembly> _localAssemblies = new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);
        private AssemblyDependencyResolver _dependencyResolver;
        private bool _isRegisteredActive;
        private bool _isRegisteredShared;

        /// <summary>
        /// Gets the original identifier (file path or assembly full name) used to construct this loader.
        /// </summary>
        public string AssemblyIdentifier { get; private set; }

        /// <summary>
        /// Gets the primary <see cref="Assembly"/> loaded by this <see cref="AssemblyLoader"/>,
        /// or <see langword="null"/> if not yet loaded or already unloaded.
        /// </summary>
        public Assembly LoadedAssembly { get; private set; }

        /// <summary>
        /// Gets a value indicating whether this loader was configured as non-collectible (kept alive for the process lifetime).
        /// </summary>
        internal bool KeepAlive { get; private set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="AssemblyLoader"/> class targeting an assembly by <see cref="AssemblyName"/>.
        /// </summary>
        /// <param name="name">The <see cref="AssemblyName"/> identifying the assembly to load.</param>
        /// <param name="keepAlive">
        /// If <see langword="true"/>, creates a non-collectible load context that remains alive for the lifetime of the process;
        /// if <see langword="false"/> (default), creates a collectible load context that can be unloaded.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="name"/> is <see langword="null"/>.</exception>
        public AssemblyLoader(AssemblyName name, bool keepAlive = false)
            : base(name?.Name, isCollectible: !keepAlive)
        {
            if (name == null)
            {
                throw new ArgumentException($"{nameof(AssemblyLoader)} {nameof(name)} argument can not be null.", nameof(name));
            }

            AssemblyIdentifier = name.FullName;
            KeepAlive = keepAlive;
            RegisterAsActive();
            AttachEvents();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="AssemblyLoader"/> class targeting a local assembly file via <see cref="Uri"/>.
        /// </summary>
        /// <param name="path">A file <see cref="Uri"/> pointing to the local assembly file.</param>
        /// <param name="keepAlive">
        /// If <see langword="true"/>, creates a non-collectible load context that remains alive for the lifetime of the process;
        /// if <see langword="false"/> (default), creates a collectible load context that can be unloaded.
        /// </param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="path"/> is <see langword="null"/> or not a local file URI.</exception>
        public AssemblyLoader(Uri path, bool keepAlive = false)
            : base(path != null && path.IsFile ? Path.GetFileNameWithoutExtension(path.LocalPath) : null, isCollectible: !keepAlive)
        {
            if (path == null || !path.IsFile)
            {
                throw new ArgumentException($"{nameof(AssemblyLoader)} {nameof(path)} argument must be a System.Uri that targets a local file.", nameof(path));
            }

            AssemblyIdentifier = Path.GetFullPath(path.LocalPath);
            KeepAlive = keepAlive;

            try
            {
                if (File.Exists(AssemblyIdentifier))
                {
                    _dependencyResolver = new AssemblyDependencyResolver(AssemblyIdentifier);
                }
            }
            catch
            {
                // Not all directories contain a .deps.json file or valid managed component manifest; fallback probing handles these.
                _dependencyResolver = null;
            }

            RegisterAsActive();
            AttachEvents();
        }

        /// <summary>
        /// Registers a global managed assembly dependency resolution callback invoked by all <see cref="AssemblyLoader"/> instances
        /// before falling back to built-in resolution. Pass <see langword="null"/> to clear the callback.
        /// </summary>
        /// <param name="resolver">
        /// A callback receiving the requesting <see cref="AssemblyLoadContext"/> and <see cref="AssemblyName"/> and returning
        /// the resolved <see cref="Assembly"/>, or <see langword="null"/> to continue with default resolution.
        /// </param>
        public static void SetDependencyResolver(Func<AssemblyLoadContext, AssemblyName, Assembly> resolver)
        {
            _globalDependencyResolver = resolver;
        }

        /// <summary>
        /// Gets the currently registered global managed dependency resolver callback, if any.
        /// </summary>
        internal static Func<AssemblyLoadContext, AssemblyName, Assembly> GlobalDependencyResolver => _globalDependencyResolver;

        /// <summary>
        /// Registers a global unmanaged (native) DLL resolution callback invoked by all <see cref="AssemblyLoader"/> instances
        /// before falling back to built-in native library probing. Pass <see langword="null"/> to clear the callback.
        /// </summary>
        /// <param name="resolver">
        /// A callback receiving the requesting <see cref="AssemblyLoadContext"/> and unmanaged library name and returning
        /// a native library handle, or <see cref="IntPtr.Zero"/> to continue with default resolution.
        /// </param>
        public static void SetUnmanagedDependencyResolver(Func<AssemblyLoadContext, string, IntPtr> resolver)
        {
            _globalUnmanagedDependencyResolver = resolver;
        }

        /// <summary>
        /// Gets the currently registered global unmanaged dependency resolver callback, if any.
        /// </summary>
        internal static Func<AssemblyLoadContext, string, IntPtr> GlobalUnmanagedDependencyResolver => _globalUnmanagedDependencyResolver;

        /// <summary>
        /// Attaches <see cref="ResolveDependency(AssemblyLoadContext, AssemblyName)"/> to <see cref="AssemblyLoadContext.Default"/>'s
        /// <see cref="AssemblyLoadContext.Resolving"/> event so libraries running in the default load context can resolve
        /// NetModules assemblies (such as shadow-loaded Event or dependency assemblies).
        /// </summary>
        public static void AttachDefaultResolvingHandler()
        {
            lock (StaticRegistryLock)
            {
                if (!_defaultResolvingAttached)
                {
                    Default.Resolving += ResolveDependency;
                    _defaultResolvingAttached = true;
                }
            }
        }

        /// <summary>
        /// Detaches <see cref="ResolveDependency(AssemblyLoadContext, AssemblyName)"/> from <see cref="AssemblyLoadContext.Default"/>'s
        /// <see cref="AssemblyLoadContext.Resolving"/> event.
        /// </summary>
        public static void DetachDefaultResolvingHandler()
        {
            lock (StaticRegistryLock)
            {
                if (_defaultResolvingAttached)
                {
                    Default.Resolving -= ResolveDependency;
                    _defaultResolvingAttached = false;
                }
            }
        }

        /// <summary>
        /// Dependency resolution callback compatible with <see cref="AssemblyLoadContext.Resolving"/> that resolves
        /// assemblies from active shared/module <see cref="AssemblyLoader"/> instances or the configured global dependency resolver.
        /// </summary>
        /// <param name="context">The <see cref="AssemblyLoadContext"/> requesting resolution.</param>
        /// <param name="assemblyName">The <see cref="AssemblyName"/> of the assembly being resolved.</param>
        /// <returns>The resolved <see cref="Assembly"/> if found; otherwise, <see langword="null"/>.</returns>
        public static Assembly ResolveDependency(AssemblyLoadContext context, AssemblyName assemblyName)
        {
            if (assemblyName == null || string.IsNullOrEmpty(assemblyName.Name))
            {
                return null;
            }

            if (_resolvingAssemblies == null)
            {
                _resolvingAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            if (!_resolvingAssemblies.Add(assemblyName.Name))
            {
                return null;
            }

            try
            {
                // 1. Check already-loaded shared collectible assemblies (e.g., dynamically loaded Event assemblies).
                var shared = FindInSharedLoaders(assemblyName.Name);
                if (shared != null)
                {
                    return shared;
                }

                // 2. Check all active collectible loaders (e.g., loaded Module assemblies).
                var active = FindInActiveLoaders(assemblyName.Name);
                if (active != null)
                {
                    return active;
                }

                // 3. Delegate to the global dependency resolver (e.g., ModuleHost's shadow-loading resolver).
                var customResolver = _globalDependencyResolver;
                if (customResolver != null)
                {
                    var customResolved = customResolver(context, assemblyName);
                    if (customResolved != null)
                    {
                        return customResolved;
                    }
                }

                return null;
            }
            finally
            {
                _resolvingAssemblies.Remove(assemblyName.Name);
            }
        }

        /// <summary>
        /// Dependency resolution callback compatible with <see cref="AppDomain.AssemblyResolve"/> that resolves
        /// assemblies from active NetModules collectible loaders or shadow-loads them via the configured resolver
        /// without locking files on disk.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="args">The <see cref="ResolveEventArgs"/> describing the assembly to resolve.</param>
        /// <returns>The resolved <see cref="Assembly"/> if found; otherwise, <see langword="null"/>.</returns>
        public static Assembly ResolveAppDomainAssembly(object sender, ResolveEventArgs args)
        {
            if (args == null || string.IsNullOrWhiteSpace(args.Name))
            {
                return null;
            }

            try
            {
                var assemblyName = new AssemblyName(args.Name);
                var requestingContext = args.RequestingAssembly != null
                    ? GetLoadContext(args.RequestingAssembly) ?? Default
                    : Default;

                return ResolveDependency(requestingContext, assemblyName);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Type resolution callback compatible with <see cref="AppDomain.TypeResolve"/> that locates the
        /// <see cref="Assembly"/> defining the requested type name across all active NetModules collectible
        /// <see cref="AssemblyLoader"/> instances (both Event and Module assemblies) and <see cref="AssemblyLoadContext.Default"/>.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="args">The <see cref="ResolveEventArgs"/> whose <see cref="ResolveEventArgs.Name"/> is the type name to locate.</param>
        /// <returns>The <see cref="Assembly"/> containing the requested type if found; otherwise, <see langword="null"/>.</returns>
        public static Assembly ResolveAppDomainType(object sender, ResolveEventArgs args)
        {
            if (args == null || string.IsNullOrWhiteSpace(args.Name))
            {
                return null;
            }

            if (_resolvingTypes == null)
            {
                _resolvingTypes = new HashSet<string>(StringComparer.Ordinal);
            }

            if (!_resolvingTypes.Add(args.Name))
            {
                return null;
            }

            try
            {
                var loaders = SnapshotLoaders(ActiveLoaders);
                foreach (var loader in loaders)
                {
                    foreach (var assembly in loader.GetLoadedAssembliesSnapshot())
                    {
                        if (assembly.GetType(args.Name, throwOnError: false) != null)
                        {
                            return assembly;
                        }
                    }
                }

                foreach (var assembly in Default.Assemblies)
                {
                    if (!assembly.IsDynamic && assembly.GetType(args.Name, throwOnError: false) != null)
                    {
                        return assembly;
                    }
                }

                return null;
            }
            catch
            {
                return null;
            }
            finally
            {
                _resolvingTypes.Remove(args.Name);
            }
        }

        private void RegisterAsActive()
        {
            lock (StaticRegistryLock)
            {
                if (_isRegisteredActive || IsUnloaded)
                {
                    return;
                }

                PruneLoadersLocked(ActiveLoaders);
                ActiveLoaders.Add(new WeakReference<AssemblyLoader>(this));
                _isRegisteredActive = true;
            }
        }

        private void UnregisterAsActive()
        {
            lock (StaticRegistryLock)
            {
                if (!_isRegisteredActive)
                {
                    return;
                }

                ActiveLoaders.RemoveAll(wr => !wr.TryGetTarget(out var target) || ReferenceEquals(target, this));
                _isRegisteredActive = false;
            }
        }

        /// <summary>
        /// Registers this <see cref="AssemblyLoader"/> as a shared loader (for example, an Event or shadow dependency loader)
        /// so that other <see cref="AssemblyLoader"/> instances resolve references to its assemblies to the same
        /// loaded <see cref="Assembly"/> instance while remaining collectible and unloadable.
        /// </summary>
        internal void RegisterAsShared()
        {
            lock (StaticRegistryLock)
            {
                if (_isRegisteredShared || IsUnloaded)
                {
                    return;
                }

                PruneLoadersLocked(SharedLoaders);
                SharedLoaders.Add(new WeakReference<AssemblyLoader>(this));
                _isRegisteredShared = true;
            }
        }

        /// <summary>
        /// Unregisters this <see cref="AssemblyLoader"/> from the shared loader registry.
        /// </summary>
        internal void UnregisterAsShared()
        {
            lock (StaticRegistryLock)
            {
                if (!_isRegisteredShared)
                {
                    return;
                }

                SharedLoaders.RemoveAll(wr => !wr.TryGetTarget(out var target) || ReferenceEquals(target, this));
                _isRegisteredShared = false;
            }
        }

        /// <summary>
        /// Determines whether the assembly with the given simple name should be resolved from
        /// <see cref="AssemblyLoadContext.Default"/> (for example, core NetModules contracts, runtime assemblies,
        /// or assemblies statically referenced by the host entry assembly).
        /// </summary>
        /// <param name="simpleAssemblyName">The simple (unqualified) assembly name.</param>
        /// <returns><see langword="true"/> if the assembly belongs in <see cref="AssemblyLoadContext.Default"/>; otherwise, <see langword="false"/>.</returns>
        internal static bool IsHostSharedAssembly(string simpleAssemblyName)
        {
            if (string.IsNullOrEmpty(simpleAssemblyName))
            {
                return false;
            }

            if (HostReferencedAssemblyNames.Contains(simpleAssemblyName))
            {
                return true;
            }

            return FindInDefaultContext(simpleAssemblyName) != null;
        }

        /// <summary>
        /// Checks whether an assembly with the given simple name is already loaded in any active shared collectible loader.
        /// </summary>
        /// <param name="simpleAssemblyName">The simple (unqualified) assembly name.</param>
        /// <returns>The already-loaded shared <see cref="Assembly"/> if found; otherwise, <see langword="null"/>.</returns>
        internal static Assembly FindInSharedLoaders(string simpleAssemblyName)
        {
            if (string.IsNullOrEmpty(simpleAssemblyName))
            {
                return null;
            }

            foreach (var loader in SnapshotLoaders(SharedLoaders))
            {
                var match = loader.TryGetLocalAssembly(simpleAssemblyName);
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }

        private static Assembly FindInActiveLoaders(string simpleAssemblyName)
        {
            if (string.IsNullOrEmpty(simpleAssemblyName))
            {
                return null;
            }

            foreach (var loader in SnapshotLoaders(ActiveLoaders))
            {
                var match = loader.TryGetLocalAssembly(simpleAssemblyName);
                if (match != null)
                {
                    return match;
                }
            }

            return null;
        }

        private static List<AssemblyLoader> SnapshotLoaders(List<WeakReference<AssemblyLoader>> source)
        {
            lock (StaticRegistryLock)
            {
                PruneLoadersLocked(source);
                var result = new List<AssemblyLoader>(source.Count);
                foreach (var wr in source)
                {
                    if (wr.TryGetTarget(out var loader) && !loader.IsUnloaded)
                    {
                        result.Add(loader);
                    }
                }

                return result;
            }
        }

        private static void PruneLoadersLocked(List<WeakReference<AssemblyLoader>> list)
        {
            list.RemoveAll(wr => !wr.TryGetTarget(out var target) || target.IsUnloaded);
        }

        private static HashSet<string> BuildHostReferencedAssemblyNames()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var coreName = typeof(AssemblyLoader).Assembly.GetName().Name;
            if (!string.IsNullOrEmpty(coreName))
            {
                names.Add(coreName);
            }

            var entryAssembly = Assembly.GetEntryAssembly();
            if (entryAssembly != null)
            {
                var entryName = entryAssembly.GetName().Name;
                if (!string.IsNullOrEmpty(entryName))
                {
                    names.Add(entryName);
                }

                foreach (var referenced in entryAssembly.GetReferencedAssemblies())
                {
                    if (!string.IsNullOrEmpty(referenced.Name))
                    {
                        names.Add(referenced.Name);
                    }
                }
            }

            return names;
        }

        private static Assembly FindInDefaultContext(string simpleAssemblyName)
        {
            if (string.IsNullOrEmpty(simpleAssemblyName))
            {
                return null;
            }

            foreach (var assembly in Default.Assemblies)
            {
                if (!assembly.IsDynamic && string.Equals(assembly.GetName().Name, simpleAssemblyName, StringComparison.OrdinalIgnoreCase))
                {
                    return assembly;
                }
            }

            return null;
        }

        internal Assembly TryGetLocalAssembly(string simpleAssemblyName)
        {
            lock (_padlock)
            {
                if (_localAssemblies.TryGetValue(simpleAssemblyName, out var cached))
                {
                    return cached;
                }

                if (LoadedAssembly != null && string.Equals(LoadedAssembly.GetName().Name, simpleAssemblyName, StringComparison.OrdinalIgnoreCase))
                {
                    return LoadedAssembly;
                }
            }

            return null;
        }

        private List<Assembly> GetLoadedAssembliesSnapshot()
        {
            lock (_padlock)
            {
                var list = new List<Assembly>(_localAssemblies.Values);
                if (LoadedAssembly != null && !list.Contains(LoadedAssembly))
                {
                    list.Add(LoadedAssembly);
                }

                return list;
            }
        }

        private void AttachEvents()
        {
            Unloading += AssemblyLoader_Unloading;
        }

        /// <summary>
        /// Gets the public types defined in <see cref="LoadedAssembly"/> that are visible outside the assembly.
        /// </summary>
        /// <returns>An enumerable of exported <see cref="Type"/> objects, or <see langword="null"/> if no assembly is loaded.</returns>
        public IEnumerable<Type> GetExportedTypes()
        {
            if (LoadedAssembly != null)
            {
                return LoadedAssembly.GetExportedTypes();
            }

            return null;
        }

        /// <summary>
        /// Handles the <see cref="AssemblyLoadContext.Unloading"/> notification by releasing managed references
        /// without re-invoking <see cref="Unload"/> or altering GC finalization.
        /// </summary>
        private void AssemblyLoader_Unloading(AssemblyLoadContext obj)
        {
            ClearManagedReferences();
        }

        /// <summary>
        /// Loads the primary assembly configured for this <see cref="AssemblyLoader"/>.
        /// </summary>
        /// <param name="keepAlive">
        /// Retained for backward compatibility. Collectibility is determined at construction time via <see cref="AssemblyLoadContext.IsCollectible"/>.
        /// </param>
        /// <returns>The loaded <see cref="Assembly"/>, or <see langword="null"/> if the target could not be loaded as a managed assembly.</returns>
        public Assembly Load(bool keepAlive = false)
        {
            if (IsUnloaded)
            {
                return null;
            }

            return Load(AssemblyIdentifier);
        }

        /// <inheritdoc/>
        protected override Assembly Load(AssemblyName assemblyName)
        {
            if (assemblyName == null || IsUnloaded)
            {
                return null;
            }

            // 1. Check per-instance dependency resolver callback.
            var instanceResolver = DependencyResolver;
            if (instanceResolver != null)
            {
                var resolved = instanceResolver(this, assemblyName);
                if (resolved != null)
                {
                    return RegisterLoadedAssembly(resolved, assemblyName.Name, null, isPrimary: false);
                }
            }

            // 2. Check global dependency resolver callback (e.g., ModuleHost's shadow-loading resolver).
            var globalResolver = _globalDependencyResolver;
            if (globalResolver != null)
            {
                var resolved = globalResolver(this, assemblyName);
                if (resolved != null)
                {
                    return RegisterLoadedAssembly(resolved, assemblyName.Name, null, isPrimary: false);
                }
            }

            // 3. Check already loaded inside this load context.
            var local = TryGetLocalAssembly(assemblyName.Name);
            if (local != null)
            {
                return local;
            }

            // 4. Shared host/contract assemblies (e.g., NetModules, System.*, host-referenced assemblies)
            //    MUST resolve to AssemblyLoadContext.Default so CLR type identity matches across contexts.
            var inDefault = FindInDefaultContext(assemblyName.Name);
            if (inDefault != null)
            {
                return inDefault;
            }

            if (HostReferencedAssemblyNames.Contains(assemblyName.Name))
            {
                try
                {
                    return Default.LoadFromAssemblyName(assemblyName);
                }
                catch
                {
                    // Fall through to local probing if Default could not locate it.
                }
            }

            // 5. Check shared collectible loaders (e.g., dynamically loaded Event assemblies)
            //    so all Modules share the same Event Type identities while remaining unloadable.
            var inShared = FindInSharedLoaders(assemblyName.Name);
            if (inShared != null)
            {
                return inShared;
            }

            // 6. Probe dependencies via AssemblyDependencyResolver (.deps.json) and shadow-load without file lock.
            if (_dependencyResolver != null)
            {
                try
                {
                    string depsPath = _dependencyResolver.ResolveAssemblyToPath(assemblyName);
                    if (!string.IsNullOrEmpty(depsPath) && File.Exists(depsPath))
                    {
                        return LoadManagedIntoContext(depsPath, assemblyName.Name, isPrimary: false);
                    }
                }
                catch
                {
                    // Fall through to directory probing.
                }
            }

            // 7. Probe relative to AssemblyIdentifier directory and parent directory without locking files on disk.
            string probePath = GetPossibleReferencePath(assemblyName.Name);
            if (!string.IsNullOrEmpty(probePath))
            {
                return LoadManagedIntoContext(probePath, assemblyName.Name, isPrimary: false);
            }

            // 8. Return null to allow the CLR to fall back to AssemblyLoadContext.Default for runtime/BCL assemblies.
            return null;
        }

        /// <summary>
        /// Loads an assembly by local file path or assembly name string using shadow-loading for collectible contexts.
        /// </summary>
        /// <param name="assemblyIdentifier">Either a local file path or an assembly name string.</param>
        /// <returns>The loaded <see cref="Assembly"/>, or <see langword="null"/> if the file is not a valid managed assembly.</returns>
        protected Assembly Load(string assemblyIdentifier)
        {
            if (string.IsNullOrWhiteSpace(assemblyIdentifier) || IsUnloaded)
            {
                return null;
            }

            try
            {
                bool isPath = assemblyIdentifier.IndexOf('\\') > -1 || assemblyIdentifier.IndexOf('/') > -1;
                string assemblyLocation = isPath ? Path.GetFullPath(assemblyIdentifier) : null;

                AssemblyName assemblyName;
                if (!string.IsNullOrEmpty(assemblyLocation))
                {
                    if (!File.Exists(assemblyLocation))
                    {
                        return null;
                    }

                    // Throws BadImageFormatException for native DLLs and .NET native apphost .exe files.
                    assemblyName = AssemblyName.GetAssemblyName(assemblyLocation);
                }
                else
                {
                    assemblyName = new AssemblyName(assemblyIdentifier);
                }

                bool isPrimary = string.Equals(assemblyIdentifier, AssemblyIdentifier, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(assemblyLocation) && string.Equals(assemblyLocation, AssemblyIdentifier, StringComparison.OrdinalIgnoreCase));

                lock (_padlock)
                {
                    if (LoadedAssembly != null && string.Equals(LoadedAssembly.GetName().Name, assemblyName.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        return LoadedAssembly;
                    }

                    if (_localAssemblies.TryGetValue(assemblyName.Name, out var cached))
                    {
                        if (isPrimary && LoadedAssembly == null)
                        {
                            LoadedAssembly = cached;
                        }

                        return cached;
                    }
                }

                // If this assembly is already loaded in AssemblyLoadContext.Default or statically referenced by the host
                // entry assembly, reuse the Default instance to preserve CLR type identity.
                var defaultAssembly = FindInDefaultContext(assemblyName.Name);
                if (defaultAssembly != null)
                {
                    return RegisterLoadedAssembly(defaultAssembly, assemblyName.Name, assemblyLocation, isPrimary);
                }

                if (HostReferencedAssemblyNames.Contains(assemblyName.Name))
                {
                    try
                    {
                        var hostRefAssembly = Default.LoadFromAssemblyName(assemblyName);
                        if (hostRefAssembly != null)
                        {
                            return RegisterLoadedAssembly(hostRefAssembly, assemblyName.Name, assemblyLocation, isPrimary);
                        }
                    }
                    catch
                    {
                        // Fall back to loading into this context below.
                    }
                }

                // If another shared collectible loader already owns this assembly (e.g., an Event assembly),
                // reuse it unless we are explicitly loading a primary assembly into its own fresh loader.
                if (!isPrimary)
                {
                    var shared = FindInSharedLoaders(assemblyName.Name);
                    if (shared != null)
                    {
                        return RegisterLoadedAssembly(shared, assemblyName.Name, assemblyLocation, isPrimary: false);
                    }
                }

                // Shadow-load directly into this collectible load context via MemoryStream so NO file handle lock is held on disk.
                string targetPath = assemblyLocation ?? GetPossibleReferencePath(assemblyName.Name);
                if (!string.IsNullOrEmpty(targetPath) && File.Exists(targetPath))
                {
                    return LoadManagedIntoContext(targetPath, assemblyName.Name, isPrimary);
                }

                // Fallback for name-only loads of runtime/GAC/framework assemblies.
                var fallback = Default.LoadFromAssemblyName(assemblyName);
                if (fallback != null)
                {
                    return RegisterLoadedAssembly(fallback, assemblyName.Name, null, isPrimary);
                }
            }
            catch (BadImageFormatException)
            {
                // Expected for native DLLs and .NET native apphost .exe files (which have no managed assembly manifest).
            }
            catch
            {
                // Ignore unresolvable or corrupted candidate files during directory probing.
            }

            return null;
        }

        private Assembly LoadManagedIntoContext(string assemblyPath, string simpleName, bool isPrimary)
        {
            if (IsUnloaded)
            {
                return null;
            }

            Assembly assembly = LoadFromAssemblyPathWithoutLock(assemblyPath);
            return RegisterLoadedAssembly(assembly, simpleName, assemblyPath, isPrimary);
        }

        private Assembly RegisterLoadedAssembly(Assembly assembly, string simpleName, string assemblyPath, bool isPrimary)
        {
            if (assembly == null)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(assemblyPath))
            {
                TrackAssemblyPath(assembly, assemblyPath);
            }

            lock (_padlock)
            {
                if (!string.IsNullOrEmpty(simpleName))
                {
                    _localAssemblies[simpleName] = assembly;
                }

                if (isPrimary || LoadedAssembly == null)
                {
                    LoadedAssembly = assembly;
                }
            }

            return assembly;
        }

        /// <inheritdoc/>
        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            if (string.IsNullOrWhiteSpace(unmanagedDllName) || IsUnloaded)
            {
                return IntPtr.Zero;
            }

            var instanceResolver = UnmanagedDependencyResolver;
            if (instanceResolver != null)
            {
                var handle = instanceResolver(this, unmanagedDllName);
                if (handle != IntPtr.Zero)
                {
                    return handle;
                }
            }

            var globalResolver = _globalUnmanagedDependencyResolver;
            if (globalResolver != null)
            {
                var handle = globalResolver(this, unmanagedDllName);
                if (handle != IntPtr.Zero)
                {
                    return handle;
                }
            }

            if (_dependencyResolver != null)
            {
                try
                {
                    string depsNativePath = _dependencyResolver.ResolveUnmanagedDllToPath(unmanagedDllName);
                    if (!string.IsNullOrEmpty(depsNativePath) && File.Exists(depsNativePath))
                    {
                        return LoadUnmanagedDllFromPathWithoutLock(depsNativePath);
                    }
                }
                catch
                {
                    // Fall through to directory probing.
                }
            }

            string libraryPath = GetPossibleReferencePath(unmanagedDllName);
            if (libraryPath != null)
            {
                return LoadUnmanagedDllFromPathWithoutLock(libraryPath);
            }

            return IntPtr.Zero;
        }

        /// <inheritdoc/>
        protected override void ClearManagedReferences()
        {
            Unloading -= AssemblyLoader_Unloading;
            UnregisterAsShared();
            UnregisterAsActive();

            lock (_padlock)
            {
                LoadedAssembly = null;
                _localAssemblies.Clear();
            }

            _dependencyResolver = null;
            base.ClearManagedReferences();
        }

        /// <summary>
        /// Safely unloads this <see cref="AssemblyLoader"/> and releases all managed and shadow-copied native references.
        /// If this context is collectible, initiates unloading via <see cref="AssemblyLoadContext.Unload"/>.
        /// </summary>
        public override void Unload()
        {
            base.Unload();
        }

        /// <summary>
        /// Searches the directory of <see cref="AssemblyIdentifier"/> and its parent directory for a matching assembly file.
        /// </summary>
        private string GetPossibleReferencePath(string assemblyName)
        {
            if (string.IsNullOrWhiteSpace(assemblyName) || string.IsNullOrWhiteSpace(AssemblyIdentifier))
            {
                return null;
            }

            if (File.Exists(assemblyName))
            {
                return Path.GetFullPath(assemblyName);
            }

            if (assemblyName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                || assemblyName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                assemblyName = assemblyName.Substring(0, assemblyName.Length - 4);
            }

            string dir = Path.GetDirectoryName(AssemblyIdentifier);
            if (string.IsNullOrEmpty(dir))
            {
                return null;
            }

            string relative = Path.Combine(dir, assemblyName);
            string parent = null;

            try
            {
                var parentDir = Directory.GetParent(dir);
                if (parentDir != null)
                {
                    parent = Path.Combine(parentDir.FullName, assemblyName);
                }
            }
            catch
            {
                parent = null;
            }

            var candidates = new List<string>
            {
                relative + ".dll",
                relative + ".exe"
            };

            if (!string.IsNullOrEmpty(parent))
            {
                candidates.Add(parent + ".dll");
                candidates.Add(parent + ".exe");
            }

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }

            return null;
        }

        /// <summary>
        /// Ensures the primary assembly is loaded and returns all types defined in it.
        /// </summary>
        /// <returns>An array of <see cref="Type"/> objects defined in <see cref="LoadedAssembly"/>, or an empty array if not loaded.</returns>
        public Type[] GetTypes()
        {
            if (LoadedAssembly == null)
            {
                Load();
            }

            return LoadedAssembly?.GetTypes() ?? Array.Empty<Type>();
        }
    }
}
