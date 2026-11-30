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

namespace NetModules.Interfaces
{
    /// <summary>
    /// Defines a collection that discovers, loads, unloads, reloads, and queries <see cref="IModule"/> instances
    /// hosted by an <see cref="IModuleHost"/>.
    /// </summary>
    public interface IModuleCollection
    {
        /// <summary>
        /// Returns a list containing the <see cref="ModuleName"/> of all discovered modules whether loaded or not.
        /// </summary>
        /// <returns>A list of discovered <see cref="ModuleName"/> identifiers.</returns>
        IList<ModuleName> GetModuleNames();


        /// <summary>
        /// Returns a list of currently loaded modules. If <paramref name="event"/> is provided,
        /// only loaded modules capable of handling that <see cref="IEvent"/> are returned.
        /// </summary>
        /// <param name="event">An optional <see cref="IEvent"/> to filter matching handlers.</param>
        /// <returns>A list of matching loaded <see cref="IModule"/> instances.</returns>
        IList<IModule> GetLoadedModules(IEvent @event = null);


        /// <summary>
        /// Discovers and imports modules from the <see cref="IModuleHost.WorkingDirectory"/>.
        /// </summary>
        void ImportModules();


        /// <summary>
        /// Loads a specific module by its <see cref="ModuleName"/>.
        /// </summary>
        /// <param name="module">The <see cref="ModuleName"/> of the module to load.</param>
        void LoadModule(ModuleName module);

        /// <summary>
        /// Initializes and loads the specified modules (or all auto-load modules when <paramref name="modules"/> is <see langword="null"/>),
        /// invoking <see cref="IModule.OnLoading"/>, <see cref="IModule.OnLoaded"/>, and <see cref="IModule.OnAllModulesLoaded"/> in priority order.
        /// </summary>
        /// <param name="modules">An optional list of <see cref="ModuleName"/> values to load, or <see langword="null"/> to load all auto-loaded modules.</param>
        void LoadModules(IList<ModuleName> modules = null);

        /// <summary>
        /// Unloads a specific module by its <see cref="ModuleName"/>.
        /// </summary>
        /// <param name="module">The <see cref="ModuleName"/> of the module to unload.</param>
        void UnloadModule(ModuleName module);

        /// <summary>
        /// Unloads the specified modules (or all loaded modules when <paramref name="modules"/> is <see langword="null"/>),
        /// invoking lifecycle unload callbacks and releasing collectible load contexts.
        /// </summary>
        /// <param name="modules">A list of selected modules to unload, or <see langword="null"/> to unload all modules.</param>
        void UnloadModules(IList<ModuleName> modules = null);


        /// <summary>
        /// Unloads and reloads the specified modules (or all modules when <paramref name="modules"/> is <see langword="null"/>).
        /// </summary>
        /// <param name="modules">A list of selected modules to reload, or <see langword="null"/> to reload all modules.</param>
        void ReloadModules(IList<ModuleName> modules = null);


        /// <summary>
        /// Checks whether a module with the specified <paramref name="name"/> (and optional version range) has been discovered.
        /// </summary>
        /// <param name="name">Name of the module to look for.</param>
        /// <param name="min">Optional inclusive minimum module version.</param>
        /// <param name="max">Optional inclusive maximum module version.</param>
        /// <returns><see langword="true"/> if a matching module is available; otherwise, <see langword="false"/>.</returns>
        bool HasModule(ModuleName name, Version min = null, Version max = null);


        /// <summary>
        /// Returns all initialized modules assignable to <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The module type or interface to filter by.</typeparam>
        /// <returns>A list of matching <see cref="IModule"/> instances.</returns>
        IList<IModule> GetModulesByType<T>() where T : IModule;


        /// <summary>
        /// Returns all loaded modules registered as <see cref="IEventPreHandler"/> for the specified <see cref="IEvent"/>.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> being dispatched.</param>
        /// <returns>A list of matching <see cref="IEventPreHandler"/> instances.</returns>
        IList<IEventPreHandler> GetPreHandlers(IEvent e);


        /// <summary>
        /// Returns all loaded modules registered as <see cref="IEventPostHandler"/> for the specified <see cref="IEvent"/>.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> that was dispatched.</param>
        /// <returns>A list of matching <see cref="IEventPostHandler"/> instances.</returns>
        IList<IEventPostHandler> GetPostHandlers(IEvent e);
    }
}
