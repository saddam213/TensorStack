// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
namespace TensorStack.OnnxRuntime.LLM.Common
{
    public record EncoderConfig : ModelConfig
    {
        public int VocabSize { get; set; }
        public int NumHeads { get; set; }
        public int NumLayers { get; set; }
        public int HiddenSize { get; set; }
        public int NumKVHeads { get; set; }
    }
}
