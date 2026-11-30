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

using System.Threading;
using System.Threading.Tasks;

namespace NetModules.Interfaces
{
    /// <summary>
    /// Defines asynchronous event checking and dispatch operations for an <see cref="IModuleHost"/>.
    /// </summary>
    /// <typeparam name="T">The <see cref="IModuleHost"/> implementation type.</typeparam>
    public interface IEventHandlerAsync<T> where T : IModuleHost
    {
        /// <summary>
        /// Asynchronously determines whether any loaded handler can process the specified <see cref="IEvent"/>.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> to inspect for handling.</param>
        /// <returns>A task resolving to <see langword="true"/> if the event can be handled; otherwise, <see langword="false"/>.</returns>
        Task<bool> CanHandleAsync(IEvent e);


        /// <summary>
        /// Asynchronously dispatches an <see cref="IEvent"/> for processing. If <paramref name="e"/> implements
        /// <see cref="ICancellable"/>, <paramref name="cancellationToken"/> is propagated to it.
        /// </summary>
        /// <param name="e">The <see cref="IEvent"/> to be handled.</param>
        /// <param name="cancellationToken">A <see cref="CancellationToken"/> used to request cancellation.</param>
        /// <returns>A task returning the processed <see cref="IEvent"/> instance.</returns>
        Task<IEvent> HandleAsync(IEvent e, CancellationToken cancellationToken);
    }
}
