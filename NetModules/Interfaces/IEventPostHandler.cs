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
    /// Allows a module to inspect an <see cref="IEvent"/> of type <typeparamref name="T"/> after it has been processed.
    /// Avoid mutating event properties here as post-handlers may execute concurrently.
    /// </summary>
    /// <typeparam name="T">The <see cref="IEvent"/> type (or base type/interface) to monitor after handling.</typeparam>
    public interface IEventPostHandler<T> : IEventPostHandler
        where T : IEvent
    {
    }

    /// <summary>
    /// Non-generic base interface for event post-handlers. Always implement the generic <see cref="IEventPostHandler{T}"/>
    /// interface so <see cref="IModuleHost"/> knows which event types to route to <see cref="OnHandled(IEvent)"/>.
    /// </summary>
    public interface IEventPostHandler
    {
        /// <summary>
        /// Invoked by <see cref="IModuleHost"/> after an <see cref="IEvent"/> has finished being processed by handlers.
        /// </summary>
        /// <param name="e">The processed <see cref="IEvent"/> instance.</param>
        void OnHandled(IEvent e);
    }
}
