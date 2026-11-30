// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using TensorStack.Common.Tensor;

namespace TensorStack.OnnxRuntime.LLM.Pipelines.Supertonic
{
    public record VoiceStyle
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="VoiceStyle"/> class.
        /// </summary>
        /// <param name="name">The style name.</param>
        /// <param name="global">The text-to-latent style (style_ttl).</param>
        /// <param name="dropout">The duration predictor style (style_dp).</param>
        public VoiceStyle(string name, Tensor<float> global, Tensor<float> dropout)
        {
            Name = name;
            Global = global;
            Dropout = dropout;
        }

        public string Name { get; init; }
        public Tensor<float> Global { get; init; }
        public Tensor<float> Dropout { get; init; }
    }
}
