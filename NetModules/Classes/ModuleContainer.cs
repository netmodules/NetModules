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
using NetModules.Interfaces;
using NetModules.Events;

namespace NetModules.Classes
{
    /// <summary>
    /// Wraps a discovered <see cref="NetModules.Module"/> along with its assembly location, collectible
    /// <see cref="AssemblyLoader"/> context, metadata attributes, and lifecycle initialization/deinitialization logic.
    /// </summary>
    [Serializable]
    public class ModuleContainer : IModuleContainer, IModule
    {
        private readonly string _moduleTypeFullName;
        private readonly bool _isHostShared;
        private Exception _initializingException;

        /// <inheritdoc/>
        public IModuleHost Host { get; private set; }

        /// <inheritdoc/>
        public bool Initialized => Module != null;

        /// <inheritdoc/>
        public Uri Path { get; private set; }

        /// <inheritdoc/>
        public AssemblyLoader LoadContext { get; internal set; }

        /// <inheritdoc/>
        public Type ModuleType { get; private set; }

        /// <inheritdoc/>
        public Module Module { get; private set; }

        /// <inheritdoc/>
        public IModuleAttribute ModuleAttributes { get; internal set; }

        /// <inheritdoc/>
        public Uri WorkingDirectory
        {
            get
            {
                if (Module != null)
                {
                    return Module.WorkingDirectory;
                }

                if (Path != null && Path.IsFile)
                {
                    string localPath = Path.LocalPath;
                    if (Directory.Exists(localPath))
                    {
                        return Path;
                    }

                    string dir = System.IO.Path.GetDirectoryName(localPath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        return new Uri(dir.EndsWith(System.IO.Path.DirectorySeparatorChar.ToString())
                            ? dir
                            : dir + System.IO.Path.DirectorySeparatorChar);
                    }
                }

                return new Uri(AssemblyTools.GetSingleFileWorkingDirectory());
            }
        }

        /// <inheritdoc/>
        public bool Loaded => Initialized && Module.Loaded;

        /// <summary>
        /// Initializes a new instance of the <see cref="ModuleContainer"/> class from a discovered <see cref="Type"/>.
        /// </summary>
        /// <param name="path">The file <see cref="Uri"/> pointing to the assembly (or single-file executable) containing the module.</param>
        /// <param name="type">The concrete module <see cref="Type"/>.</param>
        /// <param name="attribute">The module's metadata attributes.</param>
        /// <param name="host">The parent <see cref="IModuleHost"/>.</param>
        public ModuleContainer(Uri path, Type type, IModuleAttribute attribute, IModuleHost host)
        {
            Host = host;
            Path = path;
            ModuleType = type;
            _moduleTypeFullName = type?.FullName;
            ModuleAttributes = attribute;
            _isHostShared = type != null
                && (string.IsNullOrEmpty(type.Assembly.Location)
                    || AssemblyLoader.IsHostSharedAssembly(type.Assembly.GetName().Name));
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ModuleContainer"/> class using the module's full type name
        /// so that no strong <see cref="Type"/> reference pins a collectible <see cref="AssemblyLoader"/> before initialization
        /// or after deinitialization.
        /// </summary>
        /// <param name="path">The file <see cref="Uri"/> pointing to the assembly containing the module.</param>
        /// <param name="moduleTypeFullName">The full type name (<see cref="Type.FullName"/>) of the module.</param>
        /// <param name="attribute">The module's metadata attributes.</param>
        /// <param name="host">The parent <see cref="IModuleHost"/>.</param>
        public ModuleContainer(Uri path, string moduleTypeFullName, IModuleAttribute attribute, IModuleHost host)
        {
            Host = host;
            Path = path;
            _moduleTypeFullName = moduleTypeFullName;
            ModuleAttributes = attribute;
            _isHostShared = false;
        }

        /// <inheritdoc/>
        public void InitializeModule()
        {
            try
            {
                _initializingException = null;

                Module module;
                Type resolvedType;

                // When the module assembly is bundled inside a single-file executable (Assembly.Location is empty)
                // or already shared in AssemblyLoadContext.Default, instantiate directly via its loaded AssemblyName
                // rather than attempting to open a single-file native apphost .exe with AssemblyName.GetAssemblyName.
                if (_isHostShared && ModuleType != null)
                {
                    if (LoadContext == null || LoadContext.IsUnloaded)
                    {
                        LoadContext = new AssemblyLoader(ModuleType.Assembly.GetName(), keepAlive: true);
                        LoadContext.Load();
                    }

                    resolvedType = ModuleType;
                    module = Activator.CreateInstance(resolvedType) as Module;
                }
                else
                {
                    if (LoadContext == null || LoadContext.IsUnloaded)
                    {
                        LoadContext = new AssemblyLoader(Path, keepAlive: _isHostShared);
                    }

                    LoadContext.Load();

                    string typeName = _moduleTypeFullName ?? ModuleType?.FullName;
                    module = TypeManager.InstantiateModule(typeName, LoadContext, out resolvedType);
                }

                if (module == null || resolvedType == null)
                {
                    throw new TypeLoadException($"Unable to locate or instantiate module type '{_moduleTypeFullName ?? ModuleType?.FullName}' from '{Path}'.");
                }

                ModuleType = resolvedType;

                // Refresh ModuleAttribute metadata from the freshly loaded assembly (e.g., updated Version after live update).
                var freshAttribute = resolvedType.GetCustomAttribute<ModuleAttribute>();
                if (freshAttribute != null)
                {
                    freshAttribute.Name = string.Format("{0}.{1}", resolvedType.Namespace, resolvedType.Name);
                    freshAttribute.Version = resolvedType.GetAssemblyInfo().Version;
                    ModuleAttributes = freshAttribute;
                }

                module.ModuleAttributes = ModuleAttributes;
                module.Host = Host;
                Module = module;
            }
            catch (Exception ex)
            {
                _initializingException = ex;
                Host?.Log(LoggingEvent.Severity.Error
                    , "An error occurred while attempting to initialize a module."
                    , Path
                    , _moduleTypeFullName ?? ModuleType?.FullName
                    , ex);
            }
        }

        /// <inheritdoc/>
        public void DeinitializeModule()
        {
            Module = null;

            if (!_isHostShared)
            {
                // Release the Type reference so the collectible AssemblyLoadContext can be fully garbage collected.
                ModuleType = null;
            }

            if (LoadContext != null)
            {
                var contextToUnload = LoadContext;
                LoadContext = null;

                if (contextToUnload.IsCollectible)
                {
                    contextToUnload.Unload();
                }
            }
        }

        /// <inheritdoc/>
        public T GetSetting<T>(string name, T @default = default)
        {
            return Module.GetSetting<T>(name, @default);
        }

        /// <inheritdoc/>
        public void Log(LoggingEvent.Severity severity, params object[] args)
        {
            Module.Log(severity, args);
        }

        /// <inheritdoc/>
        public void OnLoading()
        {
            Module.OnLoading();
        }

        /// <inheritdoc/>
        public void OnLoaded()
        {
            Module.OnLoaded();
        }

        /// <inheritdoc/>
        public void OnAllModulesLoaded()
        {
            Module.OnAllModulesLoaded();
        }

        /// <inheritdoc/>
        public void OnUnloading()
        {
            Module.OnUnloading();
        }

        /// <inheritdoc/>
        public void OnUnloaded()
        {
            Module.OnUnloaded();
        }

        /// <inheritdoc/>
        public bool CanHandle(IEvent e)
        {
            return Module.CanHandle(e);
        }

        /// <inheritdoc/>
        public void Handle(IEvent e)
        {
            Module.Handle(e);
        }

        /// <inheritdoc/>
        public override bool Equals(object obj)
        {
            if (obj is ModuleContainer container)
            {
                return container.ModuleAttributes.Name.Equals(ModuleAttributes.Name);
            }

            return base.Equals(obj);
        }

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            return ModuleAttributes.Name.GetHashCode();
        }

        /// <inheritdoc/>
        public override string ToString()
        {
            if (Module != null)
            {
                return Module.ModuleAttributes.Name;
            }

            if (_initializingException != null)
            {
                return _initializingException.ToString();
            }

            return base.ToString();
        }
    }
}
