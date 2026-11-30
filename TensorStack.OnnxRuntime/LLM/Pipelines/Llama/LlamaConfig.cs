// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using TensorStack.OnnxRuntime.LLM.Common;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Llama
{
    public record LlamaConfig : TransformerConfig
    {
        public bool OutputLastHiddenStates { get; set; }
    }
}
