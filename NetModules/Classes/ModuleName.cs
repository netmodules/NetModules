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

using NetModules.Classes;
using System;

namespace NetModules
{
    /// <summary>
    /// Represents a strongly typed, immutable string wrapper identifying a unique <see cref="Interfaces.IModule"/> name.
    /// </summary>
    [Serializable]
    public struct ModuleName
    {
        /// <summary>
        /// Holds the underlying string value of the module name.
        /// </summary>
        readonly string Value;

        /// <summary>
        /// Initializes a new <see cref="ModuleName"/> with the specified non-empty string value.
        /// </summary>
        /// <param name="value">The non-empty string value for this <see cref="ModuleName"/>.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="value"/> is null, empty, or whitespace.</exception>
        public ModuleName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentNullException(Constants._NameValueEmpty);
            }

            Value = value;
        }

        #region Override equality methods

        /// <summary>
        /// Determines whether the specified object is equal to this <see cref="ModuleName"/>.
        /// </summary>
        /// <param name="obj">The object to compare with this instance.</param>
        /// <returns><see langword="true"/> if <paramref name="obj"/> is a <see cref="ModuleName"/> with the same value; otherwise, <see langword="false"/>.</returns>
        public override bool Equals(object obj)
        {
            if (obj is ModuleName name)
            {
                return string.Equals(Value, name.Value, StringComparison.Ordinal);
            }

            return base.Equals(obj);
        }

        /// <summary>
        /// Returns a hash code for this <see cref="ModuleName"/>.
        /// </summary>
        /// <returns>A 32-bit signed integer hash code.</returns>
        public override int GetHashCode()
        {
            return Value != null ? Value.GetHashCode() : 0;
        }

        #endregion

        /// <summary>
        /// Returns the underlying string representation of this <see cref="ModuleName"/>.
        /// </summary>
        /// <returns>The underlying module name string.</returns>
        public override string ToString()
        {
            return Value;
        }

        /// <summary>
        /// Creates a new <see cref="ModuleName"/> from the specified string value.
        /// </summary>
        /// <param name="value">The non-empty module name string.</param>
        /// <returns>A new <see cref="ModuleName"/> wrapping <paramref name="value"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="value"/> is null, empty, or whitespace.</exception>
        public static ModuleName FromString(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentNullException(Constants._NameValueEmpty);
            }

            return new ModuleName(value);
        }

        #region Override operators

        /// <summary>
        /// Implicitly converts a <see cref="ModuleName"/> into its underlying <see cref="string"/> value.
        /// </summary>
        /// <param name="s">The <see cref="ModuleName"/> to convert.</param>
        /// <returns>The underlying string value.</returns>
        public static implicit operator string(ModuleName s)
        {
            return s.Value;
        }

        /// <summary>
        /// Implicitly converts a <see cref="string"/> into a <see cref="ModuleName"/>.
        /// </summary>
        /// <param name="s">The string value to convert.</param>
        /// <returns>A <see cref="ModuleName"/> initialized with <paramref name="s"/>.</returns>
        public static implicit operator ModuleName(string s)
        {
            return new ModuleName(s);
        }

        /// <summary>
        /// Determines whether two <see cref="ModuleName"/> instances have the same value.
        /// </summary>
        /// <param name="x">The first <see cref="ModuleName"/> to compare.</param>
        /// <param name="y">The second <see cref="ModuleName"/> to compare.</param>
        /// <returns><see langword="true"/> if both instances are equal; otherwise, <see langword="false"/>.</returns>
        public static bool operator ==(ModuleName x, ModuleName y)
        {
            return x.Value == y.Value;
        }

        /// <summary>
        /// Determines whether two <see cref="ModuleName"/> instances have different values.
        /// </summary>
        /// <param name="x">The first <see cref="ModuleName"/> to compare.</param>
        /// <param name="y">The second <see cref="ModuleName"/> to compare.</param>
        /// <returns><see langword="true"/> if the instances are not equal; otherwise, <see langword="false"/>.</returns>
        public static bool operator !=(ModuleName x, ModuleName y)
        {
            return x.Value != y.Value;
        }

        /// <summary>
        /// Determines whether a <see cref="ModuleName"/> equals a <see cref="string"/>.
        /// </summary>
        /// <param name="x">The <see cref="ModuleName"/> to compare.</param>
        /// <param name="y">The <see cref="string"/> to compare.</param>
        /// <returns><see langword="true"/> if the values are equal; otherwise, <see langword="false"/>.</returns>
        public static bool operator ==(ModuleName x, string y)
        {
            return x.Value == y;
        }

        /// <summary>
        /// Determines whether a <see cref="ModuleName"/> differs from a <see cref="string"/>.
        /// </summary>
        /// <param name="x">The <see cref="ModuleName"/> to compare.</param>
        /// <param name="y">The <see cref="string"/> to compare.</param>
        /// <returns><see langword="true"/> if the values are not equal; otherwise, <see langword="false"/>.</returns>
        public static bool operator !=(ModuleName x, string y)
        {
            return x.Value != y;
        }

        /// <summary>
        /// Determines whether a <see cref="string"/> equals a <see cref="ModuleName"/>.
        /// </summary>
        /// <param name="x">The <see cref="string"/> to compare.</param>
        /// <param name="y">The <see cref="ModuleName"/> to compare.</param>
        /// <returns><see langword="true"/> if the values are equal; otherwise, <see langword="false"/>.</returns>
        public static bool operator ==(string x, ModuleName y)
        {
            return x == y.Value;
        }

        /// <summary>
        /// Determines whether a <see cref="string"/> differs from a <see cref="ModuleName"/>.
        /// </summary>
        /// <param name="x">The <see cref="string"/> to compare.</param>
        /// <param name="y">The <see cref="ModuleName"/> to compare.</param>
        /// <returns><see langword="true"/> if the values are not equal; otherwise, <see langword="false"/>.</returns>
        public static bool operator !=(string x, ModuleName y)
        {
            return x != y.Value;
        }

        #endregion
    }
}
