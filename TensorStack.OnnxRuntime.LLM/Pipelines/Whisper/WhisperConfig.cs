// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using TensorStack.OnnxRuntime.LLM.Common;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Whisper
{
    public record WhisperConfig : TransformerConfig
    {
        /// <summary>
        /// Gets the number of mel bins, used when the encoder input dimension is dynamic (80, or 128 for large-v3 and turbo).
        /// </summary>
        public int NumMels { get; init; } = 80;
    }
}
