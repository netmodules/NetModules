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

using System.Collections.Generic;

namespace NetModules.Interfaces
{
    /// <summary>
    /// Defines a strongly typed event with dedicated <typeparamref name="I"/> input and <typeparamref name="O"/> output payloads
    /// that can be dispatched by an <see cref="IModuleHost"/> and processed by an <see cref="IEventHandler"/>.
    /// </summary>
    /// <typeparam name="I">The event input payload type implementing <see cref="IEventInput"/>.</typeparam>
    /// <typeparam name="O">The event output payload type implementing <see cref="IEventOutput"/>.</typeparam>
    public interface IEvent<I, O> : IEvent
        where I : IEventInput
        where O : IEventOutput
    {
        /// <summary>
        /// The Input property must inherit <see cref="IEventInput"/> and acts as a placeholder for any properties, fields or other data
        /// that can be passed to an <see cref="IEventHandler"/> as arguments.
        /// </summary>
        I Input { get; set; }


        /// <summary>
        /// The Output object inherits from <see cref="IEventOutput"/> and is used for returning any properties, fields or other data while
        /// an <see cref="IEvent"/> is being handled by an <see cref="IEventHandler"/>.
        /// </summary>
        O Output { get; set; }
    }


    /// <summary>
    /// An object that implements <see cref="IEvent"/> can be handled by an instance that implements <see cref="IEventHandler"/>.
    /// </summary>
    public interface IEvent
    {
        /// <summary>
        /// Each <see cref="IEvent"/> that is loaded into <see cref="ModuleHost"/> should have a unique <see cref="EventName"/> that can be used
        /// to identify the event type where the concrete type of the <see cref="IEvent"/> object is unknown.
        /// </summary>
        EventName Name { get; }

        /// <summary>
        /// The Meta dictionary can be used to hold and transfer any generic or event specific data between modules and return generic information
        /// to the requester.
        /// </summary>
        Dictionary<string, object> Meta { get; set; }

        /// <summary>
        /// This property should return true only if the <see cref="IEvent"/> was completed. This must be set by the <see cref="IModule"/> that is
        /// handling the <see cref="IEvent"/>
        /// </summary>
        bool Handled { get; set; }


        /// <summary>
        /// Returns the event's <see cref="IEventInput"/> payload without requiring knowledge of the event's generic type arguments.
        /// </summary>
        /// <returns>The <see cref="IEventInput"/> payload associated with this event.</returns>
        IEventInput GetEventInput();


        /// <summary>
        /// Returns the event's <see cref="IEventOutput"/> payload without requiring knowledge of the event's generic type arguments.
        /// </summary>
        /// <returns>The <see cref="IEventOutput"/> payload associated with this event.</returns>
        IEventOutput GetEventOutput();


        /// <summary>
        /// Sets the event's <see cref="IEventOutput"/> payload without requiring knowledge of the event's generic type arguments.
        /// </summary>
        /// <param name="output">The <see cref="IEventOutput"/> instance to assign if compatible with the event's output type.</param>
        void SetEventOutput(IEventOutput output);
    }
}
