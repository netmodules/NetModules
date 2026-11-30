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
using System.Linq;
using System.Collections.Generic;
using NetModules.Interfaces;
using NetModules.Events;

namespace NetModules.Classes
{
    /// <summary>
    /// Stores and manages all discovered <see cref="IEvent"/> types for an <see cref="IModuleHost"/>,
    /// including lifecycle management of collectible <see cref="AssemblyLoader"/> contexts for external event assemblies.
    /// </summary>
    [Serializable]
    public class EventCollection : List<Type>, IEventCollection
    {
        internal IModuleHost Host { get; set; }
        private bool Imported;

        private readonly IDictionary<Type, IEvent> ImportedEvents;
        private readonly List<AssemblyLoader> EventLoadContexts;
        private IList<Uri> EventPaths = new List<Uri>();

        internal EventCollection(IModuleHost host)
        {
            Host = host;
            ImportedEvents = new Dictionary<Type, IEvent>();
            EventLoadContexts = new List<AssemblyLoader>();
        }

        /// <inheritdoc/>
        public virtual void ImportEvents()
        {
            if (Imported)
            {
                Host?.Log(LoggingEvent.Severity.Error, Constants._EventsAlreadyImported);

                if (System.Diagnostics.Debugger.IsAttached)
                {
                    throw new Exception(Constants._EventsAlreadyImported);
                }

                return;
            }

            var events = TypeManager.FindEventsWithLoaders<IEvent>(Host, Host.WorkingDirectory, 1, out var loaders);

            Host?.Log(LoggingEvent.Severity.Debug, string.Format(Constants._EventsImporting, events.Count));

            EventLoadContexts.AddRange(loaders);
            EventPaths = events
                .Select(e => e.GetPathToAssembly(directoryOnly: false))
                .Where(u => u != null)
                .Distinct()
                .ToList();

            AddRange(events);

            foreach (var @event in events)
            {
                try
                {
                    ImportedEvents.Add(@event, TypeManager.InstantiateEvent(@event));
                }
                catch (Exception ex)
                {
                    Host?.Log(LoggingEvent.Severity.Error
                        , Constants._EventImportError
                        , @event.FullName
                        , ex);
                }
            }

            Imported = true;
            Host?.Log(LoggingEvent.Severity.Trace, Constants._EventsImported);
        }

        /// <inheritdoc/>
        public virtual void UnloadEvents()
        {
            ImportedEvents.Clear();
            EventPaths = new List<Uri>();
            Clear();

            foreach (var loader in EventLoadContexts)
            {
                if (loader != null && loader.IsCollectible)
                {
                    loader.Unload();
                }
            }

            EventLoadContexts.Clear();
            Imported = false;
        }

        /// <inheritdoc/>
        public virtual void ReloadEvents()
        {
            UnloadEvents();
            ImportEvents();
        }

        /// <inheritdoc/>
        public IList<Uri> GetEventAssemblyLocations()
        {
            return EventPaths;
        }

        /// <inheritdoc/>
        public IList<EventName> GetKnownEvents()
        {
            return ImportedEvents.Values.Select(i => i.Name).ToList();
        }

        /// <inheritdoc/>
        public IList<Type> GetKnownEventTypes()
        {
            return ImportedEvents.Keys.ToList();
        }

        /// <inheritdoc/>
        public IEvent GetSolidEventFromName(EventName name)
        {
            var imported = ImportedEvents.FirstOrDefault(i => i.Value.Name == name);

            if (imported.Equals(default(KeyValuePair<Type, IEvent>)))
            {
                return null;
            }

            try
            {
                Host?.Log(LoggingEvent.Severity.Trace
                    , Constants._EventInstantiate
                    , imported.Value.Name
                    , imported.Key.FullName);

                return TypeManager.InstantiateEvent(imported.Key);
            }
            catch (Exception ex)
            {
                Host?.Log(LoggingEvent.Severity.Error
                    , Constants._EventInstantiateError
                    , imported.Value.Name.ToString()
                    , imported.Key.FullName
                    , ex);
            }

            return null;
        }

        /// <inheritdoc/>
        public IEvent GetSolidEventFromType(Type type)
        {
            var imported = ImportedEvents.FirstOrDefault(i => i.Key == type);

            if (imported.Equals(default(KeyValuePair<Type, IEvent>)))
            {
                return null;
            }

            try
            {
                Host?.Log(LoggingEvent.Severity.Trace
                    , Constants._EventInstantiate
                    , imported.Value.Name
                    , imported.Key.FullName);

                return TypeManager.InstantiateEvent(imported.Key);
            }
            catch (Exception ex)
            {
                Host?.Log(LoggingEvent.Severity.Error
                    , Constants._EventInstantiateError
                    , imported.Value.Name.ToString()
                    , imported.Key.FullName
                    , ex);
            }

            return null;
        }

        /// <inheritdoc/>
        public IEvent GetSolidEventFromType<T, I, O>() where T : IEvent<I, O> where I : IEventInput where O : IEventOutput
        {
            var imported = ImportedEvents.FirstOrDefault(i => i.Key == typeof(T));

            if (imported.Equals(default(KeyValuePair<Type, IEvent>)))
            {
                return null;
            }

            try
            {
                Host?.Log(LoggingEvent.Severity.Trace
                    , Constants._EventInstantiate
                    , imported.Value.Name
                    , imported.Key.FullName);

                return TypeManager.InstantiateEvent(imported.Key);
            }
            catch (Exception ex)
            {
                Host?.Log(LoggingEvent.Severity.Error
                    , Constants._EventInstantiateError
                    , imported.Value.Name.ToString()
                    , imported.Key.FullName
                    , ex);
            }

            return null;
        }
    }
}
