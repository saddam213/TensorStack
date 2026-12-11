// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace TensorStack.Common
{
    public static class Extensions
    {
        private static readonly float[] _normalizedBytes = CreateNormalizedBytes();

        /// <summary>
        /// Converts to long.
        /// </summary>
        /// <param name="array">The array.</param>
        /// <returns></returns>
        public static long[] ToLong(this ReadOnlySpan<int> array)
        {
            return Array.ConvertAll(array.ToArray(), Convert.ToInt64);
        }


        /// <summary>
        /// Converts the string representation of a number to an integer.
        /// </summary>
        /// <param name="array">The array.</param>
        /// <returns></returns>
        public static int[] ToInt(this long[] array)
        {
            return Array.ConvertAll(array, Convert.ToInt32);
        }


        /// <summary>
        /// Converts to intsafe.
        /// </summary>
        /// <param name="array">The array.</param>
        /// <returns></returns>
        /// <exception cref="OverflowException">$"Value {value} at index {i} is outside the range of an int.</exception>
        public static int[] ToIntSafe(this long[] array)
        {
            var result = GC.AllocateUninitializedArray<int>(array.Length);
            for (int i = 0; i < array.Length; i++)
            {
                long value = array[i];

                if (value < int.MinValue || value > int.MaxValue)
                    value = 0;

                result[i] = (int)value;
            }

            return result;
        }


        /// <summary>
        /// Converts to long.
        /// </summary>
        /// <param name="array">The array.</param>
        /// <returns></returns>
        public static long[] ToLong(this int[] array)
        {
            return Array.ConvertAll(array, Convert.ToInt64);
        }


        /// <summary>
        /// Determines whether the the source sequence is null or empty
        /// </summary>
        /// <typeparam name="TSource">Type of elements in <paramref name="source" /> sequence.</typeparam>
        /// <param name="source">The source sequence.</param>
        /// <returns>
        ///   <c>true</c> if the source sequence is null or empty; otherwise, <c>false</c>.
        /// </returns>
        public static bool IsNullOrEmpty<TSource>(this IEnumerable<TSource> source)
        {
            return source == null || !source.Any();
        }


        /// <summary>
        /// Get the item at the specifed index.
        /// </summary>
        /// <typeparam name="T"></typeparam>
        /// <param name="list">The list.</param>
        /// <param name="item">The item.</param>
        /// <returns>System.Int32.</returns>
        public static int IndexOf<T>(this IReadOnlyList<T> list, T item) where T : IEquatable<T>
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Equals(item))
                    return i;
            }
            return -1;
        }


        public static int IndexOf<T>(this IReadOnlyList<T> list, Func<T, bool> itemSelector) where T : IEquatable<T>
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (itemSelector(list[i]))
                    return i;
            }
            return -1;
        }


        public static T[] PadOrTruncate<T>(this T[] inputs, T padValue, int requiredLength)
        {
            var result = new T[requiredLength];
            var countToCopy = Math.Min(inputs.Length, requiredLength);
            Array.Copy(inputs, result, countToCopy);
            if (inputs.Length < requiredLength)
            {
                for (int i = inputs.Length; i < requiredLength; i++)
                    result[i] = padValue;
            }
            return result;
        }


        public static T[] PadOrTruncate<T>(this ReadOnlySpan<T> inputs, T padValue, int requiredLength)
        {
            return PadOrTruncate(inputs.ToArray(), padValue, requiredLength);
        }


        public static T[] Pad<T>(this T[] inputs, T padValue, int requiredLength)
        {
            int count = inputs.Length;
            if (requiredLength <= count)
                return inputs;

            var result = new T[requiredLength];
            Array.Copy(inputs, result, count);
            for (int i = count; i < requiredLength; i++)
                result[i] = padValue;

            return result;
        }

        public static T[] Pad<T>(this ReadOnlySpan<T> inputs, T padValue, int requiredLength)
        {
            return Pad(inputs.ToArray(), padValue, requiredLength);
        }


        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ZeroIfNan(this float value)
        {
            return float.IsNaN(value) ? 0f : value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ZeroIfInfinity(this float value)
        {
            return float.IsInfinity(value) ? 0f : value;
        }


        public static bool CanBeCanceled(this CancellationTokenSource cancellationTokenSource)
        {
            if (cancellationTokenSource is null)
                return false;

            try
            {
                return cancellationTokenSource.Token.CanBeCanceled;
            }
            catch (ObjectDisposedException) { }
            return false;
        }


        public static void SafeCancel(this CancellationTokenSource cancellationTokenSource)
        {
            if (cancellationTokenSource.CanBeCanceled())
                cancellationTokenSource.Cancel();
        }


        public static async Task SafeCancelAsync(this CancellationTokenSource cancellationTokenSource)
        {
            if (cancellationTokenSource.CanBeCanceled())
                await cancellationTokenSource.CancelAsync();
        }


        /// <summary>
        /// Normalizes to float.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>System.Single.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float NormalizeToFloat(this byte value)
        {
            return _normalizedBytes[value];
        }


        /// <summary>
        /// Creates the normalized float value of every byte.
        /// </summary>
        /// <returns>System.Single[].</returns>
        private static float[] CreateNormalizedBytes()
        {
            var values = new float[256];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = (i / 255.0f) * 2.0f - 1.0f;
            }
            return values;
        }


        /// <summary>
        /// Denormalizes to byte.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>System.Byte.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte DenormalizeToByte(this float value)
        {
            return (byte)Math.Round(Math.Clamp((value * 0.5 + 0.5) * 255.0, 0.0, 255.0));
        }
    }
}
