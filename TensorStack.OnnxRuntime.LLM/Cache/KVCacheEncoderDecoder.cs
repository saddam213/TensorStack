// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using Microsoft.ML.OnnxRuntime;
using System.Threading;
using Metadata = TensorStack.OnnxRuntime.ModelMetadata;

namespace TensorStack.OnnxRuntime.LLM.Cache
{
    public sealed class KVCacheEncoderDecoder : IKVCache
    {
        private readonly Metadata _metadata;
        private readonly int _numHeads;
        private readonly int _numLayers;
        private readonly int _hiddenSize;
        private readonly int _headDimension;
        private OrtValue[] _values;
        private SharedValues _encoderValues;


        /// <summary>
        /// Initializes a new instance of the <see cref="KVCacheEncoderDecoder"/> class.
        /// </summary>
        /// <param name="metadata">The decoder metadata.</param>
        /// <param name="numHeads">The number of attention heads.</param>
        /// <param name="numLayers">The number of decoder layers.</param>
        /// <param name="hiddenSize">The hidden size.</param>
        public KVCacheEncoderDecoder(Metadata metadata, int numHeads, int numLayers, int hiddenSize)
        {
            _metadata = metadata;
            _numHeads = numHeads;
            _numLayers = numLayers;
            _hiddenSize = hiddenSize;
            _headDimension = _hiddenSize / _numHeads;
        }


        /// <summary>
        /// Initializes a new instance of the <see cref="KVCacheEncoderDecoder"/> class.
        /// </summary>
        /// <param name="metadata">The decoder metadata.</param>
        /// <param name="numHeads">The number of attention heads.</param>
        /// <param name="numLayers">The number of decoder layers.</param>
        /// <param name="hiddenSize">The hidden size.</param>
        /// <param name="values">The cache values.</param>
        /// <param name="encoderValues">The shared encoder values.</param>
        private KVCacheEncoderDecoder(Metadata metadata, int numHeads, int numLayers, int hiddenSize, OrtValue[] values, SharedValues encoderValues)
            : this(metadata, numHeads, numLayers, hiddenSize)
        {
            _values = values;
            _encoderValues = encoderValues;
        }


        /// <summary>
        /// Gets a value indicating whether this instance is initialized.
        /// </summary>
        public bool IsInitialized => _values is not null;

        /// <summary>
        /// Gets the cache values.
        /// </summary>
        public OrtValue[] Values => _values;


        /// <summary>
        /// Initializes the cache with placeholder values, the decoder ignores them on its first (no cache branch) run.
        /// </summary>
        /// <param name="initialSize">The initial sequence size.</param>
        public void Initialize(int initialSize)
        {
            _values = new OrtValue[_numLayers * 4];
            var allocator = _metadata.Allocator;
            var elementType = _metadata.OutputElementType;
            var dimensions = new[] { 1L, _numHeads, initialSize, _headDimension };
            for (var i = 0; i < _values.Length; ++i)
                _values[i] = OrtValue.CreateAllocatedTensorValue(allocator, elementType, dimensions);
        }


        /// <summary>
        /// Updates the cache with the specified present values, the cache takes ownership of every value passed.
        /// </summary>
        /// <param name="currentValues">The current key values.</param>
        /// <param name="useBranchCache">if set to <c>true</c> the decoder ran with the cache branch.</param>
        public void Update(OrtValue[] currentValues, bool useBranchCache)
        {
            for (int i = 0; i < currentValues.Length; i += 4)
            {
                // Decoder Key/Val
                _values[i].Dispose();
                _values[i] = currentValues[i];
                _values[i + 1].Dispose();
                _values[i + 1] = currentValues[i + 1];

                if (useBranchCache)
                {
                    // Encoder Key/Val do not change after the first run, the cache branch outputs are unused
                    currentValues[i + 2].Dispose();
                    currentValues[i + 3].Dispose();
                    continue;
                }

                // Encoder Key/Val, replace the placeholders (shared values are released below instead)
                if (_encoderValues is null)
                {
                    _values[i + 2].Dispose();
                    _values[i + 3].Dispose();
                }
                _values[i + 2] = currentValues[i + 2];
                _values[i + 3] = currentValues[i + 3];
            }

            if (!useBranchCache)
            {
                _encoderValues?.Release();
                _encoderValues = new SharedValues(_values);
            }
        }


        /// <summary>
        /// Clones this instance, the decoder values are copied and the encoder values are shared.
        /// </summary>
        /// <returns>The cloned cache.</returns>
        public IKVCache Clone()
        {
            var cacheValues = new OrtValue[_values.Length];
            for (int i = 0; i < _values.Length; i += 4)
            {
                cacheValues[i] = _values[i].Clone(_metadata.Allocator);
                cacheValues[i + 1] = _values[i + 1].Clone(_metadata.Allocator);
                if (_encoderValues is null)
                {
                    cacheValues[i + 2] = _values[i + 2].Clone(_metadata.Allocator);
                    cacheValues[i + 3] = _values[i + 3].Clone(_metadata.Allocator);
                    continue;
                }

                cacheValues[i + 2] = _values[i + 2];
                cacheValues[i + 3] = _values[i + 3];
            }

            _encoderValues?.AddReference();
            return new KVCacheEncoderDecoder(_metadata, _numHeads, _numLayers, _hiddenSize, cacheValues, _encoderValues);
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            if (_values == null)
                return;

            for (int i = 0; i < _values.Length; i++)
            {
                var isEncoderValue = i % 4 >= 2;
                if (isEncoderValue && _encoderValues is not null)
                    continue;

                _values[i]?.Dispose();
            }

            _encoderValues?.Release();
            _encoderValues = null;
            _values = null;
        }


        /// <summary>
        /// Encoder key/values shared between cache clones, disposed when the last clone releases them.
        /// </summary>
        private sealed class SharedValues
        {
            private readonly OrtValue[] _values;
            private int _references = 1;

            /// <summary>
            /// Initializes a new instance of the <see cref="SharedValues"/> class.
            /// </summary>
            /// <param name="cacheValues">The cache values, the encoder entries are taken.</param>
            public SharedValues(OrtValue[] cacheValues)
            {
                _values = new OrtValue[cacheValues.Length / 2];
                for (int i = 0, j = 0; i < cacheValues.Length; i += 4)
                {
                    _values[j++] = cacheValues[i + 2];
                    _values[j++] = cacheValues[i + 3];
                }
            }


            /// <summary>
            /// Adds a reference.
            /// </summary>
            public void AddReference()
            {
                Interlocked.Increment(ref _references);
            }


            /// <summary>
            /// Releases a reference, disposing the values with the last one.
            /// </summary>
            public void Release()
            {
                if (Interlocked.Decrement(ref _references) != 0)
                    return;

                foreach (var value in _values)
                    value?.Dispose();
            }
        }
    }
}
