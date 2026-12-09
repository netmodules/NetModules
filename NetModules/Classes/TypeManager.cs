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
using System.Collections.Generic;
using System.Runtime.Loader;
using NetModules.Interfaces;

namespace NetModules.Classes
{
    /// <summary>
    /// Provides discovery and instantiation utilities for NetModules <see cref="Module"/> and <see cref="IEvent"/> types
    /// across assemblies in the host working directory, using collectible <see cref="AssemblyLoader"/> contexts
    /// so external plugin assemblies can be unloaded without locking files on disk.
    /// </summary>
    [Serializable]
    public sealed class TypeManager
    {
        private TypeManager() { }

        /// <summary>
        /// Discovers all concrete module types assignable to <typeparamref name="T"/> in assemblies located within
        /// <paramref name="path"/> up to the specified <paramref name="directoryDepth"/>.
        /// If you create modules that are themselves <see cref="IModuleHost"/> instances, nest modules one directory
        /// level deep followed by submodules another level deep to isolate parent modules from submodules.
        /// </summary>
        /// <typeparam name="T">The base <see cref="Module"/> type to search for.</typeparam>
        /// <param name="host">The <see cref="IModuleHost"/> discovering the modules.</param>
        /// <param name="path">The directory <see cref="Uri"/> to search for assemblies exporting <typeparamref name="T"/>.</param>
        /// <param name="directoryDepth">The maximum subdirectory depth below <paramref name="path"/> to search.</param>
        /// <returns>A list of <see cref="IModuleContainer"/> instances representing the discovered modules.</returns>
        public static IList<IModuleContainer> FindModules<T>(IModuleHost host, Uri path, int directoryDepth = int.MaxValue) where T : Module
        {
            var containers = new List<IModuleContainer>();
            var discoveredNames = new HashSet<string>(StringComparer.Ordinal);
            var targetType = typeof(T);

            // 1. In single-file published apps (PublishSingleFile=true), bundled module assemblies live inside
            //    the launched .exe rather than as loose .dll files on disk. Discover them from the bundle first,
            //    using the launched single-file executable path so WorkingDirectory resolves cleanly.
            if (AssemblyTools.IsSingleFileDeployment())
            {
                string exePath = AssemblyTools.GetSingleFileExecutablePath();
                Uri bundledPathUri = !string.IsNullOrEmpty(exePath) ? new Uri(exePath) : path;

                foreach (var assembly in AssemblyTools.GetSingleFileBundledAssemblies())
                {
                    try
                    {
                        foreach (Type t in assembly.GetExportedTypes())
                        {
                            if ((targetType == t || targetType.IsAssignableFrom(t)) && !t.IsAbstract && !t.IsInterface)
                            {
                                var attribute = t.GetCustomAttribute<ModuleAttribute>();
                                if (attribute == null)
                                {
                                    throw new NotImplementedException(string.Format(Constants._TypeManagerNoModuleDecoration, t.Name));
                                }

                                string moduleName = string.Format("{0}.{1}", t.Namespace, t.Name);
                                if (!discoveredNames.Add(moduleName))
                                {
                                    continue;
                                }

                                attribute.Name = moduleName;
                                attribute.Version = t.GetAssemblyInfo().Version;
                                containers.Add(new ModuleContainer(bundledPathUri, t, attribute, host));
                            }
                        }
                    }
                    catch (NotImplementedException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        host?.Log(Events.LoggingEvent.Severity.Error
                            , Constants._TypeManagerUnableToIterateAssembly
                            , bundledPathUri
                            , targetType.FullName
                            , ex);
                    }
                }
            }

            // 2. Scan the working directory (and subdirectories up to directoryDepth) for loose plugin DLLs.
            var candidateFiles = GetCandidateAssemblyFiles(path, directoryDepth);

            foreach (var filePath in candidateFiles)
            {
                AssemblyName assemblyName;
                try
                {
                    // Skip native DLLs and .NET native apphost / single-file .exe files without creating an AssemblyLoadContext.
                    assemblyName = AssemblyName.GetAssemblyName(filePath);
                }
                catch (BadImageFormatException)
                {
                    continue;
                }
                catch
                {
                    continue;
                }

                var assemblyUri = new Uri(filePath);
                bool isHostShared = AssemblyLoader.IsHostSharedAssembly(assemblyName.Name);

                AssemblyLoader discoveryLoader = null;
                try
                {
                    Assembly assembly;
                    if (isHostShared)
                    {
                        discoveryLoader = new AssemblyLoader(assemblyUri, keepAlive: true);
                        assembly = discoveryLoader.Load();
                    }
                    else
                    {
                        discoveryLoader = new AssemblyLoader(assemblyUri, keepAlive: false);
                        assembly = discoveryLoader.Load();
                    }

                    if (assembly == null)
                    {
                        if (!filePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            host?.Log(Events.LoggingEvent.Severity.Error
                                , Constants._TypeManagerUnableToIterateAssembly
                                , assemblyUri
                                , targetType.FullName);
                        }

                        continue;
                    }

                    foreach (Type t in assembly.GetExportedTypes())
                    {
                        if ((targetType == t || targetType.IsAssignableFrom(t)) && !t.IsAbstract && !t.IsInterface)
                        {
                            var attribute = t.GetCustomAttribute<ModuleAttribute>();

                            if (attribute == null)
                            {
                                throw new NotImplementedException(string.Format(Constants._TypeManagerNoModuleDecoration, t.Name));
                            }

                            string moduleName = string.Format("{0}.{1}", t.Namespace, t.Name);
                            if (!discoveredNames.Add(moduleName))
                            {
                                continue;
                            }

                            attribute.Name = moduleName;
                            attribute.Version = t.GetAssemblyInfo().Version;

                            if (isHostShared)
                            {
                                containers.Add(new ModuleContainer(assemblyUri, t, attribute, host));
                            }
                            else
                            {
                                // Store only the type full name (string) so the temporary discovery AssemblyLoadContext
                                // is not pinned by a System.Type reference and can be immediately unloaded.
                                containers.Add(new ModuleContainer(assemblyUri, t.FullName, attribute, host));
                            }
                        }
                    }
                }
                catch (NotImplementedException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    host?.Log(Events.LoggingEvent.Severity.Error
                        , Constants._TypeManagerUnableToIterateAssembly
                        , assemblyUri
                        , targetType.FullName
                        , ex);
                }
                finally
                {
                    if (!isHostShared && discoveryLoader != null)
                    {
                        discoveryLoader.Unload();
                    }
                }
            }

            return containers;
        }

        /// <summary>
        /// Discovers all concrete event types assignable to <typeparamref name="T"/> in assemblies located within
        /// <paramref name="path"/> up to the specified <paramref name="directoryDepth"/>.
        /// </summary>
        /// <typeparam name="T">The base <see cref="IEvent"/> type to search for.</typeparam>
        /// <param name="host">The <see cref="IModuleHost"/> discovering the events.</param>
        /// <param name="path">The directory <see cref="Uri"/> to search for assemblies exporting <typeparamref name="T"/>.</param>
        /// <param name="directoryDepth">The maximum subdirectory depth below <paramref name="path"/> to search.</param>
        /// <returns>A list of discovered <see cref="Type"/> objects implementing <see cref="IEvent{I, O}"/>.</returns>
        public static IList<Type> FindEvents<T>(IModuleHost host, Uri path, int directoryDepth = int.MaxValue) where T : IEvent
        {
            return FindEventsWithLoaders<T>(host, path, directoryDepth, out _);
        }

        /// <summary>
        /// Discovers all concrete event types assignable to <typeparamref name="T"/> and returns the collectible
        /// <see cref="AssemblyLoader"/> instances that own any dynamically loaded event assemblies so the caller
        /// (such as <see cref="EventCollection"/>) can later unload them cleanly.
        /// </summary>
        /// <typeparam name="T">The base <see cref="IEvent"/> type to search for.</typeparam>
        /// <param name="host">The <see cref="IModuleHost"/> discovering the events.</param>
        /// <param name="path">The directory <see cref="Uri"/> to search for assemblies exporting <typeparamref name="T"/>.</param>
        /// <param name="directoryDepth">The maximum subdirectory depth below <paramref name="path"/> to search.</param>
        /// <param name="eventLoadContexts">
        /// When this method returns, contains the list of collectible <see cref="AssemblyLoader"/> instances
        /// created for dynamically discovered event assemblies.
        /// </param>
        /// <returns>A list of discovered <see cref="Type"/> objects implementing <see cref="IEvent{I, O}"/>.</returns>
        internal static IList<Type> FindEventsWithLoaders<T>(
            IModuleHost host,
            Uri path,
            int directoryDepth,
            out List<AssemblyLoader> eventLoadContexts) where T : IEvent
        {
            var events = new List<Type>();
            var discoveredEventNames = new HashSet<string>(StringComparer.Ordinal);
            eventLoadContexts = new List<AssemblyLoader>();
            var targetType = typeof(T);

            // 1. In single-file published apps (PublishSingleFile=true), bundled event assemblies (including
            //    NetModules built-in events and any ProjectReferenced event libraries) live inside the single .exe.
            if (AssemblyTools.IsSingleFileDeployment())
            {
                string exePath = AssemblyTools.GetSingleFileExecutablePath();
                Uri bundledPathUri = !string.IsNullOrEmpty(exePath) ? new Uri(exePath) : path;

                foreach (var assembly in AssemblyTools.GetSingleFileBundledAssemblies())
                {
                    try
                    {
                        foreach (Type t in assembly.GetExportedTypes())
                        {
                            if ((targetType == t || targetType.IsAssignableFrom(t)) && !t.IsAbstract && !t.IsInterface)
                            {
                                if (!t.GetInterfaces().Any(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IEvent<,>)))
                                {
                                    throw new NotImplementedException(string.Format(Constants._TypeManagerNoIEventImplementation, t.Name));
                                }

                                if (discoveredEventNames.Add(t.FullName))
                                {
                                    events.Add(t);
                                }
                            }
                        }
                    }
                    catch (NotImplementedException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        host?.Log(Events.LoggingEvent.Severity.Error
                            , Constants._TypeManagerUnableToIterateAssembly
                            , bundledPathUri
                            , targetType.FullName
                            , ex);
                    }
                }
            }

            // 2. Scan the working directory (and subdirectories up to directoryDepth) for loose plugin event DLLs.
            var candidateFiles = GetCandidateAssemblyFiles(path, directoryDepth);

            foreach (var filePath in candidateFiles)
            {
                AssemblyName assemblyName;
                try
                {
                    assemblyName = AssemblyName.GetAssemblyName(filePath);
                }
                catch (BadImageFormatException)
                {
                    continue;
                }
                catch
                {
                    continue;
                }

                var assemblyUri = new Uri(filePath);
                bool isHostShared = AssemblyLoader.IsHostSharedAssembly(assemblyName.Name);
                AssemblyLoader loader = null;
                bool keepLoader = false;

                try
                {
                    loader = new AssemblyLoader(assemblyUri, keepAlive: isHostShared);
                    var assembly = loader.Load();

                    if (assembly == null)
                    {
                        if (!filePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            host?.Log(Events.LoggingEvent.Severity.Error
                                , Constants._TypeManagerUnableToIterateAssembly
                                , assemblyUri
                                , targetType.FullName);
                        }

                        continue;
                    }

                    var matchedTypes = new List<Type>();
                    foreach (Type t in assembly.GetExportedTypes())
                    {
                        if ((targetType == t || targetType.IsAssignableFrom(t)) && !t.IsAbstract && !t.IsInterface)
                        {
                            if (!t.GetInterfaces().Any(x => x.IsGenericType && x.GetGenericTypeDefinition() == typeof(IEvent<,>)))
                            {
                                throw new NotImplementedException(string.Format(Constants._TypeManagerNoIEventImplementation, t.Name));
                            }

                            if (discoveredEventNames.Add(t.FullName))
                            {
                                matchedTypes.Add(t);
                            }
                        }
                    }

                    if (matchedTypes.Count > 0)
                    {
                        events.AddRange(matchedTypes);

                        if (!isHostShared)
                        {
                            // Register this collectible Event AssemblyLoader as shared so all Modules
                            // resolve references to these Event types to the exact same Assembly instance.
                            loader.RegisterAsShared();
                            eventLoadContexts.Add(loader);
                            keepLoader = true;
                        }
                    }
                }
                catch (NotImplementedException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    host?.Log(Events.LoggingEvent.Severity.Error
                        , Constants._TypeManagerUnableToIterateAssembly
                        , assemblyUri
                        , targetType.FullName
                        , ex);
                }
                finally
                {
                    if (!keepLoader && !isHostShared && loader != null)
                    {
                        loader.Unload();
                    }
                }
            }

            return events;
        }

        private static List<string> GetCandidateAssemblyFiles(Uri path, int directoryDepth)
        {
            if (path == null || !path.IsFile)
            {
                throw new ArgumentException(string.Format(Constants._TypeManagerInvalidPath, path?.ToString() ?? string.Empty), nameof(path));
            }

            string localPath = Path.GetFullPath(path.LocalPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            if (!Directory.Exists(localPath))
            {
                throw new ArgumentException(string.Format(Constants._TypeManagerInvalidPath, localPath), nameof(path));
            }

            var startingDepth = Count(Path.DirectorySeparatorChar, localPath);

            var files = Directory.GetFiles(localPath, "*.dll", SearchOption.AllDirectories).ToList();
            files.AddRange(Directory.GetFiles(localPath, "*.exe", SearchOption.AllDirectories));

            return files
                .Where(d => Count(Path.DirectorySeparatorChar, Path.GetDirectoryName(d)) <= startingDepth + directoryDepth)
                .ToList();
        }

        /// <summary>
        /// Instantiates a <see cref="Module"/> matching <paramref name="module"/> from the specified <see cref="AssemblyLoader"/>.
        /// </summary>
        /// <param name="module">The <see cref="Type"/> of the module to instantiate.</param>
        /// <param name="loader">The <see cref="AssemblyLoader"/> containing the module assembly.</param>
        /// <returns>The instantiated <see cref="Module"/>, or <see langword="null"/> if not found.</returns>
        public static Module InstantiateModule(Type module, AssemblyLoader loader)
        {
            if (module == null)
            {
                throw new ArgumentNullException(nameof(module));
            }

            return InstantiateModule(module.FullName, loader, out _);
        }

        /// <summary>
        /// Instantiates a <see cref="Module"/> identified by its full type name from the specified <see cref="AssemblyLoader"/>.
        /// </summary>
        /// <param name="moduleTypeFullName">The full name (<see cref="Type.FullName"/>) of the module type to instantiate.</param>
        /// <param name="loader">The <see cref="AssemblyLoader"/> containing the module assembly.</param>
        /// <param name="resolvedType">When this method returns, contains the resolved concrete <see cref="Type"/> from <paramref name="loader"/>.</param>
        /// <returns>The instantiated <see cref="Module"/>, or <see langword="null"/> if not found.</returns>
        public static Module InstantiateModule(string moduleTypeFullName, AssemblyLoader loader, out Type resolvedType)
        {
            resolvedType = null;

            if (string.IsNullOrWhiteSpace(moduleTypeFullName))
            {
                throw new ArgumentException("Module type full name cannot be null or empty.", nameof(moduleTypeFullName));
            }

            if (loader == null)
            {
                throw new ArgumentNullException(nameof(loader));
            }

            try
            {
                var baseModuleType = typeof(Module);
                loader.Load();

                foreach (Type t in loader.GetTypes())
                {
                    if ((baseModuleType == t || baseModuleType.IsAssignableFrom(t)) && !t.IsAbstract && !t.IsInterface)
                    {
                        if (string.Equals(t.FullName, moduleTypeFullName, StringComparison.Ordinal))
                        {
                            if (Activator.CreateInstance(t) is Module result)
                            {
                                resolvedType = t;
                                return result;
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                throw new Exception(Constants._ModuleInstantiateError, ex);
            }

            return null;
        }

        /// <summary>
        /// Instantiates an <see cref="IEvent"/> from its concrete <see cref="Type"/>.
        /// </summary>
        /// <param name="t">The concrete <see cref="Type"/> implementing <see cref="IEvent{I, O}"/>.</param>
        /// <returns>A newly instantiated <see cref="IEvent"/>, or <see langword="null"/> if instantiation produced a non-event object.</returns>
        public static IEvent InstantiateEvent(Type t)
        {
            if (t == null)
            {
                throw new ArgumentNullException(nameof(t));
            }

            try
            {
                if (!t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEvent<,>)))
                {
                    throw new Exception(Constants._TypeManagerNoEventInputOutput);
                }

                if (Activator.CreateInstance(t) is IEvent result)
                {
                    return result;
                }
            }
            catch (Exception ex)
            {
                throw new Exception(Constants._TypeManagerNoEventConstructor, ex);
            }

            return null;
        }

        /// <summary>
        /// Counts occurrences of <paramref name="needle"/> in <paramref name="haystack"/> to evaluate directory depth.
        /// </summary>
        private static int Count(char needle, string haystack)
        {
            if (string.IsNullOrEmpty(haystack))
            {
                return 0;
            }

            return haystack.Count(c => c == needle);
        }
    }
}
