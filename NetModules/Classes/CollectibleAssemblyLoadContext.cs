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
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Threading;

namespace NetModules.Classes
{
    /// <summary>
    /// A collectible <see cref="AssemblyLoadContext"/> implementation that shadow-loads managed assemblies
    /// from memory streams (and unmanaged native DLLs from temporary shadow copies) so that underlying files on disk
    /// are never locked by OS file handles, while retaining their original paths for <see cref="Module.WorkingDirectory"/>
    /// and assembly discovery.
    /// </summary>
    public class CollectibleAssemblyLoadContext : AssemblyLoadContext, IDisposable
    {
        private readonly object _syncRoot = new object();
        private readonly Dictionary<Assembly, string> _assemblyPaths = new Dictionary<Assembly, string>();
        private readonly Dictionary<IntPtr, string> _unmanagedLibraryPaths = new Dictionary<IntPtr, string>();
        private readonly List<(IntPtr Handle, string ShadowPath)> _shadowNativeHandles = new List<(IntPtr, string)>();
        private readonly string _shadowDirectoryId = Guid.NewGuid().ToString("N");
        private int _unloaded;

        /// <summary>
        /// Gets a value indicating whether <see cref="Unload"/> has already been invoked on this load context.
        /// </summary>
        public bool IsUnloaded => Volatile.Read(ref _unloaded) != 0;

        /// <summary>
        /// Gets or sets an optional per-instance managed assembly dependency resolution callback.
        /// If set and it returns a non-null <see cref="Assembly"/>, that assembly is used before falling back
        /// to built-in resolution logic.
        /// </summary>
        public Func<AssemblyLoadContext, AssemblyName, Assembly> DependencyResolver { get; set; }

        /// <summary>
        /// Gets or sets an optional per-instance unmanaged (native) library resolution callback.
        /// If set and it returns a non-zero <see cref="IntPtr"/>, that handle is used before falling back
        /// to built-in resolution logic.
        /// </summary>
        public Func<AssemblyLoadContext, string, IntPtr> UnmanagedDependencyResolver { get; set; }

        /// <summary>
        /// Initializes a new instance of the <see cref="CollectibleAssemblyLoadContext"/> class
        /// with a name and a value that indicates whether unloading is enabled.
        /// </summary>
        /// <param name="name">
        /// The value for <see cref="AssemblyLoadContext.Name"/> in the new instance. May be <see langword="null"/>.
        /// </param>
        /// <param name="isCollectible">
        /// <see langword="true"/> to enable <see cref="AssemblyLoadContext.Unload"/>; otherwise, <see langword="false"/>.
        /// Defaults to <see langword="true"/>.
        /// </param>
        public CollectibleAssemblyLoadContext(string name, bool isCollectible = true)
            : base(name, isCollectible)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="CollectibleAssemblyLoadContext"/> class
        /// with a value that indicates whether unloading is enabled.
        /// </summary>
        /// <param name="isCollectible">
        /// <see langword="true"/> to enable <see cref="AssemblyLoadContext.Unload"/>; otherwise, <see langword="false"/>.
        /// Defaults to <see langword="true"/>.
        /// </param>
        public CollectibleAssemblyLoadContext(bool isCollectible = true)
            : base(isCollectible: isCollectible)
        {
        }

        /// <summary>
        /// Shadow-loads a managed assembly from disk into this load context by reading the file (and optional PDB symbols)
        /// into memory streams and closing all <see cref="FileStream"/> handles immediately, ensuring no OS file handle lock
        /// remains on disk while retaining the original file path.
        /// </summary>
        /// <param name="assemblyPath">The full local file path to the managed assembly.</param>
        /// <returns>The loaded <see cref="Assembly"/> instance.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="assemblyPath"/> is null or empty.</exception>
        /// <exception cref="FileNotFoundException">Thrown when <paramref name="assemblyPath"/> does not exist.</exception>
        /// <exception cref="ObjectDisposedException">Thrown when this load context has already been unloaded.</exception>
        public Assembly LoadFromAssemblyPathWithoutLock(string assemblyPath)
        {
            if (string.IsNullOrWhiteSpace(assemblyPath))
            {
                throw new ArgumentException("Assembly path cannot be null or empty.", nameof(assemblyPath));
            }

            if (IsUnloaded)
            {
                throw new ObjectDisposedException(nameof(CollectibleAssemblyLoadContext), "Cannot load an assembly into an AssemblyLoadContext that has been unloaded.");
            }

            string fullPath = Path.GetFullPath(assemblyPath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"The assembly file could not be found: {fullPath}", fullPath);
            }

            Assembly assembly;
            using (var dllStream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dllMemory = new MemoryStream())
            {
                dllStream.CopyTo(dllMemory);
                dllMemory.Position = 0;

                string pdbPath = Path.ChangeExtension(fullPath, ".pdb");
                if (File.Exists(pdbPath))
                {
                    try
                    {
                        using (var pdbStream = new FileStream(pdbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var pdbMemory = new MemoryStream())
                        {
                            pdbStream.CopyTo(pdbMemory);
                            pdbMemory.Position = 0;
                            assembly = LoadFromStream(dllMemory, pdbMemory);
                        }
                    }
                    catch
                    {
                        dllMemory.Position = 0;
                        assembly = LoadFromStream(dllMemory);
                    }
                }
                else
                {
                    assembly = LoadFromStream(dllMemory);
                }
            }

            if (assembly != null)
            {
                TrackAssemblyPath(assembly, fullPath);
            }

            return assembly;
        }

        /// <summary>
        /// Shadow-loads an unmanaged (native) library from disk by copying its bytes into an isolated temporary shadow file
        /// and immediately closing the source <see cref="FileStream"/>, ensuring the original native library on disk is never
        /// locked by Windows and can be replaced live, while retaining its original file path.
        /// </summary>
        /// <param name="libraryPath">The full local file path to the unmanaged native library.</param>
        /// <returns>The native library handle, or <see cref="IntPtr.Zero"/> if loading failed.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="libraryPath"/> is null or empty.</exception>
        /// <exception cref="FileNotFoundException">Thrown when <paramref name="libraryPath"/> does not exist.</exception>
        /// <exception cref="ObjectDisposedException">Thrown when this load context has already been unloaded.</exception>
        public IntPtr LoadUnmanagedDllFromPathWithoutLock(string libraryPath)
        {
            if (string.IsNullOrWhiteSpace(libraryPath))
            {
                throw new ArgumentException("Library path cannot be null or empty.", nameof(libraryPath));
            }

            if (IsUnloaded)
            {
                throw new ObjectDisposedException(nameof(CollectibleAssemblyLoadContext), "Cannot load a native library into an AssemblyLoadContext that has been unloaded.");
            }

            string fullPath = Path.GetFullPath(libraryPath);
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException($"The native library file could not be found: {fullPath}", fullPath);
            }

            string shadowPath = CreateShadowCopyFile(fullPath, _shadowDirectoryId);

            IntPtr handle = IntPtr.Zero;
            if (!string.IsNullOrEmpty(shadowPath) && NativeLibrary.TryLoad(shadowPath, out handle) && handle != IntPtr.Zero)
            {
                lock (_syncRoot)
                {
                    _unmanagedLibraryPaths[handle] = fullPath;
                    _shadowNativeHandles.Add((handle, shadowPath));
                }

                return handle;
            }

            // Fallback to standard path load if shadow copy could not be loaded (e.g., side-by-side native manifest dependency).
            handle = LoadUnmanagedDllFromPath(fullPath);
            if (handle != IntPtr.Zero)
            {
                lock (_syncRoot)
                {
                    _unmanagedLibraryPaths[handle] = fullPath;
                }
            }

            return handle;
        }

        /// <summary>
        /// Creates a temporary shadow copy of <paramref name="sourcePath"/> by streaming its bytes with
        /// <see cref="FileShare.ReadWrite"/> and <see cref="FileShare.Delete"/> and closing all file handles immediately.
        /// </summary>
        /// <param name="sourcePath">The full local path to the source DLL.</param>
        /// <param name="scopeId">An optional unique folder identifier isolating shadow copies per load context.</param>
        /// <returns>The full path of the shadow-copied file.</returns>
        internal static string CreateShadowCopyFile(string sourcePath, string scopeId = null)
        {
            string shadowRoot = Path.Combine(
                Path.GetTempPath(),
                "NetModules",
                "ShadowNative",
                string.IsNullOrWhiteSpace(scopeId) ? Guid.NewGuid().ToString("N") : scopeId);

            Directory.CreateDirectory(shadowRoot);

            string shadowPath = Path.Combine(shadowRoot, Path.GetFileName(sourcePath));
            using (var sourceStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var destStream = new FileStream(shadowPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                sourceStream.CopyTo(destStream);
            }

            return shadowPath;
        }

        /// <summary>
        /// Associates a loaded <see cref="Assembly"/> with its original on-disk file path.
        /// This is necessary because assemblies loaded via <see cref="AssemblyLoadContext.LoadFromStream(Stream)"/>
        /// report an empty <see cref="Assembly.Location"/>.
        /// </summary>
        /// <param name="assembly">The loaded assembly.</param>
        /// <param name="assemblyPath">The original local file path of the assembly.</param>
        protected void TrackAssemblyPath(Assembly assembly, string assemblyPath)
        {
            if (assembly == null || string.IsNullOrWhiteSpace(assemblyPath))
            {
                return;
            }

            lock (_syncRoot)
            {
                _assemblyPaths[assembly] = Path.GetFullPath(assemblyPath);
            }
        }

        /// <summary>
        /// Attempts to retrieve the original on-disk file path for an assembly loaded by this context.
        /// </summary>
        /// <param name="assembly">The assembly to look up.</param>
        /// <param name="assemblyPath">When this method returns <see langword="true"/>, contains the local file path.</param>
        /// <returns><see langword="true"/> if a tracked path was found; otherwise, <see langword="false"/>.</returns>
        public bool TryGetAssemblyPath(Assembly assembly, out string assemblyPath)
        {
            if (assembly == null)
            {
                assemblyPath = null;
                return false;
            }

            lock (_syncRoot)
            {
                return _assemblyPaths.TryGetValue(assembly, out assemblyPath);
            }
        }

        /// <summary>
        /// Attempts to retrieve the original on-disk file path for a shadow-loaded unmanaged native library handle.
        /// </summary>
        /// <param name="libraryHandle">The native library handle returned by <see cref="LoadUnmanagedDllFromPathWithoutLock(string)"/>.</param>
        /// <param name="libraryPath">When this method returns <see langword="true"/>, contains the original local file path.</param>
        /// <returns><see langword="true"/> if a tracked path was found; otherwise, <see langword="false"/>.</returns>
        public bool TryGetUnmanagedLibraryPath(IntPtr libraryHandle, out string libraryPath)
        {
            if (libraryHandle == IntPtr.Zero)
            {
                libraryPath = null;
                return false;
            }

            lock (_syncRoot)
            {
                return _unmanagedLibraryPaths.TryGetValue(libraryHandle, out libraryPath);
            }
        }

        /// <summary>
        /// Clears internal managed references and releases any shadow-copied native libraries held by this load context
        /// so garbage collection can reclaim it cleanly. Derived classes should override this method to clear additional
        /// managed state without calling <see cref="AssemblyLoadContext.Unload"/> or manipulating GC finalization.
        /// </summary>
        protected virtual void ClearManagedReferences()
        {
            List<(IntPtr Handle, string ShadowPath)> nativeHandlesToFree;

            lock (_syncRoot)
            {
                _assemblyPaths.Clear();
                _unmanagedLibraryPaths.Clear();
                nativeHandlesToFree = new List<(IntPtr, string)>(_shadowNativeHandles);
                _shadowNativeHandles.Clear();
            }

            foreach (var entry in nativeHandlesToFree)
            {
                try
                {
                    if (entry.Handle != IntPtr.Zero)
                    {
                        NativeLibrary.Free(entry.Handle);
                    }
                }
                catch
                {
                    // Best-effort native library release.
                }

                try
                {
                    if (!string.IsNullOrEmpty(entry.ShadowPath) && File.Exists(entry.ShadowPath))
                    {
                        File.Delete(entry.ShadowPath);
                    }
                }
                catch
                {
                    // Shadow file cleanup is best-effort; original DLL was never locked.
                }
            }

            DependencyResolver = null;
            UnmanagedDependencyResolver = null;
        }

        /// <summary>
        /// Safely initiates unloading of this load context once, releasing all tracked managed references
        /// and invoking <see cref="AssemblyLoadContext.Unload"/> if <see cref="AssemblyLoadContext.IsCollectible"/> is <see langword="true"/>.
        /// </summary>
        public new virtual void Unload()
        {
            if (Interlocked.Exchange(ref _unloaded, 1) != 0)
            {
                return;
            }

            ClearManagedReferences();

            if (IsCollectible)
            {
                base.Unload();
            }
        }

        /// <summary>
        /// Disposes this load context by invoking <see cref="Unload"/>.
        /// </summary>
        public void Dispose()
        {
            Unload();
        }
    }
}
