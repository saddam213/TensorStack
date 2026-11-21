// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using Microsoft.ML.OnnxRuntime;
using Metadata = TensorStack.OnnxRuntime.ModelMetadata;

namespace TensorStack.OnnxRuntime.LLM.Cache
{
    public sealed class KVCacheDecoder : IKVCache
    {
        private readonly Metadata _metadata;
        private readonly int _numLayers;
        private readonly int _numKVHeads;
        private readonly int _headDimension;
        private OrtValue[] _values;


        /// <summary>
        /// Initializes a new instance of the <see cref="KVCacheDecoder"/> class.
        /// </summary>
        /// <param name="metadata">The decoder metadata.</param>
        /// <param name="numLayers">The number of layers.</param>
        /// <param name="numKVHeads">The number of key/value heads.</param>
        /// <param name="headDimension">The attention head dimension.</param>
        public KVCacheDecoder(Metadata metadata, int numLayers, int numKVHeads, int headDimension)
        {
            _metadata = metadata;
            _numLayers = numLayers;
            _numKVHeads = numKVHeads;
            _headDimension = headDimension;
        }


        /// <summary>
        /// Initializes a new instance of the <see cref="KVCacheDecoder"/> class.
        /// </summary>
        /// <param name="metadata">The decoder metadata.</param>
        /// <param name="numLayers">The number of layers.</param>
        /// <param name="numKVHeads">The number of key/value heads.</param>
        /// <param name="headDimension">The attention head dimension.</param>
        /// <param name="values">The cache values.</param>
        private KVCacheDecoder(Metadata metadata, int numLayers, int numKVHeads, int headDimension, OrtValue[] values)
            : this(metadata, numLayers, numKVHeads, headDimension)
        {
            _values = values;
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
        /// Initializes the cache with the specified sequence length, 0 for an empty cache.
        /// </summary>
        /// <param name="initialSize">The initial sequence length.</param>
        public void Initialize(int initialSize)
        {
            _values = new OrtValue[_numLayers * 2];
            var dimensions = new[] { 1L, _numKVHeads, initialSize, _headDimension };
            for (var i = 0; i < _values.Length; ++i)
            {
                _values[i] = OrtValue.CreateAllocatedTensorValue(_metadata.Allocator, _metadata.OutputElementType, dimensions);
            }
        }


        /// <summary>
        /// Updates the cache with the specified present values, the cache takes ownership of them.
        /// </summary>
        /// <param name="currentValues">The current key values.</param>
        /// <param name="useBranchCache">Unused, decoder-only models always use the cache.</param>
        public void Update(OrtValue[] currentValues, bool useBranchCache)
        {
            // TODO: Allocate a max length buffer shared by past and present (past_present_share_buffer) to avoid a new allocation per token,
            // only models exported with GroupQueryAttention support it and DirectML returned wrong tokens for Phi-3 either way
            for (int i = 0; i < currentValues.Length; i++)
            {
                _values[i].Dispose();
                _values[i] = currentValues[i];
            }
        }


        /// <summary>
        /// Clones this instance, the values are exactly the current sequence length so the whole value is copied.
        /// </summary>
        /// <returns>The cloned cache.</returns>
        public IKVCache Clone()
        {
            var cacheValues = new OrtValue[_values.Length];
            for (int i = 0; i < _values.Length; i++)
                cacheValues[i] = _values[i].Clone(_metadata.Allocator);

            return new KVCacheDecoder(_metadata, _numLayers, _numKVHeads, _headDimension, cacheValues);
        }


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            if (_values is null)
                return;

            foreach (var cacheValue in _values)
                cacheValue?.Dispose();

            _values = null;
        }
    }
}
