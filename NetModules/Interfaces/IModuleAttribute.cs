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

namespace NetModules.Interfaces
{
    /// <summary>
    /// Contains the properties that are attributed to an <see cref="IModule"/> instance.
    /// </summary>
    public interface IModuleAttribute
    {
        /// <summary>
        /// The Name of this IModule is used to identify it and should be unique across all instances of IModule.
        /// </summary>
        ModuleName Name { get; }


        /// <summary>
        /// Can be used to check for compatibility by other instances implementing <see cref="IModule"/> in case of a specific version dependency.
        /// </summary>
        Version Version { get; }


        /// <summary>
        /// The Description property allows you to briefly explain what this instance of <see cref="IModule"/> is used for.
        /// </summary>
        string Description { get; }

        /// <summary>
        /// AdditionalInformation can be used to provide any further information and instructions for usage.
        /// </summary>
        string[] AdditionalInformation { get; }

        /// <summary>
        /// Dependencies can contain a list of <see cref="ModuleName"/> values in string format. These modules should
        /// be available and loaded for the current <see cref="IModule"/> to successfully handle its own events.
        /// </summary>
        string[] Dependencies { get; }


        /// <summary>
        /// Allows the <see cref="IModule"/> to specify the priority in which it handles events. Lower values run first.
        /// </summary>
        short HandlePriority { get; }


        /// <summary>
        /// Informs <see cref="ModuleHost"/> and <see cref="IModuleCollection"/> whether to load this module automatically
        /// when no explicit module list is supplied. Set to <see langword="false"/> to require manual loading.
        /// </summary>
        bool AutoLoad { get; }


        /// <summary>
        /// Allows the <see cref="IModule"/> to specify the priority order in which it should be loaded. Lower values load first.
        /// </summary>
        short LoadPriority { get; }


        /// <summary>
        /// Instructs <see cref="ModuleHost"/> to fully load this <see cref="IModule"/> (invoking both
        /// <see cref="IModule.OnLoading"/> and <see cref="IModule.OnLoaded"/>) before loading secondary modules.
        /// </summary>
        bool LoadFirst { get; }
    }
}
