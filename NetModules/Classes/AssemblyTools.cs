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
using System.Reflection;
using System.Runtime.Loader;

namespace NetModules.Classes
{
    /// <summary>
    /// Internal reflection utilities for retrieving assembly metadata and file locations,
    /// including assemblies loaded from memory streams via <see cref="CollectibleAssemblyLoadContext"/>.
    /// </summary>
    [Serializable]
    internal static class AssemblyTools
    {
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
        /// Supports assemblies loaded from memory streams via <see cref="CollectibleAssemblyLoadContext"/>
        /// where <see cref="Assembly.Location"/> is empty.
        /// </summary>
        /// <param name="T">The <see cref="Type"/> whose defining assembly path should be retrieved.</param>
        /// <param name="directoryOnly">
        /// If <see langword="true"/>, returns the directory containing the assembly;
        /// if <see langword="false"/>, returns the full file path to the assembly.
        /// </param>
        /// <returns>A file <see cref="Uri"/> pointing to the assembly directory or file.</returns>
        public static Uri GetPathToAssembly(this Type T, bool directoryOnly = true)
        {
            var assembly = T.GetTypeInfo().Assembly;
            string location = GetAssemblyFilePath(assembly);

            if (string.IsNullOrEmpty(location))
            {
                location = AppContext.BaseDirectory;
                return new Uri(location);
            }

            if (directoryOnly)
            {
                return new Uri(Path.GetDirectoryName(location));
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
    }
}
