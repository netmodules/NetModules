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
using System.Threading;
using NetModules.Interfaces;

namespace NetModules
{
    /// <summary>
    /// Base abstract cancellable event class built into the NetModules core library. Extends <see cref="Event{I, O}"/>
    /// with <see cref="ICancellable"/> support so a <see cref="System.Threading.CancellationToken"/> can be monitored
    /// cooperatively by event handlers.
    /// </summary>
    /// <typeparam name="I">The event input payload type implementing <see cref="IEventInput"/>.</typeparam>
    /// <typeparam name="O">The event output payload type implementing <see cref="IEventOutput"/>.</typeparam>
    [Serializable]
    public abstract class CancellableEvent<I, O> : Event<I, O>, ICancellable where I : IEventInput where O : IEventOutput
    {
        /// <inheritdoc/>
        public CancellationToken CancellationToken { get; private set; }

        /// <inheritdoc/>
        public void SetCancelToken(CancellationToken cancellationToken)
        {
            CancellationToken = cancellationToken;
        }
    }
}
