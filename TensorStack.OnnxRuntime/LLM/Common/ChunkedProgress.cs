// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using System;

namespace TensorStack.OnnxRuntime.LLM.Common
{
    /// <summary>
    /// Relays per-chunk generate progress as progress over the whole audio.
    /// Reports synchronously on the calling thread so text arrives in order and chunk boundaries line up.
    /// </summary>
    public sealed class ChunkedProgress : IProgress<GenerateProgress>
    {
        private readonly int _maxLength;
        private readonly int _maximum;
        private readonly IProgress<GenerateProgress> _progressCallback;
        private string _chunkText = string.Empty;
        private string _totalText = string.Empty;
        private int _chunkIndex;
        private int _chunkValue;

        /// <summary>
        /// Initializes a new instance of the <see cref="ChunkedProgress"/> class.
        /// </summary>
        /// <param name="chunks">The chunk count.</param>
        /// <param name="maxLength">The max tokens per chunk.</param>
        /// <param name="progressCallback">The progress callback.</param>
        public ChunkedProgress(int chunks, int maxLength, IProgress<GenerateProgress> progressCallback)
        {
            _maxLength = maxLength;
            _maximum = maxLength * chunks;
            _progressCallback = progressCallback;
        }


        /// <summary>
        /// Reports a progress update from the current chunk.
        /// </summary>
        /// <param name="progress">The progress.</param>
        public void Report(GenerateProgress progress)
        {
            _chunkText = progress.IsReset
                ? progress.Result
                : _chunkText + progress.Result;

            _chunkValue = Math.Min(_chunkValue + 1, _maxLength);
            _progressCallback?.Report(new GenerateProgress
            {
                IsReset = progress.IsReset,
                Result = progress.IsReset ? _totalText + _chunkText : progress.Result,
                Value = _chunkIndex * _maxLength + _chunkValue,
                Maximum = _maximum
            });
        }


        /// <summary>
        /// Marks the current chunk complete.
        /// </summary>
        public void ChunkComplete()
        {
            _totalText += _chunkText;
            _chunkText = string.Empty;
            _chunkValue = 0;
            _chunkIndex++;
        }
    }
}
