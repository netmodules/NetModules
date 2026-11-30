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

namespace NetModules.Interfaces
{
    /// <summary>
    /// Defines convenience try-pattern event dispatch methods that process an <see cref="IEvent"/>,
    /// return the processed instance via an <see langword="out"/> parameter, and return <see cref="IEvent.Handled"/>.
    /// </summary>
    /// <typeparam name="T">The <see cref="IModuleHost"/> implementation type.</typeparam>
    public interface IEventTryHandler<T> where T : IModuleHost
    {
        /// <summary>
        /// Dispatches <paramref name="inEvent"/> for handling, outputs the same instance in <paramref name="outEvent"/>,
        /// and returns whether <see cref="IEvent.Handled"/> was set to <see langword="true"/>.
        /// </summary>
        /// <param name="inEvent">The <see cref="IEvent"/> instance to be handled.</param>
        /// <param name="outEvent">The same <see cref="IEvent"/> instance after handling.</param>
        /// <returns><see langword="true"/> if the event was marked as handled; otherwise, <see langword="false"/>.</returns>
        bool TryHandle(IEvent inEvent, out IEvent outEvent);


        /// <summary>
        /// Dispatches a strongly typed event for handling, outputs the same instance in <paramref name="outEvent"/>,
        /// and returns whether <see cref="IEvent.Handled"/> was set to <see langword="true"/>.
        /// </summary>
        /// <typeparam name="E">The concrete event type implementing <see cref="IEvent"/>.</typeparam>
        /// <param name="inEvent">The event instance to be handled.</param>
        /// <param name="outEvent">The same event instance after handling.</param>
        /// <returns><see langword="true"/> if the event was marked as handled; otherwise, <see langword="false"/>.</returns>
        bool TryHandle<E>(E inEvent, out E outEvent) where E : IEvent;
    }
}
