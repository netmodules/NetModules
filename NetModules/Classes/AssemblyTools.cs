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
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace NetModules.Classes
{
    /// <summary>
    /// Internal reflection utilities for retrieving assembly metadata and file locations,
    /// including assemblies loaded from memory streams via <see cref="CollectibleAssemblyLoadContext"/>
    /// and assemblies bundled inside single-file published executables (<c>PublishSingleFile=true</c>).
    /// </summary>
    [Serializable]
    internal static class AssemblyTools
    {
        /// <summary>
        /// Determines whether the current process is running as a single-file published application
        /// (<c>&lt;PublishSingleFile&gt;true&lt;/PublishSingleFile&gt;</c>), where bundled assemblies
        /// report an empty <see cref="Assembly.Location"/>.
        /// </summary>
        /// <returns><see langword="true"/> if running from a single-file bundle; otherwise, <see langword="false"/>.</returns>
        public static bool IsSingleFileDeployment()
        {
            var entry = Assembly.GetEntryAssembly();
            return entry != null && string.IsNullOrEmpty(entry.Location);
        }

        /// <summary>
        /// Returns the full file path to the launched executable when running as a single-file published app
        /// (via <see cref="Environment.ProcessPath"/> or <see cref="ProcessModule.FileName"/>).
        /// </summary>
        /// <returns>The full local file path to the launched executable, or <see langword="null"/> if unavailable.</returns>
        public static string GetSingleFileExecutablePath()
        {
            string processPath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(processPath) && File.Exists(processPath))
            {
                return Path.GetFullPath(processPath);
            }

            try
            {
                string mainModulePath = Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(mainModulePath) && File.Exists(mainModulePath))
                {
                    return Path.GetFullPath(mainModulePath);
                }
            }
            catch
            {
                // Ignore restricted process inspection environments.
            }

            return null;
        }

        /// <summary>
        /// Returns the working directory spoofed from the launched single-file executable's location on disk
        /// (rather than any temporary extraction directory), falling back to <see cref="AppContext.BaseDirectory"/>.
        /// </summary>
        /// <returns>The full local directory path of the launched executable.</returns>
        public static string GetSingleFileWorkingDirectory()
        {
            if (IsSingleFileDeployment())
            {
                string exePath = GetSingleFileExecutablePath();
                if (!string.IsNullOrEmpty(exePath))
                {
                    string exeDir = Path.GetDirectoryName(exePath);
                    if (!string.IsNullOrEmpty(exeDir) && Directory.Exists(exeDir))
                    {
                        return EnsureTrailingDirectorySeparator(exeDir);
                    }
                }
            }

            return EnsureTrailingDirectorySeparator(AppContext.BaseDirectory);
        }

        /// <summary>
        /// Enumerates all managed assemblies bundled inside a single-file executable (including the entry assembly,
        /// already-loaded non-framework assemblies, and application assemblies listed in
        /// <c>TRUSTED_PLATFORM_ASSEMBLIES</c> that have not yet been loaded lazily).
        /// </summary>
        /// <returns>A list of bundled <see cref="Assembly"/> instances.</returns>
        public static IList<Assembly> GetSingleFileBundledAssemblies()
        {
            var results = new List<Assembly>();
            var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAdd(Assembly asm)
            {
                if (asm == null || asm.IsDynamic)
                {
                    return;
                }

                string simpleName = asm.GetName().Name;
                if (string.IsNullOrEmpty(simpleName) || IsFrameworkAssemblyName(simpleName))
                {
                    return;
                }

                if (seenNames.Add(simpleName))
                {
                    results.Add(asm);
                }
            }

            // Always include the entry assembly and NetModules core assembly first.
            TryAdd(Assembly.GetEntryAssembly());
            TryAdd(typeof(AssemblyTools).Assembly);

            // Include any non-framework assemblies already loaded in AssemblyLoadContext.Default.
            foreach (var asm in AssemblyLoadContext.Default.Assemblies)
            {
                TryAdd(asm);
            }

            // Include bundled application/plugin assemblies listed in TRUSTED_PLATFORM_ASSEMBLIES
            // (for example, ProjectReferences like BasicConsoleLoggingModule that are bundled into the
            // single-file exe even if not directly referenced in C# code by Program.cs).
            if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa && !string.IsNullOrWhiteSpace(tpa))
            {
                foreach (var entryPath in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    string simpleName = Path.GetFileNameWithoutExtension(entryPath);
                    if (string.IsNullOrEmpty(simpleName) || seenNames.Contains(simpleName) || IsFrameworkAssemblyName(simpleName))
                    {
                        continue;
                    }

                    // If the file actually exists as a loose DLL on disk alongside the single-file exe,
                    // let standard directory scanning discover it as a collectible shadow-loaded assembly.
                    if (File.Exists(entryPath))
                    {
                        continue;
                    }

                    try
                    {
                        var loaded = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(simpleName));
                        TryAdd(loaded);
                    }
                    catch
                    {
                        // Ignore unresolvable or non-managed entries.
                    }
                }
            }

            return results;
        }

        private static bool IsFrameworkAssemblyName(string simpleName)
        {
            if (string.IsNullOrEmpty(simpleName))
            {
                return true;
            }

            return simpleName.StartsWith("System.", StringComparison.OrdinalIgnoreCase)
                || simpleName.Equals("System", StringComparison.OrdinalIgnoreCase)
                || simpleName.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase)
                || simpleName.Equals("netstandard", StringComparison.OrdinalIgnoreCase)
                || simpleName.Equals("mscorlib", StringComparison.OrdinalIgnoreCase)
                || simpleName.Equals("WindowsBase", StringComparison.OrdinalIgnoreCase)
                || simpleName.Equals("PresentationCore", StringComparison.OrdinalIgnoreCase)
                || simpleName.Equals("PresentationFramework", StringComparison.OrdinalIgnoreCase)
                || simpleName.Equals("Accessibility", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Fetch assembly identity information from the <see cref="Assembly"/> that contains the specified type.
        /// </summary>
        /// <typeparam name="T">A type whose defining assembly information should be retrieved.</typeparam>
        /// <returns>The <see cref="AssemblyName"/> describing the defining assembly.</returns>
        public static AssemblyName GetAssemblyInfo<T>() where T : Type
        {
            return GetAssemblyInfo(typeof(T));
        }

        /// <summary>
        /// Fetch assembly identity information from the <see cref="Assembly"/> that contains <paramref name="T"/>.
        /// </summary>
        /// <param name="T">The <see cref="Type"/> whose defining assembly information should be retrieved.</param>
        /// <returns>The <see cref="AssemblyName"/> describing the defining assembly.</returns>
        public static AssemblyName GetAssemblyInfo(this Type T)
        {
            var assembly = T.GetTypeInfo().Assembly;
            return assembly.GetName();
        }

        /// <summary>
        /// Returns the file or directory location of the loaded assembly that contains the specified type.
        /// </summary>
        /// <typeparam name="T">A type whose defining assembly path should be retrieved.</typeparam>
        /// <returns>A file <see cref="Uri"/> pointing to the assembly directory.</returns>
        public static Uri GetPathToAssembly<T>() where T : Type
        {
            return GetPathToAssembly(typeof(T));
        }

        /// <summary>
        /// Returns the file or directory location of the loaded assembly that contains <paramref name="T"/>.
        /// Supports assemblies shadow-loaded from memory streams via <see cref="CollectibleAssemblyLoadContext"/>
        /// as well as single-file published apps (<c>PublishSingleFile=true</c>), where the path is resolved from
        /// the launched single-file executable's location on disk.
        /// </summary>
        /// <param name="T">The <see cref="Type"/> whose defining assembly path should be retrieved.</param>
        /// <param name="directoryOnly">
        /// If <see langword="true"/>, returns the directory containing the assembly (or single-file executable);
        /// if <see langword="false"/>, returns the full file path to the assembly (or single-file executable).
        /// </param>
        /// <returns>A file <see cref="Uri"/> pointing to the assembly directory or file.</returns>
        public static Uri GetPathToAssembly(this Type T, bool directoryOnly = true)
        {
            var assembly = T.GetTypeInfo().Assembly;
            string location = GetAssemblyFilePath(assembly);

            if (string.IsNullOrEmpty(location))
            {
                if (IsSingleFileDeployment())
                {
                    string exePath = GetSingleFileExecutablePath();
                    if (!string.IsNullOrEmpty(exePath))
                    {
                        return directoryOnly
                            ? new Uri(EnsureTrailingDirectorySeparator(Path.GetDirectoryName(exePath)))
                            : new Uri(exePath);
                    }
                }

                string baseDir = EnsureTrailingDirectorySeparator(AppContext.BaseDirectory);
                return new Uri(baseDir);
            }

            if (directoryOnly)
            {
                return new Uri(EnsureTrailingDirectorySeparator(Path.GetDirectoryName(location)));
            }
            else
            {
                return new Uri(location);
            }
        }

        /// <summary>
        /// Resolves the on-disk file path for an <see cref="Assembly"/>, checking tracked paths on
        /// <see cref="CollectibleAssemblyLoadContext"/> when <see cref="Assembly.Location"/> is empty.
        /// </summary>
        /// <param name="assembly">The assembly to inspect.</param>
        /// <returns>The full local file path if known; otherwise, <see langword="null"/>.</returns>
        public static string GetAssemblyFilePath(Assembly assembly)
        {
            if (assembly == null)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(assembly.Location))
            {
                return assembly.Location;
            }

            var context = AssemblyLoadContext.GetLoadContext(assembly);
            if (context is CollectibleAssemblyLoadContext collectible
                && collectible.TryGetAssemblyPath(assembly, out string trackedPath))
            {
                return trackedPath;
            }

            return null;
        }

        private static string EnsureTrailingDirectorySeparator(string directoryPath)
        {
            if (string.IsNullOrEmpty(directoryPath))
            {
                return directoryPath;
            }

            char last = directoryPath[directoryPath.Length - 1];
            if (last != Path.DirectorySeparatorChar && last != Path.AltDirectorySeparatorChar)
            {
                return directoryPath + Path.DirectorySeparatorChar;
            }

            return directoryPath;
        }
    }
}
