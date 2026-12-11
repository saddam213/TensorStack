// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;

namespace TensorStack.Common.Tensor
{
    /// <summary>
    /// TensorSpan for short lifespan operations, a view over a span of data and its dimensions
    /// </summary>
    /// <typeparam name="T"></typeparam>
    public readonly ref struct TensorSpan<T>
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="TensorSpan{T}"/> struct.
        /// </summary>
        /// <param name="dataSpan">The data span.</param>
        /// <param name="dimensions">The dimensions.</param>
        public TensorSpan(Span<T> dataSpan, ReadOnlySpan<int> dimensions)
        {
            Span = dataSpan;
            Dimensions = dimensions;
        }

        public TensorSpan(ReadOnlySpan<int> dimensions)
            : this(new T[dimensions.GetProduct()], dimensions) { }


        /// <summary>
        /// Gets element type.
        /// </summary>
        public Type Type => typeof(T);

        /// <summary>
        /// Gets the data span.
        /// </summary>
        public Span<T> Span { get; }

        /// <summary>
        /// Gets the length.
        /// </summary>
        public long Length => Span.Length;

        /// <summary>
        /// Gets the strides, computed from the dimensions on each call.
        /// </summary>
        public ReadOnlySpan<int> Strides => Dimensions.GetStrides();

        /// <summary>
        /// Gets the dimensions.
        /// </summary>
        public ReadOnlySpan<int> Dimensions { get; }


        /// <summary>
        /// Gets or sets the <see cref="T"/> with the specified indices.
        /// </summary>
        /// <param name="indices">The indices.</param>
        /// <returns>T.</returns>
        public T this[params ReadOnlySpan<int> indices]
        {
            get { return Span[GetIndex(indices)]; }
            set { Span[GetIndex(indices)] = value; }
        }


        /// <summary>
        /// Gets the value with the specified index.
        /// </summary>
        /// <param name="index">The index.</param>
        /// <returns>T.</returns>
        public T GetValue(int index)
        {
            return Span[index];
        }


        /// <summary>
        /// Sets the value with the specified index.
        /// </summary>
        /// <param name="index">The index.</param>
        /// <param name="value">The value.</param>
        public void SetValue(int index, T value)
        {
            Span[index] = value;
        }


        /// <summary>
        /// Gets the data index of the specified indices.
        /// </summary>
        /// <param name="indices">The indices.</param>
        private int GetIndex(ReadOnlySpan<int> indices)
        {
            var index = 0;
            var dimensions = Dimensions;
            if (indices.Length == dimensions.Length)
            {
                for (int i = 0; i < indices.Length; i++)
                {
                    index = index * dimensions[i] + indices[i];
                }
                return index;
            }

            var stride = 1;
            for (int i = dimensions.Length - 1; i >= indices.Length; i--)
            {
                stride *= dimensions[i];
            }

            for (int i = indices.Length - 1; i >= 0; i--)
            {
                index += stride * indices[i];
                stride *= dimensions[i];
            }
            return index;
        }

    }
}
