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
using NetModules.Interfaces;
using NetModules.Classes;
using NetModules.Events;

namespace NetModules
{
    /// <summary>
    /// A Module is an <see cref="IEventHandler"/> that can be instatiated by an <see cref="IModuleHost"/>.
    /// This class exposes members to the <see cref="ModuleHost"/> that identify both the IModule itself and what <see cref="IEvent"/>
    /// instances it can handle.
    /// </summary>
    [Serializable]
    [Module(Description = "This is an abstract module that can be inherited while creating a new Module Type.")]
    public abstract class Module : IModule
    {
        /// <summary>
        /// The <see cref="IModuleHost"/> is responsible for loading known <see cref="IEvent"/> and known instances inheriting from <see cref="Module"/>.
        /// If you wish to raise an <see cref="IEvent"/> for handling this should be done by invoking <see cref="IEventHandler.Handle(IEvent)"/> on
        /// <see cref="IModuleHost"/>. Although individual <see cref="Module"/> instances can be accessed via <see cref="IModuleHost.Modules"/>, it is
        /// not recommended to invoke <see cref="Module.Handle(IEvent)"/> directly as this will bypass internal processing and the <see cref="IEvent"/>
        /// instance will be processed invisibly. This is called a ghost event.
        /// </summary>
        public virtual IModuleHost Host { get; internal set; }


        /// <summary>
        /// This contains module metadata such as the module's name and public description. This metadata is visible to other modules that are loaded
        /// in the system and can be used for documentation and dependency checks.
        /// </summary>
        public virtual IModuleAttribute ModuleAttributes
        {
            get; internal set;
        }


        Uri path;

        /// <summary>
        /// Returns the system directory from where the module was loaded. This can be useful for loading additional resources
        /// or creating files such as logs and storing other data alongside the module.
        /// </summary>
        public virtual Uri WorkingDirectory
        {
            get
            {
                if (path == null)
                {
                    path = AssemblyTools.GetPathToAssembly(GetType());
                }

                return path;
            }
        }


        /// <summary>
        /// This property is set internally by <see cref="IModuleHost.Modules"/> once the module has been loaded and an instance
        /// of the module has been created. If the module if then unloaded this property will be set back to false. This property
        /// is checked before <see cref="IEventHandler.CanHandle(IEvent)"/> and <see cref="IEventHandler.Handle(IEvent)"/> are
        /// invoked on <see cref="Host"/>. Only loaded modules can handle events.
        /// </summary>
        public virtual bool Loaded
        {
            get; internal set;
        }


        /// <summary>
        /// Checks whether this <see cref="Module"/> instance can handle the specified <see cref="IEvent"/>.
        /// Invoked by <see cref="Host"/> during event dispatch.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> instance to evaluate.</param>
        /// <returns><see langword="true"/> if this module can handle <paramref name="e"/>; otherwise, <see langword="false"/>.</returns>
        public abstract bool CanHandle(IEvent e);


        /// <summary>
        /// Processes an <see cref="IEvent"/> dispatched by <see cref="IModuleHost"/>.
        /// Once <see cref="IEvent.Handled"/> is set to <see langword="true"/>, propagation stops and no further
        /// modules will process the event.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> instance to handle.</param>
        public abstract void Handle(IEvent e);


        /// <summary>
        /// Retrieves a typed configuration setting for this module by raising a <see cref="GetSettingEvent"/> through
        /// <see cref="Host"/>. If no loaded module handles <see cref="GetSettingEvent"/> or the value cannot be converted,
        /// returns <paramref name="default"/> and logs an error via <see cref="Log(LoggingEvent.Severity, object[])"/>.
        /// </summary>
        /// <typeparam name="T">The expected type of the requested setting.</typeparam>
        /// <param name="name">The setting key or identifier.</param>
        /// <param name="default">The fallback value to return if the setting is unavailable or incompatible.</param>
        /// <returns>The resolved setting value, or <paramref name="default"/> if unavailable.</returns>
        public virtual T GetSetting<T>(string name, T @default = default) => GetSetting(name, @default, false);

        /// <summary>
        /// Retrieves a typed configuration setting for this module by raising a <see cref="GetSettingEvent"/> through
        /// <see cref="Host"/>, with an option to suppress error logging if the setting is not handled.
        /// </summary>
        /// <typeparam name="T">The expected type of the requested setting.</typeparam>
        /// <param name="name">The setting key or identifier.</param>
        /// <param name="default">The fallback value to return if the setting is unavailable or incompatible.</param>
        /// <param name="suppressLogMessage">
        /// If <see langword="true"/>, suppresses raising a <see cref="LoggingEvent"/> when the underlying
        /// <see cref="GetSettingEvent"/> is not marked as handled.
        /// </param>
        /// <returns>The resolved setting value, or <paramref name="default"/> if unavailable.</returns>
        public virtual T GetSetting<T>(string name, T @default = default, bool suppressLogMessage = false)
        {
            /*
             * This overridable method acts is a wrapper for creating a GetSettingEvent and invoking IModuleHost.Handle on it. If no module exists to handle the
             * GetSettingEvent or if the return type is unexpected we do some logging using the IModule.Log method, see below...
             */

            var getSettingEvent = new GetSettingEvent();
            getSettingEvent.Input = new GetSettingEventInput
            {
                ModuleName = ModuleAttributes.Name,
                SettingName = name
            };
            Host.Handle(getSettingEvent);

            if (getSettingEvent.Handled)
            {
                var setting = getSettingEvent.Output.Setting;
                
                if (setting != null)
                {
                    // We check that the setting type is correct before returning it.
                    if (setting is T s)
                    {
                        return s;
                    }
                    else if (setting is IConvertible c)
                    {
                        // If not, can the setting be converted??
                        // If the setting can't be the requested type, we log a message suggesting the type format of the setting so that the developer can
                        // request the setting in the correct format and use casting or an alternative conversion method to format the setting as required.
                        // An example here is that if the setting is parsed into a dictionary using JSON, the serializer may have parsed a numeric value
                        // into an incorrect value type. Where a double may be required, the setting may have been parsed into a float. In this case, the
                        // float setting must be requested using this method and then cast to a double after the setting value is retrieved.
                        var type = typeof(T);

                        try
                        {
                            // Quick TryParse for enum types if the setting contains a string representation. We can use @default to check for an enum type
                            // here since @default should always contain a default value in the typeof(T) for the requested setting.
                            if (@default is Enum && setting is string str
                                && Enum.TryParse(type, str, true, out var pEnum))
                            {
                                return (T)pEnum;
                            }

                            return (T)c.ToType(type, System.Globalization.CultureInfo.InvariantCulture);
                        }
                        catch
                        {
                            // This has to be an invalid cast, so raise a LoggingEvent indefinitely...
                            Log(LoggingEvent.Severity.Warning,
                                new InvalidCastException(
                                    string.Format(Constants._SettingTypeMismatch, setting.GetType(), type)),
                                getSettingEvent);

                            return @default;
                        }
                    }
                }

                return @default;
            }

            // The setting or a GetSettingEvent handler may not exist on purpose???
            // If the event is not handled, we raise a LoggingEvent to inform the developer that no module exists to handle the event for the requested setting.
            // This can be suppressed by passing the suppressLogMessage parameter as true, or by a handling module setting a boolean metadata value to true on the
            // GetSettingEvent for the key "suppressLogMessage". This is useful for modules that may not be able to handle the event but do not want to log an error.
            if (!suppressLogMessage || getSettingEvent.GetMeta(Constants._MetaSurpressLogMessage, false))
            {
                Log(LoggingEvent.Severity.Error
                    , string.Format(Constants._SettingNotFound, getSettingEvent.Name)
                    , getSettingEvent);
            }

            return @default;
        }


        /// <summary>
        /// Implemented due to demand. An <see cref="IModule"/> may often require the ability to log debug data, errors, analytics or other information.
        /// This method is implemented in <see cref="Module"/> and acts as a wrapper for raising a <see cref="LoggingEvent"/> to <see cref="IModuleHost"/>
        /// for handling. If a <see cref="Module"/> is not loaded that can handle the <see cref="LoggingEvent"/> then this method will fail silently. This
        /// Functionality can be overridden on a per-module basis.
        /// </summary>
        /// <param name="severity">The severity of logging required. This is passed to the generated LoggingEvent for handling.</param>
        /// <param name="arguments">The arguments to be logged. These are passed to the generated <see cref="IEventInput"/>.</param>
        public virtual void Log(LoggingEvent.Severity severity, params object[] arguments)
        {
            /*
             * This overridable method creates a LoggingEvent, populates its properties and passes it to IModuleHost for handling.
             * If a module does not exist to handle an IEvent of type LoggingEvent logging will fail silently. If we were to attempt
             * logging of a failed LoggingEvent we would create an infinite loop of logging fails... I hear StackOverflowException.
             */

            if (arguments != null && arguments.Length > 0)
            {
                // We insert the raising module name at index 0 of the arguments array, and raise a
                // LoggingEvent  on its behalf so that it can processed by any LoggingEvent event
                // handlers.
                var loggingEvent = new LoggingEvent
                {
                    Input = new LoggingEventInput
                    {
                        Severity = severity,
                        Arguments = arguments.ToList()
                    }
                };

                loggingEvent.Input.Arguments.Insert(0, ModuleAttributes.Name);
                Host.Handle(loggingEvent);
            }
        }
        

        /// <summary>
        /// This method is invoked by <see cref="IModuleHost"/> when the module is loading. Attempting raise an <see cref="IEvent"/> from the constructor
        /// will fail and any <see cref="IEvent"/> shoud be raised here. Raising an <see cref="IEvent"/> here may fail if the required <see cref="Module"/>
        /// is not yet loaded to handle the <see cref="IEvent"/>.
        /// </summary>
        public virtual void OnLoading()
        {
            // Empty method is designed to be overriden if required.
        }


        /// <summary>
        /// This method is invoked by <see cref="IModuleHost"/> when the <see cref="Module"/> is loaded. Any cross-module activity such as raising an
        /// <see cref="IEvent"/> to be handled via <see cref="IModuleHost"/> can proceed successfully here provided an <see cref="IModule"/> is loaded
        /// to handle the <see cref="IEvent"/>.
        /// </summary>
        public virtual void OnLoaded()
        {
            // Empty method is designed to be overriden if required.
        }

        /// <summary>
        /// This method is invoked by <see cref="IModuleHost"/> when all instances of <see cref="Module"/> have been loaded. Any cross-module activity such as raising an
        /// <see cref="IEvent"/> to be handled via <see cref="IModuleHost"/> can proceed successfully here provided an <see cref="IModule"/> is loaded
        /// to handle the <see cref="IEvent"/>.
        /// </summary>
        public virtual void OnAllModulesLoaded()
        {
            // Empty method is designed to be overriden if required.
        }

        /// <summary>
        /// This method is invoked by <see cref="IModuleHost"/> before a <see cref="Module"/> is unloaded. Any per-module finalization and cleanup
        /// should be done here.
        /// </summary>
        public virtual void OnUnloading()
        {
            // Empty method is designed to be overriden if required.
        }


        /// <summary>
        /// This method is invoked by <see cref="IModuleHost"/> when the module is unloaded.
        /// </summary>
        public virtual void OnUnloaded()
        {
            // Empty method is designed to be overriden if required.
        }


        #region Overrides


        /// <summary>
        /// Returns the <see cref="ModuleAttribute.Name"/> of this module.
        /// </summary>
        /// <returns>The module's string name.</returns>
        public override string ToString()
        {
            return ModuleAttributes.Name;
        }


        /// <summary>
        /// Determines whether the specified object is equal to this <see cref="Module"/> by comparing
        /// <see cref="ModuleAttribute.Name"/> when <paramref name="obj"/> is a <see cref="Module"/>.
        /// </summary>
        /// <param name="obj">The object to compare with this module.</param>
        /// <returns><see langword="true"/> if equal; otherwise, <see langword="false"/>.</returns>
        public override bool Equals(object obj)
        {
            if (obj is Module module)
            {
                return module.ModuleAttributes.Name.Equals(ModuleAttributes.Name);
            }

            return base.Equals(obj);
        }


        /// <summary>
        /// Returns the hash code of <see cref="ModuleAttribute.Name"/>.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code.</returns>
        public override int GetHashCode()
        {
            return ModuleAttributes.Name.GetHashCode();
        }


        /// <summary>
        /// Implicitly converts a <see cref="Module"/> to its <see cref="ModuleAttribute.Name"/> string representation.
        /// </summary>
        /// <param name="m">The module instance to convert.</param>
        /// <returns>The string representation of the module's name.</returns>
        public static implicit operator string(Module m)
        {
            return m.ModuleAttributes.Name.ToString();
        }

        #endregion
    }
}
