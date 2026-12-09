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
using System.Reflection;
using System.Collections.Generic;
using NetModules.Interfaces;
using NetModules.Attributes;
using NetModules.Events;

namespace NetModules.Classes
{
    /// <summary>
    /// Manages the collection of discovered and loaded <see cref="IModule"/> instances for an <see cref="IModuleHost"/>,
    /// coordinating module discovery, priority-ordered loading/unloading, and event dispatch through pre-handlers,
    /// handlers, and post-handlers.
    /// </summary>
    [Serializable]
    public class ModuleCollection : List<IModule>, IModuleCollection,
        IEventHandler,
        IEventPreHandler<IEvent>,
        IEventPostHandler<IEvent>
    {
        

        /// <summary>
        /// The list of imported modules ordered by <see cref="ModuleAttribute.LoadPriority"/>. When <see cref="LoadModules(IList{ModuleName})"/>
        /// is invoked, the modules are loaded in the order they appear in this list.
        /// </summary>
        private List<IModuleContainer> Containers;


        /// <summary>
        /// Internal accessor to the <see cref="IModuleHost"/> instance.
        /// </summary>
        private IModuleHost Host;


        /// <summary>
        /// Initializes a new instance of <see cref="ModuleCollection"/> bound to the specified <paramref name="host"/>.
        /// </summary>
        /// <param name="host">The parent <see cref="IModuleHost"/>.</param>
        public ModuleCollection(IModuleHost host)
        {
            Containers = new List<IModuleContainer>();
            Host = host;
        }

        /// <summary>
        /// Returns a list containing the names of all modules that have been discovered through <see cref="ImportModules"/>.
        /// Modules are returned in the order that they will be loaded by invoking <see cref="LoadModules(IList{ModuleName})"/>.
        /// </summary>
        /// <returns>A list of discovered <see cref="ModuleName"/> identifiers.</returns>
        public virtual IList<ModuleName> GetModuleNames()
        {
            return Containers.Select(c => c.ModuleAttributes.Name).ToList();
        }


        /// <summary>
        /// Returns a list of <see cref="IModule"/> containing all modules where <see cref="Module.Loaded"/> is <see langword="true"/>.
        /// This list is ordered by <see cref="ModuleAttribute.HandlePriority"/>. If an <see cref="IEvent"/> is passed into this method,
        /// only loaded modules capable of handling the specified event (respecting <see cref="EventHandlerAttribute"/>) are returned.
        /// </summary>
        /// <param name="e">An optional <see cref="IEvent"/> to filter matching handlers.</param>
        /// <returns>A list of matching loaded <see cref="IModule"/> instances.</returns>
        public virtual IList<IModule> GetLoadedModules(IEvent e = null)
        {
            if (e == null)
            {
                return this.Where(module => module.Loaded).ToList();
            }

            var handler = e.GetType().GetCustomAttribute<EventHandlerAttribute>();
            
            if (handler != null && handler.ModuleNames != null && handler.ModuleNames.Length > 0)
            {
                return this.Where(module => module.Loaded
                    && handler.ModuleNames.Any(n => n.Equals(module.ModuleAttributes.Name))
                    && module.CanHandle(e)).ToList();
            }

            return this.Where(module => module.Loaded && module.CanHandle(e)).ToList();
        }


        /// <summary>
        /// Returns all initialized <see cref="IModule"/> instances assignable to <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The module type or interface to filter by.</typeparam>
        /// <returns>A list of matching initialized <see cref="IModule"/> instances.</returns>
        public virtual IList<IModule> GetModulesByType<T>() where T : IModule
        {
            var tName = typeof(T).FullName;

            Host.Log(LoggingEvent.Severity.Trace
                , Constants._ModulesFindByType
                , tName);

            var modules = Containers.Where(c => c.Module != null && typeof(T).IsAssignableFrom(c.ModuleType)).Select(c => c.Module as IModule).ToList();

            Host.Log(LoggingEvent.Severity.Trace
                , string.Format(Constants._ModulesFindByTypeFound, modules.Count)
                , tName);
            
            return modules;
        }


        /// <summary>
        /// Checks whether a module with the specified <paramref name="name"/> (and optional version range) has been discovered via <see cref="ImportModules"/>.
        /// </summary>
        /// <param name="name">The <see cref="ModuleName"/> to search for.</param>
        /// <param name="min">Optional inclusive minimum module version.</param>
        /// <param name="max">Optional inclusive maximum module version.</param>
        /// <returns><see langword="true"/> if a matching module exists; otherwise, <see langword="false"/>.</returns>
        public virtual bool HasModule(ModuleName name, Version min = null, Version max = null)
        {
            if (min == null && max == null)
            {
                return Containers.Any(c => c.ModuleAttributes.Name == name);
            }
            else if (min == null)
            {
                return Containers.Any(c => c.ModuleAttributes.Name == name && c.ModuleAttributes.Version <= max);
            }
            else if (max == null)
            {
                return Containers.Any(c => c.ModuleAttributes.Name == name && c.ModuleAttributes.Version >= min);
            }

            return Containers.Any(c => c.ModuleAttributes.Name == name && c.ModuleAttributes.Version >= min && c.ModuleAttributes.Version <= max);
        }


        /// <summary>
        /// This method is used to discover and import modules using the <see cref="IModuleHost.WorkingDirectory"/> property.
        /// The default <see cref="ModuleCollection"/> implementation will search for modules in this directory and in all
        /// directories 1 level deep from this directory. This allows you to have nested modules that may also implement
        /// <see cref="IModuleHost"/> with their own nested child modules. The default <see cref="ModuleHost"/> attempts to
        /// import modules in its own constructor so directly invoking this method may not be required. You can periodically
        /// check for and import newly added modules at any time.
        /// </summary>
        public virtual void ImportModules()
        {
            // We add the containers and sort them by the order that they should be loaded, that is specified using the
            // ModuleAttributes.ModuleLoadPriority property.

            var containers = TypeManager.FindModules<Module>(Host, Host.WorkingDirectory, 1);

            Host.Log(LoggingEvent.Severity.Trace, string.Format(Constants._ModulesImporting, containers.Count));

            // Seems long but allows importing newly installed modules provided they are unique and an instance is not already loaded.
            // Tried to use Linq Exclude method here but didn't seem to be working even though GetHashCode and Equals are correctly
            // overidden???
            Containers.AddRange(
                containers.Where(
                    @new => !Containers.Any(
                        current => @new.ModuleAttributes.Name.Equals(current.ModuleAttributes.Name)
                    )
                ).OrderBy(module => module.ModuleAttributes.LoadPriority));

            // The modules are initially added to ModuleCollection in the order that they should handle events. This is specified
            // using the ModuleAttributes.EventHandlePriority property. Since ModuleCollection inherits from List<Type> it means that
            // the ModuleCollection List<Type> can simply be reordered to change the event handle order. A useage example where this
            // may be required could be if NetModules is being used to build a plugin based effects mixer for an audio
            // stream event. You may wish to allow the user to change the order in which the effects modules process the audio stream
            // event via an GUI with drag/drop. The modules in ModuleCollection would then be programmatically reordered to suit the
            // user selection.
            Clear();
            AddRange(Containers.OrderBy(container => container.ModuleAttributes.HandlePriority).Select(container => container as IModule));
            Host.Log(LoggingEvent.Severity.Trace, Constants._ModulesImported);
        }



        /// <summary>
        /// Loads a specific module by its <see cref="ModuleName"/>. See <see cref="LoadModules(IList{ModuleName})"/> for more details.
        /// </summary>
        /// <param name="module">The <see cref="ModuleName"/> of the module to load.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="module"/> is the default uninitialized <see cref="ModuleName"/>.</exception>
        public virtual void LoadModule(ModuleName module)
        {
            if (module == default(ModuleName))
            {
                throw new ArgumentException(nameof(module));
            }

            LoadModules(new List<ModuleName>() { module });
        }

        /// <summary>
        /// Initializes and loads modules so they are ready to handle <see cref="IEvent"/> instances.
        /// Passing a list of <see cref="ModuleName"/> values loads only the specified subset; passing <see langword="null"/>
        /// loads all discovered modules where <see cref="ModuleAttribute.AutoLoad"/> is <see langword="true"/>.
        /// </summary>
        /// <param name="modules">An optional list of <see cref="ModuleName"/> values to load, or <see langword="null"/> to load all auto-loaded modules.</param>
        public virtual void LoadModules(IList<ModuleName> modules = null)
        {
            // We first need to initialize each module inside its container. The loading process of an array of modules is as follows:
            // 1) Ensure all module dependencies exist within the module ModuleAttributes.Dependencies array
            // 2) Initialize each module so we have a useable module type and can invoke its methods.
            // 3) Invoke OnLoading on each module based on ModuleAttributes.ModuleLoadPriority property. This allows the module to initialize
            //    and configure any requirements within itself that may require communication with other modules.
            // 4) Invoke OnLoaded on each module based on ModuleAttributes.ModuleLoadPriority property.

            // When importing modules the containers are ordered by ModuleAttributes.LoadPriority, this makes it easier to
            // itterate each container and invoke the requirements in order.

            foreach (var c in Containers)
            {
                if (modules != null && !modules.Contains(c.ModuleAttributes.Name))
                {
                    continue;
                }

                // Check dependencies...
                var missing = c.ModuleAttributes.Dependencies.Where(d => !HasModule(d));
                if (missing.Count() > 0)
                {
                    Host.Log(LoggingEvent.Severity.Warning
                        ,Constants._ModuleMissingDependencies
                        , c.ModuleAttributes.Name
                        , missing);
                }
            }

            foreach (var c in Containers)
            {
                if (modules != null && !modules.Contains(c.ModuleAttributes.Name))
                {
                    continue;
                }
                else if (modules == null && !c.ModuleAttributes.AutoLoad)
                {
                    continue;
                }

                // Initialize the container. This creates an instance of the module using Activator.CreatInstance.
                if (!c.Initialized)
                {
                    Host.Log(LoggingEvent.Severity.Trace
                        , Constants._ModuleInitializing
                        , c.ModuleAttributes);

                    c.InitializeModule();
                }
            }


            // Look for IModules with the IModuleAttribute.LoadFirst property set to true and trigger these to fully load before other modules.
            var loadFirst = Containers.Where(c => c.ModuleAttributes.LoadFirst == true);

            if (loadFirst != null && loadFirst.Count() > 0)
            {
                foreach (var c in loadFirst)
                {
                    if (!c.Initialized || (modules != null && !modules.Contains(c.ModuleAttributes.Name)))
                    {
                        Host.Log(LoggingEvent.Severity.Trace, string.Format(Constants._ModuleNotLoaded, $"{c.ModuleAttributes.Name}.OnLoading()...")
                        , c.ModuleAttributes);
                        continue;
                    }

                    // Invoke the OnLoading method on each module in the order that they should be loaded.
                    // We set the loaded property to true here so that any dependant module can raise events to
                    // its dependencies while loading.
                    if (!c.Module.Loaded)
                    {
                        Host.Log(LoggingEvent.Severity.Trace, Constants._ModuleLoading
                            , c.ModuleAttributes);
                        
                        c.Module.OnLoading();
                        c.Module.Loaded = true;
                        c.Module.OnLoaded();

                        Host.Log(LoggingEvent.Severity.Trace, Constants._ModuleLoaded
                            , c.ModuleAttributes);
                    }
                }
            }


            foreach (var c in Containers)
            {
                // If the module is a LoadFirst module, loading should have already occured for this module
                // in the loop above so skip it!
                if (c.ModuleAttributes.LoadFirst)
                {
                    continue;
                }

                if (!c.Initialized || (modules != null && !modules.Contains(c.ModuleAttributes.Name)))
                {
                    Host.Log(LoggingEvent.Severity.Trace, string.Format(Constants._ModuleNotLoaded, $"{c.ModuleAttributes.Name}.OnLoading()...")
                        , c.ModuleAttributes);
                    continue;
                }

                // Invoke the OnLoading method on each module in the order that they should be loaded.
                // We set the loaded property to true here so that any dependant module can raise events to
                // its dependencies while loading.
                if (!c.Module.Loaded)
                {
                    if (System.Diagnostics.Debugger.IsAttached && !AssemblyTools.IsSingleFileDeployment())
                    {
                        // Check if the module assembly contains any events. If it does, we log a warning.
                        // While this is not an absolute requirement of NetModules architecture, we do this here
                        // as to try and enforce developers that use NetModules to follow NetModules guidelines
                        // for scalability and dependency reduction. See documentation.
                        if (Host.Events != null
                            && Host.Events.GetEventAssemblyLocations()
                                .Any(e => e.AbsolutePath.Equals(c.Path.AbsolutePath, StringComparison.OrdinalIgnoreCase)))
                        {
                            // Warn developers about NetModules architecture, and the separation of Module/Event libraries.
                            // Left this here instead of moving to Classes/Constants.cs for readability.
                            Host.Log(LoggingEvent.Severity.Warning, "The assembly where this Module is located contains instantiatable Events."
                                , "Instantiatable Events should be located in their own assembly to improve scalability and reduce Module to Module dependencies."
                                , "While this is not an absolute requirement of NetModules architecture, we raise this message to developers that use NetModules to encourage them follow NetModules guidelines, this is the way!"
                                , "See NetModules documentation for more information."
                                , c.ModuleAttributes.Name);
                        }
                    }

                    Host.Log(LoggingEvent.Severity.Trace, Constants._ModuleLoading
                            , c.ModuleAttributes);

                    c.Module.OnLoading();
                    c.Module.Loaded = true;
                    c.Module.OnLoaded();

                    Host.Log(LoggingEvent.Severity.Trace, Constants._ModuleLoaded
                            , c.ModuleAttributes);
                }
            }

            foreach (var c in Containers)
            {
                if (!c.Initialized || (modules != null && !modules.Contains(c.ModuleAttributes.Name)))
                {
                    Host.Log(LoggingEvent.Severity.Trace, string.Format(Constants._ModuleNotLoaded, $"{c.ModuleAttributes.Name}..OnAllModulesLoaded()...")
                        , c.ModuleAttributes);
                    
                    continue;
                }

                // Finally we invoke OnLoaded on each module in the order that they should be loaded. This is decided
                // in the ImportModules method and when the imported modules are added to this collection.
                if (c.Module.Loaded)
                {
                    Host.Log(LoggingEvent.Severity.Trace
                        , Constants._ModuleRaisingAllLoaded 
                        , c.ModuleAttributes);
                    
                    c.Module.OnAllModulesLoaded();
                }
            }
        }


        /// <summary>
        /// Unloads a specific module by its <see cref="ModuleName"/>. See <see cref="UnloadModules(IList{ModuleName})"/> for more details.
        /// </summary>
        /// <param name="module">The <see cref="ModuleName"/> of the module to unload.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="module"/> is the default uninitialized <see cref="ModuleName"/>.</exception>
        public virtual void UnloadModule(ModuleName module)
        {
            if (module == default(ModuleName))
            {
                throw new ArgumentException(nameof(module));
            }

            UnloadModules(new List<ModuleName>() { module });
        }


        /// <summary>
        /// Unloads all modules or a specified subset of loaded modules by passing a list of <see cref="ModuleName"/> values.
        /// Invokes <see cref="IModule.OnUnloading"/> and <see cref="IModule.OnUnloaded"/> on each targeted module,
        /// marks each module as unloaded, and deinitializes its <see cref="IModuleContainer"/> so its collectible
        /// <see cref="AssemblyLoader"/> is unloaded and released for garbage collection without holding disk file locks.
        /// </summary>
        /// <param name="modules">
        /// A list of <see cref="ModuleName"/> values specifying which modules to unload, or <see langword="null"/> to unload all modules.
        /// </param>
        public virtual void UnloadModules(IList<ModuleName> modules = null)
        {
            // Mostly unloading modules is like loading modules but in reverse. See the LoadModules method above...

            foreach (var c in Containers)
            {
                if (modules != null && !modules.Contains(c.ModuleAttributes.Name))
                {
                    continue;
                }

                // Set Loaded to false so that the module will no longer be returned by GetLoadedModules.
                if (c.Module != null && c.Module.Loaded)
                {
                    Host.Log(LoggingEvent.Severity.Trace
                        , Constants._ModuleUnloading
                        , c.ModuleAttributes);
                    
                    c.Module.OnUnloading();
                    c.Module.Loaded = false;
                    c.Module.OnUnloaded();
                    
                    Host.Log(LoggingEvent.Severity.Trace
                        , Constants._ModuleUnloaded
                        , c.ModuleAttributes);
                }
            }

            foreach (var c in Containers)
            {
                if (modules != null && !modules.Contains(c.ModuleAttributes.Name))
                {
                    continue;
                }

                // Deinitialize the loaded module on the ModuleContainer and unload its collectible AssemblyLoadContext.
                if (c.Initialized)
                {
                    Host.Log(LoggingEvent.Severity.Trace
                        , Constants._ModuleDeinitializing
                        , c.ModuleAttributes);

                    c.DeinitializeModule();
                }
            }
        }


        /// <summary>
        /// Unloads and then reloads the specified modules (or all modules when <paramref name="modules"/> is <see langword="null"/>)
        /// by invoking <see cref="UnloadModules(IList{ModuleName})"/> followed by <see cref="LoadModules(IList{ModuleName})"/>.
        /// </summary>
        /// <param name="modules">
        /// A list of <see cref="ModuleName"/> values specifying which modules to reload, or <see langword="null"/> to reload all auto-loaded modules.
        /// </param>
        public virtual void ReloadModules(IList<ModuleName> modules = null)
        {
            UnloadModules(modules);
            LoadModules(modules);
        }


        /// <summary>
        /// Returns a list of loaded <see cref="IEventPreHandler"/> instances registered for the specified <see cref="IEvent"/>.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> about to be handled.</param>
        /// <returns>A list of matching <see cref="IEventPreHandler"/> instances.</returns>
        public virtual IList<IEventPreHandler> GetPreHandlers(IEvent e)
        {
            // We don't want to do any trace logging here if the event type is LoggingEvent as this will
            // cause a LoggingEvent trace loop (StackOverflowException)...
            var isLoggingEvent = e is LoggingEvent;

            if (!isLoggingEvent)
            {
                Host.Log(LoggingEvent.Severity.Trace
                , Constants._EventPreHandlers);
            }

            var type = e.GetType();
            var handler = typeof(IEventPreHandler<>);
            var handlers = e.GetType().GetCustomAttribute<EventHandlerAttribute>();
            var preHandlers = null as IEnumerable<IModuleContainer>;

            if (handlers != null && handlers.ModuleNames != null && handlers.ModuleNames.Length > 0)
            {
                preHandlers = Containers.Where(c =>
                    c.Initialized && c.Module.Loaded
                        && handlers.ModuleNames.Any(n => n.Equals(c.ModuleAttributes.Name)) && c.ModuleType.GetInterfaces().Any(i =>
                            i.IsGenericType && i.GetGenericTypeDefinition() == handler && i.GenericTypeArguments[0].IsAssignableFrom(type)));
            }
            else
            {
                preHandlers = Containers.Where(c =>
                    c.Initialized && c.Module.Loaded && c.ModuleType.GetInterfaces().Any(i =>
                        i.IsGenericType && i.GetGenericTypeDefinition() == handler && i.GenericTypeArguments[0].IsAssignableFrom(type)));
            }

            if (!isLoggingEvent)
            {
                Host.Log(LoggingEvent.Severity.Trace
                    , string.Format(Constants._EventPreHandlersFound, preHandlers.Count()));
            }

            return preHandlers.Select(h => h.Module as IEventPreHandler).ToList();
        }


        /// <summary>
        /// Returns a list of loaded <see cref="IEventPostHandler"/> instances registered for the specified <see cref="IEvent"/>.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> that was handled.</param>
        /// <returns>A list of matching <see cref="IEventPostHandler"/> instances.</returns>
        public virtual IList<IEventPostHandler> GetPostHandlers(IEvent e)
        {
            // We don't want to do any trace logging here if the event type is LoggingEvent as this will
            // cause a LoggingEvent trace loop (StackOverflowException)...
            var isLoggingEvent = e is LoggingEvent;

            if (!isLoggingEvent)
            {
                Host.Log(LoggingEvent.Severity.Trace
                , Constants._EventPostHandlers);
            }

            var type = e.GetType();
            var handler = typeof(IEventPostHandler<>);
            var handlers = e.GetType().GetCustomAttribute<EventHandlerAttribute>();
            var postHandlers = null as IEnumerable<IModuleContainer>;

            if (handlers != null && handlers.ModuleNames != null && handlers.ModuleNames.Length > 0)
            {
                postHandlers = Containers.Where(c =>
                    c.Initialized && c.Module.Loaded
                        && handlers.ModuleNames.Any(n => n.Equals(c.ModuleAttributes.Name)) && c.ModuleType.GetInterfaces().Any(i =>
                            i.IsGenericType && i.GetGenericTypeDefinition() == handler && i.GenericTypeArguments[0].IsAssignableFrom(type)));
            }
            else
            {
                postHandlers = Containers.Where(c =>
                    c.Initialized && c.Module.Loaded && c.ModuleType.GetInterfaces().Any(i =>
                        i.IsGenericType && i.GetGenericTypeDefinition() == handler && i.GenericTypeArguments[0].IsAssignableFrom(type)));
            }

            if (!isLoggingEvent)
            {
                Host.Log(LoggingEvent.Severity.Trace
                    , string.Format(Constants._EventPostHandlersFound, postHandlers.Count()));
            }

            return postHandlers.Select(h => h.Module as IEventPostHandler).ToList();
        }


        /// <summary>
        /// Determines whether any loaded module in this collection can handle the specified <see cref="IEvent"/>.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> to inspect.</param>
        /// <returns><see langword="true"/> if at least one loaded module can handle <paramref name="e"/>; otherwise, <see langword="false"/>.</returns>
        public virtual bool CanHandle(IEvent e)
        {
            return GetLoadedModules(e).Any();
        }


        /// <summary>
        /// Dispatches an <see cref="IEvent"/> through <see cref="OnBeforeHandle(IEvent)"/>, each matching loaded module's
        /// <see cref="IEventHandler.Handle(IEvent)"/> in priority order (stopping once <see cref="IEvent.Handled"/> is <see langword="true"/>),
        /// records handler timing metadata, and invokes <see cref="OnHandled(IEvent)"/>.
        /// Always prefer calling <see cref="ModuleHost.Handle(IEvent)"/> instead of invoking this method directly.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> to dispatch.</param>
        public virtual void Handle(IEvent e)
        {
            DateTime now;
            TimeSpan then;

            OnBeforeHandle(e);

            var meta = new Dictionary<string, string>();
            var handlers = GetLoadedModules(e);

            foreach(var handler in handlers)
            {
                now = DateTime.UtcNow;
                handler.Handle(e);
                then = DateTime.UtcNow.Subtract(now);

                meta.Add(handler.ModuleAttributes.Name, then.ToString());

                if (e.Handled == true)
                {
                    break;
                }
            }

            e.SetMetaValueInternal(Constants._MetaHandlers, meta, false, true);

            OnHandled(e);
        }


        /// <summary>
        /// Invokes all matching <see cref="IEventPreHandler"/> instances for <paramref name="e"/> before event handling begins.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> about to be handled.</param>
        public virtual void OnBeforeHandle(IEvent e)
        {
            var handlers = GetPreHandlers(e);
            foreach (var handler in handlers)
            {
                handler.OnBeforeHandle(e);
            }
        }


        /// <summary>
        /// Invokes all matching <see cref="IEventPostHandler"/> instances for <paramref name="e"/> after event handling completes.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> that was handled.</param>
        public virtual void OnHandled(IEvent e)
        {
            var handlers = GetPostHandlers(e);
            foreach (var handler in handlers)
            {
                handler.OnHandled(e);   
            }
        }



        /// <summary>
        /// Gets the <see cref="IModuleContainer"/> at the specified index.
        /// </summary>
        /// <param name="index">The zero-based index of the container.</param>
        /// <returns>The <see cref="IModuleContainer"/> at <paramref name="index"/>.</returns>
        public new IModuleContainer this[int index]
        {
            // For the sake of simplicity, this method uses the same indexer as our implemented List.
            // This allows us to quickly access modules by their container index.
            get => Containers[index];
        }


        /// <summary>
        /// Gets the <see cref="IModuleContainer"/> matching the specified <see cref="ModuleName"/>, or <see langword="null"/> if not found.
        /// </summary>
        /// <param name="key">The <see cref="ModuleName"/> of the container to retrieve.</param>
        /// <returns>The matching <see cref="IModuleContainer"/>, or <see langword="null"/> if not found.</returns>
        public IModuleContainer this[ModuleName key]
        {
            get => Containers.Where(x => x.ModuleAttributes.Name == key).FirstOrDefault();
        }
    }
}
