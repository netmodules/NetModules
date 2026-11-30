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
    /// Defines a collection of discovered <see cref="IEvent"/> types managed by an <see cref="IModuleHost"/>,
    /// including methods to inspect, instantiate, import, unload, and reload event assemblies.
    /// </summary>
    public interface IEventCollection
    {
        /// <summary>
        /// Instantiates a concrete <see cref="IEvent"/> instance from its discovered <see cref="Type"/>.
        /// </summary>
        /// <param name="type">The concrete <see cref="Type"/> of the event to instantiate.</param>
        /// <returns>A newly created <see cref="IEvent"/> instance, or <see langword="null"/> if not found or instantiation failed.</returns>
        IEvent GetSolidEventFromType(Type type);

        /// <summary>
        /// Instantiates a concrete <see cref="IEvent"/> instance from its generic type signature.
        /// </summary>
        /// <typeparam name="T">The concrete event type implementing <see cref="IEvent{I, O}"/>.</typeparam>
        /// <typeparam name="I">The event input type implementing <see cref="IEventInput"/>.</typeparam>
        /// <typeparam name="O">The event output type implementing <see cref="IEventOutput"/>.</typeparam>
        /// <returns>A newly created <see cref="IEvent"/> instance, or <see langword="null"/> if not found or instantiation failed.</returns>
        IEvent GetSolidEventFromType<T, I, O>() where T : IEvent<I, O> where I : IEventInput where O : IEventOutput;

        /// <summary>
        /// Instantiates a concrete <see cref="IEvent"/> instance using its registered <see cref="EventName"/>.
        /// </summary>
        /// <param name="name">The unique <see cref="EventName"/> of the event to instantiate.</param>
        /// <returns>A newly created <see cref="IEvent"/> instance, or <see langword="null"/> if not found or instantiation failed.</returns>
        IEvent GetSolidEventFromName(EventName name);

        /// <summary>
        /// Returns a list of all <see cref="EventName"/> identifiers known to the current <see cref="IModuleHost"/>.
        /// </summary>
        /// <returns>A list of known <see cref="EventName"/> values.</returns>
        IList<EventName> GetKnownEvents();

        /// <summary>
        /// Returns a list of all concrete event <see cref="Type"/> objects known to the current <see cref="IModuleHost"/>.
        /// </summary>
        /// <returns>A list of known event <see cref="Type"/> objects.</returns>
        IList<Type> GetKnownEventTypes();

        /// <summary>
        /// Returns the file <see cref="Uri"/> locations of all assemblies exporting discovered events.
        /// </summary>
        /// <returns>A list of distinct event assembly file <see cref="Uri"/> locations.</returns>
        IList<Uri> GetEventAssemblyLocations();

        /// <summary>
        /// Discovers and imports event assemblies from the <see cref="IModuleHost.WorkingDirectory"/>.
        /// </summary>
        void ImportEvents();

        /// <summary>
        /// Releases all imported event type references and unloads any collectible event assemblies
        /// so updated event DLLs can be replaced on disk and reloaded.
        /// </summary>
        void UnloadEvents();

        /// <summary>
        /// Unloads all collectible event assemblies and re-imports events from disk.
        /// </summary>
        void ReloadEvents();
    }
}
